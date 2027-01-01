using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace AutoVPN
{
    internal enum Command { Connect, Disconnect, Reconnect, Repair, Credentials, Log, PrepareRemoval }

    internal sealed class VpnServiceClient
    {
        private readonly string root, pidPath, logPath, credentialPath;
        internal string Root { get { return root; } }
        internal string PidFile { get { return pidPath; } }
        internal string LogFile { get { return logPath; } }
        internal string PreviousLogFile { get { return Path.ChangeExtension(logPath, "previous.log"); } }
        internal string CredentialFile { get { return credentialPath; } }
        internal readonly bool MissingConfig;
        internal readonly string ConfigDigest;
        internal readonly string Server;
        internal VpnServiceClient(string root, bool removalOnly = false)
        {
            this.root = root;
            string path = Path.Combine(root, @"config\config.ps1");
            MissingConfig = removalOnly && !RemovalHandle.Exists(path);
            string config = "";
            if (!MissingConfig)
            {
                // Bind the parsed filenames to exactly the bytes later checked by removal.
                byte[] bytes = File.ReadAllBytes(path);
                using (var sha = SHA256.Create())
                    ConfigDigest = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
                using (var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, true))
                    config = reader.ReadToEnd();
            }
            pidPath = FilePath(config, "PidFileName", "vpn_service.pid");
            logPath = FilePath(config, "LogFileName", "vpn_history.log");
            credentialPath = FilePath(config, "CredentialFileName", "vpn_cred.xml");
            var server = Setting(config, "VpnServer");
            Server = Uri.CheckHostName(server) != UriHostNameType.Unknown ? server : "未提供";
        }

        private static string Setting(string config, string key)
        {
            var m = Regex.Match(config, @"(?im)^\s*\$global:Config_" + key + "\\s*=\\s*['\"]([^'\"\\r\\n]+)['\"]");
            return m.Success ? m.Groups[1].Value : null;
        }

        private string FilePath(string config, string key, string fallback)
        {
            string name = Setting(config, key) ?? fallback;
            if (name != Path.GetFileName(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                name.Trim() != name || name.EndsWith(".")) throw new InvalidDataException("請檢查設定檔中的 " + key);
            return Path.Combine(root, name);
        }

        private IEnumerable<string> Events()
        {
            if (!File.Exists(logPath)) yield break;
            using (var file = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(file, Encoding.UTF8))
            {
                if (file.Length > 131072) file.Seek(-131072, SeekOrigin.End);
                string line;
                while ((line = reader.ReadLine()) != null) yield return line;
            }
        }

        internal bool RecordedMonitor(int id)
        {
            string marker = "=== VPN monitor started (Service PID: " + id + ") ===";
            string last = Events().LastOrDefault(line => line.Contains("=== VPN monitor started (Service PID: "));
            return last != null && last.EndsWith(marker, StringComparison.Ordinal);
        }

        // Match the service's PID reuse check even when another PowerShell got the ID.
        internal static bool IsMonitor(string name, DateTime startedUtc, DateTime recordedUtc)
        {
            return (name == "powershell.exe" || name == "pwsh.exe") && startedUtc <= recordedUtc;
        }

        internal Session Snapshot(bool checkRoutes = true)
        {
            int monitor = 0, client = 0;
            if (File.Exists(pidPath)) int.TryParse(File.ReadAllText(pidPath).Trim(), out monitor);
            DateTime recordedUtc = monitor > 0 ? File.GetLastWriteTimeUtc(pidPath) : DateTime.MinValue;
            bool running = false, foreign = false;
            long monitorTicks = 0;
            DateTime start = DateTime.Today;
            string query = "SELECT Name,ProcessId,ParentProcessId,CreationDate FROM Win32_Process WHERE Name='openconnect.exe' OR ProcessId=" + monitor;
            using (var search = new ManagementObjectSearcher(query))
            using (var rows = search.Get())
            foreach (ManagementObject row in rows)
            {
                string name = ((string)row["Name"]).ToLowerInvariant();
                if (name != "openconnect.exe")
                {
                    if (monitor <= 0) continue;
                    var creationDate = (string)row["CreationDate"];
                    var startedUtc = creationDate == null ? DateTime.MinValue :
                        ManagementDateTimeConverter.ToDateTime(creationDate).ToUniversalTime();
                    if (!IsMonitor(name, startedUtc, recordedUtc)) continue;
                    running = true;
                    monitorTicks = startedUtc.Ticks;
                    continue;
                }
                if (monitor == 0 || Convert.ToInt32(row["ParentProcessId"]) != monitor || client != 0)
                {
                    foreign = true;
                    continue;
                }
                client = Convert.ToInt32(row["ProcessId"]);
                start = ManagementDateTimeConverter.ToDateTime((string)row["CreationDate"]);
            }
            if (foreign) return new Session { State = State.Unknown, Detail = "偵測到其他 VPN 程序" };
            var result = Session.Read(Events(), running ? monitor : 0, client, start);
            result.MonitorTicks = monitorTicks;
            if (client != 0) result.ClientTicks = start.ToUniversalTime().Ticks;
            if (checkRoutes && result.Online && result.Routing == RouteState.Pending)
                result.Routing = CampusRoutes.Check(result);
            else if (result.Online && result.Routing == RouteState.Checking &&
                DateTime.Now - result.Started > TimeSpan.FromSeconds(30))
                result.Routing = RouteState.Pending;
            return result;
        }

        internal static bool Allowed(Command action, Session session)
        {
            if (action == Command.Log || action == Command.Credentials) return true;
            if (action == Command.Connect) return session.CanStart;
            if (action == Command.PrepareRemoval)
                return session.CanStart || (session.Online && session.MonitorId > 0 && session.ClientId > 0 &&
                    session.MonitorTicks > 0 && session.ClientTicks >= session.MonitorTicks);
            return AdminRequest.IsAdminAction(action) && session.Online && session.ClientId > 0 && session.MonitorId > 0;
        }

        internal bool HasCredentials { get { return File.Exists(credentialPath); } }

        internal void RunLocal(Command action)
        {
            if (action == Command.Log)
            {
                if (!File.Exists(logPath)) throw new FileNotFoundException("尚無連線日誌。");
                Process.Start(Path.Combine(Environment.SystemDirectory, "notepad.exe"), "\"" + logPath + "\"").Dispose();
                return;
            }
            if (action != Command.Credentials) throw new ArgumentOutOfRangeException("action");
            using (var child = Process.Start(PowerShell(action, null)))
                if (child == null) throw new InvalidOperationException("無法開啟帳密設定。");
        }

        internal ProcessStartInfo PowerShell(Command action, Session current, TransportMode mode = TransportMode.EspPreferred)
        {
            bool settings = action == Command.Credentials;
            if (!settings && (!AdminRequest.IsAdminAction(action) || !Allowed(action, current)))
                throw new InvalidOperationException("無效的 VPN 操作。");
            string script = settings ? "Set_VPN_Credential.ps1" :
                action == Command.PrepareRemoval ? "Prepare_Removal.ps1" :
                action == Command.Connect ? "AutoVPN_Service.ps1" : "Invoke_TrayAction.ps1";
            string path = Path.Combine(root, "src", script);
            if (!File.Exists(path)) throw new FileNotFoundException("找不到 " + script);
            string args = "-NoProfile " + (settings ? "" : "-NonInteractive ") + "-ExecutionPolicy Bypass -File \"" + path + "\"";
            if (action == Command.Connect) args += " -AlreadyElevated -TrayMode";
            else if (action == Command.PrepareRemoval)
                args += " -MonitorId " + current.MonitorId + " -OpenConnectId " + current.ClientId +
                    " -MonitorTicks " + current.MonitorTicks + " -ClientTicks " + current.ClientTicks;
            else if (!settings) args += " -Action " + action + " -MonitorId " + current.MonitorId + " -OpenConnectId " + current.ClientId;
            if (AdminRequest.LogsIn(action))
                args += mode == TransportMode.HttpsOnly ? " -Transport HttpsOnly" : " -Transport EspPreferred";
            return new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"), args)
            {
                UseShellExecute = true,
                WorkingDirectory = settings ? root : Environment.SystemDirectory,
                WindowStyle = settings ? ProcessWindowStyle.Normal : ProcessWindowStyle.Hidden
            };
        }

        // Only called from the administrator process after its own confirmation.
        internal AdminResult Submit(Command action, Session current, TransportMode mode)
        {
            if (!AdminPipe.IsAdmin() || !AdminRequest.IsAdminAction(action)) throw new UnauthorizedAccessException();
            using (var package = new RuntimePackage())
            {
                string[] files = RuntimePackage.Manifest();
                bool login = AdminRequest.LogsIn(action);
                try { package.Verify(root, files, login); }
                catch (Exception) { return AdminResult.InvalidPackage; }
                if (login && !HasCredentials) return AdminResult.MissingCredentials;

                // Only this process and its children see the embedded checksums.
                Environment.SetEnvironmentVariable("NTUT_TRAY_RUNTIME", String.Join("\n", files));
                using (var child = Process.Start(PowerShell(action, current, mode)))
                {
                    if (child == null) return AdminResult.Failed;
                    // Connect and Repair may run for the lifetime of the tunnel. Stop and
                    // Reconnect must finish the existing route cleanup before another click.
                    bool shortLived = action == Command.Disconnect || action == Command.Reconnect || action == Command.PrepareRemoval;
                    if (child.WaitForExit(shortLived ? 35000 : 2500))
                        return child.ExitCode == 0 ? AdminResult.Submitted : AdminResult.Failed;
                    return shortLived ? AdminResult.Uncertain : AdminResult.Submitted;
                }
            }
        }
    }
}
