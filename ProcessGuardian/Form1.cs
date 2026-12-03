using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.ComponentModel;
using Microsoft.Win32.SafeHandles;

namespace ProcessGuardian
{
    public partial class Form1 : Form
    {
        private static readonly Color ColorBackground = Color.FromArgb(18, 18, 20);
        private static readonly Color ColorCard = Color.FromArgb(30, 30, 35);
        private static readonly Color ColorAccent = Color.FromArgb(37, 99, 235);
        private static readonly Color ColorText = Color.FromArgb(248, 250, 252);
        private static readonly Color ColorStatusRunning = Color.FromArgb(34, 197, 94);
        private static readonly Color ColorStatusStopped = Color.FromArgb(239, 68, 68);
        private static readonly Color ColorStatusWarning = Color.FromArgb(245, 158, 11);

        private List<ProcessSlot> slots = new List<ProcessSlot>();
        private FlowLayoutPanel flowSlots;
        private Button btnAddSlot;
        private Label lblLang;
        private Label lblInterval;
        private ToolTip toolTip;
        private ToolStripMenuItem trayOpenItem;
        private ToolStripMenuItem trayExitItem;
        private NotifyIcon trayIcon;
        private ContextMenuStrip trayMenu;
        private CancellationTokenSource? cts;
        private RichTextBox logBox;
        private bool isAdmin = false;
        private int currentLangIndex = 0;

        private int monitoringInterval = 3000;
        private int memoryThresholdMB = 2048;
        private string logFilePath = "";
        private string webhookUrl = "";
        private bool useWindowsEventLog = false;
        private bool useHangDetection = false;
        private int hangTimeoutSec = 30;
        private int startupDelaySec = 0;
        private Dictionary<string, DateTime> lastResponseTime = new Dictionary<string, DateTime>();

        private NumericUpDown numInterval;
        private NumericUpDown numMem;
        private NumericUpDown numDelay;
        private NumericUpDown numHang;
        private CheckBox chkEventLog;
        private CheckBox chkHang;
        private TextBox txtWebhook;
        // 생성 중(슬롯을 읽기 전)에는 저장하지 않는다 — 빈 슬롯 목록으로 저장된 경로를 덮어쓰지 않도록.
        private bool isApplyingSettings = true;
        private string? settingsLoadError;
        private readonly int uiThreadId = Environment.CurrentManagedThreadId;

        public Form1()
        {
            InitializeComponent();
            CheckAdminStatus();
            DetectSystemLanguage();
            // 설정값을 먼저 읽어야 설정 컨트롤이 저장된 값으로 만들어진다(이전에는 기본값이 표시됨).
            LoadScalarSettings();
            InitializeModernUI();
            if (settingsLoadError != null) Log($"Failed to load settings: {settingsLoadError}", ColorStatusStopped);
            LoadSlots();
            isApplyingSettings = false;
            StartMonitoring();
            UpdateUITexts();
            Log(isAdmin ? "System started with Administrator privileges." : "System started with User privileges. (Some monitoring might be limited)",
                isAdmin ? ColorStatusRunning : ColorStatusWarning);
        }

        private void CheckAdminStatus()
        {
            try {
                using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                {
                    WindowsPrincipal principal = new WindowsPrincipal(identity);
                    isAdmin = principal.IsInRole(WindowsBuiltInRole.Administrator);
                }
            } catch { isAdmin = false; }
        }

        private void DetectSystemLanguage()
        {
            string lang = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.ToLower();
            if (lang == "ko") currentLangIndex = 1;
            else if (lang == "ja") currentLangIndex = 2;
            else if (lang == "zh") currentLangIndex = 3;
            else currentLangIndex = 0;
        }

