using System;
using System.Collections.Generic;
using System.Text;

namespace IPbind.Wpf.Services
{
    public sealed class AdapterItem
    {
        public string Name { get; set; }
        public string Description { get; set; }
        public string Status { get; set; }
        public string Mac { get; set; }
        public string DisplayText { get; set; }

        public override string ToString()
        {
            return DisplayText ?? Name ?? "";
        }
    }

    public enum BannerKind
    {
        Green,
        Amber
    }

    public sealed class BannerState
    {
        public BannerKind Kind { get; set; }
        public string Title { get; set; }
        public string Subtitle { get; set; }
    }

    public sealed class GatewaySummary
    {
        public bool Enabled { get; set; }
        public string GatewayIp { get; set; }
        public bool HasDns { get; set; }
        public string DisplayText { get; set; }
    }

    public sealed class LogEntry
    {
        public string Timestamp { get; set; }
        public string Level { get; set; }
        public string Message { get; set; }
        public bool IsSeparator { get; set; }
    }

    public interface INetworkService
    {
        IList<AdapterItem> ListAdapters(bool showAll, out string summaryLog);
        string GetRememberedAdapterRaw();
        void SaveRememberedAdapter(AdapterItem adapter);

        string LoadIpList(out bool defaultsUpgraded);
        int SaveIpList(string text, out int invalidCount);
        string RestoreDefaultIpList();

        bool LoadKeepDhcpPref();
        void SaveKeepDhcpPref(bool enabled);
        bool IsKeepDhcpSupported(string alias);

        GatewaySummary LoadGatewaySummary();
        BannerState GetBannerState(string alias);

        void ShowCurrentConfig(string alias, Action<string, string> log);
        bool ApplyStaticIps(string alias, string ipListText, bool keepDhcp, Action<string, string> log);
        bool ReturnToDhcp(string alias, Action<string, string> log);
    }

    /// <summary>
    /// Deterministic in-memory fake for headless unit tests and offscreen DPI snapshots.
    /// Touches zero OS network interfaces or disk files.
    /// </summary>
    public sealed class FakeNetworkService : INetworkService
    {
        public static readonly string[] DefaultIps = new string[]
        {
            "10.10.10.98/24",
            "10.255.255.98/24",
            "10.255.128.98/24",
            "192.168.0.98/24",
            "192.168.1.98/24",
            "192.168.2.98/24",
            "192.168.4.98/24",
            "192.168.255.98/24"
        };

        readonly List<AdapterItem> wiredAdapters;
        readonly List<AdapterItem> allAdapters;
        readonly Dictionary<string, bool> staticBound = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        string savedIpList;
        string rememberedRaw = "Onboard Ethernet";
        bool keepDhcpPref = true;
        GatewaySummary gatewaySummary;

        public FakeNetworkService(bool gatewayEnabled = true)
        {
            AdapterItem onboard = new AdapterItem
            {
                Name = "Onboard Ethernet",
                Description = "Intel Ethernet Connection I219-LM",
                Status = "Up",
                Mac = "00:11:22:33:44:55",
                DisplayText = "Onboard Ethernet | Intel Ethernet Connection I219-LM [Up]"
            };
            AdapterItem vpn = new AdapterItem
            {
                Name = "WireGuard Tunnel",
                Description = "WireGuard Tunnel Adapter",
                Status = "Down",
                Mac = "00:11:22:33:44:66",
                DisplayText = "WireGuard Tunnel | WireGuard Tunnel Adapter [Down]"
            };
            wiredAdapters = new List<AdapterItem> { onboard };
            allAdapters = new List<AdapterItem> { onboard, vpn };
            savedIpList = string.Join("\r\n", DefaultIps);
            gatewaySummary = new GatewaySummary
            {
                Enabled = gatewayEnabled,
                GatewayIp = "192.168.1.1",
                HasDns = true,
                DisplayText = "Gateway 192.168.1.1 and DNS on, change in Settings"
            };
        }

        public void SetGatewayEnabled(bool enabled)
        {
            gatewaySummary.Enabled = enabled;
        }

