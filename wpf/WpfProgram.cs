using System;
using System.Windows;
using IPbind.Wpf.Infrastructure;
using IPbind.Wpf.Services;
using IPbind.Wpf.ViewModels;
using IPbind.Wpf.Views;

namespace IPbind.Wpf
{
    public static class WpfProgram
    {
        [STAThread]
        public static void Main(string[] args)
        {
            DebugLog.Start();
            try
            {
                bool useFake = false;
                AppTheme theme = ThemeManager.DetectWindowsTheme();
                if (args != null)
                {
                    foreach (string a in args)
                    {
                        if (string.Equals(a, "--fake-net", StringComparison.OrdinalIgnoreCase)) useFake = true;
                        else if (string.Equals(a, "--dark", StringComparison.OrdinalIgnoreCase)) theme = AppTheme.Dark;
                        else if (string.Equals(a, "--light", StringComparison.OrdinalIgnoreCase)) theme = AppTheme.Light;
                    }
                }

                INetworkService net = useFake ? (INetworkService)new FakeNetworkService(true) : new RealNetworkService();
                ISettingsAppService settingsSvc = useFake ? (ISettingsAppService)new FakeSettingsAppService(true) : new RealSettingsAppService();
                MainWindowViewModel vm = new MainWindowViewModel(net);
                vm.Initialize();

                Application app = new Application();
                MainWindow win = new MainWindow(vm, settingsSvc, theme);
                app.Run(win);
            }
            catch (Exception ex)
            {
                DebugLog.Error("Unhandled WPF startup error: " + ex);
                MessageBox.Show(ex.ToString(), BuildInfo.AppName + " error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                DebugLog.Stop();
            }
        }
    }
}
