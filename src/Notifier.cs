using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace TinySticky {
    // Several users on one machine each run a sticky; only the one holding notify.lock sends,
    // and whoever takes over picks up the previous sender's progress so nothing is sent twice.
    internal sealed class Notifier : IDisposable {
        internal static readonly string SharedDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "TinySticky");
        const int RetrySeconds = 60;
        const int GiveUpMinutes = 30;
        const int FreshMinutes = 10;
        const int SaveSeconds = 60;

        sealed class Pending {
            public AlertMessage Message;
            public DateTime Queued;
        }

        sealed class Outbox {
            public string Name;
            public readonly Queue<Pending> Queue = new Queue<Pending>();
            public bool Busy;
            public DateTime NextTry;
            public bool Warned;
            public string LastError;
        }

        readonly object _gate = new object();
        readonly string _dir;
        readonly Func<NotifyLoad> _source;
        readonly Outbox _dingtalk = new Outbox { Name = "钉钉" };
        readonly Outbox _teams = new Outbox { Name = "Teams" };
        FileStream _lock;
        bool _solo;
        bool _loggedLock;
        bool _loggedSave;
        AlertProgress _progress;
        DateTime _savedAt;
        NotifyLoad _load;
        DateTime _loadStamp;
        int _subscribed;

        internal event Action<string, string> Failed;

        internal Notifier(string dir = null, Func<NotifyLoad> source = null) {
            _dir = dir ?? SharedDir;
            _source = source ?? NotifyConfig.Load;
            Reload();
        }

        internal NotifyConfig Config {
            get { return _load.Config; }
        }

        internal string ConfigPath {
            get { return _load.Path; }
        }

        internal string ConfigError {
            get { return _load.Error; }
        }

        internal bool Leader {
            get { return _lock != null || _solo; }
        }

        internal void Reload() {
            _load = _source();
            _loadStamp = Stamp(_load.Path);
        }

        internal void OnBoard(Board board) {
            if (board == null) return;
            if (_load.Path == null || Stamp(_load.Path) != _loadStamp) Reload();
            if (!board.ScanFailed) _subscribed = board.Services.Count(service => service.Notify);
            if (!Leader && !TryLead()) return;
            NotifyConfig config = _load.Config;
            DateTime now = board.ScannedAt == default(DateTime) ? DateTime.Now : board.ScannedAt;
            bool changed;
            List<AlertItem> due = Alerts.Step(_progress, board, config.AfterMinutes, config.recover, now, out changed);
            if (changed || now - _savedAt >= TimeSpan.FromSeconds(SaveSeconds)) SaveProgress(now);
            if (due.Count > 0) {
                AlertMessage message = Alerts.Compose(due, config.MachineName, now);
                lock (_gate) {
                    if (config.DingTalkReady) _dingtalk.Queue.Enqueue(new Pending { Message = message, Queued = now });
                    if (config.TeamsReady) _teams.Queue.Enqueue(new Pending { Message = message, Queued = now });
                }
            }
            Pump(_dingtalk, config.DingTalkReady, config, now);
            Pump(_teams, config.TeamsReady, config, now);
        }

        internal string StatusText() {
            if (!string.IsNullOrEmpty(_load.Error)) return "通知设置有误：" + Clip(_load.Error, 30);
            NotifyConfig config = _load.Config;
            var channels = new List<string>();
            if (config.DingTalkReady) channels.Add("钉钉");
            if (config.TeamsReady) channels.Add("Teams");
            if (channels.Count == 0) return "通知：未开启";
            if (!Leader) return "通知：由本机另一位用户的便利贴发送";
            lock (_gate) {
                foreach (Outbox box in new[] { _dingtalk, _teams }) {
                    if (box.LastError != null) return "通知：" + box.Name + "发送失败，每分钟重试";
                }
            }
            return "通知：" + string.Join(" + ", channels) + " · 订阅 " + _subscribed + " 个服务";
        }

        internal static List<KeyValuePair<string, SendResult>> SendTest(NotifyConfig config, IList<string> subscribed) {
            var results = new List<KeyValuePair<string, SendResult>>();
            AlertMessage message = Alerts.Test(config, subscribed, DateTime.Now);
            if (config.DingTalkReady) results.Add(new KeyValuePair<string, SendResult>("钉钉", Webhooks.SendDingTalk(config.dingtalk, message)));
            if (config.TeamsReady) results.Add(new KeyValuePair<string, SendResult>("Teams", Webhooks.SendTeams(config.teams, message)));
            return results;
        }

        void Pump(Outbox box, bool ready, NotifyConfig config, DateTime now) {
            Pending head;
            lock (_gate) {
                if (!ready) {
                    box.Queue.Clear();
                    box.LastError = null;
                    box.Warned = false;
                    return;
                }
                if (box.Busy || box.Queue.Count == 0 || now < box.NextTry) return;
                while (box.Queue.Count > 0 && now - box.Queue.Peek().Queued > TimeSpan.FromMinutes(GiveUpMinutes)) {
                    Pending stale = box.Queue.Dequeue();
                    Program.Log(new InvalidOperationException(box.Name + " 通知 30 分钟内一直没发出去，已放弃：" + stale.Message.Title + "；最后的错误：" + box.LastError));
                }
                if (box.Queue.Count == 0) return;
                head = box.Queue.Peek();
                box.Busy = true;
            }
            bool dingtalk = box == _dingtalk;
            DingTalkSettings d = config.dingtalk;
            TeamsSettings t = config.teams;
            Task.Run(delegate {
                SendResult result;
                try {
                    result = dingtalk ? Webhooks.SendDingTalk(d, head.Message) : Webhooks.SendTeams(t, head.Message);
                } catch (Exception ex) {
                    result = new SendResult { Error = ex.Message };
                }
                bool warn = false;
                lock (_gate) {
                    box.Busy = false;
                    if (result.Ok) {
                        if (box.Queue.Count > 0 && box.Queue.Peek() == head) box.Queue.Dequeue();
                        box.LastError = null;
                        box.Warned = false;
                        box.NextTry = DateTime.MinValue;
                    } else {
                        box.LastError = result.Error;
                        box.NextTry = DateTime.Now.AddSeconds(RetrySeconds);
                        warn = !box.Warned;
                        box.Warned = true;
                    }
                }
                Action<string, string> failed = Failed;
                if (warn && failed != null)
                    failed(box.Name + "通知没发出去", result.Error + "\n会每分钟重试，30 分钟后放弃。");
            });
        }

        bool TryLead() {
            try {
                _lock = TryLock(_dir);
                if (_lock == null) return false;
            } catch (Exception ex) {
                if (!_loggedLock) Program.Log(ex);
                _loggedLock = true;
                _solo = true;
            }
            _progress = Adopt(_dir, DateTime.Now) ?? new AlertProgress();
            _savedAt = DateTime.MinValue;
            return true;
        }

        internal static bool Sharing(IOException ex) {
            int code = ex.HResult & 0xFFFF;
            return code == 32 || code == 33;
        }

        internal static FileStream TryLock(string dir) {
            try {
                Directory.CreateDirectory(dir);
                return new FileStream(Path.Combine(dir, "notify.lock"), FileMode.OpenOrCreate, FileAccess.Read, FileShare.None);
            } catch (IOException ex) when (Sharing(ex)) {
                return null;
            }
        }

        string ProgressPath {
            get {
                string user = new string((Environment.UserName ?? "user").Select(c => char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_').ToArray());
                return Path.Combine(_dir, "alerts." + user + ".json");
            }
        }

        void SaveProgress(DateTime now) {
            _progress.Updated = now;
            _savedAt = now;
            try {
                Catalog.Write(ProgressPath, FormatProgress(_progress));
            } catch (Exception ex) {
                if (!_loggedSave) Program.Log(ex);
                _loggedSave = true;
            }
        }

        // Only a recent file counts: an old one describes outages nobody is watching any more.
        internal static AlertProgress Adopt(string dir, DateTime now) {
            AlertProgress best = null;
            try {
                foreach (string path in Directory.GetFiles(dir, "alerts.*.json")) {
                    AlertProgress progress;
                    try {
                        progress = ParseProgress(Catalog.ReadShared(path));
                    } catch {
                        continue;
                    }
                    if (progress == null || now - progress.Updated > TimeSpan.FromMinutes(FreshMinutes)) continue;
                    if (best == null || progress.Updated > best.Updated) best = progress;
                }
            } catch {
            }
            return best;
        }

        internal static string FormatProgress(AlertProgress progress) {
            var sb = new StringBuilder();
            sb.Append("{\n  \"updated\": \"").Append(progress.Updated.ToString("o")).Append("\",\n  \"services\": [");
            bool first = true;
            foreach (KeyValuePair<string, AlertTrack> pair in progress.Services) {
                sb.Append(first ? "\n" : ",\n");
                sb.Append("    { \"name\": \"").Append(Catalog.Esc(pair.Key))
                    .Append("\", \"phase\": \"").Append(pair.Value.Phase)
                    .Append("\", \"since\": \"").Append(pair.Value.Since.ToString("o"))
                    .Append("\", \"upSince\": \"").Append(pair.Value.UpSince.ToString("o")).Append("\" }");
                first = false;
            }
            sb.Append(first ? "]\n}\n" : "\n  ]\n}\n");
            return sb.ToString();
        }

        internal static AlertProgress ParseProgress(string json) {
            if (string.IsNullOrWhiteSpace(json)) return null;
            if (json[0] == '\uFEFF') json = json.Substring(1);
            var root = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
            if (root == null) return null;
            var progress = new AlertProgress { Updated = Time(root, "updated") };
            object list;
            if (root.TryGetValue("services", out list) && list is object[]) {
                foreach (object entry in (object[])list) {
                    var item = entry as Dictionary<string, object>;
                    object name, phase;
                    if (item == null || !item.TryGetValue("name", out name) || name == null) continue;
                    AlertPhase parsed;
                    if (!item.TryGetValue("phase", out phase) || phase == null || !Enum.TryParse(phase.ToString(), out parsed)) continue;
                    progress.Services[name.ToString()] = new AlertTrack { Phase = parsed, Since = Time(item, "since"), UpSince = Time(item, "upSince") };
                }
            }
            return progress;
        }

        static DateTime Time(Dictionary<string, object> map, string key) {
            object value;
            DateTime time;
            if (map.TryGetValue(key, out value) && value != null &&
                DateTime.TryParse(value.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out time))
                return time;
            return DateTime.MinValue;
        }

        static DateTime Stamp(string path) {
            try {
                return path != null && File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
            } catch {
                return DateTime.MinValue;
            }
        }

        static string Clip(string text, int length) {
            return text.Length > length ? text.Substring(0, length) + "…" : text;
        }

        public void Dispose() {
            if (Leader && _progress != null) SaveProgress(DateTime.Now);
            if (_lock != null) _lock.Dispose();
            _lock = null;
            _solo = false;
        }
    }
}
