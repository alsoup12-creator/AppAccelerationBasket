using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Forms;

class BasketUiTests
{
    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    static extern bool IsIconic(IntPtr window);

    [DllImport("user32.dll")]
    static extern bool ShowWindow(IntPtr window, int command);

    [DllImport("user32.dll")]
    static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    static extern uint GetDpiForWindow(IntPtr window);

    [DllImport("user32.dll")]
    static extern IntPtr WindowFromPoint(Point point);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetWindowText(IntPtr window, StringBuilder text, int size);

    sealed class VpnAuxiliaryWindow : NativeWindow, IDisposable
    {
        public VpnAuxiliaryWindow()
        {
            CreateHandle(new CreateParams
            {
                Style = unchecked((int)0x80000000), // WS_POPUP
                X = 50, Y = 50, Width = 300, Height = 180
            });
            ShowWindow(Handle, 8);
        }

        public void Dispose() { DestroyHandle(); }
    }

    static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
    static T Field<T>(BasketForm form, string name)
    {
        return (T)typeof(BasketForm).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
    }
    static void Set(BasketForm form, string name, object value)
    {
        typeof(BasketForm).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form, value);
    }
    static void Refresh(BasketForm form)
    {
        typeof(BasketForm).GetMethod("RefreshEverything", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(form, null);
    }
    static void Click(Button button)
    {
        Check(button.Enabled, "button unexpectedly disabled: " + button.Text);
        typeof(Button).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(button, new object[] { EventArgs.Empty });
    }

    static bool WaitForUi(Func<bool> condition)
    {
        var timeout = Stopwatch.StartNew();
        do
        {
            Application.DoEvents();
            if (condition()) return true;
            Thread.Sleep(15);
        } while (timeout.ElapsedMilliseconds < 3000);
        return false;
    }

    static void CheckVpnButton(BasketForm form, string directory)
    {
        var vpnBox = Field<ComboBox>(form, "vpnBox");
        var button = Field<Button>(form, "openVpnButton");
        var feedback = Field<Label>(form, "feedback");
        string receipt = Path.Combine(directory, "vpn-launch.txt");
        string windowPath = Path.Combine(directory, "vpn-window.txt");
        string fixtureExe = Path.Combine(directory, "vpn-" + Guid.NewGuid().ToString("N") + ".exe");
        File.Copy(Assembly.GetExecutingAssembly().Location, fixtureExe);
        var runningVpn = new VpnProgram
        {
            Name = "VPN fixture",
            Path = fixtureExe,
            Arguments = "--vpn-launch-probe \"" + receipt + "\""
        };
        vpnBox.Items.Add(runningVpn);
        var startInfo = new ProcessStartInfo(fixtureExe, "--vpn-window-probe \"" + windowPath + "\"");
        using (Process fixture = Process.Start(startInfo))
        {
            try
            {
                vpnBox.SelectedItem = runningVpn;
                Check(button.Text.StartsWith("切回 VPN 界面"), "running VPN should offer to show its interface");
                Click(button);
                Check(feedback.Text.Contains("暂未找到界面"), "running VPN without a window should show inline feedback");

                File.WriteAllText(windowPath + ".show", "");
                Check(SpinWait.SpinUntil(() => File.Exists(windowPath), 5000), "VPN test window did not start");
                var window = new IntPtr(Int64.Parse(File.ReadAllText(windowPath)));
                Check(!IsWindowVisible(window), "VPN test window must start hidden");
                form.Show();
                form.Activate();
                Application.DoEvents();
                var findWindow = typeof(BasketForm).GetMethod("FindVpnWindow", BindingFlags.Static | BindingFlags.NonPublic);
                var selected = (IntPtr)findWindow.Invoke(null, new object[] { new HashSet<int> { fixture.Id } });
                var selectedTitle = new StringBuilder(128);
                GetWindowText(selected, selectedTitle, selectedTitle.Capacity);
                Check(selected == window, "VPN lookup must select the hidden main window while an auxiliary window is visible; selected title: " + selectedTitle);
                Click(button);
                Check(WaitForUi(() => button.Enabled && IsWindowVisible(window)),
                    "VPN must show the hidden main window even while an auxiliary window is visible: " + feedback.Text);
                bool foreground = GetForegroundWindow() == window;
                Check(feedback.Text.StartsWith("已切回") == foreground,
                    "switching must report success only if Windows activates the main window");
                if (foreground)
                {
                    Check(WindowFromPoint(new Point(110, 100)) == new IntPtr(Int64.Parse(File.ReadAllText(windowPath + ".button"))),
                        "the restored VPN control must receive mouse hit testing");
                    Console.WriteLine("UI VPN control accepts mouse hit testing PASS");
                }
                ShowWindow(window, 6);
                Check(SpinWait.SpinUntil(() => IsIconic(window), 2000), "VPN test window must be minimized");
                form.Activate();
                Application.DoEvents();
                Click(button);
                Check(WaitForUi(() => button.Enabled && !IsIconic(window)), "switching to VPN must restore its minimized window");
                Check(!File.Exists(receipt), "showing a running VPN must not launch it again");
            }
            finally
            {
                File.WriteAllText(windowPath + ".stop", "");
                Check(fixture.WaitForExit(6000), "VPN test process did not exit");
            }
        }
        Console.WriteLine("UI VPN running without a window, auxiliary window, hidden and minimized PASS");

        Refresh(form);
        Check(button.Text == "打开所选 VPN", "stopped VPN should offer to launch");
        Click(button);
        Check(SpinWait.SpinUntil(() => File.Exists(receipt), 10000) && feedback.Text.StartsWith("已打开"),
            "clicking Open VPN must launch a stopped VPN: " + feedback.Text);
        var processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(fixtureExe));
        foreach (var process in processes)
        {
            using (process) process.WaitForExit(2000);
        }
        Console.WriteLine("UI VPN launch when stopped PASS");
    }

    static int RunVpnWindowProbe(string windowPath)
    {
        string stop = windowPath + ".stop";
        if (!SpinWait.SpinUntil(() => File.Exists(windowPath + ".show") || File.Exists(stop), 5000)) return 1;
        if (File.Exists(stop)) return 0;
        using (var window = new Form())
        using (var auxiliary = new VpnAuxiliaryWindow())
        using (var timer = new System.Windows.Forms.Timer { Interval = 50 })
        {
            window.Text = "VPN fixture";
            window.FormBorderStyle = FormBorderStyle.None;
            window.StartPosition = FormStartPosition.Manual;
            window.Bounds = new Rectangle(50, 50, 300, 180);
            var control = new Button { Text = "Settings", Bounds = new Rectangle(20, 20, 130, 55) };
            window.Controls.Add(control);
            window.Show();
            window.Hide();
            var timeout = Stopwatch.StartNew();
            bool ready = false;
            timer.Tick += delegate
            {
                if (File.Exists(stop) || timeout.ElapsedMilliseconds > 10000) Application.ExitThread();
                else if (!ready)
                {
                    File.WriteAllText(windowPath + ".button", control.Handle.ToInt64().ToString());
                    File.WriteAllText(windowPath + ".tmp", window.Handle.ToInt64().ToString());
                    File.Move(windowPath + ".tmp", windowPath);
                    ready = true;
                }
            };
            timer.Start();
            Application.Run();
        }
        return 0;
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--vpn-window-probe") return RunVpnWindowProbe(args[1]);
        if (args.Length == 2 && args[0] == "--vpn-launch-probe")
        {
            File.WriteAllText(args[1], "");
            return 0;
        }
        string directory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ui-" + Guid.NewGuid().ToString("N"));
        TcpListener listener = null;
        try
        {
            string discordRoot = Path.Combine(directory, "discord-fixture");
            foreach (string v in new[] { "1.0.9", "1.0.10", "1.0.11" })
            {
                string folder = Path.Combine(discordRoot, "app-" + v);
                Directory.CreateDirectory(folder);
                if (v != "1.0.11") File.WriteAllText(Path.Combine(folder, "Discord.exe"), "fixture");
            }
            Check(BasketForm.FindDiscordExecutableIn(discordRoot) == Path.Combine(discordRoot, "app-1.0.10", "Discord.exe"), "Discord version discovery must select the newest installed executable numerically");
            var realBefore = WinInetProxy.Read();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            bool acceptHandshake = true;
            var server = new Thread(() => {
                try
                {
                    while (true)
                    {
                        using (var client = listener.AcceptTcpClient())
                        using (var stream = client.GetStream())
                        {
                            stream.ReadTimeout = 3000;
                            stream.Read(new byte[1024], 0, 1024);
                            string response = Volatile.Read(ref acceptHandshake) ? "HTTP/1.1 200 Connection established\r\n\r\n" : "HTTP/1.1 503 Unavailable\r\n\r\n";
                            byte[] bytes = Encoding.ASCII.GetBytes(response);
                            stream.Write(bytes, 0, bytes.Length);
                        }
                    }
                }
                catch (SocketException) { }
                catch (ObjectDisposedException) { }
            });
            server.IsBackground = true;
            server.Start();

            ProxySnapshot current = new ProxySnapshot { Flags = 11, Server = "local", Bypass = "local", Script = "" };
            int writes = 0;
            var session = new SystemProxySession(Path.Combine(directory, "lease.json"), () => current, f => {
                writes++;
                current = new ProxySnapshot { Flags = f, Server = current.Server, Bypass = current.Bypass, Script = current.Script };
            }, (a, d) => { });
            using (var form = new BasketForm(directory, session, (a, d) => { }))
            {
                Field<System.Windows.Forms.Timer>(form, "refreshTimer").Stop();
                Field<NumericUpDown>(form, "portBox").Value = port;
                var resume = Field<Button>(form, "resumeButton");
                var restore = Field<Button>(form, "restoreButton");
                var system = Field<Label>(form, "systemValue");
                var feedback = Field<Label>(form, "feedback");
                Check(resume.Enabled && !restore.Enabled && system.Text == "系统代理已开启", "initial system state");
                Check(Field<List<BasketApp>>(form, "apps").Count == 0, "test must need no selected app");
                Volatile.Write(ref acceptHandshake, false);
                Click(resume);
                Check(current.Flags == 11 && writes == 0 && !session.Active && resume.Enabled, "failed handshake must not change system mode");
                Console.WriteLine("UI proxy unavailable keeps original network PASS");
                Volatile.Write(ref acceptHandshake, true);
                for (int i = 0; i < 3; i++)
                {
                    Click(resume);
                    Check(current.Flags == 1 && restore.Enabled && !resume.Enabled && system.Text.StartsWith("专用加速模式"), "dedicated UI state");
                    Click(restore);
                    Check(current.Flags == 11 && !restore.Enabled && resume.Enabled && system.Text == "系统代理已开启", "restored UI state");
                }
                Check(Field<Dictionary<string, int>>(form, "launchedProcessIds").Count == 0 && Field<Dictionary<string, string>>(form, "launchedModes").Count == 0, "mode buttons must not launch apps");
                Console.WriteLine("UI two-button cycles with no selected app or app launches PASS");

                Click(resume);
                current.Server = "external-vpn-change";
                Refresh(form);
                Check(!system.Text.StartsWith("专用加速模式") && resume.Enabled && restore.Enabled, "external change must update status");
                Click(restore);
                Check(current.Server == "external-vpn-change" && feedback.Text.Contains("保留当前系统设置"), "external change feedback");
                Console.WriteLine("UI external change preservation and feedback PASS");

                int before = writes;
                Click(resume);
                Check(!session.Active && restore.Enabled && !resume.Enabled, "already direct requested mode UI");
                Click(restore);
                Check(current.Flags == 1 && writes == before && system.Text == "系统直连" && feedback.Text.Contains("原本就是直连"), "direct mode restoration UI");
                Console.WriteLine("UI direct mode without false proxy restoration PASS");

                Set(form, "launchReceiptPending", true);
                Refresh(form);
                Check(resume.Enabled, "independent mode switch must remain available after pending launch receipt");
                Set(form, "networkSwitchInProgress", true);
                Refresh(form);
                Check(!resume.Enabled && !restore.Enabled && !Field<Button>(form, "launchButton").Enabled && !Field<Button>(form, "normalLaunchButton").Enabled, "lock all mode and launch buttons while switching");
                Set(form, "networkSwitchInProgress", false);
                Refresh(form);
                Console.WriteLine("UI switching lock and pending launch recovery PASS");

                var stopped = new TcpListener(IPAddress.Loopback, 0);
                stopped.Start();
                int stoppedPort = ((IPEndPoint)stopped.LocalEndpoint).Port;
                stopped.Stop();
                current = new ProxySnapshot { Flags = 3, Server = "localhost:" + stoppedPort, Bypass = "", Script = "" };
                session.Enter();
                Refresh(form);
                Click(restore);
                Check(current.Flags == 1 && !session.Active && feedback.Text.Contains("端口不可用"),
                    "restore button must report unavailable local proxy and retain direct mode");
                Console.WriteLine("UI stopped proxy restore button and feedback PASS");

                string legacy = "{\"ProxyEnable\":{\"Exists\":true,\"Value\":1},\"ProxyServer\":{\"Exists\":true,\"Value\":\"localhost:" + stoppedPort + "\"}}";
                string legacyPath = Path.Combine(directory, "windows-proxy-backup.json");
                File.WriteAllText(legacyPath, legacy);
                Refresh(form);
                Click(restore);
                Check(current.Flags == 1 && !File.Exists(legacyPath) && feedback.Text.Contains("端口不可用"),
                    "legacy backup must not enable a dead local proxy");
                Console.WriteLine("UI legacy proxy backup protection PASS");

                current.Flags = 3;
                session.Enter();
                using (var recoveredForm = new BasketForm(directory, session, (a, d) => { }))
                {
                    Field<System.Windows.Forms.Timer>(recoveredForm, "refreshTimer").Stop();
                    Check(current.Flags == 1 && !session.Active
                        && Field<Label>(recoveredForm, "feedback").Text.Contains("端口不可用"),
                        "startup recovery must keep direct mode with a stopped proxy");
                }
                Console.WriteLine("UI startup recovery with stopped proxy PASS");

                foreach (string name in new[] { "launchButton", "normalLaunchButton", "restoreButton", "resumeButton" })
                {
                    var button = Field<Button>(form, name);
                    Check(form.ClientRectangle.Contains(button.Bounds), "button out of bounds: " + name);
                    var measured = TextRenderer.MeasureText(button.Text, button.Font);
                    Check(measured.Width + 12 < button.Width && measured.Height + 10 < button.Height, "button text clipping: " + name);
                }
                Check(restore.Right < resume.Left, "mode buttons overlap");
                var listTitle = Field<Label>(form, "basketTitle");
                var logLink = Field<LinkLabel>(form, "logsLink");
                Size defaultClient = form.ClientSize;
                foreach (Size client in new[] { new Size(900, 640), defaultClient, new Size(1100, 800) })
                {
                    form.ClientSize = client;
                    Check(listTitle.Right < form.Controls["addCodexButton"].Left, "application title overlaps Add Codex");
                    Check(feedback.Right < logLink.Left && logLink.Bottom < Field<Button>(form, "launchButton").Top
                        && form.ClientRectangle.Contains(logLink.Bounds), "log link overlaps footer controls");
                }
                form.ClientSize = defaultClient;
                foreach (string name in new[] { "vpnBox", "presetBox", "typeBox" })
                    Check(Field<ComboBox>(form, name).FlatStyle == FlatStyle.Standard, "combo boxes must use native DPI painting");
                uint dpiBeforeTray = GetDpiForWindow(form.Handle);
                int desktopProcess = Task.Run(() => AutomationElement.RootElement.Current.ProcessId).GetAwaiter().GetResult();
                Check(desktopProcess >= 0 && dpiBeforeTray > 0 && GetDpiForWindow(form.Handle) == dpiBeforeTray,
                    "initializing Windows tray automation must not change Basket window DPI");
                Console.WriteLine("UI DPI remains stable when tray automation loads PASS");
                CheckVpnButton(form, directory);
                form.ShowInTaskbar = false;
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-16000, -16000);
                form.Show();
                Application.DoEvents();
                using (var preview = new Bitmap(form.Width, form.Height))
                {
                    form.DrawToBitmap(preview, new Rectangle(0, 0, form.Width, form.Height));
                    preview.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ui-v0.1.3.png"), ImageFormat.Png);
                }
                Console.WriteLine("UI layout and text fit PASS");
            }
            Check(realBefore.Same(WinInetProxy.Read()), "tests must not modify real system proxy");
            Console.WriteLine("Real Windows proxy unchanged PASS");
            listener.Stop();
            server.Join(3000);
            return 0;
        }
        catch (Exception e) { Console.WriteLine(e); return 1; }
        finally
        {
            if (listener != null) listener.Stop();
            if (Directory.Exists(directory))
            {
                Check(Path.GetFullPath(directory).StartsWith(Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory), StringComparison.OrdinalIgnoreCase), "cleanup outside test output directory");
                Directory.Delete(directory, true);
            }
        }
    }
}
