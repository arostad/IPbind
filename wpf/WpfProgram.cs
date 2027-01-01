using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using IPbind.Wpf.Infrastructure;
using IPbind.Wpf.Services;
using IPbind.Wpf.ViewModels;
using IPbind.Wpf.Views;
using IPbind.Wpf.Views.Dialogs;

namespace IPbind.Wpf
{
    public static class WpfProgram
    {
        [STAThread]
        public static void Main(string[] args)
        {
            // Single-exe csc builds have no App.config, so .NET Framework 4.6.2+ defaults
            // WPF's per-monitor DPI switches to legacy opt-out (true). Enable them here
            // BEFORE any WPF type is loaded or JIT-compiled in RunWpf.
            AppContext.SetSwitch("Switch.System.Windows.DoNotScaleForDpiChanges", false);
            AppContext.SetSwitch("Switch.System.Windows.DoNotUsePresentationDpiCapabilityTier2OrGreater", false);
            RunWpf(args);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void RunWpf(string[] args)
        {
            DebugLog.Start();
            ThemeController themeController = null;
            try
            {
                if (UpdateChecker.TryRunApplyUpdate(args)) return;
                UpdateChecker.BeginHelperCleanup(args);
                InstalledVersionSync.Run();
                if (UpdateChecker.TryStartUninstallerRefresh()) return;
                bool useFake = false;
                bool skipReminder = false;
                if (args != null)
                {
                    foreach (string a in args)
                    {
                        if (string.Equals(a, "--fake-net", StringComparison.OrdinalIgnoreCase)) useFake = true;
                        else if (string.Equals(a, "--skip-reminder", StringComparison.OrdinalIgnoreCase)) skipReminder = true;
                    }
                }

                ISettingsAppService settingsSvc = useFake ? (ISettingsAppService)new FakeSettingsAppService(true) : new RealSettingsAppService();
                ThemeController themes = new ThemeController((IThemeSettingsService)settingsSvc, ThemeManager.ReadWindowsThemeValue, ThemeController.ParseOverride(args));
                ThemeController.Current = themes;
                themeController = themes;
                AppTheme theme = themes.Effective;

                Application app = new Application();
                app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                themes.WatchWindows(app.Dispatcher);

                if (!useFake && !skipReminder)
                {
                    string appDir = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                        BuildInfo.AppName);
                    string remFile = Path.Combine(appDir, "dhcp-reminder-dismissed.txt");
                    if (!SettingsStore.Exists(remFile))
                    {
                        DhcpReminderWindow rem = new DhcpReminderWindow(theme);
                        if (rem.ShowDialog() != true)
                            return;
                        if (rem.DontShowAgain)
                            SettingsStore.WriteAllText(remFile, "1");
                    }
                }

                INetworkService net = useFake ? (INetworkService)new FakeNetworkService(true) : new RealNetworkService();
                MainWindowViewModel vm = new MainWindowViewModel(net);
                vm.Initialize();

                MainWindow win = new MainWindow(vm, settingsSvc, theme, new RealUpdateService(), !useFake);
                app.MainWindow = win;
                app.ShutdownMode = ShutdownMode.OnMainWindowClose;
                app.Run(win);
            }
            catch (Exception ex)
            {
                DebugLog.Error("Unhandled WPF startup error: " + ex);
                try
                {
                    Application current = Application.Current;
                    if (current == null) current = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    new StartupErrorDialogWindow(ex.ToString(), ThemedPromptWindow.ResolveTheme()).ShowDialog();
                }
                catch (Exception dialogError)
                {
                    DebugLog.Error("Could not show the startup error dialog: " + dialogError);
                    // Last resort: the themed dialog failed, so show the error natively rather than nothing.
                    try
                    {
                        MessageBox.Show(ex.ToString(), BuildInfo.AppName + " error", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                    catch (Exception fallbackError)
                    {
                        DebugLog.Error("Could not show the startup error message box: " + fallbackError);
                    }
                }
            }
            finally
            {
                if (themeController != null) themeController.Dispose();
                DebugLog.Stop();
            }
        }
    }
}
