using System;
using System.Collections.Generic;
using System.IO;
using System.Net.NetworkInformation;
using System.Windows.Forms;
using IPbind.Wpf.Services;

namespace IPbind
{
    /// <summary>
    /// Headless engine bridge on partial class MainForm (compiled only in Beta WPF builds).
    /// Reuses 100% of IPbind.cs's tested networking, Keep DHCP, ARP safety, gateway, and
    /// SettingsStore logic without duplicating it or changing prod's WinForms UI.
    /// </summary>
    partial class MainForm
    {
        internal Action<string, string> WpfLogSink;
        internal Func<string, string, bool> WpfDisconnectedPrompt;

        internal MainForm(bool headlessWpfEngine)
        {
            StoreFile = Path.Combine(AppDir, "ip-list.txt");
            AdapterFile = Path.Combine(AppDir, "adapter.txt");
            UpdateCheckFile = Path.Combine(AppDir, "update-check.txt");
            GatewayFile = Path.Combine(AppDir, "gateway.txt");
            DhcpReminderFile = Path.Combine(AppDir, "dhcp-reminder-dismissed.txt");
            AdapterPopupOffFile = Path.Combine(AppDir, "adapter-popup-off.txt");
            KeepDhcpFile = Path.Combine(AppDir, "keep-dhcp.txt");

            WpfLogSink = delegate { };
            combo = new ComboBox();
            chkAll = new CheckBox();
            txtIPs = new TextBox();
            chkKeepDhcp = new CheckBox();
            chkGateway = new CheckBox();
            lblGwOn = new Label();
            lblGateway = new Label();
            lblDns1 = new Label();
            lblDns2 = new Label();
            cboGwIp = new ComboBox();
            txtGateway = new TextBox();
            txtDns1 = new TextBox();
            txtDns2 = new TextBox();
            lblStatus = new Label();
            btnBind = new Button();
            btnDhcp = new Button();
            btnClear = new Button();
            btnAbout = new Button();
            console = new ConsoleBox();

            LoadKeepDhcpPref();
            LoadList();
            LoadGatewaySettings();
        }

        internal IList<AdapterItem> WpfListAdapters(bool showAll, out string summaryLog)
        {
            chkAll.Checked = showAll;
            LoadAdapters();
            List<AdapterItem> list = new List<AdapterItem>();
            foreach (Adapter a in adapters)
            {
                list.Add(new AdapterItem
                {
                    Name = a.Name,
                    Description = a.Description,
                    Status = a.Status,
                    Mac = a.Mac,
                    DisplayText = a.Name + (string.IsNullOrEmpty(a.Description) ? "" : " — " + a.Description) + (string.IsNullOrEmpty(a.Status) ? "" : " (" + a.Status + ")")
                });
            }
            summaryLog = "Listed " + list.Count + " interface(s) (" + (showAll ? "all" : "wired only") + ").";
            return list;
        }

        internal string WpfGetRememberedAdapterRaw()
        {
            return GetSavedAdapterText();
        }

        internal void WpfSaveRememberedAdapter(AdapterItem item)
        {
            if (item == null) return;
            SaveAdapter(item.Name, item.Mac ?? "", item.Description ?? "");
        }

        internal string WpfLoadIpList(out bool upgraded)
        {
            LoadList();
            upgraded = defaultsUpgraded;
            return txtIPs.Text ?? "";
        }

        internal int WpfSaveIpList(string text, out int invalidCount)
        {
            txtIPs.Text = text ?? "";
            invalidCount = 0;
            List<string> skipped = new List<string>();
            List<string[]> valid = ApplyEntries(skipped);
            invalidCount = skipped.Count;
            SaveList(true);
            return valid.Count;
        }

        internal string WpfRestoreDefaults()
        {
            RestoreDefaults();
            return txtIPs.Text ?? "";
        }

        internal bool WpfLoadKeepDhcpPref()
        {
            LoadKeepDhcpPref();
            return keepDhcpPref;
        }

        internal void WpfSaveKeepDhcpPref(bool enabled)
        {
            keepDhcpPref = enabled;
            chkKeepDhcp.Checked = enabled;
            SaveKeepDhcpPref();
        }

        internal bool WpfIsKeepDhcpSupported(string alias)
        {
            if (string.IsNullOrEmpty(alias)) return true;
            AdapterInfo info = GetAdapterInfo(alias);
            return DetectCoexist(info) != CoexistState.Unsupported;
        }

