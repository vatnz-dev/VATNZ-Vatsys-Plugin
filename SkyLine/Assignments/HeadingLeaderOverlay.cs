using System;
using System.Drawing;
using System.Windows.Forms;

namespace VatSys.SkyLineAssignmentsPlugin
{
    internal sealed class HeadingLeaderOverlay : Form
    {
        private const int WsExTransparent = 0x00000020;
        private const int WsExToolWindow = 0x00000080;
        private const int WsExNoActivate = 0x08000000;

        private readonly Color transparentColour = Color.Magenta;
        private readonly Font vatsysFont;
        private PointF[] pathPoints;
        private Point endPoint;
        private string headingText;
        private bool hasLine;

        public HeadingLeaderOverlay()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = transparentColour;
            TransparencyKey = transparentColour;
            DoubleBuffered = true;
            vatsysFont = CreateVatSysFont();
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WsExTransparent | WsExToolWindow | WsExNoActivate;
                return cp;
            }
        }

        public void UpdateLine(Control owner, Point startClientPoint, Point endClientPoint, string heading)
        {
            UpdatePath(owner, new[] { startClientPoint, endClientPoint }, heading);
        }

        public void UpdatePath(Control owner, Point[] clientPoints, string heading)
        {
            if (owner == null || owner.IsDisposed || !owner.IsHandleCreated)
            {
                HideLine();
                return;
            }

            if (clientPoints == null || clientPoints.Length < 2)
            {
                HideLine();
                return;
            }

            Bounds = owner.RectangleToScreen(owner.ClientRectangle);
            pathPoints = new PointF[clientPoints.Length];
            for (int i = 0; i < clientPoints.Length; i++)
            {
                pathPoints[i] = PointToClient(owner.PointToScreen(clientPoints[i]));
            }

            PointF lastPoint = pathPoints[pathPoints.Length - 1];
            endPoint = new Point((int)Math.Round(lastPoint.X), (int)Math.Round(lastPoint.Y));
            headingText = heading ?? string.Empty;
            hasLine = true;

            if (!Visible)
            {
                Form parentForm = owner.FindForm();
                if (parentForm == null)
                {
                    Show();
                }
                else
                {
                    Show(parentForm);
                }
            }

            Invalidate();
        }

        public void HideLine()
        {
            hasLine = false;
            if (Visible)
            {
                Hide();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                vatsysFont?.Dispose();
            }

            base.Dispose(disposing);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(transparentColour);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (!hasLine)
            {
                return;
            }

            using (var pen = new Pen(Color.FromArgb(80, 255, 80), 1f))
            {
                if (pathPoints != null && pathPoints.Length > 1)
                {
                    e.Graphics.DrawLines(pen, pathPoints);
                }
            }

            if (!String.IsNullOrEmpty(headingText))
            {
                using (var brush = new SolidBrush(Color.FromArgb(80, 255, 80)))
                {
                    TextRenderer.DrawText(
                        e.Graphics,
                        headingText,
                        vatsysFont,
                        GetLabelRect(e.Graphics),
                        Color.FromArgb(80, 255, 80),
                        Color.Black,
                        TextFormatFlags.NoPadding | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
            }
        }

        private Rectangle GetLabelRect(Graphics graphics)
        {
            SizeF size = graphics.MeasureString(headingText, vatsysFont);
            int width = Math.Max(24, (int)Math.Ceiling(size.Width) + 4);
            int height = Math.Max(14, (int)Math.Ceiling(size.Height));
            int x = endPoint.X + 6;
            int y = endPoint.Y - height / 2;

            if (x + width > ClientSize.Width)
            {
                x = endPoint.X - width - 6;
            }

            if (y < 0)
            {
                y = 0;
            }
            else if (y + height > ClientSize.Height)
            {
                y = Math.Max(0, ClientSize.Height - height);
            }

            return new Rectangle(x, y, width, height);
        }

        private static Font CreateVatSysFont()
        {
            try
            {
                return new Font("Consolas", 9f, FontStyle.Bold, GraphicsUnit.Point);
            }
            catch
            {
                return new Font(FontFamily.GenericMonospace, 9f, FontStyle.Bold, GraphicsUnit.Point);
            }
        }
    }
}
