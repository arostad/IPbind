using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using IPbind.Wpf.Infrastructure;
using IPbind.Wpf.ViewModels;

namespace IPbind.Wpf.Views
{
    public sealed class AboutView : UserControl
    {
        readonly AboutViewModel vm;

        public event Action CloseRequested;

        public AboutView(AboutViewModel viewModel)
        {
            if (viewModel == null) throw new ArgumentNullException("viewModel");
            vm = viewModel;
            DataContext = vm;

            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 13;
            SetResourceReference(BackgroundProperty, "BgBrush");
            SetResourceReference(ForegroundProperty, "TextBrush");

            Content = BuildRoot();
        }

        UIElement BuildRoot()
        {
            DockPanel root = new DockPanel { LastChildFill = true };

            // Footer
            Border footer = new Border
            {
                Height = 52,
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(16, 0, 16, 0),
                SnapsToDevicePixels = true
            };
            footer.SetResourceReference(Border.BackgroundProperty, "ChromeBrush");
            footer.SetResourceReference(Border.BorderBrushProperty, "BorderSubtleBrush");

            StackPanel btns = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };

            Button checkBtn = new Button
            {
                Command = vm.CheckForUpdatesCommand,
                Margin = new Thickness(0, 0, 8, 0)
            };
            checkBtn.SetBinding(Button.ContentProperty, new Binding("CheckButtonText"));
            checkBtn.SetResourceReference(StyleProperty, "SecondaryButtonStyle");
            AutomationProperties.SetAutomationId(checkBtn, AutomationIds.AboutCheckUpdatesButton);

            Button closeBtn = new Button { Content = "Close" };
            closeBtn.SetResourceReference(StyleProperty, "PrimaryButtonStyle");
            closeBtn.Click += delegate { if (CloseRequested != null) CloseRequested(); };
            AutomationProperties.SetAutomationId(closeBtn, AutomationIds.AboutCloseButton);

            btns.Children.Add(checkBtn);
            btns.Children.Add(closeBtn);
            footer.Child = btns;
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);

            // Body
            StackPanel body = new StackPanel { Margin = new Thickness(24, 20, 24, 16) };

            // Header with vector badge + AppName + Version
            StackPanel header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
            Border badge = new Border
            {
                Width = 44,
                Height = 44,
                CornerRadius = new CornerRadius(10),
                Margin = new Thickness(0, 0, 14, 0),
                SnapsToDevicePixels = true
            };
            badge.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
            badge.Child = VectorIcons.Create(VectorIcons.Kind.GatewayRoute, 24, Brushes.White);

            StackPanel titleCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            TextBlock nameTb = new TextBlock
            {
                Text = vm.AppName,
                FontSize = 20,
                FontWeight = FontWeights.SemiBold
            };
            nameTb.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            AutomationProperties.SetAutomationId(nameTb, AutomationIds.AboutAppName);

            TextBlock verTb = new TextBlock
            {
                Text = vm.VersionText,
                FontSize = 13,
                Margin = new Thickness(0, 2, 0, 0)
            };
            verTb.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            AutomationProperties.SetAutomationId(verTb, AutomationIds.AboutVersion);

            titleCol.Children.Add(nameTb);
            titleCol.Children.Add(verTb);
            header.Children.Add(badge);
            header.Children.Add(titleCol);
            body.Children.Add(header);

            TextBlock tagline = new TextBlock
            {
                Text = vm.Tagline,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 19,
                Margin = new Thickness(0, 0, 0, 10)
            };
            tagline.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            body.Children.Add(tagline);

            // Links
            TextBlock links = new TextBlock { Margin = new Thickness(0, 0, 0, 14), TextWrapping = TextWrapping.Wrap };
            links.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            links.Inlines.Add(new Run("Source & releases: "));
            Hyperlink gh = new Hyperlink(new Run("github.com/arostad/IPbind")) { Cursor = Cursors.Hand };
            gh.SetResourceReference(TextElement.ForegroundProperty, "AccentTextBrush");
            gh.Click += delegate { TryOpenUrl(vm.RepoUrl); };
            links.Inlines.Add(gh);
            links.Inlines.Add(new Run("   |   MIT License   |   by Andy Rostad"));
            body.Children.Add(links);

            // Launch update check option (Reset dismissed warning popups moved to Settings > General)
            CheckBox chkLaunch = new CheckBox
            {
                Content = "Check for updates automatically at launch",
                Margin = new Thickness(0, 0, 0, 12)
            };
            chkLaunch.SetResourceReference(StyleProperty, "ThemedCheckBoxStyle");
            chkLaunch.SetBinding(CheckBox.IsCheckedProperty, new Binding("LaunchUpdateCheck") { Mode = BindingMode.OneWay });
            bool syncingLaunchCheck = false;
            RoutedEventHandler onLaunchToggle = delegate
            {
                if (syncingLaunchCheck) return;
                bool target = chkLaunch.IsChecked == true;
                if (target == vm.LaunchUpdateCheck) return;
                syncingLaunchCheck = true;
                try { chkLaunch.SetCurrentValue(CheckBox.IsCheckedProperty, vm.LaunchUpdateCheck); }
                finally { syncingLaunchCheck = false; }
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    syncingLaunchCheck = true;
                    try { vm.LaunchUpdateCheck = target; }
                    finally { syncingLaunchCheck = false; }
                }), System.Windows.Threading.DispatcherPriority.Background);
            };
            chkLaunch.Checked += onLaunchToggle;
            chkLaunch.Unchecked += onLaunchToggle;
            AutomationProperties.SetAutomationId(chkLaunch, AutomationIds.AboutLaunchUpdateCheck);
            body.Children.Add(chkLaunch);

            // Status
            TextBlock status = new TextBlock
            {
                FontSize = 12,
                Margin = new Thickness(0, 0, 0, 12),
                TextWrapping = TextWrapping.Wrap
            };
            status.SetResourceReference(TextBlock.ForegroundProperty, "GreenTextBrush");
            status.SetBinding(TextBlock.TextProperty, new Binding("StatusText"));
            AutomationProperties.SetAutomationId(status, AutomationIds.AboutStatusText);
            body.Children.Add(status);

            // Privacy disclosure card
            Border privCard = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12),
                SnapsToDevicePixels = true
            };
            privCard.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
            privCard.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
            TextBlock priv = new TextBlock
            {
                Text = vm.PrivacyNote,
                FontSize = 12,
                LineHeight = 18,
                TextWrapping = TextWrapping.Wrap
            };
            priv.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            AutomationProperties.SetAutomationId(priv, AutomationIds.AboutPrivacyNote);
            privCard.Child = priv;
            body.Children.Add(privCard);

            root.Children.Add(body);
            return root;
        }

        static void TryOpenUrl(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch { }
        }
    }

    public sealed class AboutWindow : Window
    {
        public AboutWindow(AboutViewModel viewModel, AppTheme theme)
        {
            Title = "About " + BuildInfo.AppName;
            Width = 540;
            Height = 445;
            MinWidth = 480;
            MinHeight = 360;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = ResizeMode.NoResize;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;

            ThemeManager.ApplyTheme(Resources, theme);
            SetResourceReference(BackgroundProperty, "BgBrush");

            AboutView view = new AboutView(viewModel);
            view.CloseRequested += delegate { Close(); };
            Content = view;
            SourceInitialized += delegate { ThemeManager.ApplyTitleBarTheme(this, theme); };
        }
    }
}
