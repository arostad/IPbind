using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using IPbind.Wpf.Infrastructure;
using IPbind.Wpf.Services;

namespace IPbind.Wpf.ViewModels
{
    public sealed class MainWindowViewModel : ViewModelBase
    {
        readonly INetworkService net;
        readonly Func<string> clock;

        BannerKind bannerKind = BannerKind.Green;
        string bannerTitle = "";
        string bannerSubtitle = "";
        bool gatewayEnabled;
        string gatewaySummaryText = "";
        AdapterItem selectedAdapter;
        bool showAllAdapters;
        bool keepDhcp = true;
        bool keepDhcpSupported = true;
        string ipListText = "";
        string statusText = "Ready.";
        string statusLevel = "INFO";
        bool isBusy;
        bool initializing;

        string pendingAdapterNoticeHeading;
        string pendingAdapterNoticeMessage;

        bool updateBannerVisible;
        string updateBannerText = "";
        string updateActionText = "Update now";
        bool isUpdating;
        bool launchUpdateCheckStarted;
        bool updateBannerDismissed;
        IUpdateService activeUpdateSvc;
        Action<Action> activeUiInvoke;
        Action activeShutdownApp;

        public MainWindowViewModel(INetworkService networkService, Func<string> clockProvider = null)
        {
            if (networkService == null) throw new ArgumentNullException("networkService");
            net = networkService;
            clock = clockProvider ?? (() => DateTime.Now.ToString("HH:mm:ss"));

            Adapters = new ObservableCollection<AdapterItem>();
            ConsoleEntries = new ObservableCollection<LogEntry>();

            ShowCurrentCommand = new RelayCommand(ExecuteShowCurrent, () => !IsBusy && SelectedAdapter != null);
            RefreshAdaptersCommand = new RelayCommand(ExecuteRefreshAdapters, () => !IsBusy);
            SaveListCommand = new RelayCommand(ExecuteSaveList, () => !IsBusy);
            RestoreDefaultsCommand = new RelayCommand(ExecuteRestoreDefaults, () => !IsBusy);
            ApplyCommand = new RelayCommand(ExecuteApply, () => !IsBusy && SelectedAdapter != null);
            ReturnToDhcpCommand = new RelayCommand(ExecuteReturnToDhcp, () => !IsBusy && SelectedAdapter != null);
            ClearConsoleCommand = new RelayCommand(ExecuteClearConsole);

            OpenCidrHelpCommand = new RelayCommand(ExecuteOpenCidrHelp);
            OpenGatewaySettingsCommand = new RelayCommand(ExecuteOpenGatewaySettings);
            OpenAboutCommand = new RelayCommand(ExecuteOpenAbout);
            OpenHelpCommand = new RelayCommand(ExecuteOpenHelp);
            OpenSettingsCommand = new RelayCommand(ExecuteOpenSettings);
            InstallUpdateCommand = new RelayCommand(ExecuteInstallUpdate, () => !IsUpdating && activeUpdateSvc != null);
            DismissUpdateBannerCommand = new RelayCommand(ExecuteDismissUpdateBanner, () => !IsUpdating);
        }

        public event Action CidrHelpRequested;
        public event Action HelpRequested;
        public event Action GatewaySettingsRequested;
        public event Action AboutRequested;
        public event Action SettingsRequested;

        public string WindowTitle
        {
            get { return BuildInfo.AppName + " v" + BuildInfo.DisplayVersion; }
        }

        public BannerKind BannerKind
        {
            get { return bannerKind; }
            private set { SetProperty(ref bannerKind, value); }
        }

        public string BannerTitle
        {
            get { return bannerTitle; }
            private set { SetProperty(ref bannerTitle, value); }
        }

        public string BannerSubtitle
        {
            get { return bannerSubtitle; }
            private set { SetProperty(ref bannerSubtitle, value); }
        }

        public bool GatewayEnabled
        {
            get { return gatewayEnabled; }
            private set { SetProperty(ref gatewayEnabled, value); }
        }

        public string GatewaySummaryText
        {
            get { return gatewaySummaryText; }
            private set { SetProperty(ref gatewaySummaryText, value); }
        }

        public ObservableCollection<AdapterItem> Adapters { get; private set; }
        public ObservableCollection<LogEntry> ConsoleEntries { get; private set; }

