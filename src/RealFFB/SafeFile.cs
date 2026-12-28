// FS25 RealFFB - Copyright (c) 2026 OptimusZuka. All rights reserved. See LICENSE.
// 0.19.2: small text files (vehicle profiles, buttons, centering per vehicle) are written complete to a temporary file and
// then swapped in, so a power cut or a crash never leaves half a file. A file that could not be read is kept aside.
using System.IO;
using System.Text;

namespace FS25RealFFB
{
    internal static class SafeFile
    {
        public static void Write(string path, string text) { Write(path, text, new UTF8Encoding(false)); }

        public static void Write(string path, string text, Encoding enc)
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, text, enc);
            if (!File.Exists(path)) { File.Move(tmp, path); return; }
            for (int i = 0; ; i++)
            {
                try { File.Replace(tmp, path, null, true); return; }
                catch (IOException) { if (i >= 2) throw; System.Threading.Thread.Sleep(30); }   // antivirus holding it for a moment
            }
        }

        // Before replacing a file that could not be read: a copy stays next to it. Throws (nothing is replaced) if it is still locked.
        public static void KeepAside(string path) { if (File.Exists(path)) File.Copy(path, path + ".unread", true); }
    }
}
