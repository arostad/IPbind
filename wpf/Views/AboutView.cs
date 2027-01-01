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
            SetResourceReference(FontSizeProperty, "AboutBodyFontSize");
            SetResourceReference(BackgroundProperty, "DialogBodyBrush");
            SetResourceReference(ForegroundProperty, "TextBrush");

            Content = BuildRoot();
        }

        UIElement BuildRoot()
        {
            DockPanel root = new DockPanel { LastChildFill = true };

            // Footer: matches prod's flat, airy bottom row (padX=28, H=66, prominent buttons, no heavy dark slab)
            Border footer = new Border
            {
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(28, 16, 28, 18),
                SnapsToDevicePixels = true
            };
            footer.SetResourceReference(FrameworkElement.HeightProperty, "AboutFooterHeight");
            footer.SetResourceReference(Border.BackgroundProperty, "DialogFooterBrush");
            footer.SetResourceReference(Border.BorderBrushProperty, "BorderSubtleBrush");

            DockPanel footerRow = new DockPanel { VerticalAlignment = VerticalAlignment.Center };

            Button checkBtn = new Button
            {
                Command = vm.CheckForUpdatesCommand,
                VerticalAlignment = VerticalAlignment.Center
            };
            checkBtn.SetBinding(Button.ContentProperty, new Binding("CheckButtonText"));
            checkBtn.SetResourceReference(StyleProperty, "DialogSecondaryButtonStyle");
            AutomationProperties.SetAutomationId(checkBtn, AutomationIds.AboutCheckUpdatesButton);
            DockPanel.SetDock(checkBtn, Dock.Left);
            footerRow.Children.Add(checkBtn);

            Button closeBtn = new Button
            {
                Content = "Close",
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            closeBtn.SetResourceReference(StyleProperty, "DialogSecondaryButtonStyle");
            closeBtn.Click += delegate { if (CloseRequested != null) CloseRequested(); };
            AutomationProperties.SetAutomationId(closeBtn, AutomationIds.AboutCloseButton);
            DockPanel.SetDock(closeBtn, Dock.Right);
            footerRow.Children.Add(closeBtn);

            footer.Child = footerRow;
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);

            // Body: matches prod padX=28, padTop=22, generous vertical rhythm
            StackPanel body = new StackPanel { Margin = new Thickness(28, 22, 28, 14) };

            // Hero header: 64x64 icon tile + 22 DIP SemiBold AppName + 14 DIP Bold Version + 14 DIP links
            StackPanel header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 18) };

            ImageSource appIcon = ThemeManager.TryLoadEmbeddedIconSource();
            if (appIcon != null)
            {
                Image iconImg = new Image
                {
                    Source = appIcon,
                    Margin = new Thickness(0, 2, 16, 0),
                    VerticalAlignment = VerticalAlignment.Top
                };
                iconImg.SetResourceReference(FrameworkElement.WidthProperty, "AboutIconSize");
                iconImg.SetResourceReference(FrameworkElement.HeightProperty, "AboutIconSize");
                RenderOptions.SetBitmapScalingMode(iconImg, BitmapScalingMode.HighQuality);
                header.Children.Add(iconImg);
            }
            else
            {
                Border badge = new Border
                {
                    CornerRadius = new CornerRadius(12),
                    Margin = new Thickness(0, 2, 16, 0),
                    VerticalAlignment = VerticalAlignment.Top,
                    SnapsToDevicePixels = true
                };
                badge.SetResourceReference(FrameworkElement.WidthProperty, "AboutIconSize");
                badge.SetResourceReference(FrameworkElement.HeightProperty, "AboutIconSize");
                badge.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
                badge.Child = VectorIcons.Create(VectorIcons.Kind.GatewayRoute, 32, Brushes.White);
                header.Children.Add(badge);
            }

            StackPanel titleCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            TextBlock nameTb = new TextBlock
            {
                Text = vm.AppName,
                FontWeight = FontWeights.SemiBold
            };
            nameTb.SetResourceReference(TextBlock.FontSizeProperty, "AboutTitleFontSize");
            nameTb.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            AutomationProperties.SetAutomationId(nameTb, AutomationIds.AboutAppName);

            TextBlock verTb = new TextBlock
            {
                Text = vm.VersionText,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 3, 0, 0)
            };
            verTb.SetResourceReference(TextBlock.FontSizeProperty, "AboutVersionFontSize");
            verTb.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            AutomationProperties.SetAutomationId(verTb, AutomationIds.AboutVersion);

            TextBlock headerLinks = new TextBlock { Margin = new Thickness(0, 3, 0, 0) };
            headerLinks.SetResourceReference(TextBlock.FontSizeProperty, "AboutBodyFontSize");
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

            // Description: exact prod copy at 14 DIP
            TextBlock tag = new TextBlock
            {
                Text = vm.Tagline,
                LineHeight = 21,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 18)
            };
            tag.SetResourceReference(TextBlock.FontSizeProperty, "AboutBodyFontSize");
            tag.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            body.Children.Add(tag);

            // Credits & license (exact lines, 14 DIP)
            TextBlock creditTb = new TextBlock { Margin = new Thickness(0, 0, 0, 8) };
            creditTb.SetResourceReference(TextBlock.FontSizeProperty, "AboutBodyFontSize");
            creditTb.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            creditTb.Inlines.Add(new Run("App created by "));
            creditTb.Inlines.Add(MakeLink("Andy Rostad", vm.AuthorUrl, AutomationIds.AboutAuthorLink));
            body.Children.Add(creditTb);

            TextBlock licenseTb = new TextBlock { Margin = new Thickness(0, 0, 0, 16) };
            licenseTb.SetResourceReference(TextBlock.FontSizeProperty, "AboutBodyFontSize");
            licenseTb.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            licenseTb.Inlines.Add(new Run("Released under the "));
            licenseTb.Inlines.Add(MakeLink("MIT License", vm.LicenseUrl, AutomationIds.AboutLicenseLink));
            body.Children.Add(licenseTb);

            // Launch update check toggle (14 DIP)
            CheckBox launchChk = new CheckBox
            {
                Content = "Check for updates at launch (recommended)",
                Margin = new Thickness(0, 0, 0, 14)
            };
            launchChk.SetResourceReference(StyleProperty, "ThemedCheckBoxStyle");
            launchChk.SetResourceReference(Control.FontSizeProperty, "AboutBodyFontSize");
            launchChk.SetBinding(CheckBox.IsCheckedProperty, new Binding("LaunchUpdateCheck") { Mode = BindingMode.TwoWay });
            AutomationProperties.SetAutomationId(launchChk, AutomationIds.AboutLaunchUpdateCheck);
            body.Children.Add(launchChk);

            // Update status line (13 DIP, shown when populated)
            TextBlock statusTb = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 12)
            };
            statusTb.SetResourceReference(TextBlock.FontSizeProperty, "AboutStatusFontSize");
            statusTb.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush");
            statusTb.SetBinding(TextBlock.TextProperty, new Binding("StatusText"));
            statusTb.Visibility = string.IsNullOrEmpty(vm.StatusText) ? Visibility.Collapsed : Visibility.Visible;
            vm.PropertyChanged += delegate(object s, System.ComponentModel.PropertyChangedEventArgs e)
            {
                if (e.PropertyName == "StatusText")
                    statusTb.Visibility = string.IsNullOrEmpty(vm.StatusText) ? Visibility.Collapsed : Visibility.Visible;
            };
            AutomationProperties.SetAutomationId(statusTb, AutomationIds.AboutStatusText);
            body.Children.Add(statusTb);

            // Privacy note: plain unboxed small text (12 DIP, muted), matching prod
            TextBlock privacyTb = new TextBlock
            {
                Text = vm.PrivacyNote,
                LineHeight = 18,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0)
            };
            privacyTb.SetResourceReference(TextBlock.FontSizeProperty, "AboutPrivacyFontSize");
            privacyTb.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            AutomationProperties.SetAutomationId(privacyTb, AutomationIds.AboutPrivacyNote);
            body.Children.Add(privacyTb);

            // Width from content: keep prod's description break after "equipment" and
            // make the right padding equal the left padding (28) past the longest line.
            double contentW = MeasureLineWidth(tag, "One-click Static IP Binder for easily accessing air-gapped equipment");
            body.Width = contentW + 12;
            tag.Text = "One-click Static IP Binder for easily accessing air-gapped equipment\nspread across multiple IP ranges";

            root.Children.Add(body);
            return root;
        }


        static double MeasureLineWidth(TextBlock tb, string line)
        {
            if (string.IsNullOrEmpty(line)) return 0;
            FormattedText ft = new FormattedText(line.TrimEnd(), System.Globalization.CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, new Typeface(tb.FontFamily, tb.FontStyle, tb.FontWeight, tb.FontStretch),
                14.0, Brushes.Black, 1.0);
            return Math.Ceiling(ft.WidthIncludingTrailingWhitespace);
        }

        static string FirstLine(TextBlock tb, string text, double wrap)
        {
            if (string.IsNullOrEmpty(text)) return "";
            string flat = text.Replace("\r", "").Replace('\n', ' ');
            return flat;
        }

        Hyperlink MakeLink(string label, string url, string automationId)
        {
            Hyperlink link = new Hyperlink(new Run(label))
            {
                Cursor = Cursors.Hand
            };
            link.SetResourceReference(TextElement.ForegroundProperty, "AccentTextBrush");
            AutomationProperties.SetAutomationId(link, automationId);
            link.Click += delegate
            {
                try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
                catch { }
            };
            return link;
        }
    }

    public sealed class AboutWindow : Window
    {
        public const double DefaultWidth = 510;
        public const bool SizeToContentWidth = true;
        public const double DefaultHeight = 495;

        public AboutWindow(AboutViewModel viewModel, AppTheme theme)
        {
            Title = "About " + BuildInfo.AppName;
            SizeToContent = SizeToContent.WidthAndHeight;
            Height = DefaultHeight;
            MinWidth = 360;
            MinHeight = 420;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = ResizeMode.NoResize;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;

            ThemeManager.ApplyTheme(Resources, theme);
            ThemeManager.AttachWindow(this, theme);
            SetResourceReference(BackgroundProperty, "DialogBodyBrush");
            ThemeManager.ApplyEmbeddedIcon(this);

            AboutView view = new AboutView(viewModel);
            view.CloseRequested += delegate { Close(); };
            Content = view;
            aboutView = view;
            aboutVm = viewModel;
            SourceInitialized += delegate { ThemeManager.ApplyTitleBarTheme(this, ThemeManager.GetWindowTheme(this)); };

            // SizeToContent remeasures in device pixels after a DPI change, so the
            // DIP size drifts (about 2.6 DIP between 168 and 96 DPI). Remember the
            // DIP size and restore it after the DPI change has been applied.
            SizeChanged += delegate
            {
                if (!dpiAdjusting && ActualWidth > 0 && ActualHeight > 0)
                {
                    keptDipW = ActualWidth;
                    keptDipH = ActualHeight;
                }
            };
            DpiChanged += delegate
            {
                if (keptDipW <= 0 || keptDipH <= 0) return;
                dpiAdjusting = true;
                SizeToContent = SizeToContent.Manual;
                Width = keptDipW;
                Height = keptDipH;
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    Width = keptDipW;
                    Height = keptDipH;
                    dpiAdjusting = false;
                }), System.Windows.Threading.DispatcherPriority.Loaded);
            };
            aboutVm.PropertyChanged += delegate(object s, System.ComponentModel.PropertyChangedEventArgs e)
            {
                if (e.PropertyName != "StatusText") return;
                if (SizeToContent != SizeToContent.Manual) return;
                Dispatcher.BeginInvoke(new Action(FitToContentAfterDpi), System.Windows.Threading.DispatcherPriority.Loaded);
            };
        }

        void FitToContentAfterDpi()
        {
            if (aboutView == null || SizeToContent != SizeToContent.Manual) return;
            double chromeW = Math.Max(0, ActualWidth - aboutView.ActualWidth);
            double chromeH = Math.Max(0, ActualHeight - aboutView.ActualHeight);
            aboutView.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double wantW = Math.Ceiling(aboutView.DesiredSize.Width + chromeW);
            double wantH = Math.Ceiling(aboutView.DesiredSize.Height + chromeH);
            if (wantW < keptDipW) wantW = keptDipW;
            dpiAdjusting = true;
            Width = wantW;
            Height = wantH;
            keptDipW = wantW;
            keptDipH = wantH;
            dpiAdjusting = false;
        }

        readonly AboutView aboutView;
        readonly AboutViewModel aboutVm;
        double keptDipW;
        double keptDipH;
        bool dpiAdjusting;
    }
}
