using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using WinPdf = Windows.Data.Pdf;

namespace Rubrica
{
    public partial class MainWindow : Window
    {
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        string path;
        byte[] bytes;
        DateTime stamped; // last write time of the file when it was read
        WinPdf.PdfDocument view;
        int page;
        double pageW = 1, pageH = 1;
        int renderId, loadId;
        Stamp stamp;
        TextMark text; // shown when there is no image
        ImageSource stampImage;
        double x, y, w; // fractions of the displayed page
        bool busy, done;
        bool inking; // the mark stays on screen while the signature is drawn
        object marked; // what the mark shows: the image, or whose text
        string result;
        readonly DispatcherTimer resize = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        readonly DispatcherTimer away = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };

        public MainWindow(string file)
        {
            InitializeComponent();
            x = Settings.Get("x", .62); y = Settings.Get("y", .82); w = Settings.Get("w", .28);
            Replace.IsChecked = Settings.Get("sustituir") != "no";
            resize.Tick += async (s, e) => { resize.Stop(); await Render(); };
            away.Tick += (s, e) => Hint(null);
            LoadCerts();
            if (File.Exists(Settings.StampFile))
                try { ShowStamp(File.ReadAllBytes(Settings.StampFile)); } catch (Exception) { }
            Refresh();
            ShowUpdate();
            SourceInitialized += (s, e) =>
            {
                TitleBar();
                HwndSource.FromHwnd(new WindowInteropHelper(this).Handle).AddHook(OnMessage);
            };
            Loaded += async (s, e) => { if (file != null) await Load(file); };
            Closing += (s, e) => { if (busy) e.Cancel = true; else SavePlace(); };
        }

