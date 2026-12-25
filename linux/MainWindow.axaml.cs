using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using SkiaSharp;

namespace Rubrica
{
    public sealed partial class MainWindow : Window
    {
        string path;
        byte[] bytes;
        DateTime stamped; // last write time of the file when it was read
        PdfView view;
        int page;
        double pageW = 1, pageH = 1;
        int renderId, loadId;
        Stamp stamp;
        TextMark text; // shown when there is no image
        IImage stampImage;
        double x, y, w; // fractions of the displayed page
        double wheel;
        bool busy, done;
        bool inking; // the mark stays on screen while the signature is drawn
        object marked; // what the mark shows: the image, or whose text
        string result, certFile;
        readonly DispatcherTimer resize = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        readonly DispatcherTimer away = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };

        // Declared by hand so the project builds with any SDK from 8 on.
        Grid Root, Desk, Mark, DropHint, StampBox;
        Avalonia.Controls.Shapes.Rectangle MarkFrame;
        StackPanel Empty, Pager;
        Canvas Sheet;
        Image PageImage, MarkImage, StampImage;
        Border Grip;
        Button Prev, Next, LanguageLink, UpdateLink, Reveal, SignButton, OpenLink, Unlock, CertPick, StampPick, StampDrop;
        TextBlock PageText, Status, FileText, PriorText, CertText, StampNone;
        CheckBox Replace;
        ComboBox CertBox;

        void InitializeComponent()
        {
            AvaloniaXamlLoader.Load(this);
            Root = this.FindControl<Grid>(nameof(Root));
            Desk = this.FindControl<Grid>(nameof(Desk));
            DropHint = this.FindControl<Grid>(nameof(DropHint));
            StampBox = this.FindControl<Grid>(nameof(StampBox));
            MarkFrame = this.FindControl<Avalonia.Controls.Shapes.Rectangle>(nameof(MarkFrame));
            Mark = this.FindControl<Grid>(nameof(Mark));
            Empty = this.FindControl<StackPanel>(nameof(Empty));
            Pager = this.FindControl<StackPanel>(nameof(Pager));
            Sheet = this.FindControl<Canvas>(nameof(Sheet));
            PageImage = this.FindControl<Image>(nameof(PageImage));
            MarkImage = this.FindControl<Image>(nameof(MarkImage));
            StampImage = this.FindControl<Image>(nameof(StampImage));
            Grip = this.FindControl<Border>(nameof(Grip));
            Prev = this.FindControl<Button>(nameof(Prev));
            Next = this.FindControl<Button>(nameof(Next));
            UpdateLink = this.FindControl<Button>(nameof(UpdateLink));
            LanguageLink = this.FindControl<Button>(nameof(LanguageLink));
            Reveal = this.FindControl<Button>(nameof(Reveal));
            SignButton = this.FindControl<Button>(nameof(SignButton));
            OpenLink = this.FindControl<Button>(nameof(OpenLink));
            Unlock = this.FindControl<Button>(nameof(Unlock));
            CertPick = this.FindControl<Button>(nameof(CertPick));
            StampPick = this.FindControl<Button>(nameof(StampPick));
            StampDrop = this.FindControl<Button>(nameof(StampDrop));
            PageText = this.FindControl<TextBlock>(nameof(PageText));
            Status = this.FindControl<TextBlock>(nameof(Status));
            FileText = this.FindControl<TextBlock>(nameof(FileText));
            PriorText = this.FindControl<TextBlock>(nameof(PriorText));
            CertText = this.FindControl<TextBlock>(nameof(CertText));
            StampNone = this.FindControl<TextBlock>(nameof(StampNone));
            Replace = this.FindControl<CheckBox>(nameof(Replace));
            CertBox = this.FindControl<ComboBox>(nameof(CertBox));
        }

        public MainWindow() : this(null, null) { }

