using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TinySticky {
    internal static class Program {
        [STAThread]
        static int Main(string[] args) {
            string command = args != null && args.Length > 0 ? args[0] : "";
            try {
                if (command == "--self-test") return SelfTest(args.Length > 1 ? args[1] : null);
                if (command == "--scan") return Scan(args.Length > 1 ? args[1] : null);
                if (command == "--snapshot") {
                    var shot = new SnapshotOptions();
                    for (int i = 1; i < args.Length; i++) {
                        string arg = args[i];
                        if (arg == "--live") shot.Live = true;
                        else if (arg == "--collapsed") shot.Collapsed = true;
                        else if (arg == "--all") shot.AllUnknown = true;
                        else if (arg == "--theme" && i + 1 < args.Length) shot.Theme = args[++i];
                        else if (arg == "--scale" && i + 1 < args.Length)
                            shot.Scale = Math.Max(1, Math.Min(3, double.Parse(args[++i], CultureInfo.InvariantCulture)));
                        else shot.Path = arg;
                    }
                    return Snapshot(shot);
                }
                if (command == "--write-icon") return WriteIcon(args.Length > 1 ? args[1] : "app.ico");
                return Run();
            } catch (Exception ex) {
                Log(ex);
                EnsureConsole();
                Console.Error.WriteLine(ex);
                return 1;
            }
        }

        static int Run() {
            bool created;
            using (var mutex = new Mutex(true, @"Local\TinySticky", out created)) {
                if (!created) {
                    ActivateOther();
                    return 0;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e) { Log(e.Exception); };
                AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e) {
                    Log(e.ExceptionObject as Exception);
                };
                Application.Run(new StickyForm(SettingsStore.Load(), true));
                return 0;
            }
        }

        static int Scan(string reportPath) {
            EnsureConsole();
            Board board = BoardBuilder.Build(null);
            var buffer = new StringWriter();
            TextWriter previous = Console.Out;
            Console.SetOut(buffer);
            PrintBoard(board);
            Console.SetOut(previous);
            string report = buffer.ToString();
            Console.WriteLine(report);
            if (!string.IsNullOrEmpty(reportPath))
                File.WriteAllText(reportPath, report, new UTF8Encoding(false));
            return board.ScanFailed ? 1 : 0;
        }

        static int WriteIcon(string path) {
            if (string.Equals(Path.GetExtension(path), ".png", StringComparison.OrdinalIgnoreCase)) IconArt.WritePng(path, 256);
            else IconArt.WriteIco(path);
            EnsureConsole();
            Console.WriteLine(Path.GetFullPath(path));
            return 0;
        }

        sealed class SnapshotOptions {
            public string Path = "preview.png";
            public bool Live;
            public bool Collapsed;
            public bool AllUnknown;
            public string Theme;
            public double Scale = 1;
        }

        static int Snapshot(SnapshotOptions shot) {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Board board = shot.Live ? BoardBuilder.Build(null) : SampleBoard();
            string note = shot.Live ? null : "示例提醒：周五 18:00 重启 MinIO，有事找值班同学";
            WindowSettings settings = WindowSettings.CreateDefault();
            if (!string.IsNullOrEmpty(shot.Theme)) settings.theme = shot.Theme;
            settings.collapsed = shot.Collapsed;
            using (var form = new StickyForm(settings, false, note)) {
                form.FixedDpi = (int)Math.Round(96 * shot.Scale);
                if (shot.AllUnknown) form.ShowAllUnknown();
                IntPtr handle = form.Handle;
                if (handle == IntPtr.Zero) return 1;
                form.SetBoard(board);
                // GDI text drops anti-aliasing on 32-bit bitmaps, so draw on an opaque one.
                using (var bitmap = new Bitmap(Math.Max(1, form.ClientSize.Width), Math.Max(1, form.ClientSize.Height), PixelFormat.Format24bppRgb)) {
                    using (Graphics graphics = Graphics.FromImage(bitmap)) {
                        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                        form.Render(graphics);
                    }
                    string full = Path.GetFullPath(shot.Path);
                    Directory.CreateDirectory(Path.GetDirectoryName(full));
                    bitmap.Save(full, ImageFormat.Png);
                }
            }
            EnsureConsole();
            Console.WriteLine(Path.GetFullPath(shot.Path));
            return 0;
        }

        // Fixed data so the preview shows every state and looks the same on every machine.
        static Board SampleBoard() {
            List<ServiceDefinition> services = Catalog.Parse(
                "[{\"name\":\"MinIO\",\"ports\":[{\"port\":9000,\"label\":\"API\"},{\"port\":9001,\"label\":\"控制台\"}]}," +
                "{\"name\":\"测试服务\",\"ports\":[{\"port\":5000,\"label\":\"后台\"},{\"port\":8082,\"label\":\"代理\"}," +
                "{\"port\":8083,\"label\":\"抓包\"},{\"port\":8899,\"label\":\"API\"}]}," +
                "{\"name\":\"报表\",\"ports\":[{\"port\":7000,\"label\":\"页面\"}]}," +
                "{\"name\":\"Gitea\",\"health\":\"http://127.0.0.1:3000/api/healthz\",\"ports\":[{\"port\":3000,\"label\":\"页面\"}]}," +
                "{\"name\":\"DeepSeek Harness\",\"process\":\"DeepSeek Harness\"}]",
                null,
                null).Services;
            var listeners = new List<Listener> {
                Listen(9000, 10, "minio", false), Listen(9001, 10, "minio", false),
                Listen(5000, 20, "python", false), Listen(8082, 20, "python", false), Listen(8899, 20, "python", false),
                Listen(3000, 30, "gitea", false),
                Listen(37775, 40, "DeepSeek Harness", false), Listen(50532, 40, "DeepSeek Harness", true),
                Listen(6001, 50, "python", false),
                Listen(3199, 60, "node", false), Listen(5180, 60, "node", false),
                Listen(8440, 70, "DingTalk", true), Listen(56805, 70, "DingTalk", true), Listen(62910, 70, "DingTalk", true),
                Listen(42033, 80, "Code", true), Listen(56571, 80, "Code", true),
                Listen(15721, 90, "cc-switch", true),
                Listen(57521, 91, "MyClash", true)
            };
            Board board = Classifier.Classify(services, listeners);
            DateTime at = DateTime.Today.AddHours(9).AddMinutes(30);
            board.ScannedAt = at;
            board.CatalogPath = @"C:\srv\services.json";
            foreach (ServiceView service in board.Services) {
                if (service.Name == "Gitea") {
                    service.State = RunState.Unhealthy;
                    service.Since = at.AddMinutes(-4);
                } else if (service.Name == "测试服务") {
                    service.Since = at.AddMinutes(-18);
                } else if (service.Name == "报表") {
                    service.Since = at.AddMinutes(-50);
                }
            }
            return board;
        }

        static Listener Listen(int port, int pid, string process, bool loopback) {
            return new Listener { Port = port, Pid = pid, ProcessName = process, Loopback = loopback };
        }

        static int SelfTest(string reportPath) {
            EnsureConsole();
            var buffer = new StringWriter();
            TextWriter previous = Console.Out;
            Console.SetOut(buffer);
            int failed = 0;
            Action<bool, string> check = delegate(bool ok, string name) {
                Console.WriteLine((ok ? "OK  " : "FAIL ") + name);
                if (!ok) failed++;
            };

            CatalogLoad embedded = Catalog.Parse(Catalog.EmbeddedText(), null, null);
            check(embedded.Services.Count == 2, "embedded catalog has two services");
            check(embedded.Services[0].name == "MinIO", "first service is MinIO");
            check(embedded.Services[0].ports[1].label == "控制台", "chinese label survives");
            check(embedded.Services[1].ports.Count == 4, "rpa exposes four ports");

            CatalogLoad trimmed = Catalog.Parse(
                "[{\"name\":\"Demo\",\"ports\":[{\"port\":0,\"label\":\"bad\"},{\"port\":18021,\"label\":\"ok\"}]}]",
                "mem",
                null);
            check(trimmed.Services.Count == 1 && trimmed.Services[0].ports.Count == 1, "invalid port is dropped");
            check(trimmed.Services[0].ports[0].label == "ok", "valid port label is kept");
            check(Catalog.Parse("{}", null, null).Error != null, "object catalog is rejected");

            var partialListeners = new List<Listener> {
                new Listener { Port = 9000, Pid = 10, ProcessName = "minio", Loopback = false },
                new Listener { Port = 135, Pid = 800, ProcessName = "svchost", Loopback = false },
                new Listener { Port = 18021, Pid = 99, ProcessName = "python", Loopback = true }
            };
            Board partial = Classifier.Classify(embedded.Services, partialListeners);
            check(partial.Services[0].State == RunState.Partial, "minio is partial when console is down");
            check(partial.Services[1].State == RunState.Down, "rpa is down when nothing listens");
            check(partial.Unknown.Count == 1 && partial.Unknown[0].Port == 18021, "python is unregistered");
            check(partial.Unknown[0].LoopbackOnly, "loopback-only flag");
            var hidden = new List<Listener> {
                new Listener { Port = 49664, Pid = 1608, ProcessName = "pid 1608", Loopback = false },
                new Listener { Port = 18022, Pid = 50, ProcessName = "node", Loopback = false }
            };
            Board unnamed = Classifier.Classify(new List<ServiceDefinition>(), hidden);
            check(unnamed.Unknown.Count == 1 && unnamed.Unknown[0].Port == 18022, "unnamed system pid is hidden");

            var ownedBySystem = new List<Listener> {
                new Listener { Port = 9000, Pid = 4, ProcessName = "svchost", Loopback = true },
                new Listener { Port = 9001, Pid = 4, ProcessName = "svchost", Loopback = true }
            };
            var minioOnly = new List<ServiceDefinition> { embedded.Services[0] };
            Board systemOwned = Classifier.Classify(minioOnly, ownedBySystem);
            check(systemOwned.Services[0].State == RunState.Up, "catalog port counts even if the process is svchost");
            check(systemOwned.Unknown.Count == 0, "claimed system port is not listed as unregistered");
            check(systemOwned.Services[0].LocalOnly, "both listeners are loopback-only");

            var loopbackAndAny = new List<Listener> {
                new Listener { Port = 5000, Pid = 3, ProcessName = "python", Loopback = true },
                new Listener { Port = 5000, Pid = 3, ProcessName = "python", Loopback = false }
            };
            Board mixed = Classifier.Classify(new List<ServiceDefinition> { embedded.Services[1] }, loopbackAndAny);
            check(mixed.Services[0].State == RunState.Partial, "one of four rpa ports is up");
            check(!mixed.Services[0].Ports[0].LoopbackOnly, "a public socket clears loopback-only");

            check(!Health.Probe("http://127.0.0.1:1/", 800), "closed port is unhealthy");
            check(ProbeRedirect(), "a redirect counts as healthy");
            var memory = new HealthMemory(2);
            check(!memory.Failing("svc", false) && memory.Failing("svc", false), "two failed probes in a row mark a service unhealthy");
            check(!memory.Failing("svc", true) && !memory.Failing("svc", false), "a good probe resets the count");

            CatalogLoad withProcess = Catalog.Parse(
                "[{\"name\":\"Harness\",\"process\":\"DeepSeek Harness.exe\"}," +
                "{\"name\":\"钉钉\",\"process\":\"DingTalk\",\"ports\":[{\"port\":8440}]},{\"name\":\"空\"}]",
                null,
                null);
            check(withProcess.Services.Count == 2 && withProcess.Services[0].ports.Count == 0
                && withProcess.Services[0].process == "DeepSeek Harness", "process-only entry is kept and .exe is dropped");
            var processListeners = new List<Listener> {
                Listen(37775, 7, "DeepSeek Harness", false),
                Listen(60411, 7, "deepseek harness", true),
                Listen(8440, 8, "DingTalk", true),
                Listen(56805, 8, "DingTalk", true),
                Listen(6001, 9, "python", false)
            };
            Board byProcess = Classifier.Classify(withProcess.Services, processListeners);
            check(byProcess.Services[0].State == RunState.Up && byProcess.Services[0].Ports.Count == 2, "process entry lists the ports it holds now");
            check(byProcess.Services[1].State == RunState.Up && byProcess.Services[1].Ports.Count == 2, "fixed port plus the process's other ports");
            check(byProcess.Unknown.Count == 1 && byProcess.Unknown[0].Port == 6001, "ports held by a listed process are not unregistered");
            Board processDown = Classifier.Classify(withProcess.Services, new List<Listener>());
            check(processDown.Services[0].State == RunState.Down && processDown.Services[0].Ports.Count == 0, "process entry is down when it listens nowhere");

            var scattered = new List<Listener> {
                Listen(56805, 8, "DingTalk", true),
                Listen(8440, 8, "DingTalk", true),
                Listen(6001, 9, "python", false),
                Listen(3199, 10, "node", true),
                Listen(5180, 10, "node", false)
            };
            Board grouped = Classifier.Classify(new List<ServiceDefinition>(), scattered);
            check(grouped.UnknownGroups.Count == 3, "unregistered ports are grouped by process");
            check(grouped.UnknownGroups[0].Name == "node" && grouped.UnknownGroups[1].Name == "python"
                && grouped.UnknownGroups[2].Name == "DingTalk", "programs reachable from outside come first");

            check(SharedNote.Clean("  周五\r\n重启   MinIO ") == "周五 重启 MinIO", "note is kept on one line");
            check(SharedNote.Clean(new string('字', 260)).Length == 200, "note is capped at 200 characters");

            string scratch = ScratchDir();
            check(scratch != null, "scratch folder is writable");
            if (scratch != null) {
                try {
                    string path = Path.Combine(scratch, "services.json");
                    File.WriteAllText(path, Catalog.EmbeddedText(), new UTF8Encoding(true));
                    Catalog.Upsert(path, "钉钉", "DingTalk", new List<int> { 8440, 56805, 62910 });
                    Catalog.Upsert(path, "Harness", "DeepSeek Harness", new List<int> { 60411 });
                    Catalog.Upsert(path, "脚本", "python", new List<int> { 6001 });
                    Catalog.Upsert(path, "脚本服务", "python", new List<int> { 6001 });
                    CatalogLoad saved = Catalog.Parse(File.ReadAllText(path), path, null);
                    ServiceDefinition ding = Find(saved, "钉钉");
                    check(ding != null && ding.ports.Count == 1 && ding.ports[0].port == 8440 && ding.process == "DingTalk",
                        "rename pins fixed ports and follows the process for random ones");
                    ServiceDefinition harness = Find(saved, "Harness");
                    check(harness != null && harness.ports.Count == 0 && harness.process == "DeepSeek Harness",
                        "random-only ports are registered by process name");
                    ServiceDefinition script = Find(saved, "脚本服务");
                    check(Find(saved, "脚本") == null && script != null && script.process == null,
                        "renaming the same ports updates in place and python is never matched by name");
                    check(saved.Services.Count == 5 && saved.Services[0].name == "MinIO"
                        && saved.Services[0].ports[1].label == "控制台" && saved.Services[0].health != null,
                        "existing entries survive a rewrite");
                    check(!File.Exists(path + ".tmp"), "no temp file is left behind");
                } catch (Exception ex) {
                    check(false, "catalog upsert: " + ex.Message);
                } finally {
                    try {
                        Directory.Delete(scratch, true);
                    } catch {
                    }
                }
            }

            List<Listener> live = PortScanner.Scan();
            bool sane = live.Count > 0;
            foreach (Listener listener in live) {
                if (listener.Port < 1 || listener.Port > 65535 || string.IsNullOrEmpty(listener.ProcessName))
                    sane = false;
            }
            check(sane, "live scan returned " + live.Count + " sockets");
            Console.SetOut(previous);
            string report = buffer.ToString();
            Console.WriteLine(report);
            if (!string.IsNullOrEmpty(reportPath))
                File.WriteAllText(reportPath, report, new UTF8Encoding(false));
            return failed == 0 ? 0 : 1;
        }

        static ServiceDefinition Find(CatalogLoad load, string name) {
            foreach (ServiceDefinition svc in load.Services) {
                if (svc.name == name) return svc;
            }
            return null;
        }

        static string ScratchDir() {
            foreach (string root in new[] { Path.GetTempPath(), AppDomain.CurrentDomain.BaseDirectory }) {
                try {
                    string dir = Path.Combine(root, "TinySticky-self-test-" + Process.GetCurrentProcess().Id);
                    Directory.CreateDirectory(dir);
                    string probe = Path.Combine(dir, "probe");
                    File.WriteAllText(probe, "");
                    File.Delete(probe);
                    return dir;
                } catch {
                }
            }
            return null;
        }

        static bool ProbeRedirect() {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try {
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                Task serve = Task.Run(delegate {
                    using (TcpClient client = listener.AcceptTcpClient())
                    using (NetworkStream stream = client.GetStream()) {
                        stream.ReadTimeout = 2000;
                        stream.Read(new byte[2048], 0, 2048);
                        byte[] reply = Encoding.ASCII.GetBytes(
                            "HTTP/1.1 302 Found\r\nLocation: /login\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                        stream.Write(reply, 0, reply.Length);
                    }
                });
                bool ok = Health.Probe("http://127.0.0.1:" + port + "/", 2000);
                try {
                    serve.Wait(2000);
                } catch {
                }
                return ok;
            } finally {
                listener.Stop();
            }
        }

        internal static void PrintBoard(Board board) {
            Console.WriteLine(board.ScanFailed ? "scan failed" : "scan ok");
            if (!string.IsNullOrEmpty(board.CatalogError)) Console.WriteLine("catalog: " + board.CatalogError);
            Console.WriteLine("catalog file: " + (board.CatalogPath ?? "(embedded)"));
            foreach (ServiceView service in board.Services) {
                Console.WriteLine(service.Name + "  " + service.State + (service.LocalOnly ? "  local" : "")
                    + (string.IsNullOrEmpty(service.Process) ? "" : "  process " + service.Process));
                foreach (PortView port in service.Ports)
                    Console.WriteLine("  " + port.Port + " " + port.Label + "  " + (port.Listening ? "listen" : "down"));
            }
            Console.WriteLine("unknown " + board.UnknownGroups.Count + " programs, " + board.Unknown.Count + " ports");
            foreach (UnknownView item in board.Unknown)
                Console.WriteLine("  " + item.Port + "  " + item.ProcessName + "  pid " + item.Pid + (item.LoopbackOnly ? "  local" : ""));
        }

        internal static void Log(Exception ex) {
            if (ex == null) return;
            try {
                Directory.CreateDirectory(SettingsStore.Dir);
                File.AppendAllText(
                    Path.Combine(SettingsStore.Dir, "error.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + ex + Environment.NewLine);
            } catch {
            }
        }

        static void EnsureConsole() {
            if (!AttachConsole(-1)) AllocConsole();
            try {
                var stdout = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
                var stderr = new StreamWriter(Console.OpenStandardError()) { AutoFlush = true };
                Console.SetOut(stdout);
                Console.SetError(stderr);
                Console.OutputEncoding = Encoding.UTF8;
            } catch {
            }
        }

        static void ActivateOther() {
            int me = Process.GetCurrentProcess().Id;
            foreach (Process process in Process.GetProcessesByName("TinySticky")) {
                if (process.Id == me || process.MainWindowHandle == IntPtr.Zero) continue;
                ShowWindow(process.MainWindowHandle, 9);
                SetForegroundWindow(process.MainWindowHandle);
                return;
            }
        }

        [DllImport("kernel32.dll")]
        static extern bool AttachConsole(int processId);

        [DllImport("kernel32.dll")]
        static extern bool AllocConsole();

        [DllImport("user32.dll")]
        static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        static extern bool ShowWindow(IntPtr hWnd, int command);
    }
}
