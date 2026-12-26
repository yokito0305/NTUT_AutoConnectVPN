using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;

namespace AutoVPN
{
    internal sealed class RemovalPlan
    {
        private readonly VpnServiceClient service;
        private readonly Func<int, bool> processRunning;
        private readonly StartupShortcut shortcut;
        private readonly StartupState startup;
        private readonly RemovalFile folder, config;
        private readonly List<RemovalFile> personal = new List<RemovalFile>();
        private readonly List<RemovalFile> package = new List<RemovalFile>();
        private readonly List<RemovalFile> routes = new List<RemovalFile>();
        private readonly List<RemovalFile> directories = new List<RemovalFile>();
        private readonly List<string> absent = new List<string>();
        internal readonly List<string> Keep = new List<string>();
        internal readonly Session Session;
        internal readonly RemovalFile Executable;
        internal readonly string Root;
        internal readonly string LimitedReason;
        internal bool FullAllowed { get { return Executable != null; } }
        internal bool NeedsAdmin { get { return Session.Online || routes.Count != 0; } }
        private bool IsLog(RemovalFile file)
        {
            return file.PathName == service.LogFile || file.PathName == service.PreviousLogFile;
        }
        internal bool HasLog { get { return personal.Any(IsLog); } }
        internal IEnumerable<string> LogNames { get { return personal.Where(IsLog).Select(Display); } }
        internal IEnumerable<string> RouteFiles { get { return routes.Select(Display); } }
        internal bool Busy
        {
            get { return !VpnServiceClient.Allowed(Command.PrepareRemoval, Session) ||
                (Session.Online && Session.Routing == RouteState.Checking); }
        }
        internal bool HasData(bool keepLog) { return NeedsAdmin || Targets(false, keepLog).Any(); }

        internal static string[] PackageManifest()
        {
            var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("AutoVPN.Package");
            if (stream == null) return new string[0];
            using (var reader = new StreamReader(stream))
                return reader.ReadToEnd().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        }

        internal static bool Development(string root)
        {
            for (var parent = new DirectoryInfo(root); parent != null; parent = parent.Parent)
                if (RemovalHandle.Exists(Path.Combine(parent.FullName, ".git"))) return true;
            return RemovalHandle.Exists(Path.Combine(root, "tray")) || RemovalHandle.Exists(Path.Combine(root, "test"));
        }

        private static string Resolve(string root, string name)
        {
            if (Path.IsPathRooted(name) || name.Split('\\').Any(part => part.Length == 0 ||
                part == "." || part == ".." || part.EndsWith(".") || part.Trim() != part ||
                part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)) throw new InvalidDataException("無效的發行清單。");
            return Path.Combine(root, name);
        }

        private static bool ProcessRunning(int id)
        {
            try
            {
                using (var process = Process.GetProcessById(id)) return !process.HasExited;
            }
            catch (ArgumentException) { return false; }
        }

