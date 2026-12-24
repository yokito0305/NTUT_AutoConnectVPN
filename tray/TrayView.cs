using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace AutoVPN
{
    internal static class TrayText
    {
        // NTUT VPN FAQ: https://cnc.ntut.edu.tw/p/404-1004-61679.php?Lang=zh-tw
        internal const string LockoutWarning = "帳密輸錯 3 次會鎖定帳號，請停止重試。";
        internal const string LockoutRetry = "反覆重試可能讓鎖定延長至數小時。";

        internal static string RemainingLabel(Session session)
        {
            return session.Expires.HasValue ? "剩餘時間" : "預估剩餘";
        }

        internal static string Tooltip(Session session, DateTime now, int hours)
        {
            // Keep the native tooltip within the .NET Framework limit without cutting a line.
            var status = session.Online && session.RouteError ? "路由異常" : session.Detail;
            string title = "NTUT AutoVPN · " + status;
            if (!session.Online) return title;
            return title + "\n" + RemainingLabel(session) + "　" + Session.Clock(session.Remaining(now, hours)) +
                "\n" + session.DeadlineLabel + "　" + session.Deadline(hours).ToString("HH:mm");
        }
    }

    internal static class Artwork
    {
        internal static readonly Color Mint = Color.FromArgb(71, 222, 183);
        internal static readonly Color Amber = Color.FromArgb(255, 190, 83);
        internal static readonly Color Red = Color.FromArgb(255, 117, 126);
        internal static readonly Color Dim = Color.FromArgb(154, 172, 194);
        internal static Color Accent(Session s, TimeSpan left, int reminder)
        {
            if (s.RouteError || s.State == State.Failed) return Red;
            if (s.State == State.Starting || s.Online && left.TotalMinutes <= reminder) return Amber;
            return s.Online ? Mint : Dim;
        }

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr handle);

        internal static Icon Make(Color color, string digits)
        {
            using (var b = new Bitmap(64, 64))
            using (var g = Graphics.FromImage(b))
            using (var fill = new SolidBrush(color))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                if (String.IsNullOrEmpty(digits))
                {
                    using (var p = new GraphicsPath())
                    {
                        p.AddLines(new[] { new Point(4, 12), new Point(32, 2), new Point(60, 12) });
                        p.AddBezier(60, 12, 61, 39, 53, 53, 32, 63);
                        p.AddBezier(32, 63, 11, 53, 3, 39, 4, 12);
                        g.FillPath(fill, p);
                    }
                    using (var pen = new Pen(Color.FromArgb(13, 33, 48), 7))
                    {
                        pen.LineJoin = LineJoin.Round;
                        g.DrawLines(pen, new[] { new Point(17, 40), new Point(17, 23), new Point(32, 36), new Point(47, 23), new Point(47, 40) });
                    }
                }
                else
                {
                    g.FillRectangle(fill, 0, 5, 64, 54);
                    using (var font = new Font("Arial", digits.Length > 2 ? 33 : 46, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
                        g.DrawString(digits, font, Brushes.Black, new RectangleF(-6, 1, 76, 64), center);
                }
                var h = b.GetHicon();
                try { using (var icon = Icon.FromHandle(h)) return (Icon)icon.Clone(); }
                finally { DestroyIcon(h); }
            }
        }
    }
}
