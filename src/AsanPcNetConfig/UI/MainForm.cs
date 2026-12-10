using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using AsanPcNetConfig.Core;
using AsanPcNetConfig.Models;
using AsanPcNetConfig.Services;

namespace AsanPcNetConfig.UI
{
    public sealed class MainForm : Form
    {
        private readonly AppSessionContext _context;
        private readonly bool _autoRefreshOnShown;
        private readonly DisabledToolTipRouter _toolTipRouter;
        private readonly Icon _windowIcon;

        private readonly AsanButton _refreshButton;
        private readonly AsanButton _updateDbButton;
        private readonly AsanButton _pingCheckButton;

        private readonly Label _metaLeftLabel;
        private readonly StatusBadgeLabel _dbStatusBadge;
        private readonly StatusBadgeLabel _activationBadge;

        private readonly Panel _siteWarningBanner;
        private readonly Label _siteWarningLabel;
        private readonly AsanButton _siteGuideButton;

        private readonly Panel _tabButtonBackup;
        private readonly Panel _tabButtonRestore;
        private readonly Panel _tabAccentBackup;
        private readonly Panel _tabAccentRestore;
        private readonly Label _tabLabelBackup;
        private readonly Label _tabLabelRestore;
        private readonly Panel _pageHost;

        private readonly BackupPage _backupPage;
        private readonly RestorePage _restorePage;

        private readonly TableLayoutPanel _rootLayout;
        private readonly Label _statusLabel;
        private readonly FlowLayoutPanel _errorLogStrip;
        private readonly LinkLabel _errorLogOpenLink;
        private readonly AsanButton _toggleLogButton;
        private readonly TextBox _logConsoleBox;
        private readonly Panel _logConsoleHost;

        private NetClientSidePanelForm _sidePanel;
        private int _activePageIndex;
        private bool _userSwitchedPage;
        private bool _isBusy;
        private bool _logExpanded;
        private string _osDisplayName;

        public int ActivePageIndex
        {
            get { return _activePageIndex; }
        }

        public BackupPage BackupPage
        {
            get { return _backupPage; }
        }

        public RestorePage RestorePage
        {
            get { return _restorePage; }
        }

        public NetClientSidePanelForm SidePanel
        {
            get { return _sidePanel; }
        }

        public bool IsSiteWarningVisible
        {
            get { return _siteWarningBanner.Visible; }
        }

        public bool IsErrorLogLinkVisible
        {
            get { return _errorLogStrip.Visible; }
        }

        public string DbStatusText
        {
            get { return _dbStatusBadge.Text; }
        }

        public string ActivationStatusText
        {
            get { return _activationBadge.Text; }
        }

        public AsanButton PingCheckButton
        {
            get { return _pingCheckButton; }
        }

        public MainForm()
            : this(new AppSessionContext(), true)
        {
        }

