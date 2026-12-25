using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace Rubrica
{
    /// <summary>
    /// Every movement of the window. They run on WPF's render thread and none delays the work.
    /// They stop when Windows has animation effects off or there is no graphics acceleration.
    /// </summary>
    static class Motion
    {
        public static bool On => SystemParameters.ClientAreaAnimation && RenderCapability.Tier >> 16 > 0;
        public static readonly Duration Quick = On ? Ms(160) : new Duration(TimeSpan.Zero);
        public static readonly PopupAnimation Popup = On ? PopupAnimation.Fade : PopupAnimation.None;
        static readonly IEasingFunction Out = new QuinticEase(), InOut = new CubicEase { EasingMode = EasingMode.EaseInOut };

        static Duration Ms(double ms) => new Duration(TimeSpan.FromMilliseconds(ms));
        static DoubleAnimation Step(double? from, double to, double ms, bool hold = false) =>
            new DoubleAnimation { From = from, To = to, Duration = Ms(ms), EasingFunction = Out, FillBehavior = hold ? FillBehavior.HoldEnd : FillBehavior.Stop };

        /// <summary>Brings new content to its place from an offset.</summary>
        public static void Enter(FrameworkElement e, double dx, double dy, double scale, double ms)
        {
            if (e == null || !On) return;
            var size = new ScaleTransform(); var move = new TranslateTransform();
            e.RenderTransformOrigin = new Point(.5, .5);
            e.RenderTransform = new TransformGroup { Children = { size, move } };
            if (scale != 1) { size.BeginAnimation(ScaleTransform.ScaleXProperty, Step(scale, 1, ms)); size.BeginAnimation(ScaleTransform.ScaleYProperty, Step(scale, 1, ms)); }
            if (dx != 0) move.BeginAnimation(TranslateTransform.XProperty, Step(dx, 0, ms));
            if (dy != 0) move.BeginAnimation(TranslateTransform.YProperty, Step(dy, 0, ms));
            e.BeginAnimation(UIElement.OpacityProperty, Step(0, 1, ms * .8));
        }

        /// <summary>Leaves a copy of the previous picture fading out behind the new one.</summary>
        public static void Ghost(Panel host, int index, Image of, ImageSource old, double dx, double scale, double ms)
        {
            if (old == null || !On || of.ActualWidth < 1) return;
            var ghost = new Image
            {
                Source = old, Width = of.ActualWidth, Height = of.ActualHeight, Stretch = of.Stretch, IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, RenderTransformOrigin = new Point(.5, .5)
            };
            var size = new ScaleTransform(); var move = new TranslateTransform();
            ghost.RenderTransform = new TransformGroup { Children = { size, move } };
            host.Children.Insert(index, ghost);
            size.BeginAnimation(ScaleTransform.ScaleXProperty, Step(1, scale, ms, true)); size.BeginAnimation(ScaleTransform.ScaleYProperty, Step(1, scale, ms, true));
            move.BeginAnimation(TranslateTransform.XProperty, Step(0, dx, ms, true));
            var fade = Step(1, 0, ms * .7, true);
            fade.Completed += (s, a) => host.Children.Remove(ghost);
            ghost.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        /// <summary>Shows or hides in place. The first call sets the state without moving.</summary>
        public static void Fade(FrameworkElement e, bool show, Visibility hidden = Visibility.Collapsed)
        {
            if (e.Tag is bool was && was == show) return;
            bool first = e.Tag == null;
            e.Tag = show;
            if (first || !On)
            {
                e.BeginAnimation(UIElement.OpacityProperty, null);
                e.Visibility = show ? Visibility.Visible : hidden;
                return;
            }
            var a = Step(e.Visibility == Visibility.Visible ? (double?)null : 0, show ? 1 : 0, show ? 260 : 150, true);
            e.Visibility = Visibility.Visible;
            if (!show) a.Completed += (s, x) => { if (e.Tag is false) e.Visibility = hidden; };
            e.BeginAnimation(UIElement.OpacityProperty, a);
        }

        /// <summary>Like Fade, for lines that push what is around them: the space opens and closes too.</summary>
        public static void Fold(FrameworkElement e, bool show)
        {
            bool moves = On && e.Tag is bool was && was != show;
            double from = e.Visibility == Visibility.Visible ? e.ActualHeight : 0;
            Fade(e, show);
            if (!moves) return;
            double to = 0;
            if (show)
            {
                e.BeginAnimation(FrameworkElement.HeightProperty, null);
                e.Measure(new Size((e.Parent as FrameworkElement)?.ActualWidth ?? double.PositiveInfinity, double.PositiveInfinity));
                to = Math.Max(0, e.DesiredSize.Height - e.Margin.Top - e.Margin.Bottom);
            }
            e.BeginAnimation(FrameworkElement.HeightProperty, Step(from, to, show ? 260 : 150));
        }

        /// <summary>Changes a button's label, moving only the text.</summary>
        public static void Label(Button b, string text)
        {
            if (Equals(b.Content, text)) return;
            b.Content = text;
            Enter(b.Template?.FindName("label", b) as FrameworkElement, 0, 7, 1, 260);
        }

        /// <summary>Moves to a new height without touching the real value.</summary>
        public static void Height(FrameworkElement e, double from)
        {
            if (On && from > 0 && e.Height > 0) e.BeginAnimation(FrameworkElement.HeightProperty, Step(from, e.Height, 320));
        }

        /// <summary>Holds an element at a size and opacity until the next call.</summary>
        public static void Rest(FrameworkElement e, double scale, double opacity)
        {
            if (!(e.RenderTransform is ScaleTransform size) || size.IsFrozen)
            {
                e.RenderTransform = size = new ScaleTransform();
                e.RenderTransformOrigin = new Point(.5, .5);
            }
            double ms = On ? 260 : 0;
            size.BeginAnimation(ScaleTransform.ScaleXProperty, Step(null, scale, ms, true)); size.BeginAnimation(ScaleTransform.ScaleYProperty, Step(null, scale, ms, true));
            e.BeginAnimation(UIElement.OpacityProperty, Step(null, opacity, ms, true));
        }

        /// <summary>Draws from left to right, like a pen.</summary>
        public static Task Ink(FrameworkElement e) => Sweep(e, false, 750);

        static Task Sweep(FrameworkElement e, bool away, double ms)
        {
            var end = new TaskCompletionSource<bool>();
            double w = e.ActualWidth, h = e.ActualHeight;
            if (!On || w < 1) { end.SetResult(true); return end.Task; }
            var none = new Rect(away ? w : 0, 0, 0, h); var all = new Rect(0, 0, w, h);
            var clip = new RectangleGeometry(away ? all : none);
            e.Clip = clip;
            var a = new RectAnimation(away ? all : none, away ? none : all, Ms(ms)) { EasingFunction = InOut };
            a.Completed += (s, x) => { if (!away) e.Clip = null; end.TrySetResult(true); };
            clip.BeginAnimation(RectangleGeometry.RectProperty, a);
            return end.Task;
        }

        /// <summary>Applies a change of colours under a picture of the old ones, which leaves like a curtain.</summary>
        public static async void Curtain(Grid root, Action change)
        {
            if (!On || !root.IsVisible || root.ActualWidth < 1) { change(); return; }
            var dpi = VisualTreeHelper.GetDpi(root);
            var shot = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * dpi.DpiScaleX), (int)Math.Ceiling(root.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            shot.Render(root);
            shot.Freeze();
            var cover = new Image { Source = shot, Stretch = Stretch.Fill, Width = root.ActualWidth, Height = root.ActualHeight, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
            Grid.SetColumnSpan(cover, Math.Max(1, root.ColumnDefinitions.Count));
            root.Children.Add(cover);
            root.UpdateLayout();
            change();
            await Sweep(cover, true, 620);
            root.Children.Remove(cover);
        }
    }
}
