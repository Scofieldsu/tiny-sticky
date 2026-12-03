using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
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
            // Built without a target framework attribute, .NET falls back to TLS 1.0, which DingTalk and Teams refuse.
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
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
                        else if (arg == "--notify") shot.Notify = true;
                        else if (arg == "--messages") shot.Messages = true;
                        else if (arg == "--theme" && i + 1 < args.Length) shot.Theme = args[++i];
                        else if (arg == "--scale" && i + 1 < args.Length)
                            shot.Scale = Math.Max(1, Math.Min(3, double.Parse(args[++i], CultureInfo.InvariantCulture)));
                        else shot.Path = arg;
                    }
                    return Snapshot(shot);
                }
                if (command == "--write-icon") return WriteIcon(args.Length > 1 ? args[1] : "app.ico");
                if (command == "--notify-test") return NotifyTest();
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
            public bool Notify;
            public bool Messages;
            public string Theme;
            public double Scale = 1;
        }

        static int NotifyTest() {
            EnsureConsole();
            NotifyLoad load = NotifyConfig.Load();
            Console.WriteLine("notify file: " + (load.Path ?? "(none)"));
            if (!string.IsNullOrEmpty(load.Error)) {
                Console.WriteLine("notify: " + load.Error);
                return 1;
            }
            if (!load.Config.AnyChannel) {
                Console.WriteLine("no channel is enabled and complete");
                return 1;
            }
            List<string> names = Catalog.Load().Services.Where(svc => svc.notify == true).Select(svc => svc.name).ToList();
            bool ok = true;
            foreach (KeyValuePair<string, SendResult> result in Notifier.SendTest(load.Config, names)) {
                Console.WriteLine(result.Key + ": " + (result.Value.Ok ? "ok" : result.Value.Error));
                ok &= result.Value.Ok;
            }
            return ok ? 0 : 1;
        }

        static int Snapshot(SnapshotOptions shot) {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            int dpi = (int)Math.Round(96 * shot.Scale);
            if (shot.Notify || shot.Messages) {
                using (Bitmap bitmap = shot.Notify ? NotifySnapshot(dpi) : MessagesSnapshot(dpi)) {
                    string target = Path.GetFullPath(shot.Path);
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    bitmap.Save(target, ImageFormat.Png);
                }
                EnsureConsole();
                Console.WriteLine(Path.GetFullPath(shot.Path));
                return 0;
            }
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
                using (var bitmap = new Bitmap(Math.Max(1, form.ClientSize.Width), Math.Max(1, form.ClientSize.Height), PixelFormat.Format24bppRgb))
                using (var shown = new Bitmap(bitmap.Width, bitmap.Height, PixelFormat.Format24bppRgb)) {
                    using (Graphics graphics = Graphics.FromImage(bitmap)) {
                        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                        form.Render(graphics);
                    }
                    // The window is translucent, so on a light desktop it looks paler than its palette.
                    using (Graphics graphics = Graphics.FromImage(shown))
                    using (var fade = new ImageAttributes()) {
                        graphics.Clear(Color.White);
                        fade.SetColorMatrix(new ColorMatrix { Matrix33 = (float)form.Opacity });
                        graphics.DrawImage(bitmap, new Rectangle(Point.Empty, bitmap.Size), 0, 0, bitmap.Width, bitmap.Height, GraphicsUnit.Pixel, fade);
                    }
                    string full = Path.GetFullPath(shot.Path);
                    Directory.CreateDirectory(Path.GetDirectoryName(full));
                    shown.Save(full, ImageFormat.Png);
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

        static NotifyConfig SampleNotifyConfig() {
            return new NotifyConfig {
                machine = "测试机 SRV-01",
                dingtalk = new DingTalkSettings {
                    enabled = true,
                    webhook = "https://oapi.dingtalk.com/robot/send?access_token=6f1c9a3e85d24b0f9c7e1a2b4d6f8e09a",
                    useKeyword = true,
                    keyword = "Tiny",
                    useSign = true,
                    secret = "SEC8d2f4a6c1e3b5d7f9a0c2e4b6d83f2a",
                    at = "mobiles",
                    mobiles = "13800001234, 13900005678"
                },
                teams = new TeamsSettings {
                    enabled = true,
                    webhook = "https://prod-27.southeastasia.logic.azure.com/workflows/8b1d4e7a2c9f/triggers/manual/paths/invoke"
                }
            };
        }

        static Bitmap NotifySnapshot(int dpi) {
            Board board = SampleBoard();
            foreach (ServiceView service in board.Services) {
                if (service.Name == "报表" || service.Name == "Gitea") service.Notify = true;
                if (service.Name == "测试服务") {
                    service.Notify = true;
                    service.NotifyAfter = 10;
                }
            }
            using (var form = new NotifyForm(SampleNotifyConfig(), @"C:\srv\notify.json", null, board, null, true, dpi)) {
                form.ShowResults("✓ 10:32 已送达", Tone.Good, "✗ 10:33 失败：地址不存在（404），工作流可能已被删除或关闭", Tone.Bad);
                return form.RenderSnapshot();
            }
        }

        static Bitmap MessagesSnapshot(int dpi) {
            NotifyConfig config = SampleNotifyConfig();
            config.teams.buttonText = "打开监控";
            config.teams.buttonUrl = "http://srv-01:8080/";
            var day = new DateTime(2026, 12, 3);
            Func<int, int, DateTime> at = (hour, minute) => day.AddHours(hour).AddMinutes(minute);
            AlertMessage alert = Alerts.Compose(new[] {
                new AlertItem { Name = "报表", State = RunState.Down, Since = at(8, 40), Detail = "7000 页面 未监听" }
            }, config.MachineName, at(8, 45));
            AlertMessage recovered = Alerts.Compose(new[] {
                new AlertItem { Name = "报表", State = RunState.Up, Recovered = true, Since = at(8, 40), Until = at(9, 3), Detail = "" }
            }, config.MachineName, at(9, 4));
            AlertMessage merged = Alerts.Compose(new[] {
                new AlertItem { Name = "报表", State = RunState.Down, Since = at(10, 0), Detail = "7000 页面 未监听" },
                new AlertItem { Name = "测试服务", State = RunState.Partial, Since = at(9, 55), Detail = "8083 抓包 未监听" },
                new AlertItem { Name = "Gitea", State = RunState.Unhealthy, Since = at(10, 0), Detail = "健康检查失败 http://127.0.0.1:3000/api/healthz" }
            }, config.MachineName, at(10, 5));
            var exhibits = new List<Exhibit> {
                new Exhibit { Caption = "钉钉 · 异常", Note = "单个服务，@ 了值班成员", Time = "08:45", DingTalk = Webhooks.DingTalk(config.dingtalk, alert) },
                new Exhibit { Caption = "钉钉 · 恢复", Note = "恢复不 @ 人", Time = "09:04", DingTalk = Webhooks.DingTalk(config.dingtalk, recovered) },
                new Exhibit { Caption = "Teams · 异常", Note = "10:00 重启，三个服务同一轮到点，合并成一张", Time = "10:05", Teams = Webhooks.Teams(config.teams, merged) },
                new Exhibit { Caption = "Teams · 恢复", Note = "绿色卡片", Time = "09:04", Teams = Webhooks.Teams(config.teams, recovered) }
            };
            using (var kit = new Kit(dpi)) return MessageArt.Gallery(kit, exhibits, 2);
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

            NotifyChecks(check);
            WebhookChecks(check);

            string scratch = ScratchDir();
            check(scratch != null, "scratch folder is writable");
            if (scratch != null) {
                try {
                    NotifyFileChecks(check, scratch);
                } catch (Exception ex) {
                    check(false, "notify files: " + ex.Message);
                }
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

        static Board OneService(string name, RunState state, bool notify, int? after, DateTime at) {
            var board = new Board { ScannedAt = at };
            board.Services.Add(new ServiceView { Name = name, State = state, Notify = notify, NotifyAfter = after });
            return board;
        }

        static void NotifyChecks(Action<bool, string> check) {
            DateTime t0 = new DateTime(2026, 12, 3, 8, 40, 0);
            bool changed;
            Func<AlertProgress, RunState, bool, int?, double, List<AlertItem>> step = (progress, state, notify, after, minutes) =>
                Alerts.Step(progress, OneService("报表", state, notify, after, t0.AddMinutes(minutes)), 5, true, t0.AddMinutes(minutes), out changed);

            var blip = new AlertProgress();
            int sent = 0;
            foreach (double m in new[] { 0, 1, 2 }) sent += step(blip, RunState.Down, true, null, m).Count;
            foreach (double m in new[] { 2.5, 3, 8 }) sent += step(blip, RunState.Up, true, null, m).Count;
            check(sent == 0 && blip.Services.Count == 0, "a two-minute outage during an update sends nothing");

            var outage = new AlertProgress();
            int early = 0;
            foreach (double m in new[] { 0, 1, 2, 3, 4, 4.9 }) early += step(outage, RunState.Down, true, null, m).Count;
            List<AlertItem> due = step(outage, RunState.Down, true, null, 5);
            int again = step(outage, RunState.Down, true, null, 6).Count + step(outage, RunState.Partial, true, null, 30).Count;
            check(early == 0 && due.Count == 1 && !due[0].Recovered && due[0].Since == t0 && again == 0,
                "five minutes down alerts exactly once");
            int recoverEarly = step(outage, RunState.Up, true, null, 31).Count + step(outage, RunState.Up, true, null, 31.5).Count;
            List<AlertItem> back = step(outage, RunState.Up, true, null, 32);
            check(recoverEarly == 0 && back.Count == 1 && back[0].Recovered && back[0].Until == t0.AddMinutes(31)
                && outage.Services.Count == 0, "recovery is sent after one minute of normal");

            var flap = new AlertProgress();
            step(flap, RunState.Down, true, null, 0);
            step(flap, RunState.Down, true, null, 5);
            int flapped = step(flap, RunState.Up, true, null, 6).Count + step(flap, RunState.Down, true, null, 6.5).Count
                + step(flap, RunState.Up, true, null, 7).Count;
            List<AlertItem> flapBack = step(flap, RunState.Up, true, null, 8);
            check(flapped == 0 && flapBack.Count == 1 && flapBack[0].Until == t0.AddMinutes(7),
                "a flap while recovering stays quiet and recovery counts from the last failure");

            var blind = new AlertProgress();
            step(blind, RunState.Down, true, null, 0);
            var failedScan = new Board { ScanFailed = true, ScannedAt = t0.AddMinutes(10) };
            failedScan.Services.Add(new ServiceView { Name = "报表", State = RunState.Unknown, Notify = true });
            check(Alerts.Step(blind, failedScan, 5, true, t0.AddMinutes(10), out changed).Count == 0 && !changed
                && blind.Services.Count == 1, "a failed scan is skipped");

            var quiet = new AlertProgress();
            int silent = 0;
            foreach (double m in new[] { 0, 5, 10 }) silent += step(quiet, RunState.Down, false, null, m).Count;
            List<AlertItem> late = step(quiet, RunState.Down, true, null, 11);
            check(silent == 0 && late.Count == 1 && late[0].Since == t0, "ticking a service that is already down alerts on the next scan");
            step(quiet, RunState.Up, false, null, 12);
            check(step(quiet, RunState.Up, false, null, 14).Count == 0 && quiet.Services.Count == 0,
                "unticking after an alert skips the recovery");

            var own = new AlertProgress();
            int ownEarly = step(own, RunState.Down, true, 10, 0).Count + step(own, RunState.Down, true, 10, 5).Count;
            check(ownEarly == 0 && step(own, RunState.Down, true, 10, 10).Count == 1, "a per-service delay beats the default");
            check(step(new AlertProgress(), RunState.Down, true, 0, 0).Count == 1, "a delay of 0 alerts on the first scan");

            var noRecover = new AlertProgress();
            Alerts.Step(noRecover, OneService("报表", RunState.Down, true, null, t0), 5, false, t0, out changed);
            Alerts.Step(noRecover, OneService("报表", RunState.Down, true, null, t0.AddMinutes(5)), 5, false, t0.AddMinutes(5), out changed);
            Alerts.Step(noRecover, OneService("报表", RunState.Up, true, null, t0.AddMinutes(6)), 5, false, t0.AddMinutes(6), out changed);
            check(Alerts.Step(noRecover, OneService("报表", RunState.Up, true, null, t0.AddMinutes(8)), 5, false, t0.AddMinutes(8), out changed).Count == 0,
                "recovery messages can be turned off");

            var two = new Board { ScannedAt = t0.AddMinutes(5) };
            two.Services.Add(new ServiceView { Name = "报表", State = RunState.Down, Notify = true });
            two.Services.Add(new ServiceView { Name = "Gitea", State = RunState.Unhealthy, Notify = true, HealthUrl = "http://127.0.0.1:3000/api/healthz" });
            var pair = new AlertProgress();
            Alerts.Step(pair, new Board { ScannedAt = t0, Services = { two.Services[0], two.Services[1] } }, 5, true, t0, out changed);
            List<AlertItem> both = Alerts.Step(pair, two, 5, true, t0.AddMinutes(5), out changed);
            AlertMessage merged = Alerts.Compose(both, "SRV-01", t0.AddMinutes(5));
            check(both.Count == 2 && merged.Title == "【异常】2 个服务" && both[1].Detail.Contains("healthz"),
                "services due in the same scan share one message");

            var config = new NotifyConfig { machine = "测试机" };
            config.dingtalk = new DingTalkSettings {
                enabled = true, webhook = "https://oapi.dingtalk.com/robot/send?access_token=abc",
                useKeyword = true, keyword = "Tiny", at = "mobiles", mobiles = "13800001234，13900005678"
            };
            AlertMessage single = Alerts.Compose(new[] { due[0] }, config.MachineName, t0.AddMinutes(5));
            DingTalkText ding = Webhooks.DingTalk(config.dingtalk, single);
            check(single.Title == "【异常】报表 未启动" && ding.Lines[0] == "从 08:40 开始，已持续 5 分钟"
                && ding.Foot == "测试机 · Tiny" && ding.AtMobiles.Count == 2, "dingtalk alert carries the keyword and the mentions");
            string body = Webhooks.DingTalkBody(config.dingtalk, single);
            check(body.Contains("\"msgtype\":\"markdown\"") && body.Contains("@13800001234") && body.Contains("\"atMobiles\":[\"13800001234\",\"13900005678\"]"),
                "dingtalk body is markdown with mentions");
            AlertMessage recovered = Alerts.Compose(new[] { back[0] }, config.MachineName, t0.AddMinutes(32));
            check(Webhooks.DingTalk(config.dingtalk, recovered).At == null && recovered.Title == "【恢复】报表 恢复正常"
                && Alerts.RecoverLine(back[0]) == "异常持续 31 分钟（08:40 – 09:11）", "recovery mentions nobody and states the span");
            check(Webhooks.DingTalk(config.dingtalk, Alerts.Test(config, new List<string>(), t0)).At == null, "test messages mention nobody");

            config.teams = new TeamsSettings { enabled = true, webhook = "https://example.invalid/workflows/x", buttonUrl = "http://srv/" };
            string card = Webhooks.TeamsBody(config.teams, merged);
            check(card.Contains("application/vnd.microsoft.card.adaptive") && card.Contains("\"AdaptiveCard\"")
                && card.Contains("\"attention\"") && card.Contains("Action.OpenUrl") && card.Contains("打开监控"),
                "teams alert is a red adaptive card with a button");
            check(Webhooks.TeamsBody(config.teams, recovered).Contains("\"good\""), "teams recovery card is green");

            check(Webhooks.Sign("SECtest0123456789", 1700000000000) == "yBKp5IlG6qCzcQWmgyRK%2FziJBdVNJmHfFE2ST%2FCzT%2Fg%3D",
                "dingtalk signature matches the documented algorithm");
            var signed = new DingTalkSettings { webhook = "https://oapi.dingtalk.com/robot/send?access_token=abc", useSign = true, secret = "SECx" };
            check(Webhooks.DingTalkUrl(signed, 42).StartsWith("https://oapi.dingtalk.com/robot/send?access_token=abc&timestamp=42&sign="),
                "signed url appends timestamp and sign");

            string error;
            NotifyConfig empty = NotifyConfig.Parse("{}", out error);
            check(error == null && empty.after == 5 && empty.recover && !empty.AnyChannel, "notify settings default to 5 minutes");
            check(NotifyConfig.Parse("{\"after\": 99999}", out error).AfterMinutes == 1440, "delay is capped at one day");
            NotifyConfig back2 = NotifyConfig.Parse(config.Format(), out error);
            check(error == null && back2.dingtalk.keyword == "Tiny" && back2.teams.buttonUrl == "http://srv/" && back2.machine == "测试机",
                "notify settings survive a save");
            var unsafeRobot = new NotifyConfig { dingtalk = new DingTalkSettings { enabled = true, webhook = config.dingtalk.webhook } };
            check(!unsafeRobot.DingTalkReady && unsafeRobot.ChannelErrors(true).Count == 1, "a robot without any security setting is refused");
            check(config.DingTalkReady && config.TeamsReady, "complete channels are ready");
        }

        static void NotifyFileChecks(Action<bool, string> check, string scratch) {
            string path = Path.Combine(scratch, "notify-services.json");
            File.WriteAllText(path, Catalog.EmbeddedText(), new UTF8Encoding(true));
            Catalog.SetNotify(path, new Dictionary<string, NotifyChoice> {
                { "MinIO", new NotifyChoice { On = true, After = 10 } }
            });
            Catalog.Upsert(path, "钉钉", "DingTalk", new List<int> { 8440 });
            ServiceDefinition minio = Find(Catalog.Parse(File.ReadAllText(path), path, null), "MinIO");
            check(minio != null && minio.notify == true && minio.notifyAfter == 10, "subscriptions survive a rename elsewhere in the catalog");
            Catalog.SetNotify(path, new Dictionary<string, NotifyChoice> { { "MinIO", new NotifyChoice { On = false } } });
            string text = File.ReadAllText(path);
            check(!text.Contains("notify"), "unsubscribing leaves no notify fields behind");

            string lockDir = Path.Combine(scratch, "lock");
            using (FileStream first = Notifier.TryLock(lockDir)) {
                FileStream second = Notifier.TryLock(lockDir);
                check(first != null && second == null, "only one sticky holds the send lock");
                if (second != null) second.Dispose();
            }
            using (FileStream again = Notifier.TryLock(lockDir)) check(again != null, "the send lock is free once released");

            DateTime now = new DateTime(2026, 12, 3, 10, 0, 0);
            var progress = new AlertProgress { Updated = now.AddMinutes(-3) };
            progress.Services["报表"] = new AlertTrack { Phase = AlertPhase.Alerted, Since = now.AddMinutes(-20) };
            File.WriteAllText(Path.Combine(lockDir, "alerts.someone.json"), Notifier.FormatProgress(progress));
            AlertProgress adopted = Notifier.Adopt(lockDir, now);
            check(adopted != null && adopted.Services.ContainsKey("报表") && adopted.Services["报表"].Phase == AlertPhase.Alerted
                && adopted.Services["报表"].Since == now.AddMinutes(-20), "a new sender picks up recent progress");
            check(Notifier.Adopt(lockDir, now.AddMinutes(30)) == null, "stale progress is ignored");

            int closed = ClosedPort();
            var config = new NotifyConfig {
                machine = "测试机",
                dingtalk = new DingTalkSettings {
                    enabled = true, useKeyword = true, keyword = "Tiny",
                    webhook = "https://127.0.0.1:" + closed + "/robot/send?access_token=abc"
                }
            };
            string leadDir = Path.Combine(scratch, "lead");
            var failed = new ManualResetEvent(false);
            string failure = null;
            using (var notifier = new Notifier(leadDir, () => new NotifyLoad { Config = config })) {
                notifier.Failed += delegate(string title, string text) {
                    failure = title;
                    failed.Set();
                };
                notifier.OnBoard(OneService("报表", RunState.Down, true, 0, DateTime.Now));
                bool raised = failed.WaitOne(15000);
                check(notifier.Leader && raised && failure == "钉钉通知没发出去" && notifier.StatusText().Contains("发送失败"),
                    "a send that fails warns once and waits to retry");
                check(Directory.GetFiles(leadDir, "alerts.*.json").Length == 1, "the sender saves its progress");
            }
            using (FileStream released = Notifier.TryLock(leadDir)) check(released != null, "closing the sticky releases the send lock");
        }

        static void WebhookChecks(Action<bool, string> check) {
            string request;
            var ding = new DingTalkSettings {
                useSign = true, secret = "SECtest0123456789", useKeyword = true, keyword = "Tiny", at = "mobiles", mobiles = "13800001234"
            };
            var item = new AlertItem { Name = "报表", State = RunState.Down, Since = DateTime.Now.AddMinutes(-5), Detail = "7000 页面 未监听" };
            AlertMessage alert = Alerts.Compose(new[] { item }, "测试机", DateTime.Now);
            SendResult sent = Hook("200 OK", "{\"errcode\":0,\"errmsg\":\"ok\"}", url => {
                ding.webhook = url + "/robot/send?access_token=abc";
                return Webhooks.SendDingTalk(ding, alert);
            }, out request);
            string line = request == null ? "" : request.Substring(0, Math.Max(0, request.IndexOf('\r')));
            int at = line.IndexOf("&timestamp=", StringComparison.Ordinal);
            int signAt = line.IndexOf("&sign=", StringComparison.Ordinal);
            bool signed = false;
            if (at > 0 && signAt > at) {
                long ms;
                if (long.TryParse(line.Substring(at + 11, signAt - at - 11), out ms)) {
                    string sign = line.Substring(signAt + 6).Split(' ')[0];
                    signed = sign == Webhooks.Sign(ding.secret, ms);
                }
            }
            check(sent.Ok && line.StartsWith("POST /robot/send?access_token=abc&timestamp=") && signed
                && request.Contains("Content-Type: application/json; charset=utf-8")
                && request.Contains("\"msgtype\":\"markdown\"") && request.Contains("测试机 · Tiny"),
                "dingtalk post is signed json and is accepted");
            SendResult keyword = Hook("200 OK", "{\"errcode\":310000,\"errmsg\":\"keywords not in content\"}", url => {
                ding.webhook = url + "/robot/send?access_token=abc";
                return Webhooks.SendDingTalk(ding, alert);
            }, out request);
            check(!keyword.Ok && keyword.Error.Contains("关键词"), "a missing keyword is explained");

            var teams = new TeamsSettings();
            SendResult card = Hook("202 Accepted", "", url => {
                teams.webhook = url + "/workflows/x";
                return Webhooks.SendTeams(teams, alert);
            }, out request);
            check(card.Ok && request != null && request.Contains("AdaptiveCard"), "teams accepts the card");
            SendResult gone = Hook("404 Not Found", "", url => {
                teams.webhook = url + "/workflows/x";
                return Webhooks.SendTeams(teams, alert);
            }, out request);
            check(!gone.Ok && gone.Error.Contains("404"), "a deleted workflow is explained");
            teams.webhook = "http://127.0.0.1:" + ClosedPort() + "/workflows/x";
            SendResult refused = Webhooks.SendTeams(teams, alert);
            check(!refused.Ok && refused.Error.Contains("连不上"), "an unreachable address is explained");
        }

        static int ClosedPort() {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        // One-shot HTTP server on loopback: answers a single request and hands back what it received.
        static SendResult Hook(string status, string reply, Func<string, SendResult> send, out string request) {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            string seen = null;
            try {
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                Task serve = Task.Run(delegate {
                    using (TcpClient client = listener.AcceptTcpClient())
                    using (NetworkStream stream = client.GetStream()) {
                        stream.ReadTimeout = 5000;
                        var received = new List<byte>();
                        var chunk = new byte[8192];
                        int head = -1;
                        int length = 0;
                        bool continued = false;
                        while (head < 0 || received.Count < head + 4 + length) {
                            int read = stream.Read(chunk, 0, chunk.Length);
                            if (read <= 0) break;
                            received.AddRange(chunk.Take(read));
                            if (head >= 0) continue;
                            for (int i = 0; i + 3 < received.Count; i++) {
                                if (received[i] == 13 && received[i + 1] == 10 && received[i + 2] == 13 && received[i + 3] == 10) {
                                    head = i;
                                    break;
                                }
                            }
                            if (head < 0) continue;
                            string headers = Encoding.ASCII.GetString(received.Take(head).ToArray());
                            foreach (string header in headers.Split(new[] { "\r\n" }, StringSplitOptions.None)) {
                                if (header.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                                    int.TryParse(header.Substring(15).Trim(), out length);
                            }
                            if (!continued && headers.IndexOf("Expect: 100-continue", StringComparison.OrdinalIgnoreCase) >= 0
                                && received.Count < head + 4 + length) {
                                byte[] go = Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n");
                                stream.Write(go, 0, go.Length);
                                continued = true;
                            }
                        }
                        seen = Encoding.UTF8.GetString(received.ToArray());
                        byte[] body = Encoding.UTF8.GetBytes(reply);
                        byte[] answer = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nContent-Type: application/json\r\nContent-Length: "
                            + body.Length + "\r\nConnection: close\r\n\r\n");
                        stream.Write(answer, 0, answer.Length);
                        stream.Write(body, 0, body.Length);
                    }
                });
                SendResult result = send("http://127.0.0.1:" + port);
                try {
                    serve.Wait(5000);
                } catch {
                }
                request = seen;
                return result;
            } finally {
                listener.Stop();
            }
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
