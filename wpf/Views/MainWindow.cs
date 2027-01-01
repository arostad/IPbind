using System;
using System.Collections.Generic;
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
        public const double DefaultHeightForTest = 782;
        readonly ISettingsAppService settingsSvc;
        readonly IUpdateService updateSvc;
        AppTheme activeTheme { get { return ThemeManager.GetWindowTheme(this); } }
        readonly bool enableLiveStartupHooks;
        bool startupNoticesShown;

        public MainWindow(
            MainWindowViewModel viewModel,
            ISettingsAppService settingsService,
            AppTheme theme,
            IUpdateService updateService = null,
            bool enableLiveStartupHooks = true)
        {
            if (viewModel == null) throw new ArgumentNullException("viewModel");
            vm = viewModel;
            settingsSvc = settingsService ?? new RealSettingsAppService();
            updateSvc = updateService ?? new RealUpdateService();
            ThemeManager.FallbackTheme = theme;
            this.enableLiveStartupHooks = enableLiveStartupHooks;

            Title = viewModel.WindowTitle;
            Width = 1120;
            Height = 782;
            MinWidth = 860;
            MinHeight = 580;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;

            ThemeManager.ApplyTheme(Resources, theme);
            ThemeManager.AttachWindow(this, theme);
            SetResourceReference(BackgroundProperty, "BgBrush");

            ThemeManager.ApplyEmbeddedIcon(this);

            vm.SettingsRequested += delegate { Dispatcher.BeginInvoke(new Action(delegate { OpenSettings(SettingsTab.General); }), System.Windows.Threading.DispatcherPriority.Background); };
            vm.GatewaySettingsRequested += delegate { Dispatcher.BeginInvoke(new Action(delegate { OpenSettings(SettingsTab.Gateway); }), System.Windows.Threading.DispatcherPriority.Background); };
            vm.AboutRequested += delegate { Dispatcher.BeginInvoke(new Action(OpenAbout), System.Windows.Threading.DispatcherPriority.Background); };
            vm.CidrHelpRequested += delegate { Dispatcher.BeginInvoke(new Action(delegate { OpenHelp(HelpTopicRegistry.CidrTopicId); }), System.Windows.Threading.DispatcherPriority.Background); };
            vm.HelpRequested += delegate { Dispatcher.BeginInvoke(new Action(delegate { OpenHelp(HelpTopicRegistry.WhatTopicId); }), System.Windows.Threading.DispatcherPriority.Background); };

            Content = new MainWindowView(viewModel);
            SourceInitialized += delegate { ThemeManager.ApplyTitleBarTheme(this, ThemeManager.GetWindowTheme(this)); };
            Loaded += OnLoaded;
            ContentRendered += OnContentRendered;
        }

        void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (!enableLiveStartupHooks) return;
            vm.StartLaunchUpdateCheck(
                settingsSvc,
                updateSvc,
                delegate(Action a) { Dispatcher.BeginInvoke(a); },
                ShutdownForUpdate);
        }

        void OnContentRendered(object sender, EventArgs e)
        {
            if (!enableLiveStartupHooks || startupNoticesShown) return;
            startupNoticesShown = true;
            ShowStartupNotices();
        }

        void ShowStartupNotices()
        {
            string exeDir = null;
            try { exeDir = Path.GetDirectoryName(Path.GetFullPath(System.Windows.Forms.Application.ExecutablePath)); }
            catch { }
            List<StartupNoticeItem> items = StartupNoticeCoordinator.Collect(exeDir, vm, settingsSvc);
            foreach (StartupNoticeItem item in items)
            {
                if (!string.IsNullOrEmpty(item.LogLine))
                    vm.AppendLog(item.LogLine, "WARN");
                NoticeDialogWindow dlg = new NoticeDialogWindow(item.Heading, item.Message, item.ShowDontRemind, activeTheme)
                {
                    Owner = this
                };
                dlg.ShowDialog();
                if (item.ShowDontRemind && dlg.DontRemindAgain && item.OnDismissed != null)
                    item.OnDismissed();
            }
        }

        void ShutdownForUpdate()
        {
            if (Application.Current != null) Application.Current.Shutdown();
            else Close();
        }

        void OpenSettings(SettingsTab tab)
        {
            SettingsViewModel svm = new SettingsViewModel(settingsSvc, tab);
            svm.SettingsSaved += delegate { vm.RefreshGatewaySummary(); };
            SettingsWindow win = new SettingsWindow(svm, activeTheme) { Owner = this };
            win.ShowDialog();
            vm.RefreshGatewaySummary();
        }

        public AboutViewModel CreateAboutViewModel(Func<Window> ownerProvider = null)
        {
            return new AboutViewModel(
                settingsSvc,
                delegate
                {
                    Window owner = ownerProvider != null ? ownerProvider() : this;
                    PrivacyConsentWindow pw = new PrivacyConsentWindow(settingsSvc.GetFullPrivacyDocument(), activeTheme) { Owner = owner ?? (Window)this };
                    return pw.ShowDialog() == true;
                },
                updateCheckAction: null,
                updateService: updateSvc,
                uiInvokeAction: delegate(Action a) { Dispatcher.BeginInvoke(a); },
                shutdownApplication: ShutdownForUpdate);
        }

        void OpenAbout()
        {
            AboutWindow win = null;
            AboutViewModel avm = CreateAboutViewModel(delegate { return win ?? (Window)this; });
            win = new AboutWindow(avm, activeTheme) { Owner = this };
            win.ShowDialog();
        }

        void OpenHelp(string topicId)
        {
            HelpWindow win = null;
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
                    return dlg.ShowDialog(win ?? (Window)this) == true ? dlg.FileName : null;
                });
            win = new HelpWindow(hvm, activeTheme) { Owner = this };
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
