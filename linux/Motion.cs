using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Rubrica
{
    /// <summary>
    /// Every movement of the window, the same ones as on Windows. Each runs with the screen's own frames and none delays the work.
    /// They stop when the desktop has animations off.
    /// </summary>
    static class Motion
    {
        public static bool On { get; private set; } = true;

        /// <summary>GNOME, Cinnamon and most GTK desktops keep the choice here. Without an answer, animations stay on.</summary>
        public static async Task Ask(Window window)
        {
            window.Classes.Set("motion", On);
            try
            {
                var start = new ProcessStartInfo("gsettings", "get org.gnome.desktop.interface enable-animations") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
                using var p = await Task.Run(() => Process.Start(start));
                On = (await p.StandardOutput.ReadToEndAsync()).Trim() != "false";
                window.Classes.Set("motion", On);
            }
            catch (Exception) { }
        }

        sealed class Tracks : Dictionary<string, object> { }
        static readonly ConditionalWeakTable<Visual, Tracks> running = new ConditionalWeakTable<Visual, Tracks>();

        static double Out(double t) => 1 - Math.Pow(1 - t, 5);
        static double InOut(double t) => t < .5 ? 4 * t * t * t : 1 - Math.Pow(2 - 2 * t, 3) / 2;

        /// <summary>One movement per element and name: a new one replaces the one in progress.</summary>
        static void Run(Visual e, string name, double ms, Func<double, double> ease, Action<double> step, Action end = null)
        {
            var tracks = running.GetOrCreateValue(e);
            var me = new object();
            tracks[name] = me;
            var top = TopLevel.GetTopLevel(e);
            if (!On || top == null) { step(1); end?.Invoke(); return; }
            TimeSpan? first = null;
            void Frame(TimeSpan now)
            {
                if (tracks[name] != me) return;
                first ??= now;
                double t = Math.Min(1, (now - first.Value).TotalMilliseconds / ms);
                step(ease(t));
                if (t < 1) top.RequestAnimationFrame(Frame);
                else end?.Invoke();
            }
            step(0);
            top.RequestAnimationFrame(Frame);
        }
        static void Stop(Visual e, string name) => running.GetOrCreateValue(e)[name] = null;

        static double Mix(double a, double b, double t) => a + (b - a) * t;
        static void Pose(Visual e, double dx, double dy, double scale) =>
            e.RenderTransform = dx == 0 && dy == 0 && scale == 1 ? null : new MatrixTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(dx, dy));

        /// <summary>Brings new content to its place from an offset.</summary>
        public static void Enter(Control e, double dx, double dy, double scale, double ms)
        {
            if (e == null || !On) return;
            Run(e, "enter", ms, Out, t =>
            {
                Pose(e, Mix(dx, 0, t), Mix(dy, 0, t), Mix(scale, 1, t));
                e.Opacity = Math.Min(1, t * 1.15);
            });
        }

        /// <summary>Leaves a copy of the previous picture fading out behind the new one.</summary>
        public static void Ghost(Panel host, Image of, IImage old, double dx, double scale, double ms, Action gone = null)
        {
            if (old == null || !On || of.Bounds.Width < 1) { gone?.Invoke(); return; }
            var ghost = new Image
            {
                Source = old, Width = of.Bounds.Width, Height = of.Bounds.Height, Stretch = of.Stretch, IsHitTestVisible = false,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            };
            host.Children.Insert(0, ghost);
            Run(ghost, "leave", ms, Out, t => { Pose(ghost, dx * t, 0, Mix(1, scale, t)); ghost.Opacity = 1 - t; },
                () => { host.Children.Remove(ghost); ghost.Source = null; gone?.Invoke(); });
        }

        /// <summary>Shows or hides in place. The first call sets the state without moving.</summary>
        public static void Fade(Control e, bool show)
        {
            if (e.Tag is bool was && was == show) return;
            bool first = e.Tag == null;
            e.Tag = show;
            double from = e.IsVisible ? e.Opacity : 0;
            if (first || !On) { Stop(e, "fade"); e.IsVisible = show; e.Opacity = 1; return; }
            e.IsVisible = true;
            Run(e, "fade", show ? 260 : 150, Out, t => e.Opacity = Mix(from, show ? 1 : 0, t), () => e.IsVisible = show);
        }

        /// <summary>Like Fade, for lines that push what is around them: the space opens and closes too.</summary>
        public static void Fold(Control e, bool show)
        {
            bool moves = On && e.Tag is bool was && was != show;
            double from = e.IsVisible ? e.Bounds.Height : 0;
            Fade(e, show);
            if (!moves) return;
            double to = 0;
            if (show)
            {
                e.Height = double.NaN;
                e.Measure(new Size((e.Parent as Control)?.Bounds.Width ?? double.PositiveInfinity, double.PositiveInfinity));
                to = Math.Max(0, e.DesiredSize.Height - e.Margin.Top - e.Margin.Bottom);
            }
            Run(e, "fold", show ? 260 : 150, Out, t => e.Height = Mix(from, to, t), () => e.Height = double.NaN);
        }

        /// <summary>Changes a button's label, moving only the text.</summary>
        public static void Label(Button b, string text)
        {
            if (Equals(b.Content, text)) return;
            b.Content = text;
            foreach (var part in b.GetVisualDescendants())
                if (part is Control c && c.Name is "PART_ContentPresenter" or "t") { Enter((Control)part, 0, 7, 1, 260); break; }
        }

        /// <summary>Moves to a new height. A drag in progress wins.</summary>
        public static void Height(Control e, double from)
        {
            double to = e.Height;
            if (On && from > 0 && to > 0) Run(e, "height", 320, Out, t => e.Height = Mix(from, to, t));
        }
        public static void Settle(Control e) => Stop(e, "height");

        /// <summary>Holds an element at a size and opacity until the next call.</summary>
        public static void Rest(Control e, double scale, double opacity)
        {
            double was = (e.RenderTransform as MatrixTransform)?.Matrix.M11 ?? 1, seen = e.Opacity;
            Run(e, "rest", 260, Out, t => { Pose(e, 0, 0, Mix(was, scale, t)); e.Opacity = Mix(seen, opacity, t); });
        }

        /// <summary>Draws from left to right, like a pen.</summary>
        public static Task Ink(Control e) => Sweep(e, false, 750);

        static Task Sweep(Control e, bool away, double ms)
        {
            var end = new TaskCompletionSource();
            double w = e.Bounds.Width, h = e.Bounds.Height;
            if (w < 1) w = e.Width;
            if (h < 1) h = e.Height;
            Run(e, "sweep", ms, InOut, t => e.Clip = new RectangleGeometry(away ? new Rect(w * t, 0, w * (1 - t), h) : new Rect(0, 0, w * t, h)),
                () => { if (!away) e.Clip = null; end.TrySetResult(); });
            return end.Task;
        }

        /// <summary>Applies a change of colours under a picture of the old ones, which leaves like a curtain.</summary>
        public static async void Curtain(Window window, Grid root, Action change)
        {
            if (!On || !window.IsVisible || root.Bounds.Width < 1) { change(); return; }
            double k = window.RenderScaling;
            var shot = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(root.Bounds.Width * k), (int)Math.Ceiling(root.Bounds.Height * k)), new Vector(96 * k, 96 * k));
            shot.Render(root);
            var cover = new Image { Source = shot, Stretch = Stretch.Fill, Width = root.Bounds.Width, Height = root.Bounds.Height, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top, IsHitTestVisible = false };
            Grid.SetColumnSpan(cover, Math.Max(1, root.ColumnDefinitions.Count));
            root.Children.Add(cover);
            change();
            await Sweep(cover, true, 620);
            root.Children.Remove(cover);
            cover.Source = null;
            shot.Dispose();
        }
    }
}