        internal RemovalPlan(VpnServiceClient service, StartupShortcut shortcut, Session session, string[] manifest,
            Func<int, bool> processRunning = null)
        {
            this.service = service;
            this.processRunning = processRunning ?? ProcessRunning;
            this.shortcut = shortcut;
            Session = session;
            Root = new DirectoryInfo(service.Root).FullName.TrimEnd('\\');
            if (Root.Length <= 3 || SpecialFolder(Root)) throw new IOException("請從 AutoVPN 專用資料夾移除。");
            folder = new RemovalFile(Root, null, true);
            string configPath = Resolve(Root, @"config\config.ps1");
            if (service.MissingConfig)
            {
                // A previous full removal may already have deleted config.ps1. A
                // resumed --remove must never guess which data files to remove.
                if (!session.CanStart || RemovalHandle.Exists(service.PidFile) || manifest.Length == 0 ||
                    Development(Root)) throw new IOException("設定檔遺失，無法核對此副本。");
                absent.Add(configPath);
                Keep.Add("無設定檔可核對，保留所有帳密及日誌");
            }
            else
            {
                config = new RemovalFile(configPath, "");
                if (config.Hash != service.ConfigDigest) throw new IOException("設定檔已變更，請重新開啟系統匣再預覽。");
            }
            bool trustedConfig = config != null && RuntimePackage.Manifest().Any(e => e == config.Hash + @"|config\config.ps1");
            // Never let an edited config name an arbitrary file for deletion.
            if (!trustedConfig && (Path.GetFileName(service.LogFile) != "vpn_history.log" ||
                Path.GetFileName(service.CredentialFile) != "vpn_cred.xml" || Path.GetFileName(service.PidFile) != "vpn_service.pid"))
                throw new IOException("自訂檔名無法確認，請核對設定並重新編譯。");
            if (Path.GetExtension(service.CredentialFile) != ".xml" || Path.GetExtension(service.LogFile) != ".log" ||
                Path.GetExtension(service.PidFile) != ".pid") throw new IOException("無法確認資料檔名。");

            if (config != null) Capture(personal, service.CredentialFile);
            Capture(personal, Path.Combine(Root, "AutoVPN.ini"));
            Capture(personal, service.PidFile);
            if (config != null)
            {
                Capture(personal, service.LogFile);
                Capture(personal, service.PreviousLogFile);
            }
            Capture(routes, Path.Combine(Root, "vpn_routes.state"));
            Capture(routes, Path.Combine(Root, "vpn_routes.state.lease"));
            if (config == null && routes.Count != 0) throw new IOException("請先還原設定檔，以便確認路由清理。");
            startup = shortcut.Read();
            if (startup == StartupState.On) personal.Add(new RemovalFile(shortcut.LinkPath, ""));
            else if (startup != StartupState.Off) Keep.Add("同名或指向其他副本的啟動捷徑");

            if (Development(Root)) LimitedReason = "開發目錄受保護，只能清除個人資料。";
            else if (manifest.Length == 0) LimitedReason = "這個版本沒有發行清單，只能清除個人資料。";
            else
            {
                Executable = new RemovalFile(Path.Combine(Root, "AutoVPN.exe"), "");
                ReadPackage(manifest);
            }
            ListExtras();
        }

