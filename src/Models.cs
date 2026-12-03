using System;
using System.Collections.Generic;

namespace TinySticky {
    internal enum RunState {
        Up,
        Down,
        Partial,
        Unhealthy,
        Unknown
    }

    internal sealed class PortDefinition {
        public int port { get; set; }
        public string label { get; set; }
    }

    internal sealed class ServiceDefinition {
        public string name { get; set; }
        public string health { get; set; }
        public string process { get; set; }
        public List<PortDefinition> ports { get; set; }
        public bool? notify { get; set; }
        public int? notifyAfter { get; set; }
    }

    internal sealed class NotifyChoice {
        public bool On;
        public int? After;
    }

    internal sealed class Listener {
        public int Port;
        public int Pid;
        public string ProcessName;
        public bool Loopback;
    }

    internal sealed class PortView {
        public int Port;
        public string Label;
        public bool Listening;
        public bool LoopbackOnly;
    }

    internal sealed class ServiceView {
        public string Name;
        public string HealthUrl;
        public string Process;
        public RunState State;
        public bool LocalOnly;
        public DateTime? Since;
        public bool Notify;
        public int? NotifyAfter;
        public readonly List<PortView> Ports = new List<PortView>();
    }

    internal sealed class UnknownView {
        public int Port;
        public int Pid;
        public string ProcessName;
        public bool LoopbackOnly;
    }

    internal sealed class UnknownGroup {
        public string Name;
        public bool LoopbackOnly;
        public readonly List<int> Ports = new List<int>();

        public string PortText() {
            int count = Math.Min(3, Ports.Count);
            string text = Ports[0].ToString();
            for (int i = 1; i < count; i++) text += " · " + Ports[i];
            if (Ports.Count > count) text += " 共 " + Ports.Count + " 个";
            return text;
        }
    }

    internal sealed class Board {
        public readonly List<ServiceView> Services = new List<ServiceView>();
        public readonly List<UnknownView> Unknown = new List<UnknownView>();
        public readonly List<UnknownGroup> UnknownGroups = new List<UnknownGroup>();
        public string CatalogPath;
        public string CatalogError;
        public bool ScanFailed;
        public DateTime ScannedAt;
    }

    internal sealed class CatalogLoad {
        public List<ServiceDefinition> Services = new List<ServiceDefinition>();
        public string Path;
        public string Error;
    }

    internal sealed class WindowSettings {
        public int x { get; set; }
        public int y { get; set; }
        public int width { get; set; }
        public int height { get; set; }
        public bool hasPosition { get; set; }
        public bool hasSize { get; set; }
        public double opacity { get; set; }
        public bool topMost { get; set; }
        public bool clickThrough { get; set; }
        public bool collapsed { get; set; }
        public string theme { get; set; }

        public static WindowSettings CreateDefault() {
            return new WindowSettings {
                opacity = 0.88,
                topMost = true,
                collapsed = false,
                theme = "yellow"
            };
        }
    }
}