        public MainForm(AppSessionContext context, bool autoRefreshOnShown)
        {
            _context = context ?? new AppSessionContext();
            _autoRefreshOnShown = autoRefreshOnShown;
            _toolTipRouter = new DisabledToolTipRouter();
            _osDisplayName = UiTheme.GetWindowsDisplayName();

            Text = "Asan PC NetConfig " + Program.GetAppVersion();
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(960, 640);
            ClientSize = new Size(1040, 720);
            BackColor = UiTheme.CanvasBg;
            Font = UiTheme.FontBody;

            _windowIcon = UiTheme.CreateWindowIcon();
            Icon = _windowIcon;

            _rootLayout = new TableLayoutPanel();
            _rootLayout.Dock = DockStyle.Fill;
            _rootLayout.ColumnCount = 1;
            _rootLayout.RowCount = 6;
            _rootLayout.Margin = new Padding(0);
            _rootLayout.Padding = new Padding(0);
            _rootLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));  // Header Row 1
            _rootLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 2));   // Orange accent line
            _rootLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));  // Header Meta bar
            _rootLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));   // Conditional warning banner
            _rootLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f)); // 2-Page workspace
            _rootLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));  // Bottom status + collapsible log

            // -----------------------------------------------------------------
            // 1. Header Row 1 (52px, #005658)
            // -----------------------------------------------------------------
            Panel headerTop = new Panel();
            headerTop.Dock = DockStyle.Fill;
            headerTop.Margin = new Padding(0);
            headerTop.BackColor = UiTheme.HeaderBg;
            headerTop.Padding = new Padding(16, 6, 16, 6);

            Panel emblemBox = new Panel();
            emblemBox.Dock = DockStyle.Left;
            emblemBox.Width = 42;
            emblemBox.BackColor = Color.Transparent;
            emblemBox.Paint += delegate(object s, PaintEventArgs pe)
            {
                if (pe != null)
                {
                    UiTheme.DrawBrandEmblem(pe.Graphics, new Rectangle(1, 0, 38, 38));
                }
            };

            Panel titleBox = new Panel();
            titleBox.Dock = DockStyle.Left;
            titleBox.Width = 340;
            titleBox.Padding = new Padding(10, 0, 0, 0);

            Label appTitle = new Label();
            appTitle.Dock = DockStyle.Top;
            appTitle.Height = 23;
            appTitle.Font = UiTheme.FontTitle;
            appTitle.ForeColor = Color.White;
            appTitle.TextAlign = ContentAlignment.BottomLeft;
            appTitle.Text = "Asan PC NetConfig " + Program.GetAppVersion();

            Label appSub = new Label();
            appSub.Dock = DockStyle.Fill;
            appSub.Font = UiTheme.FontSmall;
            appSub.ForeColor = UiTheme.HeaderSubFg;
            appSub.TextAlign = ContentAlignment.TopLeft;
            appSub.Text = "PC 교체 네트워크 · 자산 설정 백업 및 복원";

            titleBox.Controls.Add(appSub);
            titleBox.Controls.Add(appTitle);

            FlowLayoutPanel headerActions = new FlowLayoutPanel();
            headerActions.Dock = DockStyle.Right;
            headerActions.Width = 370;
            headerActions.FlowDirection = FlowDirection.RightToLeft;
            headerActions.WrapContents = false;
            headerActions.BackColor = Color.Transparent;
            headerActions.Padding = new Padding(0, 4, 0, 0);

            _pingCheckButton = CreateHeaderButton("개통 점검(Ping)", 128);
            _pingCheckButton.Margin = new Padding(0);
            _pingCheckButton.Click += OnHeaderPingClick;

            _updateDbButton = CreateHeaderButton("DB 갱신", 86);
            _updateDbButton.Margin = new Padding(0, 0, 8, 0);
            _updateDbButton.Click += OnHeaderDbUpdateClick;

            _refreshButton = CreateHeaderButton("새로고침 F5", 108);
            _refreshButton.Margin = new Padding(0, 0, 8, 0);
            _refreshButton.Click += async delegate { await RefreshAllAsync(); };

            headerActions.Controls.Add(_pingCheckButton);
            headerActions.Controls.Add(_updateDbButton);
            headerActions.Controls.Add(_refreshButton);

            headerTop.Controls.Add(headerActions);
            headerTop.Controls.Add(titleBox);
            headerTop.Controls.Add(emblemBox);

            // -----------------------------------------------------------------
            // 2. Orange accent line (2px)
            // -----------------------------------------------------------------
            Panel accentLine = new Panel();
            accentLine.Dock = DockStyle.Fill;
            accentLine.Margin = new Padding(0);
            accentLine.BackColor = UiTheme.AsanOrangeLine;

            // -----------------------------------------------------------------
            // 3. Meta bar (32px, #EDF3F3)
            // -----------------------------------------------------------------
            Panel metaBar = new Panel();
            metaBar.Dock = DockStyle.Fill;
            metaBar.Margin = new Padding(0);
            metaBar.BackColor = UiTheme.MetaBarBg;
            metaBar.Padding = new Padding(16, 4, 16, 4);

            _metaLeftLabel = new Label();
            _metaLeftLabel.Dock = DockStyle.Fill;
            _metaLeftLabel.TextAlign = ContentAlignment.MiddleLeft;
            _metaLeftLabel.Font = UiTheme.FontSmallBold;
            _metaLeftLabel.ForeColor = UiTheme.InkSecondary;
            _metaLeftLabel.AutoEllipsis = true;
            _metaLeftLabel.Text = String.Format("{0} · {1} · WORKGROUP", Environment.MachineName, _osDisplayName);

            FlowLayoutPanel badgeStrip = new FlowLayoutPanel();
            badgeStrip.Dock = DockStyle.Right;
            badgeStrip.Width = 420;
            badgeStrip.FlowDirection = FlowDirection.RightToLeft;
            badgeStrip.WrapContents = false;
            badgeStrip.BackColor = Color.Transparent;

            _activationBadge = new StatusBadgeLabel();
            _activationBadge.Width = 148;
            _activationBadge.Height = 23;
            _activationBadge.Margin = new Padding(0);
            _activationBadge.SetBadge("개통 확인 필요", UiTheme.SemWarnFg, UiTheme.SemWarnBg, UiTheme.SemWarnBd);

            _dbStatusBadge = new StatusBadgeLabel();
            _dbStatusBadge.Width = 248;
            _dbStatusBadge.Height = 23;
            _dbStatusBadge.Margin = new Padding(0, 0, 8, 0);
            _dbStatusBadge.SetBadge("자산 DB 확인 중", UiTheme.InkSecondary, UiTheme.CardBg, UiTheme.Border);

            badgeStrip.Controls.Add(_activationBadge);
            badgeStrip.Controls.Add(_dbStatusBadge);

            metaBar.Controls.Add(_metaLeftLabel);
            metaBar.Controls.Add(badgeStrip);

            // -----------------------------------------------------------------
            // 4. Conditional unconfigured site warning banner
            // -----------------------------------------------------------------
            _siteWarningBanner = new Panel();
            _siteWarningBanner.Dock = DockStyle.Fill;
            _siteWarningBanner.Margin = new Padding(0);
            _siteWarningBanner.BackColor = UiTheme.BannerDangerBg;
            _siteWarningBanner.Padding = new Padding(16, 4, 16, 4);
            _siteWarningBanner.Visible = false;

            _siteGuideButton = new AsanButton();
            _siteGuideButton.Dock = DockStyle.Right;
            _siteGuideButton.Width = 96;
            _siteGuideButton.Text = "설정 안내";
            _siteGuideButton.Variant = AsanButtonVariant.Secondary;
            _siteGuideButton.Click += OnSiteGuideClick;

            _siteWarningLabel = new Label();
            _siteWarningLabel.Dock = DockStyle.Fill;
            _siteWarningLabel.ForeColor = Color.White;
            _siteWarningLabel.Font = UiTheme.FontSmallBold;
            _siteWarningLabel.TextAlign = ContentAlignment.MiddleLeft;
            _siteWarningLabel.AutoEllipsis = true;
            _siteWarningLabel.Text = "현장 네트워크 설정이 비어 있습니다. 환경 변수 또는 site.local.json을 설정해 주세요.";

            _siteWarningBanner.Controls.Add(_siteWarningLabel);
            _siteWarningBanner.Controls.Add(_siteGuideButton);

            // -----------------------------------------------------------------
            // 5. 2-Page workspace (1. 백업 | 2. 복원)
            // -----------------------------------------------------------------
            TableLayoutPanel workspace = new TableLayoutPanel();
            workspace.Dock = DockStyle.Fill;
            workspace.Margin = new Padding(0);
            workspace.ColumnCount = 1;
            workspace.RowCount = 2;
            workspace.Padding = new Padding(12, 8, 12, 4);
            workspace.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            workspace.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            FlowLayoutPanel tabBar = new FlowLayoutPanel();
            tabBar.Dock = DockStyle.Fill;
            tabBar.FlowDirection = FlowDirection.LeftToRight;
            tabBar.WrapContents = false;
            tabBar.BackColor = UiTheme.CanvasBg;
            tabBar.Margin = new Padding(0);

            _tabButtonBackup = CreateSegmentedTab("1. 백업 (Alt+1)", 172, out _tabAccentBackup, out _tabLabelBackup);
            _tabButtonRestore = CreateSegmentedTab("2. 복원 (Alt+2)", 172, out _tabAccentRestore, out _tabLabelRestore);
            _tabButtonRestore.Margin = new Padding(4, 0, 0, 0);

            WireTabClick(_tabButtonBackup, _tabLabelBackup, delegate
            {
                _userSwitchedPage = true;
                SelectPage(0);
            });
            WireTabClick(_tabButtonRestore, _tabLabelRestore, delegate
            {
                _userSwitchedPage = true;
                SelectPage(1);
            });

            tabBar.Controls.Add(_tabButtonBackup);
            tabBar.Controls.Add(_tabButtonRestore);

            _pageHost = new Panel();
            _pageHost.Dock = DockStyle.Fill;
            _pageHost.BackColor = UiTheme.CanvasBg;

            _backupPage = new BackupPage(_context, _toolTipRouter);
            _restorePage = new RestorePage(_context, _toolTipRouter);

            _backupPage.StatusMessageRequested += delegate(object s, string msg) { SetStatusText(msg, UiTheme.AsanDeep); };
            _backupPage.BackupSaved += OnBackupSaved;

            _restorePage.StatusMessageRequested += delegate(object s, string msg) { SetStatusText(msg, UiTheme.AsanDeep); };
            _restorePage.NetworkActivationChanged += delegate(object s, bool ok) { SetNetworkActivated(ok); };
            _restorePage.SidePanelRequested += delegate { ShowNetClientSidePanel(); };

            _pageHost.Controls.Add(_backupPage);
            _pageHost.Controls.Add(_restorePage);

            workspace.Controls.Add(tabBar, 0, 0);
            workspace.Controls.Add(_pageHost, 0, 1);

            // -----------------------------------------------------------------
            // 6. Bottom status bar + silent auto-log link + collapsible log
            // -----------------------------------------------------------------
            Panel bottomContainer = new Panel();
            bottomContainer.Dock = DockStyle.Fill;
            bottomContainer.Margin = new Padding(0);
            bottomContainer.BackColor = UiTheme.CardBg;

            Panel statusStrip = new Panel();
            statusStrip.Dock = DockStyle.Top;
            statusStrip.Height = 38;
            statusStrip.BackColor = UiTheme.CardBg;
            statusStrip.Padding = new Padding(16, 4, 16, 4);
            statusStrip.Paint += delegate(object s, PaintEventArgs pe)
            {
                if (pe != null)
                {
                    using (Pen topLine = new Pen(UiTheme.Border, 1f))
                    {
                        pe.Graphics.DrawLine(topLine, 0, 0, statusStrip.Width, 0);
                    }
                }
            };

            _statusLabel = new Label();
            _statusLabel.Dock = DockStyle.Fill;
            _statusLabel.TextAlign = ContentAlignment.MiddleLeft;
            _statusLabel.Font = UiTheme.FontSmallBold;
            _statusLabel.ForeColor = UiTheme.InkSecondary;
            _statusLabel.AutoEllipsis = true;
            _statusLabel.Text = "준비 완료";

            FlowLayoutPanel rightStatusFlow = new FlowLayoutPanel();
            rightStatusFlow.Dock = DockStyle.Right;
            rightStatusFlow.AutoSize = true;
            rightStatusFlow.FlowDirection = FlowDirection.RightToLeft;
            rightStatusFlow.WrapContents = false;
            rightStatusFlow.BackColor = Color.Transparent;

            _toggleLogButton = new AsanButton();
            _toggleLogButton.Text = "상세 로그 보기";
            _toggleLogButton.Width = 114;
            _toggleLogButton.Height = 28;
            _toggleLogButton.Margin = new Padding(0, 1, 0, 0);
            _toggleLogButton.Variant = AsanButtonVariant.Secondary;
            _toggleLogButton.Click += delegate { ToggleLogPanel(); };

            _errorLogStrip = new FlowLayoutPanel();
            _errorLogStrip.AutoSize = true;
            _errorLogStrip.FlowDirection = FlowDirection.LeftToRight;
            _errorLogStrip.WrapContents = false;
            _errorLogStrip.Visible = false;
            _errorLogStrip.Margin = new Padding(0, 4, 12, 0);

            Label errPrefix = new Label();
            errPrefix.AutoSize = true;
            errPrefix.Font = UiTheme.FontSmallBold;
            errPrefix.ForeColor = UiTheme.SemErrorFg;
            errPrefix.Text = "오류 로그 자동 저장됨 ·";
            errPrefix.Margin = new Padding(0, 2, 2, 0);

            _errorLogOpenLink = new LinkLabel();
            _errorLogOpenLink.AutoSize = true;
            _errorLogOpenLink.Font = UiTheme.FontSmallBold;
            _errorLogOpenLink.LinkColor = UiTheme.SemErrorFg;
            _errorLogOpenLink.ActiveLinkColor = UiTheme.AsanGreen;
            _errorLogOpenLink.Text = "폴더 열기";
            _errorLogOpenLink.Margin = new Padding(0, 2, 0, 0);
            _errorLogOpenLink.LinkClicked += OnOpenErrorLogFolderClick;

            _errorLogStrip.Controls.Add(errPrefix);
            _errorLogStrip.Controls.Add(_errorLogOpenLink);

            rightStatusFlow.Controls.Add(_toggleLogButton);
            rightStatusFlow.Controls.Add(_errorLogStrip);

            statusStrip.Controls.Add(_statusLabel);
            statusStrip.Controls.Add(rightStatusFlow);

            _logConsoleHost = new Panel();
            _logConsoleHost.Dock = DockStyle.Fill;
            _logConsoleHost.Padding = new Padding(16, 4, 16, 8);
            _logConsoleHost.BackColor = UiTheme.CardBg;
            _logConsoleHost.Visible = false;

            _logConsoleBox = new TextBox();
            _logConsoleBox.Dock = DockStyle.Fill;
            _logConsoleBox.Multiline = true;
            _logConsoleBox.ReadOnly = true;
            _logConsoleBox.ScrollBars = ScrollBars.Vertical;
            _logConsoleBox.BackColor = UiTheme.LogBg;
            _logConsoleBox.ForeColor = UiTheme.LogFg;
            _logConsoleBox.Font = UiTheme.FontMono;
            _logConsoleBox.BorderStyle = BorderStyle.FixedSingle;
            _logConsoleHost.Controls.Add(_logConsoleBox);

            bottomContainer.Controls.Add(_logConsoleHost);
            bottomContainer.Controls.Add(statusStrip);

            _rootLayout.Controls.Add(headerTop, 0, 0);
            _rootLayout.Controls.Add(accentLine, 0, 1);
            _rootLayout.Controls.Add(metaBar, 0, 2);
            _rootLayout.Controls.Add(_siteWarningBanner, 0, 3);
            _rootLayout.Controls.Add(workspace, 0, 4);
            _rootLayout.Controls.Add(bottomContainer, 0, 5);
            Controls.Add(_rootLayout);

            SelectPage(0);
            _toolTipRouter.Attach(this);
            _context.BugReportService.BugReportSaved += OnBugReportSaved;
        }

        public void SelectPage(int index)
        {
            _activePageIndex = index == 1 ? 1 : 0;
            bool isBackup = _activePageIndex == 0;

            _backupPage.Visible = isBackup;
            _restorePage.Visible = !isBackup;
            if (isBackup) _backupPage.BringToFront();
            else _restorePage.BringToFront();

            ApplyTabVisual(_tabButtonBackup, _tabAccentBackup, _tabLabelBackup, isBackup);
            ApplyTabVisual(_tabButtonRestore, _tabAccentRestore, _tabLabelRestore, !isBackup);
        }

        public void SetNetworkActivated(bool activated)
        {
            _context.IsNetworkActivated = activated;
            if (activated)
            {
                _activationBadge.SetBadge("사내망 · 개통 확인됨", UiTheme.SemNormalFg, UiTheme.SemNormalBg, UiTheme.SemNormalBd);
            }
            else
            {
                _activationBadge.SetBadge("개통 확인 필요", UiTheme.SemWarnFg, UiTheme.SemWarnBg, UiTheme.SemWarnBd);
            }

            _restorePage.SyncButtonStates(_isBusy, activated);
        }

        public void ShowNetClientSidePanel()
        {
            if (_sidePanel == null || _sidePanel.IsDisposed)
            {
                _sidePanel = new NetClientSidePanelForm();
                _sidePanel.RetryAutofillRequested += OnSidePanelRetryAutofillRequested;
                _sidePanel.FormClosed += delegate { _sidePanel = null; };
            }

            RefreshSidePanelItems();
            _sidePanel.DockTo(this);
            if (!_sidePanel.Visible)
            {
                _sidePanel.Show(this);
            }
            else
            {
                _sidePanel.BringToFront();
            }
        }

        public void RefreshFromContext(bool autoLoadBackup)
        {
            UpdateHeaderAndBanners();
            _backupPage.RefreshFromContext();
            _restorePage.RefreshFromContext(autoLoadBackup);
            RefreshSidePanelItems();
            RefreshLogConsoleText();
            SyncGlobalButtonStates(_isBusy);
        }

        public async Task RefreshAllAsync()
        {
            if (_isBusy) return;

            try
            {
                SyncGlobalButtonStates(true);
                SetStatusText("PC 네트워크·자산 DB·백업 파일을 조회하고 있습니다...", UiTheme.AsanDeep);

                var loaded = await Task.Run(delegate
                {
                    SiteConfigSnapshot site = _context.SiteConfigService.Reload();
                    _context.AssetDbService.LoadDatabase();
                    ComputerIdentitySnapshot identity = _context.IdentityService.GetCurrentIdentity();
                    AdapterInventorySnapshot inv = _context.NetworkService.GetAdapterInventory(true);
                    NetworkAdapterInfo defaultAdapter = _context.NetworkService.SelectTargetAdapter(inv, "AUTO");

                    WifiConnectionStatus wifiStatus = new WifiConnectionStatus();
                    for (int i = 0; i < inv.Devices.Count; i++)
                    {
                        if (inv.Devices[i].ConnectionType == AdapterConnectionType.Wifi)
                        {
                            wifiStatus = _context.WifiSetupService.GetWifiConnectionInfo(inv.Devices[i]);
                            break;
                        }
                    }

                    SystemNetworkSnapshot snap = _context.NetworkService.BuildSystemNetworkSnapshot(
                        inv,
                        defaultAdapter,
                        identity,
                        site,
                        wifiStatus,
                        false);

                    NetClient6Info nc = _context.NetClient6Service.ReadRunningInfo();
                    BackupFileDescriptor[] backups = _context.NetworkService.FindBackupFiles(null);

                    return new
                    {
                        Site = site,
                        Identity = identity,
                        Inventory = inv,
                        DefaultAdapter = defaultAdapter,
                        WifiStatus = wifiStatus,
                        Snapshot = snap,
                        NetClient = nc,
                        Backups = backups
                    };
                });

                _context.SiteConfig = loaded.Site;
                _context.Identity = loaded.Identity;
                _context.Inventory = loaded.Inventory;
                _context.SelectedBackupAdapter = loaded.DefaultAdapter;
                _context.WifiStatus = loaded.WifiStatus;
                _context.CurrentSnapshot = loaded.Snapshot;
                _context.NetClientInfo = loaded.NetClient;
                _context.BackupFiles = loaded.Backups;

                _context.BugReportService.LogInfo(
                    "Refresh",
                    String.Format("DB={0}, Adapters={1}, Backups={2}", _context.AssetDbService.StatusText, loaded.Inventory.Devices.Count, loaded.Backups.Length));

                RefreshFromContext(true);

                // Smart initial page choice: if backups already exist locally, open 2. 복원 automatically unless user picked a tab
                if (!_userSwitchedPage && loaded.Backups.Length > 0)
                {
                    SelectPage(1);
                }

                SetStatusText("시스템 및 자산 DB 조회를 완료했습니다.", UiTheme.InkSecondary);
            }
            catch (Exception ex)
            {
                _context.BugReportService.RecordError("MainForm.RefreshAll", ex, null);
                SetStatusText("상태 조회 중 오류가 발생했습니다.", UiTheme.SemErrorFg);
            }
            finally
            {
                SyncGlobalButtonStates(false);
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (_autoRefreshOnShown)
            {
                BeginInvoke(new Action(delegate
                {
                    StartInitialRefreshSafe();
                }));
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.F5)
            {
                BeginInvoke(new Action(delegate { StartInitialRefreshSafe(); }));
                return true;
            }

            if (keyData == (Keys.Alt | Keys.D1) || keyData == (Keys.Alt | Keys.NumPad1))
            {
                _userSwitchedPage = true;
                SelectPage(0);
                return true;
            }

            if (keyData == (Keys.Alt | Keys.D2) || keyData == (Keys.Alt | Keys.NumPad2))
            {
                _userSwitchedPage = true;
                SelectPage(1);
                return true;
            }

            if (keyData == (Keys.Alt | Keys.C))
            {
                ShowNetClientSidePanel();
                return true;
            }

            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _context.BugReportService.BugReportSaved -= OnBugReportSaved;
            if (_sidePanel != null && !_sidePanel.IsDisposed)
            {
                _sidePanel.Close();
                _sidePanel.Dispose();
                _sidePanel = null;
            }

            base.OnFormClosed(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _toolTipRouter.Dispose();
                if (_windowIcon != null)
                {
                    _windowIcon.Dispose();
                }
            }

            base.Dispose(disposing);
        }

        private async void StartInitialRefreshSafe()
        {
            await RefreshAllAsync();
        }

        private async void OnHeaderPingClick(object sender, EventArgs e)
        {
            if (_isBusy) return;

            try
            {
                SyncGlobalButtonStates(true);
                SetStatusText("게이트웨이·기본 DNS·백업서버 병렬 개통 점검을 실행하고 있습니다...", UiTheme.AsanDeep);

                string gw = !String.IsNullOrWhiteSpace(_restorePage.GatewayTextBox.Text)
                    ? _restorePage.GatewayTextBox.Text.Trim()
                    : (_context.CurrentSnapshot != null ? _context.CurrentSnapshot.Gateway : String.Empty);
                SiteConfigSnapshot site = _context.SiteConfig ?? new SiteConfigSnapshot();

                ActivationPingResult res = await _context.Ipv4ActivationService.TestActivationPingAsync(gw, site, 1200);
                if (res.AllSucceeded)
                {
                    SetNetworkActivated(true);
                    _context.BugReportService.LogInfo("PingCheck", "병렬 개통 점검 통과");
                    SetStatusText("개통 점검 통과: 넷클라 설치·자동입력 버튼이 활성화되었습니다.", UiTheme.AsanDeep);
                    MessageBox.Show(
                        this,
                        "게이트웨이·기본 DNS·백업서버 응답을 모두 확인했습니다.\r\n넷클라 설치 · 자동입력 버튼이 활성화되었습니다.",
                        "개통 점검 통과",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
                else
                {
                    SetNetworkActivated(false);
                    string ip = !String.IsNullOrWhiteSpace(_restorePage.IpTextBox.Text)
                        ? _restorePage.IpTextBox.Text.Trim()
                        : (_context.CurrentSnapshot != null ? _context.CurrentSnapshot.IpAddress : String.Empty);
                    NetworkAdapterInfo adapter = _context.SelectedBackupAdapter;
                    string oldId = _context.CurrentSnapshot != null ? _context.CurrentSnapshot.ComputerName : Environment.MachineName;
                    string newId = _restorePage.TargetNameTextBox.Text.Trim();

                    ActivationSupportCard card = Ipv4ActivationService.BuildSupportCard(adapter, ip, oldId, newId, site);
                    using (SupportReportDialog dlg = new SupportReportDialog(card, FormatPingProbeLines(res)))
                    {
                        dlg.ShowDialog(this);
                        if (dlg.RetryPingRequested)
                        {
                            SyncGlobalButtonStates(false);
                            OnHeaderPingClick(this, EventArgs.Empty);
                            return;
                        }
                    }

                    SetStatusText("개통 점검 미통과: 지원 내선 안내를 확인해 주세요.", UiTheme.SemWarnFg);
                }
            }
            catch (Exception ex)
            {
                _context.BugReportService.RecordError("MainForm.PingCheck", ex, null);
                SetStatusText("개통 점검 중 오류가 발생했습니다.", UiTheme.SemErrorFg);
            }
            finally
            {
                SyncGlobalButtonStates(false);
            }
        }

        private async void OnHeaderDbUpdateClick(object sender, EventArgs e)
        {
            if (_isBusy) return;

            string[] pickedFiles;
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Title = "갱신할 자산 DB 원본 파일 (XLSX 1개 또는 CSV 1~2개) 선택";
                dlg.Filter = "자산 원본 (*.xlsx;*.csv)|*.xlsx;*.csv|CSV 파일 (*.csv)|*.csv|Excel 파일 (*.xlsx)|*.xlsx";
                dlg.Multiselect = true;
                if (dlg.ShowDialog(this) != DialogResult.OK || dlg.FileNames == null || dlg.FileNames.Length == 0)
                {
                    return;
                }

                pickedFiles = dlg.FileNames;
            }

            try
            {
                SyncGlobalButtonStates(true);
                SetStatusText("자산 DB를 파싱하여 고정 로컬 경로에 갱신하고 있습니다...", UiTheme.AsanDeep);

                AssetDbUpdateResult result = await Task.Run(delegate
                {
                    return _context.AssetDbService.UpdateDatabase(pickedFiles, null);
                });

                _context.BugReportService.LogInfo("DbUpdate", result.StatusText + " -> " + result.SavedPath);
                RefreshFromContext(false);
                SetStatusText(result.StatusText, UiTheme.AsanDeep);
                MessageBox.Show(
                    this,
                    String.Format("{0}\r\n저장 위치: {1}", result.StatusText, result.SavedPath),
                    "자산 DB 갱신 완료",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                _context.BugReportService.RecordError("MainForm.DbUpdate", ex, null);
                SetStatusText("자산 DB 갱신 실패", UiTheme.SemErrorFg);
                MessageBox.Show(this, "자산 DB 갱신에 실패했습니다.\r\n" + ex.Message, "DB 갱신 오류", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                SyncGlobalButtonStates(false);
            }
        }

        private async void OnSidePanelRetryAutofillRequested(object sender, EventArgs e)
        {
            if (_isBusy) return;
            try
            {
                SyncGlobalButtonStates(true);
                SetStatusText("실행 중인 NetClient6 창에 자동입력을 다시 시도하고 있습니다...", UiTheme.AsanDeep);

                NetClient6WindowState state = await Task.Run(delegate
                {
                    return _context.NetClient6Service.GetWindowState();
                });

                if (!state.IsRunning || state.WindowHandle == IntPtr.Zero)
                {
                    SetStatusText("실행 중인 NetClient6 창을 찾지 못했습니다.", UiTheme.SemWarnFg);
                    MessageBox.Show(
                        this,
                        "실행 중인 NetClient6 창(n6clientui.exe)이 없습니다. 먼저 NetClient6을 실행한 뒤 다시 시도해 주세요.",
                        "NetClient6 창 미감지",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }

                Dictionary<int, string> map = _context.BuildNetClientFieldMap(_restorePage.TargetNameTextBox.Text);
                NetClient6WriteResult writeRes = await Task.Run(delegate
                {
                    return _context.NetClient6Service.WriteControls(state.WindowHandle, map, 4000);
                });

                _context.LastNetClientWriteResult = writeRes;
                RefreshSidePanelItems();
                SetStatusText(
                    String.Format("다시 자동입력 완료 {0}건 · 수동 확인 {1}건", writeRes.AutoFilled.Count, writeRes.ManualRequired.Count),
                    UiTheme.AsanDeep);
            }
            catch (Exception ex)
            {
                _context.BugReportService.RecordError("MainForm.SidePanelRetry", ex, null);
                SetStatusText("NetClient6 자동입력 재시도 중 오류가 발생했습니다.", UiTheme.SemErrorFg);
            }
            finally
            {
                SyncGlobalButtonStates(false);
            }
        }

        private void OnBackupSaved(object sender, string savedPath)
        {
            try
            {
                _context.BackupFiles = _context.NetworkService.FindBackupFiles(null);
                _restorePage.RefreshFromContext(false);
            }
            catch (Exception ex)
            {
                _context.BugReportService.RecordError("MainForm.OnBackupSaved", ex, null);
            }
        }

        private void OnSiteGuideClick(object sender, EventArgs e)
        {
            SiteConfigSnapshot site = _context.SiteConfig ?? new SiteConfigSnapshot();
            string[] missing = site.GetMissingSettings(SiteFeatureFlags.All);
            MessageBox.Show(
                this,
                "비내장 배포본으로 실행 중이며 다음 현장 설정이 비어 있습니다:\r\n- " +
                String.Join("\r\n- ", missing) +
                "\r\n\r\n실행 폴더의 site.local.json 또는 환경 변수(Process/User/Machine)에 설정하면 자동으로 로드됩니다.",
                "현장 네트워크 설정 안내",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }

        private void OnBugReportSaved(object sender, BugReportSavedEventArgs e)
        {
            if (IsDisposed) return;
            Action apply = delegate
            {
                if (IsDisposed) return;
                _errorLogStrip.Visible = true;
                RefreshLogConsoleText();
            };

            if (InvokeRequired)
            {
                try { BeginInvoke(apply); }
                catch { }
            }
            else
            {
                apply();
            }
        }

        private void OnOpenErrorLogFolderClick(object sender, LinkLabelLinkClickedEventArgs e)
        {
            string logDir = _context.BugReportService.LogDirectory;
            try
            {
                if (!Directory.Exists(logDir))
                {
                    Directory.CreateDirectory(logDir);
                }

                ProcessStartInfo psi = new ProcessStartInfo("explorer.exe", "\"" + logDir + "\"");
                psi.UseShellExecute = true;
                using (Process p = Process.Start(psi))
                {
                }
            }
            catch
            {
            }
        }

        private void ToggleLogPanel()
        {
            _logExpanded = !_logExpanded;
            _logConsoleHost.Visible = _logExpanded;
            _toggleLogButton.Text = _logExpanded ? "상세 로그 접기" : "상세 로그 보기";
            _rootLayout.RowStyles[5].Height = _logExpanded ? 138 : 38;
            if (_logExpanded)
            {
                RefreshLogConsoleText();
            }
        }

        private void RefreshLogConsoleText()
        {
            string[] lines = _context.BugReportService.GetRecentLogs();
            _logConsoleBox.Text = String.Join("\r\n", lines);
            if (_logConsoleBox.Text.Length > 0)
            {
                _logConsoleBox.SelectionStart = _logConsoleBox.Text.Length;
                _logConsoleBox.ScrollToCaret();
            }
        }

        private void UpdateHeaderAndBanners()
        {
            ComputerIdentitySnapshot id = _context.Identity ?? new ComputerIdentitySnapshot();
            string pcName = String.IsNullOrWhiteSpace(id.ActiveComputerName) ? Environment.MachineName : id.ActiveComputerName;
            string pendingNote = id.HasPendingRename ? (" (예약: " + id.PendingComputerName + ")") : String.Empty;
            string wg = String.IsNullOrWhiteSpace(id.Workgroup) ? "WORKGROUP" : id.Workgroup;
            _metaLeftLabel.Text = String.Format("{0}{1} · {2} · {3}", pcName, pendingNote, _osDisplayName, wg);

            AssetDbService db = _context.AssetDbService;
            if (db.SourceKind == AssetDbSourceKind.None)
            {
                _dbStatusBadge.SetBadge("DB 미연결 (수동 모드)", UiTheme.SemWarnFg, UiTheme.SemWarnBg, UiTheme.SemWarnBd);
            }
            else if (db.SourceKind == AssetDbSourceKind.EmbeddedResource)
            {
                _dbStatusBadge.SetBadge(String.Format("내장 DB ({0}대)", db.TotalCount), UiTheme.SemNormalFg, UiTheme.SemNormalBg, UiTheme.SemNormalBd);
            }
            else
            {
                _dbStatusBadge.SetBadge(String.Format("외부 DB ({0}대)", db.TotalCount), UiTheme.SemInfoFg, UiTheme.SemInfoBg, UiTheme.SemInfoBd);
            }

            SiteConfigSnapshot site = _context.SiteConfig ?? new SiteConfigSnapshot();
            string[] missing = site.GetMissingSettings(SiteFeatureFlags.All);
            bool showBanner = missing.Length > 0;
            _siteWarningBanner.Visible = showBanner;
            _rootLayout.RowStyles[3].Height = showBanner ? 36 : 0;
            if (showBanner)
            {
                _siteWarningLabel.Text = site.IsUnconfigured
                    ? "비내장 모드: 현장 설정(DNS·Wi-Fi·서버·내선)이 비어 있습니다. site.local.json 또는 환경 변수를 확인해 주세요."
                    : ("현장 설정 일부 누락: " + String.Join(", ", missing));
            }
        }

        private void RefreshSidePanelItems()
        {
            if (_sidePanel == null || _sidePanel.IsDisposed) return;
            List<NetClientFieldItem> items = _context.BuildNetClientFieldItems(
                _restorePage.TargetNameTextBox.Text,
                _restorePage.IpTextBox.Text,
                _restorePage.GatewayTextBox.Text,
                _context.LastNetClientWriteResult);
            _sidePanel.UpdateItems(items);
            _sidePanel.SetRetryState(!_isBusy, "작업이 완료된 뒤 다시 시도해 주세요.");
        }

        private void SyncGlobalButtonStates(bool isBusy)
        {
            _isBusy = isBusy;
            string busyMsg = "현재 작업이 진행 중입니다. 완료 후 다시 시도해 주세요.";

            _toolTipRouter.SetButtonState(_refreshButton, !isBusy, busyMsg, "PC·어댑터·자산 DB·백업 목록을 다시 조회합니다. (F5)");
            _toolTipRouter.SetButtonState(_updateDbButton, !isBusy, busyMsg, "원본 XLSX/CSV 파일로 로컬 자산 DB를 갱신합니다.");
            _toolTipRouter.SetButtonState(_pingCheckButton, !isBusy, busyMsg, "게이트웨이·기본 DNS·백업서버 개통 응답을 병렬로 점검합니다.");

            _backupPage.SyncButtonStates(isBusy);
            _restorePage.SyncButtonStates(isBusy, _context.IsNetworkActivated);
            if (_sidePanel != null && !_sidePanel.IsDisposed)
            {
                _sidePanel.SetRetryState(!isBusy, busyMsg);
            }
        }

        private void SetStatusText(string text, Color color)
        {
            _statusLabel.Text = text ?? String.Empty;
            _statusLabel.ForeColor = color;
            RefreshLogConsoleText();
        }

        private static string FormatPingProbeLines(ActivationPingResult res)
        {
            if (res == null) return String.Empty;
            List<string> lines = new List<string>();
            if (res.MissingSettings != null && res.MissingSettings.Length > 0)
            {
                lines.Add("누락 설정: " + String.Join(", ", res.MissingSettings));
            }

            for (int i = 0; i < res.Probes.Count; i++)
            {
                PingProbeResult pr = res.Probes[i];
                lines.Add(String.Format(
                    "- {0} ({1}): {2} ({3}ms)",
                    pr.Label,
                    pr.Address,
                    pr.Succeeded ? "성공" : pr.StatusText,
                    pr.RoundtripMilliseconds));
            }

            return String.Join("\r\n", lines.ToArray());
        }

        private static AsanButton CreateHeaderButton(string text, int width)
        {
            AsanButton btn = new AsanButton();
            btn.Text = text;
            btn.Width = width;
            btn.Height = 30;
            btn.Variant = AsanButtonVariant.HeaderUtil;
            return btn;
        }

        private static Panel CreateSegmentedTab(string text, int width, out Panel accentBar, out Label label)
        {
            Panel container = new Panel();
            container.Width = width;
            container.Height = 36;
            container.Cursor = Cursors.Hand;
            container.Margin = new Padding(0);

            accentBar = new Panel();
            accentBar.Dock = DockStyle.Top;
            accentBar.Height = 4;

            label = new Label();
            label.Dock = DockStyle.Fill;
            label.Text = text;
            label.TextAlign = ContentAlignment.MiddleCenter;
            label.Cursor = Cursors.Hand;

            container.Controls.Add(label);
            container.Controls.Add(accentBar);
            return container;
        }

        private static void WireTabClick(Panel panel, Label label, Action onClick)
        {
            panel.Click += delegate { onClick(); };
            label.Click += delegate { onClick(); };
        }

        private static void ApplyTabVisual(Panel panel, Panel accent, Label label, bool active)
        {
            if (active)
            {
                panel.BackColor = UiTheme.CardBg;
                accent.BackColor = UiTheme.AsanGreen;
                label.Font = UiTheme.FontTabActive;
                label.ForeColor = UiTheme.AsanDeep;
            }
            else
            {
                panel.BackColor = UiTheme.TabInactiveBg;
                accent.BackColor = UiTheme.TabInactiveBg;
                label.Font = UiTheme.FontTabInactive;
                label.ForeColor = UiTheme.InkSecondary;
            }
        }
    }
}
