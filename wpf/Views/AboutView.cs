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

            // Footer: Check for updates on the left, primary accent Close on the right
            Border footer = new Border
            {
                Height = 52,
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(16, 0, 16, 0),
                SnapsToDevicePixels = true
            };
            footer.SetResourceReference(Border.BackgroundProperty, "ChromeBrush");
            footer.SetResourceReference(Border.BorderBrushProperty, "BorderSubtleBrush");

            DockPanel footerRow = new DockPanel { VerticalAlignment = VerticalAlignment.Center };

            Button checkBtn = new Button
            {
                Command = vm.CheckForUpdatesCommand,
                VerticalAlignment = VerticalAlignment.Center
            };
            checkBtn.SetBinding(Button.ContentProperty, new Binding("CheckButtonText"));
            checkBtn.SetResourceReference(StyleProperty, "SecondaryButtonStyle");
            AutomationProperties.SetAutomationId(checkBtn, AutomationIds.AboutCheckUpdatesButton);
            DockPanel.SetDock(checkBtn, Dock.Left);
            footerRow.Children.Add(checkBtn);

            Button closeBtn = new Button
            {
                Content = "Close",
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            closeBtn.SetResourceReference(StyleProperty, "PrimaryButtonStyle");
            closeBtn.Click += delegate { if (CloseRequested != null) CloseRequested(); };
            AutomationProperties.SetAutomationId(closeBtn, AutomationIds.AboutCloseButton);
            DockPanel.SetDock(closeBtn, Dock.Right);
            footerRow.Children.Add(closeBtn);

            footer.Child = footerRow;
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);

            // Body
            StackPanel body = new StackPanel { Margin = new Thickness(24, 18, 24, 14) };

            // Header: real app icon + bold AppName + bold Version + ipbind.com · GitHub project page
            StackPanel header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };

            ImageSource appIcon = ThemeManager.TryLoadEmbeddedIconSource();
            if (appIcon != null)
            {
                Image iconImg = new Image
                {
                    Source = appIcon,
                    Width = 48,
                    Height = 48,
                    Margin = new Thickness(0, 0, 14, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                RenderOptions.SetBitmapScalingMode(iconImg, BitmapScalingMode.HighQuality);
                header.Children.Add(iconImg);
            }
            else
            {
                Border badge = new Border
                {
                    Width = 48,
                    Height = 48,
                    CornerRadius = new CornerRadius(10),
                    Margin = new Thickness(0, 0, 14, 0),
                    SnapsToDevicePixels = true
                };
                badge.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
                badge.Child = VectorIcons.Create(VectorIcons.Kind.GatewayRoute, 24, Brushes.White);
                header.Children.Add(badge);
            }

            StackPanel titleCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            TextBlock nameTb = new TextBlock
            {
                Text = vm.AppName,
                FontSize = 20,
                FontWeight = FontWeights.Bold
            };
            nameTb.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            AutomationProperties.SetAutomationId(nameTb, AutomationIds.AboutAppName);

            TextBlock verTb = new TextBlock
            {
                Text = vm.VersionText,
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 2, 0, 0)
            };
            verTb.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            AutomationProperties.SetAutomationId(verTb, AutomationIds.AboutVersion);

            TextBlock headerLinks = new TextBlock { FontSize = 12.5, Margin = new Thickness(0, 3, 0, 0) };
            headerLinks.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            Hyperlink siteLink = MakeLink("ipbind.com", vm.SiteUrl, AutomationIds.AboutSiteLink);
            Hyperlink ghLink = MakeLink("GitHub project page", vm.RepoUrl, AutomationIds.AboutGitHubLink);
            headerLinks.Inlines.Add(siteLink);
            headerLinks.Inlines.Add(new Run("  \u00B7  "));
            headerLinks.Inlines.Add(ghLink);

            titleCol.Children.Add(nameTb);
            titleCol.Children.Add(verTb);
            titleCol.Children.Add(headerLinks);
            header.Children.Add(titleCol);
            body.Children.Add(header);

            // One-line description
            TextBlock tag = new TextBlock
            {
                Text = vm.Tagline,
                FontSize = 13,
                LineHeight = 19,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10)
            };
            tag.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            body.Children.Add(tag);

            // Credits & license (Standards v0.1.63: exact lines, no period on credit)
            TextBlock creditTb = new TextBlock { FontSize = 13, Margin = new Thickness(0, 0, 0, 4) };
            creditTb.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            creditTb.Inlines.Add(new Run("App created by "));
            creditTb.Inlines.Add(MakeLink("Andy Rostad", vm.AuthorUrl, AutomationIds.AboutAuthorLink));
            body.Children.Add(creditTb);

            TextBlock licenseTb = new TextBlock { FontSize = 13, Margin = new Thickness(0, 0, 0, 12) };
            licenseTb.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            licenseTb.Inlines.Add(new Run("Released under the "));
            licenseTb.Inlines.Add(MakeLink("MIT License", vm.LicenseUrl, AutomationIds.AboutLicenseLink));
            body.Children.Add(licenseTb);

            // Launch update check checkbox (deferred consent prompt on check)
            CheckBox chkLaunch = new CheckBox
            {
                Content = "Check for updates at launch (recommended)",
                Margin = new Thickness(0, 0, 0, 8)
            };
            chkLaunch.SetResourceReference(StyleProperty, "ThemedCheckBoxStyle");
            chkLaunch.SetBinding(CheckBox.IsCheckedProperty, new Binding("LaunchUpdateCheck") { Mode = BindingMode.OneWay });
            bool syncingLaunch = false;
            RoutedEventHandler onLaunchToggle = delegate
            {
                if (syncingLaunch) return;
                bool target = chkLaunch.IsChecked == true;
                if (target == vm.LaunchUpdateCheck) return;
                syncingLaunch = true;
                try { chkLaunch.SetCurrentValue(CheckBox.IsCheckedProperty, vm.LaunchUpdateCheck); }
                finally { syncingLaunch = false; }
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    syncingLaunch = true;
                    try { vm.LaunchUpdateCheck = target; }
                    finally { syncingLaunch = false; }
                }), System.Windows.Threading.DispatcherPriority.Background);
            };
            chkLaunch.Checked += onLaunchToggle;
            chkLaunch.Unchecked += onLaunchToggle;
            AutomationProperties.SetAutomationId(chkLaunch, AutomationIds.AboutLaunchUpdateCheck);
            body.Children.Add(chkLaunch);

            // Update status line
            TextBlock status = new TextBlock
            {
                FontSize = 12.5,
                Margin = new Thickness(0, 0, 0, 10),
                TextWrapping = TextWrapping.Wrap,
                MinHeight = 18
            };
            status.SetBinding(TextBlock.TextProperty, new Binding("StatusText"));
            status.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush");
            AutomationProperties.SetAutomationId(status, AutomationIds.AboutStatusText);
            body.Children.Add(status);

            // Privacy disclaimer card (muted secondary text, exact wording)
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

        static Hyperlink MakeLink(string text, string url, string automationId)
        {
            Hyperlink link = new Hyperlink(new Run(text))
            {
                TextDecorations = TextDecorations.Underline,
                Cursor = Cursors.Hand
            };
            link.SetResourceReference(Hyperlink.ForegroundProperty, "AccentTextBrush");
            AutomationProperties.SetAutomationId(link, automationId);
            link.Click += delegate { TryOpenUrl(url); };
            return link;
        }

        static void TryOpenUrl(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch { }
        }
    }

    public sealed class AboutWindow : Window
    {
        public const double DefaultWidth = 540;
        public const double DefaultHeight = 515;

        public AboutWindow(AboutViewModel viewModel, AppTheme theme)
        {
            Title = "About " + BuildInfo.AppName;
            Width = DefaultWidth;
            Height = DefaultHeight;
            MinWidth = 480;
            MinHeight = 400;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = ResizeMode.NoResize;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;

            ThemeManager.ApplyTheme(Resources, theme);
            SetResourceReference(BackgroundProperty, "BgBrush");
            ThemeManager.ApplyEmbeddedIcon(this);

            AboutView view = new AboutView(viewModel);
            view.CloseRequested += delegate { Close(); };
            Content = view;
            SourceInitialized += delegate { ThemeManager.ApplyTitleBarTheme(this, theme); };
        }
    }
}
