using System;
using System.Globalization;
using System.Linq;

namespace Rubrica
{
    /// <summary>Interface language. Both versions of each text sit together where they are used.</summary>
    public static class L
    {
        public static bool Spanish { get; private set; } = Detect();
        public static string T(string es, string en) => Spanish ? es : en;

        static bool Detect()
        {
            var saved = Settings.Get("idioma");
            if (saved == "es" || saved == "en") return saved == "es";
#if NETFRAMEWORK
            var system = CultureInfo.CurrentUICulture.Name;
#else
            // The Linux build carries no culture data, so it reads the locale itself.
            var system = new[] { "LANGUAGE", "LC_ALL", "LC_MESSAGES", "LANG" }
                .Select(Environment.GetEnvironmentVariable).FirstOrDefault(v => !string.IsNullOrEmpty(v)) ?? "";
#endif
            var code = system.Split('-', '_', '.', ':', '@')[0].ToLowerInvariant();
            return new[] { "es", "ca", "gl", "eu" }.Contains(code);
        }

        public static void Switch()
        {
            Spanish = !Spanish;
            Settings.Set("idioma", Spanish ? "es" : "en");
            Settings.Save();
        }

        static readonly string[] Es = { "ene", "feb", "mar", "abr", "may", "jun", "jul", "ago", "sept", "oct", "nov", "dic" };
        static readonly string[] En = { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" };
        public static string Date(DateTime d) =>
            d.Day.ToString(CultureInfo.InvariantCulture) + " " + (Spanish ? Es : En)[d.Month - 1] + " " + d.Year.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>{r:T 'español','English'} in XAML.</summary>
#if NETFRAMEWORK
    [System.Windows.Markup.MarkupExtensionReturnType(typeof(string))]
    public sealed class TExtension : System.Windows.Markup.MarkupExtension
#else
    public sealed class TExtension : Avalonia.Markup.Xaml.MarkupExtension
#endif
    {
        readonly string es, en;
        public TExtension(string es, string en) { this.es = es; this.en = en; }
        public override object ProvideValue(IServiceProvider services) => L.T(es, en);
    }
}
