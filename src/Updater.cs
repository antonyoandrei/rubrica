using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
#if !NETFRAMEWORK
using System.Formats.Tar;
using System.IO.Compression;
#endif

namespace Rubrica
{
    /// <summary>Looks for a newer version on GitHub each time the app opens. Everything is checked against the
    /// SHA-256 that GitHub publishes before it is used. "actualizar=no" in ajustes.ini turns it off.</summary>
    static class Updater
    {
        const string Latest = "https://api.github.com/repos/antonyoandrei/rubrica/releases/latest";
        const string Page = "https://github.com/antonyoandrei/rubrica/releases/latest";
        const string Files = "https://github.com/antonyoandrei/rubrica/releases/download/";
        const long MaxSize = 200 << 20;

        /// <summary>What is left for the user to do.</summary>
        public enum Step { None, Restart, Install, Download }
        public static Step Next { get; private set; }
        public static Version Found { get; private set; }

        static readonly Version Current = typeof(Updater).Assembly.GetName().Version;
#if NETFRAMEWORK
        static readonly string Exe = typeof(Updater).Assembly.Location;
#else
        static readonly string Exe = Environment.ProcessPath;
        static bool FromPackage => Folder == "/usr/lib/rubrica";
        static readonly string Staged = Path.Combine(Folder, "actualizacion");
#endif
        static string Folder => Path.GetDirectoryName(Exe);
        static Uri asset;
        static string digest;
        static Task search;

        /// <summary>Runs once, even if the window is built again to change language.</summary>
        public static Task Search() => search ?? (search = Task.Run(Run));

        static async Task Run()
        {
            try
            {
                if (Settings.Get("actualizar") == "no") return;
#if NETFRAMEWORK
                // Microsoft Store updates its own copy.
                int n = 0;
                if (GetCurrentPackageFullName(ref n, null) != 15700) return;
#endif
                CleanUp();
                if (!await Look()) return;
#if !NETFRAMEWORK
                if (FromPackage) { Next = Step.Install; return; }
#endif
                try { await Fetch(); Next = Step.Restart; }
                catch (Exception e) when (e is UnauthorizedAccessException || e is IOException) { Next = Step.Download; }
            }
            catch (Exception) { } // No connection, or GitHub does not answer: it will be tried next time.
        }

        static HttpClient Client()
        {
            var c = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("Rubrica");
            return c;
        }

        static async Task<bool> Look()
        {
            XElement release;
            using (var web = Client())
            {
                web.Timeout = TimeSpan.FromSeconds(20);
                var json = await web.GetByteArrayAsync(Latest);
                using (var r = JsonReaderWriterFactory.CreateJsonReader(json, XmlDictionaryReaderQuotas.Max)) release = XElement.Load(r);
            }
            var tag = (string)release.Element("tag_name") ?? "";
            if (!Version.TryParse(tag.TrimStart('v'), out var version) || version.Build < 0) return false;
            if (version <= new Version(Current.Major, Current.Minor, Current.Build)) return false;
#if NETFRAMEWORK
            var name = "Rubrica.exe";
#else
            var name = FromPackage ? $"rubrica_{version}_amd64.deb" : $"rubrica-{version}-linux-x64.tar.gz";
#endif
            var file = release.Element("assets")?.Elements().FirstOrDefault(a => (string)a.Element("name") == name);
            var url = (string)file?.Element("browser_download_url") ?? "";
            digest = (string)file?.Element("digest") ?? "";
            if (!url.StartsWith(Files, StringComparison.Ordinal) || !digest.StartsWith("sha256:", StringComparison.Ordinal)) return false;
            asset = new Uri(url);
            Found = version;
            return true;
        }

