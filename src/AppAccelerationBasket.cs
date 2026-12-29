using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Automation;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("应用加速箩筐")]
[assembly: AssemblyDescription("Windows 应用级代理启动与分流辅助工具")]
[assembly: AssemblyCompany("alsoup12-creator")]
[assembly: AssemblyProduct("应用加速箩筐")]
[assembly: AssemblyCopyright("Copyright © 2026 alsoup12-creator")]
[assembly: AssemblyVersion("0.1.29.0")]
[assembly: AssemblyFileVersion("0.1.29.0")]
[assembly: AssemblyInformationalVersion("0.1.29")]

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if(args.Length==1 && args[0]=="--scenes"){
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SceneWindow());
            return;
        }
        if (PackagedProxy.HandleMode(args)) return;
        if (args.Length == 1 && args[0] == "--basket-self-test")
        {
            try { PackagedProxy.Start("127.0.0.1", 15236, "HTTP", "", true); }
            catch (Exception e) { PackagedProxy.Log("probe", "selftest.error", e.GetType().Name + " " + e.Message); Environment.ExitCode = 1; }
            return;
        }
        bool createdNew;
        using (Mutex mutex = new Mutex(true, @"Local\AppAccelerationBasket.SingleInstance", out createdNew))
        {
            if (!createdNew)
            {
                MessageBox.Show("应用加速箩筐已经打开，请使用现有窗口。", "箩筐已在运行", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string directory;
            try { directory=BasketForm.UserDirectory(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)); }
            catch(Exception e) {
                MessageBox.Show("无法确认原有名单目录，已停止启动，避免创建空名单。\n"+e.Message,"箩筐数据保护");
                return;
            }
            var form=new BasketForm(directory,null,null); form.Shown+=delegate { form.EnableControl(); }; Application.Run(form);
        }
    }
}

internal sealed class ProxyProfile
{
    public string Preset { get; set; }
    public string Type { get; set; }
    public string Host { get; set; }
    public int Port { get; set; }
}

internal sealed class BasketApp
{
    public string Id { get; set; }
    public string Name { get; set; }
    public string Path { get; set; }
    public string Arguments { get; set; }
    public string WorkingDirectory { get; set; }
    public string Adapter { get; set; }
    public string Lan { get; set; }
    public bool Enabled { get; set; } public bool ManualOnly { get; set; }
}

internal sealed class SavedState
{
    public ProxyProfile Proxy { get; set; }
    public List<BasketApp> Apps { get; set; }
    public List<VpnProgram> VpnPrograms { get; set; }
    public string SelectedVpnId { get; set; }
}

internal sealed class VpnProgram
{
    public string Id { get; set; }
    public string Name { get; set; }
    public string Path { get; set; }
    public string Arguments { get; set; }
    public string WorkingDirectory { get; set; }
    public override string ToString() { return Name; }
}

internal sealed class AppCandidate
{
    public string Name { get; set; }
    public string Path { get; set; }
    public int ProcessId { get; set; }
    public override string ToString() { return Name + "  ·  PID " + ProcessId; }
}

internal sealed class DesktopAppCandidate
{
    public string Name { get; set; }
    public string ShortcutPath { get; set; }
    public string DesktopLocation { get; set; }
}

internal sealed class InstalledAppCandidate
{
    public string Key { get; set; }
    public string Name { get; set; }
    public string Path { get; set; }
    public string Arguments { get; set; }
    public string WorkingDirectory { get; set; }
    public string Source { get; set; }
    public string Compatibility { get; set; }
    public bool CanAdd { get; set; }
}

