using System;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AutoVPN
{
    internal static class Program
    {
        internal static string RemovalSignal(string root)
        {
            string normalized = Path.GetFullPath(root).TrimEnd('\\').ToUpperInvariant();
            using (var hash = SHA256.Create())
                return @"Local\NTUT_AutoVPN_Remove_" + BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(normalized)));
        }

        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (args.Length > 0 && args[0] == AdminPipe.Mode)
            {
                Environment.ExitCode = AdminHost.Run(args);
                return;
            }
            bool startup = args.Length == 1 && String.Equals(args[0], StartupShortcut.Argument, StringComparison.OrdinalIgnoreCase);
            bool remove = args.Length == 1 && args[0] == "--remove";
            if (args.Length != 0 && !startup && !remove) return;
            if (AdminPipe.IsAdmin())
            {
                if (!startup) MessageBox.Show("請以一般權限開啟 AutoVPN。管理 VPN 時程式會另行要求授權。", "NTUT AutoVPN");
                return;
            }
            bool first;
            string root = AppDomain.CurrentDomain.BaseDirectory;
            using (var reveal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\NTUT_AutoVPN_Tray", out first))
            {
                if (!first)
                {
                    if (remove)
                    {
                        // A second copy can request a preview only for its own directory.
                        try { using (var signal = EventWaitHandle.OpenExisting(RemovalSignal(root))) signal.Set(); }
                        catch (WaitHandleCannotBeOpenedException)
                        {
                            MessageBox.Show("另一份或較舊的 AutoVPN 正在執行。請先結束其系統匣（可保留 VPN）。", "NTUT AutoVPN");
                        }
                        catch (UnauthorizedAccessException) { MessageBox.Show("無法開啟此副本的預覽。", "NTUT AutoVPN"); }
                    }
                    else if (!startup) reveal.Set();
                    return;
                }
                try
                {
                    using (var signal = new EventWaitHandle(remove, EventResetMode.AutoReset, RemovalSignal(root)))
                    using (var tray = new TrayApp(root, reveal, startup, signal, remove))
                        Application.Run(tray);
                }
                catch (Exception error)
                {
                    if (!startup) MessageBox.Show(error.Message, "NTUT AutoVPN", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }
    }

    internal sealed class TrayApp : ApplicationContext
    {
        private readonly VpnServiceClient service;
        private readonly AdminClient admin = new AdminClient(System.Diagnostics.Process.Start);
        private readonly Preferences prefs;
        private readonly EventWaitHandle reveal;
        private readonly EventWaitHandle removeSignal;
        private readonly StartupShortcut shortcut;
        private readonly bool standalone;
        private readonly Reminder reminder = new Reminder();
        private readonly NotifyIcon tray = new NotifyIcon();
        private readonly TrayMenu menu;
        private UpdateDialog updates;
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 100 };
        private readonly Dashboard panel;
        private Session session = new Session { State = State.Unknown, Detail = "讀取連線狀態中" };
        private bool polling, executing, closing, quietFirstRead;
        private DateTime nextRead, cooldown;
        private string iconKey;
        private bool Busy { get { return executing || DateTime.UtcNow < cooldown; } }

        internal TrayApp(string root, EventWaitHandle reveal, bool startup, EventWaitHandle removeSignal, bool standalone)
        {
            this.reveal = reveal;
            this.removeSignal = removeSignal;
            this.standalone = standalone;
            quietFirstRead = startup;
            service = new VpnServiceClient(root, standalone);
            prefs = new Preferences(root);
            shortcut = new StartupShortcut(Environment.GetFolderPath(Environment.SpecialFolder.Startup,
                Environment.SpecialFolderOption.DoNotVerify), Application.ExecutablePath);
            var startupItem = new StartupMenuItem(shortcut, Notify);
            menu = new TrayMenu(prefs, startupItem, Execute, SelectMode, Save);
            menu.Updates.Click += delegate {
                if (updates == null || updates.IsDisposed)
                    updates = new UpdateDialog(ReleaseCheck.LatestAsync);
                updates.Reveal(panel);
            };
            menu.Release.Click += delegate { if (!executing) { admin.Dispose(); RefreshView(); } };
            menu.Exit.Click += delegate { if (!executing) ExitThread(); };
            menu.Remove.Click += delegate { PreviewRemoval(); };
            menu.Opening += delegate(object sender, CancelEventArgs e) {
                if (!menu.Enabled) { e.Cancel = true; return; }
                RefreshView();
            };
            panel = new Dashboard(Execute, p => menu.Show(p, ToolStripDropDownDirection.BelowLeft),
                service.Server, SelectMode);
            tray.ContextMenuStrip = menu;
            tray.MouseClick += delegate(object sender, MouseEventArgs e) {
                if (menu.Enabled && e.Button == MouseButtons.Left) panel.Reveal(Cursor.Position);
            };
            RefreshView();
            tray.Visible = !standalone;
            timer.Tick += Tick;
            timer.Start();
        }

        private void SelectMode(TransportMode mode)
        {
            if (executing || prefs.Mode == mode) return;
            prefs.Mode = mode;
            Save();
        }

        private void Save()
        {
            RefreshView();
            try { prefs.Save(); }
            catch (Exception) { Notify("設定僅本次生效，無法寫入 AutoVPN.ini。"); }
        }

        private void Notify(string text)
        {
            if (!closing) tray.ShowBalloonTip(8000, "NTUT AutoVPN", text, ToolTipIcon.Info);
        }

        private async void Tick(object sender, EventArgs e)
        {
            timer.Interval = 1000;
            if (removeSignal.WaitOne(0))
            {
                if (Busy) Notify("請等候目前的操作完成，再開啟移除預覽。");
                else PreviewRemoval();
                return;
            }
            if (reveal.WaitOne(0))
            {
                var area = Screen.PrimaryScreen.WorkingArea;
                panel.Reveal(new Point(area.Right - 1, area.Bottom - 1));
            }
            RefreshView();
            if (polling || executing || DateTime.UtcNow < nextRead) return;
            polling = true;
            Session fresh;
            try { fresh = await Task.Run(() => service.Snapshot()); }
            catch (Exception) { fresh = new Session { State = State.Unknown, Detail = "無法讀取連線狀態" }; }
            polling = false;
            if (closing || executing) return;
            nextRead = DateTime.UtcNow.AddSeconds(4);
            // At Windows sign-in an old log entry is not a new connection event.
            if (quietFirstRead) quietFirstRead = false;
            else if (fresh.State == State.Failed && session.State != State.Failed)
                Notify(fresh.Detail + "。請先檢查日誌與帳密。");
            else if (fresh.Online && fresh.RouteError && !session.RouteError)
                Notify("校網路由異常，請檢查日誌。");
            else if (session.Online && (fresh.State == State.Offline || fresh.State == State.Starting))
                Notify("VPN 隧道已中斷，請留意連線狀態。");
            session = fresh;
            RefreshView();
            var message = reminder.Check(session, DateTime.Now, prefs.Duration, prefs.Warning);
            if (message != null) Notify(message);
        }

        private void RefreshView()
        {
            var now = DateTime.Now;
            var left = session.Remaining(now, prefs.Duration);
            tray.Text = TrayText.Tooltip(session, now, prefs.Duration);
            if (!executing) menu.SetAuthority(admin.Active);
            menu.RefreshSession(session, left, Busy, executing);
            var accent = Artwork.Accent(session, left, prefs.Warning);
            string digits = session.Online && prefs.Numeric ? Math.Min(999, Math.Max(0, Math.Ceiling(left.TotalMinutes))).ToString() : "";
            string key = accent.ToArgb() + "/" + digits;
            if (key != iconKey)
            {
                var previous = tray.Icon;
                tray.Icon = Artwork.Make(accent, digits);
                if (previous != null) previous.Dispose();
                iconKey = key;
            }
            panel.RefreshSession(session, now, prefs.Duration, prefs.Warning, Busy, prefs.Mode);
        }

        private async void PreviewRemoval()
        {
            if (Busy || closing) return;
            bool quit = standalone;
            executing = true;
            timer.Stop();
            menu.Enabled = false;
            panel.Hide();
            try
            {
                var current = await Task.Run(() => service.Snapshot(false));
                var manifest = Path.GetFileName(Application.ExecutablePath) == "AutoVPN.exe" ?
                    RemovalPlan.PackageManifest() : new string[0];
                var plan = new RemovalPlan(service, shortcut, current, manifest);
                bool full, keepLog;
                using (var dialog = new RemovalDialog(plan))
                {
                    if (dialog.ShowDialog() != DialogResult.OK) return;
                    full = dialog.Full;
                    keepLog = dialog.KeepLog;
                }
                var workflow = new RemovalWorkflow(() => service.Snapshot(false),
                    expected => admin.Run(Command.PrepareRemoval, expected), admin.ReleaseForRemoval);
                var result = await Task.Run(() => workflow.Execute(plan, full, keepLog));
                if (result.Completed || result.Removed.Count != 0) quit = true;
                if (!result.Finishing) RemovalDialog.ShowResult(result.Summary(), result.Completed);
            }
            catch (Exception error)
            {
                MessageBox.Show("無法完成移除。\n" + error.Message, "NTUT AutoVPN", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                if (quit) ExitThread();
                else if (!closing)
                {
                    removeSignal.Reset();
                    executing = false;
                    menu.Enabled = true;
                    nextRead = DateTime.MinValue;
                    timer.Start();
                }
            }
        }

        private void Report(Command action, AdminResult result)
        {
            if (AdminRequest.LogsIn(action) && (result == AdminResult.Submitted ||
                result == AdminResult.Uncertain || result == AdminResult.Failed))
                cooldown = DateTime.UtcNow.AddSeconds(AdminRequest.CooldownSeconds);
            switch (result)
            {
                case AdminResult.Changed: Notify("連線狀態已變更，已取消操作。"); break;
                case AdminResult.Expired: Notify("操作已逾時，已取消。"); break;
                case AdminResult.Cooldown: Notify("請先等待上次操作完成。"); break;
                case AdminResult.InvalidPackage: Notify("程式檔案缺少或版本不符，已停止。請還原完整套件或重新編譯。"); break;
                case AdminResult.MissingCredentials: Notify("請先在系統匣選擇「設定帳密」。"); break;
                case AdminResult.Failed: Notify("操作未完成，請先查看連線日誌。"); break;
                case AdminResult.Uncertain: Notify("未收到操作結果，請先確認狀態和日誌。程式不會重送。"); break;
            }
        }

        private async void Execute(Command action)
        {
            if (Busy || !VpnServiceClient.Allowed(action, session)) return;
            var expected = session;
            var mode = AdminRequest.LogsIn(action) ? prefs.Mode : TransportMode.EspPreferred;
            executing = true;
            try
            {
                panel.Hide();
                if (!AdminRequest.IsAdminAction(action))
                {
                    await Task.Run(() => service.RunLocal(action));
                    return;
                }
                if (AdminRequest.LogsIn(action) && !service.HasCredentials)
                {
                    Report(action, AdminResult.MissingCredentials);
                    return;
                }
                menu.SetAuthority(admin.Active, waiting: true);
                RefreshView();
                var result = await Task.Run(() => admin.Run(action, expected, mode));
                Report(action, result);
            }
            catch (Win32Exception error) { if (error.NativeErrorCode != 1223) Notify(error.Message); }
            catch (Exception error) { Notify(error.Message); }
            finally
            {
                executing = false;
                nextRead = DateTime.MinValue;
                if (!closing) RefreshView();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !closing)
            {
                closing = true;
                if (updates != null) updates.Dispose();
                timer.Dispose();
                admin.Dispose();
                tray.Visible = false;
                var icon = tray.Icon;
                tray.Dispose();
                if (icon != null) icon.Dispose();
                panel.Dispose();
                menu.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
