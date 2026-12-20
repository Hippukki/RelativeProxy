using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace RelativeProxy
{
    internal sealed class ServerField : Panel
    {
        readonly float scale;
        readonly Label cue;
        readonly Glyph glyph;
        public readonly TextBox Input;
        public readonly AppButton Eye;
        int Px(float n)
        {
            return (int)Math.Round(n * scale);
        }
        public ServerField(float s, string label, string placeholder, int maxLength, Glyph icon, int width, bool password = false)
        {
            scale = s;
            glyph = icon;
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Theme.Ink;
            Cursor = Cursors.IBeam;
            Size = new Size(Px(width), Px(44));
            TabStop = false;
            Input = new TextBox
            {
                Font = Theme.Font(15 * s),
                AccessibleName = label,
                BorderStyle = BorderStyle.None,
                MaxLength = maxLength,
                ForeColor = Theme.Text,
                BackColor = Theme.Box,
                UseSystemPasswordChar = password,
                Multiline = false,
                AutoSize = true
            };
            Input.Width = Width - Px(password ? 85 : 55);
            Input.Location = new Point(Px(40), (Height - Input.PreferredHeight) / 2);
            Controls.Add(Input);
            cue = new Label
            {
                Text = placeholder,
                AutoSize = false,
                BackColor = Theme.Box,
                ForeColor = Theme.Hint,
                Font = Theme.Font(14 * s),
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false,
                Left = Input.Left - Px(2),
                Top = Px(6),
                Width = Input.Width,
                Height = Height - Px(12),
                TabStop = false
            };
            cue.MouseDown += (o, e) => Input.Focus();
            Controls.Add(cue);
            cue.BringToFront();
            Input.GotFocus += (o, e) => RefreshField();
            Input.LostFocus += (o, e) => RefreshField();
            Input.TextChanged += (o, e) => RefreshField();
            Input.ReadOnlyChanged += (o, e) => RefreshField();
            if (password)
            {
                Eye = new AppButton(scale, "", Surface.Bare, Glyph.Eye)
                {
                    BackColor = Theme.Box,
                    AccessibleName = "Показать пароль",
                    Bounds = new Rectangle(Width - Px(40), Px(6), Px(32), Px(32))
                };
                Eye.Click += (o, e) => Reveal(Input.UseSystemPasswordChar);
                Controls.Add(Eye);
            }
            RefreshField();
            PerformLayout();
        }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (Input == null || cue == null)
                return;
            int left = Px(40), right = Eye != null ? Px(48) : Px(14);
            Input.SetBounds(left, (Height - Input.PreferredHeight) / 2, Math.Max(1, Width - left - right), Input.PreferredHeight);
            cue.SetBounds(left - Px(2), Px(5), Input.Width, Height - Px(10));
            if (Eye != null)
                Eye.SetBounds(Width - Px(41), (Height - Px(32)) / 2, Px(32), Px(32));
        }
        public void Reveal(bool value)
        {
            if (Eye == null)
                return;
            bool show = value && !Input.ReadOnly;
            if (Input.UseSystemPasswordChar == show)
                Input.UseSystemPasswordChar = !show;
            Eye.IconGlyph = show ? Glyph.EyeOff : Glyph.Eye;
            Eye.AccessibleName = show ? "Скрыть пароль" : "Показать пароль";
        }
        void RefreshField()
        {
            cue.Visible = Input.TextLength == 0 && !Input.Focused && !Input.ReadOnly;
            Input.ForeColor = Input.ReadOnly ? Theme.Soft : Theme.Text;
            Input.TabStop = !Input.ReadOnly;
            if (Eye != null)
            {
                Eye.Visible = !Input.ReadOnly;
                if (Input.ReadOnly)
                    Reveal(false);
            }
            Invalidate();
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (!Input.ReadOnly)
                Input.Focus();
            base.OnMouseDown(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);
            bool focus = Input.Focused && !Input.ReadOnly;
            Theme.Rect(g, Theme.Frame(Width, Height, 1.5f * scale), 10 * scale, Theme.Box,
                focus ? Theme.Mint : Input.ReadOnly ? Theme.Raised : Theme.Stroke, focus ? 1.5f * scale : scale);
            Theme.Symbol(g, glyph, Px(22), Height * .5f, Px(18), focus ? Theme.Mint : Theme.Hint);
        }
    }

    internal sealed class Toggle : CheckBox
    {
        readonly float scale;
        bool hover;
        public Toggle(float uiScale, string label)
        {
            scale = uiScale;
            AutoSize = false;
            Text = label;
            BackColor = Theme.Ink;
            ForeColor = Theme.Soft;
            Font = Theme.Font(14 * scale);
            Cursor = Cursors.Hand;
            DoubleBuffered = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.Opaque | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer, true);
        }
        protected override void OnMouseEnter(EventArgs e)
        {
            hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }
        protected override void OnMouseLeave(EventArgs e)
        {
            hover = false;
            Invalidate();
            base.OnMouseLeave(e);
        }
        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            Invalidate();
        }
        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            Invalidate();
        }
        protected override void OnCheckedChanged(EventArgs e)
        {
            Invalidate();
            base.OnCheckedChanged(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);
            var fill = Checked ? Theme.Mint : Theme.Rgb(59, 76, 98);
            if (!Enabled)
                fill = Theme.Mix(fill, Theme.Ink, .39f);
            if (Enabled && hover)
                fill = Theme.Mix(fill, Color.White, .14f);
            float mid = Height / 2f;
            Theme.Rect(g, new RectangleF(scale, mid - 10 * scale, 36 * scale, 20 * scale), 10 * scale, fill, Color.Transparent);
            Theme.Circle(g, (Checked ? 27 : 11) * scale, mid, 7 * scale, Checked ? Theme.Deep : Theme.Text);
            int x = (int)(47 * scale);
            var textArea = new Rectangle(x, 0, Width - x, Height);
            Theme.Write(g, Text, textArea, Enabled ? Theme.Soft : Theme.Hint,
                Theme.FittedSize(g, Text, textArea.Width, 14 * scale, 12 * scale, false));
            if (Focused && ShowFocusCues)
                Theme.Rect(g, new RectangleF(1, 1, Width - 2, Height - 2), 6 * scale, Color.Transparent, Theme.Soft);
        }
    }

    internal sealed class TrayPalette : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground
        {
            get
            {
                return Theme.Box;
            }
        }
        public override Color MenuBorder
        {
            get
            {
                return Theme.Stroke;
            }
        }
        public override Color MenuItemSelected
        {
            get
            {
                return Theme.Raised;
            }
        }
        public override Color MenuItemBorder
        {
            get
            {
                return Theme.Raised;
            }
        }
        public override Color SeparatorDark
        {
            get
            {
                return Theme.Stroke;
            }
        }
        public override Color SeparatorLight
        {
            get
            {
                return Theme.Box;
            }
        }
    }
}
