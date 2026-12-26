using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AutoVPN
{
    // Use the dashboard's single DPI conversion for both fonts and spacing.
    // The footer owns its own row, outside both scrollable regions.
    internal class TrayDialog : Form
    {
        protected static readonly Color Surface = Color.FromArgb(30, 43, 61);
        protected static readonly Color Muted = Color.FromArgb(179, 196, 216);
        protected static readonly Color Divider = Color.FromArgb(54, 71, 93);
        protected readonly Font Small, Strong, Heading, PathFont;
        private readonly Font regular;
        protected readonly Panel Body;
        protected readonly TableLayoutPanel Footer;
        private readonly float scale;
        private readonly Icon shield;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // Older Windows releases ignore the unsupported title-bar attribute.
            const int UseImmersiveDarkMode = 20;
            int enabled = 1;
            DwmSetWindowAttribute(Handle, UseImmersiveDarkMode, ref enabled, sizeof(int));
        }

        protected int Px(int value) { return (int)Math.Round(value * scale); }

        internal TrayDialog(string title, Size size, float dpi = 0, Size workArea = default(Size))
        {
            SuspendLayout();
            AutoScaleMode = AutoScaleMode.None;
            if (dpi <= 0) using (var g = Graphics.FromHwnd(IntPtr.Zero)) dpi = g.DpiX;
            scale = dpi / 96f;
            if (workArea.IsEmpty) workArea = Screen.FromPoint(Cursor.Position).WorkingArea.Size;
            Text = "NTUT AutoVPN  ·  " + title;
            Icon = shield = Artwork.Make(Artwork.Mint, null);
            StartPosition = FormStartPosition.CenterScreen;
            MinimizeBox = MaximizeBox = false;
            BackColor = Color.FromArgb(21, 30, 44);
            ForeColor = Color.FromArgb(241, 246, 252);
            Font = regular = new Font("Microsoft JhengHei UI", Px(14), FontStyle.Regular, GraphicsUnit.Pixel);
            Small = new Font(Font.FontFamily, Px(13), FontStyle.Regular, GraphicsUnit.Pixel);
            PathFont = new Font("Segoe UI", Px(13), FontStyle.Regular, GraphicsUnit.Pixel);
            Strong = new Font(Font.FontFamily, Px(14), FontStyle.Bold, GraphicsUnit.Pixel);
            Heading = new Font(Font.FontFamily, Px(21), FontStyle.Bold, GraphicsUnit.Pixel);
            ClientSize = new Size(Px(size.Width), Px(size.Height));
            Size = new Size(Math.Min(Width, workArea.Width), Math.Min(Height, workArea.Height));
            MinimumSize = new Size(Math.Min(Width, Px(528)), Math.Min(Height, Px(464)));

            var frame = Grid(100);
            frame.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            frame.RowStyles.Add(new RowStyle(SizeType.Absolute, Px(74)));
            Body = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, AutoScroll = true };
            frame.Controls.Add(Body, 0, 0);
            Footer = Grid(100);
            Footer.Padding = new Padding(Px(24), Px(16), Px(24), Px(18));
            Footer.Paint += delegate(object sender, PaintEventArgs e) {
                using (var pen = new Pen(Divider)) e.Graphics.DrawLine(pen, 0, 0, Footer.Width, 0);
            };
            frame.Controls.Add(Footer, 0, 1);
            Controls.Add(frame);
            ResumeLayout(true);
        }

        protected static TableLayoutPanel Grid(params int[] widths)
        {
            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = widths.Length };
            foreach (var width in widths) grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, width));
            return grid;
        }

        protected Label Caption(string text, Color color, Font face = null)
        {
            return new Label { AutoSize = true, Dock = DockStyle.Fill, Text = text, ForeColor = color,
                Font = face ?? Font, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft, Margin = Padding.Empty };
        }

        protected Button ActionButton(string text, DialogResult result, int width)
        {
            int column = Footer.ColumnCount++;
            Footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Px(width + 10)));
            var button = new Button { Text = text, DialogResult = result, Dock = DockStyle.Fill, Font = Strong,
                FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(44, 60, 81), Cursor = Cursors.Hand,
                Margin = new Padding(Px(10), 0, 0, 0), UseVisualStyleBackColor = false };
            button.FlatAppearance.BorderSize = 0;
            Footer.Controls.Add(button, column, 0);
            return button;
        }

        internal void ShowReport(string report, bool success)
        {
            Body.Padding = new Padding(Px(24), Px(20), Px(24), Px(14));
            Body.Controls.Add(new TextBox { Dock = DockStyle.Fill, ReadOnly = true, Multiline = true,
                ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None, BackColor = BackColor,
                ForeColor = ForeColor, Text = report.Replace("\r\n", "\n").Replace("\n", "\r\n") });
            var ok = ActionButton("關閉", DialogResult.OK, 110);
            ok.BackColor = success ? Artwork.Mint : Artwork.Amber;
            ok.ForeColor = BackColor;
            AcceptButton = CancelButton = ok;
            ActiveControl = ok;
            ShowDialog();
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing && regular != null)
            {
                regular.Dispose();
                PathFont.Dispose();
                Small.Dispose();
                Strong.Dispose();
                Heading.Dispose();
                shield.Dispose();
            }
        }
    }
}
