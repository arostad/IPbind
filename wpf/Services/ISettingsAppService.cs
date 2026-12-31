using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;

namespace IPbind.Wpf.Services
{
    public sealed class GatewayConfig
    {
        public bool Enabled { get; set; }
        public string SelectedIp { get; set; }
        public string GatewayIp { get; set; }
        public string Dns1 { get; set; }
        public string Dns2 { get; set; }
    }

    public sealed class StorageResetOutcome
    {
        public bool Success { get; set; }
        public string Message { get; set; }
    }

    public interface IThemeSettingsService
    {
        IPbind.Wpf.Infrastructure.ThemeMode ThemeMode { get; set; }
    }

    public interface ISettingsAppService
    {
        bool AnyDismissedPopups();
        int ResetDismissedPopups();

        GatewayConfig LoadGatewayConfig();
        void SaveGatewayConfig(GatewayConfig config);
        IList<string> GetAvailableBindIps();

        bool IsPortable { get; }
        string StorageLocation { get; }
        bool CanImportInstalled();
        int ImportInstalledSettings();
        StorageResetOutcome ResetPortableSettings();
        void OpenStorageFolder();

        bool LaunchUpdateCheckEnabled { get; set; }
        bool IsAdapterMissingNoticeDismissed();
        void DismissAdapterMissingNotice();
        string GetAboutPrivacyText();
        string GetFullPrivacyDocument();
    }

    public sealed class FakeSettingsAppService : ISettingsAppService, IThemeSettingsService
    {
        bool anyDismissed = true;
        GatewayConfig gw = new GatewayConfig
        {
            Enabled = true,
            SelectedIp = "192.168.1.98/24",
            GatewayIp = "192.168.1.1",
            Dns1 = "1.1.1.1",
            Dns2 = "8.8.8.8"
        };
        bool canImport = true;
        bool launchCheck = true;
        IPbind.Wpf.Infrastructure.ThemeMode fakeTheme = IPbind.Wpf.Infrastructure.ThemeMode.Dark;
        public IPbind.Wpf.Infrastructure.ThemeMode ThemeMode
        {
            get { return fakeTheme; }
            set { fakeTheme = value; }
        }
        bool adapterMissingDismissed;

        public bool IsPortable { get; set; }
        public string StorageLocation { get; set; }
        public bool OpenedFolder { get; private set; }
        public bool IsAdapterMissingNoticeDismissed() { return adapterMissingDismissed; }
        public void DismissAdapterMissingNotice() { adapterMissingDismissed = true; }

        public FakeSettingsAppService(bool portable = true)
        {
            IsPortable = portable;
            StorageLocation = portable ? @"D:\Tools\IPbind\IPbind-Portable.settings.ini" : @"C:\Users\admin\AppData\Roaming\IPbind Beta";
        }

        public bool AnyDismissedPopups() { return anyDismissed; }
        public int ResetDismissedPopups()
        {
            if (!anyDismissed) return 0;
            anyDismissed = false;
            return 2;
        }

        public GatewayConfig LoadGatewayConfig()
        {
            return new GatewayConfig
            {
                Enabled = gw.Enabled,
                SelectedIp = gw.SelectedIp,
                GatewayIp = gw.GatewayIp,
                Dns1 = gw.Dns1,
                Dns2 = gw.Dns2
            };
        }

        public void SaveGatewayConfig(GatewayConfig config)
        {
            gw = config ?? new GatewayConfig();
        }

        public IList<string> GetAvailableBindIps()
        {
            return new List<string>(FakeNetworkService.DefaultIps);
        }

        public bool CanImportInstalled() { return IsPortable && canImport; }

        public int ImportInstalledSettings()
        {
            if (!CanImportInstalled()) return 0;
            canImport = false;
            return 4;
        }

        public StorageResetOutcome ResetPortableSettings()
        {
            if (!IsPortable)
                return new StorageResetOutcome { Success = false, Message = "Settings were not reset. This reset is only for the portable copy of IPbind." };
            return new StorageResetOutcome { Success = true, Message = "Portable settings were reset." };
        }

        public void OpenStorageFolder() { OpenedFolder = true; }

        public bool LaunchUpdateCheckEnabled
        {
            get { return launchCheck; }
            set { launchCheck = value; }
        }

        public string GetAboutPrivacyText()
        {
            return AboutForm.PrivacyText(true);
        }

        public string GetFullPrivacyDocument()
        {
            return "IPbind Beta Privacy Disclosure\r\n\r\nLocal network configuration is the app's purpose. Update checks are the only intentional outbound internet traffic.";
        }
    }

    public sealed class RealSettingsAppService : ISettingsAppService, IThemeSettingsService
    {
        readonly string appDir;
        readonly string gatewayFile;
        readonly string storeFile;
        readonly string updateCheckFile;
        readonly string[] dismissedFiles;

        public RealSettingsAppService()
            : this(SettingsStore.AppDataDir)
        {
        }

        public RealSettingsAppService(string appDataDirectory)
        {
            if (string.IsNullOrEmpty(appDataDirectory))
                throw new ArgumentNullException("appDataDirectory");
            appDir = appDataDirectory;
            gatewayFile = Path.Combine(appDir, "gateway.txt");
            storeFile = Path.Combine(appDir, "ip-list.txt");
            updateCheckFile = Path.Combine(appDir, "update-check.txt");
            dismissedFiles = DismissedPopups.FilesIn(appDir);
        }

