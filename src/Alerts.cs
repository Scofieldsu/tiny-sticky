using System;
using System.Collections.Generic;
using System.Linq;

namespace TinySticky {
    internal enum AlertPhase {
        Counting,
        Alerted,
        Recovering
    }

    internal sealed class AlertTrack {
        public AlertPhase Phase;
        public DateTime Since;
        public DateTime UpSince;
    }

    internal sealed class AlertProgress {
        public DateTime Updated;
        public readonly Dictionary<string, AlertTrack> Services = new Dictionary<string, AlertTrack>();
    }

    internal sealed class AlertItem {
        public string Name;
        public RunState State;
        public bool Recovered;
        public DateTime Since;
        public DateTime Until;
        public string Detail;
    }

    internal sealed class AlertMessage {
        public bool Test;
        public string Title;
        public string Machine;
        public DateTime At;
        public readonly List<AlertItem> Items = new List<AlertItem>();
        public readonly List<KeyValuePair<string, string>> Notes = new List<KeyValuePair<string, string>>();

        public bool HasAlert {
            get { return Items.Any(item => !item.Recovered); }
        }

        public bool Good {
            get { return !Test && !HasAlert; }
        }
    }

    internal static class Alerts {
        internal const int RecoverMinutes = 1;

        internal static bool Abnormal(RunState state) {
            return state == RunState.Partial || state == RunState.Down || state == RunState.Unhealthy;
        }

        // Moves each service one scan forward. Every service is tracked, subscribed or not, so ticking
        // one that has been down for a while alerts on the next scan.
        internal static List<AlertItem> Step(AlertProgress progress, Board board, int defaultAfter, bool recover, DateTime now, out bool changed) {
            changed = false;
            var due = new List<AlertItem>();
            if (board == null || board.ScanFailed) return due;
            if (board.Services.Count == 0 && !string.IsNullOrEmpty(board.CatalogError)) return due;
            var seen = new HashSet<string>();
            foreach (ServiceView service in board.Services) {
                string key = service.Name ?? "";
                if (!seen.Add(key) || service.State == RunState.Unknown) continue;
                bool bad = Abnormal(service.State);
                AlertTrack track;
                if (!progress.Services.TryGetValue(key, out track)) {
                    if (!bad) continue;
                    track = new AlertTrack { Phase = AlertPhase.Counting, Since = now };
                    progress.Services[key] = track;
                    changed = true;
                }
                int after = Catalog.ClampMinutes(service.NotifyAfter ?? defaultAfter);
                switch (track.Phase) {
                    case AlertPhase.Counting:
                        if (!bad) {
                            progress.Services.Remove(key);
                            changed = true;
                        } else if (service.Notify && now - track.Since >= TimeSpan.FromMinutes(after)) {
                            track.Phase = AlertPhase.Alerted;
                            due.Add(Item(service, track, now, false));
                            changed = true;
                        }
                        break;
                    case AlertPhase.Alerted:
                        if (!bad) {
                            track.Phase = AlertPhase.Recovering;
                            track.UpSince = now;
                            changed = true;
                        }
                        break;
                    case AlertPhase.Recovering:
                        if (bad) {
                            track.Phase = AlertPhase.Alerted;
                            changed = true;
                        } else if (now - track.UpSince >= TimeSpan.FromMinutes(RecoverMinutes)) {
                            progress.Services.Remove(key);
                            changed = true;
                            if (service.Notify && recover) due.Add(Item(service, track, track.UpSince, true));
                        }
                        break;
                }
            }
            foreach (string gone in progress.Services.Keys.Where(key => !seen.Contains(key)).ToList()) {
                progress.Services.Remove(gone);
                changed = true;
            }
            return due;
        }

        internal static AlertItem Item(ServiceView service, AlertTrack track, DateTime until, bool recovered) {
            return new AlertItem {
                Name = service.Name ?? "",
                State = service.State,
                Recovered = recovered,
                Since = track.Since,
                Until = until,
                Detail = recovered ? "" : Detail(service)
            };
        }

        static string Detail(ServiceView service) {
            if (service.State == RunState.Unhealthy)
                return "健康检查失败 " + (service.HealthUrl ?? "");
            List<string> down = service.Ports.Where(port => !port.Listening)
                .Select(port => port.Port + (string.IsNullOrEmpty(port.Label) ? "" : " " + port.Label) + " 未监听")
                .ToList();
            if (down.Count > 0) return string.Join("，", down);
            if (service.Ports.Count == 0 && !string.IsNullOrEmpty(service.Process))
                return "进程 " + service.Process + " 没有在监听";
            return "";
        }

        internal static AlertMessage Compose(IList<AlertItem> items, string machine, DateTime now) {
            var message = new AlertMessage { Machine = machine, At = now };
            message.Items.AddRange(items);
            int bad = items.Count(item => !item.Recovered);
            int good = items.Count - bad;
            if (items.Count == 1) {
                AlertItem only = items[0];
                message.Title = only.Recovered ? "【恢复】" + only.Name + " 恢复正常" : "【异常】" + only.Name + " " + StateText(only.State);
            } else if (good == 0) {
                message.Title = "【异常】" + bad + " 个服务";
            } else if (bad == 0) {
                message.Title = "【恢复】" + good + " 个服务恢复正常";
            } else {
                message.Title = "【异常】" + bad + " 个异常，" + good + " 个恢复";
            }
            return message;
        }

        internal static AlertMessage Test(NotifyConfig config, IList<string> subscribed, DateTime now) {
            var message = new AlertMessage { Test = true, Title = "【测试】Tiny 通知测试", Machine = config.MachineName, At = now };
            message.Notes.Add(new KeyValuePair<string, string>("已订阅", subscribed.Count == 0 ? "还没有勾选服务" : string.Join("、", subscribed)));
            message.Notes.Add(new KeyValuePair<string, string>("推送规则", config.AfterMinutes == 0 ? "一异常就推送" : "连续异常 " + config.AfterMinutes + " 分钟后推送"));
            message.Notes.Add(new KeyValuePair<string, string>(null, "这是一条测试消息，收到说明设置没问题"));
            return message;
        }

        internal static string StateText(RunState state) {
            switch (state) {
                case RunState.Up: return "正常";
                case RunState.Down: return "未启动";
                case RunState.Partial: return "部分异常";
                case RunState.Unhealthy: return "无响应";
                default: return "未能检测";
            }
        }

        internal static string SinceLine(AlertItem item, DateTime now) {
            return "从 " + Clock(item.Since, now) + " 开始，已持续 " + Span(now - item.Since);
        }

        internal static string RecoverLine(AlertItem item) {
            return "异常持续 " + Span(item.Until - item.Since) + "（" + Clock(item.Since, item.Until) + " – " + Clock(item.Until, item.Until) + "）";
        }

        internal static string Clock(DateTime at, DateTime now) {
            return at.ToString(at.Date == now.Date ? "HH:mm" : "M-d HH:mm");
        }

        internal static string Span(TimeSpan span) {
            int minutes = (int)Math.Floor(Math.Max(0, span.TotalMinutes));
            if (minutes < 1) return "不到 1 分钟";
            if (minutes < 60) return minutes + " 分钟";
            if (minutes < 1440) return minutes / 60 + " 小时" + (minutes % 60 > 0 ? " " + minutes % 60 + " 分钟" : "");
            int hours = minutes / 60;
            return hours / 24 + " 天" + (hours % 24 > 0 ? " " + hours % 24 + " 小时" : "");
        }
    }
}
