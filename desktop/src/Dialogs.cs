using System;
using System.Drawing;
using System.Windows.Forms;

namespace RelativeProxy
{
    internal enum Notice
    {
        Information, Success, Caution, Error
    }

    internal sealed class Prompt : AppWindow
    {
        readonly string heading, body;
        readonly Color accent;
        readonly Glyph glyph;
        readonly AppButton primary, secondary;
        readonly int bodyHeight;
        protected override int DragHeight
        {
            get
            {
                return 63;
            }
        }
        internal Prompt(string title, string text, Notice type, string action = null)
            : base(480, 360, Theme.Scale(620, 584))
        {
            heading = title;
            body = text;
            Text = title + " · " + Program.Title;
            AccessibleName = title;
            AccessibleDescription = text;
            bool confirm = action != null;
            accent = type == Notice.Caution ? Theme.Amber : type == Notice.Error ? Theme.Rose : type == Notice.Success ? Theme.Mint : Theme.Sky;
            glyph = type == Notice.Information ? Glyph.Info : type == Notice.Success ? Glyph.Done : Glyph.Warn;
            using (var face = Theme.Font(15 * scale))
                bodyHeight = Math.Max(36, (int)Math.Ceiling(TextRenderer.MeasureText(text, face, new Size(Px(420), 10000),
                    Theme.Base | TextFormatFlags.WordBreak).Height / scale) + 6);
            int buttons = 124 + bodyHeight;
            ClientSize = new Size(Px(480), Px(buttons + 68));
            var close = ButtonAt("", 426, 14, 36, 36, () => DialogResult = DialogResult.Cancel, Surface.Close, Glyph.Close);
            close.AccessibleName = "Закрыть";
            close.TabStop = false;
            if (confirm)
            {
                secondary = ButtonAt("Отмена", 26, buttons, 154, 44, () => DialogResult = DialogResult.Cancel, Surface.Secondary);
                CancelButton = secondary;
            }
            else
                CancelButton = close;
            var surface = !confirm ? Surface.Main : type == Notice.Error ? Surface.Danger : type == Notice.Caution ? Surface.Caution : Surface.Main;
            primary = ButtonAt(action ?? "Понятно", confirm ? 194 : 290, buttons, confirm ? 260 : 164, 44, () => DialogResult = DialogResult.OK, surface);
            primary.DialogResult = DialogResult.OK;
            ActiveControl = secondary ?? primary;
            AcceptButton = secondary ?? primary;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            Theme.Circle(g, Px(44), Px(37), Px(19), Theme.Mix(Theme.Ink, accent, .13f));
            Theme.Symbol(g, glyph, Px(44), Px(37), Px(23), accent);
            Theme.Write(g, Program.Title, Area(75, 21, 294, 32), Theme.Soft, 14 * scale, true);
            Theme.Write(g, heading, Area(25, 65, 429, 32), Theme.Text, Theme.FittedSize(g, heading, Px(429), 21 * scale, 17 * scale), true);
            Theme.Write(g, body, Area(26, 104, 428, bodyHeight), Theme.Soft, 15 * scale, false, Theme.Wrap);
        }
        public static bool Ask(Form owner, string title, string text, string action, Notice type = Notice.Caution)
        {
            using (var dialog = new Prompt(title, text, type, action))
            {
                if (owner != null && owner.Visible)
                {
                    dialog.StartPosition = FormStartPosition.CenterParent;
                    return dialog.ShowDialog(owner) == DialogResult.OK;
                }
                dialog.ShowInTaskbar = true;
                return dialog.ShowDialog() == DialogResult.OK;
            }
        }
        public static void Tell(Form owner, string title, string text, Notice type = Notice.Information)
        {
            Ask(owner, title, text, null, type);
        }
    }

    // One non-activating tray warning per status change. Never steals the keyboard.
    internal sealed class TrayNotice : AppWindow
    {
        readonly Timer timer = new Timer { Interval = 9000 };
        readonly string heading, body;
        protected override int DragHeight
        {
            get
            {
                return 0;
            }
        }
        protected override bool ShowWithoutActivation
        {
            get
            {
                return true;
            }
        }
        protected override CreateParams CreateParams
        {
            get
            {
                var p = base.CreateParams;
                p.ExStyle |= 0x08000000 | 0x80;
                return p;
            }
        }
        public TrayNotice(string title, string text, Action open)
            : base(398, 156, Theme.Scale(600, 600))
        {
            heading = title;
            body = text;
            AccessibleName = title;
            AccessibleDescription = text;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            Cursor = Cursors.Hand;
            var area = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(area.Right - Width - Px(16), area.Bottom - Height - Px(16));
            var close = ButtonAt("", 350, 9, 34, 34, Close, Surface.Close, Glyph.Close);
            close.AccessibleName = "Закрыть уведомление";
            Click += (s, e) => { Close(); open(); };
            timer.Tick += (s, e) => Close();
            timer.Start();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            Theme.Symbol(g, Glyph.Logo, Px(31), Px(27), Px(22), Theme.Text);
            Theme.Write(g, Program.Title, Area(52, 12, 268, 30), Theme.Soft, 13 * scale, true);
            Theme.Write(g, heading, Area(20, 46, 360, 30), Theme.Amber, 18 * scale, true);
            Theme.Write(g, body, Area(20, 82, 360, 64), Theme.Soft, 14 * scale, false, Theme.Wrap);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing && timer != null)
                timer.Dispose();
            base.Dispose(disposing);
        }
    }
}
