using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AutoVPN
{
    internal enum StartupState { Off, On, OtherCopy, Conflict }

    // The shortcut is the setting. Copying AutoVPN.ini cannot opt another user in.
    internal sealed class StartupShortcut
    {
        internal const string Argument = "--startup";
        internal const string FileName = "NTUT AutoVPN.lnk";
        private const string Description = "NTUT AutoVPN - 僅啟動系統匣";
        private readonly string folder, executable;
        internal string LinkPath { get { return Path.Combine(folder, FileName); } }

        internal StartupShortcut(string folder, string executable)
        {
            this.folder = folder;
            this.executable = executable;
        }

        internal StartupState Read()
        {
            if (String.IsNullOrEmpty(folder)) throw new DirectoryNotFoundException("找不到個人啟動資料夾。");
            string path = Path.Combine(folder, FileName);
            if (!File.Exists(path)) return StartupState.Off;
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return StartupState.Conflict;
            return Inspect(path);
        }

        private StartupState Inspect(string path)
        {
            var state = StartupState.Conflict;
            WithLink(path, link =>
            {
                if (link.Description != Description || link.Arguments != Argument) return;
                state = String.Equals((string)link.TargetPath, executable, StringComparison.OrdinalIgnoreCase)
                    ? StartupState.On : StartupState.OtherCopy;
            });
            return state;
        }

        // WScript.Shell opens an existing shortcut or prepares a new one in memory.
        // Only the explicit menu action below calls Save.
        private static void WithLink(string path, Action<dynamic> use)
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
            try
            {
                dynamic link = shell.CreateShortcut(path);
                try { use((object)link); }
                finally { Marshal.FinalReleaseComObject((object)link); }
            }
            finally { Marshal.FinalReleaseComObject((object)shell); }
        }

        internal void Toggle(StartupState expected)
        {
            if (expected == StartupState.Conflict || Read() != expected)
                throw new InvalidOperationException("啟動捷徑已變更，請重新開啟選單。");

            string path = Path.Combine(folder, FileName);
            if (expected == StartupState.On)
            {
                File.Delete(path);
                return;
            }

            Directory.CreateDirectory(folder);
            string pending = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".lnk");
            try
            {
                WithLink(pending, link =>
                {
                    link.TargetPath = executable;
                    link.WorkingDirectory = Path.GetDirectoryName(executable);
                    link.Arguments = Argument;
                    link.Description = Description;
                    link.Save();
                });
                if (Inspect(pending) != StartupState.On || Read() != expected)
                    throw new IOException("無法確認啟動捷徑，已取消變更。");
                if (expected == StartupState.OtherCopy) File.Replace(pending, path, null);
                else File.Move(pending, path);
            }
            finally { if (File.Exists(pending)) File.Delete(pending); }
        }
    }

    internal sealed class StartupMenuItem : TrayMenuItem
    {
        private const string Label = "登入 Windows 時啟動系統匣";
        private readonly StartupShortcut shortcut;
        private readonly Action<string> notify;
        private StartupState state;

        internal StartupMenuItem(StartupShortcut shortcut, Action<string> notify) : base(Label, MenuSymbol.Startup)
        {
            this.shortcut = shortcut;
            this.notify = notify;
            ToolTipText = "只啟動系統匣，不會自動連線 VPN。";
        }

        internal void RefreshState()
        {
            try
            {
                state = shortcut.Read();
                Checked = state == StartupState.On;
                Enabled = state != StartupState.Conflict;
                Text = state == StartupState.Conflict ? Label + "（同名捷徑已存在）" :
                    state == StartupState.OtherCopy ? Label + "（切換至此版本…）" : Label;
            }
            catch (Exception)
            {
                Enabled = Checked = false;
                Text = Label + "（無法讀取捷徑）";
            }
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            if (state == StartupState.OtherCopy &&
                MessageBox.Show("啟動捷徑目前指向另一份 AutoVPN，要改用目前這份嗎？",
                    "NTUT AutoVPN", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            try { shortcut.Toggle(state); }
            catch (Exception error) { notify("無法變更系統匣啟動設定。" + error.Message); }
            finally { RefreshState(); }
        }
    }
}