        /// <summary>Unlocked certificates pass from window to window when the language changes.</summary>
        public MainWindow(string file, List<CertItem> certs)
        {
            InitializeComponent();
            x = Settings.Get("x", .62); y = Settings.Get("y", .82); w = Settings.Get("w", .28);
            Replace.IsChecked = Settings.Get("sustituir") != "no";
            certFile = Settings.Get("archivo");
            if (!File.Exists(certFile)) certFile = null;
            resize.Tick += async (s, e) => { resize.Stop(); await Render(); };
            away.Tick += (s, e) => Hint(false);
            _ = Motion.Ask(this);
            Follow();
            AddHandler(DragDrop.DragOverEvent, OnDragOver);
            AddHandler(DragDrop.DragLeaveEvent, (s, e) => away.Start());
            AddHandler(DragDrop.DropEvent, OnDrop);
            AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
            if (File.Exists(Settings.StampFile))
                try { ShowStamp(File.ReadAllBytes(Settings.StampFile)); } catch (Exception) { }
            if (certs != null) ShowCerts(certs);
            Refresh();
            ShowUpdate();
            Opened += async (s, e) => { if (file != null) await Load(file); };
            Closing += (s, e) => { if (busy) e.Cancel = true; else SavePlace(); };
            Closed += (s, e) => { view?.Dispose(); view = null; };
        }

        /// <summary>The window keeps its own theme and follows the system's, so the change can be seen happening.</summary>
        void Follow()
        {
            var system = Application.Current?.PlatformSettings;
            if (system == null) return;
            Avalonia.Styling.ThemeVariant Now() => system.GetColorValues().ThemeVariant == PlatformThemeVariant.Dark ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light;
            RequestedThemeVariant = Now();
            void Changed(object s, PlatformColorValues e)
            {
                var next = Now();
                if (next != RequestedThemeVariant) Motion.Curtain(this, Root, () => RequestedThemeVariant = next);
            }
            system.ColorValuesChanged += Changed;
            Closed += (s, e) => system.ColorValuesChanged -= Changed;
        }

        // ---- Document ----

        /// <param name="from">Where the file was dropped, from the centre of the page. The page grows from there.</param>
        async Task Load(string file, Vector? from = null)
        {
            if (busy) return;
            int id = ++loadId;
            PdfView next = null;
            try
            {
                file = Path.GetFullPath(file);
                var time = File.GetLastWriteTimeUtc(file);
                var data = await Task.Run(() => File.ReadAllBytes(file));
                int prior = await Task.Run(() => Signer.CountSignatures(data));
                next = await Task.Run(() => new PdfView(data));
                if (id != loadId) { next.Dispose(); return; }
                Show(next);
                path = file; bytes = data; stamped = time; page = 0; done = inking = false; result = null;
                FileText.Text = Path.GetFileName(file);
                Motion.Enter(FileText, 0, 7, 1, 260);
                ToolTip.SetTip(FileText, file);
                PriorText.Text = prior == 1 ? L.T("Ya tiene 1 firma, se conserva", "Already has 1 signature, which is kept")
                    : L.T($"Ya tiene {prior} firmas, se conservan", $"Already has {prior} signatures, which are kept");
                Motion.Fold(PriorText, prior > 0);
                Say("");
                await Render(old =>
                {
                    Motion.Ghost(Desk, PageImage, old, 0, .96, 260, () => (old as IDisposable)?.Dispose());
                    Refresh();
                    if (from is Vector v) Motion.Enter(Sheet, v.X, v.Y, .25, 480);
                    else Motion.Enter(Sheet, 0, 30, .96, 420);
                });
                Refresh();
            }
            catch (SignException e) { if (id == loadId) Say(e.Message, "Bad"); }
            catch (Exception e) { if (id == loadId) Say(L.T("No se puede abrir ese PDF: ", "Cannot open that PDF: ") + e.Message.Trim(), "Bad"); }
        }

        void Show(PdfView next)
        {
            var old = view;
            view = next;
            renderId++;
            old?.Dispose();
        }

        /// <param name="shown">Runs when the new picture is already in place, and lets go of the old one.</param>
        async Task Render(Action<IImage> shown = null)
        {
            if (view == null) return;
            int id = ++renderId, index = page;
            var source = view;
            try
            {
                var size = await Task.Run(() => source.PageSize(index));
                if (id != renderId) return;
                var fit = Fit(size.Width, size.Height);
                int pw = (int)Math.Max(1, Math.Round(fit.Width * RenderScaling)), ph = (int)Math.Max(1, Math.Round(fit.Height * RenderScaling));
                var image = await Task.Run(() => source.Render(index, pw, ph));
                if (id != renderId) { image.Dispose(); return; }
                pageW = size.Width; pageH = size.Height;
                Arrange();
                var old = PageImage.Source;
                PageImage.Source = image;
                if (shown != null) shown(old);
                else (old as IDisposable)?.Dispose();
            }
            catch (Exception e) { if (id == renderId) Say(L.T("No se puede mostrar la página: ", "Cannot show the page: ") + e.Message.Trim(), "Bad"); }
        }

