using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace VatSys.SkyLineAssignmentsPlugin
{
    internal sealed class SpeedAssignmentForm : Form
    {
        private const int NoHit = -1;
        private const int ClearHit = -2;
        private const int SpeedModeHit = -3;
        private const int MachModeHit = -4;

        private static readonly string[] IasOptions = BuildIasOptions();
        private static readonly string[] MachOptions = BuildMachOptions();

        private static readonly Color Background = Color.FromArgb(31, 31, 31);
        private static readonly Color HeaderBack = Color.FromArgb(45, 45, 45);
        private static readonly Color Border = Color.FromArgb(185, 185, 185);
        private static readonly Color InnerBorder = Color.FromArgb(95, 95, 95);
        private static readonly Color TextGrey = Color.FromArgb(150, 160, 168);
        private static readonly Color SelectedText = Color.FromArgb(80, 255, 80);

        private readonly string title;
        private readonly string currentToken;
        private bool machMode;
        private string[] options;
        private readonly int visibleRows = 9;
        private readonly int rowHeight = 24;
        private readonly int width = 132;
        private readonly int headerHeight = 25;
        private readonly int modeHeight = 28;
        private readonly int footerHeight = 31;
        private readonly int scrollWidth = 18;
        private int firstVisible;
        private int hoverIndex = NoHit;

        private SpeedAssignmentForm(string title, string currentToken, bool useMach, Point screenLocation)
        {
            this.title = String.IsNullOrWhiteSpace(title) ? "SPD" : title.Trim().ToUpperInvariant();
            this.currentToken = currentToken;
            machMode = ResolveInitialMode(currentToken, useMach);
            options = GetOptions();

            ClientSize = new Size(width, headerHeight + modeHeight + visibleRows * rowHeight + footerHeight + 2);
            Location = ConstrainToScreen(screenLocation, ClientSize);

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            BackColor = Background;
            Font = CreateVatSysFont(10.5f);

            int selected = IndexOf(currentToken);
            firstVisible = Math.Max(0, Math.Min(selected, Math.Max(0, options.Length - visibleRows)));
            hoverIndex = selected;

            Paint += Form_Paint;
            MouseDown += Form_MouseDown;
            MouseMove += Form_MouseMove;
            MouseWheel += Form_MouseWheel;
            MouseLeave += delegate { hoverIndex = -1; Invalidate(); };
            KeyDown += Form_KeyDown;
        }

        public string ResultToken { get; private set; }

        public static bool Prompt(Control owner, Point popupLocation, string title, string currentToken, bool useMach, out string token)
        {
            Point location = popupLocation == Point.Empty && owner != null
                ? owner.PointToScreen(Point.Empty)
                : popupLocation;

            using (var form = new SpeedAssignmentForm(title, currentToken, useMach, location))
            {
                IWin32Window dialogOwner = owner == null ? Form.ActiveForm : owner.FindForm();
                if (form.ShowDialog(dialogOwner) == DialogResult.OK)
                {
                    token = form.ResultToken;
                    return true;
                }
            }

            token = null;
            return false;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Focus();
        }

        private void Form_Paint(object sender, PaintEventArgs e)
        {
            e.Graphics.Clear(Background);

            using (var borderPen = new Pen(Border))
            using (var innerPen = new Pen(InnerBorder))
            using (var headerBrush = new SolidBrush(HeaderBack))
            {
                e.Graphics.DrawRectangle(borderPen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
                e.Graphics.FillRectangle(headerBrush, 1, 1, ClientSize.Width - 2, headerHeight - 1);
                e.Graphics.DrawLine(innerPen, 0, headerHeight, ClientSize.Width - 1, headerHeight);
            }

            TextRenderer.DrawText(e.Graphics, title, Font, new Rectangle(9, 2, width - 30, headerHeight - 2), TextGrey, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            TextRenderer.DrawText(e.Graphics, "X", Font, new Rectangle(width - 22, 2, 18, headerHeight - 2), TextGrey, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);

            for (int row = 0; row < visibleRows; row++)
            {
                int index = firstVisible + row;
                Rectangle rect = GetRowRect(row);
                DrawRow(e.Graphics, rect, index < options.Length ? options[index] : null, index == hoverIndex);
            }

            DrawModeToggle(e.Graphics);
            DrawScrollBar(e.Graphics);
            DrawFooter(e.Graphics);
        }

        private void DrawRow(Graphics graphics, Rectangle rect, string value, bool hovered)
        {
            using (var pen = new Pen(Border))
            using (var hoverBrush = new SolidBrush(Color.FromArgb(55, 55, 55)))
            {
                if (hovered)
                {
                    graphics.FillRectangle(hoverBrush, rect);
                }

                graphics.DrawRectangle(pen, rect);
            }

            if (value == null)
            {
                return;
            }

            TextRenderer.DrawText(graphics, value, Font, rect, hovered ? SelectedText : TextGrey, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
        }

        private void DrawModeToggle(Graphics graphics)
        {
            DrawModeButton(graphics, GetSpeedModeRect(), "SPD", !machMode, hoverIndex == SpeedModeHit);
            DrawModeButton(graphics, GetMachModeRect(), "MACH", machMode, hoverIndex == MachModeHit);
        }

        private void DrawModeButton(Graphics graphics, Rectangle rect, string text, bool active, bool hovered)
        {
            Color fill = active ? Color.FromArgb(60, 60, 60) : hovered ? Color.FromArgb(50, 50, 50) : Background;
            Color textColour = active ? SelectedText : TextGrey;

            using (var pen = new Pen(Border))
            using (var brush = new SolidBrush(fill))
            {
                graphics.FillRectangle(brush, rect);
                graphics.DrawRectangle(pen, rect);
            }

            TextRenderer.DrawText(graphics, text, Font, rect, textColour, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
        }

        private void DrawScrollBar(Graphics graphics)
        {
            int x = width - scrollWidth - 3;
            int y = ListTop + 2;
            int h = visibleRows * rowHeight - 2;

            using (var pen = new Pen(Border))
            using (var brush = new SolidBrush(Color.FromArgb(48, 48, 48)))
            using (var thumb = new SolidBrush(Color.FromArgb(128, 128, 128)))
            {
                graphics.FillRectangle(brush, x, y, scrollWidth, h);
                graphics.DrawRectangle(pen, x, y, scrollWidth, h);

                int thumbHeight = Math.Max(28, h * visibleRows / Math.Max(visibleRows, options.Length));
                int maxFirst = Math.Max(1, options.Length - visibleRows);
                int thumbY = y + 18 + ((h - 36 - thumbHeight) * firstVisible / maxFirst);
                graphics.FillRectangle(thumb, x + 5, thumbY, scrollWidth - 10, thumbHeight);

                DrawTriangle(graphics, new Point(x + scrollWidth / 2, y + 5), true);
                DrawTriangle(graphics, new Point(x + scrollWidth / 2, y + h - 6), false);
            }
        }

        private void DrawFooter(Graphics graphics)
        {
            Rectangle clearRect = GetClearRect();
            bool hovered = hoverIndex == ClearHit;

            using (var pen = new Pen(Border))
            using (var brush = new SolidBrush(hovered ? Color.FromArgb(55, 55, 55) : Background))
            {
                graphics.FillRectangle(brush, clearRect);
                graphics.DrawRectangle(pen, clearRect);
            }

            TextRenderer.DrawText(graphics, "---", Font, clearRect, hovered ? SelectedText : TextGrey, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
        }

        private void DrawTriangle(Graphics graphics, Point center, bool up)
        {
            Point[] points = up
                ? new[] { new Point(center.X, center.Y - 4), new Point(center.X - 5, center.Y + 4), new Point(center.X + 5, center.Y + 4) }
                : new[] { new Point(center.X, center.Y + 4), new Point(center.X - 5, center.Y - 4), new Point(center.X + 5, center.Y - 4) };

            using (var brush = new SolidBrush(Border))
            {
                graphics.FillPolygon(brush, points);
            }
        }

        private void Form_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Y < headerHeight && e.X > width - 26)
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }

            int index = HitTest(e.Location);
            if (index == SpeedModeHit)
            {
                SetMode(false);
                return;
            }

            if (index == MachModeHit)
            {
                SetMode(true);
                return;
            }

            if (index == ClearHit)
            {
                ResultToken = null;
                DialogResult = DialogResult.OK;
                Close();
                return;
            }

            if (index >= 0)
            {
                ResultToken = machMode ? "M" + options[index] : "S" + options[index];
                DialogResult = DialogResult.OK;
                Close();
            }
        }

        private void Form_MouseMove(object sender, MouseEventArgs e)
        {
            int index = HitTest(e.Location);
            if (index != hoverIndex)
            {
                hoverIndex = index;
                Invalidate();
            }
        }

        private void Form_MouseWheel(object sender, MouseEventArgs e)
        {
            ScrollList(e.Delta < 0 ? 1 : -1);
        }

        private void Form_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
            else if (e.KeyCode == Keys.Down)
            {
                ScrollList(1);
            }
            else if (e.KeyCode == Keys.Up)
            {
                ScrollList(-1);
            }
        }

        private int HitTest(Point point)
        {
            if (GetClearRect().Contains(point))
            {
                return ClearHit;
            }

            if (GetSpeedModeRect().Contains(point))
            {
                return SpeedModeHit;
            }

            if (GetMachModeRect().Contains(point))
            {
                return MachModeHit;
            }

            if (point.Y < ListTop || point.X >= width - scrollWidth - 3)
            {
                return NoHit;
            }

            int row = (point.Y - ListTop) / rowHeight;
            int index = firstVisible + row;
            return row >= 0 && row < visibleRows && index < options.Length ? index : NoHit;
        }

        private void ScrollList(int delta)
        {
            int maxFirst = Math.Max(0, options.Length - visibleRows);
            int next = Math.Max(0, Math.Min(maxFirst, firstVisible + delta));
            if (next != firstVisible)
            {
                firstVisible = next;
                Invalidate();
            }
        }

        private Rectangle GetRowRect(int row)
        {
            return new Rectangle(3, ListTop + row * rowHeight + 2, width - scrollWidth - 8, rowHeight - 2);
        }

        private Rectangle GetClearRect()
        {
            return new Rectangle(3, ListTop + visibleRows * rowHeight + 2, width - 6, 25);
        }

        private Rectangle GetSpeedModeRect()
        {
            return new Rectangle(3, headerHeight + 4, (width - 9) / 2, modeHeight - 8);
        }

        private Rectangle GetMachModeRect()
        {
            Rectangle speedRect = GetSpeedModeRect();
            return new Rectangle(speedRect.Right + 3, speedRect.Top, width - speedRect.Right - 6, speedRect.Height);
        }

        private int ListTop
        {
            get { return headerHeight + modeHeight; }
        }

        private string[] GetOptions()
        {
            return machMode ? MachOptions : IasOptions;
        }

        private void SetMode(bool useMach)
        {
            if (machMode == useMach)
            {
                return;
            }

            machMode = useMach;
            options = GetOptions();
            int selected = IndexOf(currentToken);
            firstVisible = Math.Max(0, Math.Min(selected, Math.Max(0, options.Length - visibleRows)));
            hoverIndex = useMach ? MachModeHit : SpeedModeHit;
            Invalidate();
        }

        private int IndexOf(string token)
        {
            if (String.IsNullOrEmpty(token))
            {
                return 0;
            }

            string display = token.StartsWith("S", StringComparison.OrdinalIgnoreCase) ? token.Substring(1) : token;
            if (display.StartsWith("M0", StringComparison.OrdinalIgnoreCase))
            {
                display = display.Substring(2);
            }
            else if (display.StartsWith("M.", StringComparison.OrdinalIgnoreCase))
            {
                display = display.Substring(1);
            }

            for (int i = 0; i < options.Length; i++)
            {
                if (String.Equals(options[i], display, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            return 0;
        }

        private static bool ResolveInitialMode(string token, bool useMach)
        {
            if (String.IsNullOrWhiteSpace(token))
            {
                return useMach;
            }

            token = token.Trim().ToUpperInvariant();
            if (token.StartsWith("M", StringComparison.Ordinal))
            {
                return true;
            }

            if (token.StartsWith("S", StringComparison.Ordinal))
            {
                return false;
            }

            return useMach;
        }

        private static string[] BuildIasOptions()
        {
            var values = new List<string>();
            for (int speed = 330; speed >= 120; speed -= 10)
            {
                values.Add(speed.ToString());
            }

            return values.ToArray();
        }

        private static string[] BuildMachOptions()
        {
            var values = new List<string>();
            for (int mach = 98; mach >= 60; mach--)
            {
                values.Add("." + mach.ToString("D2"));
            }

            return values.ToArray();
        }

        private static Point ConstrainToScreen(Point desiredLocation, Size size)
        {
            Rectangle screen = Screen.FromPoint(desiredLocation).WorkingArea;
            int x = Math.Max(screen.Left, Math.Min(desiredLocation.X, screen.Right - size.Width));
            int y = Math.Max(screen.Top, Math.Min(desiredLocation.Y, screen.Bottom - size.Height));
            return new Point(x, y);
        }

        private static Font CreateVatSysFont(float size)
        {
            string[] preferredFonts = { "Terminus (TTF)", "Terminus", "Consolas", "Lucida Console" };
            foreach (string fontName in preferredFonts)
            {
                try
                {
                    var font = new Font(fontName, size, FontStyle.Regular, GraphicsUnit.Point);
                    if (font.Name.IndexOf(fontName.Split(' ')[0], StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return font;
                    }

                    font.Dispose();
                }
                catch
                {
                }
            }

            return new Font(FontFamily.GenericMonospace, size, FontStyle.Regular);
        }
    }
}