        public AdapterItem SelectedAdapter
        {
            get { return selectedAdapter; }
            set
            {
                if (SetProperty(ref selectedAdapter, value))
                {
                    if (!initializing && value != null)
                    {
                        net.SaveRememberedAdapter(value);
                        AppendLog("Interface set to '" + value.Name + "'.", "INFO");
                    }
                    RefreshBannerAndCoexist();
                    RaiseAllCanExecute();
                }
            }
        }

        public bool ShowAllAdapters
        {
            get { return showAllAdapters; }
            set
            {
                if (SetProperty(ref showAllAdapters, value) && !initializing)
                    ExecuteRefreshAdapters();
            }
        }

        public bool KeepDhcp
        {
            get { return keepDhcp; }
            set
            {
                if (SetProperty(ref keepDhcp, value) && !initializing)
                {
                    net.SaveKeepDhcpPref(value);
                    AppendLog("Keep DHCP " + (value ? "on" : "off") + ".", "INFO");
                }
            }
        }

        public bool KeepDhcpSupported
        {
            get { return keepDhcpSupported; }
            private set { SetProperty(ref keepDhcpSupported, value); }
        }

        public string IpListText
        {
            get { return ipListText; }
            set { SetProperty(ref ipListText, value); }
        }

        public string StatusText
        {
            get { return statusText; }
            private set { SetProperty(ref statusText, value); }
        }

        public string StatusLevel
        {
            get { return statusLevel; }
            private set { SetProperty(ref statusLevel, value); }
        }

        void SetStatus(string text, string level)
        {
            StatusLevel = level ?? "INFO";
            StatusText = text ?? "Ready.";
        }

        public bool IsBusy
        {
            get { return isBusy; }
            private set
            {
                if (SetProperty(ref isBusy, value))
                    RaiseAllCanExecute();
            }
        }

        public RelayCommand ShowCurrentCommand { get; private set; }
        public RelayCommand RefreshAdaptersCommand { get; private set; }
        public RelayCommand SaveListCommand { get; private set; }
        public RelayCommand RestoreDefaultsCommand { get; private set; }
        public RelayCommand ApplyCommand { get; private set; }
        public RelayCommand ReturnToDhcpCommand { get; private set; }
        public RelayCommand ClearConsoleCommand { get; private set; }
        public RelayCommand OpenCidrHelpCommand { get; private set; }
        public RelayCommand OpenHelpCommand { get; private set; }
        public RelayCommand OpenGatewaySettingsCommand { get; private set; }
        public RelayCommand OpenAboutCommand { get; private set; }
        public RelayCommand OpenSettingsCommand { get; private set; }
        public RelayCommand InstallUpdateCommand { get; private set; }
        public RelayCommand DismissUpdateBannerCommand { get; private set; }

        public bool UpdateBannerVisible
        {
            get { return updateBannerVisible; }
            private set { SetProperty(ref updateBannerVisible, value); }
        }

        public string UpdateBannerText
        {
            get { return updateBannerText; }
            private set { SetProperty(ref updateBannerText, value); }
        }

        public string UpdateActionText
        {
            get { return updateActionText; }
            private set { SetProperty(ref updateActionText, value); }
        }

        public bool IsUpdating
        {
            get { return isUpdating; }
            private set
            {
                if (SetProperty(ref isUpdating, value))
                {
                    InstallUpdateCommand.RaiseCanExecuteChanged();
                    DismissUpdateBannerCommand.RaiseCanExecuteChanged();
                }
            }
        }

        public bool TakePendingAdapterNotice(out string heading, out string message)
        {
            heading = pendingAdapterNoticeHeading;
            message = pendingAdapterNoticeMessage;
            pendingAdapterNoticeHeading = null;
            pendingAdapterNoticeMessage = null;
            return !string.IsNullOrEmpty(message);
        }