        Size Fit(double width, double height)
        {
            double k = Math.Max(.01, Math.Min(Desk.Bounds.Width / width, Desk.Bounds.Height / height));
            return new Size(Math.Max(1, width * k), Math.Max(1, height * k));
        }

        void Arrange()
        {
            if (view == null || Desk.Bounds.Width < 10 || Desk.Bounds.Height < 10) return;
            var size = Fit(pageW, pageH);
            Sheet.Width = PageImage.Width = size.Width;
            Sheet.Height = PageImage.Height = size.Height;
            PlaceMark();
        }

        void OnDeskSize(object s, SizeChangedEventArgs e)
        {
            if (view == null) return;
            Arrange();
            resize.Stop(); resize.Start();
        }

        async void Go(int to)
        {
            if (view == null || busy || to < 0 || to >= view.PageCount || to == page) return;
            int way = Math.Sign(to - page);
            page = to;
            inking = false;
            Refresh();
            await Render(old =>
            {
                Motion.Ghost(Sheet, PageImage, old, -40 * way, 1, 280, () => (old as IDisposable)?.Dispose());
                Motion.Enter(PageImage, 40 * way, 0, 1, 280);
            });
        }
        void OnPrev(object s, RoutedEventArgs e) => Go(page - 1);
        void OnNext(object s, RoutedEventArgs e) => Go(page + 1);

        void OnWheel(object s, PointerWheelEventArgs e)
        {
            // Touchpads send many small steps: a page turns once they add up to a wheel notch.
            if (Math.Sign(e.Delta.Y) != Math.Sign(wheel)) wheel = 0;
            wheel += e.Delta.Y;
            if (Math.Abs(wheel) < 1) return;
            int step = Math.Sign(wheel);
            wheel = 0;
            Go(page - step);
        }

