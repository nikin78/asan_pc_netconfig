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
    public sealed class BackupPage : UserControl
    {
        private readonly AppSessionContext _context;
        private readonly DisabledToolTipRouter _toolTipRouter;
        private readonly Func<string, string> _customFolderPicker;

        private readonly BufferedDataGridView _summaryGrid;
        private readonly BufferedDataGridView _adapterGrid;
        private readonly LinkLabel _excludedLink;

        private readonly AsanButton _chipDesktop;
        private readonly AsanButton _chipDriveC;
        private readonly AsanButton _chipDriveD;
        private readonly AsanButton _chipCustom;
        private readonly PaddedTextBoxPanel _previewBox;
        private readonly AsanButton _openFolderButton;
        private readonly AsanButton _saveButton;

        private string _desktopDir;
        private string _driveCDir;
        private string _driveDDir;
        private string _customDir;
        private string _selectedPreset;
        private bool _isBusy;
        private bool _suppressAdapterSelectEvent;

        public event EventHandler<string> BackupSaved;
        public event EventHandler<string> StatusMessageRequested;

        public string SelectedSaveDirectory { get; private set; }
        public string PreviewFileName { get; private set; }

        public int AdapterCount
        {
            get { return _adapterGrid.Rows.Count; }
        }

        public string ExcludedSummaryText
        {
            get { return _excludedLink.Text; }
        }

        public AsanButton SaveButton
        {
            get { return _saveButton; }
        }

        public AsanButton DesktopChip
        {
            get { return _chipDesktop; }
        }

        public AsanButton DriveCChip
        {
            get { return _chipDriveC; }
        }

        public AsanButton DriveDChip
        {
            get { return _chipDriveD; }
        }

        public AsanButton CustomChip
        {
            get { return _chipCustom; }
        }

        public BackupPage(AppSessionContext context, DisabledToolTipRouter toolTipRouter)
            : this(context, toolTipRouter, null)
        {
        }

        public BackupPage(
            AppSessionContext context,
            DisabledToolTipRouter toolTipRouter,
            Func<string, string> customFolderPicker)
        {
            _context = context;
            _toolTipRouter = toolTipRouter;
            _customFolderPicker = customFolderPicker;
            _selectedPreset = "Desktop";
            _desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            if (String.IsNullOrWhiteSpace(_desktopDir))
            {
                _desktopDir = @"C:\";
            }

            _driveCDir = @"C:\";
            _driveDDir = @"D:\";
            _customDir = String.Empty;
            SelectedSaveDirectory = _desktopDir;
            PreviewFileName = String.Empty;

            BackColor = UiTheme.CanvasBg;
            Font = UiTheme.FontBody;
            Dock = DockStyle.Fill;

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.Padding = new Padding(12, 8, 12, 8);
            root.ColumnCount = 1;
            root.RowCount = 3;
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 126));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));

            // 1. Top split: Left PC+NetClient6 summary / Right physical adapters
            TableLayoutPanel topSplit = new TableLayoutPanel();
            topSplit.Dock = DockStyle.Fill;
            topSplit.ColumnCount = 2;
            topSplit.RowCount = 1;
            topSplit.Margin = new Padding(0, 0, 0, 8);
            topSplit.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 53f));
            topSplit.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 47f));

            // Left card
            AsanCardPanel leftCard = new AsanCardPanel();
            leftCard.Dock = DockStyle.Fill;
            leftCard.Margin = new Padding(0, 0, 6, 0);
            leftCard.Padding = new Padding(12, 8, 12, 10);

            TableLayoutPanel leftInner = new TableLayoutPanel();
            leftInner.Dock = DockStyle.Fill;
            leftInner.ColumnCount = 1;
            leftInner.RowCount = 2;
            leftInner.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            leftInner.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            Label leftTitle = new Label();
            leftTitle.Dock = DockStyle.Fill;
            leftTitle.Font = UiTheme.FontBodyBold;
            leftTitle.ForeColor = UiTheme.AsanDeep;
            leftTitle.TextAlign = ContentAlignment.MiddleLeft;
            leftTitle.Text = "현재 PC · NetClient6 상태 요약";

            _summaryGrid = new BufferedDataGridView();
            _summaryGrid.Dock = DockStyle.Fill;
            _summaryGrid.Columns.Add("Key", "항목");
            _summaryGrid.Columns.Add("Val", "현재 값");
            _summaryGrid.Columns[0].FillWeight = 38;
            _summaryGrid.Columns[1].FillWeight = 62;

            leftInner.Controls.Add(leftTitle, 0, 0);
            leftInner.Controls.Add(_summaryGrid, 0, 1);
            leftCard.Controls.Add(leftInner);

            // Right card: physical adapters + collapsed excluded summary
            AsanCardPanel rightCard = new AsanCardPanel();
            rightCard.Dock = DockStyle.Fill;
            rightCard.Margin = new Padding(6, 0, 0, 0);
            rightCard.Padding = new Padding(12, 8, 12, 8);

            TableLayoutPanel rightInner = new TableLayoutPanel();
            rightInner.Dock = DockStyle.Fill;
            rightInner.ColumnCount = 1;
            rightInner.RowCount = 3;
            rightInner.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            rightInner.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            rightInner.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));

            Label rightTitle = new Label();
            rightTitle.Dock = DockStyle.Fill;
            rightTitle.Font = UiTheme.FontBodyBold;
            rightTitle.ForeColor = UiTheme.AsanDeep;
            rightTitle.TextAlign = ContentAlignment.MiddleLeft;
            rightTitle.Text = "백업 대상 물리 어댑터 선택";

            _adapterGrid = new BufferedDataGridView();
            _adapterGrid.Dock = DockStyle.Fill;
            _adapterGrid.Columns.Add("Adapter", "유형 · 이름 · 하드웨어 모델명 · 상태");
            _adapterGrid.SelectionChanged += OnAdapterSelectionChanged;

            _excludedLink = new LinkLabel();
            _excludedLink.Dock = DockStyle.Fill;
            _excludedLink.TextAlign = ContentAlignment.MiddleLeft;
            _excludedLink.Font = UiTheme.FontSmall;
            _excludedLink.LinkColor = UiTheme.InkMuted;
            _excludedLink.ActiveLinkColor = UiTheme.AsanGreen;
            _excludedLink.LinkBehavior = LinkBehavior.HoverUnderline;
            _excludedLink.Text = "제외된 블루투스·가상 어댑터 없음";
            _excludedLink.LinkClicked += OnExcludedLinkClicked;

            rightInner.Controls.Add(rightTitle, 0, 0);
            rightInner.Controls.Add(_adapterGrid, 0, 1);
            rightInner.Controls.Add(_excludedLink, 0, 2);
            rightCard.Controls.Add(rightInner);

            topSplit.Controls.Add(leftCard, 0, 0);
            topSplit.Controls.Add(rightCard, 1, 0);

            // 2. Quick save location toggle chips + preview + open folder
            AsanCardPanel saveCard = new AsanCardPanel();
            saveCard.Dock = DockStyle.Fill;
            saveCard.Margin = new Padding(0, 0, 0, 6);
            saveCard.Padding = new Padding(12, 8, 12, 8);

            TableLayoutPanel saveInner = new TableLayoutPanel();
            saveInner.Dock = DockStyle.Fill;
            saveInner.ColumnCount = 1;
            saveInner.RowCount = 3;
            saveInner.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
            saveInner.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            saveInner.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            Label saveTitle = new Label();
            saveTitle.Dock = DockStyle.Fill;
            saveTitle.Font = UiTheme.FontBodyBold;
            saveTitle.ForeColor = UiTheme.AsanDeep;
            saveTitle.TextAlign = ContentAlignment.MiddleLeft;
            saveTitle.Text = "로컬 백업 저장 위치 (USB·공유폴더 쓰기 금지)";

            FlowLayoutPanel chipBar = new FlowLayoutPanel();
            chipBar.Dock = DockStyle.Fill;
            chipBar.FlowDirection = FlowDirection.LeftToRight;
            chipBar.WrapContents = false;
            chipBar.Padding = new Padding(0, 2, 0, 2);

            _chipDesktop = CreateLocationChip("바탕화면", 98, true);
            _chipDriveC = CreateLocationChip(@"C:\", 74, false);
            _chipDriveD = CreateLocationChip(@"D:\", 74, false);
            _chipCustom = CreateLocationChip("직접 선택...", 108, false);

            _chipDesktop.Click += delegate { SelectSavePreset("Desktop"); };
            _chipDriveC.Click += delegate { SelectSavePreset("DriveC"); };
            _chipDriveD.Click += delegate { SelectSavePreset("DriveD"); };
            _chipCustom.Click += delegate { PickCustomFolder(); };

            chipBar.Controls.Add(_chipDesktop);
            chipBar.Controls.Add(_chipDriveC);
            chipBar.Controls.Add(_chipDriveD);
            chipBar.Controls.Add(_chipCustom);

            TableLayoutPanel previewRow = new TableLayoutPanel();
            previewRow.Dock = DockStyle.Fill;
            previewRow.Margin = new Padding(0);
            previewRow.ColumnCount = 3;
            previewRow.RowCount = 1;
            previewRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            previewRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 118));
            previewRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            previewRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96));

            Label previewLbl = new Label();
            previewLbl.Dock = DockStyle.Fill;
            previewLbl.TextAlign = ContentAlignment.MiddleLeft;
            previewLbl.Font = UiTheme.FontSmallBold;
            previewLbl.ForeColor = UiTheme.InkSecondary;
            previewLbl.Text = "생성 예정 파일명";

            _previewBox = new PaddedTextBoxPanel(false);
            _previewBox.Dock = DockStyle.Fill;
            _previewBox.Margin = new Padding(0, 2, 8, 2);
            _previewBox.ReadOnly = true;
            _previewBox.InnerTextBox.Font = UiTheme.FontSmall;

            _openFolderButton = new AsanButton();
            _openFolderButton.Text = "폴더 열기";
            _openFolderButton.Dock = DockStyle.Fill;
            _openFolderButton.Margin = new Padding(0, 1, 0, 1);
            _openFolderButton.Variant = AsanButtonVariant.Secondary;
            _openFolderButton.EnabledTooltip = "선택한 로컬 저장 폴더를 탐색기에서 엽니다.";
            _openFolderButton.Click += OnOpenFolderClick;

            previewRow.Controls.Add(previewLbl, 0, 0);
            previewRow.Controls.Add(_previewBox, 1, 0);
            previewRow.Controls.Add(_openFolderButton, 2, 0);

            saveInner.Controls.Add(saveTitle, 0, 0);
            saveInner.Controls.Add(chipBar, 0, 1);
            saveInner.Controls.Add(previewRow, 0, 2);
            saveCard.Controls.Add(saveInner);

            // 3. Action footer
            FlowLayoutPanel actionFooter = new FlowLayoutPanel();
            actionFooter.Dock = DockStyle.Fill;
            actionFooter.Margin = new Padding(0);
            actionFooter.FlowDirection = FlowDirection.RightToLeft;
            actionFooter.WrapContents = false;
            actionFooter.Padding = new Padding(0, 4, 0, 0);

            _saveButton = new AsanButton();
            _saveButton.Text = "현재 PC 네트워크 백업 저장";
            _saveButton.Width = 228;
            _saveButton.Height = 38;
            _saveButton.Variant = AsanButtonVariant.Primary;
            _saveButton.EnabledTooltip = "선택한 어댑터와 NetClient6 정보를 로컬 JSON으로 저장합니다.";
            _saveButton.Click += OnSaveBackupClick;

            actionFooter.Controls.Add(_saveButton);

            root.Controls.Add(topSplit, 0, 0);
            root.Controls.Add(saveCard, 0, 1);
            root.Controls.Add(actionFooter, 0, 2);
            Controls.Add(root);

            RefreshSaveLocationAvailability();
        }

        public void SetPresetDirectoriesForTest(string desktopDir, string driveCDir, string driveDDir)
        {
            if (!String.IsNullOrWhiteSpace(desktopDir)) _desktopDir = desktopDir;
            if (!String.IsNullOrWhiteSpace(driveCDir)) _driveCDir = driveCDir;
            _driveDDir = driveDDir ?? String.Empty;
            RefreshSaveLocationAvailability();
            SelectSavePreset(_selectedPreset);
        }

        public bool SelectSavePreset(string preset)
        {
            if (String.Equals(preset, "DriveC", StringComparison.OrdinalIgnoreCase))
            {
                if (!IsSelectableFixedDirectory(_driveCDir))
                {
                    return false;
                }

                _selectedPreset = "DriveC";
                SelectedSaveDirectory = _driveCDir;
            }
            else if (String.Equals(preset, "DriveD", StringComparison.OrdinalIgnoreCase))
            {
                if (!IsSelectableFixedDirectory(_driveDDir))
                {
                    return false;
                }

                _selectedPreset = "DriveD";
                SelectedSaveDirectory = _driveDDir;
            }
            else if (String.Equals(preset, "Custom", StringComparison.OrdinalIgnoreCase) && !String.IsNullOrWhiteSpace(_customDir))
            {
                _selectedPreset = "Custom";
                SelectedSaveDirectory = _customDir;
            }
            else
            {
                _selectedPreset = "Desktop";
                SelectedSaveDirectory = _desktopDir;
            }

            UpdateChipSelectionVisuals();
            UpdatePreviewFileName();
            return true;
        }

        public void RefreshFromContext()
        {
            RefreshSaveLocationAvailability();
            PopulateAdapters();
            PopulateSummaryGrid();
            UpdatePreviewFileName();
            SyncButtonStates(_isBusy);
        }

        public void SyncButtonStates(bool isBusy)
        {
            _isBusy = isBusy;
            string busyMsg = "현재 작업이 진행 중입니다. 완료 후 다시 시도해 주세요.";

            SetButtonState(_chipDesktop, !isBusy, busyMsg, "바탕화면에 백업 파일을 저장합니다.");
            bool cReady = IsSelectableFixedDirectory(_driveCDir);
            SetButtonState(
                _chipDriveC,
                !isBusy && cReady,
                isBusy ? busyMsg : @"C:\ 고정 로컬 드라이브를 사용할 수 없습니다.",
                @"C:\ 루트에 백업 파일을 저장합니다.");

            bool dReady = IsSelectableFixedDirectory(_driveDDir);
            SetButtonState(
                _chipDriveD,
                !isBusy && dReady,
                isBusy ? busyMsg : @"D:\ 고정 로컬 드라이브가 없거나 이동식 매체입니다.",
                @"D:\ 루트에 백업 파일을 저장합니다.");

            SetButtonState(_chipCustom, !isBusy, busyMsg, "로컬 고정 디스크의 다른 폴더를 선택합니다.");
            SetButtonState(_openFolderButton, !isBusy && Directory.Exists(SelectedSaveDirectory), isBusy ? busyMsg : "선택한 저장 폴더를 찾을 수 없습니다.", "선택한 저장 폴더를 탐색기에서 엽니다.");

            bool hasSnapshot = _context != null && _context.CurrentSnapshot != null;
            SetButtonState(_saveButton, !isBusy && hasSnapshot, isBusy ? busyMsg : "PC 네트워크 정보를 먼저 불러와 주세요.", "현재 PC와 NetClient6 설정을 JSON 파일로 백업합니다.");
        }

        private void PopulateAdapters()
        {
            _suppressAdapterSelectEvent = true;
            try
            {
                _adapterGrid.Rows.Clear();
                AdapterInventorySnapshot inv = _context != null ? _context.Inventory : null;
                if (inv != null && inv.Devices.Count > 0)
                {
                    int selectedRow = 0;
                    for (int i = 0; i < inv.Devices.Count; i++)
                    {
                        NetworkAdapterInfo dev = inv.Devices[i];
                        int idx = _adapterGrid.Rows.Add(AppSessionContext.FormatAdapterDisplay(dev));
                        _adapterGrid.Rows[idx].Tag = dev;
                        _adapterGrid.Rows[idx].Cells[0].ToolTipText = String.Format(
                            "{0} | MAC: {1} | 속도: {2}",
                            dev.InterfaceDescription,
                            dev.MacAddress,
                            String.IsNullOrEmpty(dev.LinkSpeedText) ? "-" : dev.LinkSpeedText);

                        if (_context.SelectedBackupAdapter != null &&
                            String.Equals(dev.InterfaceGuid, _context.SelectedBackupAdapter.InterfaceGuid, StringComparison.OrdinalIgnoreCase) &&
                            dev.InterfaceIndex == _context.SelectedBackupAdapter.InterfaceIndex)
                        {
                            selectedRow = idx;
                        }
                    }

                    if (_adapterGrid.Rows.Count > 0)
                    {
                        _adapterGrid.ClearSelection();
                        _adapterGrid.Rows[selectedRow].Selected = true;
                        _context.SelectedBackupAdapter = _adapterGrid.Rows[selectedRow].Tag as NetworkAdapterInfo;
                    }
                }
                else
                {
                    _adapterGrid.Rows.Add("감지된 물리 유선/무선 어댑터가 없습니다");
                }

                ExcludedAdapterSummary excluded = inv != null ? inv.Excluded : null;
                _excludedLink.Text = AppSessionContext.FormatExcludedSummary(excluded);
                if (_toolTipRouter != null)
                {
                    _toolTipRouter.SetControlTip(_excludedLink, AppSessionContext.FormatExcludedDetail(excluded));
                }
            }
            finally
            {
                _suppressAdapterSelectEvent = false;
            }
        }

        private void PopulateSummaryGrid()
        {
            _summaryGrid.Rows.Clear();
            if (_context == null) return;

            SystemNetworkSnapshot snap = _context.CurrentSnapshot ?? new SystemNetworkSnapshot();
            NetClient6Info nc = _context.NetClientInfo ?? new NetClient6Info();
            string preferredId = AssetNameClassifier.GetPreferredOldAssetName(snap.ComputerName, nc.NetClientAssetId);
            AssetNameAnalysis analysis = AssetNameClassifier.Analyze(preferredId, false);
            AssetLookupResult lookup = _context.AssetDbService != null
                ? _context.AssetDbService.FindAsset(preferredId, snap.IpAddress)
                : new AssetLookupResult();

            _summaryGrid.Rows.Add("컴퓨터 이름", String.IsNullOrEmpty(snap.ComputerName) ? Environment.MachineName : snap.ComputerName);
            _summaryGrid.Rows.Add("자산 분류", AppSessionContext.FormatAssetCategoryText(analysis));
            _summaryGrid.Rows.Add("작업그룹", snap.Workgroup);
            _summaryGrid.Rows.Add("IPv4 / 서브넷", String.Format("{0} / {1}", snap.IpAddress, snap.SubnetMask));
            _summaryGrid.Rows.Add("게이트웨이", snap.Gateway);
            _summaryGrid.Rows.Add("DNS 서버", String.IsNullOrEmpty(snap.DnsPrimary) ? "미설정" : String.Format("{0}, {1}", snap.DnsPrimary, snap.DnsSecondary));

            if (nc.ProcessRunning)
            {
                _summaryGrid.Rows.Add("NetClient6 (1070/1050)", String.Format("{0} / {1}", nc.NetClientAssetId, nc.NetClientEmpId));
                _summaryGrid.Rows.Add("사용자 · 부서", String.Format("{0} · {1}", nc.NetClientUserName, !String.IsNullOrEmpty(nc.NetClientDept) ? nc.NetClientDept : nc.NetClientUserDept));
                _summaryGrid.Rows.Add("설치장소 · 세부", String.Format("{0} · {1}", nc.NetClientLocation, nc.NetClientDetailLoc));
            }
            else
            {
                _summaryGrid.Rows.Add("NetClient6 읽기", "미실행 (실행 중일 때 자동 읽기)");
            }

            if (lookup.Found && lookup.Record != null)
            {
                string nextId = String.IsNullOrEmpty(lookup.Record.NewID) ? "폐기/유지" : lookup.Record.NewID;
                _summaryGrid.Rows.Add("자산 DB 매칭", String.Format("{0} → {1} ({2})", lookup.Record.OldID, nextId, lookup.Record.WorkType));
            }
            else if (lookup.HasMultipleIpCandidates)
            {
                _summaryGrid.Rows.Add("자산 DB 매칭", String.Format("동일 IP 후보 {0}건 (복원 페이지에서 선택)", lookup.Candidates.Length));
            }
            else
            {
                _summaryGrid.Rows.Add("자산 DB 매칭", "일치 항목 없음");
            }
        }

        private void OnAdapterSelectionChanged(object sender, EventArgs e)
        {
            if (_suppressAdapterSelectEvent || _context == null || _adapterGrid.SelectedRows.Count == 0)
            {
                return;
            }

            NetworkAdapterInfo selected = _adapterGrid.SelectedRows[0].Tag as NetworkAdapterInfo;
            if (selected == null)
            {
                return;
            }

            _context.SelectedBackupAdapter = selected;
            _context.CurrentSnapshot = _context.NetworkService.BuildSystemNetworkSnapshot(
                _context.Inventory,
                selected,
                _context.Identity,
                _context.SiteConfig,
                _context.WifiStatus,
                false);

            PopulateSummaryGrid();
            UpdatePreviewFileName();
        }

        private void OnExcludedLinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            ExcludedAdapterSummary excluded = _context != null && _context.Inventory != null
                ? _context.Inventory.Excluded
                : null;
            MessageBox.Show(
                FindForm(),
                AppSessionContext.FormatExcludedDetail(excluded),
                "제외된 비물리·가상 어댑터 목록",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }

        private void PickCustomFolder()
        {
            string picked = null;
            if (_customFolderPicker != null)
            {
                picked = _customFolderPicker(SelectedSaveDirectory);
            }
            else
            {
                using (FolderBrowserDialog dlg = new FolderBrowserDialog())
                {
                    dlg.Description = "네트워크 백업을 저장할 고정 로컬 폴더를 선택해 주세요.";
                    dlg.SelectedPath = SelectedSaveDirectory;
                    if (dlg.ShowDialog(FindForm()) == DialogResult.OK)
                    {
                        picked = dlg.SelectedPath;
                    }
                }
            }

            if (String.IsNullOrWhiteSpace(picked))
            {
                return;
            }

            if (!IsSelectableFixedDirectory(picked))
            {
                MessageBox.Show(
                    FindForm(),
                    "USB 이동식 드라이브나 네트워크 공유 폴더에는 저장할 수 없습니다. 로컬 고정 디스크 폴더를 선택해 주세요.",
                    "저장 경로 제한",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            _customDir = Path.GetFullPath(picked);
            _selectedPreset = "Custom";
            SelectedSaveDirectory = _customDir;
            UpdateChipSelectionVisuals();
            UpdatePreviewFileName();
        }

        private void OnOpenFolderClick(object sender, EventArgs e)
        {
            if (String.IsNullOrWhiteSpace(SelectedSaveDirectory) || !Directory.Exists(SelectedSaveDirectory))
            {
                return;
            }

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("explorer.exe", "\"" + SelectedSaveDirectory + "\"");
                psi.UseShellExecute = true;
                using (Process p = Process.Start(psi))
                {
                }
            }
            catch (Exception ex)
            {
                if (_context != null && _context.BugReportService != null)
                {
                    _context.BugReportService.RecordError("BackupPage.OpenFolder", ex, null);
                }
            }
        }

        private async void OnSaveBackupClick(object sender, EventArgs e)
        {
            if (_context == null || _isBusy)
            {
                return;
            }

            try
            {
                SyncButtonStates(true);
                RaiseStatus("네트워크 및 NetClient6 백업 JSON을 저장하고 있습니다...");

                SystemNetworkSnapshot snap = _context.CurrentSnapshot;
                AdapterInventorySnapshot inv = _context.Inventory;
                NetClient6Info nc = _context.NetClientInfo;
                string dir = SelectedSaveDirectory;

                string savedPath = await Task.Run(delegate
                {
                    return _context.NetworkService.SaveBackupJson(snap, inv, nc, dir, null);
                });

                _context.BugReportService.LogInfo("Backup", "백업 저장 완료: " + Path.GetFileName(savedPath));
                RaiseStatus("백업 저장 완료: " + Path.GetFileName(savedPath));

                EventHandler<string> handler = BackupSaved;
                if (handler != null)
                {
                    handler(this, savedPath);
                }

                MessageBox.Show(
                    FindForm(),
                    "백업 파일을 저장했습니다.\r\n" + savedPath,
                    "백업 완료",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                _context.BugReportService.RecordError("BackupPage.SaveBackup", ex, null);
                RaiseStatus("백업 저장 중 오류가 발생했습니다. 로그를 확인해 주세요.");
                MessageBox.Show(
                    FindForm(),
                    "백업 저장에 실패했습니다.\r\n" + ex.Message,
                    "백업 오류",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
            finally
            {
                SyncButtonStates(false);
            }
        }

        private void RefreshSaveLocationAvailability()
        {
            if (!IsSelectableFixedDirectory(_driveDDir) && String.Equals(_selectedPreset, "DriveD", StringComparison.Ordinal))
            {
                _selectedPreset = "Desktop";
                SelectedSaveDirectory = _desktopDir;
            }

            UpdateChipSelectionVisuals();
        }

        private void UpdateChipSelectionVisuals()
        {
            _chipDesktop.IsSelected = String.Equals(_selectedPreset, "Desktop", StringComparison.Ordinal);
            _chipDriveC.IsSelected = String.Equals(_selectedPreset, "DriveC", StringComparison.Ordinal);
            _chipDriveD.IsSelected = String.Equals(_selectedPreset, "DriveD", StringComparison.Ordinal);
            _chipCustom.IsSelected = String.Equals(_selectedPreset, "Custom", StringComparison.Ordinal);

            if (_chipCustom.IsSelected && !String.IsNullOrWhiteSpace(_customDir))
            {
                _chipCustom.Text = "직접: " + Path.GetFileName(_customDir.TrimEnd('\\'));
                if (String.IsNullOrWhiteSpace(_chipCustom.Text.Replace("직접: ", String.Empty)))
                {
                    _chipCustom.Text = "직접: " + _customDir;
                }
            }
            else
            {
                _chipCustom.Text = "직접 선택...";
            }
        }

        private void UpdatePreviewFileName()
        {
            SystemNetworkSnapshot snap = _context != null ? _context.CurrentSnapshot : null;
            NetClient6Info nc = _context != null ? _context.NetClientInfo : null;
            string preferredId = snap != null
                ? AssetNameClassifier.GetPreferredOldAssetName(snap.ComputerName, nc != null ? nc.NetClientAssetId : String.Empty)
                : Environment.MachineName;

            string ip = snap != null ? snap.IpAddress : "0.0.0.0";
            PreviewFileName = NetworkService.BuildBackupFileName(preferredId, ip, DateTime.Now);
            _previewBox.Text = Path.Combine(SelectedSaveDirectory ?? String.Empty, PreviewFileName);
            if (_toolTipRouter != null)
            {
                _toolTipRouter.SetControlTip(_previewBox.InnerTextBox, _previewBox.Text);
            }
        }

        private bool IsSelectableFixedDirectory(string path)
        {
            if (String.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            try
            {
                if (!Directory.Exists(path))
                {
                    return false;
                }

                return _context == null || _context.FixedDiskValidator == null || _context.FixedDiskValidator.IsFixedLocalPath(path);
            }
            catch
            {
                return false;
            }
        }

        private static AsanButton CreateLocationChip(string text, int width, bool selected)
        {
            AsanButton btn = new AsanButton();
            btn.Text = text;
            btn.Width = width;
            btn.Height = 30;
            btn.Margin = new Padding(0, 0, 8, 0);
            btn.Variant = AsanButtonVariant.ToggleChip;
            btn.IsSelected = selected;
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
    }
}