        public void StartLaunchUpdateCheck(
            ISettingsAppService settingsSvc,
            IUpdateService updateSvc,
            Action<Action> uiInvoke = null,
            Action shutdownApp = null)
        {
            if (launchUpdateCheckStarted) return;
            launchUpdateCheckStarted = true;
            if (settingsSvc == null || !settingsSvc.LaunchUpdateCheckEnabled || updateSvc == null)
                return;
            activeUpdateSvc = updateSvc;
            activeUiInvoke = uiInvoke;
            activeShutdownApp = shutdownApp;
            InstallUpdateCommand.RaiseCanExecuteChanged();

            Action work = delegate
            {
                UpdateCheckResult info;
                try { info = updateSvc.Check(); }
                catch { return; }
                if (info == null || !info.IsNewer) return;

                Action apply = delegate
                {
                    if (updateBannerDismissed) return;
                    UpdateBannerText = "Version " + VersionText.ForDisplay(info.RemoteVersion) + " is available.";
                    UpdateActionText = "Update now";
                    UpdateBannerVisible = true;
                    InstallUpdateCommand.RaiseCanExecuteChanged();
                };
                if (uiInvoke != null) uiInvoke(apply);
                else apply();
            };

            if (uiInvoke != null)
            {
                Thread t = new Thread(new ThreadStart(work));
                t.IsBackground = true;
                t.Start();
            }
            else
            {
                work();
            }
        }

        void ExecuteInstallUpdate()
        {
            if (isUpdating || activeUpdateSvc == null) return;
            IsUpdating = true;
            UpdateActionText = "Updating...";
            UpdateBannerText = "Downloading update; IPbind will restart.";
            Action work = delegate
            {
                try
                {
                    activeUpdateSvc.DownloadAndRestart();
                    Action done = delegate
                    {
                        if (activeShutdownApp != null) activeShutdownApp();
                    };
                    if (activeUiInvoke != null) activeUiInvoke(done);
                    else done();
                }
                catch (Exception ex)
                {
                    string err = activeUpdateSvc.DescribeError(ex);
                    Action fail = delegate
                    {
                        UpdateBannerText = err;
                        UpdateActionText = "Update now";
                        IsUpdating = false;
                    };
                    if (activeUiInvoke != null) activeUiInvoke(fail);
                    else fail();
                }
            };
            if (activeUiInvoke != null)
            {
                Thread t = new Thread(new ThreadStart(work));
                t.IsBackground = true;
                t.Start();
            }
            else
            {
                work();
            }
        }

        void ExecuteDismissUpdateBanner()
        {
            updateBannerDismissed = true;
            UpdateBannerVisible = false;
        }

        public void Initialize()
        {
            initializing = true;
            try
            {
                keepDhcp = net.LoadKeepDhcpPref();
                OnPropertyChanged("KeepDhcp");

                bool defaultsUpgraded;
                ipListText = net.LoadIpList(out defaultsUpgraded);
                OnPropertyChanged("IpListText");

                string summary;
                IList<AdapterItem> list = net.ListAdapters(showAllAdapters, out summary);
                Adapters.Clear();
                foreach (AdapterItem a in list) Adapters.Add(a);

                string remembered = net.GetRememberedAdapterRaw();
                ResolveRememberedAdapter(list, remembered);

                AppendLog(summary, "INFO");
                AppendLog(BuildInfo.AppName + " v" + BuildInfo.DisplayVersion +
                    " started. Select an interface, edit the list if needed, then Apply or revert.", "INFO");
                if (defaultsUpgraded)
                    AppendLog("Default address list updated to the latest defaults.", "INFO");

                RefreshGatewaySummary();
                RefreshBannerAndCoexist();
            }
            finally
            {
                initializing = false;
                RaiseAllCanExecute();
            }
        }

        public void RefreshGatewaySummary()
        {
            GatewaySummary gw = net.LoadGatewaySummary();
            GatewayEnabled = gw != null && gw.Enabled;
            GatewaySummaryText = (gw != null && gw.Enabled) ? (gw.DisplayText ?? "") : "";
        }

        public void RefreshBannerAndCoexist()
        {
            string alias = SelectedAdapter != null ? SelectedAdapter.Name : null;
            BannerState st = net.GetBannerState(alias);
            BannerKind = st.Kind;
            BannerTitle = st.Title;
            BannerSubtitle = st.Subtitle;
            KeepDhcpSupported = net.IsKeepDhcpSupported(alias);
        }

        public void AppendSeparator()
        {
            ConsoleEntries.Add(new LogEntry { IsSeparator = true });
        }

