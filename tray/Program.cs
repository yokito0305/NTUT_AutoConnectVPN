using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AutoVPN
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool startup = Array.Exists(args, arg => String.Equals(arg, StartupShortcut.Argument, StringComparison.OrdinalIgnoreCase));
            bool first;
            using (var reveal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\NTUT_AutoVPN_Tray", out first))
            {
                if (!first)
                {
                    if (!startup) reveal.Set();
                    return;
                }
                try
                {
                    using (var tray = new TrayApp(AppDomain.CurrentDomain.BaseDirectory, reveal, startup))
                        Application.Run(tray);
                }
                catch (Exception error)
                {
                    if (!startup) MessageBox.Show(error.Message, "NTUT AutoVPN", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }
    }

    internal sealed class Preferences
    {
        internal static readonly int[] Hours = { 2, 4, 6, 8 };
        internal static readonly int[] Minutes = { 0, 5, 10, 15, 30 };
        internal int Duration = 4, Warning = 5;
        internal bool Numeric;
        private readonly string path;

        internal Preferences(string root)
        {
            path = Path.Combine(root, "AutoVPN.ini");
            if (!File.Exists(path)) return;
            foreach (var line in File.ReadAllLines(path))
            {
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
            File.WriteAllLines(path, new[] { "hours=" + Duration, "minutes=" + Warning, "numeric=" + (Numeric ? 1 : 0) });
        }
    }

    internal sealed class TrayApp : ApplicationContext
    {
        private readonly VpnServiceClient service;
        private readonly Preferences prefs;
        private readonly EventWaitHandle reveal;
        private readonly Reminder reminder = new Reminder();
        private readonly NotifyIcon tray = new NotifyIcon();
        private readonly ContextMenuStrip menu = new ContextMenuStrip();
        private readonly Dictionary<Command, ToolStripMenuItem> commands = new Dictionary<Command, ToolStripMenuItem>();
        private readonly ToolStripMenuItem header = new ToolStripMenuItem { Enabled = false };
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 100 };
        private readonly Dashboard panel;
        private Session session = new Session { State = State.Unknown, Detail = "讀取連線狀態中" };
        private bool polling, executing, closing, quietFirstRead;
        private DateTime nextRead, cooldown;
        private string iconKey;
        private bool Busy { get { return executing || DateTime.UtcNow < cooldown; } }

        internal TrayApp(string root, EventWaitHandle reveal, bool startup)
        {
            this.reveal = reveal;
            quietFirstRead = startup;
            service = new VpnServiceClient(root);
            prefs = new Preferences(root);
            panel = new Dashboard(Execute, p => menu.Show(p));
            menu.Items.Add(header);
            menu.Items.Add(new ToolStripSeparator());
            AddCommand("連線", Command.Connect);
            AddCommand("重新連線…", Command.Reconnect);
            AddCommand("中斷連線…", Command.Disconnect);
            AddCommand("檢查並修復路由…", Command.Repair);
            menu.Items.Add(new ToolStripSeparator());
            AddCommand("設定帳密…", Command.Credentials);
            AddCommand("查看日誌", Command.Log);
            AddChoices("到期提醒", Preferences.Minutes, v => v == 0 ? "關閉" : "提前 " + v + " 分鐘",
                () => prefs.Warning, v => prefs.Warning = v);
            AddChoices("預估連線時限", Preferences.Hours, v => v + " 小時",
                () => prefs.Duration, v => prefs.Duration = v);
            var numeric = new ToolStripMenuItem("圖示顯示剩餘分鐘") { Checked = prefs.Numeric, CheckOnClick = true };
            numeric.Click += delegate { prefs.Numeric = numeric.Checked; Save(); };
            menu.Items.Add(numeric);
            var shortcut = new StartupShortcut(Environment.GetFolderPath(Environment.SpecialFolder.Startup,
                Environment.SpecialFolderOption.DoNotVerify), Application.ExecutablePath);
            var startupItem = new StartupMenuItem(shortcut, Notify);
            menu.Items.Add(startupItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("結束系統匣（保留 VPN）", null, delegate { ExitThread(); });
            menu.Opening += delegate { startupItem.RefreshState(); RefreshView(); };
            tray.ContextMenuStrip = menu;
            tray.MouseClick += delegate(object sender, MouseEventArgs e) {
                if (e.Button == MouseButtons.Left) panel.Reveal(Cursor.Position);
            };
            RefreshView();
            tray.Visible = true;
            timer.Tick += Tick;
            timer.Start();
        }

        private void AddCommand(string text, Command action)
        {
            var item = new ToolStripMenuItem(text);
            item.Click += delegate { Execute(action); };
            commands.Add(action, item);
            menu.Items.Add(item);
        }

        private void AddChoices(string name, int[] values, Func<int, string> format, Func<int> current, Action<int> set)
        {
            var group = new ToolStripMenuItem(name);
            foreach (int value in values)
            {
                var option = new ToolStripMenuItem(format(value));
                option.Click += delegate { set(value); Save(); };
                group.DropDownOpening += delegate { option.Checked = current() == value; };
                group.DropDownItems.Add(option);
            }
            menu.Items.Add(group);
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
            if (reveal.WaitOne(0)) panel.Reveal(new Point(Screen.PrimaryScreen.WorkingArea.Right, Screen.PrimaryScreen.WorkingArea.Bottom));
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
            header.Text = session.Online ? TrayText.RemainingLabel(session) + "  " + Session.Clock(left) : session.Detail;
            foreach (var entry in commands)
                entry.Value.Enabled = !Busy && VpnServiceClient.Allowed(entry.Key, session);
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
            panel.RefreshSession(session, now, prefs.Duration, prefs.Warning, Busy);
        }

        private static bool Confirm(Command action)
        {
            string question;
            switch (action)
            {
                case Command.Connect: question = "使用已儲存的帳密連線？"; break;
                case Command.Reconnect: question = "中斷目前的 VPN 並重新登入？SSH 和遠端桌面會中斷。"; break;
                case Command.Disconnect: question = "確定要中斷目前的 VPN？"; break;
                case Command.Repair: question = "檢查並修復目前 VPN 的暫時路由？此操作不會登入。"; break;
                default: return true;
            }
            if (action == Command.Connect || action == Command.Reconnect)
                question += "\n\n驗證失敗不會自動重試。學校連續三次失敗會鎖 IP，請先確認帳密。";
            return MessageBox.Show(question, "NTUT AutoVPN", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        private async void Execute(Command action)
        {
            if (Busy || !VpnServiceClient.Allowed(action, session)) return;
            var expected = session;
            executing = true;
            try
            {
                panel.Hide();
                if (!Confirm(action) || closing) return;
                if (action == Command.Connect || action == Command.Reconnect) cooldown = DateTime.UtcNow.AddSeconds(15);
                await Task.Run(() => service.Run(action, expected));
            }
            catch (Win32Exception error) { if (error.NativeErrorCode != 1223) Notify(error.Message); }
            catch (Exception error) { Notify(error.Message); }
            finally { executing = false; nextRead = DateTime.MinValue; }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !closing)
            {
                closing = true;
                timer.Dispose();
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
