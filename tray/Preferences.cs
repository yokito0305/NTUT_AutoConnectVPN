using System;
using System.IO;

namespace AutoVPN
{
    internal sealed class Preferences
    {
        internal static readonly int[] Hours = { 2, 4, 6, 8 };
        internal static readonly int[] Minutes = { 0, 5, 10, 15, 30 };
        internal int Duration = 4, Warning = 5;
        internal bool Numeric;
        internal TransportMode Mode;
        private readonly string path;

        internal Preferences(string root)
        {
            path = Path.Combine(root, "AutoVPN.ini");
            if (!File.Exists(path)) return;
            foreach (var line in File.ReadAllLines(path))
            {
                if (String.Equals(line, "transport=HttpsOnly", StringComparison.OrdinalIgnoreCase))
                    Mode = TransportMode.HttpsOnly;
                var pair = line.Split('=');
                int value;
                if (pair.Length != 2 || !Int32.TryParse(pair[1], out value)) continue;
                if (pair[0] == "hours" && Array.IndexOf(Hours, value) >= 0) Duration = value;
                if (pair[0] == "minutes" && Array.IndexOf(Minutes, value) >= 0) Warning = value;
                if (pair[0] == "numeric") Numeric = value == 1;
            }
        }

        internal void Save()
        {
            File.WriteAllLines(path, new[] { "hours=" + Duration, "minutes=" + Warning,
                "numeric=" + (Numeric ? 1 : 0), "transport=" + Mode });
        }
    }
}
