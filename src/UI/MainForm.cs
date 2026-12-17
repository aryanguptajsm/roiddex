using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Roiddex.Models;
using Roiddex.Services;

namespace Roiddex.UI
{
    internal sealed class FlatMeterBar : Control
    {
        private int _percent;
        private Color _fillColor = Color.FromArgb(62, 166, 255);
        private Color _trackColor = Color.FromArgb(38, 43, 52);

        public FlatMeterBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            Height = 10;
        }

        public int Percent
        {
            get { return _percent; }
            set
            {
                int clamped = value < 0 ? 0 : (value > 100 ? 100 : value);
                if (_percent != clamped)
                {
                    _percent = clamped;
                    Invalidate();
                }
            }
        }

        public Color FillColor
        {
            get { return _fillColor; }
            set
            {
                if (_fillColor != value)
                {
                    _fillColor = value;
                    Invalidate();
                }
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using (SolidBrush bg = new SolidBrush(_trackColor))
            {
                e.Graphics.FillRectangle(bg, 0, 0, Width, Height);
            }
            int fillW = (int)Math.Round((Width * _percent) / 100.0);
            if (fillW > 0)
            {
                using (SolidBrush fg = new SolidBrush(_fillColor))
                {
                    e.Graphics.FillRectangle(fg, 0, 0, fillW, Height);
                }
            }
        }
    }

