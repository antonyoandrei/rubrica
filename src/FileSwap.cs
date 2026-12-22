using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;

namespace Rubrica
{
    public static class FileSwap
    {
#if NETFRAMEWORK
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool MoveFileEx(string from, string to, uint flags);
#endif

        /// <summary>Writes beside the target and swaps in one step, so a failure never leaves a half-written PDF.</summary>
        public static void Write(string target, byte[] data)
        {
#if !NETFRAMEWORK
            // Follow links, so the document is replaced and not the link to it.
            target = File.ResolveLinkTarget(target, true)?.FullName ?? target;
#endif
            var temp = Path.Combine(Path.GetDirectoryName(target), "~rubrica-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var f = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    f.Write(data, 0, data.Length);
                    f.Flush(true);
                }
                if (File.Exists(target))
                {
                    if ((File.GetAttributes(target) & FileAttributes.ReadOnly) != 0)
                        throw new SignException(L.T("El PDF es de solo lectura. Quítale ese atributo o desactiva la sustitución.", "The PDF is read-only. Remove that attribute or turn off replacing."));
#if NETFRAMEWORK
                    try { File.Replace(temp, target, null); } // keeps name, permissions and creation date
                    catch (IOException) when (File.Exists(temp))
                    {
                        // Some network and USB file systems lack ReplaceFile.
                        if (!MoveFileEx(temp, target, 1 | 8))
                            throw new IOException("", new Win32Exception(Marshal.GetLastWin32Error()));
                    }
#else
                    File.SetUnixFileMode(temp, File.GetUnixFileMode(target));
                    File.Move(temp, target, true);
#endif
                }
                else File.Move(temp, target);
            }
            catch (UnauthorizedAccessException e)
            { throw new SignException(L.T("No tienes permiso para escribir en esa carpeta. El original no ha cambiado.", "You are not allowed to write to that folder. The original has not changed."), e); }
            catch (IOException e)
            { throw new SignException(L.T("No se ha podido guardar. Cierra el PDF si lo tienes abierto en otro programa y vuelve a firmar.", "Could not save. Close the PDF if it is open in another program and sign again."), e); }
            finally { try { File.Delete(temp); } catch (Exception) { } }
        }

        public static string SignedName(string path)
        {
            var stem = Path.Combine(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path) + L.T("_firmado", "_signed"));
            var name = stem + ".pdf";
            for (int i = 2; File.Exists(name); i++) name = $"{stem} ({i}).pdf";
            return name;
        }
    }
}
