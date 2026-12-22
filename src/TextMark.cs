using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using iTextSharp.text.pdf;

namespace Rubrica
{
    /// <summary>Visible signature used when there is no image: who signs, when, and who issued the certificate.</summary>
    public sealed class TextMark
    {
        public struct Line
        {
            public string Text;
            /// <summary>Baseline from the top, font size and text width, in points.</summary>
            public double Y, Size, Width;
            public bool Bold;
        }

        public const double Width = 170;
        public readonly double Height;
        public readonly List<Line> Lines = new List<Line>();

        // Every PDF reader brings Helvetica, so nothing has to be embedded.
        static readonly BaseFont Plain = BaseFont.CreateFont(BaseFont.HELVETICA, BaseFont.WINANSI, BaseFont.NOT_EMBEDDED);
        static readonly BaseFont Strong = BaseFont.CreateFont(BaseFont.HELVETICA_BOLD, BaseFont.WINANSI, BaseFont.NOT_EMBEDDED);
        static BaseFont Font(bool bold) => bold ? Strong : Plain;

        public TextMark(X509Certificate2 cert, DateTime when)
        {
            double y = 1;
            void Add(string text, double size, bool bold)
            {
                y += size * 1.22;
                Lines.Add(new Line { Text = text, Y = y - size * .27, Size = size, Bold = bold, Width = Measure(text, size, bold) });
            }
            Add(L.T("Firmado digitalmente por", "Digitally signed by"), 7.5, false);
            foreach (var part in Wrap(Clean(cert.GetNameInfo(X509NameType.SimpleName, false)), 10.5)) Add(part, 10.5, true);
            Add(L.T("Fecha: ", "Date: ") + when.ToString("dd'/'MM'/'yyyy HH':'mm':'ss", CultureInfo.InvariantCulture) + " " + Offset(when), 7.5, false);
            Add(Cut(L.T("Emisor: ", "Issuer: ") + Clean(cert.GetNameInfo(X509NameType.SimpleName, true)), 7.5), 7.5, false);
            Height = y + 1;
        }

        static string Offset(DateTime when)
        {
            var o = TimeZoneInfo.Local.GetUtcOffset(when);
            return (o < TimeSpan.Zero ? "-" : "+") + o.ToString("hh':'mm", CultureInfo.InvariantCulture);
        }

        static double Measure(string text, double size, bool bold) => Font(bold).GetWidthPoint(text, (float)size);

        static IEnumerable<string> Wrap(string text, double size)
        {
            var line = "";
            foreach (var word in text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var longer = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && Measure(longer, size, true) > Width) 
                {
                    // Spanish certificates read "NAME - ID number": no dash left hanging at the end of the line.
                    yield return line.EndsWith(" -") ? line.Substring(0, line.Length - 2) : line;
                    line = word;
                }
                else line = longer;
                while (Measure(line, size, true) > Width)
                {
                    int n = line.Length - 1;
                    while (n > 1 && Measure(line.Substring(0, n), size, true) > Width) n--;
                    yield return line.Substring(0, n);
                    line = line.Substring(n);
                }
            }
            yield return line;
        }

        static string Cut(string text, double size)
        {
            if (Measure(text, size, false) <= Width) return text;
            while (text.Length > 1 && Measure(text + "…", size, false) > Width) text = text.Substring(0, text.Length - 1);
            return text.TrimEnd() + "…";
        }

        // Letters of other European alphabets that Helvetica's Western set lacks.
        const string From = "ĄąĆćĘęŁłŃńŚśŹźŻżĂăȘșȚțŞşŢţČčĎďĚěŇňŘřŤťŮůŐőŰűĞğİıĐđĀāĒēĪīŪūĢģĶķĻļŅņĖėĮįŲųĹĺĽľŔŕĠġĦħĊċ";
        const string To = "AaCcEeLlNnSsZzZzAaSsTtSsTtCcDdEeNnRrTtUuOoUuGgIiDdAaEeIiUuGgKkLlNnEeIiUuLlLlRrGgHhCc";
        static string Clean(string text) => new string((text ?? "").Select(c =>
        {
            if (c >= ' ' && c <= '~' || c >= '\u00A1' && c <= '\u00FF' || "€‚ƒ„…†‡ˆ‰Š‹ŒŽ‘’“”•–—˜™š›œžŸ".IndexOf(c) >= 0) return c;
            int i = From.IndexOf(c);
            return i >= 0 ? To[i] : char.IsWhiteSpace(c) ? ' ' : '?';
        }).ToArray());

        internal void Draw(PdfTemplate layer)
        {
            double k = Math.Min(layer.Width / Width, layer.Height / Height);
            layer.BeginText();
            layer.SetRGBColorFill(0x16, 0x18, 0x1D);
            foreach (var l in Lines)
            {
                layer.SetFontAndSize(Font(l.Bold), (float)(l.Size * k));
                layer.SetTextMatrix(0, (float)(layer.Height - l.Y * k));
                layer.ShowText(l.Text);
            }
            layer.EndText();
        }
    }
}
