using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace AutoVPN
{
    // Segoe MDL2 Assets, included with Windows 10 and later.
    internal enum MenuSymbol
    {
        Status = 0, Shield = 0xEA18, Mode = 0xE8AB, Connect = 0xE705, Reconnect = 0xE72C,
        Disconnect = 0xE7E8, Repair = 0xE90F, Credentials = 0xE8D7, Log = 0xE7C3,
        Reminder = 0xEA8F, Duration = 0xE916, Numeric = 0xECA5, Startup = 0xE7C4,
        Updates = 0xE895, Release = 0xE7EF, Remove = 0xE74D, Exit = 0xE89F
    }

    internal class TrayMenuItem : ToolStripMenuItem
    {
        internal readonly MenuSymbol Symbol;
        internal string Value { get; private set; }

        internal TrayMenuItem(string text, MenuSymbol symbol) : base(text)
        {
            Symbol = symbol;
            Name = symbol.ToString();
        }

        internal void SetValue(string value)
        {
            if (Value == value) return;
            Value = AccessibleDescription = value;
            Invalidate();
        }
    }

    // The dashboard and notification icon share one menu, including all command guards.
    internal sealed class TrayMenu : ContextMenuStrip
    {
        internal readonly TrayMenuItem Updates = new TrayMenuItem("檢查更新…", MenuSymbol.Updates);
        internal readonly TrayMenuItem Release = new TrayMenuItem("釋放管理員權限", MenuSymbol.Release);
        internal readonly TrayMenuItem Remove = new TrayMenuItem("移除 AutoVPN…", MenuSymbol.Remove);
        internal readonly TrayMenuItem Exit = new TrayMenuItem("結束系統匣（保留 VPN）", MenuSymbol.Exit);
        private readonly TrayMenuItem status = new TrayMenuItem("", MenuSymbol.Status) { Enabled = false };
        private readonly TrayMenuItem authority = new TrayMenuItem("一般權限", MenuSymbol.Shield) { Enabled = false };
        private readonly TrayMenuItem modes = new TrayMenuItem("下次連線模式", MenuSymbol.Mode);
        private readonly TrayMenuItem warning = new TrayMenuItem("到期提醒", MenuSymbol.Reminder);
        private readonly TrayMenuItem duration = new TrayMenuItem("預估連線時限", MenuSymbol.Duration);
        private readonly TrayMenuItem numeric = new TrayMenuItem("圖示顯示剩餘分鐘", MenuSymbol.Numeric) { CheckOnClick = true };
        private readonly Dictionary<Command, TrayMenuItem> commands = new Dictionary<Command, TrayMenuItem>();
        private readonly Action<Command> execute;
        private readonly Preferences prefs;
        private readonly TrayMenuRenderer theme;

        internal TrayMenu(Preferences prefs, StartupMenuItem startup, Action<Command> execute,
            Action<TransportMode> selectMode, Action save, float dpi = 0)
        {
            this.prefs = prefs;
            this.execute = execute;
            Items.Add(status);
            Items.Add(authority);
            Items.Add(new ToolStripSeparator());
            AddCommand("連線", MenuSymbol.Connect, Command.Connect);
            AddCommand("重新連線…", MenuSymbol.Reconnect, Command.Reconnect);
            AddCommand("中斷連線…", MenuSymbol.Disconnect, Command.Disconnect);
            AddCommand("檢查並修復路由…", MenuSymbol.Repair, Command.Repair);
            AddChoices(modes, (TransportMode[])Enum.GetValues(typeof(TransportMode)), m => m.Option(),
                () => prefs.Mode, selectMode);
            Items.Add(new ToolStripSeparator());
            AddCommand("設定帳密…", MenuSymbol.Credentials, Command.Credentials);
            AddCommand("查看日誌", MenuSymbol.Log, Command.Log);
            Items.Add(new ToolStripSeparator());
            AddChoices(warning, Preferences.Minutes, WarningLabel, () => prefs.Warning,
                v => { prefs.Warning = v; save(); });
            AddChoices(duration, Preferences.Hours, DurationLabel, () => prefs.Duration,
                v => { prefs.Duration = v; save(); });
            numeric.Click += delegate { prefs.Numeric = numeric.Checked; save(); };
            Items.Add(numeric);
            Items.Add(startup);
            Items.Add(new ToolStripSeparator());
            Updates.SetValue(AppVersion.Display);
            Items.Add(Updates);
            Items.Add(Release);
            Items.Add(Remove);
            Items.Add(Exit);
            if (dpi <= 0) using (var g = Graphics.FromHwnd(IntPtr.Zero)) dpi = g.DpiX;
            theme = new TrayMenuRenderer(dpi / 96f);
            theme.Apply(this);
            Opening += delegate { startup.RefreshState(); };
        }

        protected override void OnOpening(System.ComponentModel.CancelEventArgs e)
        {
            base.OnOpening(e);
            if (!e.Cancel) theme.SizeMenu(this);
        }

        private static string WarningLabel(int value) { return value == 0 ? "關閉" : "提前 " + value + " 分鐘"; }
        private static string DurationLabel(int value) { return value + " 小時"; }

        private void AddCommand(string text, MenuSymbol symbol, Command action)
        {
            var item = new TrayMenuItem(text, symbol);
            item.Click += delegate { execute(action); };
            commands.Add(action, item);
            Items.Add(item);
        }

        private void AddChoices<T>(TrayMenuItem group, T[] values, Func<T, string> label, Func<T> current, Action<T> set)
        {
            foreach (var value in values)
            {
                var option = new ToolStripMenuItem(label(value));
                option.Click += delegate { set(value); };
                group.DropDownOpening += delegate { option.Checked = EqualityComparer<T>.Default.Equals(current(), value); };
                group.DropDownItems.Add(option);
            }
            Items.Add(group);
        }

        internal void SetAuthority(bool active, bool waiting = false)
        {
            authority.Text = waiting ? (active ? "等待操作確認" : "等待管理員授權") :
                (active ? "管理員權限已啟用" : "一般權限");
            Release.Available = active;
        }

        internal void RefreshSession(Session session, TimeSpan left, bool busy, bool executing)
        {
            status.Text = session.Online ? (session.RouteError ? "路由異常" : "已連線") : session.Detail;
            status.ForeColor = Artwork.Accent(session, left, prefs.Warning);
            status.SetValue(session.Online ? TrayText.RemainingLabel(session) + "  " + Session.Clock(left) : null);
            modes.SetValue(prefs.Mode.Label());
            warning.SetValue(WarningLabel(prefs.Warning));
            duration.SetValue(DurationLabel(prefs.Duration));
            numeric.Checked = prefs.Numeric;
            Updates.Enabled = Release.Enabled = Exit.Enabled = modes.Enabled = !executing;
            Remove.Enabled = !busy;
            commands[Command.Connect].Available = !session.Online;
            commands[Command.Reconnect].Available = session.Online;
            commands[Command.Disconnect].Available = session.Online;
            commands[Command.Repair].Available = session.Online;
            foreach (var entry in commands)
                entry.Value.Enabled = !busy && VpnServiceClient.Allowed(entry.Key, session);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing && theme != null) theme.Dispose();
        }
    }
}
