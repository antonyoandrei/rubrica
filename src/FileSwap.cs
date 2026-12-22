using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;

namespace Rubrica
{
    public static class FileSwap
    {
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool MoveFileEx(string from, string to, uint flags);

        /// <summary>Writes beside the target and swaps in one step, so a failure never leaves a half-written PDF.</summary>
        public static void Write(string target, byte[] data)
        {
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
                        throw new SignException("El PDF es de solo lectura. Quítale ese atributo o desactiva la sustitución.");
                    try { File.Replace(temp, target, null); } // keeps name, permissions and creation date
                    catch (IOException) when (File.Exists(temp))
                    {
                        // Some network and USB file systems lack ReplaceFile.
                        if (!MoveFileEx(temp, target, 1 | 8))
                            throw new IOException("", new Win32Exception(Marshal.GetLastWin32Error()));
                    }
                }
                else File.Move(temp, target);
            }
            catch (UnauthorizedAccessException e)
            { throw new SignException("Windows no deja escribir en esa carpeta. El original no ha cambiado.", e); }
            catch (IOException e)
            { throw new SignException("No se ha podido guardar. Cierra el PDF si lo tienes abierto en otro programa y vuelve a firmar.", e); }
            finally { try { File.Delete(temp); } catch (Exception) { } }
        }

        public static string SignedName(string path)
        {
            var stem = Path.Combine(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path) + "_firmado");
            var name = stem + ".pdf";
            for (int i = 2; File.Exists(name); i++) name = $"{stem} ({i}).pdf";
            return name;
        }
    }
}
