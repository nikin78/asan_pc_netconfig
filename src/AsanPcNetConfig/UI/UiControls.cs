using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using AsanPcNetConfig.Models;

namespace AsanPcNetConfig.UI
{
    public enum AsanButtonVariant
    {
        Primary = 0,
        SoftTeal = 1,
        Secondary = 2,
        Orange = 3,
        SoftOrange = 4,
        Danger = 5,
        HeaderUtil = 6,
        ToggleChip = 7
    }

    public sealed class AsanButton : Button
    {
        private AsanButtonVariant _variant;
        private bool _isSelected;
        private bool _isHovered;
        private bool _isPressed;
        private string _disabledReason;
        private string _enabledTooltip;

        public AsanButtonVariant Variant
        {
            get { return _variant; }
            set
            {
                _variant = value;
                Invalidate();
            }
        }

        public bool IsSelected
        {
            get { return _isSelected; }
            set
            {
                _isSelected = value;
                Invalidate();
            }
        }

        public string DisabledReason
        {
            get { return _disabledReason ?? String.Empty; }
            set { _disabledReason = value ?? String.Empty; }
        }

        public string EnabledTooltip
        {
            get { return _enabledTooltip ?? String.Empty; }
            set { _enabledTooltip = value ?? String.Empty; }
        }

        public AsanButton()
        {
            _variant = AsanButtonVariant.Secondary;
            _disabledReason = String.Empty;
            _enabledTooltip = String.Empty;

            SetStyle(
                ControlStyles.UserPaint |
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw,
                true);

            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
            Font = UiTheme.FontBodyBold;
            Padding = new Padding(8, 2, 8, 2);
            MinimumSize = new Size(64, 30);
            Height = 32;
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Cursor = Enabled ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _isHovered = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _isHovered = false;
            _isPressed = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs mevent)
        {
            if (mevent != null && mevent.Button == MouseButtons.Left)
            {
                _isPressed = true;
                Invalidate();
            }

            base.OnMouseDown(mevent);
        }

        protected override void OnMouseUp(MouseEventArgs mevent)
        {
            _isPressed = false;
            Invalidate();
            base.OnMouseUp(mevent);
        }

        protected override void OnPaint(PaintEventArgs pevent)
        {
            if (pevent == null)
            {
                return;
            }

            Graphics g = pevent.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : UiTheme.CanvasBg);