        public IList<AdapterItem> ListAdapters(bool showAll, out string summaryLog)
        {
            List<AdapterItem> src = showAll ? allAdapters : wiredAdapters;
            summaryLog = "Listed " + src.Count + " interface(s) (" + (showAll ? "all" : "wired only") + ").";
            return new List<AdapterItem>(src);
        }

        public string GetRememberedAdapterRaw() { return rememberedRaw; }

        public void SetRememberedAdapterRaw(string raw)
        {
            rememberedRaw = raw ?? "";
        }

        public void SaveRememberedAdapter(AdapterItem adapter)
        {
            rememberedRaw = adapter != null ? AdapterMemory.Format(adapter.Name, adapter.Mac, adapter.Description) : "";
        }

        public string LoadIpList(out bool defaultsUpgraded)
        {
            defaultsUpgraded = false;
            return savedIpList;
        }

        public int SaveIpList(string text, out int invalidCount)
        {
            invalidCount = 0;
            savedIpList = text ?? "";
            int count = 0;
            foreach (string raw in savedIpList.Replace("\r", "").Split('\n'))
            {
                string t = raw.Trim();
                if (t.Length == 0 || t.StartsWith("#")) continue;
                if (t.Contains(".")) count++;
                else invalidCount++;
            }
            return count;
        }

        public string RestoreDefaultIpList()
        {
            savedIpList = string.Join("\r\n", DefaultIps);
            return savedIpList;
        }

        public bool LoadKeepDhcpPref() { return keepDhcpPref; }
        public void SaveKeepDhcpPref(bool enabled) { keepDhcpPref = enabled; }
        public bool IsKeepDhcpSupported(string alias) { return true; }
        public GatewaySummary LoadGatewaySummary() { return gatewaySummary; }

        public BannerState GetBannerState(string alias)
        {
            if (string.IsNullOrEmpty(alias))
            {
                return new BannerState
                {
                    Kind = BannerKind.Green,
                    Title = "No LAN interface selected",
                    Subtitle = "Connect a wired adapter or click Refresh."
                };
            }
            bool bound;
            if (staticBound.TryGetValue(alias, out bound) && bound)
            {
                return new BannerState
                {
                    Kind = BannerKind.Amber,
                    Title = "Static addresses bound on " + alias,
                    Subtitle = "Return to DHCP before plugging into a live network."
                };
            }
            return new BannerState
            {
                Kind = BannerKind.Green,
                Title = "No static addresses on " + alias,
                Subtitle = "Safe to plug into a live network."
            };
        }

        public void ShowCurrentConfig(string alias, Action<string, string> log)
        {
            bool bound;
            staticBound.TryGetValue(alias ?? "", out bound);
            log("Current IPv4 config for '" + alias + "':", "INFO");
            log("  DHCP enabled:     " + (bound && !keepDhcpPref ? "No" : "Yes"), "INFO");
            log("  IP Address:       192.168.50.23", "INFO");
            log("  Subnet Prefix:    192.168.50.0/24 (mask 255.255.255.0)", "INFO");
            log("  Default Gateway:  192.168.50.1", "INFO");
            log("  InterfaceMetric:  25", "INFO");
            if (bound) log("  Static addresses: 8 bound", "INFO");
        }

        public bool ApplyStaticIps(string alias, string ipListText, bool keepDhcp, Action<string, string> log)
        {
            if (string.IsNullOrEmpty(alias)) { log("No interface selected.", "WARN"); return false; }
            int invalid;
            int count = SaveIpList(ipListText, out invalid);
            if (count == 0) { log("No valid addresses to apply.", "WARN"); return false; }
            staticBound[alias] = true;
            log("Applied " + count + " static address(es) to '" + alias + "'" + (keepDhcp ? " (Keep DHCP on)." : "."), "OK");
            return true;
        }

        public bool ReturnToDhcp(string alias, Action<string, string> log)
        {
            if (string.IsNullOrEmpty(alias)) { log("No interface selected.", "WARN"); return false; }
            staticBound[alias] = false;
            log("Returning '" + alias + "' to DHCP...", "INFO");
            log("Back to DHCP - verified.", "OK");
            return true;
        }
    }
}
