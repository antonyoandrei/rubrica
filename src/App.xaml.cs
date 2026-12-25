using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace Rubrica
{
    public partial class App : Application
    {
        public static bool Dark { get; private set; }

        static App()
        {
            AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
            {
                var name = new AssemblyName(e.Name).Name;
                using (var packed = typeof(App).Assembly.GetManifestResourceStream(name + ".gz"))
                {
                    if (packed == null) return null;
                    lock (loaded)
                    {
                        if (loaded.TryGetValue(name, out var ready)) return ready;
                        using (var zip = new GZipStream(packed, CompressionMode.Decompress))
                        using (var raw = new MemoryStream())
                        {
                            zip.CopyTo(raw);
                            return loaded[name] = Assembly.Load(raw.ToArray());
                        }
                    }
                }
            };
        }
        static readonly Dictionary<string, Assembly> loaded = new Dictionary<string, Assembly>();

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            Dark = WindowsIsDark();
            Paint();
            new MainWindow(e.Args.FirstOrDefault()).Show();
        }

        static bool WindowsIsDark()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                return k?.GetValue("AppsUseLightTheme") is int light && light == 0;
        }

        /// <summary>True when Windows changed theme since the last look.</summary>
        public static bool ThemeChanged()
        {
            bool now = WindowsIsDark();
            if (now == Dark) return false;
            Dark = now;
            return true;
        }

        public void Paint()
        {
            Set("Panel", "#FFFFFF", "#1E2024");
            Set("Desk", "#E9ECF0", "#141518");
            Set("Field", "#FFFFFF", "#292C31");
            Set("Line", "#CDD2DA", "#42464E");
            Set("Ink", "#16181D", "#F0F1F3");
            Set("Muted", "#5C6370", "#A3A9B4");
            Set("Accent", "#1D45C4", "#8EA8FF");
            Set("OnAccent", "#FFFFFF", "#0D1533");
            Set("Bad", "#B3261E", "#FF9C94");
            Set("Good", "#17693A", "#7FD6A0");
        }

        void Set(string key, string light, string dark)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(Dark ? dark : light));
            brush.Freeze();
            Resources[key] = brush;
        }
    }
}