        public void AppendLog(string message, string level)
        {
            ConsoleEntries.Add(new LogEntry
            {
                Timestamp = clock(),
                Level = string.IsNullOrEmpty(level) ? "INFO" : level,
                Message = message ?? ""
            });
        }

        void ExecuteShowCurrent()
        {
            if (SelectedAdapter == null) return;
            if (ConsoleEntries.Count > 0) AppendSeparator();
            net.ShowCurrentConfig(SelectedAdapter.Name, AppendLog);
            RefreshBannerAndCoexist();
            SetStatus("Showing current IPv4 configuration", "INFO");
        }

        void ExecuteRefreshAdapters()
        {
            string prev = SelectedAdapter != null ? SelectedAdapter.Name : null;
            string summary;
            IList<AdapterItem> list = net.ListAdapters(showAllAdapters, out summary);
            initializing = true;
            try
            {
                Adapters.Clear();
                foreach (AdapterItem a in list) Adapters.Add(a);
                AdapterItem match = FindByName(list, prev) ?? (list.Count > 0 ? list[0] : null);
                selectedAdapter = match;
                OnPropertyChanged("SelectedAdapter");
            }
            finally { initializing = false; }
            AppendLog(summary, "INFO");
            RefreshBannerAndCoexist();
            RaiseAllCanExecute();
        }

        void ExecuteSaveList()
        {
            int invalid;
            int count = net.SaveIpList(IpListText, out invalid);
            if (ConsoleEntries.Count > 0) AppendSeparator();
            AppendLog("Saved " + count + " address(es) to disk." +
                (invalid > 0 ? " (" + invalid + " invalid line(s) kept as-is.)" : ""), "OK");
            SetStatus(invalid == 0
                ? ("OK - Saved " + count + " address(es)")
                : ("Saved with " + invalid + " invalid line(s)"), invalid == 0 ? "OK" : "WARN");
        }

        void ExecuteRestoreDefaults()
        {
            IpListText = net.RestoreDefaultIpList();
            AppendLog("Restored default address list.", "INFO");
            SetStatus("OK - Default addresses restored", "OK");
        }

        void ExecuteApply()
        {
            if (SelectedAdapter == null) return;
            IsBusy = true;
            SetStatus("Applying static IPs...", "INFO");
            try
            {
                if (ConsoleEntries.Count > 0) AppendSeparator();
                bool ok = net.ApplyStaticIps(SelectedAdapter.Name, IpListText, KeepDhcp && KeepDhcpSupported, AppendLog);
                RefreshBannerAndCoexist();
                SetStatus(ok ? "OK - Static IPs applied" : "Failed to apply static IPs", ok ? "OK" : "ERR");
            }
            finally { IsBusy = false; }
        }

        void ExecuteReturnToDhcp()
        {
            if (SelectedAdapter == null) return;
            IsBusy = true;
            SetStatus("Returning to DHCP...", "INFO");
            try
            {
                if (ConsoleEntries.Count > 0) AppendSeparator();
                bool ok = net.ReturnToDhcp(SelectedAdapter.Name, AppendLog);
                RefreshBannerAndCoexist();
                SetStatus(ok ? "OK - Returned to DHCP" : "Failed to return to DHCP", ok ? "OK" : "ERR");
            }
            finally { IsBusy = false; }
        }

        void ExecuteClearConsole()
        {
            ConsoleEntries.Clear();
            SetStatus("Ready.", "INFO");
        }

        void ExecuteOpenHelp()
        {
            if (HelpRequested != null) HelpRequested();
        }

        void ExecuteOpenCidrHelp()
        {
            Action h = CidrHelpRequested;
            if (h != null) h();
            else AppendLog("CIDR notation help topic will open here (Help window coming in next stage).", "INFO");
        }

        void ExecuteOpenGatewaySettings()
        {
            Action h = GatewaySettingsRequested;
            if (h != null) h();
            else AppendLog("Gateway settings tab will open here (Settings window coming in next stage).", "INFO");
        }

        void ExecuteOpenAbout()
        {
            Action h = AboutRequested;
            if (h != null) h();
            else AppendLog("About window coming in next stage.", "INFO");
        }

        void ExecuteOpenSettings()
        {
            Action h = SettingsRequested;
            if (h != null) h();
            else AppendLog("Settings window coming in next stage.", "INFO");
        }