            SmoothingMode prevSmoothing = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            try
            {
                Rectangle rect = new Rectangle(0, 0, Math.Max(2, Width - 1), Math.Max(2, Height - 1));
                Color backColor;
                Color foreColor;
                Color borderColor;
                Font textFont = UiTheme.FontBodyBold;
                DashStyle dashStyle = DashStyle.Solid;

                if (!Enabled)
                {
                    backColor = UiTheme.DisabledBg;
                    foreColor = UiTheme.DisabledFg;
                    borderColor = UiTheme.DisabledBorder;
                    textFont = UiTheme.FontBody; // Non-bold disabled font per design spec
                    dashStyle = DashStyle.Dash;
                }
                else
                {
                    ResolveEnabledPalette(out backColor, out foreColor, out borderColor);
                    if (_isPressed)
                    {
                        backColor = ControlPaint.Dark(backColor, 0.08f);
                    }
                    else if (_isHovered)
                    {
                        backColor = _variant == AsanButtonVariant.Secondary || (_variant == AsanButtonVariant.ToggleChip && !_isSelected)
                            ? UiTheme.MetaBarBg
                            : ControlPaint.Light(backColor, 0.08f);
                    }
                }

                using (GraphicsPath path = UiTheme.CreateRoundedRect(rect, 4))
                using (SolidBrush fillBrush = new SolidBrush(backColor))
                using (Pen borderPen = new Pen(borderColor, _variant == AsanButtonVariant.ToggleChip && _isSelected && Enabled ? 1.6f : 1.0f))
                {
                    borderPen.DashStyle = dashStyle;
                    g.FillPath(fillBrush, path);
                    g.DrawPath(borderPen, path);
                }

                if (Focused && Enabled && ShowFocusCues)
                {
                    Rectangle focusRect = Rectangle.Inflate(rect, -3, -3);
                    ControlPaint.DrawFocusRectangle(g, focusRect);
                }

                Rectangle textBounds = new Rectangle(4, 1, Math.Max(1, Width - 8), Math.Max(1, Height - 2));
                TextRenderer.DrawText(
                    g,
                    Text ?? String.Empty,
                    textFont,
                    textBounds,
                    foreColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
            finally
            {
                g.SmoothingMode = prevSmoothing;
            }
        }

        private void ResolveEnabledPalette(out Color backColor, out Color foreColor, out Color borderColor)
        {
            switch (_variant)
            {
                case AsanButtonVariant.Primary:
                    backColor = UiTheme.AsanGreen;
                    foreColor = Color.White;
                    borderColor = UiTheme.AsanDeep;
                    return;

                case AsanButtonVariant.SoftTeal:
                    backColor = UiTheme.SemNormalBg;
                    foreColor = UiTheme.AsanDeep;
                    borderColor = UiTheme.SemNormalBd;
                    return;

                case AsanButtonVariant.Orange:
                    backColor = UiTheme.AsanOrange;
                    foreColor = Color.White;
                    borderColor = UiTheme.AsanOrangeDeep;
                    return;

                case AsanButtonVariant.SoftOrange:
                    backColor = UiTheme.SemWarnBg;
                    foreColor = UiTheme.SemWarnFg;
                    borderColor = UiTheme.SemWarnBd;
                    return;

                case AsanButtonVariant.Danger:
                    backColor = UiTheme.BannerDangerBg;
                    foreColor = Color.White;
                    borderColor = UiTheme.SemErrorFg;
                    return;

                case AsanButtonVariant.HeaderUtil:
                    backColor = UiTheme.HeaderUtilBg;
                    foreColor = Color.White;
                    borderColor = UiTheme.HeaderUtilBord;
                    return;

                case AsanButtonVariant.ToggleChip:
                    if (_isSelected)
                    {
                        backColor = UiTheme.AsanGreen;
                        foreColor = Color.White;
                        borderColor = UiTheme.AsanDeep;
                    }
                    else
                    {
                        backColor = UiTheme.CardBg;
                        foreColor = UiTheme.InkPrimary;
                        borderColor = UiTheme.BorderBtn;
                    }
                    return;

                default:
                    backColor = UiTheme.CardBg;
                    foreColor = UiTheme.InkPrimary;
                    borderColor = UiTheme.BorderBtn;
                    return;
            }
        }
    }

    public sealed class DisabledToolTipRouter : IDisposable
    {
        private readonly ToolTip _toolTip;
        private readonly HashSet<Control> _hookedContainers;
        private Control _lastTipTarget;

        public DisabledToolTipRouter()
        {
            _toolTip = new ToolTip();
            _toolTip.InitialDelay = 220;
            _toolTip.ReshowDelay = 120;
            _toolTip.AutoPopDelay = 7000;
            _toolTip.ShowAlways = true;
            _hookedContainers = new HashSet<Control>();
        }

        public void Attach(Control root)
        {
            if (root == null)
            {
                return;
            }

            HookRecursive(root);
        }

        public void SetButtonState(AsanButton button, bool enabled, string disabledReason, string enabledTooltip)
        {
            if (button == null)
            {
                return;
            }

            button.DisabledReason = disabledReason ?? String.Empty;
            button.EnabledTooltip = enabledTooltip ?? String.Empty;
            button.Enabled = enabled;

            if (enabled)
            {
                _toolTip.SetToolTip(button, String.IsNullOrEmpty(button.EnabledTooltip) ? null : button.EnabledTooltip);
            }
            else
            {
                _toolTip.SetToolTip(button, null);
                if (_lastTipTarget == button)
                {
                    _lastTipTarget = null;
                    _toolTip.Hide(button);
                }
            }
        }

        public void SetControlTip(Control control, string tip)
        {
            if (control != null)
            {
                _toolTip.SetToolTip(control, String.IsNullOrWhiteSpace(tip) ? null : tip);
            }
        }

