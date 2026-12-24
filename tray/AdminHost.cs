using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace AutoVPN
{
    internal static class AdminHost
    {
        internal static int Run(string[] args)
        {
            int ownerId;
            Guid id;
            if (!AdminPipe.Parse(args, out ownerId, out id) || !AdminPipe.IsAdmin()) return AdminPipe.Unavailable;
            try
            {
                using (var owner = Process.GetProcessById(ownerId))
                {
                    // Check the actual token, executable and session before touching the package.
                    if (!AdminPipe.SameTray(owner)) return AdminPipe.WrongUser;
                    bool first;
                    using (var single = new Mutex(false, @"Local\NTUT_AutoVPN_Controller", out first))
                    {
                        if (!first) return AdminPipe.Unavailable;
                        // Also close outstanding confirmation windows if the tray crashes.
                        owner.Exited += delegate { Environment.Exit(0); };
                        owner.EnableRaisingEvents = true;
                        if (owner.HasExited) return AdminPipe.Unavailable;
                        string system = Environment.SystemDirectory;
                        string ps = Path.Combine(system, @"WindowsPowerShell\v1.0");
                        Environment.SetEnvironmentVariable("PSModulePath", Path.Combine(ps, "Modules"));
                        Environment.SetEnvironmentVariable("PATH", system + ";" + Environment.GetFolderPath(
                            Environment.SpecialFolder.Windows) + ";" + Path.Combine(system, "wbem") + ";" + ps);
                        var service = new VpnServiceClient(AppDomain.CurrentDomain.BaseDirectory);
                        var session = new AdminSession(() => service.Snapshot(checkRoutes: false),
                            Confirm, service.Submit, () => !owner.HasExited);
                        AdminPipe.Serve(id, owner, session);
                    }
                }
                return 0;
            }
            catch (EndOfStreamException) { return 0; }
            catch (Exception) { return AdminPipe.Unavailable; }
        }

        // This dialog runs on the privileged desktop process, never on the IPC caller's behalf.
        private static bool Confirm(Command action, TransportMode mode)
        {
            string question;
            switch (action)
            {
                case Command.Connect: question = "使用已儲存的帳密，以「" + mode.Label() + "」連線？"; break;
                case Command.Reconnect: question = "以「" + mode.Label() + "」重新連線？\nVPN 上的串流、SSH 和遠端桌面會中斷。"; break;
                case Command.Disconnect: question = "確定要中斷目前的 VPN？"; break;
                case Command.Repair: question = "檢查並修復目前 VPN 的暫時路由？此操作不會登入。"; break;
                case Command.PrepareRemoval:
                    question = "允許移除前停止本份 VPN 並核對路由清理？\n若已連線，SSH 和遠端桌面會中斷。此操作不會登入。";
                    break;
                default: return false;
            }
            if (AdminRequest.LogsIn(action))
                question += "\n\n請先確認帳密，驗證失敗後不會自動重試。\n" +
                    TrayText.LockoutWarning + "\n" + TrayText.LockoutRetry;
            using (var timeout = new System.Threading.Timer(_ => Environment.Exit(AdminPipe.Unavailable),
                null, AdminRequest.LifetimeSeconds * 1000, Timeout.Infinite))
                return MessageBox.Show(question, "NTUT AutoVPN · 管理員操作", MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }
    }
}
