using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Rubrica
{
    static class Settings
    {
        static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Rubrica");
        static readonly string Ini = Path.Combine(Dir, "ajustes.ini");
        /// <summary>Copy of the signature image as it was chosen: despite its name it can be of any type.</summary>
        public static readonly string StampFile = Path.Combine(Dir, "firma.png");
        static readonly Dictionary<string, string> values = Read();

        static Dictionary<string, string> Read()
        {
            var d = new Dictionary<string, string>();
            try
            {
                if (File.Exists(Ini))
                    foreach (var line in File.ReadAllLines(Ini))
                    {
                        int i = line.IndexOf('=');
                        if (i > 0) d[line.Substring(0, i)] = line.Substring(i + 1);
                    }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            return d;
        }

        public static string Get(string key) => values.TryGetValue(key, out var v) ? v : null;
        public static double Get(string key, double fallback) =>
            double.TryParse(Get(key), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v >= 0 && v <= 1 ? v : fallback;
        public static void Set(string key, object value) => values[key] = Convert.ToString(value, CultureInfo.InvariantCulture);

        public static void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                var lines = new List<string>();
                foreach (var p in values) lines.Add(p.Key + "=" + p.Value);
                File.WriteAllLines(Ini, lines);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }

        public static void SaveStamp(byte[] image)
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllBytes(StampFile, image);
        }
    }
}