        private void HookRecursive(Control ctrl)
        {
            AsanButton btn = ctrl as AsanButton;
            if (btn != null && !String.IsNullOrEmpty(btn.EnabledTooltip) && btn.Enabled)
            {
                _toolTip.SetToolTip(btn, btn.EnabledTooltip);
            }

            if (_hookedContainers.Add(ctrl))
            {
                ctrl.MouseMove += OnContainerMouseMove;
                ctrl.MouseLeave += OnContainerMouseLeave;
                ctrl.ControlAdded += OnChildControlAdded;
            }

            for (int i = 0; i < ctrl.Controls.Count; i++)
            {
                HookRecursive(ctrl.Controls[i]);
            }
        }

        private void OnChildControlAdded(object sender, ControlEventArgs e)
        {
            if (e != null && e.Control != null)
            {
                HookRecursive(e.Control);
            }
        }

        private void OnContainerMouseMove(object sender, MouseEventArgs e)
        {
            Control container = sender as Control;
            if (container == null || e == null)
            {
                return;
            }

            Control child = container.GetChildAtPoint(e.Location, GetChildAtPointSkip.Invisible);
            AsanButton disabledBtn = child as AsanButton;
            if (disabledBtn != null && !disabledBtn.Enabled && !String.IsNullOrEmpty(disabledBtn.DisabledReason))
            {
                if (_lastTipTarget != disabledBtn)
                {
                    _lastTipTarget = disabledBtn;
                    Point pos = new Point(12, disabledBtn.Height + 6);
                    _toolTip.Show(disabledBtn.DisabledReason, disabledBtn, pos, 5000);
                }

                return;
            }

            if (_lastTipTarget != null)
            {
                try
                {
                    _toolTip.Hide(_lastTipTarget);
                }
                catch
                {
                }

                _lastTipTarget = null;
            }
        }

        private void OnContainerMouseLeave(object sender, EventArgs e)
        {
            if (_lastTipTarget != null)
            {
                try
                {
                    _toolTip.Hide(_lastTipTarget);
                }
                catch
                {
                }

                _lastTipTarget = null;
            }
        }

        public void Dispose()
        {
            _toolTip.Dispose();
        }
    }

    public sealed class PaddedTextBoxPanel : Panel
    {
        private readonly TextBox _inner;
        private bool _focused;

        public TextBox InnerTextBox
        {
            get { return _inner; }
        }

        public override string Text
        {
            get { return _inner.Text; }
            set { _inner.Text = value ?? String.Empty; }
        }

        public bool ReadOnly
        {
            get { return _inner.ReadOnly; }
            set
            {
                _inner.ReadOnly = value;
                Color bg = value ? UiTheme.RowAltBg : UiTheme.CardBg;
                BackColor = bg;
                _inner.BackColor = bg;
                Invalidate();
            }
        }

        public PaddedTextBoxPanel()
            : this(false)
        {
        }

        public PaddedTextBoxPanel(bool multiline)
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = UiTheme.CardBg;
            Padding = new Padding(10, 5, 10, 5);
            Height = multiline ? 54 : 30;

            _inner = new TextBox();
            _inner.BorderStyle = BorderStyle.None;
            _inner.Dock = DockStyle.Fill;
            _inner.Font = UiTheme.FontBody;
            _inner.ForeColor = UiTheme.InkPrimary;
            _inner.BackColor = UiTheme.CardBg;
            _inner.Multiline = multiline;
            if (multiline)
            {
                _inner.ScrollBars = ScrollBars.Vertical;
            }

            _inner.GotFocus += delegate
            {
                _focused = true;
                Invalidate();
            };
            _inner.LostFocus += delegate
            {
                _focused = false;
                Invalidate();
            };

            Controls.Add(_inner);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (e == null)
            {
                return;
            }

            Color borderColor = _focused ? UiTheme.AsanGreen : UiTheme.Border;
            using (Pen pen = new Pen(borderColor, 1f))
            {
                e.Graphics.DrawRectangle(pen, 0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            }
        }
    }

    public sealed class AsanCardPanel : Panel
    {
        private Color _borderColor;

        public Color BorderColor
        {
            get { return _borderColor; }
            set
            {
                _borderColor = value;
                Invalidate();
            }
        }