        private void InitializeModernUI()
        {
            this.BackColor = ColorBackground;
            this.ForeColor = ColorText;
            this.Font = new Font("Segoe UI", 9F, FontStyle.Regular);
            this.FormBorderStyle = FormBorderStyle.FixedSingle;
            this.MaximizeBox = false;

            toolTip = new ToolTip { AutoPopDelay = 6000, InitialDelay = 300 };

            // ── 헤더 ──────────────────────────────────────────────
            PictureBox logo = new PictureBox
            {
                Image = SystemIcons.Shield.ToBitmap(),
                Location = new Point(20, 16),
                Size = new Size(34, 34),
                SizeMode = PictureBoxSizeMode.StretchImage
            };
            this.Controls.Add(logo);

            Label headerTitle = new Label
            {
                Text = "Process Guardian Pro",
                Font = new Font("Segoe UI", 20F, FontStyle.Bold),
                Location = new Point(63, 8),
                AutoSize = true,
                ForeColor = ColorText
            };
            this.Controls.Add(headerTitle);

            Label lblAdminStatus = new Label
            {
                Text = isAdmin ? "✓ 관리자 모드" : "⚠  관리자 권한 없음 — 일부 기능 제한됨",
                ForeColor = isAdmin ? ColorStatusRunning : ColorStatusWarning,
                Font = new Font("Segoe UI", 8F),
                Location = new Point(65, 46),
                AutoSize = true
            };
            this.Controls.Add(lblAdminStatus);

            btnAddSlot = new Button
            {
                Text = "+ 신규 슬롯",
                Location = new Point(492, 16),
                Size = new Size(116, 38),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(50, 50, 58),
                ForeColor = ColorAccent,
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnAddSlot.FlatAppearance.BorderSize = 1;
            btnAddSlot.FlatAppearance.BorderColor = ColorAccent;
            btnAddSlot.Click += (s, e) => AddNewSlot();
            this.Controls.Add(btnAddSlot);

            // ── 슬롯 영역 ─────────────────────────────────────────
            flowSlots = new FlowLayoutPanel
            {
                Location = new Point(20, 72),
                Size = new Size(572, 520),
                AutoScroll = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                BackColor = Color.Transparent
            };
            this.Controls.Add(flowSlots);

            // ── 설정 패널 ─────────────────────────────────────────
            Panel settingsPanel = new Panel
            {
                Location = new Point(20, 602),
                Size = new Size(572, 190),
                BackColor = ColorCard
            };
            settingsPanel.Paint += (s, e) =>
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using var rp = GetRoundedRectanglePath(settingsPanel.ClientRectangle, 12);
                settingsPanel.Region = new Region(rp);
                using var pen = new Pen(Color.FromArgb(50, 50, 62), 1);
                e.Graphics.DrawPath(pen, rp);
            };
            this.Controls.Add(settingsPanel);

            Color secC = Color.FromArgb(72, 72, 92);
            Color lblC = Color.FromArgb(128, 128, 148);
            Color dimC = Color.FromArgb(88, 88, 108);
            Font secF = new Font("Segoe UI", 7.5F, FontStyle.Bold);
            Font lf = new Font("Segoe UI", 8F);
            Font uf = new Font("Segoe UI", 7.5F);

            // ── 기본 설정 ──────────────────────────────────────────
            AddSectionHeader(settingsPanel, "기본 설정", 12, 10, secC, secF);

            lblLang = new Label { Location = new Point(12, 31), AutoSize = true, ForeColor = lblC, Font = lf };
            ComboBox comboLang = new ComboBox
            {
                Location = new Point(55, 28),
                Width = 90,
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = Color.FromArgb(22, 22, 28),
                ForeColor = ColorText,
                FlatStyle = FlatStyle.Flat,
                Font = lf
            };
            comboLang.Items.AddRange(new string[] { "English", "한국어", "日本語", "简体中文" });
            comboLang.SelectedIndex = currentLangIndex;
            comboLang.SelectedIndexChanged += (s, e) => ChangeLanguage(comboLang.SelectedIndex);
            settingsPanel.Controls.Add(lblLang);
            settingsPanel.Controls.Add(comboLang);

            lblInterval = new Label { Location = new Point(158, 31), AutoSize = true, ForeColor = lblC, Font = lf };
            numInterval = new NumericUpDown
            {
                Location = new Point(228, 28),
                Width = 46,
                Minimum = SettingsLimits.MinIntervalSec, Maximum = SettingsLimits.MaxIntervalSec,
                Value = SettingsLimits.ClampIntervalSec(monitoringInterval / 1000),
                BackColor = Color.FromArgb(22, 22, 28),
                ForeColor = ColorText,
                BorderStyle = BorderStyle.FixedSingle,
                Font = lf
            };
            numInterval.ValueChanged += (s, e) => { monitoringInterval = (int)numInterval.Value * 1000; SaveSettingsFromUI(); };
            Label lblIntervalUnit = new Label { Text = "초", Location = new Point(276, 31), AutoSize = true, ForeColor = lblC, Font = uf };
            settingsPanel.Controls.AddRange(new Control[] { lblInterval, numInterval, lblIntervalUnit });

            Label lblMem = new Label { Text = "메모리 경고 임계값:", Location = new Point(296, 31), AutoSize = true, ForeColor = lblC, Font = lf };
            numMem = new NumericUpDown
            {
                Location = new Point(416, 28),
                Width = 56,
                Minimum = SettingsLimits.MinMemoryMB, Maximum = SettingsLimits.MaxMemoryMB,
                Value = SettingsLimits.ClampMemoryMB(memoryThresholdMB),
                BackColor = Color.FromArgb(22, 22, 28),
                ForeColor = ColorText,
                BorderStyle = BorderStyle.FixedSingle,
                Font = lf
            };
            numMem.ValueChanged += (s, e) => { memoryThresholdMB = (int)numMem.Value; SaveSettingsFromUI(); };
            Label lblMemUnit = new Label { Text = "MB", Location = new Point(475, 31), AutoSize = true, ForeColor = lblC, Font = uf };
            settingsPanel.Controls.AddRange(new Control[] { lblMem, numMem, lblMemUnit });

            // ── 실행 옵션 ──────────────────────────────────────────
            AddSectionHeader(settingsPanel, "실행 옵션", 12, 55, secC, secF);

            CheckBox chkAutoStart = new CheckBox
            {
                Text = "Windows 시작 시 자동 실행",
                Location = new Point(12, 73),
                AutoSize = true,
                ForeColor = lblC,
                Font = lf
            };
            chkAutoStart.Checked = IsAutoStartEnabled();
            chkAutoStart.CheckedChanged += (s, e) => SetAutoStart(chkAutoStart.Checked);
            settingsPanel.Controls.Add(chkAutoStart);

            Label lblDelay = new Label { Text = "시작 지연:", Location = new Point(215, 74), AutoSize = true, ForeColor = lblC, Font = lf };
            numDelay = new NumericUpDown
            {
                Location = new Point(272, 71),
                Width = 46,
                Minimum = SettingsLimits.MinStartupDelaySec, Maximum = SettingsLimits.MaxStartupDelaySec,
                Value = SettingsLimits.ClampStartupDelaySec(startupDelaySec),
                BackColor = Color.FromArgb(22, 22, 28),
                ForeColor = ColorText,
                BorderStyle = BorderStyle.FixedSingle,
                Font = lf
            };
            numDelay.ValueChanged += (s, e) => { startupDelaySec = (int)numDelay.Value; SaveSettingsFromUI(); };
            Label lblDelayDesc = new Label { Text = "초  (부팅 후 감시 시작까지 대기)", Location = new Point(321, 74), AutoSize = true, ForeColor = dimC, Font = uf };
            settingsPanel.Controls.AddRange(new Control[] { lblDelay, numDelay, lblDelayDesc });

            // ── 모니터링 ───────────────────────────────────────────
            AddSectionHeader(settingsPanel, "모니터링", 12, 99, secC, secF);

            chkEventLog = new CheckBox
            {
                Text = "이벤트 로그 기록 (Windows 이벤트 뷰어)",
                Location = new Point(12, 117),
                AutoSize = true,
                ForeColor = lblC,
                Font = lf
            };
            chkEventLog.Checked = useWindowsEventLog;
            chkEventLog.CheckedChanged += (s, e) => { useWindowsEventLog = chkEventLog.Checked; SaveSettingsFromUI(); };
            settingsPanel.Controls.Add(chkEventLog);

            chkHang = new CheckBox
            {
                Text = "응답 없음 감지",
                Location = new Point(12, 137),
                AutoSize = true,
                ForeColor = lblC,
                Font = lf
            };
            chkHang.Checked = useHangDetection;
            chkHang.CheckedChanged += (s, e) => { useHangDetection = chkHang.Checked; SaveSettingsFromUI(); };
            settingsPanel.Controls.Add(chkHang);

            Label lblHangDesc = new Label { Text = "— 실행 중이어도 프로세스가 응답 없으면 감지", Location = new Point(122, 138), AutoSize = true, ForeColor = dimC, Font = uf };
            settingsPanel.Controls.Add(lblHangDesc);

            Label lblHang = new Label { Text = "응답 대기:", Location = new Point(356, 138), AutoSize = true, ForeColor = lblC, Font = lf };
            numHang = new NumericUpDown
            {
                Location = new Point(416, 135),
                Width = 46,
                Minimum = SettingsLimits.MinHangTimeoutSec, Maximum = SettingsLimits.MaxHangTimeoutSec,
                Value = SettingsLimits.ClampHangTimeoutSec(hangTimeoutSec),
                BackColor = Color.FromArgb(22, 22, 28),
                ForeColor = ColorText,
                BorderStyle = BorderStyle.FixedSingle,
                Font = lf
            };
            numHang.ValueChanged += (s, e) => { hangTimeoutSec = (int)numHang.Value; SaveSettingsFromUI(); };
            Label lblHangUnit = new Label { Text = "초", Location = new Point(465, 138), AutoSize = true, ForeColor = lblC, Font = uf };
            settingsPanel.Controls.AddRange(new Control[] { lblHang, numHang, lblHangUnit, lblHangDesc });

            // ── 알림 Webhook ───────────────────────────────────────
            AddSectionHeader(settingsPanel, "알림  Webhook", 12, 162, secC, secF);

            // ── 트레이 아이콘 ──────────────────────────────────────
            trayMenu = new ContextMenuStrip();
            trayMenu.Renderer = new DarkModeRenderer();
            trayOpenItem = new ToolStripMenuItem("Open Dashboard", null, (s, e) => ShowForm());
            trayExitItem = new ToolStripMenuItem("Exit Guardian", null, (s, e) => ExitApp());
            ToolStripMenuItem traySettingsItem = new ToolStripMenuItem(GetStr("Settings"));
            ToolStripMenuItem menuExport = new ToolStripMenuItem(GetStr("Export"), null, (s, e) => ExportSettings());
            ToolStripMenuItem menuImport = new ToolStripMenuItem(GetStr("Import"), null, (s, e) => ImportSettings());
            ToolStripMenuItem menuProfile = new ToolStripMenuItem(GetStr("Profile"));
            traySettingsItem.DropDownItems.Add(menuExport);
            traySettingsItem.DropDownItems.Add(menuImport);
            traySettingsItem.DropDownItems.Add(new ToolStripSeparator());
            traySettingsItem.DropDownItems.Add(menuProfile);
            trayMenu.Items.Add(trayOpenItem);
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add(traySettingsItem);
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add(trayExitItem);

            trayIcon = new NotifyIcon { Text = "Process Guardian Pro", Icon = SystemIcons.Shield, ContextMenuStrip = trayMenu, Visible = true };
            trayIcon.DoubleClick += (s, e) => ShowForm();

            // ── 로그 ──────────────────────────────────────────────
            logBox = new RichTextBox
            {
                Location = new Point(20, 802),
                Size = new Size(572, 148),
                BackColor = Color.FromArgb(22, 22, 28),
                ForeColor = Color.FromArgb(200, 200, 210),
                BorderStyle = BorderStyle.None,
                ReadOnly = true,
                Font = new Font("Consolas", 8.5F)
            };
            this.Controls.Add(logBox);

            // Webhook 텍스트박스는 settingsPanel 아래 별도 패널에 배치
            Panel webhookPanel = new Panel
            {
                Location = new Point(20, 800 - 58),
                Size = new Size(572, 28),
                BackColor = Color.Transparent
            };
            txtWebhook = new TextBox
            {
                Text = webhookUrl,
                Location = new Point(0, 0),
                Width = 572,
                Height = 26,
                BackColor = Color.FromArgb(22, 22, 28),
                ForeColor = Color.FromArgb(180, 180, 200),
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Segoe UI", 8F),
                PlaceholderText = "https://hooks.slack.com/...   (비워두면 알림 없음)"
            };
            txtWebhook.Leave += (s, e) => { webhookUrl = txtWebhook.Text; SaveSettingsFromUI(); };
            webhookPanel.Controls.Add(txtWebhook);
            this.Controls.Add(webhookPanel);

            this.Size = new Size(632, 988);
        }