        internal GatewaySummary WpfLoadGatewaySummary()
        {
            LoadGatewaySettings();
            bool enabled = chkGateway.Checked;
            string gw = (txtGateway.Text ?? "").Trim();
            bool hasDns = !string.IsNullOrWhiteSpace(txtDns1.Text) || !string.IsNullOrWhiteSpace(txtDns2.Text);
            string display = enabled
                ? ("Gateway " + (gw.Length > 0 ? gw : "on") + (hasDns ? " and DNS on" : " on") + ", change in Settings")
                : "";
            return new GatewaySummary
            {
                Enabled = enabled,
                GatewayIp = gw,
                HasDns = hasDns,
                DisplayText = display
            };
        }

        internal BannerState WpfGetBannerState(string alias)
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
            AdapterInfo info = GetAdapterInfo(alias);
            int staticCount = 0;
            if (info != null)
            {
                foreach (UnicastIPAddressInformation ua in info.V4)
                {
                    if (ua.PrefixOrigin == PrefixOrigin.Manual) staticCount++;
                }
            }
            if (staticCount > 0)
            {
                return new BannerState
                {
                    Kind = BannerKind.Amber,
                    Title = staticCount + " static address" + (staticCount == 1 ? "" : "es") + " bound on " + alias,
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

        void SelectAdapterInHeadlessCombo(string alias)
        {
            combo.Items.Clear();
            foreach (Adapter a in adapters)
            {
                combo.Items.Add(a);
                if (string.Equals(a.Name, alias, StringComparison.OrdinalIgnoreCase))
                    combo.SelectedItem = a;
            }
            if (combo.SelectedItem == null && !string.IsNullOrEmpty(alias))
            {
                Adapter fallback = new Adapter { Name = alias, Description = "", Status = AdapterStatus(alias), Mac = "" };
                combo.Items.Add(fallback);
                combo.SelectedItem = fallback;
            }
        }

        internal void WpfShowCurrentConfig(string alias, Action<string, string> log)
        {
            WpfLogSink = log;
            try { ShowCurrentConfig(alias); }
            finally { WpfLogSink = delegate { }; }
        }

        internal bool WpfApplyStaticIps(string alias, string ipListText, bool keepDhcp, Action<string, string> log)
        {
            WpfLogSink = log;
            try
            {
                SelectAdapterInHeadlessCombo(alias);
                txtIPs.Text = ipListText ?? "";
                chkKeepDhcp.Checked = keepDhcp;
                return InvokeBind();
            }
            finally { WpfLogSink = delegate { }; }
        }

        internal bool WpfReturnToDhcp(string alias, Action<string, string> log)
        {
            WpfLogSink = log;
            try
            {
                SelectAdapterInHeadlessCombo(alias);
                return InvokeDhcp();
            }
            finally { WpfLogSink = delegate { }; }
        }
    }
}

namespace IPbind.Wpf.Services
{
    public sealed class RealNetworkService : INetworkService
    {
        readonly MainForm engine;

        public RealNetworkService()
        {
            engine = new MainForm(true);
            engine.WpfDisconnectedPrompt = IPbind.Wpf.Views.Dialogs.DisconnectedInterfaceDialogWindow.Ask;
        }

        public IList<AdapterItem> ListAdapters(bool showAll, out string summaryLog)
        {
            return engine.WpfListAdapters(showAll, out summaryLog);
        }

        public string GetRememberedAdapterRaw() { return engine.WpfGetRememberedAdapterRaw(); }
        public void SaveRememberedAdapter(AdapterItem adapter) { engine.WpfSaveRememberedAdapter(adapter); }
        public string LoadIpList(out bool defaultsUpgraded) { return engine.WpfLoadIpList(out defaultsUpgraded); }
        public int SaveIpList(string text, out int invalidCount) { return engine.WpfSaveIpList(text, out invalidCount); }
        public string RestoreDefaultIpList() { return engine.WpfRestoreDefaults(); }
        public bool LoadKeepDhcpPref() { return engine.WpfLoadKeepDhcpPref(); }
        public void SaveKeepDhcpPref(bool enabled) { engine.WpfSaveKeepDhcpPref(enabled); }
        public bool IsKeepDhcpSupported(string alias) { return engine.WpfIsKeepDhcpSupported(alias); }
        public GatewaySummary LoadGatewaySummary() { return engine.WpfLoadGatewaySummary(); }
        public BannerState GetBannerState(string alias) { return engine.WpfGetBannerState(alias); }

        public void ShowCurrentConfig(string alias, Action<string, string> log)
        {
            engine.WpfShowCurrentConfig(alias, log);
        }

        public bool ApplyStaticIps(string alias, string ipListText, bool keepDhcp, Action<string, string> log)
        {
            return engine.WpfApplyStaticIps(alias, ipListText, keepDhcp, log);
        }

        public bool ReturnToDhcp(string alias, Action<string, string> log)
        {
            return engine.WpfReturnToDhcp(alias, log);
        }
    }
}