        void RaiseAllCanExecute()
        {
            ShowCurrentCommand.RaiseCanExecuteChanged();
            RefreshAdaptersCommand.RaiseCanExecuteChanged();
            SaveListCommand.RaiseCanExecuteChanged();
            RestoreDefaultsCommand.RaiseCanExecuteChanged();
            ApplyCommand.RaiseCanExecuteChanged();
            ReturnToDhcpCommand.RaiseCanExecuteChanged();
        }

        void ResolveRememberedAdapter(IList<AdapterItem> list, string raw)
        {
            pendingAdapterNoticeHeading = null;
            pendingAdapterNoticeMessage = null;

            string savedName, savedMac, savedDesc;
            AdapterMemory.Parse(raw, out savedName, out savedMac, out savedDesc);

            List<Adapter> visible = ToEngineAdapters(list);
            List<Adapter> hidden = null;
            if (!showAllAdapters && !string.IsNullOrEmpty(savedName))
            {
                string ignored;
                IList<AdapterItem> all = net.ListAdapters(true, out ignored);
                hidden = new List<Adapter>();
                foreach (AdapterItem candidate in all)
                {
                    if (FindByName(list, candidate.Name) == null)
                        hidden.Add(ToEngineAdapter(candidate));
                }
            }

            string reason;
            int idx = AdapterMemory.Resolve(savedName, savedMac, visible, hidden, out reason);
            if (idx >= 0 && idx < list.Count)
            {
                AdapterItem chosen = list[idx];
                selectedAdapter = chosen;
                OnPropertyChanged("SelectedAdapter");
                if (reason == "name" || reason == "mac")
                {
                    AppendLog(
                        "Interface set to '" + chosen.Name + "' (remembered"
                        + (reason == "mac" ? ", matched by MAC" : "") + ").",
                        "INFO");
                    if (reason == "mac"
                        || AdapterMemory.SanitizeDesc(savedDesc) != AdapterMemory.SanitizeDesc(chosen.Description)
                        || (AdapterMemory.NormalizeMac(savedMac) == null && AdapterMemory.NormalizeMac(chosen.Mac) != null))
                    {
                        net.SaveRememberedAdapter(chosen);
                    }
                }
                return;
            }

            selectedAdapter = null;
            OnPropertyChanged("SelectedAdapter");

            if (!string.IsNullOrEmpty(savedName))
            {
                string warn;
                if (reason == "duplicate")
                    warn = AdapterMemory.DuplicateMacMessage(savedName, savedDesc, savedMac);
                else if (reason == "hidden")
                    warn = AdapterMemory.HiddenMessage(savedName, savedDesc, savedMac);
                else if (reason == "conflict")
                {
                    Adapter now = null;
                    foreach (Adapter a in visible)
                        if (a.Name == savedName) { now = a; break; }
                    warn = AdapterMemory.ConflictMessage(
                        savedName, savedDesc, savedMac,
                        now != null ? now.Description : null,
                        now != null ? now.Mac : null);
                }
                else
                {
                    warn = AdapterMemory.MissingMessage(savedName, savedDesc, savedMac);
                }
                AppendLog(warn, "WARN");
                pendingAdapterNoticeHeading = AdapterMemory.Heading(reason);
                pendingAdapterNoticeMessage = warn;
            }
        }

        static List<Adapter> ToEngineAdapters(IList<AdapterItem> list)
        {
            List<Adapter> res = new List<Adapter>();
            if (list == null) return res;
            foreach (AdapterItem a in list) res.Add(ToEngineAdapter(a));
            return res;
        }

        static Adapter ToEngineAdapter(AdapterItem a)
        {
            return new Adapter
            {
                Name = a != null ? (a.Name ?? "") : "",
                Description = a != null ? (a.Description ?? "") : "",
                Status = a != null ? (a.Status ?? "") : "",
                Mac = a != null ? a.Mac : null
            };
        }

        static AdapterItem FindByName(IList<AdapterItem> list, string name)
        {
            if (string.IsNullOrEmpty(name) || list == null) return null;
            foreach (AdapterItem a in list)
            {
                if (string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase))
                    return a;
            }
            return null;
        }
    }
}