        private void AddSectionHeader(Panel parent, string text, int x, int y, Color color, Font font)
        {
            Label lbl = new Label { Text = text, Location = new Point(x, y), AutoSize = true, ForeColor = color, Font = font };
            parent.Controls.Add(lbl);
            int divX = x + TextRenderer.MeasureText(text, font).Width + 6;
            Panel div = new Panel { Location = new Point(divX, y + 6), Size = new Size(parent.Width - divX - 12, 1), BackColor = Color.FromArgb(45, 45, 60) };
            parent.Controls.Add(div);
        }

        private void AddNewSlot(string path = "", string args = "")
        {
            int i = slots.Count;
            ProcessSlot slot = new ProcessSlot { Index = i, Path = path, Args = args };

            Panel card = new Panel { Size = new Size(550, 88), BackColor = ColorCard, Padding = new Padding(12), Margin = new Padding(0, 0, 0, 8) };
            card.Paint += Card_Paint;

            slot.Led = new Label { Location = new Point(15, 16), Size = new Size(14, 14), BackColor = Color.Transparent, Tag = "stopped" };
            slot.Led.Paint += StatusLed_Paint;

            slot.SlotLabel = new Label { Location = new Point(38, 14), Font = new Font("Segoe UI Semibold", 9F), ForeColor = Color.FromArgb(150, 150, 165), AutoSize = true, Text = $"{GetStr("Slot")} {i + 1}" };
            slot.StatusText = new Label { Text = "IDLE", Location = new Point(424, 14), TextAlign = ContentAlignment.TopRight, ForeColor = Color.FromArgb(100, 100, 115), Font = new Font("Segoe UI", 9F, FontStyle.Bold), Width = 112 };

            slot.PathBox = new TextBox { Text = path, Location = new Point(15, 50), Width = 328, BackColor = Color.FromArgb(20, 20, 25), ForeColor = ColorText, BorderStyle = BorderStyle.None, ReadOnly = true, Font = new Font("Segoe UI", 9F) };

            slot.BrowseBtn = new Button
            {
                Text = GetStr("Browse"),
                Location = new Point(350, 44),
                Width = 92,
                Height = 30,
                FlatStyle = FlatStyle.Flat,
                BackColor = ColorAccent,
                ForeColor = Color.White,
                Font = new Font("Segoe UI Semibold", 8.5F),
                Tag = i,
                Cursor = Cursors.Hand
            };
            slot.BrowseBtn.FlatAppearance.BorderSize = 0;
            slot.BrowseBtn.Click += BtnSelect_Click;
            slot.BrowseBtn.MouseEnter += (s, e) => { ((Button)s).BackColor = Color.FromArgb(50, 110, 250); };
            slot.BrowseBtn.MouseLeave += (s, e) => { ((Button)s).BackColor = ColorAccent; };
            toolTip.SetToolTip(slot.BrowseBtn, "감시할 실행 파일(.exe)을 선택합니다.");

            slot.DeleteBtn = new Button
            {
                Text = "×",
                Location = new Point(448, 44),
                Width = 32,
                Height = 30,
                FlatStyle = FlatStyle.Flat,
                BackColor = ColorStatusStopped,
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 13F, FontStyle.Bold),
                Tag = i,
                Cursor = Cursors.Hand
            };
            slot.DeleteBtn.FlatAppearance.BorderSize = 0;
            slot.DeleteBtn.Click += BtnDelete_Click;
            slot.DeleteBtn.MouseEnter += (s, e) => { ((Button)s).BackColor = Color.FromArgb(200, 50, 50); };
            slot.DeleteBtn.MouseLeave += (s, e) => { ((Button)s).BackColor = ColorStatusStopped; };
            toolTip.SetToolTip(slot.DeleteBtn, "이 슬롯을 삭제합니다.");

