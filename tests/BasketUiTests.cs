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
using System.Windows.Forms;

class BasketUiTests
{
    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    static extern bool IsIconic(IntPtr window);

    [DllImport("user32.dll")]
    static extern bool ShowWindow(IntPtr window, int command);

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
                Click(button);
                Check(SpinWait.SpinUntil(() => IsWindowVisible(window), 2000),
                    "switching to VPN must show its hidden window: " + feedback.Text);
                ShowWindow(window, 6);
                Check(SpinWait.SpinUntil(() => IsIconic(window), 2000), "VPN test window must be minimized");
                Click(button);
                Check(SpinWait.SpinUntil(() => !IsIconic(window), 2000), "switching to VPN must restore its minimized window");
                Check(!File.Exists(receipt), "showing a running VPN must not launch it again");
            }
            finally
            {
                File.WriteAllText(windowPath + ".stop", "");
                Check(fixture.WaitForExit(6000), "VPN test process did not exit");
            }
        }
        Console.WriteLine("UI VPN running without a window, hidden and minimized PASS");

        Refresh(form);
        Check(button.Text == "打开所选 VPN", "stopped VPN should offer to launch");
        Click(button);
        Check(SpinWait.SpinUntil(() => File.Exists(receipt), 5000) && feedback.Text.StartsWith("已打开"),
            "clicking Open VPN must launch a stopped VPN");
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
        using (var timer = new System.Windows.Forms.Timer { Interval = 50 })
        {
            window.Text = "VPN fixture";
            window.StartPosition = FormStartPosition.Manual;
            window.Location = new Point(-16000, -16000);
            window.Show();
            window.Hide();
            var timeout = Stopwatch.StartNew();
            bool ready = false;
            timer.Tick += delegate
            {
                if (File.Exists(stop) || timeout.ElapsedMilliseconds > 10000) Application.ExitThread();
                else if (!ready)
                {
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
