using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using IPbind.Wpf.Infrastructure;
using IPbind.Wpf.Services;
using IPbind.Wpf.ViewModels;
using IPbind.Wpf.Views.Dialogs;

namespace IPbind.Wpf.Views
{
    public sealed class MainWindow : Window
    {
        readonly MainWindowViewModel vm;
        readonly ISettingsAppService settingsSvc;
        readonly AppTheme theme;

        public MainWindow(MainWindowViewModel viewModel, ISettingsAppService settingsService, AppTheme theme)
        {
            if (viewModel == null) throw new ArgumentNullException("viewModel");
            vm = viewModel;
            settingsSvc = settingsService ?? new RealSettingsAppService();
            this.theme = theme;

            Title = viewModel.WindowTitle;
            Width = 1120;
            Height = 720;
            MinWidth = 860;
            MinHeight = 580;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;

            ThemeManager.ApplyTheme(Resources, theme);
            SetResourceReference(BackgroundProperty, "BgBrush");

            TryLoadEmbeddedIcon();

            vm.SettingsRequested += delegate { OpenSettings(SettingsTab.General); };
            vm.GatewaySettingsRequested += delegate { OpenSettings(SettingsTab.Gateway); };
            vm.AboutRequested += OpenAbout;
            vm.CidrHelpRequested += delegate { OpenHelp(HelpTopicRegistry.CidrTopicId); };

            Content = new MainWindowView(viewModel);
            SourceInitialized += delegate { ThemeManager.ApplyDarkTitleBar(this); };
        }

        void OpenSettings(SettingsTab tab)
        {
            SettingsViewModel svm = new SettingsViewModel(settingsSvc, tab);
            svm.SettingsSaved += delegate { vm.RefreshGatewaySummary(); };
            SettingsWindow win = new SettingsWindow(svm, theme) { Owner = this };
            win.ShowDialog();
            vm.RefreshGatewaySummary();
        }

        void OpenAbout()
        {
            AboutViewModel avm = new AboutViewModel(
                settingsSvc,
                delegate
                {
                    PrivacyConsentWindow pw = new PrivacyConsentWindow(settingsSvc.GetFullPrivacyDocument(), theme) { Owner = this };
                    return pw.ShowDialog() == true;
                });
            AboutWindow win = new AboutWindow(avm, theme) { Owner = this };
            win.ShowDialog();
        }

        void OpenHelp(string topicId)
        {
            HelpViewModel hvm = new HelpViewModel(
                topicId,
                delegate(string suggestedName)
                {
                    SaveFileDialog dlg = new SaveFileDialog
                    {
                        Title = "Export Help Topic to PDF",
                        Filter = "PDF Document (*.pdf)|*.pdf",
                        DefaultExt = ".pdf",
                        FileName = suggestedName
                    };
                    return dlg.ShowDialog(this) == true ? dlg.FileName : null;
                });
            HelpWindow win = new HelpWindow(hvm, theme) { Owner = this };
            win.ShowDialog();
        }

        void TryLoadEmbeddedIcon()
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream s = asm.GetManifestResourceStream("IPbind.app.ico"))
                {
                    if (s == null) return;
                    BitmapFrame frame = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                    Icon = frame;
                }
            }
            catch { }
        }
    }
}