        /// <summary>Saves the download as a file that nobody else has, and deletes it if it is not the published one.</summary>
        static async Task Save(string target)
        {
            try
            {
                using (var web = Client())
                using (var answer = await web.GetAsync(asset, HttpCompletionOption.ResponseHeadersRead))
                using (var from = await answer.EnsureSuccessStatusCode().Content.ReadAsStreamAsync())
                using (var to = new FileStream(target, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                using (var sha = SHA256.Create())
                {
                    var part = new byte[81920];
                    for (int n; (n = await from.ReadAsync(part, 0, part.Length)) > 0;)
                    {
                        to.Write(part, 0, n);
                        if (to.Length > MaxSize) throw new InvalidDataException();
                    }
                    to.Flush(true);
                    to.Position = 0;
                    var got = "sha256:" + string.Concat(sha.ComputeHash(to).Select(b => b.ToString("x2")));
                    if (!got.Equals(digest, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
                }
            }
            catch (Exception) { Remove(target); throw; }
        }

        static string Temp() => Path.Combine(Folder, "~rubrica-" + Guid.NewGuid().ToString("N") + ".tmp");
        static void Remove(string file) { try { File.Delete(file); } catch (Exception) { } }

        /// <summary>Leftovers of the previous version and of downloads cut short.</summary>
        static void CleanUp()
        {
            Remove(Exe + ".anterior");
            try
            {
                foreach (var f in Directory.GetFiles(Folder, "~rubrica-*.tmp"))
                    if (File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-1)) Remove(f);
            }
            catch (Exception) { }
        }

        static void OpenPage()
        {
#if NETFRAMEWORK
            Process.Start(new ProcessStartInfo(Page) { UseShellExecute = true })?.Dispose();
#else
            Process.Start("xdg-open", Page)?.Dispose();
#endif
        }

#if NETFRAMEWORK
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern int GetCurrentPackageFullName(ref int length, System.Text.StringBuilder name);

        /// <summary>Windows lets a running program be renamed, so the new one takes its place at once.</summary>
        static async Task Fetch()
        {
            var temp = Temp();
            await Save(temp);
            try
            {
                if (!Version.TryParse(FileVersionInfo.GetVersionInfo(temp).FileVersion, out var v) || v < Found) throw new InvalidDataException();
                File.Move(Exe, Exe + ".anterior");
                try { File.Move(temp, Exe); }
                catch (Exception) { File.Move(Exe + ".anterior", Exe); throw; }
            }
            finally { Remove(temp); }
        }

        /// <summary>Returns whether this window has to close.</summary>
        public static bool Act(string pdf)
        {
            if (Next == Step.Download) { OpenPage(); return false; }
            Process.Start(new ProcessStartInfo(Exe, pdf == null ? "" : "\"" + pdf + "\"") { UseShellExecute = false })?.Dispose();
            return true;
        }
#else
        /// <summary>The program reads itself from disk while it runs, so the new files wait in a folder until it is closed.</summary>
        static async Task Fetch()
        {
            var temp = Temp();
            var dir = temp + ".d";
            await Save(temp);
            try
            {
                Directory.CreateDirectory(dir);
                using (var file = File.OpenRead(temp))
                using (var zip = new GZipStream(file, CompressionMode.Decompress))
                using (var tar = new TarReader(zip))
                    while (tar.GetNextEntry() is TarEntry e)
                        if (e.EntryType is TarEntryType.RegularFile or TarEntryType.V7RegularFile)
                            e.ExtractToFile(Path.Combine(dir, Path.GetFileName(e.Name)), false);
                if (!File.Exists(Path.Combine(dir, "rubrica"))) throw new InvalidDataException();
                if (Directory.Exists(Staged)) Directory.Delete(Staged, true);
                Directory.Move(dir, Staged);
            }
            finally
            {
                Remove(temp);
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch (Exception) { }
            }
        }

        [DllImport("libc", SetLastError = true)]
        static extern int execv(string path, string[] argv);

        // $1 program, $2 process to wait for, $3 package to install; the rest is what to open.
        static readonly string Script = @"exe=$1; pid=$2; deb=$3; shift 3
while [ -n ""$pid"" ] && kill -0 ""$pid"" 2>/dev/null; do sleep .1; done
if [ -n ""$deb"" ]; then pkexec apt-get install -y ""$deb""; rm -rf ""$(dirname ""$deb"")""
elif cd ""$(dirname ""$exe"")"" && [ -f actualizacion/rubrica ]; then
  mv -f actualizacion/* . && rmdir actualizacion; cd ""$OLDPWD""
fi
RUBRICA_REINICIO=1 exec ""$exe"" ""$@""".Replace("\r", "");

        /// <summary>First thing on start: puts in place what was downloaded last time.</summary>
        public static void Apply(string[] args)
        {
            if (FromPackage || Environment.GetEnvironmentVariable("RUBRICA_REINICIO") != null || !File.Exists(Path.Combine(Staged, "rubrica"))) return;
            execv("/bin/sh", new[] { "sh", "-c", Script, "sh", Exe, "", "" }.Concat(args).Append(null).ToArray());
        }

        /// <summary>Returns whether this window has to close.</summary>
        public static async Task<bool> Act(string pdf)
        {
            var package = "";
            if (Next == Step.Install)
            {
                bool can = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':').Any(p => p.Length > 0 && File.Exists(Path.Combine(p, "pkexec")));
                if (can)
                {
                    package = Path.Combine(Directory.CreateTempSubdirectory("rubrica-").FullName, "rubrica.deb");
                    await Task.Run(() => Save(package));
                }
                else Next = Step.Download;
            }
            if (Next == Step.Download) { OpenPage(); return false; }
            var start = new ProcessStartInfo("/bin/sh") { UseShellExecute = false };
            foreach (var a in new[] { "-c", Script, "sh", Exe, Environment.ProcessId.ToString(), package }) start.ArgumentList.Add(a);
            if (pdf != null) start.ArgumentList.Add(pdf);
            Process.Start(start)?.Dispose();
            return true;
        }
#endif
    }
}