        async Task<string> Pick(string title, string name, params string[] patterns)
        {
            var found = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = title,
                FileTypeFilter = new[] { new FilePickerFileType(name) { Patterns = patterns } }
            });
            return found.FirstOrDefault()?.TryGetLocalPath();
        }

        async void OnOpen(object s, RoutedEventArgs e) => await PickPdf();
        async Task PickPdf()
        {
            var file = await Pick(L.T("Abrir PDF", "Open PDF"), "PDF", "*.pdf", "*.PDF");
            if (file != null) await Load(file);
        }

        static bool Is(string file, params string[] ends) => ends.Any(e => file.EndsWith(e, StringComparison.OrdinalIgnoreCase));

        static string Dropped(DragEventArgs e) =>
            e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath())
                .FirstOrDefault(f => f != null && (Stamp.IsImage(f) || Is(f, ".pdf", ".p12", ".pfx")));

        void OnDragOver(object s, DragEventArgs e)
        {
            e.DragEffects = !busy && e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
            Hint(e.DragEffects != DragDropEffects.None);
        }

        // Moving between controls also raises DragLeave: the hint goes if nothing is over the window right after.
        bool hint;
        void Hint(bool show)
        {
            away.Stop();
            if (show == hint) return;
            hint = show;
            Motion.Rest(DropHint, show ? 1 : 1.03, show ? 1 : 0);
            Motion.Rest(Desk, show ? .95 : 1, !show ? 1 : view != null ? .5 : 0);
        }

        async void OnDrop(object s, DragEventArgs e)
        {
            Hint(false);
            var file = Dropped(e);
            if (file == null || busy) return;
            if (Stamp.IsImage(file)) UseStamp(file);
            else if (Is(file, ".pdf")) await Load(file, e.GetPosition(Desk) - new Point(Desk.Bounds.Width / 2, Desk.Bounds.Height / 2));
            else await OpenCert(file);
        }

        async void OnKey(object s, KeyEventArgs e)
        {
            if (e.Key == Key.O && e.KeyModifiers == KeyModifiers.Control) { e.Handled = true; if (!busy) await PickPdf(); }
            else if (e.Key == Key.PageDown) { e.Handled = true; Go(page + 1); }
            else if (e.Key == Key.PageUp) { e.Handled = true; Go(page - 1); }
        }

        /// <summary>Texts are read when a window is built, so changing language builds a new one.</summary>
        void OnLanguage(object s, RoutedEventArgs e)
        {
            if (busy) return;
            SavePlace();
            L.Switch();
            var certs = (CertBox.ItemsSource as List<CertItem>)?.Select(c => c.Translated()).ToList();
            new MainWindow(result ?? path, certs) { WindowStartupLocation = WindowStartupLocation.Manual, Position = Position, Width = Width, Height = Height }.Show();
            Close();
        }

        // ---- Update ----

        async void ShowUpdate()
        {
            await Updater.Search();
            if (Updater.Next == Updater.Step.None) return;
            UpdateLink.Content = Updater.Next == Updater.Step.Restart ? L.T($"Reiniciar con la versión {Updater.Found}", $"Restart with version {Updater.Found}")
                : Updater.Next == Updater.Step.Install ? L.T($"Instalar la versión {Updater.Found}", $"Install version {Updater.Found}")
                : L.T($"Descargar la versión {Updater.Found}", $"Download version {Updater.Found}");
            Motion.Fade(UpdateLink, true);
        }

        async void OnUpdate(object s, RoutedEventArgs e)
        {
            if (busy) return;
            SavePlace();
            UpdateLink.IsEnabled = false;
            if (Updater.Next == Updater.Step.Install) Say(L.T("Descargando…", "Downloading…"));
            bool close = false;
            try { close = await Updater.Act(result ?? path); Say(""); }
            catch (Exception x) { Say(L.T("No se ha podido actualizar: ", "Could not update: ") + x.Message.Trim(), "Bad"); }
            UpdateLink.IsEnabled = true;
            if (close) Close();
        }

        // ---- Certificate ----

        async void OnPickCert(object s, RoutedEventArgs e)
        {
            var file = await Pick(L.T("Elegir certificado", "Choose certificate"), L.T("Certificado", "Certificate"), "*.p12", "*.pfx", "*.P12", "*.PFX");
            if (file != null) await OpenCert(file);
        }

        async void OnUnlock(object s, RoutedEventArgs e) => await OpenCert(certFile);

        async Task OpenCert(string file)
        {
            if (busy) return;
            var found = await new PasswordWindow(file).ShowDialog<List<CertItem>>(this);
            if (found == null) return;
            certFile = Path.GetFullPath(file);
            Settings.Set("archivo", certFile);
            ShowCerts(found);
            SavePlace();
            Refresh();
        }

        void ShowCerts(List<CertItem> list)
        {
            CertBox.ItemsSource = list;
            CertBox.SelectedItem = list.FirstOrDefault(c => c.Cert.Thumbprint == Settings.Get("certificado")) ?? list.FirstOrDefault();
        }

        async void OnCert(object s, SelectionChangedEventArgs e)
        {
            if (!(CertBox.SelectedItem is CertItem item)) return;
            Refresh();
            Note(" ", "Muted");
            bool trusted = false;
            await Task.Run(() => Signer.BuildChain(item, false, out _, out trusted));
            if (CertBox.SelectedItem != item) return;
            if (!trusted) Note(L.T("El sistema no reconoce a quien lo emitió. La firma puede no tener validez legal.", "The system does not recognise its issuer. The signature may have no legal value."), "Bad");
            else if (CertItem.IsQualified(item.Cert)) Note(L.T("Cualificado (eIDAS)", "Qualified (eIDAS)"), "Good");
            else Note(L.T("No es un certificado cualificado. Puede que no lo acepten en trámites oficiales.", "Not a qualified certificate. Official procedures may not accept it."), "Muted");
        }

        void Note(string text, string brush) => Paint(CertText, text, brush);

        void Paint(TextBlock block, string text, string brush)
        {
            if (block.Text != text && text.Trim() != "") Motion.Enter(block, 0, 7, 1, 260);
            block.Text = text;
            block.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable(brush));
        }

        // ---- Signature image ----

        async void OnPickStamp(object s, RoutedEventArgs e)
        {
            var file = await Pick(L.T("Elegir imagen de firma", "Choose signature image"), L.T("Imagen", "Image"), Stamp.Types.SelectMany(t => new[] { "*" + t, "*" + t.ToUpperInvariant() }).ToArray());
            if (file != null) UseStamp(file);
        }

        void UseStamp(string file)
        {
            try
            {
                var image = File.ReadAllBytes(file);
                ShowStamp(image);
                Settings.SaveStamp(image);
                if (!done) Say("");
            }
            catch (SignException e) { Say(e.Message, "Bad"); }
            catch (Exception e) { Say(L.T("No se puede usar esa imagen: ", "Cannot use that image: ") + e.Message.Trim(), "Bad"); }
            Refresh();
        }

        void ShowStamp(byte[] file)
        {
            using var codec = SKCodec.Create(new SKMemoryStream(file)) ?? throw Stamp.Unreadable();
            var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
            var full = SKBitmap.Decode(codec, info) ?? throw Stamp.Unreadable();
            double k = Math.Min(1, (double)Stamp.MaxSide / Math.Max(info.Width, info.Height));
            if (k < 1)
            {
                var small = full.Resize(info.WithSize((int)Math.Max(1, info.Width * k), (int)Math.Max(1, info.Height * k)), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                full.Dispose();
                full = small;
            }
            int pw = full.Width, ph = full.Height, row = full.RowBytes;
            var px = new byte[pw * ph * 4];
            using (full)
                for (int j = 0; j < ph; j++) full.GetPixelSpan().Slice(j * row, pw * 4).CopyTo(px.AsSpan(j * pw * 4));
            px = Stamp.Upright(px, ref pw, ref ph, (int)codec.EncodedOrigin);
            stamp = Stamp.FromBgra(px, pw, ph);
            unsafe
            {
                fixed (byte* p = px)
                    ShowStampImage(new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Unpremul, (IntPtr)p, new PixelSize(pw, ph), new Vector(96, 96), pw * 4));
            }
        }

        void ShowStampImage(IImage image)
        {
            Motion.Ghost(StampBox, StampImage, StampImage.Source, 0, .92, 260);
            StampImage.Source = stampImage = image;
            if (image != null) Motion.Enter(StampImage, 0, 0, .92, 320);
        }

        /// <summary>The same lines the PDF will carry, in the same places.</summary>
        static IImage Picture(TextMark text)
        {
            var all = new DrawingGroup();
            all.Children.Add(new GeometryDrawing { Brush = Brushes.Transparent, Geometry = new RectangleGeometry(new Rect(0, 0, TextMark.Width, text.Height)) });
            var ink = new SolidColorBrush(Color.FromRgb(0x16, 0x18, 0x1D));
            foreach (var l in text.Lines)
            {
                var t = new FormattedText(l.Text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface("Liberation Sans, Arial, Inter", FontStyle.Normal, l.Bold ? FontWeight.Bold : FontWeight.Normal), l.Size, ink);
                var shape = t.BuildGeometry(new Point(0, l.Y - t.Baseline));
                if (shape == null) continue;
                // Whatever font the system has, each line takes the width it will have in the PDF.
                if (t.Width > 0) shape.Transform = new ScaleTransform(l.Width / t.Width, 1);
                all.Children.Add(new GeometryDrawing { Brush = ink, Geometry = shape });
            }
            return new DrawingImage(all);
        }

        void OnDropStamp(object s, RoutedEventArgs e)
        {
            stamp = null;
            ShowStampImage(null);
            try { File.Delete(Settings.StampFile); } catch (Exception) { }
            Refresh();
            StampPick.Focus();
        }

        /// <summary>Height over width of what will be stamped: the image or, without one, the text.</summary>
        double Shape => stamp != null ? (double)stamp.Height / stamp.Width : text != null ? text.Height / TextMark.Width : 0;
        double MarkHeight(double width) => width * pageW * Shape / pageH;

        void PlaceMark()
        {
            if (Shape == 0 || double.IsNaN(Sheet.Width)) return;
            Motion.Settle(Mark);
            w = Math.Max(.04, Math.Min(1, w));
            double h = MarkHeight(w);
            if (h > 1) { w /= h; h = 1; }
            x = Math.Max(0, Math.Min(1 - w, x));
            y = Math.Max(0, Math.Min(1 - h, y));
            Mark.Width = w * Sheet.Width; Mark.Height = h * Sheet.Height;
            Canvas.SetLeft(Mark, x * Sheet.Width); Canvas.SetTop(Mark, y * Sheet.Height);
        }

        Point from;
        double x0, y0, w0;
        bool sizing, dragging;

        void OnMarkDown(object s, PointerPressedEventArgs e)
        {
            if (busy || done || !e.GetCurrentPoint(Mark).Properties.IsLeftButtonPressed) return;
            Mark.Focus();
            from = e.GetPosition(Sheet); x0 = x; y0 = y; w0 = w;
            sizing = e.Source == Grip;
            dragging = true;
            e.Pointer.Capture(Mark);
            e.Handled = true;
        }

        void OnMarkMove(object s, PointerEventArgs e)
        {
            if (!dragging) return;
            var at = e.GetPosition(Sheet);
            double dx = (at.X - from.X) / Sheet.Width, dy = (at.Y - from.Y) / Sheet.Height;
            if (sizing)
            {
                double limit = Math.Min(1 - x0, (1 - y0) / MarkHeight(1));
                w = Math.Max(.04, Math.Min(limit, w0 + dx));
            }
            else { x = x0 + dx; y = y0 + dy; }
            PlaceMark();
        }

        void OnMarkUp(object s, PointerReleasedEventArgs e) => e.Pointer.Capture(null);
        void OnMarkLost(object s, PointerCaptureLostEventArgs e) { dragging = false; SavePlace(); }

        void OnMarkKey(object s, KeyEventArgs e)
        {
            if (busy || done) return;
            double step = e.KeyModifiers == KeyModifiers.Shift ? .05 : .005;
            switch (e.Key)
            {
                case Key.Left: x -= step; break;
                case Key.Right: x += step; break;
                case Key.Up: y -= step; break;
                case Key.Down: y += step; break;
                case Key.Add: case Key.OemPlus: w += .01; break;
                case Key.Subtract: case Key.OemMinus: w -= .01; break;
                default: return;
            }
            e.Handled = true;
            PlaceMark();
        }

        void SavePlace()
        {
            Settings.Set("x", x); Settings.Set("y", y); Settings.Set("w", w);
            Settings.Set("sustituir", Replace.IsChecked == true ? "si" : "no");
            if (CertBox.SelectedItem is CertItem c) Settings.Set("certificado", c.Cert.Thumbprint);
            Settings.Save();
        }

        // ---- Sign ----

        void OnReplaceClick(object s, RoutedEventArgs e) => SavePlace();

        async void OnSign(object s, RoutedEventArgs e)
        {
            if (done) { await PickPdf(); return; }
            if (busy || path == null || !(CertBox.SelectedItem is CertItem item)) return;
            busy = true;
            SavePlace();
            Refresh();
            Say(L.T("Firmando…", "Signing…"));
            try
            {
                if (!File.Exists(path) || File.GetLastWriteTimeUtc(path) != stamped)
                    throw new SignException(L.T("El PDF ha cambiado en el disco desde que lo abriste. Vuelve a abrirlo para firmar la versión actual.", "The PDF has changed on disk since you opened it. Open it again to sign the current version."));
                var target = Replace.IsChecked == true ? path : FileSwap.SignedName(path);
                var place = new Placement { Page = page + 1, X = x, Y = y, W = w, H = MarkHeight(w) };
                var source = bytes; var image = stamp;
                var signed = await Task.Run(() =>
                {
                    var r = Signer.Sign(source, item, image, place, IntPtr.Zero);
                    FileSwap.Write(target, r);
                    return r;
                });
                done = true;
                result = target;
                Say(target == path ? L.T("Firmado. El original ya es el PDF firmado.", "Signed. The original is now the signed PDF.")
                    : L.T("Firmado como ", "Signed as ") + Path.GetFileName(target), "Good");
                try { Show(await Task.Run(() => new PdfView(signed))); bytes = null; } catch (Exception) { }
            }
            catch (SignException x) { Say(x.Message, "Bad"); }
            catch (Exception x) { Say(L.T("No se ha podido firmar: ", "Could not sign: ") + x.Message.Trim(), "Bad"); }
            finally { busy = false; inking = done; Refresh(); }
            if (!done) return;
            SignButton.Focus();
            // The signature is drawn over the page; then the signed page, which carries it in the same place, takes over.
            int id = loadId;
            await Motion.Ink(MarkImage);
            if (id != loadId || !inking) return;
            await Render(old => { inking = false; Refresh(); (old as IDisposable)?.Dispose(); });
            if (id == loadId && inking) { inking = false; Refresh(); }
        }

        void OnReveal(object s, RoutedEventArgs e)
        {
            var start = new ProcessStartInfo("xdg-open") { UseShellExecute = false };
            start.ArgumentList.Add(Path.GetDirectoryName(result));
            try { Process.Start(start)?.Dispose(); }
            catch (Exception) { Say(L.T("Está en ", "It is in ") + Path.GetDirectoryName(result)); }
        }

        void Say(string text, string brush = "Ink") => Paint(Status, text, brush);

        void Refresh()
        {
            bool open = view != null, unlocked = CertBox.SelectedItem != null;
            Motion.Fade(Empty, !open);
            Sheet.IsVisible = open;
            Motion.Fade(Pager, open);
            if (open) PageText.Text = L.T($"Página {page + 1} de {view.PageCount}", $"Page {page + 1} of {view.PageCount}");
            Prev.IsEnabled = open && page > 0 && !busy;
            Next.IsEnabled = open && page + 1 < view.PageCount && !busy;
            text = stamp == null && CertBox.SelectedItem is CertItem c0 ? new TextMark(c0.Cert, DateTime.Now) : null;
            var before = MarkImage.Source;
            double height = Mark.Bounds.Height;
            object now = stamp != null ? stampImage : (object)(CertBox.SelectedItem as CertItem)?.Cert.Thumbprint;
            bool swap = !Equals(now, marked) && Mark.IsEffectivelyVisible;
            marked = now;
            MarkImage.Source = stamp != null ? stampImage : text != null ? Picture(text) : null;
            Mark.IsVisible = open && Shape > 0 && (!done || inking);
            Motion.Fade(MarkFrame, !done);
            Motion.Fade(Grip, !done);
            Motion.Fade(StampNone, stamp == null);
            Motion.Label(StampPick, stamp == null ? L.T("Elegir imagen", "Choose image") : L.T("Cambiar imagen", "Change image"));
            Motion.Fade(StampDrop, stamp != null);
            CertBox.IsVisible = unlocked;
            Unlock.IsVisible = !unlocked && certFile != null;
            Unlock.Content = new TextBlock { Text = L.T("Desbloquear ", "Unlock ") + Path.GetFileName(certFile), TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis };
            if (!unlocked) Note(certFile == null ? L.T("Elige tu archivo .p12 o .pfx. La contraseña no se guarda.", "Choose your .p12 or .pfx file. The password is never saved.")
                : L.T("La contraseña no se guarda.", "The password is never saved."), "Muted");
            CertPick.Content = certFile == null ? L.T("Elegir .p12 o .pfx", "Choose .p12 or .pfx") : L.T("Usar otro certificado", "Use another certificate");
            foreach (var c in new Control[] { CertBox, Unlock, CertPick, Replace, StampPick, StampDrop, OpenLink, LanguageLink, UpdateLink }) c.IsEnabled = !busy;
            Motion.Fold(Reveal, done);
            Motion.Label(SignButton, busy ? L.T("Firmando…", "Signing…") : done ? L.T("Abrir otro PDF", "Open another PDF") : L.T("Firmar", "Sign"));
            SignButton.IsEnabled = !busy && (done || open && unlocked);
            if (swap) Motion.Ghost(Mark, MarkImage, before, 0, .94, 260);
            PlaceMark();
            if (swap) { Motion.Enter(MarkImage, 0, 0, .94, 320); Motion.Height(Mark, height); }
        }
    }
}
