using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using AsanPcNetConfig.Core;
using AsanPcNetConfig.Models;
using AsanPcNetConfig.Services;

namespace AsanPcNetConfig.UI
{
    public sealed class RestorePage : UserControl
    {
        private sealed class BackupComboItem
        {
            public BackupFileDescriptor Descriptor { get; set; }
            public string DisplayText { get; set; }

            public override string ToString()
            {
                return DisplayText ?? String.Empty;
            }
        }

        private sealed class AdapterComboItem
        {
            public NetworkAdapterInfo Adapter { get; set; }
            public string DisplayText { get; set; }

            public override string ToString()
            {
                return DisplayText ?? String.Empty;
            }
        }

        private readonly AppSessionContext _context;
        private readonly DisabledToolTipRouter _toolTipRouter;

        private readonly ComboBox _backupCombo;
        private readonly AsanButton _openFileButton;
        private readonly AsanButton _manualModeButton;
        private readonly AsanButton _dbLookupButton;
        private readonly AsanButton _pickCandidateButton;
        private readonly Label _matchSummaryLabel;

        private readonly PaddedTextBoxPanel _targetNameBox;
        private readonly ComboBox _workTypeCombo;
        private readonly PaddedTextBoxPanel _ipBox;
        private readonly PaddedTextBoxPanel _gatewayBox;
        private readonly PaddedTextBoxPanel _workgroupBox;
        private readonly ComboBox _adapterCombo;

        private readonly AsanButton _wifiSetupButton;
        private readonly StatusBadgeLabel _wifiStatusBadge;
        private readonly AsanButton _wifiCheckButton;
        private readonly AsanButton _copyEmpIdButton;
        private readonly System.Windows.Forms.Timer _empCopyFlashTimer;

        private readonly AsanButton _applyButton;
        private readonly AsanButton _netClientSetupButton;
        private readonly AsanButton _netClientCancelButton;
        private readonly AsanButton _netClientHelperButton;

        private string _restoreBaseName;
        private AssetNameAnalysis _restoreBaseAnalysis;
        private AssetRecord[] _pendingCandidates;
        private bool _isManualMode;
        private bool _isBusy;
        private bool _isNetClientBusy;
        private bool _isNetworkActivated;
        private bool _suppressFieldEvents;
        private CancellationTokenSource _netClientCts;

        public event EventHandler<bool> NetworkActivationChanged;
        public event EventHandler SidePanelRequested;
        public event EventHandler<string> StatusMessageRequested;

        public AsanButton ApplyButton { get { return _applyButton; } }
        public AsanButton NetClientSetupButton { get { return _netClientSetupButton; } }
        public AsanButton NetClientHelperButton { get { return _netClientHelperButton; } }
        public AsanButton WifiSetupButton { get { return _wifiSetupButton; } }
        public StatusBadgeLabel WifiStatusBadge { get { return _wifiStatusBadge; } }
        public AsanButton CopyEmpIdButton { get { return _copyEmpIdButton; } }
        public PaddedTextBoxPanel TargetNameTextBox { get { return _targetNameBox; } }
        public PaddedTextBoxPanel IpTextBox { get { return _ipBox; } }
        public PaddedTextBoxPanel GatewayTextBox { get { return _gatewayBox; } }
        public PaddedTextBoxPanel WorkgroupTextBox { get { return _workgroupBox; } }
        public ComboBox AdapterComboBox { get { return _adapterCombo; } }
        public ComboBox WorkTypeComboBox { get { return _workTypeCombo; } }
        public bool IsManualMode { get { return _isManualMode; } }