        internal static bool SpecialFolder(string path)
        {
            foreach (Environment.SpecialFolder folder in Enum.GetValues(typeof(Environment.SpecialFolder)))
            {
                string location = Environment.GetFolderPath(folder, Environment.SpecialFolderOption.DoNotVerify);
                if (String.Equals(location, path, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private void Capture(List<RemovalFile> group, string path)
        {
            if (RemovalHandle.Exists(path)) group.Add(new RemovalFile(path));
            else absent.Add(path);
        }

        private void ReadPackage(string[] manifest)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var dirs = new Dictionary<string, RemovalFile>(StringComparer.OrdinalIgnoreCase);
            foreach (string entry in manifest)
            {
                string[] fields = entry.Split('|');
                if (fields.Length != 2 || fields[0].Length != 64 || !seen.Add(fields[1]))
                    throw new InvalidDataException("發行清單異常。");
                string path = Resolve(Root, fields[1]);
                if (String.Equals(path, Executable.PathName, StringComparison.OrdinalIgnoreCase) ||
                    personal.Concat(routes).Any(f => String.Equals(f.PathName, path, StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidDataException("發行清單項目重複。");
                try
                {
                    // Record known empty folders too, including on a second pass.
                    string parent = Root;
                    string[] parts = fields[1].Split('\\');
                    for (int i = 0; i < parts.Length - 1; ++i)
                    {
                        parent = Path.Combine(parent, parts[i]);
                        if (!RemovalHandle.Exists(parent)) break;
                        if (!dirs.ContainsKey(parent)) dirs.Add(parent, new RemovalFile(parent, null, true));
                    }
                    if (parent != Root && !dirs.ContainsKey(parent)) continue;
                    if (!RemovalHandle.Exists(path)) continue;
                    var file = new RemovalFile(path, fields[0]);
                    package.Add(file);
                }
                catch (Exception) { Keep.Add(fields[1] + "（已修改或無法確認）"); }
            }
            directories.AddRange(dirs.Values.OrderByDescending(d => d.PathName.Length));
            // Leave the preview entry points usable as long as possible on partial failure.
            package.Sort((a, b) => RemovalOrder(a).CompareTo(RemovalOrder(b)));
        }

        private int RemovalOrder(RemovalFile file)
        {
            if (config != null && file.PathName == config.PathName) return 2;
            return Path.GetFileName(file.PathName) == "Remove_AutoVPN.bat" ? 1 : 0;
        }

        private void ListExtras()
        {
            var known = new HashSet<string>(personal.Concat(routes).Concat(package).Concat(directories)
                .Select(f => f.PathName), StringComparer.OrdinalIgnoreCase);
            known.Add(Path.Combine(Root, "AutoVPN.exe"));
            foreach (var dir in directories.Concat(new[] { folder }))
            {
                foreach (var item in Directory.EnumerateFileSystemEntries(dir.PathName))
                {
                    string name = item.Substring(Root.Length + 1);
                    if (!known.Contains(item) && !Keep.Any(line => line.StartsWith(name + "（")))
                        Keep.Add(name);
                }
            }
        }

        internal IEnumerable<RemovalFile> Targets(bool full, bool keepLog)
        {
            if (full && !FullAllowed) throw new InvalidOperationException(LimitedReason);
            return personal.Where(p => !keepLog || !IsLog(p))
                .Concat(full ? package : Enumerable.Empty<RemovalFile>());
        }

        internal string Display(RemovalFile file)
        {
            if (file.PathName == shortcut.LinkPath) return "啟動捷徑 " + StartupShortcut.FileName;
            string name = file.PathName.Substring(Root.Length + 1);
            if (file.PathName == service.CredentialFile) return name + "（已儲存的 VPN 帳密）";
            if (file.PathName == service.PidFile) return name + "（監控程序紀錄）";
            if (file.PathName == service.LogFile) return name + "（連線日誌）";
            if (file.PathName == service.PreviousLogFile) return name + "（上一份連線日誌）";
            return name == "AutoVPN.ini" ? name + "（偏好設定）" : name;
        }

        internal void Revalidate(bool full, bool keepLog, bool afterStop)
        {
            folder.Recheck();
            if (config != null) config.Recheck();
            if (full)
            {
                if (!FullAllowed || Development(Root)) throw new IOException("目錄已變更，請重新預覽。");
                Executable.Recheck();
                foreach (var dir in directories) dir.Recheck();
            }
            if (startup != shortcut.Read() || absent.Any(RemovalHandle.Exists))
                throw new IOException("預覽後檔案或啟動捷徑已變更。");
            foreach (var file in Targets(full, keepLog))
            {
                try { file.Recheck(file.PathName == service.LogFile); }
                catch (Exception error) { throw new IOException("請重新核對 " + Display(file) + "。" + error.Message, error); }
            }
            if (personal.Any(p => p.PathName == service.PidFile))
            {
                int id;
                if (!Int32.TryParse(File.ReadAllText(service.PidFile).Trim(), out id) || id <= 0 ||
                    (Session.Online ? id != Session.MonitorId : !service.RecordedMonitor(id)))
                    throw new IOException("無法核對 VPN 監控紀錄。");
                if ((!Session.Online || afterStop) && processRunning(id)) throw new IOException("PID 仍在使用中。");
            }
            else if (Session.Online) throw new IOException("找不到監控程序紀錄。");
            if (!afterStop) foreach (var route in routes) route.Recheck();
            else if (routes.Any(r => RemovalHandle.Exists(r.PathName)))
                throw new IOException("路由清理尚未完成，保留所有復原檔案。");
        }

        // File reservations are acquired before deleting the first item. The
        // executable stays in place until the separate finalizer sees the tray exit.
        internal void RemoveFiles(bool full, bool keepLog, List<string> removed)
        {
            Revalidate(full, keepLog, true);
            var targets = Targets(full, keepLog).ToList();
            var handles = new List<RemovalHandle>();
            int index = 0;
            try
            {
                for (index = 0; index < targets.Count; index++)
                {
                    var file = targets[index];
                    handles.Add(file.Reserve(file.PathName == service.LogFile));
                }
                for (index = 0; index < handles.Count; index++)
                {
                    handles[index].Delete();
                    if (RemovalHandle.Exists(targets[index].PathName)) throw new IOException("檔案仍在使用中。");
                    removed.Add(Display(targets[index]));
                }
            }
            catch (Exception ex)
            {
                throw new IOException(Display(targets[index]) + " 無法移除。" + ex.Message, ex);
            }
            finally { foreach (var handle in handles) handle.Dispose(); }

            if (full) foreach (var dir in directories)
            {
                try
                {
                    if (!Directory.EnumerateFileSystemEntries(dir.PathName).Any())
                        using (var handle = dir.Reserve()) handle.Delete();
                }
                catch (Exception) { Keep.Add(Display(dir) + "（目錄使用中）"); }
            }
        }
    }
}
