using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace TinySticky {
    internal static class Catalog {
        const string SharedPath = @"C:\srv\services.json";

        // Windows hands out ports from 49152 up when a program asks for "any free port".
        internal const int DynamicPortStart = 49152;

        // Many unrelated programs run under these names, so a catalog entry must never claim them by name.
        static readonly HashSet<string> GenericHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "python", "pythonw", "py", "node", "java", "javaw", "dotnet", "ruby", "php", "php-cgi",
            "perl", "deno", "bun", "powershell", "pwsh", "cmd", "wslrelay", "com.docker.backend"
        };

        internal static CatalogLoad Load() {
            string beside = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "services.json");
            if (File.Exists(SharedPath)) return ReadFile(SharedPath);
            if (File.Exists(beside)) return ReadFile(beside);
            return Parse(EmbeddedJson.Text, null, null);
        }

        internal static string EmbeddedText() {
            return EmbeddedJson.Text;
        }

        // Readers must not block File.Replace from another user's sticky.
        internal static string ReadShared(string path) {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream, Encoding.UTF8, true))
                return reader.ReadToEnd();
        }

        static CatalogLoad ReadFile(string path) {
            try {
                string json = ReadShared(path);
                CatalogLoad load = Parse(json, path, null);
                load.Path = path;
                return load;
            } catch (Exception ex) {
                CatalogLoad fallback = Parse(EmbeddedJson.Text, null, null);
                fallback.Error = "清单无法读取，已改用内置清单：" + ex.Message;
                return fallback;
            }
        }

        internal static CatalogLoad Parse(string json, string path, string error) {
            var load = new CatalogLoad();
            load.Path = path;
            load.Error = error;
            if (string.IsNullOrWhiteSpace(json)) {
                load.Error = "清单是空的";
                return load;
            }
            if (json[0] == '\uFEFF') json = json.Substring(1);
            try {
                var serializer = new JavaScriptSerializer();
                List<ServiceDefinition> raw = serializer.Deserialize<List<ServiceDefinition>>(json);
                if (raw == null) {
                    load.Error = "清单格式不对，需要一个服务数组";
                    return load;
                }
                foreach (ServiceDefinition svc in raw) {
                    ServiceDefinition clean = Normalize(svc);
                    if (clean != null) load.Services.Add(clean);
                }
                if (load.Services.Count == 0)
                    load.Error = "清单里没有可用的服务";
            } catch (Exception ex) {
                load.Services.Clear();
                load.Error = "清单无法解析：" + ex.Message;
            }
            return load;
        }

        internal static string CleanProcess(string process) {
            if (string.IsNullOrWhiteSpace(process)) return null;
            string name = process.Trim();
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4).TrimEnd();
            return name.Length == 0 ? null : name;
        }

        internal static bool IsGenericHost(string process) {
            string name = CleanProcess(process);
            return name == null || GenericHosts.Contains(name);
        }

        // Fixed ports are written as-is. Random ports are never pinned: the entry follows the process
        // by name instead, unless the name is shared by unrelated programs.
        internal static void Upsert(string path, string name, string process, IList<int> ports) {
            if (string.IsNullOrWhiteSpace(path)) throw new InvalidOperationException("没有可写的清单");
            name = (name ?? "").Trim();
            if (name.Length == 0) throw new InvalidOperationException("名字是空的");
            if (ports == null || ports.Count == 0) throw new InvalidOperationException("没有端口");
            List<ServiceDefinition> services = LoadForWrite(path);
            var fixedPorts = new SortedSet<int>();
            var dynamicPorts = new SortedSet<int>();
            foreach (int port in ports) {
                if (port < 1 || port > 65535) continue;
                if (port < DynamicPortStart) fixedPorts.Add(port);
                else dynamicPorts.Add(port);
            }
            if (fixedPorts.Count == 0 && dynamicPorts.Count == 0) throw new InvalidOperationException("没有端口");
            process = CleanProcess(process);
            bool byProcess = dynamicPorts.Count > 0 && !IsGenericHost(process)
                && !process.StartsWith("pid ", StringComparison.Ordinal);
            SortedSet<int> wanted = fixedPorts.Count > 0 ? fixedPorts : byProcess ? new SortedSet<int>() : dynamicPorts;

            ServiceDefinition found = null;
            foreach (ServiceDefinition svc in services) {
                bool sameProcess = byProcess && string.Equals(CleanProcess(svc.process), process, StringComparison.OrdinalIgnoreCase);
                if (sameProcess || (wanted.Count > 0 && SamePorts(svc, wanted))) {
                    found = svc;
                    break;
                }
            }
            if (found != null) {
                found.name = name;
                if (byProcess && CleanProcess(found.process) == null) found.process = process;
            } else {
                var created = new ServiceDefinition();
                created.name = name;
                created.process = byProcess ? process : null;
                created.ports = new List<PortDefinition>();
                foreach (int port in wanted) created.ports.Add(new PortDefinition { port = port, label = "" });
                services.Add(created);
            }
            Write(path, Format(services));
        }

        internal static bool SetNotify(string path, IDictionary<string, NotifyChoice> choices) {
            if (string.IsNullOrWhiteSpace(path)) throw new InvalidOperationException("没有可写的清单");
            List<ServiceDefinition> services = LoadForWrite(path);
            bool changed = false;
            foreach (ServiceDefinition svc in services) {
                NotifyChoice choice;
                if (!choices.TryGetValue(svc.name, out choice)) continue;
                bool? on = choice.On ? true : (bool?)null;
                int? after = choice.After.HasValue ? ClampMinutes(choice.After.Value) : (int?)null;
                if (svc.notify == on && svc.notifyAfter == after) continue;
                svc.notify = on;
                svc.notifyAfter = after;
                changed = true;
            }
            if (changed) Write(path, Format(services));
            return changed;
        }

        internal static List<ServiceDefinition> LoadForWrite(string path) {
            if (!File.Exists(path)) return Parse(EmbeddedJson.Text, null, null).Services;
            CatalogLoad load = Parse(ReadShared(path), path, null);
            if (!string.IsNullOrEmpty(load.Error)) throw new InvalidOperationException(load.Error);
            return load.Services;
        }

        internal static int ClampMinutes(int minutes) {
            return Math.Max(0, Math.Min(1440, minutes));
        }

        internal static void Write(string path, string text) {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, text, new UTF8Encoding(true));
            try {
                for (int attempt = 0; ; attempt++) {
                    try {
                        if (File.Exists(path)) File.Replace(tmp, path, null);
                        else File.Move(tmp, path);
                        return;
                    } catch (IOException) when (attempt < 4) {
                        Thread.Sleep(100);
                    }
                }
            } finally {
                try {
                    if (File.Exists(tmp)) File.Delete(tmp);
                } catch {
                }
            }
        }

        static bool SamePorts(ServiceDefinition svc, SortedSet<int> ports) {
            if (svc.ports == null || svc.ports.Count != ports.Count) return false;
            foreach (PortDefinition port in svc.ports) {
                if (!ports.Contains(port.port)) return false;
            }
            return true;
        }

        static string Format(List<ServiceDefinition> services) {
            var sb = new StringBuilder();
            sb.Append("[\n");
            for (int i = 0; i < services.Count; i++) {
                ServiceDefinition svc = services[i];
                var fields = new List<string>();
                fields.Add("    \"name\": \"" + Esc(svc.name) + "\"");
                if (!string.IsNullOrWhiteSpace(svc.health))
                    fields.Add("    \"health\": \"" + Esc(svc.health.Trim()) + "\"");
                string process = CleanProcess(svc.process);
                if (process != null)
                    fields.Add("    \"process\": \"" + Esc(process) + "\"");
                if (svc.notify == true)
                    fields.Add("    \"notify\": true");
                if (svc.notifyAfter.HasValue)
                    fields.Add("    \"notifyAfter\": " + svc.notifyAfter.Value);
                if (svc.ports != null && svc.ports.Count > 0) {
                    var ports = new StringBuilder();
                    ports.Append("    \"ports\": [\n");
                    for (int p = 0; p < svc.ports.Count; p++) {
                        PortDefinition port = svc.ports[p];
                        ports.Append("      { \"port\": ").Append(port.port);
                        if (!string.IsNullOrWhiteSpace(port.label))
                            ports.Append(", \"label\": \"").Append(Esc(port.label.Trim())).Append("\"");
                        ports.Append(" }");
                        if (p + 1 < svc.ports.Count) ports.Append(",");
                        ports.Append("\n");
                    }
                    ports.Append("    ]");
                    fields.Add(ports.ToString());
                }
                sb.Append("  {\n").Append(string.Join(",\n", fields)).Append("\n  }");
                if (i + 1 < services.Count) sb.Append(",");
                sb.Append("\n");
            }
            sb.Append("]\n");
            return sb.ToString();
        }

        internal static string Esc(string value) {
            if (string.IsNullOrEmpty(value)) return "";
            return value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "").Replace("\n", "");
        }

        static ServiceDefinition Normalize(ServiceDefinition svc) {
            if (svc == null || string.IsNullOrWhiteSpace(svc.name)) return null;
            string process = CleanProcess(svc.process);
            var ports = new List<PortDefinition>();
            var seen = new HashSet<int>();
            if (svc.ports != null) {
                foreach (PortDefinition port in svc.ports) {
                    if (port == null || port.port < 1 || port.port > 65535) continue;
                    if (!seen.Add(port.port)) continue;
                    ports.Add(new PortDefinition {
                        port = port.port,
                        label = string.IsNullOrWhiteSpace(port.label) ? "" : port.label.Trim()
                    });
                }
            }
            if (ports.Count == 0 && process == null) return null;
            return new ServiceDefinition {
                name = svc.name.Trim(),
                health = string.IsNullOrWhiteSpace(svc.health) ? null : svc.health.Trim(),
                process = process,
                ports = ports,
                notify = svc.notify == true ? true : (bool?)null,
                notifyAfter = svc.notifyAfter.HasValue ? ClampMinutes(svc.notifyAfter.Value) : (int?)null
            };
        }
    }
}
