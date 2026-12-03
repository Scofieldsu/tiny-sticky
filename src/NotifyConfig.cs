using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace TinySticky {
    internal sealed class DingTalkSettings {
        public bool enabled { get; set; }
        public string webhook { get; set; }
        public bool useKeyword { get; set; }
        public string keyword { get; set; }
        public bool useSign { get; set; }
        public string secret { get; set; }
        public bool useIp { get; set; }
        public string at { get; set; }
        public string mobiles { get; set; }
    }

    internal sealed class TeamsSettings {
        public bool enabled { get; set; }
        public string webhook { get; set; }
        public string buttonText { get; set; }
        public string buttonUrl { get; set; }
    }

    internal sealed class NotifyConfig {
        internal const int DefaultAfter = 5;
        internal static readonly int[] Choices = { 0, 1, 3, 5, 10, 15, 30, 60 };
        const string SharedPath = @"C:\srv\notify.json";

        public int after { get; set; } = DefaultAfter;
        public bool recover { get; set; } = true;
        public string machine { get; set; }
        public DingTalkSettings dingtalk { get; set; } = new DingTalkSettings();
        public TeamsSettings teams { get; set; } = new TeamsSettings();

        internal static string BesidePath {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "notify.json"); }
        }

        internal int AfterMinutes {
            get { return Catalog.ClampMinutes(after); }
        }

        internal string MachineName {
            get { return string.IsNullOrWhiteSpace(machine) ? Environment.MachineName : machine.Trim(); }
        }

        internal bool DingTalkReady {
            get { return dingtalk != null && dingtalk.enabled && ChannelErrors(true).Count == 0; }
        }

        internal bool TeamsReady {
            get { return teams != null && teams.enabled && ChannelErrors(false).Count == 0; }
        }

        internal bool AnyChannel {
            get { return DingTalkReady || TeamsReady; }
        }

        internal static NotifyLoad Load() {
            string path = File.Exists(SharedPath) ? SharedPath : File.Exists(BesidePath) ? BesidePath : null;
            var load = new NotifyLoad { Path = path, Config = new NotifyConfig() };
            if (path == null) return load;
            try {
                string error;
                NotifyConfig config = Parse(Catalog.ReadShared(path), out error);
                if (config != null) load.Config = config;
                load.Error = error;
            } catch (Exception ex) {
                load.Error = ex.Message;
            }
            return load;
        }

        // A new notify.json goes next to the catalog in use, so a shared catalog gets shared settings.
        internal static string PathFor(string catalogPath) {
            if (!string.IsNullOrEmpty(catalogPath) && File.Exists(catalogPath)) {
                string dir = Path.GetDirectoryName(Path.GetFullPath(catalogPath));
                if (!string.IsNullOrEmpty(dir)) return Path.Combine(dir, "notify.json");
            }
            return BesidePath;
        }

        internal static NotifyConfig Parse(string json, out string error) {
            error = null;
            if (string.IsNullOrWhiteSpace(json)) return new NotifyConfig();
            if (json[0] == '\uFEFF') json = json.Substring(1);
            try {
                NotifyConfig config = new JavaScriptSerializer().Deserialize<NotifyConfig>(json);
                if (config == null) {
                    error = "通知设置的格式不对";
                    return null;
                }
                if (config.dingtalk == null) config.dingtalk = new DingTalkSettings();
                if (config.teams == null) config.teams = new TeamsSettings();
                config.after = Catalog.ClampMinutes(config.after);
                return config;
            } catch (Exception ex) {
                error = "通知设置无法解析：" + ex.Message;
                return null;
            }
        }

        internal string Format() {
            DingTalkSettings d = dingtalk ?? new DingTalkSettings();
            TeamsSettings t = teams ?? new TeamsSettings();
            var sb = new StringBuilder();
            sb.Append("{\n");
            sb.Append("  \"after\": ").Append(AfterMinutes).Append(",\n");
            sb.Append("  \"recover\": ").Append(Bool(recover)).Append(",\n");
            sb.Append("  \"machine\": ").Append(Str(machine)).Append(",\n");
            sb.Append("  \"dingtalk\": {\n");
            sb.Append("    \"enabled\": ").Append(Bool(d.enabled)).Append(",\n");
            sb.Append("    \"webhook\": ").Append(Str(d.webhook)).Append(",\n");
            sb.Append("    \"useKeyword\": ").Append(Bool(d.useKeyword)).Append(",\n");
            sb.Append("    \"keyword\": ").Append(Str(d.keyword)).Append(",\n");
            sb.Append("    \"useSign\": ").Append(Bool(d.useSign)).Append(",\n");
            sb.Append("    \"secret\": ").Append(Str(d.secret)).Append(",\n");
            sb.Append("    \"useIp\": ").Append(Bool(d.useIp)).Append(",\n");
            sb.Append("    \"at\": ").Append(Str(AtMode(d))).Append(",\n");
            sb.Append("    \"mobiles\": ").Append(Str(d.mobiles)).Append("\n");
            sb.Append("  },\n");
            sb.Append("  \"teams\": {\n");
            sb.Append("    \"enabled\": ").Append(Bool(t.enabled)).Append(",\n");
            sb.Append("    \"webhook\": ").Append(Str(t.webhook)).Append(",\n");
            sb.Append("    \"buttonText\": ").Append(Str(t.buttonText)).Append(",\n");
            sb.Append("    \"buttonUrl\": ").Append(Str(t.buttonUrl)).Append("\n");
            sb.Append("  }\n");
            sb.Append("}\n");
            return sb.ToString();
        }

        internal void Save(string path) {
            Catalog.Write(path, Format());
        }

        internal NotifyConfig Clone() {
            string error;
            return Parse(Format(), out error) ?? new NotifyConfig();
        }

        internal static string AtMode(DingTalkSettings d) {
            if (d == null) return "none";
            if (d.at == "all" || d.at == "mobiles") return d.at;
            return "none";
        }

        internal static List<string> Mobiles(string text) {
            var list = new List<string>();
            if (string.IsNullOrWhiteSpace(text)) return list;
            foreach (string part in text.Split(new[] { ',', '，', ';', '；', ' ', '、', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries)) {
                string number = part.Trim();
                if (number.Length > 0 && !list.Contains(number)) list.Add(number);
            }
            return list;
        }

        internal static string Minutes(int minutes) {
            return minutes == 0 ? "立即" : minutes + " 分钟";
        }

        // Problems that stop one channel from sending; the settings window shows them before saving.
        internal List<string> ChannelErrors(bool forDingTalk) {
            var errors = new List<string>();
            if (forDingTalk) {
                DingTalkSettings d = dingtalk ?? new DingTalkSettings();
                string url = (d.webhook ?? "").Trim();
                if (url.Length == 0) errors.Add("钉钉：还没有填 Webhook 地址");
                else if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || url.IndexOf("access_token=", StringComparison.OrdinalIgnoreCase) < 0)
                    errors.Add("钉钉：Webhook 地址应该是 https://oapi.dingtalk.com/robot/send?access_token=… 这样的");
                if (!d.useKeyword && !d.useSign && !d.useIp) errors.Add("钉钉：安全设置至少勾一项，和钉钉里机器人的设置保持一致");
                if (d.useKeyword && string.IsNullOrWhiteSpace(d.keyword)) errors.Add("钉钉：勾了自定义关键词，但没有填关键词");
                if (d.useSign && string.IsNullOrWhiteSpace(d.secret)) errors.Add("钉钉：勾了加签，但没有填密钥");
                if (AtMode(d) == "mobiles" && Mobiles(d.mobiles).Count == 0) errors.Add("钉钉：选了 @指定成员，但没有填手机号");
            } else {
                TeamsSettings t = teams ?? new TeamsSettings();
                string url = (t.webhook ?? "").Trim();
                if (url.Length == 0) errors.Add("Teams：还没有填工作流地址");
                else if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) errors.Add("Teams：工作流地址应该以 https:// 开头");
                string button = (t.buttonUrl ?? "").Trim();
                if (button.Length > 0 && !button.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !button.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    errors.Add("Teams：卡片按钮的链接应该以 http:// 或 https:// 开头");
            }
            return errors;
        }

        static string Bool(bool value) {
            return value ? "true" : "false";
        }

        static string Str(string value) {
            return "\"" + Catalog.Esc((value ?? "").Trim()) + "\"";
        }
    }

    internal sealed class NotifyLoad {
        public NotifyConfig Config;
        public string Path;
        public string Error;
    }
}
