using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace GPSplitVPN
{
    public class MainForm : Form
    {
        private readonly string _configPath;
        private readonly VpnController _controller;
        private AppConfig _config;
        private VpnSessionState _lastState = new VpnSessionState();

        // Header controls
        private Label _lblStatusBadge;
        private Label _lblStatusDetail;
        private Button _btnToggle;

        // Metrics bar controls
        private Label _lblVpnIpVal;
        private Label _lblRemainingVal;
        private Label _lblRoutesVal;

        // Tab 1: IP Whitelist Table
        private DataGridView _gridWhitelist;
        private Button _btnAddRow;
        private Button _btnRemoveRow;
        private Button _btnApplyWhitelist;

        // Tab 2: Login & Settings
        private TabPage _tabLogin;
        private TableLayoutPanel _loginForm;
        private TextBox _txtPortal;
        private TextBox _txtEmail;
        private TextBox _txtUsername;
        private TextBox _txtPassword;
        private CheckBox _chkShowPass;
        private CheckBox _chkAutoReconnect;
        private CheckBox _chkCookie;
        private NumericUpDown _numMaxRetries;
        private Button _btnSaveLogin;
        private Button _btnClearCookie;

        // Tab 3: Log
        private TextBox _txtLog;

        // Footer controls
        private Label _lblFooterLeft;
        private Label _lblFooterRight;

        private Timer _uiTimer;
        private readonly Queue<string> _logBuffer = new Queue<string>();
        private const int MaxLogLines = 300;

        // System Tray
        private NotifyIcon _trayIcon;
        private ContextMenuStrip _trayMenu;
        private ToolStripMenuItem _trayStatusItem;
        private ToolStripMenuItem _trayToggleItem;
        private Icon _trayIconGray;
        private Icon _trayIconGreen;
        private Icon _trayIconAmber;
        private Icon _trayIconRed;
        private ConnectionStatus? _lastTrayStatus;
        private bool _trayHintShown;
        private bool _handlingTrayTransition;

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool DestroyIcon(IntPtr handle);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        public MainForm()
        {
            _configPath = ConfigStore.GetConfigPath();
            _config = ConfigStore.Load(_configPath);
            _controller = new VpnController();

            InitializeUi();
            InitializeTrayIcon();
            LoadConfigToUi();

            _controller.StateChanged += OnControllerStateChanged;
            _controller.LogMessage += OnControllerLogMessage;
            _controller.FatalAuthError += OnControllerFatalAuthError;

            SystemEvents.PowerModeChanged += OnPowerModeChanged;

            _uiTimer = new Timer();
            _uiTimer.Interval = 1000;
            _uiTimer.Tick += OnUiTimerTick;
            _uiTimer.Start();

            RefreshFooterStatus();
            RefreshStatusDisplay();
        }

        private void InitializeUi()
        {
            Text = "GP Split VPN";
            AutoScaleMode = AutoScaleMode.Font;
            Font = new Font("Segoe UI", 9F, FontStyle.Regular);
            ClientSize = new Size(540, 585);
            MinimumSize = new Size(500, 565);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(241, 245, 249);
            FormBorderStyle = FormBorderStyle.Sizable;

            try
            {
                Icon appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (appIcon != null)
                {
                    Icon = appIcon;
                }
            }
            catch { }

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.RowCount = 4;
            root.Margin = new Padding(0);
            root.Padding = new Padding(0);
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // Header
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // Metrics bar
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F)); // Tabs
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // Footer

            // =================================================================
            // ROW 0: Header Banner (Dark Slate-Navy) with Prominent Connect Btn
            // =================================================================
            Panel headerPanel = new Panel();
            headerPanel.Dock = DockStyle.Fill;
            headerPanel.AutoSize = true;
            headerPanel.BackColor = Color.FromArgb(15, 23, 42);
            headerPanel.Padding = new Padding(16, 14, 16, 14);
            headerPanel.Margin = new Padding(0);

            TableLayoutPanel headerGrid = new TableLayoutPanel();
            headerGrid.Dock = DockStyle.Fill;
            headerGrid.AutoSize = true;
            headerGrid.ColumnCount = 2;
            headerGrid.RowCount = 1;
            headerGrid.Margin = new Padding(0);
            headerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            headerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            headerGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            TableLayoutPanel statusStack = new TableLayoutPanel();
            statusStack.Dock = DockStyle.Fill;
            statusStack.AutoSize = true;
            statusStack.ColumnCount = 1;
            statusStack.RowCount = 2;
            statusStack.Margin = new Padding(0, 0, 12, 0);
            statusStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            statusStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            statusStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            _lblStatusBadge = new Label();
            _lblStatusBadge.Text = "● Disconnected";
            _lblStatusBadge.AutoSize = true;
            _lblStatusBadge.Font = new Font("Segoe UI Semibold", 11.5F, FontStyle.Bold);
            _lblStatusBadge.ForeColor = Color.FromArgb(148, 163, 184);
            _lblStatusBadge.Margin = new Padding(0, 0, 0, 2);

            _lblStatusDetail = new Label();
            _lblStatusDetail.Text = "Siap disambungkan";
            _lblStatusDetail.AutoSize = true;
            _lblStatusDetail.Font = new Font("Segoe UI", 8.5F);
            _lblStatusDetail.ForeColor = Color.FromArgb(203, 213, 225);
            _lblStatusDetail.Margin = new Padding(2, 0, 0, 0);

            statusStack.Controls.Add(_lblStatusBadge, 0, 0);
            statusStack.Controls.Add(_lblStatusDetail, 0, 1);

            _btnToggle = new Button();
            _btnToggle.Text = "Connect";
            _btnToggle.Font = new Font("Segoe UI Semibold", 9.5F, FontStyle.Bold);
            _btnToggle.Size = new Size(128, 38);
            _btnToggle.MinimumSize = new Size(120, 36);
            _btnToggle.Anchor = AnchorStyles.Right;
            _btnToggle.BackColor = Color.FromArgb(37, 99, 235);
            _btnToggle.ForeColor = Color.White;
            _btnToggle.FlatStyle = FlatStyle.Flat;
            _btnToggle.FlatAppearance.BorderSize = 0;
            _btnToggle.Cursor = Cursors.Hand;
            _btnToggle.Margin = new Padding(0, 2, 0, 2);
            _btnToggle.Click += OnToggleConnectClick;

            headerGrid.Controls.Add(statusStack, 0, 0);
            headerGrid.Controls.Add(_btnToggle, 1, 0);
            headerPanel.Controls.Add(headerGrid);

            // =================================================================
            // ROW 1: Metrics Strip (3 clean auto-sized columns, NO Gateway)
            // =================================================================
            Panel metricsWrap = new Panel();
            metricsWrap.Dock = DockStyle.Fill;
            metricsWrap.AutoSize = true;
            metricsWrap.BackColor = Color.White;
            metricsWrap.Padding = new Padding(14, 10, 14, 10);
            metricsWrap.Margin = new Padding(0);

            TableLayoutPanel metricsGrid = new TableLayoutPanel();
            metricsGrid.Dock = DockStyle.Fill;
            metricsGrid.AutoSize = true;
            metricsGrid.ColumnCount = 3;
            metricsGrid.RowCount = 1;
            metricsGrid.Margin = new Padding(0);
            metricsGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36F));
            metricsGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38F));
            metricsGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 26F));
            metricsGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            metricsGrid.Controls.Add(CreateMetricCard("VPN IP / MODE", out _lblVpnIpVal), 0, 0);
            metricsGrid.Controls.Add(CreateMetricCard("SISA SESI", out _lblRemainingVal), 1, 0);
            metricsGrid.Controls.Add(CreateMetricCard("WHITELIST VPN", out _lblRoutesVal), 2, 0);
            metricsWrap.Controls.Add(metricsGrid);

            Panel metricsDivider = new Panel();
            metricsDivider.Dock = DockStyle.Bottom;
            metricsDivider.Height = 1;
            metricsDivider.BackColor = Color.FromArgb(226, 232, 240);
            metricsWrap.Controls.Add(metricsDivider);

            // =================================================================
            // ROW 2: Tabbed Workspace
            // =================================================================
            Panel bodyWrap = new Panel();
            bodyWrap.Dock = DockStyle.Fill;
            bodyWrap.Padding = new Padding(12, 10, 12, 8);
            bodyWrap.Margin = new Padding(0);

            TabControl tabs = new TabControl();
            tabs.Dock = DockStyle.Fill;
            tabs.Padding = new Point(12, 5);

            tabs.TabPages.Add(BuildWhitelistTab());
            tabs.TabPages.Add(BuildLoginTab());
            tabs.TabPages.Add(BuildLogTab());

            bodyWrap.Controls.Add(tabs);

            // =================================================================
            // ROW 3: Clean Status Footer
            // =================================================================
            Panel footerPanel = new Panel();
            footerPanel.Dock = DockStyle.Fill;
            footerPanel.AutoSize = true;
            footerPanel.BackColor = Color.White;
            footerPanel.Padding = new Padding(14, 7, 14, 7);
            footerPanel.Margin = new Padding(0);

            Panel footerTopBorder = new Panel();
            footerTopBorder.Dock = DockStyle.Top;
            footerTopBorder.Height = 1;
            footerTopBorder.BackColor = Color.FromArgb(226, 232, 240);

            TableLayoutPanel footerGrid = new TableLayoutPanel();
            footerGrid.Dock = DockStyle.Fill;
            footerGrid.AutoSize = true;
            footerGrid.ColumnCount = 2;
            footerGrid.RowCount = 1;
            footerGrid.Margin = new Padding(0);
            footerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55F));
            footerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45F));
            footerGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            _lblFooterLeft = new Label();
            _lblFooterLeft.AutoSize = true;
            _lblFooterLeft.Font = new Font("Segoe UI", 8F);
            _lblFooterLeft.ForeColor = Color.FromArgb(71, 85, 105);
            _lblFooterLeft.Dock = DockStyle.Left;

            _lblFooterRight = new Label();
            _lblFooterRight.AutoSize = true;
            _lblFooterRight.Font = new Font("Segoe UI", 8F);
            _lblFooterRight.ForeColor = Color.FromArgb(71, 85, 105);
            _lblFooterRight.Anchor = AnchorStyles.Right;
            _lblFooterRight.TextAlign = ContentAlignment.MiddleRight;

            footerGrid.Controls.Add(_lblFooterLeft, 0, 0);
            footerGrid.Controls.Add(_lblFooterRight, 1, 0);
            footerPanel.Controls.Add(footerGrid);
            footerPanel.Controls.Add(footerTopBorder);

            root.Controls.Add(headerPanel, 0, 0);
            root.Controls.Add(metricsWrap, 0, 1);
            root.Controls.Add(bodyWrap, 0, 2);
            root.Controls.Add(footerPanel, 0, 3);

            Controls.Add(root);
        }

        private TableLayoutPanel CreateMetricCard(string title, out Label valueLabel)
        {
            TableLayoutPanel card = new TableLayoutPanel();
            card.Dock = DockStyle.Fill;
            card.AutoSize = true;
            card.ColumnCount = 1;
            card.RowCount = 2;
            card.Margin = new Padding(0, 0, 8, 0);
            card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            card.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            card.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            Label lblTitle = new Label();
            lblTitle.Text = title;
            lblTitle.AutoSize = true;
            lblTitle.Font = new Font("Segoe UI Semibold", 7.25F, FontStyle.Bold);
            lblTitle.ForeColor = Color.FromArgb(100, 116, 139);
            lblTitle.Margin = new Padding(0, 0, 0, 2);

            valueLabel = new Label();
            valueLabel.Text = "-";
            valueLabel.AutoSize = true;
            valueLabel.Font = new Font("Segoe UI Semibold", 8.75F, FontStyle.Bold);
            valueLabel.ForeColor = Color.FromArgb(15, 23, 42);
            valueLabel.Margin = new Padding(0);

            card.Controls.Add(lblTitle, 0, 0);
            card.Controls.Add(valueLabel, 0, 1);
            return card;
        }

        private TabPage BuildWhitelistTab()
        {
            TabPage tab = new TabPage("IP Whitelist");
            tab.BackColor = Color.White;
            tab.Padding = new Padding(12);

            TableLayoutPanel layout = new TableLayoutPanel();
            layout.Dock = DockStyle.Fill;
            layout.ColumnCount = 1;
            layout.RowCount = 3;
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            Label lblHint = new Label();
            lblHint.Text = "Hanya IP / CIDR di tabel ini yang dilewatkan VPN. Trafik lainnya langsung direct.";
            lblHint.AutoSize = true;
            lblHint.MaximumSize = new Size(460, 0);
            lblHint.ForeColor = Color.FromArgb(71, 85, 105);
            lblHint.Font = new Font("Segoe UI", 8.5F);
            lblHint.Margin = new Padding(0, 0, 0, 8);

            _gridWhitelist = new DataGridView();
            _gridWhitelist.Dock = DockStyle.Fill;
            _gridWhitelist.AllowUserToAddRows = false;
            _gridWhitelist.AllowUserToDeleteRows = true;
            _gridWhitelist.AllowUserToResizeRows = false;
            _gridWhitelist.RowHeadersVisible = false;
            _gridWhitelist.MultiSelect = false;
            _gridWhitelist.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _gridWhitelist.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            _gridWhitelist.BackgroundColor = Color.White;
            _gridWhitelist.BorderStyle = BorderStyle.FixedSingle;
            _gridWhitelist.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            _gridWhitelist.GridColor = Color.FromArgb(226, 232, 240);
            _gridWhitelist.EnableHeadersVisualStyles = false;
            _gridWhitelist.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
            _gridWhitelist.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            _gridWhitelist.ColumnHeadersHeight = 30;
            _gridWhitelist.RowTemplate.Height = 28;
            _gridWhitelist.Margin = new Padding(0, 0, 0, 10);

            _gridWhitelist.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(241, 245, 249);
            _gridWhitelist.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(51, 65, 85);
            _gridWhitelist.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI Semibold", 8.5F, FontStyle.Bold);
            _gridWhitelist.ColumnHeadersDefaultCellStyle.Padding = new Padding(6, 4, 6, 4);

            _gridWhitelist.DefaultCellStyle.BackColor = Color.White;
            _gridWhitelist.DefaultCellStyle.ForeColor = Color.FromArgb(15, 23, 42);
            _gridWhitelist.DefaultCellStyle.SelectionBackColor = Color.FromArgb(219, 234, 254);
            _gridWhitelist.DefaultCellStyle.SelectionForeColor = Color.FromArgb(15, 23, 42);
            _gridWhitelist.DefaultCellStyle.Padding = new Padding(6, 3, 6, 3);
            _gridWhitelist.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(248, 250, 252);

            DataGridViewTextBoxColumn colIp = new DataGridViewTextBoxColumn();
            colIp.Name = "Ip";
            colIp.HeaderText = "IP / CIDR *";
            colIp.FillWeight = 44F;
            colIp.DefaultCellStyle.Font = new Font("Consolas", 9.25F);

            DataGridViewTextBoxColumn colNote = new DataGridViewTextBoxColumn();
            colNote.Name = "Note";
            colNote.HeaderText = "Catatan (Opsional)";
            colNote.FillWeight = 56F;
            colNote.DefaultCellStyle.Font = new Font("Segoe UI", 8.75F);

            _gridWhitelist.Columns.Add(colIp);
            _gridWhitelist.Columns.Add(colNote);

            FlowLayoutPanel btnBar = new FlowLayoutPanel();
            btnBar.Dock = DockStyle.Fill;
            btnBar.AutoSize = true;
            btnBar.FlowDirection = FlowDirection.LeftToRight;
            btnBar.WrapContents = true;
            btnBar.Margin = new Padding(0);

            _btnAddRow = CreateSecondaryButton("+ Tambah IP", 104);
            _btnAddRow.Click += OnAddWhitelistRowClick;

            _btnRemoveRow = CreateSecondaryButton("Hapus Baris", 98);
            _btnRemoveRow.Click += OnRemoveWhitelistRowClick;

            _btnApplyWhitelist = CreatePrimaryButton("Simpan && Terapkan", 156, Color.FromArgb(15, 118, 110));
            _btnApplyWhitelist.Click += OnApplyWhitelistClick;

            btnBar.Controls.Add(_btnAddRow);
            btnBar.Controls.Add(_btnRemoveRow);
            btnBar.Controls.Add(_btnApplyWhitelist);

            layout.Controls.Add(lblHint, 0, 0);
            layout.Controls.Add(_gridWhitelist, 0, 1);
            layout.Controls.Add(btnBar, 0, 2);

            tab.Controls.Add(layout);
            return tab;
        }

        private TabPage BuildLoginTab()
        {
            TabPage tab = new TabPage("Login & Pengaturan");
            tab.BackColor = Color.White;
            tab.Padding = new Padding(14, 12, 14, 12);

            TableLayoutPanel form = new TableLayoutPanel();
            form.Dock = DockStyle.Top;
            form.AutoSize = true;
            form.ColumnCount = 1;
            form.RowCount = 10;
            form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            for (int r = 0; r < 10; r++)
            {
                form.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            }

            int row = 0;
            _txtPortal = AddFormField(form, "Portal URL (contoh: vpn.company.com)", ref row);
            _txtEmail = AddFormField(form, "Email (Entra ID / Microsoft)", ref row);
            _txtUsername = AddFormField(form, "Username (ID Login)", ref row);

            // Password caption + Show toggle on one clean row
            TableLayoutPanel passHeader = new TableLayoutPanel();
            passHeader.Dock = DockStyle.Fill;
            passHeader.AutoSize = true;
            passHeader.ColumnCount = 2;
            passHeader.RowCount = 1;
            passHeader.Margin = new Padding(0, 2, 0, 2);
            passHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            passHeader.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            passHeader.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            Label lblPass = new Label();
            lblPass.Text = "Password (terenkripsi Windows DPAPI)";
            lblPass.AutoSize = true;
            lblPass.Font = new Font("Segoe UI Semibold", 8.25F, FontStyle.Bold);
            lblPass.ForeColor = Color.FromArgb(51, 65, 85);
            lblPass.Margin = new Padding(0, 2, 0, 0);

            _chkShowPass = new CheckBox();
            _chkShowPass.Text = "Tampilkan";
            _chkShowPass.AutoSize = true;
            _chkShowPass.Font = new Font("Segoe UI", 8.25F);
            _chkShowPass.ForeColor = Color.FromArgb(71, 85, 105);
            _chkShowPass.Anchor = AnchorStyles.Right;
            _chkShowPass.Margin = new Padding(0);
            _chkShowPass.CheckedChanged += delegate
            {
                _txtPassword.UseSystemPasswordChar = !_chkShowPass.Checked;
            };

            passHeader.Controls.Add(lblPass, 0, 0);
            passHeader.Controls.Add(_chkShowPass, 1, 0);
            form.Controls.Add(passHeader, 0, row++);

            _txtPassword = new TextBox();
            _txtPassword.Dock = DockStyle.Fill;
            _txtPassword.Font = new Font("Segoe UI", 9.25F);
            _txtPassword.BorderStyle = BorderStyle.FixedSingle;
            _txtPassword.UseSystemPasswordChar = true;
            _txtPassword.Margin = new Padding(0, 0, 0, 10);
            form.Controls.Add(_txtPassword, 0, row++);

            FlowLayoutPanel optsPanel = new FlowLayoutPanel();
            optsPanel.Dock = DockStyle.Fill;
            optsPanel.AutoSize = true;
            optsPanel.FlowDirection = FlowDirection.TopDown;
            optsPanel.WrapContents = false;
            optsPanel.Margin = new Padding(0, 0, 0, 10);

            _chkCookie = new CheckBox();
            _chkCookie.Text = "Pakai Cookie Cache (login SAML otomatis bila expired)";
            _chkCookie.AutoSize = true;
            _chkCookie.Margin = new Padding(0, 0, 0, 4);
            _chkCookie.CheckedChanged += OnRuntimeOptionChanged;

            _chkAutoReconnect = new CheckBox();
            _chkAutoReconnect.Text = "Auto-reconnect bila putus";
            _chkAutoReconnect.AutoSize = true;
            _chkAutoReconnect.Margin = new Padding(0, 3, 12, 0);
            _chkAutoReconnect.CheckedChanged += OnRuntimeOptionChanged;

            Label lblMaxRetry = new Label();
            lblMaxRetry.Text = "Maks. Retry:";
            lblMaxRetry.AutoSize = true;
            lblMaxRetry.Font = new Font("Segoe UI", 8.5F);
            lblMaxRetry.ForeColor = Color.FromArgb(51, 65, 85);
            lblMaxRetry.Margin = new Padding(0, 4, 4, 0);

            _numMaxRetries = new NumericUpDown();
            _numMaxRetries.Minimum = 0;
            _numMaxRetries.Maximum = 999;
            _numMaxRetries.Value = 10;
            _numMaxRetries.Width = 56;
            _numMaxRetries.Font = new Font("Segoe UI", 8.75F);
            _numMaxRetries.Margin = new Padding(0, 1, 6, 0);
            _numMaxRetries.ValueChanged += OnRuntimeOptionChanged;

            Label lblRetryHint = new Label();
            lblRetryHint.Text = "(0 = tanpa batas)";
            lblRetryHint.AutoSize = true;
            lblRetryHint.Font = new Font("Segoe UI", 8F);
            lblRetryHint.ForeColor = Color.FromArgb(100, 116, 139);
            lblRetryHint.Margin = new Padding(0, 5, 0, 0);

            FlowLayoutPanel reconnectRow = new FlowLayoutPanel();
            reconnectRow.AutoSize = true;
            reconnectRow.FlowDirection = FlowDirection.LeftToRight;
            reconnectRow.WrapContents = true;
            reconnectRow.Margin = new Padding(0);
            reconnectRow.Controls.Add(_chkAutoReconnect);
            reconnectRow.Controls.Add(lblMaxRetry);
            reconnectRow.Controls.Add(_numMaxRetries);
            reconnectRow.Controls.Add(lblRetryHint);

            optsPanel.Controls.Add(_chkCookie);
            optsPanel.Controls.Add(reconnectRow);
            form.Controls.Add(optsPanel, 0, row++);

            FlowLayoutPanel actionRow = new FlowLayoutPanel();
            actionRow.Dock = DockStyle.Fill;
            actionRow.AutoSize = true;
            actionRow.FlowDirection = FlowDirection.LeftToRight;
            actionRow.WrapContents = true;
            actionRow.Margin = new Padding(0, 2, 0, 0);

            _btnSaveLogin = CreatePrimaryButton("Simpan Pengaturan", 152, Color.FromArgb(15, 118, 110));
            _btnSaveLogin.Click += OnSaveLoginClick;

            _btnClearCookie = CreateSecondaryButton("Hapus Cookie", 112);
            _btnClearCookie.Click += OnClearCookieClick;

            actionRow.Controls.Add(_btnClearCookie);
            actionRow.Controls.Add(_btnSaveLogin);
            form.Controls.Add(actionRow, 0, row++);

            _tabLogin = tab;
            _loginForm = form;
            tab.Controls.Add(form);
            return tab;
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            FitWindowHeightToLoginTab();
        }

        private void FitWindowHeightToLoginTab()
        {
            if (_tabLogin == null || _loginForm == null) return;
            PerformLayout();
            int availW = _tabLogin.ClientSize.Width - _tabLogin.Padding.Horizontal;
            if (availW <= 0) availW = 480;
            Size pref = _loginForm.GetPreferredSize(new Size(availW, 0));
            int gap = (int)Math.Round(Font.GetHeight() * 1.1f);
            int desiredTabH = pref.Height + _tabLogin.Padding.Vertical + gap;
            int currentTabH = _tabLogin.ClientSize.Height;
            int delta = desiredTabH - currentTabH;
            if (delta != 0)
            {
                ClientSize = new Size(ClientSize.Width, ClientSize.Height + delta);
                MinimumSize = new Size(MinimumSize.Width, Size.Height);
            }
        }

        private TabPage BuildLogTab()
        {
            TabPage tab = new TabPage("Log");
            tab.BackColor = Color.White;
            tab.Padding = new Padding(10);

            TableLayoutPanel layout = new TableLayoutPanel();
            layout.Dock = DockStyle.Fill;
            layout.ColumnCount = 1;
            layout.RowCount = 2;
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            _txtLog = new TextBox();
            _txtLog.Dock = DockStyle.Fill;
            _txtLog.Multiline = true;
            _txtLog.ReadOnly = true;
            _txtLog.ScrollBars = ScrollBars.Vertical;
            _txtLog.BackColor = Color.FromArgb(15, 23, 42);
            _txtLog.ForeColor = Color.FromArgb(226, 232, 240);
            _txtLog.Font = new Font("Consolas", 8.5F);
            _txtLog.BorderStyle = BorderStyle.FixedSingle;
            _txtLog.Margin = new Padding(0, 0, 0, 8);

            TableLayoutPanel bottomBar = new TableLayoutPanel();
            bottomBar.Dock = DockStyle.Fill;
            bottomBar.AutoSize = true;
            bottomBar.ColumnCount = 2;
            bottomBar.RowCount = 1;
            bottomBar.Margin = new Padding(0);
            bottomBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bottomBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            bottomBar.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            FlowLayoutPanel btnBar = new FlowLayoutPanel();
            btnBar.AutoSize = true;
            btnBar.FlowDirection = FlowDirection.LeftToRight;
            btnBar.WrapContents = false;
            btnBar.Margin = new Padding(0);

            Button btnCopy = CreateSecondaryButton("Copy Log", 96);
            btnCopy.Click += delegate
            {
                if (!string.IsNullOrEmpty(_txtLog.Text))
                {
                    Clipboard.SetText(_txtLog.Text);
                }
            };

            Button btnClear = CreateSecondaryButton("Bersihkan", 96);
            btnClear.Click += delegate
            {
                _logBuffer.Clear();
                _txtLog.Clear();
            };

            btnBar.Controls.Add(btnCopy);
            btnBar.Controls.Add(btnClear);

            Label lblCredit = new Label();
            lblCredit.Text = "zulfik@2026";
            lblCredit.AutoSize = true;
            lblCredit.Font = new Font("Segoe UI", 8F, FontStyle.Regular);
            lblCredit.ForeColor = Color.FromArgb(203, 213, 225);
            lblCredit.Anchor = AnchorStyles.Right;
            lblCredit.Margin = new Padding(0, 8, 2, 0);

            bottomBar.Controls.Add(btnBar, 0, 0);
            bottomBar.Controls.Add(lblCredit, 1, 0);

            layout.Controls.Add(_txtLog, 0, 0);
            layout.Controls.Add(bottomBar, 0, 1);

            tab.Controls.Add(layout);
            return tab;
        }

        private TextBox AddFormField(TableLayoutPanel parent, string caption, ref int row)
        {
            Label lbl = new Label();
            lbl.Text = caption;
            lbl.AutoSize = true;
            lbl.Font = new Font("Segoe UI Semibold", 8.25F, FontStyle.Bold);
            lbl.ForeColor = Color.FromArgb(51, 65, 85);
            lbl.Margin = new Padding(0, 2, 0, 3);
            parent.Controls.Add(lbl, 0, row++);

            TextBox tb = new TextBox();
            tb.Dock = DockStyle.Fill;
            tb.Font = new Font("Segoe UI", 9.25F);
            tb.BorderStyle = BorderStyle.FixedSingle;
            tb.Margin = new Padding(0, 0, 0, 8);
            parent.Controls.Add(tb, 0, row++);
            return tb;
        }

        private Button CreatePrimaryButton(string text, int width, Color bg)
        {
            Button btn = new Button();
            btn.Text = text;
            btn.Size = new Size(width, 32);
            btn.Font = new Font("Segoe UI Semibold", 8.75F, FontStyle.Bold);
            btn.BackColor = bg;
            btn.ForeColor = Color.White;
            btn.FlatStyle = FlatStyle.Flat;
            btn.FlatAppearance.BorderSize = 0;
            btn.Cursor = Cursors.Hand;
            btn.Margin = new Padding(0, 0, 8, 0);
            return btn;
        }

        private Button CreateSecondaryButton(string text, int width)
        {
            Button btn = new Button();
            btn.Text = text;
            btn.Size = new Size(width, 32);
            btn.Font = new Font("Segoe UI", 8.75F);
            btn.BackColor = Color.FromArgb(248, 250, 252);
            btn.ForeColor = Color.FromArgb(30, 41, 59);
            btn.FlatStyle = FlatStyle.Flat;
            btn.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
            btn.FlatAppearance.BorderSize = 1;
            btn.Cursor = Cursors.Hand;
            btn.Margin = new Padding(0, 0, 8, 0);
            return btn;
        }

        private void LoadConfigToUi()
        {
            _txtPortal.Text = _config.PortalUrl;
            _txtEmail.Text = _config.Email;
            _txtUsername.Text = _config.Username;
            _txtPassword.Text = ConfigStore.DecryptPassword(_config.PasswordDpapi);
            _chkCookie.Checked = _config.UseCookieCache;
            _chkAutoReconnect.Checked = _config.AutoReconnect;
            int mr = _config.MaxRetries < 0 ? 10 : (_config.MaxRetries > 999 ? 999 : _config.MaxRetries);
            _numMaxRetries.Value = mr;
            _numMaxRetries.Enabled = _chkAutoReconnect.Checked;

            _gridWhitelist.Rows.Clear();
            if (_config.WhitelistEntries != null)
            {
                for (int i = 0; i < _config.WhitelistEntries.Count; i++)
                {
                    WhitelistEntry entry = _config.WhitelistEntries[i];
                    _gridWhitelist.Rows.Add(entry.Ip ?? "", entry.Note ?? "");
                }
            }
        }

        private List<WhitelistEntry> ReadGridEntries()
        {
            _gridWhitelist.EndEdit();
            List<WhitelistEntry> entries = new List<WhitelistEntry>();
            for (int i = 0; i < _gridWhitelist.Rows.Count; i++)
            {
                DataGridViewRow r = _gridWhitelist.Rows[i];
                if (r.IsNewRow) continue;
                string ip = r.Cells["Ip"].Value == null ? "" : Convert.ToString(r.Cells["Ip"].Value).Trim();
                string note = r.Cells["Note"].Value == null ? "" : Convert.ToString(r.Cells["Note"].Value).Trim();
                entries.Add(new WhitelistEntry(ip, note));
            }
            return entries;
        }

        private bool ReadUiToConfig(out WhitelistParseResult parsed)
        {
            List<WhitelistEntry> rawEntries = ReadGridEntries();
            parsed = WhitelistParser.ParseEntries(rawEntries);
            if (parsed.Errors.Count > 0)
            {
                MessageBox.Show(
                    "Periksa kembali tabel IP Whitelist:\r\n- " + string.Join("\r\n- ", parsed.Errors) +
                    "\r\n\r\nContoh IP valid: 10.0.0.10 atau 10.0.0.0/16",
                    "Whitelist Tidak Valid",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return false;
            }

            _config.PortalUrl = string.IsNullOrWhiteSpace(_txtPortal.Text)
                ? AppConfig.DefaultPortal : _txtPortal.Text.Trim();
            if (string.IsNullOrWhiteSpace(_config.Gateway))
            {
                _config.Gateway = AppConfig.DefaultGateway;
            }
            _config.Email = (_txtEmail.Text ?? "").Trim();
            _config.Username = (_txtUsername.Text ?? "").Trim();
            _config.PasswordDpapi = ConfigStore.EncryptPassword(_txtPassword.Text ?? "");
            _config.UseCookieCache = _chkCookie.Checked;
            _config.AutoReconnect = _chkAutoReconnect.Checked;
            _config.MaxRetries = (int)_numMaxRetries.Value;
            _config.WhitelistEntries = parsed.CleanEntries;

            try
            {
                ConfigStore.Save(_configPath, _config);
            }
            catch (Exception ex)
            {
                AppendLog("Peringatan: gagal menyimpan config: " + ex.Message);
            }
            return true;
        }

        private void OnAddWhitelistRowClick(object sender, EventArgs e)
        {
            int idx = _gridWhitelist.Rows.Add("", "");
            _gridWhitelist.ClearSelection();
            _gridWhitelist.Rows[idx].Selected = true;
            _gridWhitelist.CurrentCell = _gridWhitelist.Rows[idx].Cells["Ip"];
            _gridWhitelist.BeginEdit(true);
        }

        private void OnRemoveWhitelistRowClick(object sender, EventArgs e)
        {
            if (_gridWhitelist.SelectedRows.Count == 0)
            {
                if (_gridWhitelist.CurrentRow != null && !_gridWhitelist.CurrentRow.IsNewRow)
                {
                    _gridWhitelist.Rows.Remove(_gridWhitelist.CurrentRow);
                }
                return;
            }
            foreach (DataGridViewRow r in _gridWhitelist.SelectedRows)
            {
                if (!r.IsNewRow)
                {
                    _gridWhitelist.Rows.Remove(r);
                }
            }
        }

        private void OnRuntimeOptionChanged(object sender, EventArgs e)
        {
            if (_numMaxRetries != null && _chkAutoReconnect != null)
            {
                _numMaxRetries.Enabled = _chkAutoReconnect.Checked;
                _controller.UpdateRuntimeOptions(_chkAutoReconnect.Checked, _chkCookie.Checked, (int)_numMaxRetries.Value);
            }
            RefreshFooterStatus();
        }

        private void OnToggleConnectClick(object sender, EventArgs e)
        {
            if (_controller.IsRunning)
            {
                _btnToggle.Enabled = false;
                _btnToggle.Text = "Stopping...";
                _controller.Stop();
                return;
            }

            WhitelistParseResult parsed;
            if (!ReadUiToConfig(out parsed))
            {
                return;
            }

            string gpExe = NetworkManager.FindGpClientExe();
            if (string.IsNullOrEmpty(gpExe))
            {
                string arch = NetworkManager.GetNativeOsArch();
                MessageBox.Show(
                    "gpclient.exe tidak ditemukan untuk arsitektur Windows ini (" + arch + ").\r\n" +
                    "Pastikan folder portable diekstrak lengkap beserta subfolder bin\\" + arch + "\\ di sebelah GP-Split-VPN.exe.",
                    "Engine VPN Tidak Ditemukan",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return;
            }

            if (string.IsNullOrWhiteSpace(_config.PortalUrl))
            {
                MessageBox.Show(
                    "Portal URL belum diisi. Isi Portal URL terlebih dahulu di tab 'Login & Pengaturan' (contoh: vpn.company.com).",
                    "Portal URL Belum Diisi",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            if (parsed.ValidCidrs.Count == 0)
            {
                DialogResult dr = MessageBox.Show(
                    "Tabel IP Whitelist kosong, sehingga tidak ada IP yang akan melewati VPN.\r\nTetap sambungkan?",
                    "Whitelist Kosong",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);
                if (dr != DialogResult.Yes) return;
            }

            if ((!_config.UseCookieCache || !NetworkManager.HasCookieCache())
                && (string.IsNullOrWhiteSpace(_config.Username) || string.IsNullOrEmpty(_txtPassword.Text)))
            {
                MessageBox.Show(
                    "Cookie belum ada (atau Cookie Cache nonaktif). Isi Username & Password dulu di tab 'Login & Pengaturan'.",
                    "Kredensial Belum Diisi",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            _controller.Start(_config, parsed.ValidCidrs);
        }

        private void OnApplyWhitelistClick(object sender, EventArgs e)
        {
            WhitelistParseResult parsed;
            if (!ReadUiToConfig(out parsed))
            {
                return;
            }

            // Refresh clean rows in table (removes any blank rows)
            _gridWhitelist.Rows.Clear();
            for (int i = 0; i < parsed.CleanEntries.Count; i++)
            {
                _gridWhitelist.Rows.Add(parsed.CleanEntries[i].Ip, parsed.CleanEntries[i].Note);
            }

            AppendLog(string.Format("Whitelist disimpan ({0} IP/CIDR).", parsed.ValidCidrs.Count));
            if (_lastState.Status == ConnectionStatus.Connected)
            {
                _controller.UpdateWhitelistLive(parsed.ValidCidrs);
                MessageBox.Show(
                    string.Format("Whitelist ({0} IP/CIDR) tersimpan dan langsung diterapkan ke VPN aktif.", parsed.ValidCidrs.Count),
                    "Rute Diperbarui",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
            else
            {
                MessageBox.Show(
                    string.Format("Whitelist ({0} IP/CIDR) tersimpan.", parsed.ValidCidrs.Count),
                    "Tersimpan",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
            RefreshStatusDisplay();
        }

        private void OnSaveLoginClick(object sender, EventArgs e)
        {
            WhitelistParseResult parsed;
            if (!ReadUiToConfig(out parsed))
            {
                return;
            }
            _controller.UpdateRuntimeOptions(_config.AutoReconnect, _config.UseCookieCache, _config.MaxRetries);
            AppendLog("Pengaturan Portal & Login tersimpan (password terenkripsi DPAPI).");
            RefreshFooterStatus();
            MessageBox.Show("Pengaturan berhasil disimpan.", "Tersimpan", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void OnClearCookieClick(object sender, EventArgs e)
        {
            bool deleted = NetworkManager.ClearCookieCache(AppendLog, "manual oleh pengguna");
            RefreshFooterStatus();
            MessageBox.Show(
                deleted ? "Cookie cache dihapus. Koneksi berikutnya akan login SAML ulang." : "Belum ada file cookie tersimpan.",
                "Cookie Cache",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume)
            {
                _controller.NotifySystemResume();
            }
        }

        private void OnControllerStateChanged(VpnSessionState state)
        {
            if (IsDisposed) return;
            try
            {
                BeginInvoke(new Action(delegate
                {
                    _lastState = state;
                    RefreshStatusDisplay();
                    RefreshFooterStatus();
                }));
            }
            catch { }
        }

        private void OnControllerLogMessage(string line)
        {
            if (IsDisposed) return;
            try
            {
                BeginInvoke(new Action(delegate
                {
                    AppendLog(line);
                }));
            }
            catch { }
        }

        private void OnControllerFatalAuthError(string errMsg)
        {
            if (IsDisposed) return;
            try
            {
                BeginInvoke(new Action(delegate
                {
                    MessageBox.Show(errMsg, "Gagal Autentikasi VPN", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }));
            }
            catch { }
        }

        private void AppendLog(string line)
        {
            _logBuffer.Enqueue(line);
            while (_logBuffer.Count > MaxLogLines)
            {
                _logBuffer.Dequeue();
            }
            _txtLog.Lines = _logBuffer.ToArray();
            _txtLog.SelectionStart = _txtLog.TextLength;
            _txtLog.ScrollToCaret();
        }

        private void OnUiTimerTick(object sender, EventArgs e)
        {
            RefreshStatusDisplay();
            RefreshFooterStatus();
        }

        private void RefreshFooterStatus()
        {
            string gpSource;
            string gpExe = NetworkManager.FindGpClientExe(out gpSource);
            bool admin = NetworkManager.IsAdministrator();
            if (!string.IsNullOrEmpty(gpExe))
            {
                string tag = string.IsNullOrEmpty(gpSource) ? "OK" : ("OK · " + gpSource);
                _lblFooterLeft.Text = string.Format("gpclient: {0}  •  {1}", tag, admin ? "Admin" : "Non-Admin");
                _lblFooterLeft.ForeColor = admin ? Color.FromArgb(21, 128, 61) : Color.FromArgb(180, 83, 9);
            }
            else
            {
                _lblFooterLeft.Text = "gpclient tidak ditemukan (bin\\" + NetworkManager.GetNativeOsArch() + ")";
                _lblFooterLeft.ForeColor = Color.FromArgb(185, 28, 28);
            }

            string autoStr = _chkAutoReconnect.Checked
                ? (_numMaxRetries.Value == 0 ? "ON (∞)" : string.Format("ON (max {0})", (int)_numMaxRetries.Value))
                : "OFF";
            string cookieStr = NetworkManager.HasCookieCache() ? "Ada" : "Kosong";
            _lblFooterRight.Text = string.Format("Reconnect: {0}  •  Cookie: {1}", autoStr, cookieStr);
        }

        private void RefreshStatusDisplay()
        {
            VpnSessionState st = _lastState;

            switch (st.Status)
            {
                case ConnectionStatus.Connected:
                    _lblStatusBadge.Text = "● Connected";
                    _lblStatusBadge.ForeColor = Color.FromArgb(52, 211, 153);
                    _btnToggle.Text = "Disconnect";
                    _btnToggle.BackColor = Color.FromArgb(220, 38, 38);
                    _btnToggle.Enabled = true;
                    break;
                case ConnectionStatus.Connecting:
                    _lblStatusBadge.Text = "● Connecting...";
                    _lblStatusBadge.ForeColor = Color.FromArgb(251, 191, 36);
                    _btnToggle.Text = "Cancel";
                    _btnToggle.BackColor = Color.FromArgb(71, 85, 105);
                    _btnToggle.Enabled = true;
                    break;
                case ConnectionStatus.Reconnecting:
                    _lblStatusBadge.Text = "● Reconnecting...";
                    _lblStatusBadge.ForeColor = Color.FromArgb(251, 191, 36);
                    _btnToggle.Text = "Stop";
                    _btnToggle.BackColor = Color.FromArgb(220, 38, 38);
                    _btnToggle.Enabled = true;
                    break;
                case ConnectionStatus.AuthError:
                    _lblStatusBadge.Text = "● Auth Error";
                    _lblStatusBadge.ForeColor = Color.FromArgb(248, 113, 113);
                    _btnToggle.Text = "Connect";
                    _btnToggle.BackColor = Color.FromArgb(37, 99, 235);
                    _btnToggle.Enabled = true;
                    break;
                default:
                    _lblStatusBadge.Text = "● Disconnected";
                    _lblStatusBadge.ForeColor = Color.FromArgb(148, 163, 184);
                    _btnToggle.Text = "Connect";
                    _btnToggle.BackColor = Color.FromArgb(37, 99, 235);
                    _btnToggle.Enabled = true;
                    break;
            }

            _lblStatusDetail.Text = string.IsNullOrEmpty(st.StatusDetail) ? "Siap disambungkan" : st.StatusDetail;

            // VPN IP & Transport
            if (!string.IsNullOrEmpty(st.VpnIpv4))
            {
                string ipClean = st.VpnIpv4.Replace("/32", "");
                string mode = string.IsNullOrEmpty(st.Transport) ? "" : (" • " + ShortTransport(st.Transport));
                _lblVpnIpVal.Text = ipClean + mode;
            }
            else
            {
                _lblVpnIpVal.Text = "-";
            }

            // Remaining session countdown
            _lblRemainingVal.Text = st.Status == ConnectionStatus.Connected
                ? FormatRemainingSession(st)
                : "-";

            // Whitelist count
            int validCount = WhitelistParser.ParseEntries(ReadGridEntriesQuiet()).ValidCidrs.Count;
            if (st.Status == ConnectionStatus.Connected)
            {
                _lblRoutesVal.Text = string.Format("{0} IP aktif", st.AppliedRouteCount);
                _lblRoutesVal.ForeColor = Color.FromArgb(15, 118, 110);
            }
            else
            {
                _lblRoutesVal.Text = string.Format("{0} IP siap", validCount);
                _lblRoutesVal.ForeColor = Color.FromArgb(51, 65, 85);
            }

            UpdateTrayIconState(st);
        }

        private void InitializeTrayIcon()
        {
            _trayIconGray = CreateTrayShieldIcon(Color.FromArgb(148, 163, 184), Color.FromArgb(71, 85, 105));
            _trayIconGreen = CreateTrayShieldIcon(Color.FromArgb(34, 197, 94), Color.FromArgb(21, 128, 61));
            _trayIconAmber = CreateTrayShieldIcon(Color.FromArgb(251, 191, 36), Color.FromArgb(217, 119, 6));
            _trayIconRed = CreateTrayShieldIcon(Color.FromArgb(248, 113, 113), Color.FromArgb(185, 28, 28));

            _trayMenu = new ContextMenuStrip();

            ToolStripMenuItem openItem = new ToolStripMenuItem("Buka GP Split VPN");
            openItem.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
            openItem.Click += delegate { RestoreFromTray(); };

            _trayStatusItem = new ToolStripMenuItem("Status: Disconnected");
            _trayStatusItem.Enabled = false;

            _trayToggleItem = new ToolStripMenuItem("Connect");
            _trayToggleItem.Click += OnToggleConnectClick;

            ToolStripMenuItem exitItem = new ToolStripMenuItem("Keluar");
            exitItem.Click += delegate
            {
                RestoreFromTray();
                Close();
            };

            _trayMenu.Items.Add(openItem);
            _trayMenu.Items.Add(_trayStatusItem);
            _trayMenu.Items.Add(new ToolStripSeparator());
            _trayMenu.Items.Add(_trayToggleItem);
            _trayMenu.Items.Add(new ToolStripSeparator());
            _trayMenu.Items.Add(exitItem);

            _trayIcon = new NotifyIcon();
            _trayIcon.Icon = _trayIconGray;
            _trayIcon.Text = "GP Split VPN - Disconnected";
            _trayIcon.ContextMenuStrip = _trayMenu;
            _trayIcon.Visible = true;
            _trayIcon.MouseUp += delegate(object s, MouseEventArgs me)
            {
                if (me.Button == MouseButtons.Left)
                {
                    RestoreFromTray();
                }
            };
        }

        private static Icon CreateTrayShieldIcon(Color topColor, Color bottomColor)
        {
            const int size = 32;
            using (Bitmap bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);

                float s = size;
                using (GraphicsPath shield = new GraphicsPath())
                {
                    shield.AddBezier(s * 0.50f, s * 0.05f, s * 0.74f, s * 0.13f, s * 0.88f, s * 0.16f, s * 0.90f, s * 0.20f);
                    shield.AddBezier(s * 0.90f, s * 0.20f, s * 0.90f, s * 0.57f, s * 0.75f, s * 0.82f, s * 0.50f, s * 0.95f);
                    shield.AddBezier(s * 0.50f, s * 0.95f, s * 0.25f, s * 0.82f, s * 0.10f, s * 0.57f, s * 0.10f, s * 0.20f);
                    shield.AddBezier(s * 0.10f, s * 0.20f, s * 0.12f, s * 0.16f, s * 0.26f, s * 0.13f, s * 0.50f, s * 0.05f);
                    shield.CloseFigure();

                    using (LinearGradientBrush grad = new LinearGradientBrush(
                        new RectangleF(0, 0, s, s), topColor, bottomColor, LinearGradientMode.ForwardDiagonal))
                    {
                        g.FillPath(grad, shield);
                    }

                    using (Pen borderPen = new Pen(Color.FromArgb(220, 255, 255, 255), 1.4f))
                    {
                        g.DrawPath(borderPen, shield);
                    }
                }

                // Padlock shackle
                using (Pen shackle = new Pen(Color.White, 2.3f))
                {
                    shackle.StartCap = LineCap.Round;
                    shackle.EndCap = LineCap.Round;
                    g.DrawArc(shackle, s * 0.35f, s * 0.26f, s * 0.30f, s * 0.26f, 180f, 180f);
                    g.DrawLine(shackle, s * 0.35f, s * 0.39f, s * 0.35f, s * 0.47f);
                    g.DrawLine(shackle, s * 0.65f, s * 0.39f, s * 0.65f, s * 0.47f);
                }

                // Padlock body
                using (GraphicsPath lockBody = new GraphicsPath())
                {
                    float lx = s * 0.27f, ly = s * 0.45f, lw = s * 0.46f, lh = s * 0.30f, r = 2.4f;
                    lockBody.AddArc(lx, ly, r * 2, r * 2, 180, 90);
                    lockBody.AddArc(lx + lw - r * 2, ly, r * 2, r * 2, 270, 90);
                    lockBody.AddArc(lx + lw - r * 2, ly + lh - r * 2, r * 2, r * 2, 0, 90);
                    lockBody.AddArc(lx, ly + lh - r * 2, r * 2, r * 2, 90, 90);
                    lockBody.CloseFigure();
                    g.FillPath(Brushes.White, lockBody);
                }

                // Keyhole dot
                using (SolidBrush keyBrush = new SolidBrush(bottomColor))
                {
                    g.FillEllipse(keyBrush, s * 0.44f, s * 0.54f, s * 0.12f, s * 0.12f);
                }

                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (Icon raw = Icon.FromHandle(hIcon))
                    {
                        return (Icon)raw.Clone();
                    }
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }

        private void UpdateTrayIconState(VpnSessionState st)
        {
            if (_trayIcon == null) return;

            if (!_lastTrayStatus.HasValue || _lastTrayStatus.Value != st.Status)
            {
                _lastTrayStatus = st.Status;
                switch (st.Status)
                {
                    case ConnectionStatus.Connected:
                        _trayIcon.Icon = _trayIconGreen;
                        break;
                    case ConnectionStatus.Connecting:
                    case ConnectionStatus.Reconnecting:
                        _trayIcon.Icon = _trayIconAmber;
                        break;
                    case ConnectionStatus.AuthError:
                        _trayIcon.Icon = _trayIconRed;
                        break;
                    default:
                        _trayIcon.Icon = _trayIconGray;
                        break;
                }
            }

            string statusWord;
            string toggleWord;
            switch (st.Status)
            {
                case ConnectionStatus.Connected:
                    statusWord = "Connected";
                    toggleWord = "Disconnect";
                    break;
                case ConnectionStatus.Connecting:
                    statusWord = "Connecting...";
                    toggleWord = "Cancel";
                    break;
                case ConnectionStatus.Reconnecting:
                    statusWord = "Reconnecting...";
                    toggleWord = "Stop";
                    break;
                case ConnectionStatus.AuthError:
                    statusWord = "Auth Error";
                    toggleWord = "Connect";
                    break;
                default:
                    statusWord = "Disconnected";
                    toggleWord = "Connect";
                    break;
            }

            if (_trayStatusItem != null)
            {
                _trayStatusItem.Text = "Status: " + statusWord;
            }
            if (_trayToggleItem != null)
            {
                _trayToggleItem.Text = toggleWord;
            }

            string tip = st.Status == ConnectionStatus.Connected
                ? string.Format("GP Split VPN - Connected ({0} IP)", st.AppliedRouteCount)
                : ("GP Split VPN - " + statusWord);
            if (tip.Length > 63)
            {
                tip = tip.Substring(0, 63);
            }
            if (_trayIcon.Text != tip)
            {
                _trayIcon.Text = tip;
            }
        }

        private void MinimizeToTray()
        {
            if (_handlingTrayTransition || _trayIcon == null || IsDisposed) return;
            _handlingTrayTransition = true;
            try
            {
                if (Visible)
                {
                    Hide();
                }
                if (!_trayHintShown)
                {
                    _trayHintShown = true;
                    _trayIcon.ShowBalloonTip(2000, "GP Split VPN",
                        "Tetap berjalan di system tray. Klik ikon untuk membuka kembali.", ToolTipIcon.Info);
                }
            }
            finally
            {
                _handlingTrayTransition = false;
            }
        }

        public void RestoreFromTray()
        {
            if (_handlingTrayTransition || IsDisposed) return;
            _handlingTrayTransition = true;
            try
            {
                if (!Visible)
                {
                    Show();
                }
                if (WindowState == FormWindowState.Minimized)
                {
                    WindowState = FormWindowState.Normal;
                }
                bool prevTopMost = TopMost;
                TopMost = true;
                BringToFront();
                Activate();
                if (IsHandleCreated)
                {
                    SetForegroundWindow(Handle);
                }
                TopMost = prevTopMost;
            }
            finally
            {
                _handlingTrayTransition = false;
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (!_handlingTrayTransition && WindowState == FormWindowState.Minimized && Visible && _trayIcon != null)
            {
                BeginInvoke(new Action(MinimizeToTray));
            }
        }

        private List<WhitelistEntry> ReadGridEntriesQuiet()
        {
            List<WhitelistEntry> entries = new List<WhitelistEntry>();
            for (int i = 0; i < _gridWhitelist.Rows.Count; i++)
            {
                DataGridViewRow r = _gridWhitelist.Rows[i];
                if (r.IsNewRow) continue;
                string ip = r.Cells["Ip"].Value == null ? "" : Convert.ToString(r.Cells["Ip"].Value).Trim();
                string note = r.Cells["Note"].Value == null ? "" : Convert.ToString(r.Cells["Note"].Value).Trim();
                entries.Add(new WhitelistEntry(ip, note));
            }
            return entries;
        }

        private static string ShortTransport(string transport)
        {
            if (transport.IndexOf("ESP", StringComparison.OrdinalIgnoreCase) >= 0) return "ESP";
            if (transport.IndexOf("HTTPS", StringComparison.OrdinalIgnoreCase) >= 0) return "HTTPS";
            return transport;
        }

        public static string FormatRemainingSession(VpnSessionState st)
        {
            DateTimeOffset expiresUtc = DateTimeOffset.MinValue;
            if (st.UserExpiresUnix > 0)
            {
                expiresUtc = new DateTimeOffset(1970, 1, 1, 0, 0, 0, TimeSpan.Zero).AddSeconds(st.UserExpiresUnix);
            }
            else if (st.ConnectedAtUtc != DateTime.MinValue && st.LifetimeSecs > 0)
            {
                expiresUtc = new DateTimeOffset(st.ConnectedAtUtc, TimeSpan.Zero).AddSeconds(st.LifetimeSecs);
            }

            if (expiresUtc == DateTimeOffset.MinValue)
            {
                if (st.ConnectedAtUtc != DateTime.MinValue)
                {
                    TimeSpan up = DateTime.UtcNow - st.ConnectedAtUtc;
                    return string.Format("{0:00}:{1:00}:{2:00}", (int)up.TotalHours, up.Minutes, up.Seconds);
                }
                return "-";
            }

            TimeSpan rem = expiresUtc - DateTimeOffset.UtcNow;
            if (rem.TotalSeconds < 0) rem = TimeSpan.Zero;
            DateTime localExp = expiresUtc.ToLocalTime().DateTime;
            return string.Format("{0}j {1:00}m {2:00}d (s/d {3})",
                (int)rem.TotalHours, rem.Minutes, rem.Seconds, localExp.ToString("HH:mm"));
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_controller.IsRunning)
            {
                DialogResult dr = MessageBox.Show(
                    "VPN masih berjalan. Putuskan koneksi VPN dan tutup aplikasi?",
                    "Tutup GP Split VPN",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);
                if (dr != DialogResult.Yes)
                {
                    e.Cancel = true;
                    return;
                }
                _controller.StopAndWait(4000);
            }
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            if (_uiTimer != null)
            {
                _uiTimer.Stop();
                _uiTimer.Dispose();
            }
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
                _trayIcon = null;
            }
            if (_trayMenu != null)
            {
                _trayMenu.Dispose();
                _trayMenu = null;
            }
            if (_trayIconGray != null) { _trayIconGray.Dispose(); _trayIconGray = null; }
            if (_trayIconGreen != null) { _trayIconGreen.Dispose(); _trayIconGreen = null; }
            if (_trayIconAmber != null) { _trayIconAmber.Dispose(); _trayIconAmber = null; }
            if (_trayIconRed != null) { _trayIconRed.Dispose(); _trayIconRed = null; }
            base.OnFormClosing(e);
        }
    }
}