            card.Controls.Add(slot.Led);
            card.Controls.Add(slot.SlotLabel);
            card.Controls.Add(slot.StatusText);
            card.Controls.Add(slot.PathBox);
            card.Controls.Add(slot.BrowseBtn);
            card.Controls.Add(slot.DeleteBtn);

            slot.Card = card;
            slots.Add(slot);
            flowSlots.Controls.Add(card);

            if (flowSlots.Controls.Count > 1) Log($"New monitor slot added (Total: {slots.Count})");
        }

        private void BtnDelete_Click(object sender, EventArgs e)
        {
            Button btn = sender as Button;
            int index = (int)btn.Tag;
            if (index >= 0 && index < slots.Count)
            {
                var slot = slots[index];
                RemoveSlotCard(slot);
                slots.RemoveAt(index);
                SaveSettings();
                Log($"Slot {index + 1} removed (Remaining: {slots.Count})");

                for (int i = 0; i < slots.Count; i++)
                {
                    slots[i].Index = i;
                    if (slots[i].SlotLabel != null) slots[i].SlotLabel.Text = $"{GetStr("Slot")} {i + 1}";
                    if (slots[i].BrowseBtn != null) slots[i].BrowseBtn.Tag = i;
                    if (slots[i].DeleteBtn != null) slots[i].DeleteBtn.Tag = i;
                }
            }
        }

