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
        double x, y, w; // fractions of the displayed page
        double wheel;
        bool busy, done;
        string result, certFile;
        readonly DispatcherTimer resize = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };

        // Declared by hand so the project builds with any SDK from 8 on.
        Grid Desk, Mark;
        StackPanel Empty, Pager;
        Canvas Sheet;
        Image PageImage, MarkImage, StampImage;
        Border Grip;
        Button Prev, Next, LanguageLink, Reveal, SignButton, OpenLink, Unlock, CertPick, StampPick, StampDrop;
        TextBlock PageText, Status, FileText, PriorText, CertText, StampNone;
        CheckBox Replace;
        ComboBox CertBox;

        void InitializeComponent()
        {
            AvaloniaXamlLoader.Load(this);
            Desk = this.FindControl<Grid>(nameof(Desk));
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
            AddHandler(DragDrop.DragOverEvent, OnDragOver);
            AddHandler(DragDrop.DropEvent, OnDrop);
            AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
            if (File.Exists(Settings.StampFile))
                try { ShowStamp(File.ReadAllBytes(Settings.StampFile)); } catch (Exception) { }
            if (certs != null) ShowCerts(certs);
            Refresh();
            Opened += async (s, e) => { if (file != null) await Load(file); };
            Closing += (s, e) => { if (busy) e.Cancel = true; else SavePlace(); };
            Closed += (s, e) => { view?.Dispose(); view = null; };
        }

        // ---- Document ----

        async Task Load(string file)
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
                path = file; bytes = data; stamped = time; page = 0; done = false; result = null;
                FileText.Text = Path.GetFileName(file);
                ToolTip.SetTip(FileText, file);
                PriorText.Text = prior == 1 ? L.T("Ya tiene 1 firma, se conserva", "Already has 1 signature, which is kept")
                    : L.T($"Ya tiene {prior} firmas, se conservan", $"Already has {prior} signatures, which are kept");
                PriorText.IsVisible = prior > 0;
                Say("");
                Refresh();
                await Render();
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

        async Task Render()
        {
            if (view == null) return;
            int id = ++renderId, index = page;
            var source = view;
            try
            {
                var size = await Task.Run(() => source.PageSize(index));
                if (id != renderId) return;
                pageW = size.Width; pageH = size.Height;
                Arrange();
                int pw = (int)Math.Max(1, Math.Round(Sheet.Width * RenderScaling)), ph = (int)Math.Max(1, Math.Round(Sheet.Height * RenderScaling));
                var image = await Task.Run(() => source.Render(index, pw, ph));
                if (id != renderId) { image.Dispose(); return; }
                var old = PageImage.Source as IDisposable;
                PageImage.Source = image;
                old?.Dispose();
            }
            catch (Exception e) { if (id == renderId) Say(L.T("No se puede mostrar la página: ", "Cannot show the page: ") + e.Message.Trim(), "Bad"); }
        }

        void Arrange()
        {
            if (view == null || Desk.Bounds.Width < 10 || Desk.Bounds.Height < 10) return;
            double k = Math.Min(Desk.Bounds.Width / pageW, Desk.Bounds.Height / pageH);
            Sheet.Width = PageImage.Width = Math.Max(1, pageW * k);
            Sheet.Height = PageImage.Height = Math.Max(1, pageH * k);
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
            page = to;
            Refresh();
            await Render();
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
                .FirstOrDefault(f => f != null && Is(f, ".pdf", ".png", ".p12", ".pfx"));

        void OnDragOver(object s, DragEventArgs e)
        {
            e.DragEffects = !busy && e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        async void OnDrop(object s, DragEventArgs e)
        {
            var file = Dropped(e);
            if (file == null || busy) return;
            if (Is(file, ".png")) UseStamp(file);
            else if (Is(file, ".pdf")) await Load(file);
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
            block.Text = text;
            block.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable(brush));
        }

        // ---- Signature image ----

        async void OnPickStamp(object s, RoutedEventArgs e)
        {
            var file = await Pick(L.T("Elegir imagen de firma", "Choose signature image"), "PNG", "*.png", "*.PNG");
            if (file != null) UseStamp(file);
        }

        void UseStamp(string file)
        {
            try
            {
                var png = File.ReadAllBytes(file);
                ShowStamp(png);
                Settings.SaveStamp(png);
                if (!done) Say("");
            }
            catch (Exception e) { Say(L.T("No se puede usar esa imagen: ", "Cannot use that image: ") + e.Message.Trim(), "Bad"); }
            Refresh();
        }

        void ShowStamp(byte[] png)
        {
            using var codec = SKCodec.Create(new SKMemoryStream(png)) ?? throw new InvalidDataException(L.T("no es un PNG válido.", "not a valid PNG."));
            var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
            var full = SKBitmap.Decode(codec, info) ?? throw new InvalidDataException(L.T("no es un PNG válido.", "not a valid PNG."));
            // Beyond this size extra pixels only make every signed PDF heavier.
            double k = Math.Min(1, 1600.0 / Math.Max(info.Width, info.Height));
            if (k < 1)
            {
                var small = full.Resize(info.WithSize((int)Math.Max(1, info.Width * k), (int)Math.Max(1, info.Height * k)), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                full.Dispose();
                full = small;
            }
            using (full)
            {
                int pw = full.Width, ph = full.Height, row = full.RowBytes;
                var px = full.GetPixelSpan();
                var next = new Stamp { Width = pw, Height = ph, Rgb = new byte[pw * ph * 3], Alpha = new byte[pw * ph] };
                for (int j = 0, c = 0, a = 0; j < ph; j++)
                    for (int i = j * row; i < j * row + pw * 4; i += 4)
                    {
                        next.Rgb[c++] = px[i + 2]; next.Rgb[c++] = px[i + 1]; next.Rgb[c++] = px[i];
                        next.Alpha[a++] = px[i + 3];
                    }
                var image = new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Unpremul, full.GetPixels(), new PixelSize(pw, ph), new Vector(96, 96), row);
                stamp = next;
                StampImage.Source = MarkImage.Source = image;
            }
        }

        void OnDropStamp(object s, RoutedEventArgs e)
        {
            stamp = null;
            StampImage.Source = MarkImage.Source = null;
            try { File.Delete(Settings.StampFile); } catch (Exception) { }
            Refresh();
            StampPick.Focus();
        }

        double MarkHeight(double width) => stamp == null ? 0 : width * pageW * stamp.Height / stamp.Width / pageH;

        void PlaceMark()
        {
            if (stamp == null || double.IsNaN(Sheet.Width)) return;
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
            if (busy || !e.GetCurrentPoint(Mark).Properties.IsLeftButtonPressed) return;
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
            if (busy) return;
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
            finally { busy = false; Refresh(); }
            if (done) { await Render(); SignButton.Focus(); }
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
            Empty.IsVisible = !open;
            Sheet.IsVisible = Pager.IsVisible = open;
            if (open) PageText.Text = L.T($"Página {page + 1} de {view.PageCount}", $"Page {page + 1} of {view.PageCount}");
            Prev.IsEnabled = open && page > 0 && !busy;
            Next.IsEnabled = open && page + 1 < view.PageCount && !busy;
            Mark.IsVisible = open && stamp != null && !done;
            StampNone.IsVisible = stamp == null;
            StampPick.Content = stamp == null ? L.T("Elegir PNG", "Choose PNG") : L.T("Cambiar PNG", "Change PNG");
            StampDrop.IsVisible = stamp != null;
            CertBox.IsVisible = unlocked;
            Unlock.IsVisible = !unlocked && certFile != null;
            Unlock.Content = new TextBlock { Text = L.T("Desbloquear ", "Unlock ") + Path.GetFileName(certFile), TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis };
            if (!unlocked) Note(certFile == null ? L.T("Elige tu archivo .p12 o .pfx. La contraseña no se guarda.", "Choose your .p12 or .pfx file. The password is never saved.")
                : L.T("La contraseña no se guarda.", "The password is never saved."), "Muted");
            CertPick.Content = certFile == null ? L.T("Elegir .p12 o .pfx", "Choose .p12 or .pfx") : L.T("Usar otro certificado", "Use another certificate");
            foreach (var c in new Control[] { CertBox, Unlock, CertPick, Replace, StampPick, StampDrop, OpenLink, LanguageLink }) c.IsEnabled = !busy;
            Reveal.IsVisible = done;
            SignButton.Content = busy ? L.T("Firmando…", "Signing…") : done ? L.T("Abrir otro PDF", "Open another PDF") : L.T("Firmar", "Sign");
            SignButton.IsEnabled = !busy && (done || open && unlocked);
            PlaceMark();
        }
    }
}