[ComImport, Guid("2E941141-7F97-4756-BA1D-9DECDE894A3D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IApplicationActivationManager
{
    [PreserveSig]
    int ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string appUserModelId,
        [MarshalAs(UnmanagedType.LPWStr)] string arguments, uint options, out uint processId);
}

[ComImport, Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")]
internal class ApplicationActivationManager { }

internal sealed partial class BasketForm : Form
{
    private const string CodexAppUserModelId = "OpenAI.Codex_2p2nqsd0c76g0!App";
    private const string ProxyRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
    private const string LocalProxyUnavailableMessage = "原来的本机代理端口不可用，已保留当前系统网络。";
    private static readonly Color Canvas = Color.FromArgb(242, 242, 238);
    private static readonly Color Paper = Color.FromArgb(252, 252, 249);
    private static readonly Color Ink = Color.FromArgb(36, 39, 37);
    private static readonly Color Muted = Color.FromArgb(92, 96, 88);
    private static readonly Color Rule = Color.FromArgb(217, 219, 211);
    private static readonly Color Instrument = Color.FromArgb(40, 45, 42);
    private static readonly Color InstrumentText = Color.FromArgb(249, 248, 241);
    private static readonly Color Signal = Color.FromArgb(240, 183, 98);
    private static readonly Color SelectedRow = Color.FromArgb(249, 237, 216);
    private readonly string stateDirectory;
    private readonly Action<string, string> eventLogger;
    private readonly string stateFile;
    private readonly string backupFile;
    private readonly string browserProfilesDirectory;

    private readonly ComboBox presetBox = new ComboBox();
    private readonly ComboBox vpnBox = new ComboBox();
    private readonly ComboBox typeBox = new ComboBox();
    private readonly TextBox hostBox = new TextBox();
    private readonly NumericUpDown portBox = new NumericUpDown();
    private readonly Label systemValue = new Label();
    private readonly Label proxyValue = new Label();
    private readonly Label countValue = new Label();
    private readonly Label systemName = new Label();
    private readonly Label proxyName = new Label();
    private readonly Label countName = new Label();
    private readonly Label feedback = new Label();
    private readonly Label subtitle = new Label();
    private readonly Label basketTitle = new Label();
    private readonly LinkLabel logsLink = new LinkLabel();
    private readonly Label vpnHint = new Label();
    private readonly Label proxyHint = new Label();
    private readonly Panel statusPanel = new Panel();
    private readonly Panel vpnPanel = new Panel();
    private readonly Panel proxyPanel = new Panel();
    private readonly ListView appList = new ListView();
    private readonly ImageList icons = new ImageList();
    private readonly Button launchButton = new Button();
    private readonly Button normalLaunchButton = new Button();
    private readonly Button restoreButton = new Button();
    private readonly Button resumeButton = new Button();
    private readonly Button openVpnButton = new Button();
    private readonly Button testButton = new Button();
    private readonly Button detectButton = new Button();
    private readonly Button addVpnButton = new Button();
    private readonly Button removeButton = new Button();
    private readonly Button clearButton = new Button();
    private readonly Button refreshButton = new Button();
    private readonly System.Windows.Forms.Timer refreshTimer = new System.Windows.Forms.Timer();
    private readonly List<BasketApp> apps = new List<BasketApp>();
    private readonly List<VpnProgram> vpnPrograms = new List<VpnProgram>();
    private readonly Dictionary<string, int> launchedProcessIds = new Dictionary<string, int>();
    private readonly Dictionary<string, string> launchedModes = new Dictionary<string, string>();
    private string currentCodexExecutable = "";
    private readonly SystemProxySession proxySession;
    private bool launchInProgress;
    private bool networkSwitchInProgress;
    private bool launchReceiptPending;
    private bool loading;
    private bool layoutReady;
    private bool openingVpn;

    [DllImport("wininet.dll", SetLastError = true)]
    private static extern bool InternetSetOption(IntPtr internet, int option, IntPtr buffer, int length);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool IsWindowEnabled(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool IsHungAppWindow(IntPtr window);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr window, int command);

    private delegate bool EnumWindowsCallback(IntPtr window, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsCallback callback, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out int processId);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr window, uint command);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowLong(IntPtr window, int index);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(IntPtr window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, StringBuilder className, int maxLength);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr window);

    public BasketForm() : this(UserDirectory(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)), null, null) { }

    internal BasketForm(string directory, SystemProxySession session, Action<string, string> logger)
    {
        stateDirectory = directory;
        eventLogger = logger;
        stateFile = Path.Combine(stateDirectory, "basket.json");
        backupFile = Path.Combine(stateDirectory, "windows-proxy-backup.json");
        browserProfilesDirectory = Path.Combine(stateDirectory, "browser-profiles");
        LogEvent("session.start", "version=0.1.29; proxyUnchanged=true");
        proxySession = session ?? new SystemProxySession(Path.Combine(stateDirectory, "proxy-session-dev8.json"), WinInetProxy.Read, WinInetProxy.WriteFlags, LogEvent);
        ProxyRestoreResult startupRestore = ProxyRestoreResult.NoSession;
        try { startupRestore = proxySession.Restore("startup-recovery"); }
        catch (Exception e) { LogEvent("proxy.recovery_error", e.GetType().Name); MessageBox.Show(e.Message, "网络恢复提示"); }
        BuildInterface();
        if (startupRestore == ProxyRestoreResult.LocalProxyUnavailable) feedback.Text = LocalProxyUnavailableMessage;
        FormClosing += delegate(object sender, FormClosingEventArgs e) {
            if (launchInProgress || networkSwitchInProgress) { e.Cancel = true; return; }
            try { proxySession.Restore("window-close"); }
            catch (Exception error) { LogEvent("proxy.restore_error", error.GetType().Name); MessageBox.Show(this, error.Message, "网络恢复失败"); e.Cancel = true; }
        };
        FormClosed += delegate { LogEvent("session.close", "restoreHandled=true"); };
        Disposed += delegate { StopLane(); foreach(var tree in trees.Values) tree.Dispose(); refreshTimer.Dispose(); icons.Dispose(); };
        LoadState();
        RefreshEverything();
        refreshTimer.Interval = 2500;
        refreshTimer.Tick += delegate { CheckLane(); CheckTrees(); RefreshEverything(); };
        refreshTimer.Start();
    }

    private void BuildInterface()
    {
        Text = "应用加速箩筐 v0.1.29 增强版 · 预览";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(900, 728);
        MinimumSize = SizeFromClientSize(new Size(900, 640));
        BackColor = Canvas;
        ForeColor = Ink;
        Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);

        Label title = MakeLabel("应用加速箩筐", new Point(28, 15), new Size(430, 53));
        title.Font = new Font("Microsoft YaHei UI", 26F, FontStyle.Bold, GraphicsUnit.Point);
        title.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        Controls.Add(title);

        subtitle.Text = "选择一个应用，再决定使用专用加速或普通启动。";
        subtitle.Location = new Point(31, 66);
        subtitle.Size = new Size(820, 24);
        subtitle.ForeColor = Muted;
        subtitle.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        Controls.Add(subtitle);

        statusPanel.Location = new Point(28, 102);
        statusPanel.Size = new Size(844, 78);
        statusPanel.BackColor = Instrument;
        statusPanel.Paint += DrawStatusDividers;
        statusPanel.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        Controls.Add(statusPanel);
        AddStatusCell(statusPanel, systemName, "系统网络", systemValue);
        AddStatusCell(statusPanel, proxyName, "代理线路", proxyValue);
        AddStatusCell(statusPanel, countName, "当前应用", countValue);

        vpnPanel.Location = new Point(28, 194);
        vpnPanel.Size = new Size(844, 63);
        vpnPanel.BackColor = Paper;
        vpnPanel.Paint += delegate(object sender, PaintEventArgs e) {
            using (var pen = new Pen(Rule))
                e.Graphics.DrawLine(pen, 16, vpnPanel.Height - 1, vpnPanel.Width - 16, vpnPanel.Height - 1);
        };
        vpnPanel.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        Controls.Add(vpnPanel);

        vpnPanel.Controls.Add(MakeLabel("VPN 程序", new Point(16, 12), new Size(70, 24)));
        vpnBox.Location = new Point(88, 9);
        vpnBox.Size = new Size(286, 26);
        vpnBox.DropDownStyle = ComboBoxStyle.DropDownList;
        vpnBox.SelectedIndexChanged += delegate { if (!loading) { SaveState(); RefreshVpnButton(); } };
        vpnPanel.Controls.Add(vpnBox);

        addVpnButton.Text = "添加其他 VPN…";
        addVpnButton.Location = new Point(386, 7);
        addVpnButton.Size = new Size(142, 30);
        StyleLightButton(addVpnButton);
        addVpnButton.Click += delegate { AddVpnProgram(); };
        vpnPanel.Controls.Add(addVpnButton);

        openVpnButton.Text = "打开所选 VPN";
        openVpnButton.Location = new Point(540, 7);
        openVpnButton.Size = new Size(294, 30);
        openVpnButton.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        StyleLightButton(openVpnButton);
        openVpnButton.BackColor = Canvas;
        openVpnButton.Click += delegate { OpenSelectedVpn(); };
        vpnPanel.Controls.Add(openVpnButton);

        vpnHint.Text = "在 VPN 窗口里选择节点和模式。";
        vpnHint.Location = new Point(88, 39);
        vpnHint.Size = new Size(730, 21);
        vpnHint.ForeColor = Muted;
        vpnHint.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        vpnPanel.Controls.Add(vpnHint);

        proxyPanel.Location = new Point(28, 257);
        proxyPanel.Size = new Size(844, 70);
        proxyPanel.BackColor = Paper;
        proxyPanel.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        Controls.Add(proxyPanel);

        proxyPanel.Controls.Add(MakeLabel("代理", new Point(16, 13), new Size(46, 24)));
        presetBox.Location = new Point(62, 10);
        presetBox.Size = new Size(170, 26);
        presetBox.DropDownStyle = ComboBoxStyle.DropDownList;
        presetBox.Items.AddRange(new object[] { "Veee", "自定义代理" });
        presetBox.SelectedIndexChanged += delegate { ApplyPreset(); };
        proxyPanel.Controls.Add(presetBox);

        typeBox.Location = new Point(244, 10);
        typeBox.Size = new Size(95, 26);
        typeBox.DropDownStyle = ComboBoxStyle.DropDownList;
        typeBox.Items.AddRange(new object[] { "HTTP", "SOCKS5" });
        typeBox.SelectedIndexChanged += delegate { MarkCustom(); RefreshEverything(); };
        proxyPanel.Controls.Add(typeBox);

        hostBox.Location = new Point(351, 10);
        hostBox.Size = new Size(165, 26);
        hostBox.BorderStyle = BorderStyle.FixedSingle;
        hostBox.TextChanged += delegate { MarkCustom(); RefreshEverything(); };
        proxyPanel.Controls.Add(hostBox);

        portBox.Location = new Point(528, 10);
        portBox.Size = new Size(86, 26);
        portBox.BorderStyle = BorderStyle.FixedSingle;
        portBox.Minimum = 1;
        portBox.Maximum = 65535;
        portBox.ValueChanged += delegate { MarkCustom(); RefreshEverything(); };
        proxyPanel.Controls.Add(portBox);

        testButton.Text = "测试线路";
        testButton.Location = new Point(628, 8);
        testButton.Size = new Size(92, 30);
        StyleLightButton(testButton);
        testButton.Click += delegate { ChooseProbe(); };
        proxyPanel.Controls.Add(testButton);

        detectButton.Text = "读取系统代理";
        detectButton.Location = new Point(730, 8);
        detectButton.Size = new Size(104, 30);
        StyleLightButton(detectButton);
        detectButton.Click += delegate { DetectSystemProxy(); };
        proxyPanel.Controls.Add(detectButton);

        proxyHint.Text = "本机代理示例　127.0.0.1　·　Veee HTTP 15236 / SOCKS5 15235";
        proxyHint.Location = new Point(62, 43);
        proxyHint.Size = new Size(650, 22);
        proxyHint.ForeColor = Muted;
        proxyHint.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        proxyPanel.Controls.Add(proxyHint);

        basketTitle.Text = "应用列表";
        basketTitle.Location = new Point(28, 347);
        basketTitle.Size = new Size(132, 39);
        basketTitle.TextAlign = ContentAlignment.MiddleLeft;
        basketTitle.Font = new Font("Microsoft YaHei UI", 14F, FontStyle.Bold, GraphicsUnit.Point);
        basketTitle.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        Controls.Add(basketTitle);

        Button addCodexButton = MakeSmallButton("添加 Codex", 174);
        addCodexButton.Name = "addCodexButton";
        addCodexButton.Click += delegate { AddCodex(); };
        Controls.Add(addCodexButton);
        Button installedAppsButton = MakeSmallButton("已安装应用库", 278);
        installedAppsButton.Size = new Size(142, 31);
        installedAppsButton.Click += delegate { AddFromInstalledApps(); };
        Controls.Add(installedAppsButton);
        Button addFileButton = MakeSmallButton("桌面 / 文件", 430);
        addFileButton.Size = new Size(112, 31);
        addFileButton.Click += delegate { AddFromFiles(); };
        Controls.Add(addFileButton);
        Button addRunningButton = MakeSmallButton("正在运行", 552);
        addRunningButton.Size = new Size(130, 31);
        addRunningButton.Click += delegate { AddFromRunning(); };
        Controls.Add(addRunningButton);
        removeButton.Text = "移除";
        removeButton.Location = new Point(692, 351);
        removeButton.Size = new Size(52, 31);
        removeButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        StyleLightButton(removeButton);
        removeButton.Click += delegate { RemoveSelected(); };
        Controls.Add(removeButton);
        clearButton.Text = "清空";
        clearButton.Location = new Point(754, 351);
        clearButton.Size = new Size(52, 31);
        clearButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        StyleLightButton(clearButton);
        clearButton.Click += delegate { ClearBasket(); };
        Controls.Add(clearButton);
        refreshButton.Text = "刷新";
        refreshButton.Location = new Point(816, 351);
        refreshButton.Size = new Size(52, 31);
        refreshButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        StyleLightButton(refreshButton);
        refreshButton.Click += delegate { RefreshEverything(); };
        Controls.Add(refreshButton);

        icons.ColorDepth = ColorDepth.Depth32Bit;
        icons.ImageSize = new Size(24, 24);
        appList.Location = new Point(28, 390);
        appList.Size = new Size(844, 222);
        appList.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        appList.View = View.Details;
        appList.FullRowSelect = true;
        appList.BackColor = Paper;
        appList.BorderStyle = BorderStyle.None;
        appList.OwnerDraw = !SystemInformation.HighContrast;
        appList.DrawColumnHeader += DrawAppColumnHeader;
        appList.DrawSubItem += DrawAppCell;
        appList.ShowItemToolTips = true;
        appList.CheckBoxes = false;
        appList.MultiSelect = false;
        appList.HideSelection = false;
        appList.SmallImageList = icons;
        appList.Columns.Add("应用", 180);
        appList.Columns.Add("适配能力", 175);
        appList.Columns.Add("当前状态", 235);
        appList.Columns.Add("程序位置", 230);
        appList.SelectedIndexChanged += delegate { if (!loading) RefreshEverything(); };
        Controls.Add(appList);

        launchButton.Text = "专用加速启动选中应用";
        launchButton.Location = new Point(28, 646);
        launchButton.Size = new Size(260, 48);
        launchButton.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
        launchButton.FlatStyle = FlatStyle.Flat;
        launchButton.FlatAppearance.BorderSize = 0;
        launchButton.BackColor = Signal;
        launchButton.ForeColor = Ink;
        launchButton.FlatAppearance.MouseOverBackColor = Color.FromArgb(247, 199, 127);
        launchButton.FlatAppearance.MouseDownBackColor = Color.FromArgb(223, 158, 75);
        launchButton.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold, GraphicsUnit.Point);
        launchButton.Cursor = Cursors.Hand;
        launchButton.Click += delegate { LaunchBasket(); };
        Controls.Add(launchButton);

        normalLaunchButton.Text = "普通方式启动选中应用";
        normalLaunchButton.Location = new Point(298, 646);
        normalLaunchButton.Size = new Size(220, 48);
        normalLaunchButton.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
        StyleLightButton(normalLaunchButton);
        normalLaunchButton.Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold, GraphicsUnit.Point);
        normalLaunchButton.Click += delegate { LaunchNormally(); };
        Controls.Add(normalLaunchButton);

        restoreButton.Text = "恢复系统代理";
        restoreButton.Location = new Point(528, 646);
        restoreButton.Size = new Size(164, 48);
        restoreButton.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        StyleLightButton(restoreButton);
        restoreButton.Click += delegate { RestoreNetwork(); };
        Controls.Add(restoreButton);

        resumeButton.Text = "恢复专用加速";
        resumeButton.Location = new Point(702, 646);
        resumeButton.Size = new Size(170, 48);
        resumeButton.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        StyleLightButton(resumeButton);
        resumeButton.Click += delegate { ResumeDedicatedNetwork(); };
        Controls.Add(resumeButton);

        feedback.Location = new Point(30, 618);
        feedback.Size = new Size(688, 24);
        feedback.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        feedback.AutoEllipsis = true;
        feedback.TextAlign = ContentAlignment.MiddleLeft;
        feedback.ForeColor = Muted;
        feedback.Text = "";
        Controls.Add(feedback);
        logsLink.Text = "进程树    日志";
        logsLink.Links.Clear();
        logsLink.Links.Add(0,3,"tree");
        logsLink.Links.Add(7,2,"logs");
        logsLink.Location = new Point(730, 618);
        logsLink.Size = new Size(142, 24);
        logsLink.TextAlign = ContentAlignment.MiddleRight;
        logsLink.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        logsLink.ForeColor = Muted;
        logsLink.LinkColor = Muted;
        logsLink.ActiveLinkColor = Ink;
        logsLink.LinkClicked += delegate(object sender, LinkLabelLinkClickedEventArgs args) {
            if ((string)args.Link.LinkData=="tree") { ShowTree(); return; }
            try { Directory.CreateDirectory(PackagedProxy.Logs); Process.Start(new ProcessStartInfo(PackagedProxy.Logs) { UseShellExecute = true }); }
            catch (Exception e) { MessageBox.Show(this, e.Message, "无法打开日志"); }
        };
        Controls.Add(logsLink);

        Resize += delegate { LayoutResponsiveChrome(); };
        layoutReady = true;
        LayoutResponsiveChrome();
    }

    private void LayoutResponsiveChrome()
    {
        if (!layoutReady || statusPanel.Width <= 0) return;

        int pad = 18;
        int gap = 24;
        int usable = Math.Max(180, statusPanel.ClientSize.Width - pad * 2 - gap * 2);
        int leftWidth = Math.Max(160, usable * 34 / 100);
        int middleWidth = Math.Max(220, usable * 36 / 100);
        int rightWidth = Math.Max(160, usable - leftWidth - middleWidth);
        PlaceStatusCell(systemName, systemValue, pad, leftWidth);
        PlaceStatusCell(proxyName, proxyValue, pad + leftWidth + gap, middleWidth);
        PlaceStatusCell(countName, countValue, pad + leftWidth + gap + middleWidth + gap, rightWidth);
        statusPanel.Invalidate();

        int proxyRight = proxyPanel.ClientSize.Width - 10;
        detectButton.Left = proxyRight - detectButton.Width;
        testButton.Left = detectButton.Left - 8 - testButton.Width;
        portBox.Left = testButton.Left - 8 - portBox.Width;
        hostBox.Width = Math.Max(120, portBox.Left - 8 - hostBox.Left);
        proxyHint.Width = Math.Max(200, proxyPanel.ClientSize.Width - proxyHint.Left - 16);

        LayoutAppColumns();
    }

    private void LayoutAppColumns()
    {
        int available = appList.Width - 8;
        int rowHeight = icons.ImageSize.Height + 1;
        if (appList.Items.Count * rowHeight > appList.Height - 24)
            available -= SystemInformation.VerticalScrollBarWidth;
        int nameWidth = Math.Max(160, Math.Min(220, available * 22 / 100));
        int adapterWidth = Math.Max(160, Math.Min(200, available * 21 / 100));
        int statusWidth = Math.Max(180, Math.Min(280, available * 28 / 100));
        int pathWidth = Math.Max(160, available - nameWidth - adapterWidth - statusWidth);
        appList.Columns[0].Width = nameWidth;
        appList.Columns[1].Width = adapterWidth;
        appList.Columns[2].Width = statusWidth;
        appList.Columns[3].Width = pathWidth;
    }

    private static void PlaceStatusCell(Label name, Label value, int left, int width)
    {
        name.Location = new Point(left, 14);
        name.Size = new Size(width, 22);
        value.Location = new Point(left, 37);
        value.Size = new Size(width, 27);
    }

    private void DrawStatusDividers(object sender, PaintEventArgs e)
    {
        using (var pen = new Pen(Color.FromArgb(86, 93, 87)))
        {
            e.Graphics.DrawLine(pen, proxyName.Left - 13, 17, proxyName.Left - 13, 61);
            e.Graphics.DrawLine(pen, countName.Left - 13, 17, countName.Left - 13, 61);
        }
    }

    private void DrawAppColumnHeader(object sender, DrawListViewColumnHeaderEventArgs e)
    {
        using (var fill = new SolidBrush(Color.FromArgb(232, 233, 226)))
            e.Graphics.FillRectangle(fill, e.Bounds);
        var text = new Rectangle(e.Bounds.X + 10, e.Bounds.Y, Math.Max(0, e.Bounds.Width - 18), e.Bounds.Height);
        TextRenderer.DrawText(e.Graphics, e.Header.Text, appList.Font, text, Ink,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    private void DrawAppCell(object sender, DrawListViewSubItemEventArgs e)
    {
        Rectangle cell = e.Bounds;
        bool firstColumn = e.ColumnIndex == 0;
        if (firstColumn) cell.Width = appList.Columns[0].Width;
        bool selected = e.Item.Selected;
        using (var fill = new SolidBrush(selected ? SelectedRow : Paper))
            e.Graphics.FillRectangle(fill, cell);
        using (var pen = new Pen(Rule))
            e.Graphics.DrawLine(pen, cell.Left, cell.Bottom - 1, cell.Right, cell.Bottom - 1);

        int textLeft = cell.Left + 10;
        if (firstColumn)
        {
            if (selected)
                using (var fill = new SolidBrush(Color.FromArgb(171, 111, 39)))
                    e.Graphics.FillRectangle(fill, cell.Left, cell.Top, 3, cell.Height - 1);
            int iconIndex = icons.Images.IndexOfKey(e.Item.ImageKey);
            if (iconIndex >= 0)
                icons.Draw(e.Graphics, cell.Left + 10, cell.Top + (cell.Height - 20) / 2, 20, 20, iconIndex);
            textLeft += 28;
            if (appList.Focused && e.Item.Focused)
                ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(cell, -2, -1), Ink, selected ? SelectedRow : Paper);
        }
        var text = new Rectangle(textLeft, cell.Y, Math.Max(0, cell.Right - textLeft - 8), cell.Height);
        string display = e.ColumnIndex == 3 ? ProgramPathForDisplay(e.Graphics, e.SubItem.Text, text.Size) : e.SubItem.Text;
        TextRenderer.DrawText(e.Graphics, display, appList.Font, text,
            firstColumn || e.ColumnIndex == 2 ? Ink : Muted,
            TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }

    private string ProgramPathForDisplay(Graphics graphics, string path, Size space)
    {
        const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        if (TextRenderer.MeasureText(graphics, path, appList.Font, Size.Empty, flags).Width <= space.Width - 12)
            return path;
        int fileStart = path.LastIndexOf('\\');
        if (fileStart <= 2) return path;
        int parentStart = path.LastIndexOf('\\', fileStart - 1);
        if (parentStart <= 2) parentStart = fileStart;
        string tail = "…" + path.Substring(parentStart);
        if (TextRenderer.MeasureText(graphics, tail, appList.Font, Size.Empty, flags).Width > space.Width - 12)
            tail = "…" + path.Substring(fileStart);
        return tail;
    }

    private static Label MakeLabel(string text, Point location, Size size)
    {
        Label label = new Label();
        label.Text = text;
        label.Location = location;
        label.Size = size;
        return label;
    }

    private Button MakeSmallButton(string text, int left)
    {
        Button button = new Button();
        button.Text = text;
        button.Location = new Point(left, 351);
        button.Size = new Size(94, 31);
        StyleLightButton(button);
        return button;
    }

    private static void StyleLightButton(Button button)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderColor = Rule;
        button.FlatAppearance.MouseOverBackColor = Color.FromArgb(234, 235, 229);
        button.FlatAppearance.MouseDownBackColor = Color.FromArgb(222, 224, 216);
        button.BackColor = Paper;
        button.ForeColor = Ink;
        button.Cursor = Cursors.Hand;
    }

    private static void AddStatusCell(Control parent, Label nameLabel, string name, Label value)
    {
        nameLabel.Text = name;
        nameLabel.Location = new Point(0, 12);
        nameLabel.Size = new Size(120, 22);
        nameLabel.ForeColor = Color.FromArgb(193, 200, 191);
        parent.Controls.Add(nameLabel);
        value.Location = new Point(0, 37);
        value.Size = new Size(120, 27);
        value.Font = new Font("Microsoft YaHei UI", 11F, FontStyle.Bold, GraphicsUnit.Point);
        value.AutoEllipsis = true;
        value.ForeColor = InstrumentText;
        parent.Controls.Add(value);
    }

    private void LoadState()
    {
        loading = true;
        SavedState saved;
        try { saved=ParseState(); }
        catch(Exception ex) { BlockState(ex); return; }
        stateBlocked=false; loadError=null;
        apps.Clear(); vpnPrograms.Clear();
        if (saved.Proxy == null) saved.Proxy = new ProxyProfile { Preset = "Veee", Type = "HTTP", Host = "127.0.0.1", Port = 15236 };
        presetBox.SelectedItem = saved.Proxy.Preset == "自定义代理" ? "自定义代理" : "Veee";
        typeBox.SelectedItem = saved.Proxy.Type == "SOCKS5" ? "SOCKS5" : "HTTP";
        hostBox.Text = String.IsNullOrWhiteSpace(saved.Proxy.Host) ? "127.0.0.1" : saved.Proxy.Host;
        portBox.Value = Math.Max(1, Math.Min(65535, saved.Proxy.Port));
        if (saved.VpnPrograms != null) vpnPrograms.AddRange(saved.VpnPrograms.Where(v => v != null && !String.IsNullOrWhiteSpace(v.Path)));
        string veeePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Veee", "Veee.exe");
        if (eventLogger==null && File.Exists(veeePath) && !vpnPrograms.Any(v => String.Equals(v.Path, veeePath, StringComparison.OrdinalIgnoreCase)))
            vpnPrograms.Insert(0, new VpnProgram { Id = Guid.NewGuid().ToString("N"), Name = "Veee", Path = veeePath, Arguments = "", WorkingDirectory = Path.GetDirectoryName(veeePath) });
        vpnBox.Items.Clear();
        foreach (VpnProgram vpn in vpnPrograms) vpnBox.Items.Add(vpn);
        VpnProgram selectedVpn = vpnPrograms.FirstOrDefault(v => String.Equals(v.Id, saved.SelectedVpnId, StringComparison.OrdinalIgnoreCase));
        if (selectedVpn != null) vpnBox.SelectedItem = selectedVpn;
        else if (vpnBox.Items.Count > 0) vpnBox.SelectedIndex = 0;
        if (saved.Apps != null) apps.AddRange(saved.Apps.Where(a => a != null && !String.IsNullOrWhiteSpace(a.Path)));
        bool legacyAdjusted = false;
        foreach (BasketApp app in apps.Where(a => !a.ManualOnly && a.Adapter == "Generic" && IsDiscordPath(a.Path)))
        {
            app.Adapter = "Discord";
            app.Name = "Discord";
            legacyAdjusted = true;
        }
        loading = false;
        RebuildList();
        if (legacyAdjusted) feedback.Text="已在内存兼容旧登记";
        if(loadShape=="singleton") feedback.Text="已兼容旧版单项列表，读取 1 条";
        if(loadShape=="missing" && String.IsNullOrEmpty(feedback.Text)) feedback.Text="当前配置尚无列表。右键列表可合并导入旧登记。";
    }

    private void SaveState()
    { if(stateBlocked) throw new IOException("配置读取失败，禁止写入");
        if (loading) return;
        Directory.CreateDirectory(stateDirectory);
        VpnProgram selectedVpn = vpnBox.SelectedItem as VpnProgram;
        SavedState state = new SavedState { Proxy = GetProxy(false), Apps = apps, VpnPrograms = vpnPrograms, SelectedVpnId = selectedVpn == null ? "" : selectedVpn.Id };
        AtomicState(new JavaScriptSerializer().Serialize(state));
    }

    private void AddVpnProgram()
    {
        using (OpenFileDialog dialog = new OpenFileDialog())
        {
            dialog.Title = "选择 VPN 程序或快捷方式";
            dialog.Filter = "应用和快捷方式 (*.exe;*.lnk)|*.exe;*.lnk|所有文件 (*.*)|*.*";
            dialog.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                string path = dialog.FileName;
                string arguments = "";
                string workingDirectory = "";
                if (String.Equals(Path.GetExtension(path), ".lnk", StringComparison.OrdinalIgnoreCase))
                    ResolveShortcut(dialog.FileName, out path, out arguments, out workingDirectory);
                if (!File.Exists(path) || !String.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("该文件不是可启动的 VPN 程序。");
                VpnProgram existing = vpnPrograms.FirstOrDefault(v => String.Equals(v.Path, path, StringComparison.OrdinalIgnoreCase) && String.Equals(v.Arguments ?? "", arguments ?? "", StringComparison.Ordinal));
                if (existing == null)
                {
                    existing = new VpnProgram { Id = Guid.NewGuid().ToString("N"), Name = Path.GetFileNameWithoutExtension(dialog.FileName), Path = path, Arguments = arguments ?? "", WorkingDirectory = String.IsNullOrWhiteSpace(workingDirectory) ? Path.GetDirectoryName(path) : workingDirectory };
                    vpnPrograms.Add(existing);
                    vpnBox.Items.Add(existing);
                }
                vpnBox.SelectedItem = existing;
                SaveState();
                RefreshVpnButton();
            }
            catch (Exception error) { MessageBox.Show(this, error.Message, "无法添加 VPN", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }
    }

    private async void OpenSelectedVpn()
    {
        if (openingVpn) return;
        VpnProgram vpn = vpnBox.SelectedItem as VpnProgram;
        if (vpn == null) { MessageBox.Show(this, "请先选择或添加 VPN 程序。", "尚未选择 VPN", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
        try
        {
            HashSet<int> runningProcesses = FindRunningVpnProcesses(vpn.Path);
            if (runningProcesses.Count > 0)
            {
                if (String.Equals(Path.GetFileName(vpn.Path), "Veee.exe", StringComparison.OrdinalIgnoreCase))
                {
                    openingVpn = true;
                    openVpnButton.Enabled = false;
                    bool opened = await Task.Run(() => OpenVeeeFromTray(runningProcesses));
                    if (IsDisposed || vpnBox.SelectedItem != vpn) return;
                    feedback.Text = opened ? "已切回 " + vpn.Name + "。"
                        : "请从 Windows 系统托盘点击 Veee 图标打开界面。";
                    feedback.ForeColor = opened ? Color.FromArgb(25, 135, 84) : Color.FromArgb(184, 116, 17);
                    return;
                }

                IntPtr window = FindVpnWindow(runningProcesses);
                if (window != IntPtr.Zero)
                {
                    openingVpn = true;
                    openVpnButton.Enabled = false;
                    const int SW_SHOW = 5;
                    const int SW_RESTORE = 9;
                    if (IsIconic(window)) ShowWindow(window, SW_RESTORE);
                    else if (!IsWindowVisible(window)) ShowWindow(window, SW_SHOW);

                    if (GetForegroundWindow() != window) SetForegroundWindow(window);
                    // Give the other process time to activate the window and handle focus changes.
                    await Task.Delay(180);
                    if (IsDisposed || vpnBox.SelectedItem != vpn) return;

                    if (GetForegroundWindow() == window && IsWindowVisible(window)
                        && !IsIconic(window) && IsWindowEnabled(window) && !IsHungAppWindow(window))
                    {
                        feedback.Text = "已切回 " + vpn.Name + "。";
                        feedback.ForeColor = Color.FromArgb(25, 135, 84);
                    }
                    else
                    {
                        feedback.Text = "无法将 " + vpn.Name + " 切到前台，请从任务栏或系统托盘打开界面。";
                        feedback.ForeColor = Color.FromArgb(184, 116, 17);
                    }
                }
                else
                {
                    feedback.Text = vpn.Name + " 正在运行，暂未找到界面。请稍后重试或点击系统托盘图标。";
                    feedback.ForeColor = Color.FromArgb(184, 116, 17);
                }
            }
            else if (File.Exists(vpn.Path))
            {
                ProcessStartInfo info = new ProcessStartInfo();
                info.FileName = vpn.Path;
                info.Arguments = vpn.Arguments ?? "";
                info.WorkingDirectory = Directory.Exists(vpn.WorkingDirectory) ? vpn.WorkingDirectory : Path.GetDirectoryName(vpn.Path);
                info.UseShellExecute = true;
                using (Process.Start(info)) { }
                feedback.Text = "已打开 " + vpn.Name + "；连接完成后回到箩筐启动应用。";
                feedback.ForeColor = Color.FromArgb(25, 135, 84);
            }
            else
            {
                MessageBox.Show(this, "VPN 程序文件不存在：\n" + vpn.Path, "找不到 VPN", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        catch (Exception error) { MessageBox.Show(this, error.Message, "无法打开 VPN", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        finally
        {
            openingVpn = false;
            if (!IsDisposed) RefreshVpnButton();
        }
    }

    private void RefreshVpnButton()
    {
        VpnProgram vpn = vpnBox.SelectedItem as VpnProgram;
        bool running = vpn != null && FindRunningVpnProcesses(vpn.Path).Count > 0;
        openVpnButton.Enabled = !openingVpn && vpn != null && (running || File.Exists(vpn.Path));
        openVpnButton.Text = running ? "切回 VPN 界面（正在运行）" : "打开所选 VPN";
        openVpnButton.ForeColor = running ? Color.FromArgb(44, 101, 73) : Ink;
    }

    private static HashSet<int> FindRunningVpnProcesses(string path)
    {
        var processIds = new HashSet<int>();
        if (String.IsNullOrWhiteSpace(path)) return processIds;
        foreach (Process process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path)))
        {
            using (process)
            {
                try
                {
                    if (String.Equals(process.MainModule.FileName, path, StringComparison.OrdinalIgnoreCase))
                        processIds.Add(process.Id);
                }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }
        }
        return processIds;
    }

    private static IntPtr FindVpnWindow(HashSet<int> processIds)
    {
        const uint GW_OWNER = 4;
        const int GWL_STYLE = -16;
        const int GWL_EXSTYLE = -20;
        const int WS_CAPTION = 0x00C00000;
        const int WS_EX_APPWINDOW = 0x00040000;
        const int WS_EX_TOOLWINDOW = 0x80;
        const int WS_EX_NOACTIVATE = 0x08000000;
        const int DWMWA_CLOAKED = 14;
        IntPtr candidate = IntPtr.Zero;
        var className = new StringBuilder(256);
        EnumWindows(delegate(IntPtr window, IntPtr parameter)
        {
            int processId;
            GetWindowThreadProcessId(window, out processId);
            if (!processIds.Contains(processId) || GetWindow(window, GW_OWNER) != IntPtr.Zero) return true;
            int extendedStyle = GetWindowLong(window, GWL_EXSTYLE);
            if ((extendedStyle & (WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE)) != 0
                || !IsWindowEnabled(window) || IsHungAppWindow(window)) return true;
            bool hasTitle = GetWindowTextLength(window) > 0;
            if (!hasTitle && (extendedStyle & WS_EX_APPWINDOW) == 0
                && (GetWindowLong(window, GWL_STYLE) & WS_CAPTION) != WS_CAPTION) return true;
            if (GetClassName(window, className, className.Capacity) > 0
                && className.ToString() == "GDI+ Hook Window Class") return true;
            int cloaked;
            if (DwmGetWindowAttribute(window, DWMWA_CLOAKED, out cloaked, sizeof(int)) == 0 && cloaked != 0)
                return true;
            if (IsWindowVisible(window))
            {
                candidate = window;
                return false;
            }
            // A tray-hidden main window can still be restored if it has a title.
            if (candidate == IntPtr.Zero && hasTitle) candidate = window;
            return true;
        }, IntPtr.Zero);
        return candidate;
    }

    private static bool OpenVeeeFromTray(HashSet<int> processIds)
    {
        try
        {
            // Veee shows its Electron content from its tray handler. Showing its HWND
            // alone can leave the renderer hidden even while the window has focus.
            var desktop = AutomationElement.RootElement;
            var taskbar = desktop.FindFirst(TreeScope.Children,
                new PropertyCondition(AutomationElement.ClassNameProperty, "Shell_TrayWnd"));
            var overflowCondition = new OrCondition(
                new PropertyCondition(AutomationElement.ClassNameProperty, "TopLevelWindowForOverflowXamlIsland"),
                new PropertyCondition(AutomationElement.ClassNameProperty, "NotifyIconOverflowWindow"));
            var icon = FindVeeeTrayIcon(taskbar);
            if (icon == null)
            {
                var overflow = desktop.FindFirst(TreeScope.Children, overflowCondition);
                if (overflow == null || overflow.Current.IsOffscreen)
                {
                    var expand = taskbar == null ? null : taskbar.FindFirst(TreeScope.Descendants, new OrCondition(
                        new PropertyCondition(AutomationElement.NameProperty, "显示隐藏的图标"),
                        new PropertyCondition(AutomationElement.NameProperty, "Show hidden icons")));
                    object expandPattern;
                    if (expand == null || !expand.TryGetCurrentPattern(InvokePattern.Pattern, out expandPattern))
                        return false;
                    ((InvokePattern)expandPattern).Invoke();
                }
                if (!SpinWait.SpinUntil(() =>
                {
                    var panel = desktop.FindFirst(TreeScope.Children, overflowCondition);
                    icon = FindVeeeTrayIcon(panel);
                    if (icon != null) return true;
                    Thread.Sleep(60);
                    return false;
                }, 1200)) return false;
            }

            object iconPattern;
            if (!icon.TryGetCurrentPattern(InvokePattern.Pattern, out iconPattern)) return false;
            ((InvokePattern)iconPattern).Invoke();
            return SpinWait.SpinUntil(() =>
            {
                IntPtr window = GetForegroundWindow();
                int processId;
                GetWindowThreadProcessId(window, out processId);
                if (processIds.Contains(processId) && IsWindowVisible(window)
                    && !IsIconic(window) && IsWindowEnabled(window)) return true;
                Thread.Sleep(60);
                return false;
            }, 1500);
        }
        catch (ElementNotAvailableException) { return false; }
        catch (InvalidOperationException) { return false; }
        catch (COMException) { return false; }
    }

    private static AutomationElement FindVeeeTrayIcon(AutomationElement tray)
    {
        if (tray == null || tray.Current.IsOffscreen) return null;
        var icons = tray.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.IsInvokePatternAvailableProperty, true));
        AutomationElement match = null;
        foreach (AutomationElement icon in icons)
        {
            if (icon.Current.IsOffscreen || !String.Equals(icon.Current.Name.Trim(), "Veee", StringComparison.OrdinalIgnoreCase))
                continue;
            if (match != null) return null;
            match = icon;
        }
        return match;
    }

    private void ApplyPreset()
    {
        if (loading) return;
        if (presetBox.Text == "Veee")
        {
            loading = true;
            typeBox.SelectedItem = "HTTP";
            hostBox.Text = "127.0.0.1";
            portBox.Value = 15236;
            loading = false;
        }
        SaveState();
        RefreshEverything();
    }

    private void MarkCustom()
    {
        if (loading) return;
        bool isVeee = typeBox.Text == "HTTP" && IsLoopback(hostBox.Text.Trim()) && portBox.Value == 15236;
        if (!isVeee && presetBox.Text != "自定义代理")
        {
            loading = true;
            presetBox.SelectedItem = "自定义代理";
            loading = false;
        }
        SaveState();
    }

    private ProxyProfile GetProxy(bool validate)
    {
        string host = hostBox.Text.Trim();
        if (validate && (String.IsNullOrWhiteSpace(host) || host.IndexOfAny(new char[] { ' ', '/', '\\' }) >= 0))
            throw new InvalidOperationException("代理地址格式不正确。");
        return new ProxyProfile { Preset = presetBox.Text, Type = typeBox.Text == "SOCKS5" ? "SOCKS5" : "HTTP", Host = host, Port = Decimal.ToInt32(portBox.Value) };
    }

    private void RefreshEverything()
    { if(stateBlocked) return;
        ProxyProfile proxy = null;
        try { proxy = GetProxy(true); } catch { }
        bool ownBackup = File.Exists(backupFile);
        bool dedicatedNetwork = false;
        bool networkKnown = false;
        try
        {
            ProxySnapshot network = proxySession.ReadCurrent();
            dedicatedNetwork = proxySession.IsDedicated(network);
            networkKnown = true;
            if (dedicatedNetwork)
                SetValue(systemValue, "专用加速模式（系统直连）", Signal);
            else if (proxySession.Active)
                SetValue(systemValue, "系统设置已变化（保留恢复记录）", Signal);
            else if ((network.Flags & 6) != 0)
                SetValue(systemValue, "系统代理已开启", InstrumentText);
            else if ((network.Flags & 8) != 0)
                SetValue(systemValue, "系统自动检测代理", InstrumentText);
            else
                SetValue(systemValue, ownBackup ? "系统直连（有旧备份）" : "系统直连", InstrumentText);
        }
        catch { SetValue(systemValue, "无法确认系统网络，请查看恢复记录", Color.FromArgb(255, 176, 156)); }

        if (proxy == null)
            SetValue(proxyValue, "代理配置无效", Color.FromArgb(255, 176, 156));
        else
            SetValue(proxyValue, proxy.Type + "   " + proxy.Host + ":" + proxy.Port, InstrumentText);
        BasketApp selected = GetSelectedApp();
        bool selectedRunning = selected != null && CanLaunchFromWindow(selected) && selected.Adapter != "Browser" && (IsAppRunning(selected) || (selected.Adapter == "Codex" && HasTree(selected)));
        SetValue(countValue, selected == null ? "未选择应用" : selected.Name, InstrumentText);

        if (launchInProgress)
        {
            launchButton.Text = "正在启动，请稍候…";
            normalLaunchButton.Text = "正在启动，请稍候…";
        }
        else if (selected == null)
        {
            launchButton.Text = "专用加速启动";
            normalLaunchButton.Text = "普通方式启动";
        }
        else if (selected.Adapter == "Codex" && (selectedRunning || !CanLaunchFromWindow(selected) || !selected.Enabled || launchReceiptPending || networkSwitchInProgress))
        {
            launchButton.Text = normalLaunchButton.Text = DescribeState(selected);
        }
        else if (selectedRunning)
        {
            launchButton.Text = "已在运行，不会重复启动";
            normalLaunchButton.Text = "已在运行，不会重复启动";
        }
        else if (selected.Adapter == "Codex")
        {
            launchButton.Text = proxy == null ? "请先配置代理" : "专用加速启动 Codex";
            normalLaunchButton.Text = "普通方式启动选中应用";
        }
        else
        {
            launchButton.Text = selected.Adapter == "Browser" && IsTrackedLaunchRunning(selected) && GetTrackedMode(selected) == "Special"
                ? "切回专用浏览器窗口" : "专用加速启动选中应用";
            normalLaunchButton.Text = "普通方式启动选中应用";
        }

        bool networkBusy = launchInProgress || networkSwitchInProgress;
        launchButton.Enabled = !networkBusy && !launchReceiptPending && proxy != null && selected != null && CanLaunchFromWindow(selected) && selected.Enabled && !selectedRunning;
        launchButton.BackColor = launchButton.Enabled ? Signal : Color.FromArgb(224, 225, 218);
        normalLaunchButton.Enabled = !networkBusy && !launchReceiptPending && selected != null && CanLaunchFromWindow(selected) && selected.Enabled && !selectedRunning;
        restoreButton.Enabled = !networkBusy && (ownBackup || proxySession.Active || dedicatedNetwork);
        resumeButton.Enabled = !networkBusy && networkKnown && proxy != null && !dedicatedNetwork;
        resumeButton.Text = networkSwitchInProgress ? "正在切换，请稍候…" : "恢复专用加速";
        RefreshVpnButton();
        UpdateListStatuses();
    }

    private static void SetValue(Label label, string text, Color color)
    {
        label.Text = text;
        label.ForeColor = color;
    }

    private void RebuildList()
    {
        BasketApp selected = GetSelectedApp();
        string selectedId = selected == null ? "" : selected.Id;
        loading = true;
        appList.Items.Clear();
        icons.Images.Clear();
        foreach (BasketApp app in apps)
        {
            string imageKey = app.Id;
            try
            {
                Icon icon = app.ManualOnly ? null : Icon.ExtractAssociatedIcon(app.Path);
                icons.Images.Add(imageKey, icon ?? SystemIcons.Application);
            }
            catch { icons.Images.Add(imageKey, SystemIcons.Application); }
            ListViewItem item = new ListViewItem(app.Name, imageKey);
            item.Tag = app;
            item.ToolTipText = app.Path;
            item.SubItems.Add(GetAdapterText(app.Adapter));
            item.SubItems.Add(DescribeState(app));
            item.SubItems.Add(app.Path);
            appList.Items.Add(item);
            if (String.Equals(app.Id, selectedId, StringComparison.OrdinalIgnoreCase))
            {
                item.Selected = true;
                item.Focused = true;
            }
        }
        loading = false;
        LayoutAppColumns();
    }

    private void UpdateListStatuses()
    {
        foreach (ListViewItem item in appList.Items)
        {
            BasketApp app = item.Tag as BasketApp;
            if (app == null) continue;
            string adapter = GetAdapterText(app.Adapter);
            string status = DescribeState(app);
            if (item.SubItems[1].Text != adapter) item.SubItems[1].Text = adapter;
            if (item.SubItems[2].Text != status) item.SubItems[2].Text = status;
            if (item.SubItems[3].Text != app.Path)
            {
                item.SubItems[3].Text = app.Path;
            }
            LaunchTree groupTree;
            string info=trees.TryGetValue(app.Id,out groupTree) && groupTree.Group!=null ? groupTree.Group.Current.Details : "";
            var tip=app.Path+(info.Length>0?Environment.NewLine+info:"");
            if(item.ToolTipText!=tip)item.ToolTipText=tip;
        }
    }

    private static bool CanLaunchFromWindow(BasketApp app)
    {
        // Only the interactive launcher may re-resolve a historical Store entry.
        return !app.ManualOnly || (app.Adapter == "Codex" && String.IsNullOrEmpty(app.Arguments)
            && app.Path.IndexOf(@"\OpenAI.Codex_", StringComparison.OrdinalIgnoreCase) >= 0
            && app.Path.EndsWith(@"\app\ChatGPT.exe", StringComparison.OrdinalIgnoreCase));
    }

    private string DescribeState(BasketApp app)
    {
        if (app.Adapter == "Codex")
        {
            if (!CanLaunchFromWindow(app)) return "请重新添加 Codex";
            if (!app.Enabled) return "已禁用";
            if (launchReceiptPending) return "启动待确认，暂不可重启";
            if (launchInProgress || networkSwitchInProgress) return "操作中，请稍候";
            if (IsAppRunning(app))
            {
                if (IsTrackedLaunchRunning(app))
                    return GetTrackedMode(app) == "Special" ? "专用运行中，需先退出" : "普通运行中，需先退出";
                return "运行中，退出后可专用启动";
            }
            if (HasTree(app)) return "暂不可启动，请查进程树";
            try { if (GetProxy(true) == null) return "未运行，请配置代理"; }
            catch { return "未运行，请配置代理"; }
            return "未运行，可专用加速启动";
        }
        if(app.ManualOnly) return "历史登记 · 仅显示"; if(!app.Enabled) return "已禁用";
        LaunchTree tracked;
        if (trees.TryGetValue(app.Id,out tracked)) {
            try {
                if(tracked.Group!=null && tracked.Group.Current.Status.Length>0 && !tracked.Health.Contains("不可达") && GetTrackedMode(app)!="Normal")
                    return tracked.Group.Current.Status;
                if (tracked.Members().Count>0) {
                    if (tracked.Health.Contains("不可达")) return "代理不可达，请检查线路";
                    if (GetTrackedMode(app)=="Normal" && IsTrackedLaunchRunning(app)) return "普通与专用并存，详见进程树";
                    if (!IsTrackedLaunchRunning(app)) return "后代运行中，详见进程树";
                }
            } catch { return "进程树状态未知"; }
        }
        string executable = ResolveAppExecutable(app, false);
        if (!File.Exists(executable)) return "程序文件不存在";
        if (IsTrackedLaunchRunning(app))
        {
            string mode = GetTrackedMode(app);
            if(mode=="Direct") return "已请求直连，实际路径未知"; if (mode == "Normal") return "普通运行中，可退出后切换";
            if (app.Adapter == "Browser") return "加速窗口运行中，可切回";
            if (app.Adapter == "Codex") return "已传入代理，连接见进程树";
            return "专用运行中，代理效果待验证";
        }
        bool running = IsPathRunning(executable);
        if (app.Adapter == "Browser") return running ? "普通窗口已打开，可另开加速窗口" : "未运行，可开加速窗口";
        if (running) return "正在运行，退出后可切换";
        return "未运行，可选启动方式";
    }

    private bool IsTrackedLaunchRunning(BasketApp app)
    {
        int processId;
        if (!launchedProcessIds.TryGetValue(app.Id, out processId)) return false;
        try
        {
            using (Process process = Process.GetProcessById(processId)) return SameLaunch(app,process);
        }
        catch
        {
            launchedProcessIds.Remove(app.Id);
            launchedModes.Remove(app.Id);
            return false;
        }
    }

    private string GetTrackedMode(BasketApp app)
    {
        string mode;
        return launchedModes.TryGetValue(app.Id, out mode) ? mode : "";
    }

    private BasketApp GetSelectedApp()
    {
        if (appList.SelectedItems.Count != 1) return null;
        return appList.SelectedItems[0].Tag as BasketApp;
    }

    private void SelectApp(BasketApp app)
    {
        foreach (ListViewItem item in appList.Items)
        {
            BasketApp candidate = item.Tag as BasketApp;
            if (candidate == null || !String.Equals(candidate.Id, app.Id, StringComparison.OrdinalIgnoreCase)) continue;
            item.Selected = true;
            item.Focused = true;
            item.EnsureVisible();
            appList.Select();
            break;
        }
    }

    private static string GetAdapterText(string adapter)
    {
        if (adapter == "Codex") return "包身份 + 专用代理 · Codex";
        if (adapter == "Browser") return "已适配 · 独立浏览器窗口";
        if (adapter == "Discord") return "专用代理 · Discord";
        return "通用代理 · 效果待验证";
    }

    private void AddCodex()
    {
        try
        {
            string path = FindCodexExecutable();
            AddApp(new BasketApp { Id = Guid.NewGuid().ToString("N"), Name = "Codex", Path = path, WorkingDirectory = Path.GetDirectoryName(path), Arguments = "", Adapter = "Codex", Enabled = true });
        }
        catch (Exception error) { MessageBox.Show(this, error.Message, "未找到 Codex", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    private void AddFromInstalledApps()
    {
        Cursor = Cursors.WaitCursor;
        feedback.ForeColor = Color.FromArgb(93, 103, 116);
        feedback.Text = "正在扫描开始菜单、安装记录和 Microsoft Store 应用……";
        Application.DoEvents();
        try
        {
            List<InstalledAppCandidate> candidates = GetInstalledAppCandidates();
            using (InstalledAppsDialog dialog = new InstalledAppsDialog(candidates))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                foreach (InstalledAppCandidate candidate in dialog.SelectedCandidates)
                    AddApp(CreateApp(candidate.Name, candidate.Path, candidate.Arguments, candidate.WorkingDirectory));
                feedback.ForeColor = Color.FromArgb(25, 135, 84);
                feedback.Text = "已加入 " + dialog.SelectedCandidates.Count + " 个应用；通用尝试项目仍需实际验证代理效果。";
            }
        }
        catch (Exception error)
        {
            MessageBox.Show(this, error.Message, "无法读取已安装应用", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { Cursor = Cursors.Default; }
    }

    private List<InstalledAppCandidate> GetInstalledAppCandidates()
    {
        Dictionary<string, InstalledAppCandidate> result = new Dictionary<string, InstalledAppCandidate>(StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<string, string> location in new Dictionary<string, string>
        {
            { "开始菜单（当前用户）", Environment.GetFolderPath(Environment.SpecialFolder.Programs) },
            { "开始菜单（所有用户）", Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms) }
        })
        {
            if (String.IsNullOrWhiteSpace(location.Value) || !Directory.Exists(location.Value)) continue;
            foreach (string shortcut in Directory.GetFiles(location.Value, "*.lnk", SearchOption.AllDirectories))
            {
                try
                {
                    string path, arguments, workingDirectory;
                    ResolveShortcut(shortcut, out path, out arguments, out workingDirectory);
                    AddInstalledCandidate(result, Path.GetFileNameWithoutExtension(shortcut), path, arguments, workingDirectory, location.Key);
                }
                catch { }
            }
        }

        ScanUninstallRegistry(result, RegistryHive.CurrentUser, RegistryView.Default, "安装记录（当前用户）");
        ScanUninstallRegistry(result, RegistryHive.LocalMachine, RegistryView.Registry64, "安装记录（64 位）");
        ScanUninstallRegistry(result, RegistryHive.LocalMachine, RegistryView.Registry32, "安装记录（32 位）");
        ScanStartApps(result);
        return result.Values.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private void ScanUninstallRegistry(Dictionary<string, InstalledAppCandidate> result, RegistryHive hive, RegistryView view, string source)
    {
        try
        {
            using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
            using (RegistryKey uninstall = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", false))
            {
                if (uninstall == null) return;
                foreach (string subKeyName in uninstall.GetSubKeyNames())
                {
                    try
                    {
                        using (RegistryKey entry = uninstall.OpenSubKey(subKeyName, false))
                        {
                            if (entry == null || Convert.ToInt32(entry.GetValue("SystemComponent", 0)) == 1) continue;
                            string name = Convert.ToString(entry.GetValue("DisplayName", "")).Trim();
                            string icon = Convert.ToString(entry.GetValue("DisplayIcon", "")).Trim();
                            if (String.IsNullOrWhiteSpace(name) || String.IsNullOrWhiteSpace(icon)) continue;
                            string path = ExtractExecutableFromDisplayIcon(icon);
                            AddInstalledCandidate(result, name, path, "", Path.GetDirectoryName(path), source);
                        }
                    }
                    catch { }
                }
            }
        }
        catch { }
    }

    private static string ExtractExecutableFromDisplayIcon(string value)
    {
        string expanded = Environment.ExpandEnvironmentVariables(value.Trim());
        string path;
        if (expanded.StartsWith("\"", StringComparison.Ordinal))
        {
            int end = expanded.IndexOf('"', 1);
            path = end > 1 ? expanded.Substring(1, end - 1) : expanded.Trim('"');
        }
        else
        {
            int comma = expanded.LastIndexOf(',');
            path = comma > 0 ? expanded.Substring(0, comma) : expanded;
        }
        return path.Trim().Trim('"');
    }

    private void AddInstalledCandidate(Dictionary<string, InstalledAppCandidate> result, string name, string path, string arguments, string workingDirectory, string source)
    {
        if (String.IsNullOrWhiteSpace(path)) return;
        path = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
        if (!File.Exists(path) || !String.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase)) return;
        string windowsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (!String.IsNullOrWhiteSpace(windowsDirectory) && path.StartsWith(windowsDirectory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return;
        string file = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        string lowerName = (name ?? "").ToLowerInvariant();
        if (file.StartsWith("unins") || file.Contains("uninstall") || file == "setup" || file.Contains("updater") || lowerName.Contains("卸载") || lowerName.Contains("uninstall")) return;
        string key = path + "|" + (arguments ?? "");
        if (result.ContainsKey(key)) return;
        result[key] = new InstalledAppCandidate
        {
            Key = key,
            Name = String.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(path) : name.Trim(),
            Path = path,
            Arguments = arguments ?? "",
            WorkingDirectory = String.IsNullOrWhiteSpace(workingDirectory) ? Path.GetDirectoryName(path) : workingDirectory,
            Source = source,
            Compatibility = GetInstalledCompatibility(path),
            CanAdd = true
        };
    }

    private static string GetInstalledCompatibility(string path)
    {
        string file = Path.GetFileName(path).ToLowerInvariant();
        if (file == "chatgpt.exe" && path.IndexOf("OpenAI.Codex", StringComparison.OrdinalIgnoreCase) >= 0) return "包身份 + 专用代理 · Codex";
        if (new string[] { "chrome.exe", "msedge.exe", "brave.exe", "opera.exe", "vivaldi.exe" }.Contains(file)) return "已适配 · 独立浏览器窗口";
        if (file.Contains("launcher") || file.Contains("bootstrap")) return "通用尝试 · 启动器可能另开进程";
        return "通用尝试 · 是否采用代理需实测";
    }

    private void ScanStartApps(Dictionary<string, InstalledAppCandidate> result)
    {
        try
        {
            string command = "$items=Get-StartApps | Select-Object Name,AppID; [Console]::Out.Write(($items | ConvertTo-Json -Compress))";
            string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(command));
            ProcessStartInfo info = new ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -EncodedCommand " + encoded);
            info.UseShellExecute = false; info.CreateNoWindow = true; info.RedirectStandardOutput = true; info.RedirectStandardError = true;
            using (Process process = Process.Start(info))
            {
                string json = process.StandardOutput.ReadToEnd().Trim();
                process.StandardError.ReadToEnd();
                process.WaitForExit();
                if (process.ExitCode != 0 || String.IsNullOrWhiteSpace(json)) return;
                object parsed = new JavaScriptSerializer().DeserializeObject(json);
                IEnumerable<object> rows = parsed as object[] ?? new object[] { parsed };
                foreach (object raw in rows)
                {
                    Dictionary<string, object> row = raw as Dictionary<string, object>;
                    if (row == null) continue;
                    string name = row.ContainsKey("Name") ? Convert.ToString(row["Name"]).Trim() : "";
                    string appId = row.ContainsKey("AppID") ? Convert.ToString(row["AppID"]).Trim() : "";
                    if (String.IsNullOrWhiteSpace(name) || String.IsNullOrWhiteSpace(appId)) continue;
                    if (appId.IndexOf("OpenAI.Codex", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        try
                        {
                            string codexPath = FindCodexExecutable();
                            AddInstalledCandidate(result, "Codex", codexPath, "", Path.GetDirectoryName(codexPath), "Microsoft Store · 已解析桌面入口");
                        }
                        catch { }
                        continue;
                    }
                    if (result.Values.Any(a => String.Equals(a.Name, name, StringComparison.CurrentCultureIgnoreCase))) continue;
                    string key = "APPID|" + appId;
                    result[key] = new InstalledAppCandidate
                    {
                        Key = key, Name = name, Path = "", Arguments = "", WorkingDirectory = "", Source = "Microsoft Store / 系统应用",
                        Compatibility = "仅识别 · 当前不能注入代理", CanAdd = false
                    };
                }
            }
        }
        catch { }
    }

    private void AddFromFiles()
    {
        List<DesktopAppCandidate> desktopItems = GetDesktopCandidates();
        using (DesktopAppsDialog desktopDialog = new DesktopAppsDialog(desktopItems))
        {
            DialogResult result = desktopDialog.ShowDialog(this);
            if (result == DialogResult.OK)
            {
                foreach (DesktopAppCandidate item in desktopDialog.SelectedCandidates) AddSelectedFile(item.ShortcutPath);
                return;
            }
            if (!desktopDialog.BrowseOtherFile) return;
        }

        using (OpenFileDialog dialog = new OpenFileDialog())
        {
            dialog.Title = "从其他位置选择应用或快捷方式";
            dialog.Filter = "应用和快捷方式 (*.exe;*.lnk)|*.exe;*.lnk|所有文件 (*.*)|*.*";
            dialog.Multiselect = true;
            dialog.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            foreach (string selected in dialog.FileNames) AddSelectedFile(selected);
        }
    }

    private static List<DesktopAppCandidate> GetDesktopCandidates()
    {
        List<DesktopAppCandidate> result = new List<DesktopAppCandidate>();
        string personal = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        string common = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
        foreach (KeyValuePair<string, string> desktop in new Dictionary<string, string> { { "个人桌面", personal }, { "公共桌面", common } })
        {
            if (String.IsNullOrWhiteSpace(desktop.Value) || !Directory.Exists(desktop.Value)) continue;
            foreach (string path in Directory.GetFiles(desktop.Value).Where(p => String.Equals(Path.GetExtension(p), ".lnk", StringComparison.OrdinalIgnoreCase) || String.Equals(Path.GetExtension(p), ".exe", StringComparison.OrdinalIgnoreCase)))
                result.Add(new DesktopAppCandidate { Name = Path.GetFileNameWithoutExtension(path), ShortcutPath = path, DesktopLocation = desktop.Key });
        }
        return result.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private void AddSelectedFile(string selected)
    {
        try
        {
            string path = selected;
            string arguments = "";
            string workingDirectory = "";
            if (String.Equals(Path.GetExtension(selected), ".lnk", StringComparison.OrdinalIgnoreCase))
                ResolveShortcut(selected, out path, out arguments, out workingDirectory);
            if (!File.Exists(path) || !String.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("该快捷方式不是可启动的桌面应用：" + selected);
            AddApp(CreateApp(Path.GetFileNameWithoutExtension(selected), path, arguments, workingDirectory));
        }
        catch (Exception error) { MessageBox.Show(this, error.Message, "无法添加应用", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private void AddFromRunning()
    {
        List<AppCandidate> candidates = new List<AppCandidate>();
        foreach (Process process in Process.GetProcesses().OrderBy(p => p.ProcessName))
        {
            try
            {
                if (process.MainWindowHandle == IntPtr.Zero || process.Id == Process.GetCurrentProcess().Id) continue;
                string path = process.MainModule.FileName;
                if (String.IsNullOrWhiteSpace(path) || !File.Exists(path)) continue;
                if (candidates.Any(c => String.Equals(c.Path, path, StringComparison.OrdinalIgnoreCase))) continue;
                candidates.Add(new AppCandidate { Name = String.IsNullOrWhiteSpace(process.MainWindowTitle) ? process.ProcessName : process.MainWindowTitle, Path = path, ProcessId = process.Id });
            }
            catch { }
        }
        using (RunningAppsDialog dialog = new RunningAppsDialog(candidates))
        {
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            foreach (AppCandidate candidate in dialog.SelectedCandidates)
                AddApp(CreateApp(candidate.Name, candidate.Path, "", Path.GetDirectoryName(candidate.Path)));
        }
    }

    private BasketApp CreateApp(string name, string path, string arguments, string workingDirectory)
    {
        string file = Path.GetFileName(path).ToLowerInvariant();
        string adapter = "Generic";
        if (file == "chatgpt.exe" && path.IndexOf("OpenAI.Codex", StringComparison.OrdinalIgnoreCase) >= 0) { adapter = "Codex"; name = "Codex"; }
        else if (IsDiscordPath(path)) { adapter = "Discord"; name = "Discord"; }
        else if (new string[] { "chrome.exe", "msedge.exe", "brave.exe", "opera.exe", "vivaldi.exe" }.Contains(file)) adapter = "Browser";
        return new BasketApp { Id = Guid.NewGuid().ToString("N"), Name = name, Path = path, Arguments = arguments ?? "", WorkingDirectory = String.IsNullOrWhiteSpace(workingDirectory) ? Path.GetDirectoryName(path) : workingDirectory, Adapter = adapter, Enabled = true };
    }

    private void AddApp(BasketApp app)
    {
        BasketApp existing = app.Adapter == "Codex"
            ? apps.FirstOrDefault(a => a.Adapter == "Codex")
            : apps.FirstOrDefault(a => String.Equals(a.Path, app.Path, StringComparison.OrdinalIgnoreCase) && String.Equals(a.Arguments ?? "", app.Arguments ?? "", StringComparison.Ordinal));
        if (existing != null)
        {
            existing.Name = app.Name;
            existing.Path = app.Path;
            existing.Arguments = app.Arguments;
            existing.WorkingDirectory = app.WorkingDirectory;
            existing.Adapter = app.Adapter;
            app = existing;
        }
        else apps.Add(app);
        SaveState();
        RebuildList();
        SelectApp(app);
        RefreshEverything();
    }

    private void RemoveSelected()
    {
        List<BasketApp> selected = appList.SelectedItems.Cast<ListViewItem>().Select(i => i.Tag as BasketApp).Where(a => a != null).ToList();
        if (selected.Count == 0) return;
        foreach (BasketApp app in selected) apps.Remove(app);
        SaveState(); RebuildList(); RefreshEverything();
    }

    private void ClearBasket()
    {
        if (apps.Count == 0) return;
        if (MessageBox.Show(this, "清空箩筐中的应用列表？\n\n不会卸载或删除这些应用。", "清空箩筐", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        apps.Clear(); SaveState(); RebuildList(); RefreshEverything();
    }

    private void LaunchBasket()
    {
        if (launchInProgress || networkSwitchInProgress || launchReceiptPending) return;
        BasketApp app = GetSelectedApp();
        if (app == null || !CanLaunchFromWindow(app) || !app.Enabled) return;
        if (app.Adapter != "Browser" && IsAppRunning(app))
        {
            MessageBox.Show(this, app.Name + " 已经在运行，箩筐不会再次发起启动。\n\n如需切换线路，请先正常退出该应用，等状态变为“未运行”后再启动。", "已阻止重复启动", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        try { ResolveAppExecutable(app, true); }
        catch (Exception error)
        {
            LogEvent("resolve.error", error.GetType().Name + "; hresult=" + error.HResult.ToString("X8"));
            MessageBox.Show(this, error.Message, "无法定位当前程序", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        if (HasTree(app) && !(app.Adapter=="Browser" && GetTrackedMode(app)=="Special" && IsTrackedLaunchRunning(app)))
        {
            feedback.Text="上次专用进程树尚未退出或状态未知，请先查看进程树。";
            return;
        }
        if (app.Adapter == "Browser" && IsTrackedLaunchRunning(app) && GetTrackedMode(app) == "Special")
        {
            feedback.ForeColor = Color.FromArgb(25, 135, 84);
            if (!TryActivateTrackedProcess(app)) { feedback.Text="专用实例仍在运行，请查看进程树。"; return; }
            feedback.Text = "已切回 " + app.Name + " 的专用浏览器窗口。";
            return;
        }

        bool enteredNetwork = false;
        launchInProgress = true;
        RefreshEverything();
        try
        {
            if (!TestSelectedProxy(false)) return;
            LogEvent("launch.request", app.Adapter + "; mode=Special");
            ProxyProfile proxy = GetProxy(true);
            enteredNetwork = proxySession.Enter();
            StartTracked(app,proxy);
            feedback.ForeColor = Color.FromArgb(25, 135, 84);
            feedback.Text = app.Adapter == "Codex"
                ? "Codex 包身份已验证，已传入专用代理；正在记录实际连接，请正常使用后查看日志。"
                : app.Adapter == "Discord" ? "Discord 已传入专用代理；请确认主界面加载，语音与视频需单独验证。"
                : app.Name + " 已启动，自动归组中。悬停看连接情况，点进程树核对。";
        }
        catch (LaunchReceiptPendingException error)
        {
            launchReceiptPending = true;
            LogEvent("launch.pending", "receiptUnconfirmed=true; automaticRollback=false");
            feedback.ForeColor = Color.FromArgb(184, 116, 17);
            feedback.Text = "启动回报待确认；请查看 Codex，当前网络模式保留。";
            MessageBox.Show(this, error.Message, "启动状态待确认", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception error)
        {
            if (enteredNetwork)
            {
                try { proxySession.Restore("launch-failed"); }
                catch (Exception restoreError) { LogEvent("proxy.restore_error", restoreError.GetType().Name); MessageBox.Show(this, restoreError.Message, "网络恢复失败"); }
            }
            LogEvent("launch.error", "hresult=" + error.HResult.ToString("X8") + "; type=" + error.GetType().Name);
            if (app.Adapter == "Codex")
            {
                launchedProcessIds.Remove(app.Id);
                launchedModes.Remove(app.Id);
            }
            MessageBox.Show(this, error.Message, "启动失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            launchInProgress = false;
            RefreshEverything();
        }
    }

    private void LaunchNormally()
    {
        if (launchInProgress || networkSwitchInProgress || launchReceiptPending) return;
        BasketApp app = GetSelectedApp();
        if (app == null || !CanLaunchFromWindow(app) || !app.Enabled) return;
        if (app.Adapter!="Browser" && HasTree(app))
        {
            feedback.Text="上次专用进程树尚未退出或状态未知，请先查看进程树。";
            return;
        }
        if (app.Adapter != "Browser" && IsAppRunning(app))
        {
            MessageBox.Show(this, app.Name + " 已经在运行，箩筐不会再次发起启动。\n\n如需切换为普通方式，请先正常退出该应用，等状态变为“未运行”后再启动。", "已阻止重复启动", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        try { ResolveAppExecutable(app, true); }
        catch (Exception error)
        {
            LogEvent("resolve.error", error.GetType().Name + "; hresult=" + error.HResult.ToString("X8"));
            MessageBox.Show(this, error.Message, "无法定位当前程序", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        launchInProgress = true;
        RefreshEverything();
        try
        {
            ProxyRestoreResult restore = proxySession.Restore("normal-launch");
            LogEvent("launch.request", app.Adapter + "; mode=Normal");
            StartNormal(app,false);
            LogEvent("launch.accepted", "pid=" + launchedProcessIds[app.Id] + "; appReady=unverified; routing=unverified");
            feedback.ForeColor = Color.FromArgb(39, 48, 61);
            feedback.Text = restore == ProxyRestoreResult.LocalProxyUnavailable
                ? LocalProxyUnavailableMessage + " 已请求普通启动 " + app.Name + "。"
                : app.Name + " 启动请求已提交；跟随系统网络，未验证应用就绪或专用分流。";
        }
        catch (Exception error)
        {
            LogEvent("launch.error", "hresult=" + error.HResult.ToString("X8") + "; type=" + error.GetType().Name);
            MessageBox.Show(this, error.Message, "普通启动失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            launchInProgress = false;
            RefreshEverything();
        }
    }

    private int LaunchAppNormally(BasketApp app,bool controlled)
    {
        string executable = ResolveAppExecutable(app, true);
        if (!File.Exists(executable)) throw new FileNotFoundException("程序文件不存在", executable);
        if (app.Adapter == "Codex")
        {
            LogEvent("codex.activate", "aumid=" + CodexAppUserModelId + "; executable=" + executable);
            return ActivateCodex(app.Arguments ?? "");
        }
        ProcessStartInfo info = new ProcessStartInfo();
        info.FileName = executable;
        info.Arguments = app.Arguments ?? "";
        info.WorkingDirectory = Directory.Exists(app.WorkingDirectory) ? app.WorkingDirectory : Path.GetDirectoryName(executable);
        info.UseShellExecute = !controlled;
        Process process = Process.Start(info);
        if (process == null) throw new InvalidOperationException("系统没有返回启动进程。");
        return process.Id;
    }

    private void LaunchApp(BasketApp app, ProxyProfile profile, LaunchTree tree)
    {
        if (app.Adapter == "Codex") throw new InvalidOperationException("Codex 必须使用系统应用入口。");
        string executable = ResolveAppExecutable(app, true);
        if (!File.Exists(executable)) throw new FileNotFoundException("程序文件不存在", executable);
        string host = profile.Host.Trim('[',']');
        if(host.Contains(":")) host="["+host+"]";
        string chromiumProxy = (profile.Type == "SOCKS5" ? "socks5://" : "http://") + host + ":" + profile.Port;
        string environmentProxy = (profile.Type == "SOCKS5" ? "socks5h://" : "http://") + host + ":" + profile.Port;
        List<string> args = new List<string>();
        if (!String.IsNullOrWhiteSpace(app.Arguments)) args.Add(app.Arguments);
        if (app.Adapter == "Browser")
        {
            string profileDirectory = BrowserFolder(app,false);
            Directory.CreateDirectory(profileDirectory);
            args.Add("--user-data-dir=" + Quote(profileDirectory));
        }
        if (app.Adapter == "Browser" || app.Adapter == "Discord")
        {
            args.Add("--proxy-server=" + QuoteIfNeeded(chromiumProxy));
            args.Add("--proxy-bypass-list="+LaunchTree.Bypass(tree.Lan,true));
            args.Add("--disable-quic");
        }

        string cwd = Directory.Exists(app.WorkingDirectory) ? app.WorkingDirectory : Path.GetDirectoryName(executable);
        launchedProcessIds[app.Id] = PackagedProxy.LaunchVerified(executable,String.Join(" ",args.ToArray()),environmentProxy,
            null,tree.Id,true,tree.Id,tree.Lan,cwd);
    }

    private static int ActivateCodex(string arguments)
    {
        IApplicationActivationManager manager = null;
        try
        {
            manager = (IApplicationActivationManager)new ApplicationActivationManager();
            uint processId;
            int result = manager.ActivateApplication(CodexAppUserModelId, arguments, 0, out processId);
            if (result < 0) Marshal.ThrowExceptionForHR(result);
            if (processId == 0) throw new InvalidOperationException("Windows 没有返回 Codex 的进程编号。");
            return checked((int)processId);
        }
        catch (COMException error)
        {
            throw new InvalidOperationException("Windows 应用入口无法启动 Codex（错误码 0x" + error.ErrorCode.ToString("X8") + "）。", error);
        }
        finally
        {
            if (manager != null) Marshal.FinalReleaseComObject(manager);
        }
    }

    private bool TestSelectedProxy(bool showMessage)
    {
        ProxyProfile profile;
        try { profile = GetProxy(true); }
        catch (Exception error) { MessageBox.Show(this, error.Message, "代理配置错误", MessageBoxButtons.OK, MessageBoxIcon.Error); return false; }
        Cursor = Cursors.WaitCursor;
        httpsLine=null;
        feedback.ForeColor = Color.FromArgb(93, 103, 116);
        feedback.Text = "正在进行真实代理握手测试……";
        portStatus="failed";
        try
        {
            using(var client=OpenProxy(profile))
            using(var stream=client.GetStream()) {
                portStatus="connected";
                if(profile.Type=="SOCKS5") TestSocks5(stream,probeHost);
                else TestHttpConnect(stream,probeHost);
            }
            RecordCheck(profile,true);
            feedback.ForeColor = Color.FromArgb(25, 135, 84);
            feedback.Text = "代理已接受到 "+probeHost+":443 的连接请求";
            LogEvent("proxy.handshake", "success=true; notEvidenceOfAppRouting=true");
            if (showMessage) MessageBox.Show(this, "代理端口可连接，代理已接受到 "+probeHost+":443 的连接请求。尚未验证应用流量或登录状态。", "测试成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
            SaveState();
            return true;
        }
        catch (Exception error)
        {
            feedback.ForeColor = Color.FromArgb(190, 56, 45);
            RecordCheck(profile,false); feedback.Text = portStatus=="connected"?"代理端口已连接，目标握手失败":"代理端口连接失败";
            LogEvent("proxy.handshake", "success=false; type=" + error.GetType().Name);
            if (showMessage) MessageBox.Show(this, feedback.Text+"\n"+probeHost+":443\n"+error.Message, "代理测试失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
        finally { Cursor = Cursors.Default; }
    }

    private static TcpClient OpenProxy(ProxyProfile profile)
    {
        TcpClient client = new TcpClient();
        IAsyncResult result = client.BeginConnect(profile.Host, profile.Port, null, null);
        if (!result.AsyncWaitHandle.WaitOne(3000)) { client.Close(); throw new IOException("连接代理端口超时。"); }
        client.EndConnect(result); client.ReceiveTimeout = 4000; client.SendTimeout = 4000; return client;
    }

    private static void TestHttpConnect(NetworkStream stream,string target)
    {
        
        {
            byte[] request = Encoding.ASCII.GetBytes("CONNECT "+target+":443 HTTP/1.1\r\nHost: "+target+":443\r\nProxy-Connection: close\r\n\r\n");
            stream.Write(request, 0, request.Length);
            byte[] buffer = new byte[8192]; int count=0;
            var timer=Stopwatch.StartNew();
            do {
                if(count==buffer.Length || timer.ElapsedMilliseconds>=4000) throw new IOException("HTTP 代理响应过长或超时");
                stream.ReadTimeout=Math.Max(1,4000-(int)timer.ElapsedMilliseconds);
                int n=stream.Read(buffer,count,buffer.Length-count);
                if(n==0) throw new IOException("HTTP 代理响应不完整");
                count+=n;
            }while(!Encoding.ASCII.GetString(buffer,0,count).Contains("\r\n\r\n"));
            string line = Encoding.ASCII.GetString(buffer, 0, count).Split('\n')[0].Trim();
            if(!System.Text.RegularExpressions.Regex.IsMatch(line,@"^HTTP/1\.[01] 2[0-9]{2}( |$)")) throw new IOException("HTTP 代理未接受连接请求");
        }
    }

    private static void TestSocks5(NetworkStream stream,string target)
    {
        
        {
            stream.Write(new byte[] { 5, 1, 0 }, 0, 3);
            byte[] response = ReadExact(stream, 2);
            if (response[0] != 5 || response[1] != 0) throw new IOException("SOCKS5 不支持免密码连接。");
            byte[] domain = Encoding.ASCII.GetBytes(target);
            byte[] request = new byte[7 + domain.Length];
            request[0] = 5; request[1] = 1; request[2] = 0; request[3] = 3; request[4] = (byte)domain.Length;
            Buffer.BlockCopy(domain, 0, request, 5, domain.Length); request[5 + domain.Length] = 1; request[6 + domain.Length] = 187;
            stream.Write(request, 0, request.Length); response = ReadExact(stream, 4);
            if (response[0]!=5 || response[1]!=0 || response[2]!=0) throw new IOException("SOCKS5 目标握手失败，错误码："+response[1]);
            int length=response[3]==1?4:response[3]==4?16:response[3]==3?ReadExact(stream,1)[0]:0;
            if(length==0)throw new IOException("SOCKS5 响应地址格式错误");
            ReadExact(stream,length+2);
        }
    }

    private static byte[] ReadExact(Stream stream, int count)
    {
        byte[] data = new byte[count]; int offset = 0;
        while (offset < count) { int read = stream.Read(data, offset, count - offset); if (read <= 0) throw new EndOfStreamException("代理提前断开。"); offset += read; }
        return data;
    }

    private void ResumeDedicatedNetwork()
    {
        if (launchInProgress || networkSwitchInProgress) return;
        networkSwitchInProgress = true;
        RefreshEverything();
        try
        {
            if (!TestSelectedProxy(false))
            {
                feedback.Text = "代理线路暂不可用，系统网络保持原样；请先启动或检查 VPN。";
                return;
            }
            proxySession.Enter();
            LogEvent("network.resume", "systemDirect=true; appRouting=unverified; noAppLaunch=true");
            feedback.ForeColor = Color.FromArgb(25, 135, 84);
            feedback.Text = "系统已切换为直连；正在运行的应用连接尚未验证。";
        }
        catch (Exception error)
        {
            LogEvent("proxy.resume_error", error.GetType().Name);
            feedback.ForeColor = Color.FromArgb(190, 56, 45);
            feedback.Text = "切换未完成，请检查系统网络和恢复记录。";
            MessageBox.Show(this, error.Message, "网络切换失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally { networkSwitchInProgress = false; RefreshEverything(); }
    }

    private void RestoreNetwork()
    {
        if (launchInProgress || networkSwitchInProgress) return;
        networkSwitchInProgress = true;
        RefreshEverything();
        try
        {
            ProxyRestoreResult result = proxySession.Restore("user-click");
            if (result == ProxyRestoreResult.NoSession && File.Exists(backupFile))
                result = RestoreLegacySystemProxy();
            feedback.ForeColor = Color.FromArgb(39, 48, 61);
            feedback.Text = result == ProxyRestoreResult.LocalProxyUnavailable
                ? LocalProxyUnavailableMessage
                : result == ProxyRestoreResult.ExternalChangePreserved
                ? "检测到外部修改，已保留当前系统设置；需要时可点击“恢复专用加速”。"
                : result == ProxyRestoreResult.NoSession
                    ? "系统原本就是直连，无需恢复代理设置；已退出专用加速模式。"
                    : "已恢复此前的系统代理设置；完成登录后可恢复专用模式，应用连接状态需另行确认。";
        }
        catch (Exception error)
        {
            LogEvent("proxy.restore_error", error.GetType().Name);
            feedback.ForeColor = Color.FromArgb(190, 56, 45);
            feedback.Text = "恢复未完成，恢复记录已保留，请查看日志。";
            MessageBox.Show(this, error.Message, "网络恢复失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally { networkSwitchInProgress = false; RefreshEverything(); }
    }

    private ProxyRestoreResult RestoreLegacySystemProxy()
    {
        if (!File.Exists(backupFile)) return ProxyRestoreResult.NoSession;
        Dictionary<string, object> root = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(backupFile, Encoding.UTF8));
        var enabled = (Dictionary<string, object>)root["ProxyEnable"];
        var server = (Dictionary<string, object>)root["ProxyServer"];
        if (Convert.ToBoolean(enabled["Exists"]) && Convert.ToInt32(enabled["Value"]) != 0
            && Convert.ToBoolean(server["Exists"]) && SystemProxySession.LocalProxyUnavailable(2, Convert.ToString(server["Value"])))
        {
            File.Delete(backupFile);
            LogEvent("proxy.restore_unavailable", "legacyBackup=true; reason=user-click");
            return ProxyRestoreResult.LocalProxyUnavailable;
        }
        if(eventLogger!=null) throw new InvalidOperationException("Mock session cannot write registry"); using (RegistryKey key = Registry.CurrentUser.OpenSubKey(ProxyRegistryPath, true))
        {
            if (key == null) throw new InvalidOperationException("无法修改 Windows 代理设置。");
            foreach (string name in new string[] { "ProxyEnable", "ProxyServer", "ProxyOverride", "AutoConfigURL" })
            {
                Dictionary<string, object> entry = (Dictionary<string, object>)root[name];
                if (!Convert.ToBoolean(entry["Exists"])) key.DeleteValue(name, false);
                else key.SetValue(name, name == "ProxyEnable" ? (object)Convert.ToInt32(entry["Value"]) : Convert.ToString(entry["Value"]), name == "ProxyEnable" ? RegistryValueKind.DWord : RegistryValueKind.String);
            }
        }
        File.Delete(backupFile); RefreshInternetSettings(); RefreshEverything();
        LogEvent("proxy.restore", "explicitUserAction=true");
        return ProxyRestoreResult.Restored;
    }

    private void DetectSystemProxy()
    {
        using (RegistryKey key = Registry.CurrentUser.OpenSubKey(ProxyRegistryPath, false))
        {
            string value = key == null ? null : Convert.ToString(key.GetValue("ProxyServer", null));
            if (String.IsNullOrWhiteSpace(value)) { MessageBox.Show(this, "没有读取到明确的系统代理地址。", "读取系统代理", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            try
            {
                ProxyProfile parsed = ParseProxy(value);
                loading = true; presetBox.SelectedItem = "自定义代理"; typeBox.SelectedItem = parsed.Type; hostBox.Text = parsed.Host; portBox.Value = parsed.Port; loading = false;
                SaveState(); RefreshEverything();
            }
            catch (Exception error) { MessageBox.Show(this, error.Message, "无法识别系统代理", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }
    }

    private static ProxyProfile ParseProxy(string value)
    {
        string selected = value.Trim();
        if (selected.Contains(";") || selected.Contains("="))
        {
            string first = null;
            foreach (string raw in selected.Split(';'))
            {
                string part = raw.Trim();
                if (part.StartsWith("https=", StringComparison.OrdinalIgnoreCase)) { first = part.Substring(6); break; }
                if (part.StartsWith("http=", StringComparison.OrdinalIgnoreCase) && first == null) first = part.Substring(5);
                if (part.StartsWith("socks=", StringComparison.OrdinalIgnoreCase) && first == null) first = "socks5://" + part.Substring(6);
            }
            selected = first;
        }
        if (String.IsNullOrWhiteSpace(selected)) throw new InvalidOperationException("系统代理格式无法识别。");
        string type = selected.StartsWith("socks", StringComparison.OrdinalIgnoreCase) ? "SOCKS5" : "HTTP";
        Uri uri; if (!Uri.TryCreate(selected.Contains("://") ? selected : "http://" + selected, UriKind.Absolute, out uri)) throw new InvalidOperationException("系统代理格式无法识别。");
        return new ProxyProfile { Preset = "自定义代理", Type = type, Host = uri.Host, Port = uri.Port };
    }

    private static void ResolveShortcut(string shortcutPath, out string targetPath, out string arguments, out string workingDirectory)
    {
        Type shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType == null) throw new InvalidOperationException("无法读取 Windows 快捷方式。");
        dynamic shell = Activator.CreateInstance(shellType);
        dynamic shortcut = shell.CreateShortcut(shortcutPath);
        targetPath = Convert.ToString(shortcut.TargetPath);
        arguments = Convert.ToString(shortcut.Arguments);
        workingDirectory = Convert.ToString(shortcut.WorkingDirectory);
        Marshal.FinalReleaseComObject(shortcut); Marshal.FinalReleaseComObject(shell);
        if (String.IsNullOrWhiteSpace(targetPath))
        {
            string appId = GetShortcutAppId(shortcutPath);
            if (!String.IsNullOrWhiteSpace(appId) && appId.StartsWith("OpenAI.Codex_", StringComparison.OrdinalIgnoreCase))
            {
                targetPath = FindCodexExecutable();
                arguments = "";
                workingDirectory = Path.GetDirectoryName(targetPath);
            }
        }
    }

    private static string GetShortcutAppId(string shortcutPath)
    {
        Type shellType = Type.GetTypeFromProgID("Shell.Application");
        if (shellType == null) return "";
        dynamic shell = null;
        dynamic folder = null;
        dynamic item = null;
        try
        {
            shell = Activator.CreateInstance(shellType);
            folder = shell.Namespace(Path.GetDirectoryName(shortcutPath));
            if (folder == null) return "";
            item = folder.ParseName(Path.GetFileName(shortcutPath));
            return item == null ? "" : Convert.ToString(item.ExtendedProperty("System.Link.TargetParsingPath"));
        }
        catch { return ""; }
        finally
        {
            if (item != null && Marshal.IsComObject(item)) Marshal.FinalReleaseComObject(item);
            if (folder != null && Marshal.IsComObject(folder)) Marshal.FinalReleaseComObject(folder);
            if (shell != null && Marshal.IsComObject(shell)) Marshal.FinalReleaseComObject(shell);
        }
    }

    private static string FindCodexExecutable()
    {
        string command = "$p=Get-AppxPackage -Name OpenAI.Codex | Sort-Object Version -Descending | Select-Object -First 1; if($p){[Console]::Out.Write($p.InstallLocation)}";
        string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(command));
        ProcessStartInfo info = new ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -EncodedCommand " + encoded);
        info.UseShellExecute = false; info.CreateNoWindow = true; info.RedirectStandardOutput = true; info.RedirectStandardError = true;
        using (Process process = Process.Start(info))
        {
            string location = process.StandardOutput.ReadToEnd().Trim(); string error = process.StandardError.ReadToEnd().Trim(); process.WaitForExit();
            if (process.ExitCode != 0 || String.IsNullOrWhiteSpace(location)) throw new InvalidOperationException("没有找到 Windows 桌面版 Codex。" + (String.IsNullOrWhiteSpace(error) ? "" : "\n" + error));
            string executable = Path.Combine(location, "app", "ChatGPT.exe"); if (!File.Exists(executable)) throw new FileNotFoundException("找不到 Codex 程序。", executable); return executable;
        }
    }

    private static string FindCodexExecutableWithRetry()
    {
        Exception lastError = null;
        for (int attempt = 0; attempt < 4; attempt++)
        {
            try { return FindCodexExecutable(); }
            catch (FileNotFoundException error) { lastError = error; }
            catch (InvalidOperationException error) { lastError = error; }
            if (attempt < 3) Thread.Sleep(800);
        }
        throw new InvalidOperationException("Codex 安装位置暂时不可用；箩筐已重新检查。请等应用更新完成后再试。", lastError);
    }

    private string ResolveAppExecutable(BasketApp app, bool refreshCodex)
    {
        if (app.Adapter == "Discord")
        {
            string resolved = FindDiscordExecutable();
            if (resolved == null)
            {
                if (refreshCodex) throw new FileNotFoundException("未找到 Discord 的当前版本，请确认 Discord 已安装。");
                return app.Path;
            }
            if (refreshCodex && !String.Equals(app.Path, resolved, StringComparison.OrdinalIgnoreCase))
            {
                app.Path = resolved;
                app.WorkingDirectory = Path.GetDirectoryName(resolved);
                SaveState();
            }
            return resolved;
        }
        if (app.Adapter != "Codex") return app.Path;
        if (!refreshCodex && !String.IsNullOrWhiteSpace(currentCodexExecutable) && File.Exists(currentCodexExecutable))
            return currentCodexExecutable;
        try
        {
            string resolved = refreshCodex ? FindCodexExecutableWithRetry() : FindCodexExecutable();
            currentCodexExecutable = resolved;
            if (!String.Equals(app.Path, resolved, StringComparison.OrdinalIgnoreCase))
            {
                app.Path = resolved;
                app.WorkingDirectory = Path.GetDirectoryName(resolved);
                SaveState();
            }
            return resolved;
        }
        catch
        {
            if (refreshCodex) throw;
            return app.Path;
        }
    }

    private bool IsAppRunning(BasketApp app)
    {
        if (app.Adapter == "Discord")
        {
            foreach (Process process in Process.GetProcessesByName("Discord"))
            {
                try { if (IsDiscordPath(process.MainModule.FileName)) return true; }
                catch { }
                finally { process.Dispose(); }
            }
            return false;
        }
        if (app.Adapter == "Codex")
        {
            foreach (Process process in Process.GetProcessesByName("ChatGPT"))
            {
                try
                {
                    string path = process.MainModule.FileName;
                    if (path.IndexOf("\\OpenAI.Codex_", StringComparison.OrdinalIgnoreCase) >= 0 &&
                        path.EndsWith("\\app\\ChatGPT.exe", StringComparison.OrdinalIgnoreCase)) return true;
                }
                catch { }
                finally { process.Dispose(); }
            }
            return false;
        }
        return IsPathRunning(ResolveAppExecutable(app, false));
    }

    private bool TryActivateTrackedProcess(BasketApp app)
    {
        int processId;
        if (!launchedProcessIds.TryGetValue(app.Id, out processId)) return false;
        try
        {
            using (Process process = Process.GetProcessById(processId))
            {
                if (!SameLaunch(app,process) || process.MainWindowHandle == IntPtr.Zero) return false;
                ShowWindow(process.MainWindowHandle, 9);
                return SetForegroundWindow(process.MainWindowHandle);
            }
        }
        catch { return false; }
    }

    private static bool IsDiscordPath(string path)
    {
        if (String.IsNullOrWhiteSpace(path)) return false;
        string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Discord");
        try
        {
            string full = Path.GetFullPath(path);
            string parent = Path.GetDirectoryName(full);
            return String.Equals(Path.GetFileName(full), "Discord.exe", StringComparison.OrdinalIgnoreCase) &&
                (String.Equals(parent, root, StringComparison.OrdinalIgnoreCase) ||
                 (String.Equals(Path.GetDirectoryName(parent), root, StringComparison.OrdinalIgnoreCase) &&
                  Path.GetFileName(parent).StartsWith("app-", StringComparison.OrdinalIgnoreCase)));
        }
        catch { return false; }
    }

    internal static string FindDiscordExecutableIn(string root)
    {
        if (!Directory.Exists(root)) return null;
        return Directory.GetDirectories(root, "app-*")
            .Select(d => new { Directory = d, Version = ParseDiscordVersion(Path.GetFileName(d)) })
            .Where(x => x.Version != null && File.Exists(Path.Combine(x.Directory, "Discord.exe")))
            .OrderByDescending(x => x.Version)
            .Select(x => Path.Combine(x.Directory, "Discord.exe")).FirstOrDefault();
    }

    private static Version ParseDiscordVersion(string name)
    {
        Version version;
        return name.StartsWith("app-", StringComparison.OrdinalIgnoreCase) && Version.TryParse(name.Substring  (4), out version) ? version : null;
    }

    private static string FindDiscordExecutable()
    {
        return FindDiscordExecutableIn(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Discord"));
    }

    private static bool IsPathRunning(string path)
    {
        if (String.IsNullOrWhiteSpace(path)) return false;
        foreach (Process process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path)))
        {
            try { if (String.Equals(process.MainModule.FileName, path, StringComparison.OrdinalIgnoreCase)) return true; }
            catch { }
            finally { process.Dispose(); }
        }
        return false;
    }

    private static bool IsLoopback(string host)
    {
        if (String.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) || host == "127.0.0.1" || host == "::1") return true;
        IPAddress address; return IPAddress.TryParse(host, out address) && IPAddress.IsLoopback(address);
    }

    private void LogEvent(string action, string detail)
    {
        if (eventLogger != null) { eventLogger(action, detail); return; }
        PackagedProxy.Log("ui", action, detail + "; proxyEnabled=" + ReadProxyEnabled());
    }
    private static int ReadProxyEnabled()
    {
        using (RegistryKey key = Registry.CurrentUser.OpenSubKey(ProxyRegistryPath, false)) return key == null ? -1 : Convert.ToInt32(key.GetValue("ProxyEnable", 0));
    }

    private static void RefreshInternetSettings()
    {
        InternetSetOption(IntPtr.Zero, 39, IntPtr.Zero, 0); InternetSetOption(IntPtr.Zero, 37, IntPtr.Zero, 0);
    }

    private static string Quote(string value) { return "\"" + value.Replace("\"", "\\\"") + "\""; }
    private static string QuoteIfNeeded(string value) { return value.IndexOf(' ') >= 0 ? Quote(value) : value; }
}

internal sealed class RunningAppsDialog : Form
{
    private readonly ListView list = new ListView();
    private readonly List<AppCandidate> candidates;
    public List<AppCandidate> SelectedCandidates { get; private set; }

    public RunningAppsDialog(List<AppCandidate> items)
    {
        candidates = items;
        SelectedCandidates = new List<AppCandidate>();
        Text = "选择正在运行的应用";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(650, 430);
        Font = new Font("Microsoft YaHei UI", 9F);
        list.Location = new Point(16, 16); list.Size = new Size(618, 350); list.View = View.Details; list.CheckBoxes = true; list.FullRowSelect = true; list.GridLines = true;
        list.Columns.Add("应用", 280); list.Columns.Add("PID", 70); list.Columns.Add("程序位置", 250);
        foreach (AppCandidate item in items) { ListViewItem row = new ListViewItem(item.Name); row.Tag = item; row.SubItems.Add(item.ProcessId.ToString()); row.SubItems.Add(item.Path); list.Items.Add(row); }
        Controls.Add(list);
        Button ok = new Button(); ok.Text = "加入箩筐"; ok.Location = new Point(438, 382); ok.Size = new Size(94, 32); ok.Click += delegate { SelectedCandidates = list.CheckedItems.Cast<ListViewItem>().Select(i => (AppCandidate)i.Tag).ToList(); if (SelectedCandidates.Count == 0) return; DialogResult = DialogResult.OK; Close(); }; Controls.Add(ok);
        Button cancel = new Button(); cancel.Text = "取消"; cancel.Location = new Point(540, 382); cancel.Size = new Size(94, 32); cancel.DialogResult = DialogResult.Cancel; Controls.Add(cancel);
        AcceptButton = ok; CancelButton = cancel;
    }
}

internal sealed class DesktopAppsDialog : Form
{
    private readonly ListView list = new ListView();
    public List<DesktopAppCandidate> SelectedCandidates { get; private set; }
    public bool BrowseOtherFile { get; private set; }

    public DesktopAppsDialog(List<DesktopAppCandidate> items)
    {
        SelectedCandidates = new List<DesktopAppCandidate>();
        Text = "从全部桌面选择应用";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(690, 480);
        MinimumSize = new Size(620, 400);
        Font = new Font("Microsoft YaHei UI", 9F);

        Label hint = new Label();
        hint.Text = "这里同时显示个人桌面和公共桌面的应用快捷方式。文件夹和文档不会显示。";
        hint.Location = new Point(16, 14); hint.Size = new Size(650, 24); hint.ForeColor = Color.FromArgb(93, 103, 116);
        Controls.Add(hint);

        list.Location = new Point(16, 44); list.Size = new Size(658, 368); list.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        list.View = View.Details; list.CheckBoxes = true; list.FullRowSelect = true; list.GridLines = true; list.HideSelection = false;
        list.Columns.Add("应用", 250); list.Columns.Add("所在桌面", 105); list.Columns.Add("快捷方式位置", 285);
        foreach (DesktopAppCandidate item in items)
        {
            ListViewItem row = new ListViewItem(item.Name); row.Tag = item; row.SubItems.Add(item.DesktopLocation); row.SubItems.Add(item.ShortcutPath); list.Items.Add(row);
        }
        Controls.Add(list);

        Button browse = new Button(); browse.Text = "从其他位置选择…"; browse.Location = new Point(16, 428); browse.Size = new Size(140, 34); browse.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
        browse.Click += delegate { BrowseOtherFile = true; DialogResult = DialogResult.Retry; Close(); }; Controls.Add(browse);
        Button ok = new Button(); ok.Text = "加入箩筐"; ok.Location = new Point(474, 428); ok.Size = new Size(94, 34); ok.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        ok.Click += delegate { SelectedCandidates = list.CheckedItems.Cast<ListViewItem>().Select(i => (DesktopAppCandidate)i.Tag).ToList(); if (SelectedCandidates.Count == 0) return; DialogResult = DialogResult.OK; Close(); }; Controls.Add(ok);
        Button cancel = new Button(); cancel.Text = "取消"; cancel.Location = new Point(580, 428); cancel.Size = new Size(94, 34); cancel.Anchor = AnchorStyles.Bottom | AnchorStyles.Right; cancel.DialogResult = DialogResult.Cancel; Controls.Add(cancel);
        AcceptButton = ok; CancelButton = cancel;
    }
}

internal sealed class InstalledAppsDialog : Form
{
    private readonly TextBox searchBox = new TextBox();
    private readonly ListView list = new ListView();
    private readonly Label countLabel = new Label();
    private readonly Label hintLabel = new Label();
    private readonly List<InstalledAppCandidate> candidates;
    private readonly HashSet<string> selectedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private bool rebuilding;
    public List<InstalledAppCandidate> SelectedCandidates { get; private set; }

    public InstalledAppsDialog(List<InstalledAppCandidate> items)
    {
        candidates = items ?? new List<InstalledAppCandidate>();
        SelectedCandidates = new List<InstalledAppCandidate>();
        Text = "已安装应用库";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(820, 560);
        MinimumSize = new Size(720, 460);
        Font = new Font("Microsoft YaHei UI", 9F);
        BackColor = Color.FromArgb(246, 248, 251);

        Label title = new Label();
        title.Text = "搜索已安装应用"; title.Location = new Point(18, 16); title.Size = new Size(130, 24);
        title.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold); Controls.Add(title);
        searchBox.Location = new Point(150, 13); searchBox.Size = new Size(430, 26); searchBox.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        searchBox.TextChanged += delegate { RebuildList(); }; Controls.Add(searchBox);
        countLabel.Location = new Point(594, 16); countLabel.Size = new Size(206, 23); countLabel.TextAlign = ContentAlignment.TopRight;
        countLabel.Anchor = AnchorStyles.Top | AnchorStyles.Right; countLabel.ForeColor = Color.FromArgb(93, 103, 116); Controls.Add(countLabel);

        hintLabel.Text = "“已适配”可直接使用；“通用尝试”不保证采用代理；灰色项目只识别、不允许加入。";
        hintLabel.Location = new Point(18, 48); hintLabel.Size = new Size(780, 24); hintLabel.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        hintLabel.ForeColor = Color.FromArgb(93, 103, 116); Controls.Add(hintLabel);

        list.Location = new Point(18, 78); list.Size = new Size(782, 414); list.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        list.View = View.Details; list.CheckBoxes = true; list.FullRowSelect = true; list.GridLines = true; list.HideSelection = false;
        list.Columns.Add("应用", 220); list.Columns.Add("兼容性", 235); list.Columns.Add("来源", 150); list.Columns.Add("程序位置", 250);
        list.ItemCheck += OnItemCheck;
        Controls.Add(list);

        Button ok = new Button(); ok.Text = "加入箩筐"; ok.Location = new Point(594, 510); ok.Size = new Size(98, 34);
        ok.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        ok.Click += delegate
        {
            SelectedCandidates = candidates.Where(c => c.CanAdd && selectedKeys.Contains(c.Key)).ToList();
            if (SelectedCandidates.Count == 0)
            {
                MessageBox.Show(this, "请先勾选至少一个可以加入的应用。", "尚未选择应用", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            DialogResult = DialogResult.OK; Close();
        };
        Controls.Add(ok);
        Button cancel = new Button(); cancel.Text = "取消"; cancel.Location = new Point(702, 510); cancel.Size = new Size(98, 34);
        cancel.Anchor = AnchorStyles.Bottom | AnchorStyles.Right; cancel.DialogResult = DialogResult.Cancel; Controls.Add(cancel);
        AcceptButton = ok; CancelButton = cancel;
        RebuildList();
    }

    private void OnItemCheck(object sender, ItemCheckEventArgs e)
    {
        if (rebuilding || e.Index < 0 || e.Index >= list.Items.Count) return;
        InstalledAppCandidate candidate = list.Items[e.Index].Tag as InstalledAppCandidate;
        if (candidate == null) return;
        if (!candidate.CanAdd)
        {
            e.NewValue = CheckState.Unchecked;
            hintLabel.ForeColor = Color.FromArgb(184, 116, 17);
            hintLabel.Text = candidate.Name + " 目前只有应用标识，没有可注入代理的启动程序，因此不能加入。";
            return;
        }
        if (e.NewValue == CheckState.Checked) selectedKeys.Add(candidate.Key);
        else selectedKeys.Remove(candidate.Key);
    }

    private void RebuildList()
    {
        string keyword = searchBox.Text.Trim();
        IEnumerable<InstalledAppCandidate> filtered = candidates;
        if (!String.IsNullOrWhiteSpace(keyword))
            filtered = filtered.Where(c => (c.Name ?? "").IndexOf(keyword, StringComparison.CurrentCultureIgnoreCase) >= 0
                || (c.Source ?? "").IndexOf(keyword, StringComparison.CurrentCultureIgnoreCase) >= 0
                || (c.Compatibility ?? "").IndexOf(keyword, StringComparison.CurrentCultureIgnoreCase) >= 0);
        List<InstalledAppCandidate> visible = filtered.ToList();
        rebuilding = true;
        list.BeginUpdate();
        try
        {
            list.Items.Clear();
            foreach (InstalledAppCandidate candidate in visible)
            {
                ListViewItem row = new ListViewItem(candidate.Name); row.Tag = candidate;
                row.SubItems.Add(candidate.Compatibility); row.SubItems.Add(candidate.Source); row.SubItems.Add(candidate.CanAdd ? candidate.Path : "—");
                row.Checked = candidate.CanAdd && selectedKeys.Contains(candidate.Key);
                if (!candidate.CanAdd) row.ForeColor = Color.FromArgb(140, 147, 157);
                else if (candidate.Compatibility.StartsWith("已适配", StringComparison.Ordinal)) row.ForeColor = Color.FromArgb(25, 135, 84);
                list.Items.Add(row);
            }
        }
        finally { list.EndUpdate(); rebuilding = false; }
        int addable = visible.Count(c => c.CanAdd);
        countLabel.Text = visible.Count + " 项 · " + addable + " 项可加入";
    }
}