        private void BtnSelect_Click(object sender, EventArgs e)
        {
            Button btn = sender as Button;
            int index = (int)btn.Tag;
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Filter = "Executable files (*.exe)|*.exe";
                ofd.Title = "Select Application to Monitor";
                if (ofd.ShowDialog() == DialogResult.OK)
                {
                    if (index < slots.Count) {
                        var slot = slots[index];
                        slot.Path = ofd.FileName;
                        slot.Restart.Reset();
                        slot.UnverifiedWarned = false;
                        if (slot.PathBox != null) slot.PathBox.Text = ofd.FileName;
                        if (slot.StatusText != null) slot.StatusText.Text = GetStr("Loaded");
                        if (slot.Led != null) { slot.Led.Tag = "warning"; slot.Led.Invalidate(); }
                    }
                    SaveSettings();
                    Log($"New process registered to Slot {index + 1}: {Path.GetFileName(ofd.FileName)}");
                }
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; this.Hide(); trayIcon.ShowBalloonTip(2000, "Background Mode", "Guardian is still protecting your processes.", ToolTipIcon.Info); }
            base.OnFormClosing(e);
        }

        private void StartMonitoring()
        {
            cts = new CancellationTokenSource();
            int delaySec = startupDelaySec;
            if (delaySec > 0) Log($"Startup delay: monitoring starts in {delaySec}s.");
            CancellationToken token = cts.Token;
            Task.Run(() => MonitorLoopAsync(delaySec, token));
            Log("Monitoring loop started.", ColorStatusRunning);
        }

        private async Task MonitorLoopAsync(int startupDelay, CancellationToken token)
        {
            try
            {
                // 시작 지연은 "부팅 후 감시 시작까지 대기"이다. 예전에는 재시작할 때마다 UI 스레드에서
                // Thread.Sleep 해 최대 300초 동안 창·트레이가 멈췄다.
                if (startupDelay > 0) await Task.Delay(TimeSpan.FromSeconds(startupDelay), token);

                while (!token.IsCancellationRequested)
                {
                    try
                    {
                        CheckAllSlots(token);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        Log($"Monitor loop error: {ex.Message}", ColorStatusStopped);
                        LogToFile($"Monitor loop error: {ex}");
                    }
                    // 설정 파일·가져오기 값이 0 이하이면 Task.Delay가 바쁜 루프(0)·무한 대기(-1)·예외(음수)가 된다.
                    await Task.Delay(SettingsLimits.ClampIntervalSec(monitoringInterval / 1000) * 1000, token);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // 종료 중 — 정상.
            }
        }

        private void CheckAllSlots(CancellationToken token)
        {
            if (!this.IsHandleCreated || this.IsDisposed) return;

            // slots는 UI 스레드에서 추가·삭제되므로 스냅샷을 UI 스레드에서 떠 온다.
            ProcessSlot[] snapshot = (ProcessSlot[])this.Invoke(new Func<ProcessSlot[]>(() => slots.ToArray()));

            foreach (var slot in snapshot)
            {
                if (token.IsCancellationRequested) return;
                string path = slot.Path;
                if (string.IsNullOrWhiteSpace(path)) continue;
                if (slot.Restart.ShouldSkipCheck(DateTime.Now)) continue;

                ProcessMatch match = FindTargetProcess(path);

                this.Invoke(new Action(() => {
                    // 종료가 시작됐거나, 확인하는 사이 슬롯이 삭제·변경됐으면 재시작하지 않는다.
                    if (token.IsCancellationRequested || !slots.Contains(slot) || slot.Path != path) return;
                    ApplyCheckResult(slot, match);
                }));
            }
        }

        private void ApplyCheckResult(ProcessSlot slot, ProcessMatch match)
        {
            switch (match)
            {
                case ProcessMatch.Running:
                    if (slot.Led != null) { slot.Led.Tag = "running"; slot.Led.Invalidate(); }
                    if (slot.StatusText != null) { slot.StatusText.Text = GetStr("Running"); slot.StatusText.ForeColor = ColorStatusRunning; }
                    slot.Restart.RecordRunning();
                    slot.UnverifiedWarned = false;
                    CheckProcessResources(slot);
                    break;

                case ProcessMatch.Unverifiable:
                    if (slot.Led != null) { slot.Led.Tag = "warning"; slot.Led.Invalidate(); }
                    if (slot.StatusText != null) { slot.StatusText.Text = GetStr("Unverified"); slot.StatusText.ForeColor = ColorStatusWarning; }
                    if (!slot.UnverifiedWarned)
                    {
                        slot.UnverifiedWarned = true;
                        string msg = $"{Path.GetFileName(slot.Path)} is running but its path could not be verified (access denied). Not restarting to avoid duplicates. Run Guardian as administrator for precise matching.";
                        Log(msg, ColorStatusWarning);
                        LogToFile(msg);
                    }
                    break;

                default:
                    if (slot.Led != null) { slot.Led.Tag = "stopped"; slot.Led.Invalidate(); }
                    if (slot.StatusText != null) { slot.StatusText.Text = GetStr("Restarting"); slot.StatusText.ForeColor = ColorStatusStopped; }
                    AttemptRecovery(slot);
                    break;
            }
        }

        /// <summary>
        /// 같은 이름의 프로세스 중 경로가 일치하는 것이 있는지 본다.
        /// Process.MainModule은 관리자 권한·다른 사용자 프로세스에서 접근 거부(Win32Exception)를 던져
        /// 예전에는 "실행 안 됨"으로 판정되고 주기마다 중복 실행됐다. 제한 조회 권한으로 경로를 읽고,
        /// 그래도 거부되면 Unverifiable로 돌려준다.
        /// </summary>
        private static ProcessMatch FindTargetProcess(string targetPath)
        {
            Process[] processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(targetPath));
            try
            {
                return ProcessPathMatcher.Evaluate(targetPath, processes, GetProcessImagePath);
            }
            finally
            {
                foreach (var p in processes) p.Dispose();
            }
        }

        private static string GetProcessImagePath(Process process)
        {
            using SafeProcessHandle handle = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, process.Id);
            if (handle.IsInvalid)
            {
                int error = Marshal.GetLastWin32Error();
                if (error == NativeMethods.ERROR_INVALID_PARAMETER) throw new InvalidOperationException("Process has exited.");
                throw new Win32Exception(error);
            }

            var buffer = new StringBuilder(32767);
            int size = buffer.Capacity;
            if (!NativeMethods.QueryFullProcessImageName(handle, 0, buffer, ref size))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            return buffer.ToString(0, size);
        }

        private void AttemptRecovery(ProcessSlot slot)
        {
            string name = Path.GetFileName(slot.Path);
            bool started = false;
            try
            {
                if (!string.IsNullOrWhiteSpace(slot.PreScript)) RunScript(slot.PreScript);

                ProcessStartInfo psi = new ProcessStartInfo(slot.Path);
                if (!string.IsNullOrWhiteSpace(slot.Args)) psi.Arguments = slot.Args;
                using (Process.Start(psi)) { }
                started = true;

                if (!string.IsNullOrWhiteSpace(slot.PostScript)) RunScript(slot.PostScript);

                Log($"Recovered: {name}", ColorStatusRunning);
                LogToFile($"Recovered: {name}");
                trayIcon.ShowBalloonTip(1000, "Guardian Alert", $"{name} " + GetStr("Recovered"), ToolTipIcon.Warning);
            }
            catch (Exception ex)
            {
                Log($"Failed to restart {name}: {ex.Message}", ColorStatusStopped);
                LogToFile($"Failed to restart {name}: {ex.Message}");
            }

            // 시작에 성공해도 다음 감시 때 실행 중으로 관찰되기 전까지는 연속 재시작으로 센다(크래시 루프 백오프).
            if (slot.Restart.RecordRestartAttempt(DateTime.Now, TimeSpan.FromMilliseconds(monitoringInterval)))
            {
                string reason = started
                    ? $"{name} exited right after {slot.Restart.ConsecutiveRestarts} consecutive restarts (crash loop)"
                    : $"Threshold reached for {name}";
                Log($"{reason}. Entering backoff mode.", ColorStatusWarning);
                LogToFile($"Backoff: {name} ({reason})");
                WriteToWindowsEventLog($"Backoff: {name} ({reason})");
                if (slot.Led != null) { slot.Led.Tag = "warning"; slot.Led.Invalidate(); }
                if (slot.StatusText != null) slot.StatusText.Text = "ERROR (LIMIT)";
            }
        }

        private void CheckProcessResources(ProcessSlot slot)
        {
            Process[] processes;
            try { processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(slot.Path)); }
            catch (Exception ex) { Log($"Resource check failed for {Path.GetFileName(slot.Path)}: {ex.Message}", ColorStatusWarning); return; }

            string target = ProcessPathMatcher.Normalize(slot.Path);
            foreach (var proc in processes)
            {
                using (proc)
                {
                    try
                    {
                        if (!string.Equals(ProcessPathMatcher.Normalize(GetProcessImagePath(proc)), target, StringComparison.OrdinalIgnoreCase)) continue;
                    }
                    catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
                    {
                        continue; // 경로 확인 불가·이미 종료 — 리소스 측정 대상에서 제외.
                    }

                    try
                    {
                        long memMB = proc.WorkingSet64 / 1024 / 1024;
                        slot.LastMemoryMB = memMB;
                        try { proc.Refresh(); slot.LastCpuPercent = proc.TotalProcessorTime.TotalMilliseconds; }
                        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException) { /* CPU 시간은 표시용 — 권한 없으면 생략 */ }

                        if (memMB > memoryThresholdMB) {
                            Log($"[Watchdog] Resource Alert: {Path.GetFileName(slot.Path)} memory usage is high ({memMB}MB).", ColorStatusWarning);
                            WriteToWindowsEventLog($"Memory warning: {Path.GetFileName(slot.Path)} using {memMB}MB");
                        }

                        if (slot.IsHangDetectionEnabled && useHangDetection) {
                            bool responding = CheckProcessResponding(proc);
                            slot.IsResponding = responding;
                            if (!responding) {
                                Log($"[Hang Detection] {Path.GetFileName(slot.Path)} is not responding!", ColorStatusStopped);
                                WriteToWindowsEventLog($"Process hang detected: {Path.GetFileName(slot.Path)}");
                                SendWebhookAlert($"⚠ Hang Detected: {Path.GetFileName(slot.Path)} is not responding");
                            }
                        }
                    }
                    catch (InvalidOperationException)
                    {
                        // 측정 도중 프로세스 종료 — 다음 감시 주기에 재시작 판정.
                    }
                }
            }
        }

        private bool CheckProcessResponding(Process process)
        {
            try {
                if (process.HasExited) return false;
                if (process.MainWindowHandle != IntPtr.Zero)
                    return NativeMethods.SendMessageTimeout(process.MainWindowHandle, NativeMethods.WM_NULL, IntPtr.Zero, IntPtr.Zero, NativeMethods.SMTO_ABORTIFHUNG, (uint)hangTimeoutSec * 1000, out _);
                return true;
            } catch { return false; }
        }

        private void WriteToWindowsEventLog(string message)
        {
            if (!useWindowsEventLog) return;
            try {
                string source = "Process Guardian";
                if (!EventLog.SourceExists(source)) EventLog.CreateEventSource(source, "Application");
                EventLog.WriteEntry(source, message, EventLogEntryType.Warning);
            } catch { }
        }

        private async void SendWebhookAlert(string message)
        {
            if (string.IsNullOrEmpty(webhookUrl)) return;
            try {
                using var client = new HttpClient();
                var payload = new { text = message };
                var json = JsonSerializer.Serialize(payload);
                var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
                await client.PostAsync(webhookUrl, content);
                Log($"[Webhook] Alert sent: {message}");
            } catch (Exception ex) {
                Log($"[Webhook] Failed: {ex.Message}", ColorStatusStopped);
            }
        }

        private void RunScript(string scriptPath)
        {
            try {
                if (string.IsNullOrWhiteSpace(scriptPath)) return;
                ProcessStartInfo psi = new ProcessStartInfo { FileName = scriptPath, UseShellExecute = false, RedirectStandardOutput = true };
                using var proc = Process.Start(psi);
                if (proc != null) { proc.StandardOutput.ReadToEnd(); proc.WaitForExit(10000); Log($"Script executed: {Path.GetFileName(scriptPath)}"); }
            } catch (Exception ex) {
                Log($"Script failed: {ex.Message}", ColorStatusStopped);
            }
        }

        private void LogToFile(string message)
        {
            if (string.IsNullOrEmpty(logFilePath)) return;
            try { File.AppendAllText(logFilePath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}"); } catch { }
        }

        /// <summary>UI 생성 전에 읽어야 하는 단일 값 설정. 범위를 벗어난 값은 잘라서 쓴다.</summary>
        private void LoadScalarSettings()
        {
            try {
                var s = Properties.Settings.Default;
                monitoringInterval = SettingsLimits.ClampIntervalSec(s.MonitoringInterval) * 1000;
                memoryThresholdMB = SettingsLimits.ClampMemoryMB(s.MemoryThresholdMB);
                logFilePath = s.LogFilePath ?? "";
                // 예전에는 아래 세 값을 읽지 않아, 슬롯을 바꿔 저장하는 순간 Webhook URL·이벤트 로그·응답 감지 설정이 기본값으로 덮어써졌다.
                webhookUrl = s.WebhookUrl ?? "";
                useWindowsEventLog = s.UseWindowsEventLog;
                useHangDetection = s.UseHangDetection;
                hangTimeoutSec = SettingsLimits.ClampHangTimeoutSec(s.HangTimeoutSec);
                startupDelaySec = SettingsLimits.ClampStartupDelaySec(s.StartupDelaySec);
            } catch (Exception ex) {
                settingsLoadError = ex.Message;
            }
        }

        private void LoadSlots()
        {
            try {
                string pathsJson = Properties.Settings.Default.Paths;

                if (!string.IsNullOrEmpty(pathsJson) && pathsJson != "[]")
                {
                    var slotsData = JsonSerializer.Deserialize<List<SlotData>>(pathsJson);
                    if (slotsData != null)
                        foreach (var sd in slotsData) AddNewSlot(sd.Path ?? "", sd.Args ?? "");
                }
                else
                {
                    string[] savedPaths = {
                        Properties.Settings.Default.Path1,
                        Properties.Settings.Default.Path2,
                        Properties.Settings.Default.Path3,
                        Properties.Settings.Default.Path4,
                        Properties.Settings.Default.Path5
                    };
                    for (int i = 0; i < 5; i++)
                        if (!string.IsNullOrEmpty(savedPaths[i])) AddNewSlot(savedPaths[i]);
                }
            } catch (Exception ex) {
                Log($"Failed to load saved slots: {ex.Message}", ColorStatusStopped);
                LogToFile($"Failed to load saved slots: {ex}");
            }
        }

        /// <summary>설정 컨트롤 변경 시 즉시 저장. 예전에는 값만 바뀌고 저장되지 않아 재시작하면 사라졌다.</summary>
        private void SaveSettingsFromUI()
        {
            if (isApplyingSettings) return;
            SaveSettings();
        }

        private void SaveSettings()
        {
            try {
                var slotsData = new List<SlotData>();
                for (int i = 0; i < slots.Count; i++)
                    slotsData.Add(new SlotData { Path = slots[i].Path, Args = slots[i].Args });
                Properties.Settings.Default.Paths = JsonSerializer.Serialize(slotsData);
                Properties.Settings.Default.SlotArgs = "[]";
                Properties.Settings.Default.MonitoringInterval = monitoringInterval / 1000;
                Properties.Settings.Default.MemoryThresholdMB = memoryThresholdMB;
                Properties.Settings.Default.LogFilePath = logFilePath;
                Properties.Settings.Default.WebhookUrl = webhookUrl;
                Properties.Settings.Default.UseWindowsEventLog = useWindowsEventLog;
                Properties.Settings.Default.UseHangDetection = useHangDetection;
                Properties.Settings.Default.HangTimeoutSec = hangTimeoutSec;
                Properties.Settings.Default.StartupDelaySec = startupDelaySec;
                Properties.Settings.Default.Save();
            } catch (Exception ex) {
                Log($"Failed to save settings: {ex.Message}", ColorStatusStopped);
                LogToFile($"Failed to save settings: {ex}");
            }
        }

        /// <summary>가져오기 등으로 필드가 바뀐 뒤 설정 컨트롤 표시를 맞춘다.</summary>
        private void SyncSettingsControls()
        {
            isApplyingSettings = true;
            try {
                numInterval.Value = SettingsLimits.ClampIntervalSec(monitoringInterval / 1000);
                numMem.Value = SettingsLimits.ClampMemoryMB(memoryThresholdMB);
                numDelay.Value = SettingsLimits.ClampStartupDelaySec(startupDelaySec);
                numHang.Value = SettingsLimits.ClampHangTimeoutSec(hangTimeoutSec);
                chkEventLog.Checked = useWindowsEventLog;
                chkHang.Checked = useHangDetection;
                txtWebhook.Text = webhookUrl;
            } finally {
                isApplyingSettings = false;
            }
        }

        private void RemoveSlotCard(ProcessSlot slot)
        {
            if (slot.Card == null) return;
            flowSlots.Controls.Remove(slot.Card);
            slot.Card.Dispose();
            slot.Card = null;
        }

        private void ExportSettings()
        {
            try {
                using SaveFileDialog sfd = new SaveFileDialog { Filter = "JSON files (*.json)|*.json", FileName = "ProcessGuardian_Config.json" };
                if (sfd.ShowDialog() == DialogResult.OK) {
                    var config = new {
                        version = "1.6.1",
                        slots = slots.Select(s => new { path = s.Path, args = s.Args }).ToList(),
                        monitoringInterval = monitoringInterval / 1000,
                        memoryThresholdMB,
                        webhookUrl,
                        useWindowsEventLog,
                        useHangDetection
                    };
                    File.WriteAllText(sfd.FileName, JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true }));
                    Log($"Settings exported to {Path.GetFileName(sfd.FileName)}");
                }
            } catch (Exception ex) { Log($"Export failed: {ex.Message}", ColorStatusStopped); }
        }

        private void ImportSettings()
        {
            try {
                using OpenFileDialog ofd = new OpenFileDialog { Filter = "JSON files (*.json)|*.json" };
                if (ofd.ShowDialog() == DialogResult.OK) {
                    // 파일 전체를 먼저 검증한다. 예전에는 기존 슬롯을 지운 뒤 항목을 읽다가 예외가 나면
                    // 슬롯이 일부만 남은 채 저장되지 않은 상태가 됐다.
                    ImportedConfig config = ConfigImport.Parse(File.ReadAllText(ofd.FileName));

                    if (config.Slots != null) {
                        foreach (var slot in slots) RemoveSlotCard(slot);
                        slots.Clear();
                        foreach (var sd in config.Slots) AddNewSlot(sd.Path, sd.Args);
                    }
                    if (config.MonitoringIntervalSec is int iv) monitoringInterval = iv * 1000;
                    if (config.MemoryThresholdMB is int mt) memoryThresholdMB = mt;
                    if (config.WebhookUrl is string wh) webhookUrl = wh;
                    if (config.UseWindowsEventLog is bool wl) useWindowsEventLog = wl;
                    if (config.UseHangDetection is bool hd) useHangDetection = hd;

                    SyncSettingsControls();
                    SaveSettings();
                    Log($"Settings imported from {Path.GetFileName(ofd.FileName)}");
                }
            } catch (Exception ex) { Log($"Import failed: {ex.Message}", ColorStatusStopped); }
        }

        private void Log(string message, Color? color = null)
        {
            if (logBox == null || logBox.IsDisposed) return;
            if (Environment.CurrentManagedThreadId != uiThreadId)
            {
                // 백그라운드 스레드: 핸들이 없거나(생성 전·종료 후) 파괴 중이면 UI에 쓰지 않는다.
                if (!logBox.IsHandleCreated) return;
                try { logBox.BeginInvoke(new Action(() => Log(message, color))); }
                catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException) { }
                return;
            }
            logBox.SelectionStart = logBox.TextLength;
            logBox.SelectionLength = 0;
            logBox.SelectionColor = color ?? ColorText;
            logBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
            logBox.ScrollToCaret();
        }

        private bool IsAutoStartEnabled()
        {
            try {
                using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", false))
                    if (key?.GetValue("ProcessGuardian") != null) return true;
                using (var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", false))
                    if (key?.GetValue("ProcessGuardian") != null) return true;
            } catch { }
            return false;
        }

        private void SetAutoStart(bool enable)
        {
            try {
                using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", true)) {
                    if (enable) key?.SetValue("ProcessGuardian", $"\"{Application.ExecutablePath}\"");
                    else key?.DeleteValue("ProcessGuardian", false);
                }
                Log(enable ? "Auto-start enabled (Current User)." : "Auto-start disabled.");
            } catch (Exception ex) { Log($"Failed to set auto-start: {ex.Message}", ColorStatusStopped); }
        }

        private void SetSystemAutoStart(bool enable)
        {
            if (!isAdmin) { Log("Administrator privileges required for system-wide auto-start.", ColorStatusWarning); return; }
            try {
                using (var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", true)) {
                    if (enable) key?.SetValue("ProcessGuardian", $"\"{Application.ExecutablePath}\"");
                    else key?.DeleteValue("ProcessGuardian", false);
                }
                Log(enable ? "System-wide auto-start enabled." : "System-wide auto-start disabled.");
            } catch (Exception ex) { Log($"Failed to set system auto-start: {ex.Message}", ColorStatusStopped); }
        }

        private void ShowForm() { this.Show(); this.WindowState = FormWindowState.Normal; this.Activate(); }

        private void ExitApp()
        {
            // 감시 루프를 먼저 멈춘다. 예전에는 대상을 종료한 뒤에 취소해, 종료 대기(최대 5초) 사이
            // 감시 루프가 "실행 안 됨"을 보고 방금 끈 프로세스를 다시 실행할 수 있었다.
            cts?.Cancel();
            SaveSettings();
            Log("Graceful shutdown initiated...");
            foreach (var slot in slots)
            {
                if (string.IsNullOrWhiteSpace(slot.Path)) continue;
                string targetName = Path.GetFileNameWithoutExtension(slot.Path);
                string target = ProcessPathMatcher.Normalize(slot.Path);
                Process[] processes;
                try { processes = Process.GetProcessesByName(targetName); }
                catch (Exception ex) { Log($"Failed to enumerate {targetName}: {ex.Message}", ColorStatusStopped); continue; }

                foreach (var p in processes)
                {
                    using (p)
                    {
                        try
                        {
                            if (!string.Equals(ProcessPathMatcher.Normalize(GetProcessImagePath(p)), target, StringComparison.OrdinalIgnoreCase)) continue;
                            p.CloseMainWindow();
                            if (!p.WaitForExit(5000)) p.Kill();
                            Log($"Terminated: {targetName}");
                        }
                        catch (InvalidOperationException)
                        {
                            // 이미 종료됨.
                        }
                        catch (Win32Exception ex)
                        {
                            string msg = $"Failed to terminate {targetName}: {ex.Message}";
                            Log(msg, ColorStatusStopped);
                            LogToFile(msg);
                        }
                    }
                }
            }
            trayIcon.Visible = false;
            Application.Exit();
        }

        private string GetStr(string key)
        {
            var storage = new Dictionary<string, string[]>()
            {
                ["Title"] = new[] { "Monitoring Dashboard", "모니터링 대시보드", "モニタリングダッシュボード", "监控仪表板" },
                ["Slot"] = new[] { "PROCESS SLOT", "프로세스 슬롯", "プロセススロット", "进程槽" },
                ["Browse"] = new[] { "Browse", "찾아보기", "参照", "浏览" },
                ["Running"] = new[] { "RUNNING", "실행 중", "実行中", "运行中" },
                ["Stopped"] = new[] { "STOPPED", "중지됨", "停止中", "已停止" },
                ["Restarting"] = new[] { "RESTARTING...", "재시작 중...", "再起動中...", "正在重启..." },
                ["Unverified"] = new[] { "UNVERIFIED", "확인 불가", "確認不可", "无法确认" },
                ["Empty"] = new[] { "EMPTY", "비어 있음", "空", "空" },
                ["Recovered"] = new[] { "recovered successfully.", "성공적으로 복구되었습니다.", "正常に復旧されました.", "成功恢复。" },
                ["Open"] = new[] { "Open Dashboard", "대시보드 열기", "ダッシュボードを開く", "打开仪表板" },
                ["Exit"] = new[] { "Exit Guardian", "프로그램 종료", "終了", "退出" },
                ["Loaded"] = new[] { "LOADED", "로드됨", "ロード済み", "已加载" },
                ["Lang"] = new[] { "Language:", "언어:", "言語:", "语言:" },
                ["Interval"] = new[] { "Interval:", "감시 주기:", "間隔:", "间隔:" },
                ["Export"] = new[] { "Export Settings", "설정 내보내기", "設定エクスポート", "Export" },
                ["Import"] = new[] { "Import Settings", "설정 가져오기", "設定インポート", "Import" },
                ["Settings"] = new[] { "Settings", "설정", "設定", "Settings" },
                ["Profile"] = new[] { "Profile", "프로필", "プロファイル", "Profile" },
            };
            if (storage.ContainsKey(key)) return storage[key][currentLangIndex];
            return key;
        }

        private void ChangeLanguage(int index) { currentLangIndex = index; UpdateUITexts(); }

        private void UpdateUITexts()
        {
            this.Text = GetStr("Title");
            if (lblLang != null) lblLang.Text = GetStr("Lang");
            if (lblInterval != null) lblInterval.Text = GetStr("Interval");
            if (trayOpenItem != null) trayOpenItem.Text = GetStr("Open");
            if (trayExitItem != null) trayExitItem.Text = GetStr("Exit");
            if (btnAddSlot != null) btnAddSlot.Text = "+ 신규 슬롯";

            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].SlotLabel != null) slots[i].SlotLabel.Text = $"{GetStr("Slot")} {i + 1}";
                if (slots[i].BrowseBtn != null) slots[i].BrowseBtn.Text = GetStr("Browse");
            }
        }

        private void Card_Paint(object sender, PaintEventArgs e)
        {
            Panel card = (Panel)sender;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using GraphicsPath path = GetRoundedRectanglePath(card.ClientRectangle, 14);
            card.Region = new Region(path);
            using (Pen pen = new Pen(Color.FromArgb(50, 50, 62), 1)) { e.Graphics.DrawPath(pen, path); }
        }

        private void StatusLed_Paint(object sender, PaintEventArgs e)
        {
            Label led = (Label)sender;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            string status = led.Tag?.ToString() ?? "idle";
            Color baseColor = status == "running" ? ColorStatusRunning
                            : status == "stopped" ? ColorStatusStopped
                            : status == "warning" ? ColorStatusWarning
                            : Color.FromArgb(60, 60, 70);

            using (GraphicsPath path = new GraphicsPath())
            {
                path.AddEllipse(led.ClientRectangle);
                using (PathGradientBrush pgb = new PathGradientBrush(path))
                {
                    pgb.CenterColor = Color.White;
                    pgb.SurroundColors = new Color[] { baseColor };
                    e.Graphics.FillEllipse(pgb, led.ClientRectangle);
                }
            }
            using (Pen pen = new Pen(Color.FromArgb(100, baseColor), 2))
            {
                Rectangle rect = led.ClientRectangle;
                rect.Inflate(1, 1);
                e.Graphics.DrawEllipse(pen, rect);
            }
        }

        private GraphicsPath GetRoundedRectanglePath(Rectangle rect, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            int diameter = radius * 2;
            path.AddArc(rect.X, rect.Y, diameter, diameter, 180, 90);
            path.AddArc(rect.Right - diameter, rect.Y, diameter, diameter, 270, 90);
            path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(rect.X, rect.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    public class ProcessSlot
    {
        public int Index { get; set; }
        public string Path { get; set; } = "";
        public string Args { get; set; } = "";
        public string PreScript { get; set; } = "";
        public string PostScript { get; set; } = "";
        public RestartTracker Restart { get; } = new RestartTracker();
        public bool UnverifiedWarned { get; set; } = false;
        public long LastMemoryMB { get; set; } = 0;
        public double LastCpuPercent { get; set; } = 0;
        public bool IsHangDetectionEnabled { get; set; } = false;
        public DateTime LastResponsivenessCheck { get; set; } = DateTime.MinValue;
        public bool IsResponding { get; set; } = true;
        public DateTime StartTime { get; set; } = DateTime.MinValue;

        public Panel? Card { get; set; }
        public Label? Led { get; set; }
        public Label? StatusText { get; set; }
        public TextBox? PathBox { get; set; }
        public Button? BrowseBtn { get; set; }
        public Button? DeleteBtn { get; set; }
        public Label? SlotLabel { get; set; }
    }

    internal class DarkModeRenderer : ToolStripProfessionalRenderer
    {
        public DarkModeRenderer() : base(new CustomColorTable()) { }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) { e.TextColor = Color.White; base.OnRenderItemText(e); }
    }

    internal class CustomColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Color.FromArgb(30, 30, 35);
        public override Color MenuBorder => Color.FromArgb(50, 50, 60);
        public override Color MenuItemSelected => Color.FromArgb(37, 99, 235);
        public override Color MenuItemSelectedGradientBegin => Color.FromArgb(37, 99, 235);
        public override Color MenuItemSelectedGradientEnd => Color.FromArgb(37, 99, 235);
        public override Color MenuItemBorder => Color.FromArgb(37, 99, 235);
    }

    internal static class NativeMethods
    {
        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        public static extern bool SendMessageTimeout(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);
        public const uint WM_NULL = 0x0000;
        public const uint SMTO_ABORTIFHUNG = 0x0002;

        public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        public const int ERROR_INVALID_PARAMETER = 87;

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern SafeProcessHandle OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")]
        public static extern bool QueryFullProcessImageName(SafeProcessHandle hProcess, uint dwFlags, StringBuilder lpExeName, ref int lpdwSize);
    }
}
