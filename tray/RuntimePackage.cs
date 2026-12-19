using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;

namespace AutoVPN
{
    // Compare the portable copy with the build-time resource, then keep the verified
    // handles open without write/delete sharing through the PowerShell handoff.
    internal sealed class RuntimePackage : IDisposable
    {
        private readonly List<FileStream> locks = new List<FileStream>();
        private readonly HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        internal static string[] Manifest()
        {
            var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("AutoVPN.Runtime");
            using (var reader = new StreamReader(resource))
                return reader.ReadToEnd().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        }

        internal void Verify(string root, string[] files, bool login)
        {
            if (files.Length == 0) throw new InvalidDataException();
            using (var sha = SHA256.Create())
            foreach (string entry in files)
            {
                string[] fields = entry.Split('|');
                if (fields.Length != 2 || fields[0].Length != 64 || !names.Add(fields[1]))
                    throw new InvalidDataException();
                string relative = fields[1];
                if (!login && relative.StartsWith(@"bin\", StringComparison.OrdinalIgnoreCase)) continue;
                string path = root;
                foreach (string part in relative.Split('\\'))
                {
                    if (part == "." || part == ".." || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                        throw new InvalidDataException();
                    path = Path.Combine(path, part);
                    if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException();
                }
                var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                locks.Add(file);
                if (BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "") != fields[0])
                    throw new InvalidDataException();
            }
            if (!login) return;
            if (!names.Contains(@"bin\openconnect.exe") || !names.Contains(@"bin\vpnc-script-win.js"))
                throw new InvalidDataException();
            foreach (string path in Directory.GetFiles(Path.Combine(root, "bin")))
            {
                var ext = Path.GetExtension(path).ToLowerInvariant();
                if ((ext == ".dll" || ext == ".js") && !names.Contains(@"bin\" + Path.GetFileName(path)))
                    throw new InvalidDataException();
            }
        }

        public void Dispose()
        {
            foreach (var file in locks) file.Dispose();
            locks.Clear();
        }
    }
}