        public AsanCardPanel()
        {
            _borderColor = UiTheme.Border;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = UiTheme.CardBg;
            Padding = new Padding(12, 8, 12, 8);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (e == null)
            {
                return;
            }

            using (Pen pen = new Pen(_borderColor, 1f))
            {
                e.Graphics.DrawRectangle(pen, 0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            }
        }
    }

    public sealed class StatusBadgeLabel : Label
    {
        private Color _badgeBg;
        private Color _badgeBorder;

        public StatusBadgeLabel()
        {
            _badgeBg = UiTheme.SemNormalBg;
            _badgeBorder = UiTheme.SemNormalBd;
            AutoSize = false;
            Height = 24;
            TextAlign = ContentAlignment.MiddleCenter;
            Font = UiTheme.FontSmallBold;
            ForeColor = UiTheme.SemNormalFg;
            BackColor = Color.Transparent;
            Padding = new Padding(8, 0, 8, 0);
        }

        public void SetBadge(string text, Color foreColor, Color backColor, Color borderColor)
        {
            Text = text ?? String.Empty;
            ForeColor = foreColor;
            _badgeBg = backColor;
            _badgeBorder = borderColor;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (e == null)
            {
                return;
            }

            SmoothingMode prev = e.Graphics.SmoothingMode;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            try
            {
                Rectangle rect = new Rectangle(0, 0, Math.Max(2, Width - 1), Math.Max(2, Height - 1));
                using (GraphicsPath path = UiTheme.CreateRoundedRect(rect, 4))
                using (SolidBrush bg = new SolidBrush(_badgeBg))
                using (Pen bd = new Pen(_badgeBorder, 1f))
                {
                    e.Graphics.FillPath(bg, path);
                    e.Graphics.DrawPath(bd, path);
                }

                TextRenderer.DrawText(
                    e.Graphics,
                    Text ?? String.Empty,
                    Font,
                    rect,
                    ForeColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
            finally
            {
                e.Graphics.SmoothingMode = prev;
            }
        }
    }

    public sealed class BufferedDataGridView : DataGridView
    {
        public BufferedDataGridView()
        {
            DoubleBuffered = true;
            ReadOnly = true;
            AllowUserToAddRows = false;
            AllowUserToDeleteRows = false;
            AllowUserToResizeRows = false;
            MultiSelect = false;
            RowHeadersVisible = false;
            SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            BackgroundColor = UiTheme.CardBg;
            BorderStyle = BorderStyle.FixedSingle;
            GridColor = UiTheme.GridLine;
            CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            EnableHeadersVisualStyles = false;
            ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            ColumnHeadersHeight = 32;
            RowTemplate.Height = 30;
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;

            ColumnHeadersDefaultCellStyle.BackColor = UiTheme.GridHeadBg;
            ColumnHeadersDefaultCellStyle.ForeColor = Color.White;
            ColumnHeadersDefaultCellStyle.Font = UiTheme.FontBodyBold;
            ColumnHeadersDefaultCellStyle.Padding = new Padding(8, 2, 8, 2);
            ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.False;

            DefaultCellStyle.BackColor = UiTheme.CardBg;
            DefaultCellStyle.ForeColor = UiTheme.InkPrimary;
            DefaultCellStyle.Font = UiTheme.FontBody;
            DefaultCellStyle.Padding = new Padding(8, 2, 8, 2);
            DefaultCellStyle.SelectionBackColor = Color.FromArgb(215, 236, 235);
            DefaultCellStyle.SelectionForeColor = UiTheme.InkPrimary;

            AlternatingRowsDefaultCellStyle.BackColor = UiTheme.RowAltBg;
            AlternatingRowsDefaultCellStyle.ForeColor = UiTheme.InkPrimary;
            AlternatingRowsDefaultCellStyle.Padding = new Padding(8, 2, 8, 2);
        }
    }

    public sealed class SupportReportDialog : Form
    {
        private readonly AsanButton _copyButton;
        private readonly Timer _flashTimer;
        private readonly string _copyPayload;

        public bool RetryPingRequested { get; private set; }

        public SupportReportDialog(ActivationSupportCard card, string pingDetail)
        {
            ActivationSupportCard safeCard = card ?? new ActivationSupportCard();
            Text = "네트워크 개통 실패 · 지원 내선 보고 안내";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(520, 340);
            BackColor = UiTheme.CanvasBg;
            Font = UiTheme.FontBody;

            _copyPayload = String.Format(
                "IPv4: {0}\r\nMAC: {1}\r\n구 관리번호: {2}\r\n신규 관리번호: {3}\r\n지원 내선: {4}",
                safeCard.IpAddress,
                safeCard.MacAddress,
                safeCard.OldAssetId,
                safeCard.NewAssetId,
                safeCard.SupportExtension);

            _flashTimer = new Timer();
            _flashTimer.Interval = 1500;
            _flashTimer.Tick += delegate
            {
                _flashTimer.Stop();
                if (!IsDisposed && _copyButton != null && !_copyButton.IsDisposed)
                {
                    _copyButton.Text = "보고 내용 복사";
                }
            };

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.Padding = new Padding(14);
            root.ColumnCount = 1;
            root.RowCount = 4;
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));

            AsanCardPanel banner = new AsanCardPanel();
            banner.Dock = DockStyle.Fill;
            banner.BackColor = UiTheme.SemWarnBg;
            banner.BorderColor = UiTheme.SemWarnBd;
            banner.Padding = new Padding(10, 6, 10, 6);
            Label bannerLbl = new Label();
            bannerLbl.Dock = DockStyle.Fill;
            bannerLbl.TextAlign = ContentAlignment.MiddleLeft;
            bannerLbl.ForeColor = UiTheme.SemWarnFg;
            bannerLbl.Font = UiTheme.FontBodyBold;
            bannerLbl.Text = "게이트웨이·DNS·서버 응답 점검에 실패했습니다. 아래 정보를 지원 내선에 전달해 주세요.";
            banner.Controls.Add(bannerLbl);

            PaddedTextBoxPanel detailBox = new PaddedTextBoxPanel(true);
            detailBox.Dock = DockStyle.Fill;
            detailBox.Margin = new Padding(0, 8, 0, 8);
            detailBox.ReadOnly = true;
            detailBox.InnerTextBox.Font = UiTheme.FontMono;
            detailBox.Text = _copyPayload + (String.IsNullOrWhiteSpace(pingDetail) ? String.Empty : ("\r\n\r\n[점검 상세]\r\n" + pingDetail));

            Label extHint = new Label();
            extHint.Dock = DockStyle.Fill;
            extHint.TextAlign = ContentAlignment.MiddleLeft;
            extHint.ForeColor = UiTheme.InkSecondary;
            extHint.Font = UiTheme.FontSmallBold;
            extHint.Text = "지원 내선: " + safeCard.SupportExtension;

            FlowLayoutPanel actions = new FlowLayoutPanel();
            actions.Dock = DockStyle.Fill;
            actions.FlowDirection = FlowDirection.RightToLeft;
            actions.WrapContents = false;
            actions.Padding = new Padding(0, 4, 0, 0);

            AsanButton closeBtn = new AsanButton();
            closeBtn.Text = "닫기";
            closeBtn.Width = 86;
            closeBtn.Variant = AsanButtonVariant.Secondary;
            closeBtn.Click += delegate { Close(); };

            AsanButton retryBtn = new AsanButton();
            retryBtn.Text = "다시 개통 점검";
            retryBtn.Width = 126;
            retryBtn.Variant = AsanButtonVariant.Primary;
            retryBtn.Click += delegate
            {
                RetryPingRequested = true;
                DialogResult = DialogResult.Retry;
                Close();
            };

            _copyButton = new AsanButton();
            _copyButton.Text = "보고 내용 복사";
            _copyButton.Width = 132;
            _copyButton.Variant = AsanButtonVariant.Orange;
            _copyButton.Click += delegate
            {
                try
                {
                    Clipboard.SetText(_copyPayload);
                    _copyButton.Text = "복사됨";
                    _flashTimer.Stop();
                    _flashTimer.Start();
                }
                catch
                {
                }
            };

            actions.Controls.Add(closeBtn);
            actions.Controls.Add(retryBtn);
            actions.Controls.Add(_copyButton);

            root.Controls.Add(banner, 0, 0);
            root.Controls.Add(detailBox, 0, 1);
            root.Controls.Add(extHint, 0, 2);
            root.Controls.Add(actions, 0, 3);
            Controls.Add(root);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _flashTimer.Stop();
                _flashTimer.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    public sealed class AssetCandidateDialog : Form
    {
        public AssetRecord SelectedRecord { get; private set; }

        public AssetCandidateDialog(AssetRecord[] candidates)
        {
            Text = "동일 IP 자산 후보 선택";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(680, 360);
            BackColor = UiTheme.CanvasBg;
            Font = UiTheme.FontBody;

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.Padding = new Padding(12);
            root.ColumnCount = 1;
            root.RowCount = 3;
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));

            Label guide = new Label();
            guide.Dock = DockStyle.Fill;
            guide.TextAlign = ContentAlignment.MiddleLeft;
            guide.ForeColor = UiTheme.SemWarnFg;
            guide.Font = UiTheme.FontBodyBold;
            guide.Text = "동일한 DB_IP에 여러 자산이 등록되어 있습니다. 부서와 설치장소를 확인해 대상을 선택해 주세요.";

            BufferedDataGridView grid = new BufferedDataGridView();
            grid.Dock = DockStyle.Fill;
            grid.Columns.Add("OldID", "구 관리번호");
            grid.Columns.Add("NewID", "신규 관리번호");
            grid.Columns.Add("WorkType", "작업 유형");
            grid.Columns.Add("Dept", "부서");
            grid.Columns.Add("Location", "설치장소");
            grid.Columns.Add("DB_IP", "DB IP");

            grid.Columns[0].FillWeight = 90;
            grid.Columns[1].FillWeight = 90;
            grid.Columns[2].FillWeight = 70;
            grid.Columns[3].FillWeight = 110;
            grid.Columns[4].FillWeight = 130;
            grid.Columns[5].FillWeight = 95;

            if (candidates != null)
            {
                for (int i = 0; i < candidates.Length; i++)
                {
                    AssetRecord r = candidates[i];
                    if (r == null) continue;
                    int idx = grid.Rows.Add(r.OldID, r.NewID, r.WorkType, r.Dept, r.Location, r.DB_IP);
                    grid.Rows[idx].Tag = r;
                }
            }

            if (grid.Rows.Count > 0)
            {
                grid.Rows[0].Selected = true;
            }

            FlowLayoutPanel buttons = new FlowLayoutPanel();
            buttons.Dock = DockStyle.Fill;
            buttons.FlowDirection = FlowDirection.RightToLeft;
            buttons.WrapContents = false;
            buttons.Padding = new Padding(0, 6, 0, 0);

            AsanButton cancelBtn = new AsanButton();
            cancelBtn.Text = "선택 안 함";
            cancelBtn.Width = 104;
            cancelBtn.Variant = AsanButtonVariant.Secondary;
            cancelBtn.Click += delegate
            {
                SelectedRecord = null;
                DialogResult = DialogResult.Cancel;
                Close();
            };

            AsanButton okBtn = new AsanButton();
            okBtn.Text = "선택 자산 적용";
            okBtn.Width = 128;
            okBtn.Variant = AsanButtonVariant.Primary;
            okBtn.Click += delegate
            {
                if (grid.SelectedRows.Count > 0)
                {
                    SelectedRecord = grid.SelectedRows[0].Tag as AssetRecord;
                    DialogResult = SelectedRecord != null ? DialogResult.OK : DialogResult.Cancel;
                    Close();
                }
            };

            grid.CellDoubleClick += delegate
            {
                if (grid.SelectedRows.Count > 0)
                {
                    SelectedRecord = grid.SelectedRows[0].Tag as AssetRecord;
                    DialogResult = SelectedRecord != null ? DialogResult.OK : DialogResult.Cancel;
                    Close();
                }
            };

            buttons.Controls.Add(cancelBtn);
            buttons.Controls.Add(okBtn);

            root.Controls.Add(guide, 0, 0);
            root.Controls.Add(grid, 0, 1);
            root.Controls.Add(buttons, 0, 2);
            Controls.Add(root);
        }
    }
}
