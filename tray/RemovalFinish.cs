using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace AutoVPN
{
    // Host the final step outside the install directory. Loading the verified
    // assembly from bytes avoids holding the very EXE that must be removed.
    // No path, deletion list or command comes from a CLI argument or IPC client.
    public static class RemovalFinish
    {
        internal static Process Start(RemovalFile exe)
        {
            exe.Recheck();
            int pid;
            using (var self = Process.GetCurrentProcess())
            {
                if (!String.Equals(exe.PathName, self.MainModule.FileName, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("無法核對這份 AutoVPN.exe。");
                pid = self.Id;
            }
            string script = "$ErrorActionPreference='Stop'; $p=Get-Process -Id " + pid +
                "; $bytes=[IO.File]::ReadAllBytes($p.MainModule.FileName);" +
                " $sha=[Security.Cryptography.SHA256]::Create();" +
                " if ([BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-','') -ne '" + exe.Hash + "') {exit 1};" +
                " [void][Reflection.Assembly]::Load($bytes); [AutoVPN.RemovalFinish]::WaitForTray($p)";
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                "-NoProfile -NonInteractive -STA -Command \"" + script + "\"") {
                WorkingDirectory = Environment.SystemDirectory, UseShellExecute = false,
                CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true
            };
            var child = Process.Start(start);
            try
            {
                var ready = child.StandardOutput.ReadLineAsync();
                if (!ready.Wait(10000) || ready.Result != exe.Identity)
                    throw new IOException("無法確認移除收尾程序。");
                return child;
            }
            catch { Cancel(child); throw; }
        }

        internal static void Cancel(Process child)
        {
            if (child == null) return;
            try { child.StandardInput.Close(); }
            catch (IOException) { /* Closed worker. No retry. */ }
            finally { child.Dispose(); }
        }

        internal static void Commit(Process child, string summary)
        {
            child.StandardInput.WriteLine("finish");
            child.StandardInput.WriteLine(Convert.ToBase64String(Encoding.UTF8.GetBytes(summary)));
            child.StandardInput.Flush();
        }

        public static void WaitForTray(Process parent)
        {
            if (AdminPipe.IsAdmin() || parent.HasExited || RemovalPlan.PackageManifest().Length == 0) return;
            string path = parent.MainModule.FileName;
            string root = Path.GetDirectoryName(path);
            if (Path.GetFileName(path) != "AutoVPN.exe" || RemovalPlan.Development(root)) return;
            var folder = new RemovalFile(root, null, true);
            var exe = new RemovalFile(path, "");
            Console.WriteLine(exe.Identity);
            if (Console.ReadLine() != "finish") return;
            string encoded = Console.ReadLine();
            if (String.IsNullOrEmpty(encoded)) return;
            string report = Encoding.UTF8.GetString(Convert.FromBase64String(encoded));
            try
            {
                if (!parent.WaitForExit(15000)) throw new IOException("系統匣仍在執行。");
                bool empty = Finish(folder, exe);
                RemovalDialog.ShowResult("已移除這份 AutoVPN.exe。" + (empty ? "" : "\n資料夾仍有內容或使用中，已保留。") +
                    "\n\n" + report, true);
            }
            catch (Exception e)
            {
                RemovalDialog.ShowResult("未能完成移除 AutoVPN.exe，請確認程式已關閉。\n" + e.Message + "\n\n" + report, false);
            }
        }

        internal static bool Finish(RemovalFile folder, RemovalFile exe)
        {
            folder.Recheck();
            if (RemovalPlan.Development(folder.PathName) || RemovalPlan.SpecialFolder(folder.PathName) ||
                exe.PathName != Path.Combine(folder.PathName, "AutoVPN.exe")) throw new IOException("移除位置已變更。");
            using (var file = exe.Reserve()) file.Delete();
            if (RemovalHandle.Exists(exe.PathName)) throw new IOException("執行檔仍在使用中。");
            try
            {
                if (Directory.EnumerateFileSystemEntries(folder.PathName).Any()) return false;
                using (var dir = folder.Reserve()) dir.Delete();
                return !RemovalHandle.Exists(folder.PathName);
            }
            catch (Exception) { return false; }
        }
    }
}
