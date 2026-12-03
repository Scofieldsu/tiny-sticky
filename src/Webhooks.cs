using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace TinySticky {
    internal enum Tone {
        Plain,
        Bad,
        Warn,
        Good
    }

    internal sealed class AlertLine {
        public string Name;
        public string State;
        public Tone Tone;
        public string Detail;
    }

    // What one DingTalk message says; the settings preview draws the same thing that gets sent.
    internal sealed class DingTalkText {
        public string Title;
        public readonly List<string> Lines = new List<string>();
        public readonly List<AlertLine> Entries = new List<AlertLine>();
        public string At;
        public bool AtAll;
        public readonly List<string> AtMobiles = new List<string>();
        public string Foot;
    }

    internal sealed class TeamsText {
        public string Header;
        public Tone Tone;
        public readonly List<KeyValuePair<string, string>> Facts = new List<KeyValuePair<string, string>>();
        public readonly List<AlertLine> Entries = new List<AlertLine>();
        public readonly List<string> Lines = new List<string>();
        public string Foot;
        public string ButtonText;
        public string ButtonUrl;
    }

    internal sealed class SendResult {
        public bool Ok;
        public string Error;
    }

    internal static class Webhooks {
        const int TimeoutMs = 10000;

        internal static DingTalkText DingTalk(DingTalkSettings d, AlertMessage message) {
            d = d ?? new DingTalkSettings();
            var text = new DingTalkText { Title = message.Title };
            if (message.Test) {
                foreach (KeyValuePair<string, string> note in message.Notes)
                    text.Lines.Add(note.Key == null ? note.Value : note.Key + "：" + note.Value);
            } else if (message.Items.Count == 1) {
                AlertItem item = message.Items[0];
                text.Lines.Add(item.Recovered ? Alerts.RecoverLine(item) : Alerts.SinceLine(item, message.At));
                if (!string.IsNullOrEmpty(item.Detail)) text.Lines.Add(item.Detail);
            } else {
                text.Entries.AddRange(message.Items.Select(item => Line(item, message.At)));
            }
            if (message.HasAlert && !message.Test) {
                string mode = NotifyConfig.AtMode(d);
                if (mode == "all") {
                    text.AtAll = true;
                    text.At = "@所有人";
                } else if (mode == "mobiles") {
                    text.AtMobiles.AddRange(NotifyConfig.Mobiles(d.mobiles));
                    if (text.AtMobiles.Count > 0) text.At = string.Join(" ", text.AtMobiles.Select(m => "@" + m));
                }
            }
            string keyword = d.useKeyword ? (d.keyword ?? "").Trim() : "";
            text.Foot = message.Machine + " · " + (keyword.Length > 0 ? keyword : "Tiny Sticky");
            return text;
        }

        internal static TeamsText Teams(TeamsSettings t, AlertMessage message) {
            t = t ?? new TeamsSettings();
            var text = new TeamsText {
                Header = message.Title,
                Tone = message.Test ? Tone.Plain : message.HasAlert ? Tone.Bad : Tone.Good,
                Foot = "Tiny Sticky · " + message.At.ToString("MM-dd HH:mm")
            };
            if (message.Test) {
                text.Facts.Add(new KeyValuePair<string, string>("机器", message.Machine));
                foreach (KeyValuePair<string, string> note in message.Notes) {
                    if (note.Key == null) text.Lines.Add(note.Value);
                    else text.Facts.Add(note);
                }
            } else if (message.Items.Count == 1) {
                AlertItem item = message.Items[0];
                text.Facts.Add(new KeyValuePair<string, string>("机器", message.Machine));
                if (item.Recovered) {
                    text.Facts.Add(new KeyValuePair<string, string>("异常时段", Alerts.Clock(item.Since, item.Until) + " – " + Alerts.Clock(item.Until, item.Until)));
                    text.Facts.Add(new KeyValuePair<string, string>("持续", Alerts.Span(item.Until - item.Since)));
                } else {
                    text.Facts.Add(new KeyValuePair<string, string>("开始", Alerts.Clock(item.Since, message.At)));
                    text.Facts.Add(new KeyValuePair<string, string>("持续", Alerts.Span(message.At - item.Since)));
                    if (!string.IsNullOrEmpty(item.Detail)) text.Facts.Add(new KeyValuePair<string, string>("详情", item.Detail));
                }
            } else {
                text.Header += " · " + message.Machine;
                text.Entries.AddRange(message.Items.Select(item => Line(item, message.At)));
            }
            string url = (t.buttonUrl ?? "").Trim();
            if (url.Length > 0) {
                text.ButtonUrl = url;
                text.ButtonText = string.IsNullOrWhiteSpace(t.buttonText) ? "打开监控" : t.buttonText.Trim();
            }
            return text;
        }

        static AlertLine Line(AlertItem item, DateTime now) {
            if (item.Recovered)
                return new AlertLine { Name = item.Name, State = "恢复正常", Tone = Tone.Good, Detail = Alerts.RecoverLine(item) };
            string detail = Alerts.SinceLine(item, now);
            if (!string.IsNullOrEmpty(item.Detail)) detail += " · " + item.Detail;
            return new AlertLine {
                Name = item.Name,
                State = Alerts.StateText(item.State),
                Tone = item.State == RunState.Partial ? Tone.Warn : Tone.Bad,
                Detail = detail
            };
        }

        internal static string DingTalkBody(DingTalkSettings d, AlertMessage message) {
            DingTalkText text = DingTalk(d, message);
            var parts = new List<string> { "#### " + Md(text.Title) };
            parts.AddRange(text.Lines.Select(Md));
            parts.AddRange(text.Entries.Select(entry => "- **" + Md(entry.Name) + "** " + entry.State + "：" + Md(entry.Detail)));
            if (text.At != null) parts.Add(text.At);
            parts.Add(Md(text.Foot));
            var body = new Dictionary<string, object> {
                { "msgtype", "markdown" },
                { "markdown", new Dictionary<string, object> { { "title", text.Title }, { "text", string.Join("\n\n", parts) } } },
                { "at", new Dictionary<string, object> { { "atMobiles", text.AtMobiles.ToArray() }, { "isAtAll", text.AtAll } } }
            };
            return new JavaScriptSerializer().Serialize(body);
        }

        internal static string TeamsBody(TeamsSettings t, AlertMessage message) {
            TeamsText text = Teams(t, message);
            var body = new List<object> {
                new Dictionary<string, object> {
                    { "type", "Container" },
                    { "style", text.Tone == Tone.Bad ? "attention" : text.Tone == Tone.Good ? "good" : "accent" },
                    { "bleed", true },
                    { "items", new object[] { Block(text.Header, "Bolder", "Medium", null, false) } }
                }
            };
            if (text.Facts.Count > 0) {
                body.Add(new Dictionary<string, object> {
                    { "type", "FactSet" },
                    { "facts", text.Facts.Select(fact => new Dictionary<string, object> { { "title", fact.Key }, { "value", fact.Value } }).ToArray() }
                });
            }
            bool first = true;
            foreach (AlertLine entry in text.Entries) {
                body.Add(new Dictionary<string, object> {
                    { "type", "Container" },
                    { "separator", !first },
                    { "items", new object[] {
                        new Dictionary<string, object> {
                            { "type", "RichTextBlock" },
                            { "inlines", new object[] {
                                new Dictionary<string, object> { { "type", "TextRun" }, { "text", entry.Name }, { "weight", "Bolder" } },
                                new Dictionary<string, object> { { "type", "TextRun" }, { "text", "  " + entry.State }, { "color", Color(entry.Tone) } }
                            } }
                        },
                        Block(entry.Detail, null, "Small", null, true)
                    } }
                });
                first = false;
            }
            foreach (string line in text.Lines) body.Add(Block(line, null, null, null, false));
            body.Add(Block(text.Foot, null, "Small", null, true));
            var card = new Dictionary<string, object> {
                { "$schema", "http://adaptivecards.io/schemas/adaptive-card.json" },
                { "type", "AdaptiveCard" },
                { "version", "1.4" },
                { "msteams", new Dictionary<string, object> { { "width", "Full" } } },
                { "body", body.ToArray() }
            };
            if (text.ButtonUrl != null) {
                card["actions"] = new object[] {
                    new Dictionary<string, object> { { "type", "Action.OpenUrl" }, { "title", text.ButtonText }, { "url", text.ButtonUrl } }
                };
            }
            var envelope = new Dictionary<string, object> {
                { "type", "message" },
                { "attachments", new object[] {
                    new Dictionary<string, object> { { "contentType", "application/vnd.microsoft.card.adaptive" }, { "contentUrl", null }, { "content", card } }
                } }
            };
            return new JavaScriptSerializer().Serialize(envelope);
        }

        static Dictionary<string, object> Block(string text, string weight, string size, string color, bool subtle) {
            var block = new Dictionary<string, object> { { "type", "TextBlock" }, { "text", text ?? "" }, { "wrap", true } };
            if (weight != null) block["weight"] = weight;
            if (size != null) block["size"] = size;
            if (color != null) block["color"] = color;
            if (subtle) {
                block["isSubtle"] = true;
                block["spacing"] = "Small";
            }
            return block;
        }

        static string Color(Tone tone) {
            return tone == Tone.Good ? "Good" : tone == Tone.Warn ? "Warning" : tone == Tone.Bad ? "Attention" : "Default";
        }

        static string Md(string text) {
            return (text ?? "").Replace("*", "\\*").Replace("#", "\\#");
        }

        internal static string Sign(string secret, long ms) {
            string data = ms + "\n" + secret;
            using (var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret))) {
                return Uri.EscapeDataString(Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(data))));
            }
        }

        internal static string DingTalkUrl(DingTalkSettings d, long ms) {
            string url = (d.webhook ?? "").Trim();
            if (!d.useSign || string.IsNullOrWhiteSpace(d.secret)) return url;
            return url + (url.Contains("?") ? "&" : "?") + "timestamp=" + ms + "&sign=" + Sign(d.secret.Trim(), ms);
        }

        internal static SendResult SendDingTalk(DingTalkSettings d, AlertMessage message) {
            long ms = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            return Post(DingTalkUrl(d, ms), DingTalkBody(d, message), true);
        }

        internal static SendResult SendTeams(TeamsSettings t, AlertMessage message) {
            return Post((t.webhook ?? "").Trim(), TeamsBody(t, message), false);
        }

        static SendResult Post(string url, string json, bool dingTalk) {
            try {
                var request = (HttpWebRequest)WebRequest.Create(url);
                request.Method = "POST";
                request.ContentType = "application/json; charset=utf-8";
                request.Timeout = TimeoutMs;
                request.ReadWriteTimeout = TimeoutMs;
                request.UserAgent = "TinySticky/" + BuildInfo.Version;
                byte[] bytes = new UTF8Encoding(false).GetBytes(json);
                request.ContentLength = bytes.Length;
                using (Stream stream = request.GetRequestStream()) stream.Write(bytes, 0, bytes.Length);
                using (var response = (HttpWebResponse)request.GetResponse()) {
                    int code = (int)response.StatusCode;
                    string text = Read(response);
                    if (code < 200 || code >= 300) return Fail(HttpHint(code, text, dingTalk));
                    return dingTalk ? DingTalkReply(text) : new SendResult { Ok = true };
                }
            } catch (WebException ex) {
                var response = ex.Response as HttpWebResponse;
                if (response != null) {
                    using (response) return Fail(HttpHint((int)response.StatusCode, Read(response), dingTalk));
                }
                return Fail(NetHint(ex));
            } catch (UriFormatException) {
                return Fail("地址格式不对");
            } catch (NotSupportedException) {
                return Fail("地址应该以 https:// 开头");
            } catch (Exception ex) {
                return Fail(ex.Message);
            }
        }

        static SendResult DingTalkReply(string text) {
            int code = -1;
            string message = "";
            try {
                var reply = new JavaScriptSerializer().DeserializeObject(text) as Dictionary<string, object>;
                object value;
                if (reply != null && reply.TryGetValue("errcode", out value) && value != null) code = Convert.ToInt32(value);
                if (reply != null && reply.TryGetValue("errmsg", out value) && value != null) message = value.ToString();
            } catch {
                return Fail("钉钉的回复看不懂：" + Short(text));
            }
            if (code == 0) return new SendResult { Ok = true };
            string lower = message.ToLowerInvariant();
            if (lower.Contains("keywords")) return Fail("钉钉拒收：消息里没有机器人要求的自定义关键词，检查关键词是否和钉钉里一致");
            if (lower.Contains("sign")) return Fail("钉钉拒收：加签校验失败，检查密钥（SEC 开头）是否完整");
            if (lower.Contains("whitelist")) return Fail("钉钉拒收：本机出口 IP 不在机器人的 IP 地址（段）里");
            if (code == 300001 || lower.Contains("token")) return Fail("钉钉拒收：access_token 不对，机器人可能已被删除");
            if (code == 130101 || lower.Contains("too fast")) return Fail("钉钉限流：每个机器人每分钟最多 20 条，稍后再试");
            return Fail("钉钉拒收（" + code + "）：" + message);
        }

        static string HttpHint(int code, string text, bool dingTalk) {
            string who = dingTalk ? "钉钉" : "Teams";
            if (code == 400) return who + "拒收了消息（400）" + (text.Length > 0 ? "：" + Short(text) : "");
            if (code == 401 || code == 403) return who + "没有权限（" + code + "），地址可能少了签名参数或已失效";
            if (code == 404) return "地址不存在（404），" + (dingTalk ? "机器人可能已被删除" : "工作流可能已被删除或关闭");
            if (code == 429) return who + "限流（429），稍后再试";
            if (code >= 500) return who + "服务端出错（" + code + "），稍后再试";
            return who + "返回 " + code + (text.Length > 0 ? "：" + Short(text) : "");
        }

        static string NetHint(WebException ex) {
            switch (ex.Status) {
                case WebExceptionStatus.Timeout: return "连接超时（" + TimeoutMs / 1000 + " 秒），检查网络或代理";
                case WebExceptionStatus.NameResolutionFailure: return "找不到服务器，检查网络或地址";
                case WebExceptionStatus.ProxyNameResolutionFailure: return "找不到代理服务器";
                case WebExceptionStatus.ConnectFailure: return "连不上服务器，检查网络、防火墙或代理";
                case WebExceptionStatus.TrustFailure:
                case WebExceptionStatus.SecureChannelFailure: return "HTTPS 握手失败，可能被代理或证书拦截";
                default: return ex.Message;
            }
        }

        static string Read(HttpWebResponse response) {
            try {
                using (Stream stream = response.GetResponseStream())
                using (var reader = new StreamReader(stream, Encoding.UTF8)) return reader.ReadToEnd().Trim();
            } catch {
                return "";
            }
        }

        static string Short(string text) {
            text = (text ?? "").Replace("\r", " ").Replace("\n", " ");
            return text.Length > 160 ? text.Substring(0, 160) + "…" : text;
        }

        static SendResult Fail(string error) {
            return new SendResult { Error = error };
        }
    }
}
