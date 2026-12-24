using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace AutoVPN
{
    internal enum State { Offline, Starting, Online, Failed, Unknown }

    internal sealed class Session
    {
        internal State State;
        internal int MonitorId, ClientId;
        internal long MonitorTicks, ClientTicks;
        internal DateTime Started, LastAttempt;
        internal DateTime? Expires;
        internal TunnelInfo Tunnel = new TunnelInfo();
        internal RouteState Routing = RouteState.Pending;
        internal int RouteIndex;
        internal string RouteAlias;
        internal string[] Networks = new string[0];
        internal string[] Repairs = new string[0];
        internal bool RouteError { get { return Routing == RouteState.Error; } }
        internal string Route
        {
            get
            {
                switch (Routing)
                {
                    case RouteState.Checking: return "檢查中";
                    case RouteState.Normal: return "正常";
                    case RouteState.Repaired: return "已修復";
                    case RouteState.Error: return "異常";
                    default: return "待確認";
                }
            }
        }
        internal string Detail = "等待連線";
        internal bool Online { get { return State == State.Online; } }
        internal bool CanStart { get { return (State == State.Offline || State == State.Failed) && MonitorId == 0 && ClientId == 0; } }
        internal string Key { get { return MonitorId + "/" + ClientId + "/" + Started.Ticks; } }
        internal DateTime Deadline(int hours) { return Expires ?? Started.AddHours(hours); }
        internal string DeadlineLabel { get { return Expires.HasValue ? "驗證到期" : "預估到期"; } }
        internal TimeSpan Remaining(DateTime now, int hours) { return Deadline(hours) - now; }
        internal static string Clock(TimeSpan value)
        {
            if (value <= TimeSpan.Zero) return "00:00:00";
            return String.Format("{0:00}:{1:00}:{2:00}", (int)value.TotalHours, value.Minutes, value.Seconds);
        }

        // Fold only recognized events from the active monitor. Never display raw log lines.
        internal static Session Read(IEnumerable<string> lines, int monitor, int client, DateTime clientStart)
        {
            var result = new Session { MonitorId = monitor, ClientId = client };
            bool active = false, failed = false, established = false;
            foreach (string line in lines)
            {
                DateTime when;
                if (line.Length < 23 || line[0] != '[' ||
                    !DateTime.TryParseExact(line.Substring(1, 19), "yyyy-MM-dd HH:mm:ss",
                        CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out when)) continue;
                string message = line.Substring(22);
                if (message.StartsWith("=== VPN monitor started") || message.StartsWith("Attempting to connect"))
                {
                    result.LastAttempt = when;
                    if (message.StartsWith("===")) active = message.Contains("Service PID: " + monitor + ")");
                    established = failed = false;
                    result.Tunnel = new TunnelInfo();
                    result.Expires = null;
                    result.Routing = RouteState.Pending;
                    result.RouteIndex = 0;
                    result.Networks = new string[0];
                    result.Repairs = new string[0];
                    result.Detail = "連線中";
                }
                else if (message.StartsWith("Authentication failed") || message.StartsWith("Tunnel setup timed out") ||
                         message.StartsWith("VPN session error") || message.StartsWith("No valid saved credential") ||
                         message.StartsWith("Tray runtime check failed"))
                {
                    failed = true;
                    established = false;
                    result.Detail = message.StartsWith("Tray runtime") ? "程式檔案驗證失敗" :
                        message.StartsWith("No valid saved") ? "無法讀取帳密，請重新設定" :
                        message.StartsWith("Authentication") ? "驗證失敗，已停止重試" :
                        message.StartsWith("Tunnel") ? "連線逾時" : "連線失敗，請查看日誌";
                }
                else if (message.StartsWith("OpenConnect exited") || message.StartsWith("Established tunnel ended"))
                {
                    established = false;
                    result.Detail = "等待服務重連";
                }
                else if (message.StartsWith("VPN tunnel established."))
                {
                    established = true;
                    result.Started = when;
                    result.Routing = RouteState.Checking;
                }
                else if (message.StartsWith("Session authentication will expire at "))
                {
                    DateTime date;
                    var text = Regex.Replace(message.Substring("Session authentication will expire at ".Length).Trim(), @"\s+", " ");
                    if (DateTime.TryParseExact(text, new[] { "ddd MMM d HH:mm:ss yyyy", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd'T'HH:mm:ssK" },
                        CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out date) && date > when)
                        result.Expires = date;
                }
                else if (message.StartsWith("Waiting for VPN network configuration"))
                    result.Routing = RouteState.Checking;
                else if (message.StartsWith("VPN route scope: "))
                {
                    string[] scope = message.Substring("VPN route scope: ".Length).Split(' ');
                    int index;
                    result.RouteIndex = scope.Length == 2 && Int32.TryParse(scope[0], out index) && index > 0 ? index : -1;
                    result.Networks = result.RouteIndex > 0 ? scope[1].Split(',') : new string[0];
                }
                else if (message.StartsWith("Verified temporary VPN routes: "))
                {
                    result.Repairs = message.Substring("Verified temporary VPN routes: ".Length).Split(new[] { ", " }, StringSplitOptions.None);
                    result.Routing = RouteState.Pending;
                }
                else if (message.StartsWith("No eligible split route")) result.Routing = RouteState.Pending;
                else if (message.StartsWith("Route check failed") || message.StartsWith("Could not start route"))
                    result.Routing = RouteState.Error;
                result.Tunnel.Record(when, message);
            }
            if (client != 0 && (!active || monitor == 0 || (established && result.Started.AddSeconds(2) < clientStart)))
            {
                result.State = State.Unknown;
                result.Detail = "尚未確認隧道";
            }
            else if (failed) result.State = State.Failed;
            else if (client != 0 && !established) result.State = State.Starting;
            else if (client != 0)
            {
                result.State = State.Online;
                result.Detail = "已連線";
                if (result.Expires <= result.Started) result.Expires = null;
            }
            else if (monitor != 0) result.State = State.Starting;
            else { result.State = State.Offline; result.Detail = "未連線"; }
            return result;
        }
    }

    internal sealed class Reminder
    {
        private string session;
        private bool warned, elapsed;
        internal string Check(Session current, DateTime now, int hours, int minutes)
        {
            if (!current.Online || minutes == 0) return null;
            if (session != current.Key) { session = current.Key; warned = elapsed = false; }
            var left = current.Remaining(now, hours);
            if (left <= TimeSpan.Zero)
            {
                if (elapsed) return null;
                elapsed = warned = true;
                return "已達" + current.DeadlineLabel + "時間，請確認連線。此提醒不會發起登入。";
            }
            if (warned || left.TotalMinutes > minutes) return null;
            warned = true;
            return "距離" + current.DeadlineLabel + "時間約 " + Math.Ceiling(left.TotalMinutes) +
                " 分鐘。請留意 SSH 或遠端桌面工作。";
        }
    }
}
