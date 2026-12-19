using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Text;
using System.Text.RegularExpressions;

namespace AutoVPN
{
    internal enum Command { Connect, Disconnect, Reconnect, Repair, Credentials, Log }

    internal sealed class VpnServiceClient
    {
        private readonly string root, pidPath, logPath;
        internal VpnServiceClient(string root)
        {
            this.root = root;
            string config = File.ReadAllText(Path.Combine(root, @"config\config.ps1"));
            pidPath = FilePath(config, "PidFileName", "vpn_service.pid");
            logPath = FilePath(config, "LogFileName", "vpn_history.log");
        }

        private string FilePath(string config, string key, string fallback)
        {
            var m = Regex.Match(config, @"(?im)^\s*\$global:Config_" + key + "\\s*=\\s*['\"]([^'\"\\r\\n]+)['\"]");
            string name = m.Success ? m.Groups[1].Value : fallback;
            if (name != Path.GetFileName(name)) throw new InvalidDataException("請檢查設定檔中的 " + key);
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

        internal Session Snapshot()
        {
            int monitor = 0, client = 0;
            if (File.Exists(pidPath)) int.TryParse(File.ReadAllText(pidPath).Trim(), out monitor);
            bool running = false, foreign = false;
            DateTime start = DateTime.Today;
            string query = "SELECT Name,ProcessId,ParentProcessId,CreationDate FROM Win32_Process WHERE Name='openconnect.exe' OR ProcessId=" + monitor;
            using (var search = new ManagementObjectSearcher(query))
            using (var rows = search.Get())
            foreach (ManagementObject row in rows)
            {
                string name = ((string)row["Name"]).ToLowerInvariant();
                if (name == "powershell.exe" || name == "pwsh.exe") running = true;
                if (name != "openconnect.exe") continue;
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
            if (result.Online && !result.RouteError && result.Repairs.Length > 0)
            {
                try
                {
                    bool found = HasRoutes(result.Repairs);
                    result.Route = found ? "直連路由已確認" : "直連路由缺失";
                    result.RouteError = !found;
                }
                catch (ManagementException) { result.Route = "無法確認路由"; result.RouteError = true; }
            }
            return result;
        }

        internal static string ParentPrefix(string destination, int bits)
        {
            var address = System.Net.IPAddress.Parse(destination).GetAddressBytes();
            int parentBits = bits - 1;
            address[parentBits / 8] &= (byte)~(128 >> (parentBits % 8));
            return new System.Net.IPAddress(address) + "/" + parentBits;
        }

        private static bool HasRoutes(string[] prefixes)
        {
            // The repair must be on-link on the same interface as its original split route.
            var parents = new HashSet<string>();
            var candidates = new List<KeyValuePair<string, string>>();
            var pending = new HashSet<string>(prefixes);
            using (var search = new ManagementObjectSearcher(
                "SELECT Destination,Mask,NextHop,InterfaceIndex FROM Win32_IP4RouteTable"))
            using (var rows = search.Get())
            foreach (ManagementObject row in rows)
            {
                int bits = 0;
                foreach (byte octet in System.Net.IPAddress.Parse((string)row["Mask"]).GetAddressBytes())
                    for (int n = octet; n > 0; n >>= 1) bits += n & 1;
                string destination = (string)row["Destination"];
                string prefix = destination + "/" + bits;
                string adapter = row["InterfaceIndex"] + ":";
                if ((string)row["NextHop"] != "0.0.0.0") parents.Add(adapter + prefix);
                else if (bits > 1 && pending.Contains(prefix))
                    candidates.Add(new KeyValuePair<string, string>(prefix, adapter + ParentPrefix(destination, bits)));
            }
            foreach (var entry in candidates)
                if (parents.Contains(entry.Value)) pending.Remove(entry.Key);
            return pending.Count == 0;
        }

        internal static bool Allowed(Command action, Session session)
        {
            if (action == Command.Log || action == Command.Credentials) return true;
            if (action == Command.Connect) return session.CanStart;
            return session.Online && session.ClientId > 0 && session.MonitorId > 0;
        }

        // Called only from a confirmed menu click. No process creation in the polling path.
        internal void Run(Command action, Session expected)
        {
            if (action == Command.Log)
            {
                if (!File.Exists(logPath)) throw new FileNotFoundException("尚無連線日誌。");
                Process.Start(Path.Combine(Environment.SystemDirectory, "notepad.exe"), "\"" + logPath + "\"").Dispose();
                return;
            }
            if (action != Command.Credentials)
            {
                var current = Snapshot();
                if (!Allowed(action, current) || current.Key != expected.Key)
                    throw new InvalidOperationException("連線狀態已變更，已取消操作。");
            }

            bool settings = action == Command.Credentials;
            string script = settings ? "Set_VPN_Credential.ps1" :
                action == Command.Connect ? "AutoVPN_Service.ps1" : "Invoke_TrayAction.ps1";
            string path = Path.Combine(root, "src", script);
            if (!File.Exists(path)) throw new FileNotFoundException("找不到 " + script);
            string args = "-NoProfile -ExecutionPolicy Bypass -File \"" + path + "\"";
            if (action == Command.Connect) args += " -AlreadyElevated -TrayMode";
            else if (!settings) args += " -Action " + action + " -MonitorId " + expected.MonitorId + " -OpenConnectId " + expected.ClientId;
            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"), args)
            {
                UseShellExecute = true,
                WorkingDirectory = root,
                WindowStyle = settings ? ProcessWindowStyle.Normal : ProcessWindowStyle.Hidden
            };
            if (!settings) psi.Verb = "runas";
            using (var child = Process.Start(psi))
            {
                if (child == null) throw new InvalidOperationException("無法啟動操作。");
                if (child.WaitForExit(2500) && child.ExitCode != 0)
                    throw new InvalidOperationException("操作未完成，請查看連線日誌。");
            }
        }
    }
}
