using System;
using System.Collections.ObjectModel;
using IPbind.Wpf.Infrastructure;
using IPbind.Wpf.Services;

namespace IPbind.Wpf.ViewModels
{
    public enum SettingsTab
    {
        General = 0,
        Gateway = 1,
        Storage = 2
    }

    public sealed class SettingsViewModel : ViewModelBase
    {
        readonly ISettingsAppService svc;

        int selectedTabIndex;
        bool anyDismissedPopups;
        string resetPopupsStatus = "";

        bool gatewayEnabled;
        string selectedGatewayIp = "";
        string gatewayAddress = "";
        string dns1 = "";
        string dns2 = "";
        string gatewayStatus = "";

        string storageLocation = "";
        bool canImportInstalled;
        string storageStatus = "";

        public SettingsViewModel(ISettingsAppService service, SettingsTab initialTab = SettingsTab.General)
        {
            if (service == null) throw new ArgumentNullException("service");
            svc = service;

            AvailableIps = new ObservableCollection<string>();
            ResetPopupsCommand = new RelayCommand(ExecuteResetPopups, () => AnyDismissedPopups);
            SaveGatewayCommand = new RelayCommand(ExecuteSaveGateway);
            OpenStorageFolderCommand = new RelayCommand(ExecuteOpenStorageFolder);
            ResetStorageCommand = new RelayCommand(ExecuteResetStorage, () => IsPortable);
            ImportInstalledCommand = new RelayCommand(ExecuteImportInstalled, () => CanImportInstalled);

            Load();
            SelectedTabIndex = (initialTab == SettingsTab.Storage && !IsPortable) ? 0 : (int)initialTab;
        }

        public event Action SettingsSaved;

        public int SelectedTabIndex
        {
            get { return selectedTabIndex; }
            set { SetProperty(ref selectedTabIndex, value); }
        }

        // Theme applies and saves immediately; it does not wait for the Gateway Save button.
        string themeStatus = "";
        public static readonly string[] ThemeChoices = new string[] { "Dark", "Light", "Auto (match Windows)" };

        public ThemeMode SelectedTheme
        {
            get
            {
                IThemeSettingsService ts = svc as IThemeSettingsService;
                return ts != null ? ts.ThemeMode : ThemeMode.Dark;
            }
        }

        public int ThemeIndex
        {
            get { return (int)SelectedTheme; }
            set
            {
                if (value < 0 || value > (int)ThemeMode.Auto) return;
                try
                {
                    ThemeMode mode = (ThemeMode)value;
                    if (ThemeController.Current != null)
                        ThemeController.Current.SetMode(mode);
                    else
                    {
                        IThemeSettingsService ts = svc as IThemeSettingsService;
                        if (ts != null) ts.ThemeMode = mode;
                    }
                    themeStatus = "";
                }
                catch (System.Exception ex)
                {
                    themeStatus = "Could not save the theme: " + ex.Message;
                }
                OnPropertyChanged("ThemeIndex");
                OnPropertyChanged("SelectedTheme");
                OnPropertyChanged("ThemeStatus");
            }
        }

        public string ThemeStatus { get { return themeStatus; } }

        void ReloadTheme()
        {
            if (ThemeController.Current != null) ThemeController.Current.Reload();
            OnPropertyChanged("ThemeIndex");
            OnPropertyChanged("SelectedTheme");
        }

        // General tab
        public bool AnyDismissedPopups
        {
            get { return anyDismissedPopups; }
            private set
            {
                if (SetProperty(ref anyDismissedPopups, value))
                    ResetPopupsCommand.RaiseCanExecuteChanged();
            }
        }

        public string ResetPopupsStatus
        {
            get { return resetPopupsStatus; }
            private set { SetProperty(ref resetPopupsStatus, value); }
        }

        // Gateway tab
        public ObservableCollection<string> AvailableIps { get; private set; }

        public bool GatewayEnabled
        {
            get { return gatewayEnabled; }
            set { SetProperty(ref gatewayEnabled, value); }
        }

        public string SelectedGatewayIp
        {
            get { return selectedGatewayIp; }
            set { SetProperty(ref selectedGatewayIp, value); }
        }