        void TitleBar()
        {
            int dark = App.Dark ? 1 : 0;
            DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref dark, 4);
        }

        IntPtr OnMessage(IntPtr window, int message, IntPtr w, IntPtr l, ref bool handled)
        {
            const int SettingChange = 0x1A;
            if (message == SettingChange && l != IntPtr.Zero && Marshal.PtrToStringUni(l) == "ImmersiveColorSet" && App.ThemeChanged())
                Dispatcher.BeginInvoke(new Action(() => Motion.Curtain(Root, () => { ((App)Application.Current).Paint(); TitleBar(); })));
            return IntPtr.Zero;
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

        void OnUpdate(object s, RoutedEventArgs e)
        {
            if (busy) return;
            SavePlace();
            try { if (Updater.Act(result ?? path)) Close(); }
            catch (Exception x) { Say(L.T("No se ha podido actualizar: ", "Could not update: ") + x.Message.Trim(), "Bad"); }
        }

        // ---- Document ----

        /// <param name="from">Where the file was dropped, from the centre of the page. The page grows from there.</param>
        async Task Load(string file, Vector? from = null)
        {
            if (busy) return;
            int id = ++loadId;
            try
            {
                file = Path.GetFullPath(file);
                var time = File.GetLastWriteTimeUtc(file);
                var data = await Task.Run(() => File.ReadAllBytes(file));
                int prior = await Task.Run(() => Signer.CountSignatures(data));
                var pdf = await OpenView(data);
                if (id != loadId) return;
                path = file; bytes = data; stamped = time; view = pdf; page = 0; done = inking = false; result = null;
                FileText.Text = Path.GetFileName(file);
                Motion.Enter(FileText, 0, 7, 1, 260);
                FileText.ToolTip = file;
                PriorText.Text = prior == 1 ? L.T("Ya tiene 1 firma, se conserva", "Already has 1 signature, which is kept") : L.T($"Ya tiene {prior} firmas, se conservan", $"Already has {prior} signatures, which are kept");
                Motion.Fold(PriorText, prior > 0);
                Say("");
                var old = PageImage.Source;
                await Render(() =>
                {
                    Motion.Ghost(Desk, 0, PageImage, old, 0, .96, 260);
                    Refresh();
                    if (from is Vector v) Motion.Enter(Sheet, v.X, v.Y, .25, 480);
                    else Motion.Enter(Sheet, 0, 30, .96, 420);
                });
                Refresh();
            }
            catch (SignException e) { if (id == loadId) Say(e.Message, "Bad"); }
            catch (Exception e) { if (id == loadId) Say(L.T("No se puede abrir ese PDF: ", "Cannot open that PDF: ") + e.Message.Trim(), "Bad"); }
        }

        static async Task<WinPdf.PdfDocument> OpenView(byte[] data) =>
            await WinPdf.PdfDocument.LoadFromStreamAsync(new MemoryStream(data, false).AsRandomAccessStream());

        /// <param name="shown">Runs when the new picture is already in place.</param>
        async Task Render(Action shown = null)
        {
            if (view == null) return;
            int id = ++renderId;
            using (var p = view.GetPage((uint)page))
            {
                double newW = p.Size.Width, newH = p.Size.Height;
                var size = Fit(newW, newH);
                double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
                var options = new WinPdf.PdfPageRenderOptions
                {
                    DestinationWidth = (uint)Math.Max(1, Math.Round(size.Width * dpi)),
                    DestinationHeight = (uint)Math.Max(1, Math.Round(size.Height * dpi)),
                    BitmapEncoderId = Windows.Graphics.Imaging.BitmapEncoder.BmpEncoderId
                };
                using (var buffer = new MemoryStream())
                {
                    try { await p.RenderToStreamAsync(buffer.AsRandomAccessStream(), options); }
                    catch (Exception e) { if (id == renderId) Say(L.T("No se puede mostrar la página: ", "Cannot show the page: ") + e.Message.Trim(), "Bad"); return; }
                    if (id != renderId) return;
                    buffer.Position = 0;
                    var picture = Decode(buffer);
                    pageW = newW; pageH = newH;
                    Arrange();
                    PageImage.Source = picture;
                    shown?.Invoke();
                }
            }
        }

        static BitmapSource Decode(Stream s)
        {
            var frame = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            frame.Freeze();
            return frame;
        }

        Size Fit(double width, double height)
        {
            double k = Math.Max(.01, Math.Min(Desk.ActualWidth / width, Desk.ActualHeight / height));
            return new Size(Math.Max(1, width * k), Math.Max(1, height * k));
        }

        void Arrange()
        {
            if (view == null || Desk.ActualWidth < 10 || Desk.ActualHeight < 10) return;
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
            var old = PageImage.Source;
            await Render(() =>
            {
                Motion.Ghost(Sheet, 0, PageImage, old, -40 * way, 1, 280);
                Motion.Enter(PageImage, 40 * way, 0, 1, 280);
            });
        }
        void OnPrev(object s, RoutedEventArgs e) => Go(page - 1);
        void OnNext(object s, RoutedEventArgs e) => Go(page + 1);
        void OnWheel(object s, MouseWheelEventArgs e) => Go(page - Math.Sign(e.Delta));

        async void OnOpen(object s, RoutedEventArgs e) => await PickPdf();
        async Task PickPdf()
        {
            var d = new OpenFileDialog { Filter = "PDF|*.pdf", Title = L.T("Abrir PDF", "Open PDF") };
            if (d.ShowDialog(this) == true) await Load(d.FileName);
        }

        static string Dropped(DragEventArgs e) =>
            (e.Data.GetData(DataFormats.FileDrop) as string[])?.FirstOrDefault(f =>
                f.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) || Stamp.IsImage(f));

        void OnDragOver(object s, DragEventArgs e)
        {
            var file = busy ? null : Dropped(e);
            e.Effects = file != null ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
            Hint(file == null ? null : Stamp.IsImage(file) ? L.T("Suelta la imagen de firma", "Drop the signature image") : L.T("Suelta el PDF", "Drop the PDF"));
        }

        // Moving between controls also raises this: the hint goes if nothing is over the window right after.
        void OnDragLeave(object s, DragEventArgs e) => away.Start();

        string hint;
        void Hint(string text)
        {
            away.Stop();
            if (text == hint) return;
            if (text != null) DropText.Text = text;
            hint = text;
            Motion.Rest(DropHint, text != null ? 1 : 1.03, text != null ? 1 : 0);
            Motion.Rest(Desk, text != null ? .95 : 1, text == null ? 1 : view != null ? .5 : 0);
        }

        async void OnDrop(object s, DragEventArgs e)
        {
            Hint(null);
            var file = Dropped(e);
            if (file == null || busy) return;
            if (Stamp.IsImage(file)) UseStamp(file);
            else await Load(file, e.GetPosition(Desk) - new Point(Desk.ActualWidth / 2, Desk.ActualHeight / 2));
        }

        async void OnKey(object s, KeyEventArgs e)
        {
            if (e.Key == Key.O && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; if (!busy) await PickPdf(); }
            else if (e.Key == Key.PageDown) { e.Handled = true; Go(page + 1); }
            else if (e.Key == Key.PageUp) { e.Handled = true; Go(page - 1); }
        }

        /// <summary>Texts are read when a window is built, so changing language builds a new one.</summary>
        void OnLanguage(object s, RoutedEventArgs e)
        {
            if (busy) return;
            SavePlace();
            L.Switch();
            var next = new MainWindow(result ?? path) { WindowStartupLocation = WindowStartupLocation.Manual, Left = Left, Top = Top, Width = Width, Height = Height };
            Application.Current.MainWindow = next;
            next.Show();
            Close();
        }

        // ---- Certificate ----

        void LoadCerts()
        {
            var list = WindowsCerts.Load();
            var old = CertBox.ItemsSource as System.Collections.Generic.List<CertItem>;
            if (old != null && old.Select(c => c.Cert.Thumbprint).SequenceEqual(list.Select(c => c.Cert.Thumbprint))) return;
            var wanted = (CertBox.SelectedItem as CertItem)?.Cert.Thumbprint ?? Settings.Get("certificado");
            CertBox.ItemsSource = list;
            CertBox.SelectedItem = list.FirstOrDefault(c => c.Cert.Thumbprint == wanted) ?? list.FirstOrDefault();
            CertBox.Visibility = list.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (list.Count == 0) Note(L.T("No hay ningún certificado vigente en Windows.", "There is no valid certificate in Windows."), "Bad");
        }

        void OnActivated(object s, EventArgs e) { if (!busy && IsLoaded) { LoadCerts(); Refresh(); } }

        async void OnCert(object s, SelectionChangedEventArgs e)
        {
            if (!(CertBox.SelectedItem is CertItem item)) return;
            Refresh();
            Note(" ", "Muted");
            bool trusted = false;
            await Task.Run(() => Signer.BuildChain(item, false, out _, out trusted));
            if (CertBox.SelectedItem != item) return;
            if (!trusted) Note(L.T("Windows no reconoce a quien lo emitió. La firma puede no tener validez legal.", "Windows does not recognise its issuer. The signature may have no legal value."), "Bad");
            else if (CertItem.IsQualified(item.Cert)) Note(L.T("Cualificado (eIDAS)", "Qualified (eIDAS)"), "Good");
            else Note(L.T("No es un certificado cualificado. Puede que no lo acepten en trámites oficiales.", "Not a qualified certificate. Official procedures may not accept it."), "Muted");
        }

        void Note(string text, string brush)
        {
            if (CertText.Text != text && text.Trim() != "") Motion.Enter(CertText, 0, 5, 1, 260);
            CertText.Text = text;
            CertText.SetResourceReference(TextBlock.ForegroundProperty, brush);
        }

        void OnImport(object s, RoutedEventArgs e)
        {
            var d = new OpenFileDialog { Filter = L.T("Certificado|*.p12;*.pfx", "Certificate|*.p12;*.pfx"), Title = L.T("Importar certificado", "Import certificate") };
            if (d.ShowDialog(this) != true) return;
            // Windows' own wizard handles the password. The list refreshes when this window is active again.
            try { Process.Start(new ProcessStartInfo("rundll32.exe", "cryptext.dll,CryptExtAddPFX " + d.FileName) { UseShellExecute = false }); }
            catch (Exception x) { Say(L.T("No se ha podido abrir el asistente de Windows: ", "Could not open the Windows wizard: ") + x.Message, "Bad"); }
        }

        // ---- Signature image ----

        void OnPickStamp(object s, RoutedEventArgs e)
        {
            var d = new OpenFileDialog { Filter = L.T("Imagen|", "Image|") + string.Join(";", Stamp.Types.Select(t => "*" + t)), Title = L.T("Elegir imagen de firma", "Choose signature image") };
            if (d.ShowDialog(this) == true) UseStamp(d.FileName);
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
            BitmapSource image;
            int turn = 1;
            try
            {
                var frame = BitmapFrame.Create(new MemoryStream(file, false), BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
                try { if ((frame.Metadata as BitmapMetadata)?.GetQuery("System.Photo.Orientation") is ushort o) turn = o; } catch (Exception) { }
                image = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
                double k = Math.Min(1, (double)Stamp.MaxSide / Math.Max(image.PixelWidth, image.PixelHeight));
                if (k < 1) image = new FormatConvertedBitmap(new TransformedBitmap(image, new ScaleTransform(k, k)), PixelFormats.Bgra32, null, 0);
            }
            catch (Exception e) when (!(e is OutOfMemoryException)) { throw Stamp.Unreadable(e); }
            int pw = image.PixelWidth, ph = image.PixelHeight;
            var px = new byte[pw * ph * 4];
            image.CopyPixels(px, pw * 4, 0);
            px = Stamp.Upright(px, ref pw, ref ph, turn);
            image = BitmapSource.Create(pw, ph, 96, 96, PixelFormats.Bgra32, null, px, pw * 4);
            image.Freeze();
            stamp = Stamp.FromBgra(px, pw, ph);
            ShowStampImage(image);
        }

        void ShowStampImage(ImageSource image)
        {
            Motion.Ghost(StampBox, 0, StampImage, StampImage.Source, 0, .92, 260);
            StampImage.Source = stampImage = image;
            if (image != null) Motion.Enter(StampImage, 0, 0, .92, 320);
        }

        /// <summary>The same lines the PDF will carry, in the same places.</summary>
        static ImageSource Picture(TextMark text)
        {
            var all = new DrawingGroup();
            all.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, TextMark.Width, text.Height))));
            var ink = new SolidColorBrush(Color.FromRgb(0x16, 0x18, 0x1D));
            foreach (var l in text.Lines)
            {
                var t = new FormattedText(l.Text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface(new FontFamily("Arial"), FontStyles.Normal, l.Bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal), l.Size, ink, 1);
                all.Children.Add(new GeometryDrawing(ink, null, t.BuildGeometry(new Point(0, l.Y - t.Baseline))));
            }
            var picture = new DrawingImage(all);
            picture.Freeze();
            return picture;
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
            if (Shape == 0) return;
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
        bool sizing;

        void OnMarkDown(object s, MouseButtonEventArgs e)
        {
            if (busy || done) return;
            Mark.Focus();
            from = e.GetPosition(Sheet); x0 = x; y0 = y; w0 = w;
            sizing = e.OriginalSource == Grip;
            Mark.CaptureMouse();
            e.Handled = true;
        }

        void OnMarkMove(object s, MouseEventArgs e)
        {
            if (!Mark.IsMouseCaptured) return;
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

        void OnMarkUp(object s, MouseButtonEventArgs e) => Mark.ReleaseMouseCapture();
        void OnMarkLost(object s, MouseEventArgs e) => SavePlace();

        void OnMarkKey(object s, KeyEventArgs e)
        {
            if (busy || done) return;
            double step = Keyboard.Modifiers == ModifierKeys.Shift ? .05 : .005;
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
                var owner = new WindowInteropHelper(this).Handle;
                var signed = await Task.Run(() =>
                {
                    var r = Signer.Sign(source, item, image, place, owner);
                    FileSwap.Write(target, r);
                    return r;
                });
                done = true;
                result = target;
                Say(target == path ? L.T("Firmado. El original ya es el PDF firmado.", "Signed. The original is now the signed PDF.") : L.T("Firmado como ", "Signed as ") + Path.GetFileName(target), "Good");
                try { view = await OpenView(signed); bytes = null; } catch (Exception) { }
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
            await Render(() => { inking = false; Refresh(); });
            if (id == loadId && inking) { inking = false; Refresh(); }
        }

        void OnReveal(object s, RoutedEventArgs e) => Process.Start("explorer.exe", "/select,\"" + result + "\"");

        void Say(string text, string brush = "Ink")
        {
            if (Status.Text != text && text != "") Motion.Enter(Status, 0, 7, 1, 260);
            Status.Text = text;
            Status.SetResourceReference(TextBlock.ForegroundProperty, brush);
        }

        void Refresh()
        {
            bool open = view != null;
            Motion.Fade(Empty, !open);
            Sheet.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            Motion.Fade(Pager, open, Visibility.Hidden);
            if (open) PageText.Text = L.T($"Página {page + 1} de {view.PageCount}", $"Page {page + 1} of {view.PageCount}");
            Prev.IsEnabled = open && page > 0 && !busy;
            Next.IsEnabled = open && page + 1 < view.PageCount && !busy;
            text = stamp == null && CertBox.SelectedItem is CertItem c0 ? new TextMark(c0.Cert, DateTime.Now) : null;
            var before = MarkImage.Source;
            double height = Mark.ActualHeight;
            object now = stamp != null ? stampImage : (object)(CertBox.SelectedItem as CertItem)?.Cert.Thumbprint;
            bool swap = !Equals(now, marked) && Mark.IsVisible;
            marked = now;
            MarkImage.Source = stamp != null ? stampImage : text != null ? Picture(text) : null;
            Mark.Visibility = open && Shape > 0 && (!done || inking) ? Visibility.Visible : Visibility.Collapsed;
            Motion.Fade(MarkFrame, !done);
            Motion.Fade(Grip, !done);
            Motion.Fade(StampNone, stamp == null);
            Motion.Label(StampPick, stamp == null ? L.T("Elegir imagen", "Choose image") : L.T("Cambiar imagen", "Change image"));
            Motion.Fade(StampDrop, stamp != null);
            foreach (var c in new UIElement[] { CertBox, Replace, StampPick, StampDrop, OpenLink, LanguageLink, UpdateLink }) c.IsEnabled = !busy;
            Motion.Fold(Reveal, done);
            Motion.Label(SignButton, busy ? L.T("Firmando…", "Signing…") : done ? L.T("Abrir otro PDF", "Open another PDF") : L.T("Firmar", "Sign"));
            SignButton.IsEnabled = !busy && (done || open && CertBox.SelectedItem != null);
            if (swap) Motion.Ghost(Mark, 0, MarkImage, before, 0, .94, 260);
            PlaceMark();
            if (swap) { Motion.Enter(MarkImage, 0, 0, .94, 320); Motion.Height(Mark, height); }
        }
    }
}
