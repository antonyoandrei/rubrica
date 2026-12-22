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
        double x, y, w; // fractions of the displayed page
        bool busy, done;
        string result;
        readonly DispatcherTimer resize = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };

        public MainWindow(string file)
        {
            InitializeComponent();
            x = Settings.Get("x", .62); y = Settings.Get("y", .82); w = Settings.Get("w", .28);
            Replace.IsChecked = Settings.Get("sustituir") != "no";
            resize.Tick += async (s, e) => { resize.Stop(); await Render(); };
            LoadCerts();
            if (File.Exists(Settings.StampFile))
                try { ShowStamp(File.ReadAllBytes(Settings.StampFile)); } catch (Exception) { }
            Refresh();
            SourceInitialized += (s, e) =>
            {
                int dark = App.Dark ? 1 : 0;
                DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref dark, 4);
            };
            Loaded += async (s, e) => { if (file != null) await Load(file); };
            Closing += (s, e) => { if (busy) e.Cancel = true; else SavePlace(); };
        }

        // ---- Document ----

        async Task Load(string file)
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
                path = file; bytes = data; stamped = time; view = pdf; page = 0; done = false; result = null;
                FileText.Text = Path.GetFileName(file);
                FileText.ToolTip = file;
                PriorText.Text = prior == 1 ? L.T("Ya tiene 1 firma, se conserva", "Already has 1 signature, which is kept") : L.T($"Ya tiene {prior} firmas, se conservan", $"Already has {prior} signatures, which are kept");
                PriorText.Visibility = prior > 0 ? Visibility.Visible : Visibility.Collapsed;
                Say("");
                Refresh();
                await Render();
            }
            catch (SignException e) { if (id == loadId) Say(e.Message, "Bad"); }
            catch (Exception e) { if (id == loadId) Say(L.T("No se puede abrir ese PDF: ", "Cannot open that PDF: ") + e.Message.Trim(), "Bad"); }
        }

        static async Task<WinPdf.PdfDocument> OpenView(byte[] data) =>
            await WinPdf.PdfDocument.LoadFromStreamAsync(new MemoryStream(data, false).AsRandomAccessStream());

        async Task Render()
        {
            if (view == null) return;
            int id = ++renderId;
            using (var p = view.GetPage((uint)page))
            {
                pageW = p.Size.Width; pageH = p.Size.Height;
                Arrange();
                double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
                var options = new WinPdf.PdfPageRenderOptions
                {
                    DestinationWidth = (uint)Math.Max(1, Math.Round(Sheet.Width * dpi)),
                    DestinationHeight = (uint)Math.Max(1, Math.Round(Sheet.Height * dpi)),
                    BitmapEncoderId = Windows.Graphics.Imaging.BitmapEncoder.BmpEncoderId
                };
                using (var buffer = new MemoryStream())
                {
                    try { await p.RenderToStreamAsync(buffer.AsRandomAccessStream(), options); }
                    catch (Exception e) { if (id == renderId) Say(L.T("No se puede mostrar la página: ", "Cannot show the page: ") + e.Message.Trim(), "Bad"); return; }
                    if (id != renderId) return;
                    buffer.Position = 0;
                    PageImage.Source = Decode(buffer);
                }
            }
        }

        static BitmapSource Decode(Stream s)
        {
            var frame = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            frame.Freeze();
            return frame;
        }

        void Arrange()
        {
            if (view == null || Desk.ActualWidth < 10 || Desk.ActualHeight < 10) return;
            double k = Math.Min(Desk.ActualWidth / pageW, Desk.ActualHeight / pageH);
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
        void OnWheel(object s, MouseWheelEventArgs e) => Go(page - Math.Sign(e.Delta));

        async void OnOpen(object s, RoutedEventArgs e) => await PickPdf();
        async Task PickPdf()
        {
            var d = new OpenFileDialog { Filter = "PDF|*.pdf", Title = L.T("Abrir PDF", "Open PDF") };
            if (d.ShowDialog(this) == true) await Load(d.FileName);
        }

        static string Dropped(DragEventArgs e) =>
            (e.Data.GetData(DataFormats.FileDrop) as string[])?.FirstOrDefault(f =>
                f.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".png", StringComparison.OrdinalIgnoreCase));

        void OnDragOver(object s, DragEventArgs e)
        {
            e.Effects = !busy && Dropped(e) != null ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        async void OnDrop(object s, DragEventArgs e)
        {
            var file = Dropped(e);
            if (file == null || busy) return;
            if (file.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) UseStamp(file);
            else await Load(file);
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
            var d = new OpenFileDialog { Filter = "PNG|*.png", Title = L.T("Elegir imagen de firma", "Choose signature image") };
            if (d.ShowDialog(this) == true) UseStamp(d.FileName);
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
            BitmapSource image = Decode(new MemoryStream(png, false));
            image = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            // Beyond this size extra pixels only make every signed PDF heavier.
            double k = Math.Min(1, 1600.0 / Math.Max(image.PixelWidth, image.PixelHeight));
            if (k < 1) image = new FormatConvertedBitmap(new TransformedBitmap(image, new ScaleTransform(k, k)), PixelFormats.Bgra32, null, 0);
            int pw = image.PixelWidth, ph = image.PixelHeight;
            var px = new byte[pw * ph * 4];
            image.CopyPixels(px, pw * 4, 0);
            var next = new Stamp { Width = pw, Height = ph, Rgb = new byte[pw * ph * 3], Alpha = new byte[pw * ph] };
            for (int i = 0, c = 0, a = 0; i < px.Length; i += 4)
            {
                next.Rgb[c++] = px[i + 2]; next.Rgb[c++] = px[i + 1]; next.Rgb[c++] = px[i];
                next.Alpha[a++] = px[i + 3];
            }
            image.Freeze();
            stamp = next;
            StampImage.Source = MarkImage.Source = image;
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
            if (stamp == null) return;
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
            if (busy) return;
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
            if (busy) return;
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
            finally { busy = false; Refresh(); }
            if (done) { await Render(); SignButton.Focus(); }
        }

        void OnReveal(object s, RoutedEventArgs e) => Process.Start("explorer.exe", "/select,\"" + result + "\"");

        void Say(string text, string brush = "Ink")
        {
            Status.Text = text;
            Status.SetResourceReference(TextBlock.ForegroundProperty, brush);
        }

        void Refresh()
        {
            bool open = view != null;
            Empty.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
            Sheet.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            Pager.Visibility = open ? Visibility.Visible : Visibility.Hidden;
            if (open) PageText.Text = L.T($"Página {page + 1} de {view.PageCount}", $"Page {page + 1} of {view.PageCount}");
            Prev.IsEnabled = open && page > 0 && !busy;
            Next.IsEnabled = open && page + 1 < view.PageCount && !busy;
            Mark.Visibility = open && stamp != null && !done ? Visibility.Visible : Visibility.Collapsed;
            StampNone.Visibility = stamp == null ? Visibility.Visible : Visibility.Collapsed;
            StampPick.Content = stamp == null ? L.T("Elegir PNG", "Choose PNG") : L.T("Cambiar PNG", "Change PNG");
            StampDrop.Visibility = stamp == null ? Visibility.Collapsed : Visibility.Visible;
            foreach (var c in new UIElement[] { CertBox, Replace, StampPick, StampDrop, OpenLink, LanguageLink }) c.IsEnabled = !busy;
            Reveal.Visibility = done ? Visibility.Visible : Visibility.Collapsed;
            SignButton.Content = busy ? L.T("Firmando…", "Signing…") : done ? L.T("Abrir otro PDF", "Open another PDF") : L.T("Firmar", "Sign");
            SignButton.IsEnabled = !busy && (done || open && CertBox.SelectedItem != null);
            PlaceMark();
        }
    }
}