    public sealed class MainForm : Form
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize);

        private readonly SystemMonitor _monitor;
        private readonly EmulatorController _controller;
        private SdkEnvironment _sdk;

        private readonly System.Windows.Forms.Timer _telemetryTimer;

        // Header & status
        private Label _lblTitle;
        private Label _lblSdkStatus;
        private Label _lblUiEffectsBadge;

        // Mode & settings controls
        private RadioButton _rbStandard;
        private RadioButton _rbLite;
        private ComboBox _cmbRam;
        private Label _lblCoresValue;
        private Label _lblResValue;
        private ComboBox _cmbGpu;
        private ComboBox _cmbAvdTarget;
        private CheckBox _chkNoBootAnim;
        private CheckBox _chkStripHw;
        private CheckBox _chkAudio;
        private CheckBox _chkQuickBoot;
        private TextBox _txtLiteInfo;

        // Telemetry controls
        private Label _lblSysRam;
        private FlatMeterBar _barSysRam;
        private Label _lblSysCpu;
        private FlatMeterBar _barSysCpu;
        private Label _lblAppUsage;
        private FlatMeterBar _barAppRam;
        private Label _lblEmuUsage;
        private FlatMeterBar _barEmuRam;

        // Action & log controls
        private Button _btnStart;
        private Button _btnStop;
        private Button _btnRefresh;
        private Button _btnInstallImage;
        private TextBox _txtLog;

        private bool _reducedEffectsActive;
        private bool _isBusy;

        private static readonly Color BgMain = Color.FromArgb(20, 23, 29);
        private static readonly Color BgCard = Color.FromArgb(29, 34, 42);
        private static readonly Color TextPrimary = Color.FromArgb(236, 240, 245);
        private static readonly Color TextMuted = Color.FromArgb(160, 170, 184);
        private static readonly Color AccentBlue = Color.FromArgb(52, 132, 224);
        private static readonly Color AccentRed = Color.FromArgb(196, 68, 68);
        private static readonly Color AccentGreen = Color.FromArgb(46, 160, 102);
        private static readonly Color AccentAmber = Color.FromArgb(214, 152, 46);

        public MainForm()
        {
            _monitor = new SystemMonitor();
            _controller = new EmulatorController();
            _controller.LogLine += OnControllerLog;
            _controller.StateChanged += OnEmulatorStateChanged;

            InitializeComponent();

            _telemetryTimer = new System.Windows.Forms.Timer();
            _telemetryTimer.Interval = 1000;
            _telemetryTimer.Tick += delegate(object s, EventArgs e) { RefreshTelemetry(); };
            _telemetryTimer.Start();

            RefreshSdkAndAvds();
            ApplyModeUi();
            RefreshTelemetry();
        }

        private void InitializeComponent()
        {
            Text = "Roiddex - Low-Memory Android Launcher";
            ClientSize = new Size(780, 650);
            MinimumSize = new Size(760, 620);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = BgMain;
            ForeColor = TextPrimary;
            Font = new Font("Segoe UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;

            // Header
            _lblTitle = new Label();
            _lblTitle.Text = "ROIDDEX  |  Single-Device Low-Memory Android Launcher";
            _lblTitle.Font = new Font("Segoe UI", 11.5f, FontStyle.Bold);
            _lblTitle.Location = new Point(16, 12);
            _lblTitle.Size = new Size(510, 24);
            Controls.Add(_lblTitle);

            _lblUiEffectsBadge = new Label();
            _lblUiEffectsBadge.Text = "UI Effects: Normal";
            _lblUiEffectsBadge.TextAlign = ContentAlignment.MiddleCenter;
            _lblUiEffectsBadge.BackColor = BgCard;
            _lblUiEffectsBadge.ForeColor = TextMuted;
            _lblUiEffectsBadge.Location = new Point(540, 12);
            _lblUiEffectsBadge.Size = new Size(224, 24);
            Controls.Add(_lblUiEffectsBadge);

            _lblSdkStatus = new Label();
            _lblSdkStatus.Location = new Point(16, 40);
            _lblSdkStatus.Size = new Size(748, 20);
            _lblSdkStatus.ForeColor = TextMuted;
            Controls.Add(_lblSdkStatus);

            // Left Card: Device Profile & Hardware Settings
            Panel cardConfig = CreateCard(16, 68, 420, 344);
            Controls.Add(cardConfig);

            Label lblProfileHdr = CreateSectionLabel("VIRTUAL DEVICE PROFILE (SINGLE INSTANCE)", 12, 10, 396);
            cardConfig.Controls.Add(lblProfileHdr);

            _rbStandard = new RadioButton();
            _rbStandard.Text = "Standard (720x1280, 2-3 GB RAM, Play Store)";
            _rbStandard.Location = new Point(12, 34);
            _rbStandard.Size = new Size(396, 22);
            _rbStandard.Checked = true;
            _rbStandard.CheckedChanged += delegate(object s, EventArgs e) { if (_rbStandard.Checked) ApplyModeUi(); };
            cardConfig.Controls.Add(_rbStandard);

            _rbLite = new RadioButton();
            _rbLite.Text = "Lite Mode (540x960, 1.5 GB RAM, No Google Play)";
            _rbLite.Location = new Point(12, 58);
            _rbLite.Size = new Size(396, 22);
            _rbLite.CheckedChanged += delegate(object s, EventArgs e) { if (_rbLite.Checked) ApplyModeUi(); };
            cardConfig.Controls.Add(_rbLite);

            // Grid rows inside config card
            AddFieldLabel(cardConfig, "Android RAM:", 12, 90);
            _cmbRam = new ComboBox();
            _cmbRam.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbRam.Location = new Point(140, 87);
            _cmbRam.Size = new Size(125, 24);
            _cmbRam.BackColor = BgMain;
            _cmbRam.ForeColor = TextPrimary;
            _cmbRam.Items.Add("2048 MB (Default)");
            _cmbRam.Items.Add("2560 MB");
            _cmbRam.Items.Add("3072 MB (Max)");
            _cmbRam.SelectedIndex = 0;
            cardConfig.Controls.Add(_cmbRam);

            AddFieldLabel(cardConfig, "CPU Cores:", 12, 120);
            _lblCoresValue = new Label();
            _lblCoresValue.Text = "2 cores (fixed low-RAM cap)";
            _lblCoresValue.Location = new Point(140, 120);
            _lblCoresValue.Size = new Size(260, 20);
            _lblCoresValue.ForeColor = TextMuted;
            cardConfig.Controls.Add(_lblCoresValue);

            AddFieldLabel(cardConfig, "Resolution:", 12, 146);
            _lblResValue = new Label();
            _lblResValue.Location = new Point(140, 146);
            _lblResValue.Size = new Size(260, 20);
            _lblResValue.ForeColor = TextMuted;
            cardConfig.Controls.Add(_lblResValue);

            AddFieldLabel(cardConfig, "Graphics:", 12, 174);
            _cmbGpu = new ComboBox();
            _cmbGpu.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbGpu.Location = new Point(140, 171);
            _cmbGpu.Size = new Size(260, 24);
            _cmbGpu.BackColor = BgMain;
            _cmbGpu.ForeColor = TextPrimary;
            _cmbGpu.Items.Add("Hardware GPU (auto software fallback)");
            _cmbGpu.Items.Add("Software Rendering (SwiftShader)");
            _cmbGpu.SelectedIndex = 0;
            cardConfig.Controls.Add(_cmbGpu);

            AddFieldLabel(cardConfig, "Target AVD:", 12, 204);
            _cmbAvdTarget = new ComboBox();
            _cmbAvdTarget.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbAvdTarget.Location = new Point(140, 201);
            _cmbAvdTarget.Size = new Size(260, 24);
            _cmbAvdTarget.BackColor = BgMain;
            _cmbAvdTarget.ForeColor = TextPrimary;
            cardConfig.Controls.Add(_cmbAvdTarget);

            _chkNoBootAnim = new CheckBox();
            _chkNoBootAnim.Text = "Turn off boot animation (-no-boot-anim)";
            _chkNoBootAnim.Checked = true;
            _chkNoBootAnim.Location = new Point(12, 234);
            _chkNoBootAnim.Size = new Size(396, 22);
            cardConfig.Controls.Add(_chkNoBootAnim);

            _chkStripHw = new CheckBox();
            _chkStripHw.Text = "Turn off cameras, GPS & unused virtual hardware";
            _chkStripHw.Checked = true;
            _chkStripHw.Location = new Point(12, 258);
            _chkStripHw.Size = new Size(396, 22);
            cardConfig.Controls.Add(_chkStripHw);

            _chkQuickBoot = new CheckBox();
            _chkQuickBoot.Text = "Use Quick Boot (fast resume after first launch)";
            _chkQuickBoot.Checked = true;
            _chkQuickBoot.Location = new Point(12, 282);
            _chkQuickBoot.Size = new Size(396, 22);
            cardConfig.Controls.Add(_chkQuickBoot);

            _chkAudio = new CheckBox();
            _chkAudio.Text = "Enable virtual audio (optional; off saves RAM/CPU)";
            _chkAudio.Checked = false;
            _chkAudio.Location = new Point(12, 306);
            _chkAudio.Size = new Size(396, 22);
            cardConfig.Controls.Add(_chkAudio);

            // Right Card: Live RAM & CPU + Lite Tradeoffs
            Panel cardTelemetry = CreateCard(448, 68, 316, 226);
            Controls.Add(cardTelemetry);

            cardTelemetry.Controls.Add(CreateSectionLabel("LIVE RAM & CPU USAGE", 12, 10, 292));

            _lblSysRam = new Label();
            _lblSysRam.Location = new Point(12, 34);
            _lblSysRam.Size = new Size(292, 18);
            cardTelemetry.Controls.Add(_lblSysRam);

            _barSysRam = new FlatMeterBar();
            _barSysRam.Location = new Point(12, 54);
            _barSysRam.Size = new Size(292, 10);
            cardTelemetry.Controls.Add(_barSysRam);

            _lblSysCpu = new Label();
            _lblSysCpu.Location = new Point(12, 74);
            _lblSysCpu.Size = new Size(292, 18);
            cardTelemetry.Controls.Add(_lblSysCpu);

            _barSysCpu = new FlatMeterBar();
            _barSysCpu.Location = new Point(12, 94);
            _barSysCpu.Size = new Size(292, 10);
            cardTelemetry.Controls.Add(_barSysCpu);

            _lblAppUsage = new Label();
            _lblAppUsage.Location = new Point(12, 114);
            _lblAppUsage.Size = new Size(292, 20);
            cardTelemetry.Controls.Add(_lblAppUsage);

            _barAppRam = new FlatMeterBar();
            _barAppRam.Location = new Point(12, 136);
            _barAppRam.Size = new Size(292, 10);
            cardTelemetry.Controls.Add(_barAppRam);

            _lblEmuUsage = new Label();
            _lblEmuUsage.Location = new Point(12, 158);
            _lblEmuUsage.Size = new Size(292, 20);
            cardTelemetry.Controls.Add(_lblEmuUsage);

            _barEmuRam = new FlatMeterBar();
            _barEmuRam.Location = new Point(12, 180);
            _barEmuRam.Size = new Size(292, 10);
            cardTelemetry.Controls.Add(_barEmuRam);

            // Right-Bottom Card: Lite Mode Tradeoffs
            Panel cardLiteInfo = CreateCard(448, 304, 316, 108);
            Controls.Add(cardLiteInfo);
            cardLiteInfo.Controls.Add(CreateSectionLabel("LITE MODE (NO GOOGLE PLAY) NOTES", 12, 8, 292));

            _txtLiteInfo = new TextBox();
            _txtLiteInfo.Multiline = true;
            _txtLiteInfo.ReadOnly = true;
            _txtLiteInfo.BorderStyle = BorderStyle.None;
            _txtLiteInfo.BackColor = BgCard;
            _txtLiteInfo.ForeColor = TextMuted;
            _txtLiteInfo.ScrollBars = ScrollBars.Vertical;
            _txtLiteInfo.Location = new Point(12, 28);
            _txtLiteInfo.Size = new Size(292, 72);
            _txtLiteInfo.Text = LaunchProfile.GetLiteTradeoffsExplanation();
            cardLiteInfo.Controls.Add(_txtLiteInfo);

            // Action Buttons
            _btnStart = CreateFlatButton("Start Android", 16, 424, 170, 36, AccentBlue);
            _btnStart.Click += delegate(object s, EventArgs e) { OnStartClicked(); };
            Controls.Add(_btnStart);

            _btnStop = CreateFlatButton("Stop & Free RAM", 196, 424, 170, 36, AccentRed);
            _btnStop.Enabled = false;
            _btnStop.Click += delegate(object s, EventArgs e) { OnStopClicked(); };
            Controls.Add(_btnStop);

            _btnRefresh = CreateFlatButton("Refresh SDK / RAM", 376, 424, 150, 36, BgCard);
            _btnRefresh.Click += delegate(object s, EventArgs e) { RefreshSdkAndAvds(); RefreshTelemetry(); };
            Controls.Add(_btnRefresh);

            _btnInstallImage = CreateFlatButton("Install System Image", 536, 424, 228, 36, BgCard);
            _btnInstallImage.Click += delegate(object s, EventArgs e) { OnInstallImageClicked(); };
            Controls.Add(_btnInstallImage);

            // Diagnostics Log
            _txtLog = new TextBox();
            _txtLog.Multiline = true;
            _txtLog.ReadOnly = true;
            _txtLog.ScrollBars = ScrollBars.Vertical;
            _txtLog.BackColor = Color.FromArgb(14, 16, 20);
            _txtLog.ForeColor = Color.FromArgb(202, 212, 224);
            _txtLog.Font = new Font("Consolas", 8.5f);
            _txtLog.BorderStyle = BorderStyle.FixedSingle;
            _txtLog.Location = new Point(16, 470);
            _txtLog.Size = new Size(748, 164);
            Controls.Add(_txtLog);
        }

        private static Panel CreateCard(int x, int y, int w, int h)
        {
            Panel p = new Panel();
            p.BackColor = BgCard;
            p.Location = new Point(x, y);
            p.Size = new Size(w, h);
            return p;
        }

        private static Label CreateSectionLabel(string text, int x, int y, int w)
        {
            Label lbl = new Label();
            lbl.Text = text;
            lbl.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            lbl.ForeColor = Color.FromArgb(130, 178, 240);
            lbl.Location = new Point(x, y);
            lbl.Size = new Size(w, 18);
            return lbl;
        }

        private static void AddFieldLabel(Control parent, string text, int x, int y)
        {
            Label lbl = new Label();
            lbl.Text = text;
            lbl.Location = new Point(x, y);
            lbl.Size = new Size(122, 20);
            lbl.ForeColor = TextPrimary;
            parent.Controls.Add(lbl);
        }

        private static Button CreateFlatButton(string text, int x, int y, int w, int h, Color bg)
        {
            Button btn = new Button();
            btn.Text = text;
            btn.Location = new Point(x, y);
            btn.Size = new Size(w, h);
            btn.FlatStyle = FlatStyle.Flat;
            btn.FlatAppearance.BorderSize = 1;
            btn.FlatAppearance.BorderColor = Color.FromArgb(58, 66, 80);
            btn.BackColor = bg;
            btn.ForeColor = TextPrimary;
            btn.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            btn.UseVisualStyleBackColor = false;
            return btn;
        }

        private void ApplyModeUi()
        {
            bool lite = _rbLite.Checked;
            if (lite)
            {
                _cmbRam.Enabled = false;
                _lblResValue.Text = "540 x 960 @ 240 dpi (Lite)";
                _txtLiteInfo.ForeColor = TextPrimary;
            }
            else
            {
                _cmbRam.Enabled = true;
                _lblResValue.Text = "720 x 1280 @ 320 dpi (Standard)";
                _txtLiteInfo.ForeColor = TextMuted;
            }

            if (_cmbAvdTarget != null && _cmbAvdTarget.Items.Count > 0)
            {
                int prevIdx = _cmbAvdTarget.SelectedIndex;
                _cmbAvdTarget.Items[0] = "Auto (" + (lite ? LaunchProfile.LiteAvdName : LaunchProfile.StandardAvdName) + ")";
                _cmbAvdTarget.SelectedIndex = prevIdx >= 0 ? prevIdx : 0;
            }
        }

        internal void SetReducedEffectsForTest(bool active)
        {
            ApplyReducedEffectsState(active);
        }

        private int GetSelectedStandardRamMb()
        {
            switch (_cmbRam.SelectedIndex)
            {
                case 1: return 2560;
                case 2: return 3072;
                default: return 2048;
            }
        }

        private LaunchProfile BuildProfileFromUi()
        {
            LaunchProfile profile = _rbLite.Checked
                ? LaunchProfile.CreateLite()
                : LaunchProfile.CreateStandard(GetSelectedStandardRamMb());

            profile.PreferredGpu = _cmbGpu.SelectedIndex == 1 ? GpuMode.SoftwareFallback : GpuMode.HardwareHost;
            profile.EnableBootAnimation = !_chkNoBootAnim.Checked;
            profile.EnableCamerasAndUnusedHardware = !_chkStripHw.Checked;
            profile.EnableAudio = _chkAudio.Checked;
            profile.UseQuickBoot = _chkQuickBoot.Checked;
            return profile;
        }

        private void RefreshSdkAndAvds()
        {
            _sdk = SdkLocator.Discover();
            _cmbAvdTarget.Items.Clear();
            _cmbAvdTarget.Items.Add("Auto (" + (_rbLite.Checked ? LaunchProfile.LiteAvdName : LaunchProfile.StandardAvdName) + ")");
            for (int i = 0; i < _sdk.ExistingAvds.Count; i++)
            {
                _cmbAvdTarget.Items.Add(_sdk.ExistingAvds[i]);
            }
            _cmbAvdTarget.SelectedIndex = 0;

            if (_sdk.IsValid)
            {
                _lblSdkStatus.Text = string.Format("SDK: {0}  |  System Images: {1}  |  Existing AVDs: {2}",
                    _sdk.SdkRoot, _sdk.SystemImages.Count, _sdk.ExistingAvds.Count);
                _lblSdkStatus.ForeColor = _sdk.SystemImages.Count > 0 ? AccentGreen : AccentAmber;
                if (_sdk.SystemImages.Count == 0 && _sdk.ExistingAvds.Count == 0)
                {
                    AppendLog("No Android system images found yet in SDK. Install an x86_64 image via Android Studio SDK Manager (Google Play for Standard, AOSP Default for Lite).");
                }
            }
            else
            {
                _lblSdkStatus.Text = "Android SDK emulator.exe not found. Set ANDROID_SDK_ROOT or install Android SDK.";
                _lblSdkStatus.ForeColor = AccentRed;
            }
        }

        private void RefreshTelemetry()
        {
            SystemSnapshot snap = _monitor.CaptureSnapshot();

            _lblSysRam.Text = string.Format("Host RAM: {0} / {1} MB used ({2} MB free)",
                snap.UsedRamMb, snap.TotalRamMb, snap.AvailableRamMb);
            _barSysRam.Percent = snap.RamLoadPercent;
            _barSysRam.FillColor = snap.RamLoadPercent >= 85 ? AccentRed : (snap.RamLoadPercent >= 70 ? AccentAmber : AccentBlue);

            int cpuPct = (int)Math.Round(snap.SystemCpuPercent);
            _lblSysCpu.Text = string.Format("Host CPU: {0:F1}%", snap.SystemCpuPercent);
            _barSysCpu.Percent = cpuPct;
            _barSysCpu.FillColor = cpuPct >= 85 ? AccentRed : AccentBlue;

            int appBudgetPct = (int)Math.Round((snap.AppWorkingSetMb / 200.0) * 100.0);
            _lblAppUsage.Text = string.Format("Roiddex App: {0:F1} MB WS ({1:F1} MB priv) | CPU {2:F1}%  [<200 MB]",
                snap.AppWorkingSetMb, snap.AppPrivateMb, snap.AppCpuPercent);
            _barAppRam.Percent = appBudgetPct;
            _barAppRam.FillColor = snap.AppWorkingSetMb >= 180 ? AccentRed : AccentGreen;

            if (snap.EmulatorRunning)
            {
                _lblEmuUsage.Text = string.Format("Android Emulator: {0:F0} MB RAM | CPU {1:F1}% ({2} proc)",
                    snap.EmulatorRamMb, snap.EmulatorCpuPercent, snap.EmulatorProcessCount);
                int emuPct = snap.TotalRamMb > 0 ? (int)Math.Round((snap.EmulatorRamMb / snap.TotalRamMb) * 100.0) : 0;
                _barEmuRam.Percent = emuPct;
                _barEmuRam.FillColor = AccentAmber;
            }
            else
            {
                _lblEmuUsage.Text = "Android Emulator: Stopped (0 MB RAM freed)";
                _barEmuRam.Percent = 0;
            }

            ApplyReducedEffectsState(snap.EmulatorRunning);

            if (!_isBusy)
            {
                _btnStart.Enabled = !snap.EmulatorRunning;
                _btnStop.Enabled = snap.EmulatorRunning;
            }
        }

        private void ApplyReducedEffectsState(bool androidRunning)
        {
            if (_reducedEffectsActive == androidRunning) return;
            _reducedEffectsActive = androidRunning;

            if (androidRunning)
            {
                // Reduce animations, hover transitions, and polling cadence while Android runs
                _telemetryTimer.Interval = 2000;
                _lblUiEffectsBadge.Text = "UI Effects: Reduced (Android Running)";
                _lblUiEffectsBadge.ForeColor = AccentGreen;
                SetButtonHoverFeedback(false);
                TrimAppWorkingSet();
            }
            else
            {
                _telemetryTimer.Interval = 1000;
                _lblUiEffectsBadge.Text = "UI Effects: Normal";
                _lblUiEffectsBadge.ForeColor = TextMuted;
                SetButtonHoverFeedback(true);
            }
        }

        private void SetButtonHoverFeedback(bool enabled)
        {
            Button[] buttons = new Button[] { _btnStart, _btnStop, _btnRefresh, _btnInstallImage };
            for (int i = 0; i < buttons.Length; i++)
            {
                Button b = buttons[i];
                if (enabled)
                {
                    b.FlatAppearance.MouseOverBackColor = Color.Empty;
                    b.FlatAppearance.MouseDownBackColor = Color.Empty;
                }
                else
                {
                    b.FlatAppearance.MouseOverBackColor = b.BackColor;
                    b.FlatAppearance.MouseDownBackColor = b.BackColor;
                }
            }
        }

        private static void TrimAppWorkingSet()
        {
            try
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                using (Process self = Process.GetCurrentProcess())
                {
                    SetProcessWorkingSetSize(self.Handle, (IntPtr)(-1), (IntPtr)(-1));
                }
            }
            catch
            {
            }
        }

        private void OnStartClicked()
        {
            if (_isBusy) return;
            RefreshSdkAndAvds();

            if (!_sdk.IsValid)
            {
                MessageBox.Show(this, "Android emulator.exe was not found in the detected SDK.", "SDK Missing", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            if (_controller.IsRunning)
            {
                MessageBox.Show(this, "Only one virtual device can run at a time. Stop the running emulator first.", "Single Device Limit", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            LaunchProfile profile = BuildProfileFromUi();

            // Pre-launch free RAM check
            MemoryCheckResult memCheck = _monitor.CheckPreLaunchMemory(profile.RamMb);
            AppendLog(memCheck.Summary);
            if (memCheck.Level != MemoryCheckLevel.Ok)
            {
                string prompt = memCheck.Summary + "\r\n\r\nDo you want to launch anyway?";
                if (profile.Mode == DeviceMode.Standard)
                {
                    prompt += "\r\n(Tip: Click No and switch to Lite Mode at 1536 MB RAM.)";
                }
                DialogResult ans = MessageBox.Show(
                    this,
                    prompt,
                    memCheck.Level == MemoryCheckLevel.Critical ? "Critically Low Free RAM" : "Low Free RAM Warning",
                    MessageBoxButtons.YesNo,
                    memCheck.Level == MemoryCheckLevel.Critical ? MessageBoxIcon.Error : MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2);
                if (ans != DialogResult.Yes) return;
            }

            string avdOverride = _cmbAvdTarget.SelectedIndex > 0 ? _cmbAvdTarget.SelectedItem.ToString() : null;
            SystemImageInfo image = SdkLocator.SelectBestImageForMode(_sdk.SystemImages, profile.Mode == DeviceMode.Lite);

            AvdApplyResult cfgRes = AvdManager.EnsureAndConfigureAvd(_sdk, profile, image, avdOverride);
            AppendLog(cfgRes.Message);
            if (!cfgRes.Success)
            {
                string pkg = SdkSetupService.GetRecommendedImagePackage(_sdk, profile.Mode == DeviceMode.Lite);
                DialogResult dlAns = MessageBox.Show(
                    this,
                    cfgRes.Message + "\r\n\r\nWould you like Roiddex to download and install '" + pkg + "' automatically now?",
                    "System Image Required",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);
                if (dlAns == DialogResult.Yes)
                {
                    StartSystemImageInstall(profile.Mode == DeviceMode.Lite);
                }
                return;
            }

            _isBusy = true;
            _btnStart.Enabled = false;
            _btnStop.Enabled = false;
            string avdName = cfgRes.AvdName;

            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                LaunchOutcome outcome = _controller.Launch(_sdk, profile, avdName);
                BeginInvoke((Action)delegate
                {
                    _isBusy = false;
                    AppendLog(outcome.Message);
                    if (!outcome.Started)
                    {
                        MessageBox.Show(this, outcome.Message, "Launch Failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                    RefreshTelemetry();
                });
            });
        }

        private void OnInstallImageClicked()
        {
            if (_isBusy) return;
            RefreshSdkAndAvds();
            if (_sdk == null || string.IsNullOrEmpty(_sdk.SdkRoot))
            {
                MessageBox.Show(this, "Android SDK directory was not found.", "SDK Missing", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            bool lite = _rbLite.Checked;
            string pkg = SdkSetupService.GetRecommendedImagePackage(_sdk, lite);
            DialogResult ans = MessageBox.Show(
                this,
                "Download and install Android system image:\r\n" + pkg + "\r\n\r\nTarget SDK: " + _sdk.SdkRoot + "\r\n(Requires internet connection; ~1-1.5 GB download.)",
                "Install Android System Image",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (ans == DialogResult.Yes)
            {
                StartSystemImageInstall(lite);
            }
        }

        private void StartSystemImageInstall(bool liteMode)
        {
            if (_isBusy) return;
            _isBusy = true;
            _btnStart.Enabled = false;
            _btnStop.Enabled = false;
            _btnInstallImage.Enabled = false;

            AppendLog("Starting automatic system image setup...");
            SdkEnvironment sdkSnapshot = _sdk;
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                SetupOutcome res = SdkSetupService.InstallSystemImage(sdkSnapshot, liteMode, delegate(string line)
                {
                    if (IsHandleCreated && !IsDisposed)
                    {
                        BeginInvoke((Action)delegate { AppendLog(line); });
                    }
                });

                BeginInvoke((Action)delegate
                {
                    _isBusy = false;
                    _btnInstallImage.Enabled = true;
                    AppendLog(res.Message);
                    RefreshSdkAndAvds();
                    RefreshTelemetry();
                    if (res.Success)
                    {
                        MessageBox.Show(this, res.Message + "\r\nYou can now click 'Start Android'.", "System Image Ready", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    else
                    {
                        MessageBox.Show(this, res.Message, "Setup Failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                });
            });
        }

        private void OnStopClicked()
        {
            if (_isBusy) return;
            _isBusy = true;
            _btnStart.Enabled = false;
            _btnStop.Enabled = false;
            AppendLog("Stopping emulator and freeing RAM...");

            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                StopOutcome stop = _controller.StopFully(_sdk);
                TrimAppWorkingSet();
                BeginInvoke((Action)delegate
                {
                    _isBusy = false;
                    AppendLog(stop.Message);
                    RefreshTelemetry();
                });
            });
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_controller.IsRunning)
            {
                AppendLog("Closing Roiddex: stopping running emulator to free RAM...");
                _controller.StopFully(_sdk);
            }
            _telemetryTimer.Stop();
            base.OnFormClosing(e);
        }

        private void OnEmulatorStateChanged(bool running, GpuMode gpu)
        {
            if (IsHandleCreated && !IsDisposed)
            {
                BeginInvoke((Action)delegate { RefreshTelemetry(); });
            }
        }

        private void OnControllerLog(string line)
        {
            if (IsHandleCreated && !IsDisposed)
            {
                BeginInvoke((Action)delegate { AppendLog(line); });
            }
        }

        private void AppendLog(string line)
        {
            string stamp = DateTime.Now.ToString("HH:mm:ss");
            _txtLog.AppendText("[" + stamp + "] " + line + "\r\n");
        }
    }
}