        public string GatewayAddress
        {
            get { return gatewayAddress; }
            set { SetProperty(ref gatewayAddress, value); }
        }

        public string Dns1
        {
            get { return dns1; }
            set { SetProperty(ref dns1, value); }
        }

        public string Dns2
        {
            get { return dns2; }
            set { SetProperty(ref dns2, value); }
        }

        public string GatewayStatus
        {
            get { return gatewayStatus; }
            private set { SetProperty(ref gatewayStatus, value); }
        }

        // Storage tab (portable copy only)
        public bool IsPortable { get { return svc.IsPortable; } }

        public string StorageLocation
        {
            get { return storageLocation; }
            private set { SetProperty(ref storageLocation, value); }
        }

        public bool CanImportInstalled
        {
            get { return canImportInstalled; }
            private set
            {
                if (SetProperty(ref canImportInstalled, value))
                    ImportInstalledCommand.RaiseCanExecuteChanged();
            }
        }

        public string StorageStatus
        {
            get { return storageStatus; }
            private set { SetProperty(ref storageStatus, value); }
        }

        public RelayCommand ResetPopupsCommand { get; private set; }
        public RelayCommand SaveGatewayCommand { get; private set; }
        public RelayCommand OpenStorageFolderCommand { get; private set; }
        public RelayCommand ResetStorageCommand { get; private set; }
        public RelayCommand ImportInstalledCommand { get; private set; }

        public void Load()
        {
            AnyDismissedPopups = svc.AnyDismissedPopups();
            ResetPopupsStatus = AnyDismissedPopups
                ? "One or more warning popups are currently hidden."
                : "All warning popups are already enabled.";

            AvailableIps.Clear();
            foreach (string ip in svc.GetAvailableBindIps()) AvailableIps.Add(ip);

            GatewayConfig gw = svc.LoadGatewayConfig();
            GatewayEnabled = gw.Enabled;
            SelectedGatewayIp = !string.IsNullOrEmpty(gw.SelectedIp)
                ? gw.SelectedIp
                : (AvailableIps.Count > 0 ? AvailableIps[0] : "");
            GatewayAddress = gw.GatewayIp ?? "";
            Dns1 = gw.Dns1 ?? "";
            Dns2 = gw.Dns2 ?? "";

            StorageLocation = svc.StorageLocation ?? "";
            CanImportInstalled = svc.CanImportInstalled();
        }

        void ExecuteResetPopups()
        {
            int cleared = svc.ResetDismissedPopups();
            AnyDismissedPopups = svc.AnyDismissedPopups();
            ResetPopupsStatus = cleared > 0
                ? "Dismissed warning popups were reset (" + cleared + " cleared). They will show again."
                : "No dismissed warning popups to reset.";
        }

        void ExecuteSaveGateway()
        {
            svc.SaveGatewayConfig(new GatewayConfig
            {
                Enabled = GatewayEnabled,
                SelectedIp = SelectedGatewayIp,
                GatewayIp = GatewayAddress,
                Dns1 = Dns1,
                Dns2 = Dns2
            });
            GatewayStatus = GatewayEnabled
                ? "Gateway settings saved. They will be applied on your next Apply Static IPs."
                : "Gateway support turned off and saved.";
            Action h = SettingsSaved;
            if (h != null) h();
        }

        void ExecuteOpenStorageFolder()
        {
            svc.OpenStorageFolder();
        }

        void ExecuteResetStorage()
        {
            StorageResetOutcome res = svc.ResetPortableSettings();
            StorageStatus = res.Message ?? "";
            if (res.Success) ReloadTheme();
            CanImportInstalled = svc.CanImportInstalled();
            AnyDismissedPopups = svc.AnyDismissedPopups();
            Action h = SettingsSaved;
            if (h != null) h();
        }

        void ExecuteImportInstalled()
        {
            int n = svc.ImportInstalledSettings();
            if (n > 0) ReloadTheme();
            CanImportInstalled = svc.CanImportInstalled();
            StorageStatus = n > 0
                ? "Imported " + n + " settings file(s) from the installed copy."
                : "No installed settings files were imported.";
            Load();
            Action h = SettingsSaved;
            if (h != null) h();
        }
    }
}
