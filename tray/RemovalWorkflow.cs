using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace AutoVPN
{
    internal sealed class RemovalOutcome
    {
        internal bool Completed, Finishing;
        internal string Status;
        internal readonly List<string> Removed = new List<string>();
        internal readonly List<string> Kept = new List<string>();
        internal string Summary()
        {
            return Status + "\n\n已移除\n" + Lines(Removed) + "\n\n已保留\n" + Lines(Kept);
        }
        private static string Lines(List<string> list)
        {
            return list.Count == 0 ? "無" : String.Join("\n", list);
        }
    }

    internal sealed class RemovalWorkflow
    {
        private readonly Func<Session> snapshot;
        private readonly Func<Session, AdminResult> prepare;
        private readonly Action release;
        private readonly string maintenance, monitor;

        internal RemovalWorkflow(Func<Session> snapshot, Func<Session, AdminResult> prepare, Action release,
            string maintenance = @"Local\NTUT_AutoVPN_Maintenance", string monitor = @"Local\NTUT_AutoConnectVPN")
        {
            this.snapshot = snapshot;
            this.prepare = prepare;
            this.release = release;
            this.maintenance = maintenance;
            this.monitor = monitor;
        }

        // Run on one thread so the monitor mutex stays owned until commit.
        internal RemovalOutcome Execute(RemovalPlan plan, bool full, bool keepLog)
        {
            var outcome = new RemovalOutcome();
            outcome.Kept.AddRange(plan.Keep);
            if (!full) outcome.Kept.Add("程式及相依檔案");
            if (keepLog && plan.HasLog) outcome.Kept.Add("連線日誌");
            bool requested = false;
            Process finalizer = null;
            try
            {
                if (plan.Busy || (full && !plan.FullAllowed)) throw new IOException("目前無法安全移除。");
                bool first;
                using (var gate = new Mutex(false, maintenance, out first))
                {
                    if (!first) throw new IOException("另一個啟動或移除操作正在進行。");
                    plan.Revalidate(full, keepLog, false);
                    var expected = new AdminRequest(1, Command.PrepareRemoval, plan.Session, DateTime.UtcNow.Ticks);
                    if (!expected.Matches(snapshot())) throw new IOException("連線已變更，請重新預覽。");
                    if (full) finalizer = RemovalFinish.Start(plan.Executable);
                    if (plan.NeedsAdmin)
                    {
                        requested = true;
                        var status = prepare(plan.Session);
                        if (status == AdminResult.Cancelled || status == AdminResult.Changed ||
                            status == AdminResult.Expired || status == AdminResult.Cooldown)
                        {
                            outcome.Status = "已取消，沒有移除任何檔案。";
                            return outcome;
                        }
                        if (status != AdminResult.Submitted)
                            throw new IOException(status == AdminResult.InvalidPackage ? "檔案版本不符，無法確認清理程序。" :
                                "未能確認路由清理結果。請保留程式和路由紀錄，檢查連線狀態。");
                    }
                    // Same lock as Start-VpnService, including a previously queued BAT launch.
                    using (var lease = new Mutex(false, monitor))
                    {
                        bool owns = false;
                        try
                        {
                            try { owns = lease.WaitOne(0); }
                            catch (AbandonedMutexException) { owns = true; }
                            if (!owns) throw new IOException("監控仍在執行。");
                            var current = snapshot();
                            if (!current.CanStart || current.LastAttempt != plan.Session.LastAttempt)
                                throw new IOException("連線狀態已變更。");
                            release();
                            plan.RemoveFiles(full, keepLog, outcome.Removed);
                            outcome.Kept.AddRange(plan.Keep.Except(outcome.Kept).ToArray());
                            outcome.Status = (plan.Session.Online ? "VPN 已中斷。\n" : "") +
                                (full ? "程式檔案清理完成。" : "已清除個人資料，保留程式。");
                            if (full)
                            {
                                RemovalFinish.Commit(finalizer, outcome.Summary());
                                outcome.Finishing = true;
                            }
                            outcome.Completed = true;
                        }
                        finally { if (owns) lease.ReleaseMutex(); }
                    }
                }
            }
            catch (Exception error)
            {
                var win32 = error as Win32Exception;
                if (win32 != null && win32.NativeErrorCode == 1223)
                    outcome.Status = "已取消 Windows 授權，未移除任何檔案。";
                else
                {
                    outcome.Status = "移除未完成。\n" + error.Message;
                    if (requested && plan.Session.Online)
                    {
                        try { if (snapshot().CanStart) outcome.Status = "VPN 已中斷。\n" + outcome.Status; }
                        catch (Exception) { outcome.Status += "\n請確認 VPN 狀態。"; }
                    }
                }
            }
            finally
            {
                RemovalFinish.Cancel(finalizer);
                if (!outcome.Completed && (!full || plan.FullAllowed))
                {
                    outcome.Kept.AddRange(plan.Targets(full, keepLog).Select(plan.Display).Except(outcome.Removed));
                    if (full) outcome.Kept.Add("AutoVPN.exe");
                }
            }
            return outcome;
        }
    }
}