        public static ProcessStartInfo BuildOpenFolderStartInfo(string dir)
        {
            return new ProcessStartInfo("explorer.exe", "\"" + dir + "\"")
            {
                UseShellExecute = true
            };
        }

        public bool AnyDismissedPopups() { return DismissedPopups.AnyDismissed(dismissedFiles); }
        public int ResetDismissedPopups() { return DismissedPopups.Reset(dismissedFiles); }

        public GatewayConfig LoadGatewayConfig()
        {
            GatewayConfig cfg = new GatewayConfig();
            try
            {
                if (SettingsStore.Exists(gatewayFile))
                {
                    foreach (string raw in SettingsStore.ReadAllLines(gatewayFile))
                    {
                        int eq = raw.IndexOf('=');
                        if (eq <= 0) continue;
                        string k = raw.Substring(0, eq).Trim().ToLowerInvariant();
                        string v = raw.Substring(eq + 1).Trim();
                        if (k == "enabled") cfg.Enabled = (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase));
                        else if (k == "ip") cfg.SelectedIp = v;
                        else if (k == "gateway") cfg.GatewayIp = v;
                        else if (k == "dns1") cfg.Dns1 = v;
                        else if (k == "dns2") cfg.Dns2 = v;
                    }
                }
            }
            catch { }
            return cfg;
        }

        public void SaveGatewayConfig(GatewayConfig config)
        {
            if (config == null) return;
            SettingsStore.EnsureDirectory(appDir);
            string[] lines = new string[]
            {
                "enabled=" + (config.Enabled ? "1" : "0"),
                "ip=" + (config.SelectedIp ?? "").Trim(),
                "gateway=" + (config.GatewayIp ?? "").Trim(),
                "dns1=" + (config.Dns1 ?? "").Trim(),
                "dns2=" + (config.Dns2 ?? "").Trim()
            };
            SettingsStore.WriteAllLines(gatewayFile, lines);
        }

        public IList<string> GetAvailableBindIps()
        {
            List<string> list = new List<string>();
            try
            {
                if (SettingsStore.Exists(storeFile))
                {
                    foreach (string raw in SettingsStore.ReadAllLines(storeFile))
                    {
                        string t = raw.Trim();
                        if (t.Length > 0 && !t.StartsWith("#")) list.Add(t);
                    }
                }
            }
            catch { }
            if (list.Count == 0) list.AddRange(FakeNetworkService.DefaultIps);
            return list;
        }

        public bool IsPortable { get { return SettingsStore.IsPortable; } }
        public string StorageLocation { get { return SettingsStore.StorageLocation; } }
        public bool CanImportInstalled() { return SettingsStore.CanImport(); }
        public int ImportInstalledSettings() { return SettingsStore.ImportInstalled(); }

        public StorageResetOutcome ResetPortableSettings()
        {
            SettingsStore.ResetResult r = SettingsStore.ResetPortableSettings();
            return new StorageResetOutcome { Success = r.Success, Message = r.Message };
        }

        public void OpenStorageFolder()
        {
            try
            {
                string loc = SettingsStore.StorageLocation;
                string dir = File.Exists(loc) ? Path.GetDirectoryName(loc) : loc;
                if (string.IsNullOrEmpty(dir)) return;
                if (!Directory.Exists(dir)) dir = Path.GetDirectoryName(dir);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                    Process.Start(BuildOpenFolderStartInfo(dir));
            }
            catch { }
        }

        public IPbind.Wpf.Infrastructure.ThemeMode ThemeMode
        {
            get { return IPbind.Wpf.Infrastructure.ThemeSettings.Read(Path.Combine(appDir, IPbind.Wpf.Infrastructure.ThemeSettings.FileName)); }
            set { IPbind.Wpf.Infrastructure.ThemeSettings.Write(appDir, value); }
        }

        public bool LaunchUpdateCheckEnabled
        {
            get
            {
                return UpdateChecker.LaunchCheckEnabled(updateCheckFile);
            }
            set
            {
                try
                {
                    SettingsStore.EnsureDirectory(appDir);
                    SettingsStore.WriteAllText(updateCheckFile, value ? "auto" : "manual");
                }
                catch { }
            }
        }

        public bool IsAdapterMissingNoticeDismissed()
        {
            try { return SettingsStore.Exists(Path.Combine(appDir, "adapter-popup-off.txt")); }
            catch { return false; }
        }

        public void DismissAdapterMissingNotice()
        {
            try
            {
                SettingsStore.EnsureDirectory(appDir);
                SettingsStore.WriteAllText(
                    Path.Combine(appDir, "adapter-popup-off.txt"),
                    "Adapter-missing popup dismissed in v" + BuildInfo.DisplayVersion + "\r\n");
            }
            catch { }
        }

        public string GetAboutPrivacyText()
        {
            return AboutForm.PrivacyText(BuildInfo.IsBeta);
        }

        public string GetFullPrivacyDocument()
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream s = asm.GetManifestResourceStream("IPbind.privacy.txt"))
                {
                    if (s != null)
                        using (StreamReader sr = new StreamReader(s)) return sr.ReadToEnd();
                }
            }
            catch { }
            return GetAboutPrivacyText();
        }
    }
}
