using System;
using System.Reflection;
using System.Runtime.Versioning;

// Direct csc builds need an explicit target to use Windows' TLS defaults.
[assembly: TargetFramework(".NETFramework,Version=v4.8")]
[assembly: AssemblyVersion(AutoVPN.AppVersion.Number + ".0")]
[assembly: AssemblyFileVersion(AutoVPN.AppVersion.Number + ".0")]
[assembly: AssemblyInformationalVersion(AutoVPN.AppVersion.Label)]

namespace AutoVPN
{
    internal static class AppVersion
    {
        internal const string Number = "1.5.0";
        internal const string Label = Number;
        internal const string Display = "v" + Label;

        internal static string Status(Version latest, string installed = Label)
        {
            var parts = installed.Split('-');
            int order = latest.CompareTo(new Version(parts[0]));
            if (order > 0 || (order == 0 && parts.Length > 1)) return "發現新版本";
            if (order < 0) return "暫無可用更新";
            return "已是最新版本";
        }
    }
}