        public RestorePage(AppSessionContext context, DisabledToolTipRouter toolTipRouter)
        {
            _context = context;
            _toolTipRouter = toolTipRouter;
            _restoreBaseName = String.Empty;
            _restoreBaseAnalysis = new AssetNameAnalysis(false, String.Empty, "N/A", AssetCategory.Invalid);
            _pendingCandidates = new AssetRecord[0];

            _empCopyFlashTimer = new System.Windows.Forms.Timer();
            _empCopyFlashTimer.Interval = 1500;
            _empCopyFlashTimer.Tick += delegate
            {
                _empCopyFlashTimer.Stop();
                if (!IsDisposed && _copyEmpIdButton != null && !_copyEmpIdButton.IsDisposed)
                {
                    _copyEmpIdButton.Text = "사번 복사";
                }
            };

            BackColor = UiTheme.CanvasBg;
            Font = UiTheme.FontBody;
            Dock = DockStyle.Fill;

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.Padding = new Padding(12, 8, 12, 8);
            root.ColumnCount = 1;
            root.RowCount = 4;
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 106));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 158));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));

            // -----------------------------------------------------------------
            // Row 1: Backup source bar
            // -----------------------------------------------------------------
            AsanCardPanel sourceCard = new AsanCardPanel();
            sourceCard.Dock = DockStyle.Fill;
            sourceCard.Margin = new Padding(0, 0, 0, 8);
            sourceCard.Padding = new Padding(12, 7, 12, 7);

            TableLayoutPanel sourceInner = new TableLayoutPanel();
            sourceInner.Dock = DockStyle.Fill;
            sourceInner.Margin = new Padding(0);
            sourceInner.ColumnCount = 1;
            sourceInner.RowCount = 3;
            sourceInner.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
            sourceInner.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            sourceInner.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            Label sourceTitle = new Label();
            sourceTitle.Dock = DockStyle.Fill;
            sourceTitle.Font = UiTheme.FontBodyBold;
            sourceTitle.ForeColor = UiTheme.AsanDeep;
            sourceTitle.TextAlign = ContentAlignment.MiddleLeft;
            sourceTitle.Text = "복원 원본 선택 (백업 JSON 자동 탐색 · 수동 입력)";

            TableLayoutPanel sourceControls = new TableLayoutPanel();
            sourceControls.Dock = DockStyle.Fill;
            sourceControls.Margin = new Padding(0);
            sourceControls.ColumnCount = 4;
            sourceControls.RowCount = 1;
            sourceControls.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            sourceControls.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            sourceControls.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96));
            sourceControls.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 114));
            sourceControls.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 86));

            _backupCombo = new ComboBox();
            _backupCombo.Dock = DockStyle.Fill;
            _backupCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            _backupCombo.DropDownWidth = 480;
            _backupCombo.Font = UiTheme.FontBody;
            _backupCombo.Margin = new Padding(0, 3, 8, 2);
            _backupCombo.SelectionChangeCommitted += OnBackupComboCommitted;

            _openFileButton = CreateActionButton("파일 열기", AsanButtonVariant.Secondary, 88);
            _openFileButton.Dock = DockStyle.Fill;
            _openFileButton.Margin = new Padding(0, 1, 6, 1);
            _openFileButton.Click += OnOpenBackupFileClick;

            _manualModeButton = CreateActionButton("수동 입력 전환", AsanButtonVariant.SoftTeal, 106);
            _manualModeButton.Dock = DockStyle.Fill;
            _manualModeButton.Margin = new Padding(0, 1, 6, 1);
            _manualModeButton.Click += OnToggleManualModeClick;

            _dbLookupButton = CreateActionButton("DB 조회", AsanButtonVariant.Secondary, 80);
            _dbLookupButton.Dock = DockStyle.Fill;
            _dbLookupButton.Margin = new Padding(0, 1, 0, 1);
            _dbLookupButton.Click += OnDbLookupClick;

            sourceControls.Controls.Add(_backupCombo, 0, 0);
            sourceControls.Controls.Add(_openFileButton, 1, 0);
            sourceControls.Controls.Add(_manualModeButton, 2, 0);
            sourceControls.Controls.Add(_dbLookupButton, 3, 0);

            TableLayoutPanel matchRow = new TableLayoutPanel();
            matchRow.Dock = DockStyle.Fill;
            matchRow.Margin = new Padding(0);
            matchRow.ColumnCount = 2;
            matchRow.RowCount = 1;
            matchRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            matchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            matchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));

            _matchSummaryLabel = new Label();
            _matchSummaryLabel.Dock = DockStyle.Fill;
            _matchSummaryLabel.TextAlign = ContentAlignment.MiddleLeft;
            _matchSummaryLabel.Font = UiTheme.FontSmall;
            _matchSummaryLabel.ForeColor = UiTheme.InkSecondary;
            _matchSummaryLabel.AutoEllipsis = true;
            _matchSummaryLabel.Text = "로컬 백업 파일을 선택하거나 수동 입력 모드로 전환해 주세요.";

            _pickCandidateButton = CreateActionButton("후보 선택", AsanButtonVariant.SoftOrange, 102);
            _pickCandidateButton.Dock = DockStyle.Fill;
            _pickCandidateButton.Margin = new Padding(8, 0, 0, 0);
            _pickCandidateButton.Visible = false;
            _pickCandidateButton.Click += OnPickCandidateClick;

            matchRow.Controls.Add(_matchSummaryLabel, 0, 0);
            matchRow.Controls.Add(_pickCandidateButton, 1, 0);

            sourceInner.Controls.Add(sourceTitle, 0, 0);
            sourceInner.Controls.Add(sourceControls, 0, 1);
            sourceInner.Controls.Add(matchRow, 0, 2);
            sourceCard.Controls.Add(sourceInner);

            // -----------------------------------------------------------------
            // Row 2: Core restore fields card
            // -----------------------------------------------------------------
            AsanCardPanel fieldsCard = new AsanCardPanel();
            fieldsCard.Dock = DockStyle.Fill;
            fieldsCard.Margin = new Padding(0, 0, 0, 8);
            fieldsCard.Padding = new Padding(12, 8, 12, 8);

            TableLayoutPanel fieldsLayout = new TableLayoutPanel();
            fieldsLayout.Dock = DockStyle.Fill;
            fieldsLayout.Margin = new Padding(0);
            fieldsLayout.ColumnCount = 4;
            fieldsLayout.RowCount = 4;
            fieldsLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
            fieldsLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48f));
            fieldsLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 102));
            fieldsLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52f));
            fieldsLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            fieldsLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            fieldsLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            fieldsLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));

            Label fieldsHeader = new Label();
            fieldsHeader.Dock = DockStyle.Fill;
            fieldsHeader.Font = UiTheme.FontBodyBold;
            fieldsHeader.ForeColor = UiTheme.AsanDeep;
            fieldsHeader.TextAlign = ContentAlignment.MiddleLeft;
            fieldsHeader.Text = "적용 네트워크 · 자산 식별 정보 (/24 고정)";
            fieldsLayout.SetColumnSpan(fieldsHeader, 4);

            _targetNameBox = new PaddedTextBoxPanel(false);
            _targetNameBox.Dock = DockStyle.Top;
            _targetNameBox.Height = 30;
            _targetNameBox.Margin = new Padding(0, 3, 14, 3);
            _targetNameBox.InnerTextBox.CharacterCasing = CharacterCasing.Upper;
            _targetNameBox.InnerTextBox.TextChanged += OnCoreFieldTextChanged;
            _targetNameBox.InnerTextBox.Leave += delegate
            {
                string cleaned = AssetNameClassifier.NormalizeAssetId(_targetNameBox.Text);
                if (!String.Equals(cleaned, _targetNameBox.Text, StringComparison.Ordinal))
                {
                    _targetNameBox.Text = cleaned;
                }
            };

            _workTypeCombo = new ComboBox();
            _workTypeCombo.Dock = DockStyle.Fill;
            _workTypeCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            _workTypeCombo.DropDownWidth = 340;
            _workTypeCombo.Font = UiTheme.FontBody;
            _workTypeCombo.Margin = new Padding(0, 6, 0, 4);
            _workTypeCombo.SelectionChangeCommitted += delegate { ApplyWorkTypeSelection(); };

            _ipBox = new PaddedTextBoxPanel(false);
            _ipBox.Dock = DockStyle.Top;
            _ipBox.Height = 30;
            _ipBox.Margin = new Padding(0, 3, 14, 3);
            _ipBox.InnerTextBox.TextChanged += OnIpTextChanged;

            _gatewayBox = new PaddedTextBoxPanel(false);
            _gatewayBox.Dock = DockStyle.Top;
            _gatewayBox.Height = 30;
            _gatewayBox.Margin = new Padding(0, 3, 0, 3);
            _gatewayBox.InnerTextBox.TextChanged += OnCoreFieldTextChanged;

            _workgroupBox = new PaddedTextBoxPanel(false);
            _workgroupBox.Dock = DockStyle.Top;
            _workgroupBox.Height = 30;
            _workgroupBox.Margin = new Padding(0, 3, 14, 3);
            _workgroupBox.InnerTextBox.CharacterCasing = CharacterCasing.Upper;
            _workgroupBox.Text = "WORKGROUP";

            _adapterCombo = new ComboBox();
            _adapterCombo.Dock = DockStyle.Fill;
            _adapterCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            _adapterCombo.DropDownWidth = 460;
            _adapterCombo.Font = UiTheme.FontBody;
            _adapterCombo.Margin = new Padding(0, 6, 0, 4);
            _adapterCombo.SelectionChangeCommitted += delegate { RefreshWifiSection(); };

            fieldsLayout.Controls.Add(fieldsHeader, 0, 0);
            fieldsLayout.Controls.Add(CreateFieldLabel("신규 관리번호"), 0, 1);
            fieldsLayout.Controls.Add(_targetNameBox, 1, 1);
            fieldsLayout.Controls.Add(CreateFieldLabel("작업 유형"), 2, 1);
            fieldsLayout.Controls.Add(_workTypeCombo, 3, 1);

            fieldsLayout.Controls.Add(CreateFieldLabel("IPv4 (/24)"), 0, 2);
            fieldsLayout.Controls.Add(_ipBox, 1, 2);
            fieldsLayout.Controls.Add(CreateFieldLabel("게이트웨이"), 2, 2);
            fieldsLayout.Controls.Add(_gatewayBox, 3, 2);

            fieldsLayout.Controls.Add(CreateFieldLabel("작업그룹"), 0, 3);
            fieldsLayout.Controls.Add(_workgroupBox, 1, 3);
            fieldsLayout.Controls.Add(CreateFieldLabel("대상 어댑터"), 2, 3);
            fieldsLayout.Controls.Add(_adapterCombo, 3, 3);

            fieldsCard.Controls.Add(fieldsLayout);

            // -----------------------------------------------------------------
            // Row 3: Wi-Fi pre-setup strip
            // -----------------------------------------------------------------
            AsanCardPanel wifiCard = new AsanCardPanel();
            wifiCard.Dock = DockStyle.Fill;
            wifiCard.Margin = new Padding(0, 0, 0, 8);
            wifiCard.Padding = new Padding(12, 6, 12, 6);

            TableLayoutPanel wifiLayout = new TableLayoutPanel();
            wifiLayout.Dock = DockStyle.Fill;
            wifiLayout.Margin = new Padding(0);
            wifiLayout.ColumnCount = 5;
            wifiLayout.RowCount = 1;
            wifiLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            wifiLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 166));
            wifiLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            wifiLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 88));
            wifiLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96));
            wifiLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 10));

            _wifiSetupButton = CreateActionButton("Wi-Fi 자동설정 실행", AsanButtonVariant.Orange, 158);
            _wifiSetupButton.Dock = DockStyle.Fill;
            _wifiSetupButton.Margin = new Padding(0, 1, 8, 1);
            _wifiSetupButton.Click += OnWifiSetupClick;

            _wifiStatusBadge = new StatusBadgeLabel();
            _wifiStatusBadge.Dock = DockStyle.Fill;
            _wifiStatusBadge.Margin = new Padding(0, 3, 8, 3);
            _wifiStatusBadge.SetBadge("Wi-Fi 미연결", UiTheme.InkMuted, UiTheme.RowAltBg, UiTheme.Border);

            _wifiCheckButton = CreateActionButton("상태 확인", AsanButtonVariant.Secondary, 80);
            _wifiCheckButton.Dock = DockStyle.Fill;
            _wifiCheckButton.Margin = new Padding(0, 1, 8, 1);
            _wifiCheckButton.Click += OnCheckWifiClick;

            _copyEmpIdButton = CreateActionButton("사번 복사", AsanButtonVariant.Secondary, 88);
            _copyEmpIdButton.Dock = DockStyle.Fill;
            _copyEmpIdButton.Margin = new Padding(0, 1, 0, 1);
            _copyEmpIdButton.Click += OnCopyEmpIdClick;

            Panel spacer = new Panel();
            spacer.Dock = DockStyle.Fill;

            wifiLayout.Controls.Add(_wifiSetupButton, 0, 0);
            wifiLayout.Controls.Add(_wifiStatusBadge, 1, 0);
            wifiLayout.Controls.Add(_wifiCheckButton, 2, 0);
            wifiLayout.Controls.Add(_copyEmpIdButton, 3, 0);
            wifiLayout.Controls.Add(spacer, 4, 0);
            wifiCard.Controls.Add(wifiLayout);

            // -----------------------------------------------------------------
            // Row 4: Bottom action bar
            // -----------------------------------------------------------------
            FlowLayoutPanel actionBar = new FlowLayoutPanel();
            actionBar.Dock = DockStyle.Fill;
            actionBar.Margin = new Padding(0);
            actionBar.FlowDirection = FlowDirection.RightToLeft;
            actionBar.WrapContents = false;
            actionBar.Padding = new Padding(0, 4, 0, 0);

            _netClientHelperButton = CreateActionButton("넷클라 도우미 (Alt+C)", AsanButtonVariant.Secondary, 168);
            _netClientHelperButton.Height = 38;
            _netClientHelperButton.Margin = new Padding(0, 0, 0, 0);
            _netClientHelperButton.Click += delegate
            {
                EventHandler handler = SidePanelRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };

            _netClientCancelButton = CreateActionButton("대기 취소", AsanButtonVariant.Orange, 96);
            _netClientCancelButton.Height = 38;
            _netClientCancelButton.Margin = new Padding(0, 0, 8, 0);
            _netClientCancelButton.Visible = false;
            _netClientCancelButton.Click += OnCancelNetClientClick;

            _netClientSetupButton = CreateActionButton("넷클라 설치 · 자동입력", AsanButtonVariant.SoftTeal, 186);
            _netClientSetupButton.Height = 38;
            _netClientSetupButton.Margin = new Padding(0, 0, 8, 0);
            _netClientSetupButton.Click += OnNetClientSetupClick;

            _applyButton = CreateActionButton("네트워크 복원 · 개통 적용", AsanButtonVariant.Primary, 218);
            _applyButton.Height = 38;
            _applyButton.Margin = new Padding(0, 0, 8, 0);
            _applyButton.Click += OnApplyRestoreClick;

            actionBar.Controls.Add(_netClientHelperButton);
            actionBar.Controls.Add(_netClientCancelButton);
            actionBar.Controls.Add(_netClientSetupButton);
            actionBar.Controls.Add(_applyButton);

            root.Controls.Add(sourceCard, 0, 0);
            root.Controls.Add(fieldsCard, 0, 1);
            root.Controls.Add(wifiCard, 0, 2);
            root.Controls.Add(actionBar, 0, 3);
            Controls.Add(root);

            PopulateWorkTypeOptions(null, false);
            SyncButtonStates(false, false);
        }

        public void RefreshFromContext(bool autoLoadLatestBackup)
        {
            PopulateAdapterCombo();
            PopulateBackupCombo(autoLoadLatestBackup);
            RefreshWifiSection();
            SyncButtonStates(_isBusy, _context != null && _context.IsNetworkActivated);
        }

        public void SyncButtonStates(bool isBusy, bool isNetworkActivated)
        {
            _isBusy = isBusy;
            _isNetworkActivated = isNetworkActivated;
            string busyMsg = "현재 작업이 진행 중입니다. 완료 후 다시 시도해 주세요.";

            SetButtonState(_openFileButton, !isBusy, busyMsg, "로컬 폴더에서 백업 JSON 파일을 직접 선택합니다.");
            SetButtonState(_manualModeButton, !isBusy, busyMsg, "백업 파일 없이 수동 입력과 DB 조회 모드로 전환합니다.");
            SetButtonState(_dbLookupButton, !isBusy, busyMsg, "입력한 관리번호 또는 IP로 자산 DB를 조회합니다.");
            SetButtonState(_pickCandidateButton, !isBusy && _pendingCandidates.Length > 1, busyMsg, "동일 IP의 자산 후보 중 하나를 선택합니다.");

            bool hasWifiNic = HasWifiCapability();
            SetButtonState(
                _wifiSetupButton,
                !isBusy && hasWifiNic,
                isBusy ? busyMsg : "무선(Wi-Fi) 어댑터가 감지되면 IP 설정 전에도 실행할 수 있습니다.",
                "WiFi(ASAN)_자동설정.exe 또는 Wi-Fi-ASAN.xml로 무선 프로파일을 사전 연결합니다.");

            SetButtonState(
                _wifiCheckButton,
                !isBusy && hasWifiNic,
                isBusy ? busyMsg : "확인할 무선(Wi-Fi) 어댑터가 없습니다.",
                "현재 무선 어댑터의 SSID 연결 상태를 확인합니다.");

            string empId = ResolveCurrentEmpId();
            SetButtonState(
                _copyEmpIdButton,
                !isBusy && !String.IsNullOrEmpty(empId),
                isBusy ? busyMsg : "백업 또는 실행 중인 NetClient6에서 읽은 사번이 없습니다.",
                "무선 인증 입력용 사번(" + empId + ")을 클립보드로 복사합니다.");

            bool hasAdapter = GetSelectedAdapter() != null;
            SetButtonState(
                _applyButton,
                !isBusy && hasAdapter,
                isBusy ? busyMsg : "적용할 물리 유선/무선 어댑터를 선택해 주세요.",
                "고정 IPv4(/24)·DNS 적용, 개통 Ping 점검, 컴퓨터 이름·작업그룹 예약을 수행합니다.");

            string ncDisabledReason = isBusy
                ? busyMsg
                : (_isNetClientBusy ? "NetClient6 창 대기 또는 자동입력이 진행 중입니다." : "네트워크 개통 확인 후 활성화됩니다");
            SetButtonState(
                _netClientSetupButton,
                !isBusy && !_isNetClientBusy && _isNetworkActivated,
                ncDisabledReason,
                "NetClient6 설치 또는 실행 중인 창에 쓰기 가능한 항목을 자동입력합니다.");

            _netClientCancelButton.Visible = _isNetClientBusy;
            SetButtonState(_netClientCancelButton, _isNetClientBusy, "진행 중인 대기가 없습니다.", "NetClient6 창 대기를 중단합니다.");

            SetButtonState(_netClientHelperButton, !isBusy, busyMsg, "우/좌측 도킹 가능한 NetClient6 등록 도우미 창을 엽니다. (Alt+C)");
        }

        public void RefreshWifiSection()
        {
            if (_context == null) return;
            WifiConnectionStatus wifi = _context.WifiStatus;
            string targetSsid = _context.SiteConfig != null ? _context.SiteConfig.WifiSsid : String.Empty;
            NetworkAdapterInfo selected = GetSelectedAdapter();

            if (!HasWifiCapability())
            {
                _wifiStatusBadge.SetBadge("무선 어댑터 없음", UiTheme.InkMuted, UiTheme.RowAltBg, UiTheme.Border);
            }
            else if (wifi != null && wifi.Connected)
            {
                string ssidText = String.IsNullOrEmpty(wifi.Ssid) ? "연결됨" : wifi.Ssid;
                bool matched = String.IsNullOrEmpty(targetSsid) || String.Equals(wifi.Ssid, targetSsid, StringComparison.OrdinalIgnoreCase);
                if (matched)
                {
                    _wifiStatusBadge.SetBadge("Wi-Fi 연결됨 · " + ssidText, UiTheme.SemNormalFg, UiTheme.SemNormalBg, UiTheme.SemNormalBd);
                }
                else
                {
                    _wifiStatusBadge.SetBadge("다른 SSID 연결됨 · " + ssidText, UiTheme.SemWarnFg, UiTheme.SemWarnBg, UiTheme.SemWarnBd);
                }
            }
            else if (selected != null && selected.ConnectionType == AdapterConnectionType.Wired)
            {
                _wifiStatusBadge.SetBadge("유선 선택됨 · Wi-Fi 미연결", UiTheme.InkSecondary, UiTheme.MetaBarBg, UiTheme.Border);
            }
            else
            {
                _wifiStatusBadge.SetBadge("Wi-Fi 미연결", UiTheme.SemWarnFg, UiTheme.SemWarnBg, UiTheme.SemWarnBd);
            }

            SyncButtonStates(_isBusy, _isNetworkActivated);
        }

        public void LoadBackupDocument(NetworkBackupDocument doc, string filePath)
        {
            if (doc == null) return;
            _isManualMode = false;
            _manualModeButton.Text = "수동 입력 전환";
            _context.ActiveBackupDocument = doc;
            _context.ActiveBackupFilePath = filePath ?? String.Empty;

            _suppressFieldEvents = true;
            try
            {
                _ipBox.Text = (!String.IsNullOrWhiteSpace(doc.IPAddress) && !String.Equals(doc.IPAddress, "0.0.0.0", StringComparison.Ordinal))
                    ? doc.IPAddress.Trim()
                    : String.Empty;
                _gatewayBox.Text = (!String.IsNullOrWhiteSpace(doc.Gateway) && !String.Equals(doc.Gateway, "0.0.0.0", StringComparison.Ordinal))
                    ? doc.Gateway.Trim()
                    : IpValidator.GetGatewayFromIp(_ipBox.Text, String.Empty);
                _workgroupBox.Text = String.IsNullOrWhiteSpace(doc.Workgroup) ? "WORKGROUP" : doc.Workgroup.Trim().ToUpperInvariant();
            }
            finally
            {
                _suppressFieldEvents = false;
            }

            string preferredOld = AssetNameClassifier.GetPreferredOldAssetName(doc.ComputerName, doc.NetClientAssetId);
            if (String.IsNullOrWhiteSpace(preferredOld))
            {
                preferredOld = doc.AssetId;
            }

            RecommendAdapterFromBackup(doc.ConnectionType, doc.OldAdapterModel);
            LookupAssetAndApply(preferredOld, _ipBox.Text, false);
            SyncContextTargets();
            RefreshWifiSection();
        }

        public void SwitchToManualMode()
        {
            _isManualMode = true;
            _manualModeButton.Text = "수동 입력 중";
            _context.ActiveBackupDocument = null;
            _context.ActiveBackupFilePath = String.Empty;
            _context.SelectedRestoreRecord = null;
            _pendingCandidates = new AssetRecord[0];
            _pickCandidateButton.Visible = false;

            _suppressFieldEvents = true;
            try
            {
                if (_context.CurrentSnapshot != null)
                {
                    if (String.IsNullOrWhiteSpace(_targetNameBox.Text))
                    {
                        _targetNameBox.Text = AssetNameClassifier.NormalizeAssetId(_context.CurrentSnapshot.ComputerName);
                    }

                    if (String.IsNullOrWhiteSpace(_workgroupBox.Text))
                    {
                        _workgroupBox.Text = String.IsNullOrWhiteSpace(_context.CurrentSnapshot.Workgroup)
                            ? "WORKGROUP"
                            : _context.CurrentSnapshot.Workgroup;
                    }
                }
            }
            finally
            {
                _suppressFieldEvents = false;
            }

            _restoreBaseName = AssetNameClassifier.NormalizeAssetId(_targetNameBox.Text);
            _restoreBaseAnalysis = AssetNameClassifier.Analyze(_restoreBaseName, false);
            PopulateWorkTypeOptions(null, true);
            _matchSummaryLabel.Text = "수동 입력 모드입니다. 관리번호·IPv4·게이트웨이를 입력하거나 DB 조회를 실행해 주세요.";
            _matchSummaryLabel.ForeColor = UiTheme.SemInfoFg;
            SyncContextTargets();
            SyncButtonStates(_isBusy, _isNetworkActivated);
        }

        private void PopulateBackupCombo(bool autoLoadLatest)
        {
            _backupCombo.Items.Clear();
            BackupFileDescriptor[] files = _context != null && _context.BackupFiles != null
                ? _context.BackupFiles
                : new BackupFileDescriptor[0];

            for (int i = 0; i < files.Length; i++)
            {
                BackupFileDescriptor f = files[i];
                string prefixTag = f.IsLegacyPrefix ? "[구형]" : "[백업]";
                BackupComboItem item = new BackupComboItem();
                item.Descriptor = f;
                item.DisplayText = String.Format("{0} {1} ({2:MM-dd HH:mm})", prefixTag, f.FileName, f.LastWriteTime);
                _backupCombo.Items.Add(item);
            }

            if (_backupCombo.Items.Count > 0)
            {
                int selectedIdx = 0;
                if (!String.IsNullOrEmpty(_context.ActiveBackupFilePath))
                {
                    for (int i = 0; i < _backupCombo.Items.Count; i++)
                    {
                        BackupComboItem bi = _backupCombo.Items[i] as BackupComboItem;
                        if (bi != null && String.Equals(bi.Descriptor.FullPath, _context.ActiveBackupFilePath, StringComparison.OrdinalIgnoreCase))
                        {
                            selectedIdx = i;
                            break;
                        }
                    }
                }

                _backupCombo.SelectedIndex = selectedIdx;
                if (autoLoadLatest && _context.ActiveBackupDocument == null)
                {
                    BackupComboItem chosen = _backupCombo.SelectedItem as BackupComboItem;
                    if (chosen != null)
                    {
                        try
                        {
                            NetworkBackupDocument doc = _context.NetworkService.LoadBackupJson(chosen.Descriptor.FullPath);
                            LoadBackupDocument(doc, chosen.Descriptor.FullPath);
                        }
                        catch (Exception ex)
                        {
                            _context.BugReportService.RecordError("RestorePage.AutoLoadBackup", ex, null);
                        }
                    }
                }
            }
            else if (!_isManualMode && _context != null && _context.ActiveBackupDocument == null)
            {
                SwitchToManualMode();
            }
        }

        private void PopulateAdapterCombo()
        {
            NetworkAdapterInfo prev = GetSelectedAdapter();
            _adapterCombo.Items.Clear();

            AdapterInventorySnapshot inv = _context != null ? _context.Inventory : null;
            if (inv == null || inv.Devices.Count == 0)
            {
                return;
            }

            int selectedIndex = 0;
            for (int i = 0; i < inv.Devices.Count; i++)
            {
                NetworkAdapterInfo nic = inv.Devices[i];
                AdapterComboItem item = new AdapterComboItem();
                item.Adapter = nic;
                item.DisplayText = AppSessionContext.FormatAdapterDisplay(nic);
                _adapterCombo.Items.Add(item);

                if (prev != null &&
                    String.Equals(nic.InterfaceGuid, prev.InterfaceGuid, StringComparison.OrdinalIgnoreCase) &&
                    nic.InterfaceIndex == prev.InterfaceIndex)
                {
                    selectedIndex = i;
                }
            }

            if (_adapterCombo.Items.Count > 0)
            {
                _adapterCombo.SelectedIndex = selectedIndex;
            }
        }

        private void RecommendAdapterFromBackup(string connectionType, string preferredModel)
        {
            if (_context == null || _context.Inventory == null || _adapterCombo.Items.Count == 0)
            {
                return;
            }

            NetworkAdapterInfo recommended = NetworkService.RecommendRestoreAdapter(
                _context.Inventory.Devices,
                connectionType,
                preferredModel);
            if (recommended == null) return;

            for (int i = 0; i < _adapterCombo.Items.Count; i++)
            {
                AdapterComboItem item = _adapterCombo.Items[i] as AdapterComboItem;
                if (item != null && item.Adapter == recommended)
                {
                    _adapterCombo.SelectedIndex = i;
                    break;
                }
            }
        }

        private void LookupAssetAndApply(string assetIdOrComputerName, string ipAddress, bool preserveUserIp)
        {
            if (_context == null || _context.AssetDbService == null) return;

            string rawId = (assetIdOrComputerName ?? String.Empty).Trim();
            bool hadTrailingUnderscore = rawId.EndsWith("_", StringComparison.Ordinal);
            string normalized = AssetNameClassifier.NormalizeAssetId(rawId);

            _restoreBaseName = normalized;
            _restoreBaseAnalysis = AssetNameClassifier.Analyze(normalized, false);

            AssetLookupResult lookup = _context.AssetDbService.FindAsset(normalized, ipAddress);
            if (lookup.Found && lookup.Record != null)
            {
                ApplyMatchedAssetRecord(lookup.Record, hadTrailingUnderscore, preserveUserIp);
                return;
            }

            _context.SelectedRestoreRecord = null;
            if (lookup.HasMultipleIpCandidates)
            {
                _pendingCandidates = lookup.Candidates;
                _pickCandidateButton.Visible = true;
                _matchSummaryLabel.Text = String.Format(
                    "{0} · 동일 IP({1})에 자산 {2}건이 매칭되었습니다. 후보 선택 버튼을 눌러 대상을 지정해 주세요.",
                    AppSessionContext.FormatAssetCategoryText(_restoreBaseAnalysis),
                    ipAddress,
                    lookup.Candidates.Length);
                _matchSummaryLabel.ForeColor = UiTheme.SemWarnFg;
                PopulateWorkTypeOptions(null, true);
                SyncButtonStates(_isBusy, _isNetworkActivated);
                return;
            }

            _pendingCandidates = new AssetRecord[0];
            _pickCandidateButton.Visible = false;
            PopulateWorkTypeOptions(null, false);
            _matchSummaryLabel.Text = String.Format(
                "{0}{1} · DB 일치 항목 없음 (적용값을 직접 확인해 주세요)",
                AppSessionContext.FormatAssetCategoryText(_restoreBaseAnalysis),
                hadTrailingUnderscore ? " · 끝자리 _ 자동 제거" : String.Empty);
            _matchSummaryLabel.ForeColor = UiTheme.InkSecondary;
        }

        private void ApplyMatchedAssetRecord(AssetRecord record, bool hadTrailingUnderscore, bool preserveUserIp)
        {
            _pendingCandidates = new AssetRecord[0];
            _pickCandidateButton.Visible = false;
            _context.SelectedRestoreRecord = record;

            if (record != null)
            {
                if (!AssetNameClassifier.Analyze(_restoreBaseName, false).IsValidFormat && !String.IsNullOrEmpty(record.OldID))
                {
                    _restoreBaseName = record.OldID;
                    _restoreBaseAnalysis = AssetNameClassifier.Analyze(_restoreBaseName, false);
                }

                if (!preserveUserIp &&
                    (!IpValidator.IsValidNonZeroIPv4(_ipBox.Text)) &&
                    IpValidator.IsValidNonZeroIPv4(record.DB_IP))
                {
                    _suppressFieldEvents = true;
                    try
                    {
                        _ipBox.Text = record.DB_IP;
                        _gatewayBox.Text = IpValidator.GetGatewayFromIp(record.DB_IP, _gatewayBox.Text);
                    }
                    finally
                    {
                        _suppressFieldEvents = false;
                    }
                }

                string nextId = String.IsNullOrEmpty(record.NewID) ? "미지정(폐기/유지)" : record.NewID;
                _matchSummaryLabel.Text = String.Format(
                    "{0} | {1} → {2} | {3} {4} | {5} {6}{7}",
                    AppSessionContext.FormatAssetCategoryText(_restoreBaseAnalysis),
                    record.OldID,
                    nextId,
                    record.WorkType,
                    record.Shift,
                    record.Dept,
                    record.Location,
                    hadTrailingUnderscore ? " (끝자리 _ 제거)" : String.Empty);
                _matchSummaryLabel.ForeColor = UiTheme.AsanDeep;
            }

            PopulateWorkTypeOptions(record, false);
        }

        private void PopulateWorkTypeOptions(AssetRecord record, bool keepCurrentName)
        {
            _workTypeCombo.Items.Clear();
            if (record != null && !String.IsNullOrEmpty(record.NewID))
            {
                _workTypeCombo.Items.Add("DB 신규 관리번호 적용");
            }

            if (_restoreBaseAnalysis.Category == AssetCategory.Recycle)
            {
                _workTypeCombo.Items.Add("업그레이드 · 기존 관리번호 유지");
            }
            else if (_restoreBaseAnalysis.Category == AssetCategory.Other)
            {
                _workTypeCombo.Items.Add("기존 관리번호 유지");
            }

            _workTypeCombo.Items.Add("본체 교체 · 신규 관리번호 직접 입력");
            if (_workTypeCombo.Items.Count > 0)
            {
                _workTypeCombo.SelectedIndex = 0;
            }

            if (!keepCurrentName)
            {
                ApplyWorkTypeSelection();
            }
        }

        private void ApplyWorkTypeSelection()
        {
            string mode = Convert.ToString(_workTypeCombo.SelectedItem) ?? String.Empty;
            _suppressFieldEvents = true;
            try
            {
                if (mode.StartsWith("DB 신규", StringComparison.Ordinal) && _context != null && _context.SelectedRestoreRecord != null)
                {
                    _targetNameBox.Text = AssetNameClassifier.NormalizeAssetId(_context.SelectedRestoreRecord.NewID);
                }
                else if (mode.EndsWith("관리번호 유지", StringComparison.Ordinal))
                {
                    _targetNameBox.Text = _restoreBaseAnalysis.Normalized;
                }
                else if (String.IsNullOrWhiteSpace(_targetNameBox.Text) && !String.IsNullOrEmpty(_restoreBaseName))
                {
                    _targetNameBox.Text = _restoreBaseName;
                }
            }
            finally
            {
                _suppressFieldEvents = false;
            }

            SyncContextTargets();
        }

        private void OnBackupComboCommitted(object sender, EventArgs e)
        {
            BackupComboItem item = _backupCombo.SelectedItem as BackupComboItem;
            if (item == null || item.Descriptor == null) return;
            try
            {
                NetworkBackupDocument doc = _context.NetworkService.LoadBackupJson(item.Descriptor.FullPath);
                LoadBackupDocument(doc, item.Descriptor.FullPath);
                RaiseStatus("백업 불러옴: " + item.Descriptor.FileName);
            }
            catch (Exception ex)
            {
                _context.BugReportService.RecordError("RestorePage.LoadBackupCombo", ex, null);
                MessageBox.Show(FindForm(), "백업 파일을 불러오지 못했습니다.\r\n" + ex.Message, "백업 로드 오류", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void OnOpenBackupFileClick(object sender, EventArgs e)
        {
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Title = "복원할 네트워크 백업 JSON 파일 선택";
                dlg.Filter = "네트워크 백업 JSON (*.json)|*.json";
                dlg.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                if (dlg.ShowDialog(FindForm()) != DialogResult.OK)
                {
                    return;
                }

                try
                {
                    NetworkBackupDocument doc = _context.NetworkService.LoadBackupJson(dlg.FileName);
                    LoadBackupDocument(doc, dlg.FileName);
                    RaiseStatus("백업 파일 열기 완료: " + Path.GetFileName(dlg.FileName));
                }
                catch (Exception ex)
                {
                    _context.BugReportService.RecordError("RestorePage.OpenBackupFile", ex, null);
                    MessageBox.Show(FindForm(), "백업 파일을 열지 못했습니다.\r\n" + ex.Message, "파일 열기 오류", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        private void OnToggleManualModeClick(object sender, EventArgs e)
        {
            SwitchToManualMode();
            RaiseStatus("수동 입력 모드로 전환했습니다.");
        }

        private void OnDbLookupClick(object sender, EventArgs e)
        {
            string queryId = AssetNameClassifier.NormalizeAssetId(_targetNameBox.Text);
            if (!String.Equals(queryId, _targetNameBox.Text, StringComparison.Ordinal))
            {
                _targetNameBox.Text = queryId;
            }

            LookupAssetAndApply(queryId, _ipBox.Text, true);
            SyncContextTargets();
        }

        private void OnPickCandidateClick(object sender, EventArgs e)
        {
            if (_pendingCandidates == null || _pendingCandidates.Length <= 1) return;
            using (AssetCandidateDialog dlg = new AssetCandidateDialog(_pendingCandidates))
            {
                if (dlg.ShowDialog(FindForm()) == DialogResult.OK && dlg.SelectedRecord != null)
                {
                    ApplyMatchedAssetRecord(dlg.SelectedRecord, false, true);
                    SyncContextTargets();
                }
            }
        }

        private void OnCoreFieldTextChanged(object sender, EventArgs e)
        {
            if (!_suppressFieldEvents)
            {
                SyncContextTargets();
            }
        }

        private void OnIpTextChanged(object sender, EventArgs e)
        {
            if (_suppressFieldEvents) return;
            string ip = _ipBox.Text.Trim();
            if (IpValidator.IsValidNonZeroIPv4(ip))
            {
                _suppressFieldEvents = true;
                try
                {
                    _gatewayBox.Text = IpValidator.GetGatewayFromIp(ip, _gatewayBox.Text);
                }
                finally
                {
                    _suppressFieldEvents = false;
                }
            }

            SyncContextTargets();
        }

        private async void OnWifiSetupClick(object sender, EventArgs e)
        {
            if (_context == null || _isBusy) return;

            try
            {
                SyncButtonStates(true, _isNetworkActivated);
                RaiseStatus("Wi-Fi 자동설정 파일을 탐색하고 실행합니다...");

                string setupPath = await Task.Run(delegate
                {
                    return _context.WifiSetupService.FindWifiSetupExecutable(true);
                });

                if (String.IsNullOrEmpty(setupPath))
                {
                    using (OpenFileDialog dlg = new OpenFileDialog())
                    {
                        dlg.Title = "WiFi(ASAN)_자동설정.exe 또는 Wi-Fi-ASAN.xml 선택";
                        dlg.Filter = "Wi-Fi 자동설정|WiFi(ASAN)_자동설정.exe;*자동설정*.exe;Wi-Fi-ASAN.xml|모든 실행/XML|*.exe;*.xml";
                        if (dlg.ShowDialog(FindForm()) == DialogResult.OK)
                        {
                            setupPath = dlg.FileName;
                        }
                    }
                }

                if (String.IsNullOrEmpty(setupPath))
                {
                    RaiseStatus("Wi-Fi 자동설정 실행을 취소했습니다.");
                    return;
                }

                NetworkAdapterInfo wifiNic = ResolveWifiAdapter();
                string targetSsid = _context.SiteConfig != null ? _context.SiteConfig.WifiSsid : String.Empty;
                string adapterName = wifiNic != null ? wifiNic.Name : String.Empty;

                WifiSetupExecutionResult execRes = await Task.Run(delegate
                {
                    return _context.WifiSetupService.ExecuteWifiSetup(setupPath, targetSsid, adapterName);
                });

                WifiConnectionStatus status = await Task.Run(delegate
                {
                    return wifiNic != null ? _context.WifiSetupService.GetWifiConnectionInfo(wifiNic) : new WifiConnectionStatus();
                });

                _context.WifiStatus = status;
                _context.BugReportService.LogInfo("WifiSetup", execRes.Message + " (WD=" + execRes.WorkingDirectoryUsed + ")");
                RefreshWifiSection();
                RaiseStatus(execRes.Message);
            }
            catch (Exception ex)
            {
                _context.BugReportService.RecordError("RestorePage.WifiSetup", ex, null);
                RaiseStatus("Wi-Fi 자동설정 중 오류가 발생했습니다.");
                MessageBox.Show(FindForm(), "Wi-Fi 자동설정에 실패했습니다.\r\n" + ex.Message, "Wi-Fi 설정 오류", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                SyncButtonStates(false, _isNetworkActivated);
            }
        }

        private async void OnCheckWifiClick(object sender, EventArgs e)
        {
            if (_context == null || _isBusy) return;
            NetworkAdapterInfo wifiNic = ResolveWifiAdapter();
            if (wifiNic == null) return;

            try
            {
                SyncButtonStates(true, _isNetworkActivated);
                WifiConnectionStatus status = await Task.Run(delegate
                {
                    return _context.WifiSetupService.GetWifiConnectionInfo(wifiNic);
                });
                _context.WifiStatus = status;
                RefreshWifiSection();
                RaiseStatus(status.Connected ? ("Wi-Fi 연결됨: " + status.Ssid) : "Wi-Fi가 아직 연결되지 않았습니다.");
            }
            catch (Exception ex)
            {
                _context.BugReportService.RecordError("RestorePage.CheckWifi", ex, null);
            }
            finally
            {
                SyncButtonStates(false, _isNetworkActivated);
            }
        }

        private void OnCopyEmpIdClick(object sender, EventArgs e)
        {
            string empId = ResolveCurrentEmpId();
            if (String.IsNullOrEmpty(empId)) return;

            try
            {
                Clipboard.SetText(empId);
                _copyEmpIdButton.Text = "복사됨";
                _empCopyFlashTimer.Stop();
                _empCopyFlashTimer.Start();
                RaiseStatus("사번을 클립보드로 복사했습니다.");
            }
            catch
            {
            }
        }

        private async void OnApplyRestoreClick(object sender, EventArgs e)
        {
            if (_context == null || _isBusy) return;

            string targetName = AssetNameClassifier.NormalizeAssetId(_targetNameBox.Text);
            _targetNameBox.Text = targetName;
            string workgroup = String.IsNullOrWhiteSpace(_workgroupBox.Text) ? "WORKGROUP" : _workgroupBox.Text.Trim().ToUpperInvariant();
            _workgroupBox.Text = workgroup;
            string ip = _ipBox.Text.Trim();
            string gateway = _gatewayBox.Text.Trim();
            NetworkAdapterInfo adapter = GetSelectedAdapter();

            if (adapter == null)
            {
                MessageBox.Show(FindForm(), "적용할 대상 물리 어댑터를 선택해 주세요.", "입력 확인", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (String.IsNullOrWhiteSpace(targetName))
            {
                MessageBox.Show(FindForm(), "적용할 신규 관리번호(컴퓨터 이름)를 입력해 주세요.", "입력 확인", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!IpValidator.IsValidNonZeroIPv4(ip) || !IpValidator.IsValidNonZeroIPv4(gateway))
            {
                MessageBox.Show(FindForm(), "유효한 IPv4 주소와 게이트웨이를 입력해 주세요.", "입력 확인", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            SiteConfigSnapshot site = _context.SiteConfig ?? new SiteConfigSnapshot();
            bool isWifi = adapter.ConnectionType == AdapterConnectionType.Wifi;
            SiteFeatureFlags requiredFlags = isWifi ? (SiteFeatureFlags.Dns | SiteFeatureFlags.Wifi) : SiteFeatureFlags.Dns;
            string[] missingSite = site.GetMissingSettings(requiredFlags);
            if (missingSite.Length > 0)
            {
                MessageBox.Show(
                    FindForm(),
                    "현장 네트워크 설정이 누락되어 적용할 수 없습니다.\r\n누락 항목: " + String.Join(", ", missingSite),
                    "현장 설정 필요",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            string confirmText = String.Format(
                "다음 설정을 이 PC에 적용하시겠습니까?\r\n\r\n" +
                "- 대상 어댑터: {0}\r\n" +
                "- IPv4 / 서브넷: {1} / 255.255.255.0\r\n" +
                "- 게이트웨이: {2}\r\n" +
                "- DNS: {3}, {4}\r\n" +
                "- 컴퓨터 이름 / 작업그룹: {5} / {6}",
                AppSessionContext.FormatAdapterDisplay(adapter),
                ip,
                gateway,
                site.DnsPrimary,
                site.DnsSecondary,
                targetName,
                workgroup);

            if (MessageBox.Show(FindForm(), confirmText, "네트워크 복원 · 개통 적용 확인", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }

            try
            {
                SyncButtonStates(true, _isNetworkActivated);
                SyncContextTargets();
                RaiseStatus("IPv4·DNS 4중 적용 및 검증을 수행하고 있습니다...");

                Ipv4ApplyResult applyRes = await Task.Run(delegate
                {
                    return _context.Ipv4ActivationService.ApplyStaticIpv4(adapter, ip, gateway, site, isWifi);
                });

                _context.BugReportService.LogInfo("RestoreIpv4", String.Format("Status={0}, {1}", applyRes.Status, applyRes.DiagnosticSummary));

                if (applyRes.Status == Ipv4ApplyStatus.Duplicate)
                {
                    RaiseStatus("IP 충돌 감지: " + ip);
                    MessageBox.Show(
                        FindForm(),
                        "동일한 IP(" + ip + ")가 네트워크에서 이미 사용 중입니다. IP를 확인한 뒤 다시 시도해 주세요.",
                        "IP 충돌 감지",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                    return;
                }

                if (!applyRes.IsSucceeded)
                {
                    RaiseStatus("고정 IPv4 적용 실패: " + applyRes.DiagnosticSummary);
                    MessageBox.Show(
                        FindForm(),
                        "고정 IPv4 적용을 완료하지 못했습니다.\r\n" + applyRes.DiagnosticSummary,
                        "IPv4 적용 실패",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                    return;
                }

                // Parallel Activation Ping check (with Support Card retry loop on failure)
                bool pingPassed = await RunPingWithSupportDialogAsync(adapter, ip, gateway, targetName, site);
                if (pingPassed)
                {
                    SetActivationState(true);
                }

                // Apply ComputerName & Workgroup
                RaiseStatus("컴퓨터 이름 및 작업그룹을 예약 적용하고 있습니다...");
                IdentityApplyResult idRes = await Task.Run(delegate
                {
                    return _context.IdentityService.ApplyIdentity(targetName, workgroup);
                });

                if (!idRes.Succeeded)
                {
                    _context.BugReportService.LogWarning("IdentityApply", idRes.ErrorMessage);
                    MessageBox.Show(
                        FindForm(),
                        "네트워크는 적용되었으나 컴퓨터 이름 또는 작업그룹 변경에 실패했습니다.\r\n" + idRes.ErrorMessage,
                        "컴퓨터 이름 변경 확인",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }

                // Optional temp backup JSON cleanup
                if (!_isManualMode && !String.IsNullOrEmpty(_context.ActiveBackupFilePath) && File.Exists(_context.ActiveBackupFilePath))
                {
                    DialogResult delAns = MessageBox.Show(
                        FindForm(),
                        "적용한 임시 백업 파일을 정리(삭제)하시겠습니까?\r\n" + _context.ActiveBackupFilePath,
                        "임시 백업 정리",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question);
                    if (delAns == DialogResult.Yes && _context.FixedDiskValidator.IsFixedLocalPath(_context.ActiveBackupFilePath))
                    {
                        try
                        {
                            File.Delete(_context.ActiveBackupFilePath);
                            _context.ActiveBackupFilePath = String.Empty;
                        }
                        catch (Exception delEx)
                        {
                            _context.BugReportService.RecordError("RestorePage.CleanupBackup", delEx, null);
                        }
                    }
                }

                RaiseStatus(pingPassed
                    ? "복원 및 네트워크 개통 확인 완료 (넷클라 설치·자동입력 활성화됨)"
                    : "IPv4 및 이름 예약 적용 완료 (개통 확인 필요)");

                if (idRes.RebootRequired && _context.AllowSystemReboot)
                {
                    DialogResult rebootAns = MessageBox.Show(
                        FindForm(),
                        "컴퓨터 이름/작업그룹 변경을 완료하려면 재부팅이 필요합니다.\r\n지금 5초 후 재부팅하시겠습니까? (NetClient6 작업 후 재부팅하려면 '아니오'를 누르세요.)",
                        "재부팅 확인",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question);
                    if (rebootAns == DialogResult.Yes)
                    {
                        try
                        {
                            ProcessStartInfo psi = new ProcessStartInfo("shutdown.exe", "/r /t 5");
                            psi.CreateNoWindow = true;
                            psi.UseShellExecute = false;
                            using (Process p = Process.Start(psi))
                            {
                            }
                        }
                        catch (Exception rbEx)
                        {
                            _context.BugReportService.RecordError("RestorePage.Reboot", rbEx, null);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _context.BugReportService.RecordError("RestorePage.ApplyRestore", ex, null);
                RaiseStatus("복원 적용 중 오류가 발생했습니다. 로그를 확인해 주세요.");
                MessageBox.Show(FindForm(), "복원 적용 중 오류가 발생했습니다.\r\n" + ex.Message, "복원 오류", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                SyncButtonStates(false, _isNetworkActivated);
            }
        }

        private async Task<bool> RunPingWithSupportDialogAsync(
            NetworkAdapterInfo adapter,
            string ip,
            string gateway,
            string targetName,
            SiteConfigSnapshot site)
        {
            while (true)
            {
                RaiseStatus("게이트웨이·기본 DNS·백업서버 병렬 개통 점검을 실행하고 있습니다...");
                ActivationPingResult pingRes = await _context.Ipv4ActivationService.TestActivationPingAsync(gateway, site, 1200);
                if (pingRes.AllSucceeded)
                {
                    return true;
                }

                StringBuilder detail = new StringBuilder();
                if (pingRes.MissingSettings != null && pingRes.MissingSettings.Length > 0)
                {
                    detail.AppendLine("누락 설정: " + String.Join(", ", pingRes.MissingSettings));
                }

                for (int i = 0; i < pingRes.Probes.Count; i++)
                {
                    PingProbeResult pr = pingRes.Probes[i];
                    detail.AppendFormat(
                        "- {0} ({1}): {2} ({3}ms)\r\n",
                        pr.Label,
                        pr.Address,
                        pr.Succeeded ? "성공" : pr.StatusText,
                        pr.RoundtripMilliseconds);
                }

                string oldAssetId = _context.ActiveBackupDocument != null
                    ? AssetNameClassifier.GetPreferredOldAssetName(_context.ActiveBackupDocument.ComputerName, _context.ActiveBackupDocument.NetClientAssetId)
                    : _restoreBaseName;

                ActivationSupportCard card = Ipv4ActivationService.BuildSupportCard(adapter, ip, oldAssetId, targetName, site);
                using (SupportReportDialog dlg = new SupportReportDialog(card, detail.ToString().TrimEnd()))
                {
                    dlg.ShowDialog(FindForm());
                    if (!dlg.RetryPingRequested)
                    {
                        return false;
                    }
                }
            }
        }

        private async void OnNetClientSetupClick(object sender, EventArgs e)
        {
            if (_context == null || _isBusy || _isNetClientBusy || !_isNetworkActivated)
            {
                return;
            }

            CancellationTokenSource cts = new CancellationTokenSource();
            _netClientCts = cts;
            _isNetClientBusy = true;
            SyncButtonStates(_isBusy, _isNetworkActivated);

            try
            {
                RaiseStatus("NetClient6 상태 및 설치 파일을 확인하고 있습니다...");
                NetClient6WindowState windowState = await Task.Run(delegate
                {
                    return _context.NetClient6Service.GetWindowState();
                });

                bool skipInstall = windowState.IsRunning || !String.IsNullOrEmpty(windowState.InstalledExePath);
                string installerPath = String.Empty;
                if (!skipInstall)
                {
                    installerPath = await Task.Run(delegate
                    {
                        return _context.NetClient6Service.FindInstaller();
                    });

                    if (String.IsNullOrEmpty(installerPath))
                    {
                        using (OpenFileDialog dlg = new OpenFileDialog())
                        {
                            dlg.Title = "NetClient6 설치 파일 (n6iclient_*.exe) 선택";
                            dlg.Filter = "NetClient6 설치 파일|n6iclient_*.exe|실행 파일 (*.exe)|*.exe";
                            if (dlg.ShowDialog(FindForm()) == DialogResult.OK)
                            {
                                installerPath = dlg.FileName;
                            }
                        }
                    }

                    if (String.IsNullOrEmpty(installerPath))
                    {
                        RaiseStatus("NetClient6 설치 실행을 취소했습니다.");
                        return;
                    }
                }

                SyncContextTargets();
                Dictionary<int, string> fieldMap = _context.BuildNetClientFieldMap(_targetNameBox.Text);
                RaiseStatus(skipInstall
                    ? "NetClient6 창을 대기하며 쓰기 가능한 항목을 자동입력하고 있습니다..."
                    : "NetClient6 설치 및 자동입력을 진행하고 있습니다 (저장 버튼은 직접 클릭해 주세요)...");

                NetClient6WriteResult writeRes = await Task.Run(delegate
                {
                    return _context.NetClient6Service.InstallAndAutofill(
                        installerPath,
                        skipInstall,
                        fieldMap,
                        180,
                        delegate { return cts.IsCancellationRequested; });
                });

                _context.LastNetClientWriteResult = writeRes;
                _context.BugReportService.LogInfo(
                    "NetClient6",
                    String.Format("Status={0}, AutoFilled={1}, ManualRequired={2}", writeRes.Status, writeRes.AutoFilled.Count, writeRes.ManualRequired.Count));

                RaiseStatus(String.Format(
                    "NetClient6 자동입력 완료 {0}건 · 수동 확인 {1}건 (저장 버튼은 직접 클릭)",
                    writeRes.AutoFilled.Count,
                    writeRes.ManualRequired.Count));

                EventHandler handler = SidePanelRequested;
                if (handler != null)
                {
                    handler(this, EventArgs.Empty);
                }
            }
            catch (Exception ex)
            {
                _context.BugReportService.RecordError("RestorePage.NetClientSetup", ex, null);
                RaiseStatus("NetClient6 설치·자동입력 중 오류가 발생했습니다.");
                MessageBox.Show(FindForm(), "NetClient6 작업 중 오류가 발생했습니다.\r\n" + ex.Message, "NetClient6 오류", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                _isNetClientBusy = false;
                if (_netClientCts == cts)
                {
                    _netClientCts = null;
                }

                cts.Dispose();
                SyncButtonStates(_isBusy, _isNetworkActivated);
            }
        }

        private void OnCancelNetClientClick(object sender, EventArgs e)
        {
            if (_netClientCts != null && !_netClientCts.IsCancellationRequested)
            {
                _netClientCts.Cancel();
                RaiseStatus("NetClient6 창 대기를 취소하고 있습니다...");
            }
        }

        private NetworkAdapterInfo GetSelectedAdapter()
        {
            AdapterComboItem item = _adapterCombo.SelectedItem as AdapterComboItem;
            return item != null ? item.Adapter : null;
        }

        private NetworkAdapterInfo ResolveWifiAdapter()
        {
            NetworkAdapterInfo selected = GetSelectedAdapter();
            if (selected != null && selected.ConnectionType == AdapterConnectionType.Wifi)
            {
                return selected;
            }

            if (_context != null && _context.Inventory != null)
            {
                for (int i = 0; i < _context.Inventory.Devices.Count; i++)
                {
                    if (_context.Inventory.Devices[i].ConnectionType == AdapterConnectionType.Wifi)
                    {
                        return _context.Inventory.Devices[i];
                    }
                }
            }

            return null;
        }

        private bool HasWifiCapability()
        {
            return ResolveWifiAdapter() != null;
        }

        private string ResolveCurrentEmpId()
        {
            if (_context == null) return String.Empty;
            if (_context.ActiveBackupDocument != null && !String.IsNullOrWhiteSpace(_context.ActiveBackupDocument.NetClientEmpId))
            {
                return _context.ActiveBackupDocument.NetClientEmpId.Trim();
            }

            if (_context.NetClientInfo != null && !String.IsNullOrWhiteSpace(_context.NetClientInfo.NetClientEmpId))
            {
                return _context.NetClientInfo.NetClientEmpId.Trim();
            }

            return String.Empty;
        }

        private void SyncContextTargets()
        {
            if (_context == null) return;
            _context.TargetAssetName = AssetNameClassifier.NormalizeAssetId(_targetNameBox.Text);
            _context.TargetIpAddress = _ipBox.Text.Trim();
            _context.TargetGateway = _gatewayBox.Text.Trim();
        }

        private void SetActivationState(bool activated)
        {
            _isNetworkActivated = activated;
            if (_context != null)
            {
                _context.IsNetworkActivated = activated;
            }

            EventHandler<bool> handler = NetworkActivationChanged;
            if (handler != null)
            {
                handler(this, activated);
            }
        }

        private static Label CreateFieldLabel(string text)
        {
            Label lbl = new Label();
            lbl.Dock = DockStyle.Fill;
            lbl.TextAlign = ContentAlignment.MiddleLeft;
            lbl.Font = UiTheme.FontSmallBold;
            lbl.ForeColor = UiTheme.InkSecondary;
            lbl.Text = text;
            return lbl;
        }

        private static AsanButton CreateActionButton(string text, AsanButtonVariant variant, int width)
        {
            AsanButton btn = new AsanButton();
            btn.Text = text;
            btn.Variant = variant;
            btn.Width = width;
            return btn;
        }

        private void SetButtonState(AsanButton btn, bool enabled, string disabledReason, string enabledTip)
        {
            if (_toolTipRouter != null)
            {
                _toolTipRouter.SetButtonState(btn, enabled, disabledReason, enabledTip);
            }
            else
            {
                btn.DisabledReason = disabledReason ?? String.Empty;
                btn.EnabledTooltip = enabledTip ?? String.Empty;
                btn.Enabled = enabled;
            }
        }

        private void RaiseStatus(string msg)
        {
            EventHandler<string> handler = StatusMessageRequested;
            if (handler != null)
            {
                handler(this, msg);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _empCopyFlashTimer.Stop();
                _empCopyFlashTimer.Dispose();
                if (_netClientCts != null)
                {
                    _netClientCts.Cancel();
                    _netClientCts.Dispose();
                    _netClientCts = null;
                }
            }

            base.Dispose(disposing);
        }
    }
}
