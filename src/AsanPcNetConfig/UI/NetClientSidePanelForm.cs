using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace AsanPcNetConfig.UI
{
    public sealed class NetClientSidePanelForm : Form
    {
        private readonly DisabledToolTipRouter _toolTipRouter;
        private readonly CheckBox _topMostCheck;
        private readonly Panel _summaryStrip;
        private readonly Label _summaryLabel;
        private readonly FlowLayoutPanel _listPanel;
        private readonly AsanButton _retryButton;
        private readonly AsanButton _closeButton;
        private readonly List<Timer> _flashTimers;

        public event EventHandler RetryAutofillRequested;

        public int AutoFilledCount { get; private set; }
        public int ManualRequiredCount { get; private set; }
        public List<int> RenderedItemOrder { get; private set; }

        public AsanButton RetryButton
        {
            get { return _retryButton; }
        }

        public CheckBox TopMostCheckBox
        {
            get { return _topMostCheck; }
        }

        public string SummaryText
        {
            get { return _summaryLabel.Text; }
        }

        public NetClientSidePanelForm()
        {
            _toolTipRouter = new DisabledToolTipRouter();
            _flashTimers = new List<Timer>();
            RenderedItemOrder = new List<int>();

            Text = "NetClient6 등록 도우미";
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            MaximizeBox = false;
            MinimizeBox = false;
            Width = 348;
            Height = 640;
            MinimumSize = new Size(332, 480);
            BackColor = UiTheme.CanvasBg;
            Font = UiTheme.FontBody;

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.RowCount = 5;
            root.Margin = new Padding(0);
            root.Padding = new Padding(0);
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));

            // 1. Header bar
            Panel header = new Panel();
            header.Dock = DockStyle.Fill;
            header.Margin = new Padding(0);
            header.BackColor = UiTheme.HeaderBg;
            header.Padding = new Padding(12, 6, 10, 6);

            _topMostCheck = new CheckBox();
            _topMostCheck.Dock = DockStyle.Right;
            _topMostCheck.Width = 78;
            _topMostCheck.Text = "항상 위";
            _topMostCheck.ForeColor = Color.White;
            _topMostCheck.BackColor = Color.Transparent;
            _topMostCheck.Font = UiTheme.FontSmallBold;
            _topMostCheck.TextAlign = ContentAlignment.MiddleRight;
            _topMostCheck.CheckedChanged += delegate
            {
                TopMost = _topMostCheck.Checked;
            };

            Label title = new Label();
            title.Dock = DockStyle.Fill;
            title.Text = "NetClient6 등록 도우미";
            title.ForeColor = Color.White;
            title.Font = UiTheme.FontTabActive;
            title.TextAlign = ContentAlignment.MiddleLeft;

            header.Controls.Add(title);
            header.Controls.Add(_topMostCheck);

            // 2. Summary strip
            _summaryStrip = new Panel();
            _summaryStrip.Dock = DockStyle.Fill;
            _summaryStrip.Margin = new Padding(0);
            _summaryStrip.BackColor = UiTheme.MetaBarBg;
            _summaryStrip.Padding = new Padding(12, 4, 12, 4);

            _summaryLabel = new Label();
            _summaryLabel.Dock = DockStyle.Fill;
            _summaryLabel.TextAlign = ContentAlignment.MiddleLeft;
            _summaryLabel.Font = UiTheme.FontBodyBold;
            _summaryLabel.ForeColor = UiTheme.AsanDeep;
            _summaryLabel.Text = "자동 입력 완료 0건 · 수동 확인 필요 0건";
            _summaryStrip.Controls.Add(_summaryLabel);

            // 3. Scrollable list
            _listPanel = new FlowLayoutPanel();
            _listPanel.Dock = DockStyle.Fill;
            _listPanel.Margin = new Padding(0);
            _listPanel.FlowDirection = FlowDirection.TopDown;
            _listPanel.WrapContents = false;
            _listPanel.AutoScroll = true;
            _listPanel.BackColor = UiTheme.CanvasBg;
            _listPanel.Padding = new Padding(10, 8, 10, 8);
            _listPanel.SizeChanged += delegate { ResizeRowCards(); };

            // 4. Safety notice
            Panel noticePanel = new Panel();
            noticePanel.Dock = DockStyle.Fill;
            noticePanel.Margin = new Padding(0);
            noticePanel.BackColor = UiTheme.MetaBarBg;
            noticePanel.Padding = new Padding(12, 2, 12, 2);

            Label noticeLbl = new Label();
            noticeLbl.Dock = DockStyle.Fill;
            noticeLbl.TextAlign = ContentAlignment.MiddleLeft;
            noticeLbl.Font = UiTheme.FontSmall;
            noticeLbl.ForeColor = UiTheme.InkMuted;
            noticeLbl.AutoEllipsis = true;
            noticeLbl.Text = "NetClient6 저장·등록 버튼은 직접 클릭해 주세요.";
            noticePanel.Controls.Add(noticeLbl);

            // 5. Action footer
            Panel footer = new Panel();
            footer.Dock = DockStyle.Fill;
            footer.Margin = new Padding(0);
            footer.BackColor = UiTheme.CardBg;
            footer.Padding = new Padding(10, 8, 10, 8);

            FlowLayoutPanel footerFlow = new FlowLayoutPanel();
            footerFlow.Dock = DockStyle.Fill;
            footerFlow.Margin = new Padding(0);
            footerFlow.FlowDirection = FlowDirection.RightToLeft;
            footerFlow.WrapContents = false;

            _closeButton = new AsanButton();
            _closeButton.Text = "닫기";
            _closeButton.Width = 74;
            _closeButton.Margin = new Padding(0);
            _closeButton.Variant = AsanButtonVariant.Secondary;
            _closeButton.Click += delegate { Close(); };

            _retryButton = new AsanButton();
            _retryButton.Text = "다시 자동입력 시도";
            _retryButton.Width = 152;
            _retryButton.Margin = new Padding(0, 0, 8, 0);
            _retryButton.Variant = AsanButtonVariant.SoftTeal;
            _retryButton.Click += delegate
            {
                EventHandler handler = RetryAutofillRequested;
                if (handler != null)
                {
                    handler(this, EventArgs.Empty);
                }
            };

            footerFlow.Controls.Add(_closeButton);
            footerFlow.Controls.Add(_retryButton);
            footer.Controls.Add(footerFlow);

            root.Controls.Add(header, 0, 0);
            root.Controls.Add(_summaryStrip, 0, 1);
            root.Controls.Add(_listPanel, 0, 2);
            root.Controls.Add(noticePanel, 0, 3);
            root.Controls.Add(footer, 0, 4);

            Controls.Add(root);
            _toolTipRouter.Attach(this);
        }

        public static Point CalculateDockLocation(Rectangle mainBounds, Size panelSize, Rectangle workingArea)
        {
            int x = mainBounds.Right + 8;
            if (x + panelSize.Width > workingArea.Right)
            {
                int left = mainBounds.Left - panelSize.Width - 8;
                if (left >= workingArea.Left || mainBounds.Left - workingArea.Left >= workingArea.Right - mainBounds.Right)
                {
                    x = left;
                }
            }

            if (x < workingArea.Left)
            {
                x = workingArea.Left;
            }
            else if (x + panelSize.Width > workingArea.Right)
            {
                x = Math.Max(workingArea.Left, workingArea.Right - panelSize.Width);
            }

            int y = mainBounds.Top;
            if (y < workingArea.Top)
            {
                y = workingArea.Top;
            }
            else if (y + panelSize.Height > workingArea.Bottom)
            {
                y = Math.Max(workingArea.Top, workingArea.Bottom - panelSize.Height);
            }

            return new Point(x, y);
        }

        public void DockTo(Form ownerForm)
        {
            if (ownerForm == null || ownerForm.IsDisposed)
            {
                return;
            }

            Rectangle working = Screen.FromControl(ownerForm).WorkingArea;
            int targetHeight = Math.Min(Math.Max(520, ownerForm.Height), Math.Max(480, working.Height - 16));
            Size = new Size(Width, targetHeight);
            Location = CalculateDockLocation(ownerForm.Bounds, Size, working);
        }

        public void SetRetryState(bool enabled, string disabledReason)
        {
            _toolTipRouter.SetButtonState(
                _retryButton,
                enabled,
                disabledReason,
                "실행 중인 NetClient6 창에 쓰기 가능한 항목을 다시 입력합니다.");
        }

        public void UpdateItems(IList<NetClientFieldItem> items)
        {
            ClearFlashTimers();
            RenderedItemOrder.Clear();

            List<NetClientFieldItem> ordered = new List<NetClientFieldItem>();
            int autoCount = 0;
            int manualCount = 0;

            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    NetClientFieldItem item = items[i];
                    if (item == null) continue;
                    ordered.Add(item);
                    if (item.State == NetClientFieldState.AutoFilled) autoCount++;
                    else if (item.State == NetClientFieldState.ManualRequired) manualCount++;
                }
            }

            ordered.Sort(delegate(NetClientFieldItem a, NetClientFieldItem b)
            {
                int pa = GetStateSortPriority(a.State);
                int pb = GetStateSortPriority(b.State);
                if (pa != pb) return pa.CompareTo(pb);
                return a.Order.CompareTo(b.Order);
            });

            AutoFilledCount = autoCount;
            ManualRequiredCount = manualCount;

            _summaryLabel.Text = String.Format("자동 입력 완료 {0}건 · 수동 확인 필요 {1}건", autoCount, manualCount);
            if (manualCount > 0)
            {
                _summaryStrip.BackColor = UiTheme.SemWarnBg;
                _summaryLabel.ForeColor = UiTheme.SemWarnFg;
            }
            else if (autoCount > 0)
            {
                _summaryStrip.BackColor = UiTheme.SemNormalBg;
                _summaryLabel.ForeColor = UiTheme.SemNormalFg;
            }
            else
            {
                _summaryStrip.BackColor = UiTheme.MetaBarBg;
                _summaryLabel.ForeColor = UiTheme.InkSecondary;
            }

            _listPanel.SuspendLayout();
            try
            {
                while (_listPanel.Controls.Count > 0)
                {
                    Control old = _listPanel.Controls[0];
                    _listPanel.Controls.RemoveAt(0);
                    old.Dispose();
                }

                int cardWidth = GetCardWidth();
                for (int i = 0; i < ordered.Count; i++)
                {
                    NetClientFieldItem item = ordered[i];
                    RenderedItemOrder.Add(item.ControlId);
                    _listPanel.Controls.Add(BuildFieldCard(item, cardWidth));
                }
            }
            finally
            {
                _listPanel.ResumeLayout(true);
            }
        }

        private AsanCardPanel BuildFieldCard(NetClientFieldItem item, int cardWidth)
        {
            AsanCardPanel card = new AsanCardPanel();
            card.Width = cardWidth;
            card.Height = item.State == NetClientFieldState.ManualRequired ? 76 : 72;
            card.Margin = new Padding(0, 0, 0, 6);
            card.Padding = new Padding(10, 6, 10, 6);

            if (item.State == NetClientFieldState.ManualRequired)
            {
                card.BackColor = UiTheme.SemWarnBg;
                card.BorderColor = UiTheme.SemWarnBd;
            }
            else if (item.State == NetClientFieldState.AutoFilled)
            {
                card.BackColor = UiTheme.CardBg;
                card.BorderColor = UiTheme.SemNormalBd;
            }
            else if (item.State == NetClientFieldState.Reference)
            {
                card.BackColor = UiTheme.RowAltBg;
                card.BorderColor = UiTheme.SemInfoBd;
            }
            else
            {
                card.BackColor = UiTheme.CardBg;
                card.BorderColor = UiTheme.Border;
            }

            TableLayoutPanel inner = new TableLayoutPanel();
            inner.Dock = DockStyle.Fill;
            inner.ColumnCount = 2;
            inner.RowCount = 2;
            inner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            inner.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 84));
            inner.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            inner.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            Label nameLbl = new Label();
            nameLbl.Dock = DockStyle.Fill;
            nameLbl.TextAlign = ContentAlignment.MiddleLeft;
            nameLbl.Font = UiTheme.FontSmallBold;
            nameLbl.ForeColor = UiTheme.InkSecondary;
            nameLbl.Text = item.Label;

            StatusBadgeLabel badge = new StatusBadgeLabel();
            badge.Dock = DockStyle.Fill;
            badge.Margin = new Padding(4, 1, 0, 1);
            ApplyBadgeStyle(badge, item.State);

            Label valueLbl = new Label();
            valueLbl.Dock = DockStyle.Fill;
            valueLbl.TextAlign = ContentAlignment.MiddleLeft;
            valueLbl.Font = item.IsReference ? UiTheme.FontSmall : UiTheme.FontBodyBold;
            valueLbl.ForeColor = String.IsNullOrEmpty(item.Value) ? UiTheme.InkMuted : UiTheme.InkPrimary;
            valueLbl.AutoEllipsis = true;
            valueLbl.Text = String.IsNullOrEmpty(item.Value) ? "(값 없음)" : item.Value;
            if (!String.IsNullOrEmpty(item.Value))
            {
                _toolTipRouter.SetControlTip(valueLbl, item.Value);
            }

            AsanButton copyBtn = new AsanButton();
            copyBtn.Text = "복사";
            copyBtn.MinimumSize = new Size(58, 26);
            copyBtn.Dock = DockStyle.Fill;
            copyBtn.Margin = new Padding(8, 2, 0, 2);
            copyBtn.Variant = item.State == NetClientFieldState.ManualRequired
                ? AsanButtonVariant.SoftOrange
                : AsanButtonVariant.Secondary;

            bool hasCopyValue = !String.IsNullOrWhiteSpace(item.Value);
            _toolTipRouter.SetButtonState(
                copyBtn,
                hasCopyValue,
                "복사할 값이 없습니다.",
                "클립보드로 값을 복사합니다.");

            if (hasCopyValue)
            {
                string valueToCopy = item.Value;
                Timer flashTimer = new Timer();
                flashTimer.Interval = 1500;
                flashTimer.Tick += delegate
                {
                    flashTimer.Stop();
                    if (!copyBtn.IsDisposed)
                    {
                        copyBtn.Text = "복사";
                    }
                };
                _flashTimers.Add(flashTimer);

                copyBtn.Click += delegate
                {
                    try
                    {
                        Clipboard.SetText(valueToCopy);
                        copyBtn.Text = "복사됨";
                        flashTimer.Stop();
                        flashTimer.Start();
                    }
                    catch
                    {
                    }
                };
            }

            inner.Controls.Add(nameLbl, 0, 0);
            inner.Controls.Add(badge, 1, 0);
            inner.Controls.Add(valueLbl, 0, 1);
            inner.Controls.Add(copyBtn, 1, 1);

            card.Controls.Add(inner);
            return card;
        }

        private static void ApplyBadgeStyle(StatusBadgeLabel badge, NetClientFieldState state)
        {
            switch (state)
            {
                case NetClientFieldState.AutoFilled:
                    badge.SetBadge("자동입력됨", UiTheme.SemNormalFg, UiTheme.SemNormalBg, UiTheme.SemNormalBd);
                    break;
                case NetClientFieldState.ManualRequired:
                    badge.SetBadge("수동입력", UiTheme.SemWarnFg, UiTheme.SemWarnBg, UiTheme.SemWarnBd);
                    break;
                case NetClientFieldState.Reference:
                    badge.SetBadge("참고", UiTheme.SemInfoFg, UiTheme.SemInfoBg, UiTheme.SemInfoBd);
                    break;
                default:
                    badge.SetBadge("미입력", UiTheme.InkMuted, UiTheme.RowAltBg, UiTheme.Border);
                    break;
            }
        }

        private static int GetStateSortPriority(NetClientFieldState state)
        {
            switch (state)
            {
                case NetClientFieldState.ManualRequired: return 0;
                case NetClientFieldState.AutoFilled: return 1;
                case NetClientFieldState.Empty: return 2;
                default: return 3;
            }
        }

        private int GetCardWidth()
        {
            int scrollbarReserve = SystemInformation.VerticalScrollBarWidth + 4;
            return Math.Max(260, _listPanel.ClientSize.Width - _listPanel.Padding.Horizontal - scrollbarReserve);
        }

        private void ResizeRowCards()
        {
            int w = GetCardWidth();
            for (int i = 0; i < _listPanel.Controls.Count; i++)
            {
                _listPanel.Controls[i].Width = w;
            }
        }

        private void ClearFlashTimers()
        {
            for (int i = 0; i < _flashTimers.Count; i++)
            {
                Timer t = _flashTimers[i];
                if (t != null)
                {
                    t.Stop();
                    t.Dispose();
                }
            }

            _flashTimers.Clear();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                ClearFlashTimers();
                _toolTipRouter.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
