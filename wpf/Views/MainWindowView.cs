using System;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using IPbind.Wpf.Infrastructure;
using IPbind.Wpf.Services;
using IPbind.Wpf.ViewModels;

namespace IPbind.Wpf.Views
{
    /// <summary>
    /// Layout-C main workspace UserControl. Built as a UserControl so the exact same
    /// visual tree runs inside MainWindow AND renders offscreen in RenderTargetBitmap
    /// at 100%, 150%, 175%, and 225% DPI in both dark and light themes.
    /// </summary>
    public sealed class MainWindowView : UserControl
    {
        readonly MainWindowViewModel vm;

        Border updateBannerBorder;
        TextBlock updateBannerText;
        Button updateNowButton;
        Button updateLaterButton;
        Border bannerBorder;
        ContentControl bannerIconHost;
        TextBlock bannerTitleText;
        TextBlock bannerSubtitleText;
        StackPanel gatewayPanel;
        Border gatewayDivider;
        TextBlock gatewayLinkText;
        Button showCurrentButton;

        StackPanel consoleRows;
        ScrollViewer consoleScroller;
        Ellipse statusDot;
        TextBlock statusTextBlock;

        public MainWindowView(MainWindowViewModel viewModel)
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

            vm.PropertyChanged += OnViewModelPropertyChanged;
            vm.ConsoleEntries.CollectionChanged += OnConsoleEntriesChanged;

            SyncUpdateBanner();
            SyncBanner();
            SyncGateway();
            RebuildConsole();
            SyncStatus();
        }

        UIElement BuildRoot()
        {
            DockPanel root = new DockPanel { LastChildFill = true };

            // Footer / Status Bar (44 DIP)
            UIElement footer = BuildFooter();
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);

            // Top Banner (joined with Adapter Strip in Layout C)
            UIElement header = BuildHeaderRegion();
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);

            // Lower Workspace: Left Rail (212 DIP) + Large Console (*)
            root.Children.Add(BuildLowerWorkspace());

            return root;
        }

        UIElement BuildHeaderRegion()
        {
            StackPanel header = new StackPanel { Margin = new Thickness(16, 12, 16, 0) };

            // --- Optional Update Available Banner (collapsed unless launch check finds a newer version) ---
            updateBannerBorder = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(14, 8, 14, 8),
                Margin = new Thickness(0, 0, 0, 8),
                Visibility = Visibility.Collapsed,
                SnapsToDevicePixels = true
            };
            updateBannerBorder.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
            updateBannerBorder.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
            AutomationProperties.SetAutomationId(updateBannerBorder, AutomationIds.MainUpdateBanner);

            DockPanel ubDock = new DockPanel();
            StackPanel ubBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            updateNowButton = new Button
            {
                Content = vm.UpdateActionText,
                Command = vm.InstallUpdateCommand,
                Margin = new Thickness(0, 0, 8, 0),
                Padding = new Thickness(12, 4, 12, 4)
            };
            updateNowButton.SetResourceReference(StyleProperty, "PrimaryButtonStyle");
            AutomationProperties.SetAutomationId(updateNowButton, AutomationIds.MainUpdateNowButton);

            updateLaterButton = new Button
            {
                Content = "Later",
                Command = vm.DismissUpdateBannerCommand,
                Padding = new Thickness(10, 4, 10, 4)
            };
            updateLaterButton.SetResourceReference(StyleProperty, "SecondaryButtonStyle");
            AutomationProperties.SetAutomationId(updateLaterButton, AutomationIds.MainUpdateLaterButton);

            ubBtns.Children.Add(updateNowButton);
            ubBtns.Children.Add(updateLaterButton);
            DockPanel.SetDock(ubBtns, Dock.Right);
            ubDock.Children.Add(ubBtns);

            updateBannerText = new TextBlock
            {
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 12, 0)
            };
            updateBannerText.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            ubDock.Children.Add(updateBannerText);
            updateBannerBorder.Child = ubDock;
            header.Children.Add(updateBannerBorder);

            // --- Prod-style App Header (prominent bold title + italic subtitle) ---
            TextBlock appTitle = new TextBlock
            {
                Text = BuildInfo.AppName,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 2)
            };
            appTitle.SetResourceReference(TextBlock.FontSizeProperty, "MainTitleFontSize");
            appTitle.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            AutomationProperties.SetAutomationId(appTitle, AutomationIds.MainAppTitle);
            header.Children.Add(appTitle);

            TextBlock appSubtitle = new TextBlock
            {
                Text = "Static IP Binder for easily accessing air-gapped equipment spread across multiple IP ranges",
                FontStyle = FontStyles.Italic,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 12)
            };
            appSubtitle.SetResourceReference(TextBlock.FontSizeProperty, "MainSubtitleFontSize");
            appSubtitle.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            AutomationProperties.SetAutomationId(appSubtitle, AutomationIds.MainAppSubtitle);
            header.Children.Add(appSubtitle);

            // --- Standalone Status Banner (full-width rounded strip) ---
            bannerBorder = new Border
            {
                Height = 54,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(16, 0, 16, 0),
                Margin = new Thickness(0, 0, 0, 14),
                SnapsToDevicePixels = true
            };
            AutomationProperties.SetAutomationId(bannerBorder, AutomationIds.MainBanner);

            Grid bg = new Grid();
            bg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            bannerIconHost = new ContentControl
            {
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0),
                Focusable = false
            };
            Grid.SetColumn(bannerIconHost, 0);
            bg.Children.Add(bannerIconHost);

            StackPanel copy = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            bannerTitleText = new TextBlock
            {
                FontSize = 15.5,
                FontWeight = FontWeights.SemiBold,
                LineHeight = 21
            };
            bannerTitleText.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            AutomationProperties.SetAutomationId(bannerTitleText, AutomationIds.MainBannerTitle);

            bannerSubtitleText = new TextBlock
            {
                FontSize = 13,
                Opacity = 0.86,
                LineHeight = 18
            };
            bannerSubtitleText.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            AutomationProperties.SetAutomationId(bannerSubtitleText, AutomationIds.MainBannerSubtitle);

            copy.Children.Add(bannerTitleText);
            copy.Children.Add(bannerSubtitleText);
            Grid.SetColumn(copy, 1);
            bg.Children.Add(copy);

            // Gateway link (visible ONLY when gateway support is on)
            gatewayPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 0, 0)
            };

            Button gwBtn = new Button { Command = vm.OpenGatewaySettingsCommand };
            gwBtn.SetResourceReference(StyleProperty, "LinkButtonStyle");
            AutomationProperties.SetAutomationId(gwBtn, AutomationIds.MainGatewayLink);

            StackPanel gwContent = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            UIElement gwIcon = VectorIcons.CreateDynamic(VectorIcons.Kind.GatewayRoute, 15, "AccentTextBrush");
            ((FrameworkElement)gwIcon).Margin = new Thickness(0, 0, 8, 0);
            gatewayLinkText = new TextBlock
            {
                FontSize = 13.5,
                TextDecorations = TextDecorations.Underline,
                VerticalAlignment = VerticalAlignment.Center
            };
            gatewayLinkText.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush");
            gwContent.Children.Add(gwIcon);
            gwContent.Children.Add(gatewayLinkText);
            gwBtn.Content = gwContent;

            gatewayDivider = new Border
            {
                Width = 1,
                Height = 24,
                Margin = new Thickness(20, 0, 16, 0),
                VerticalAlignment = VerticalAlignment.Center,
                SnapsToDevicePixels = true
            };
            gatewayPanel.Children.Add(gwBtn);
            gatewayPanel.Children.Add(gatewayDivider);
            Grid.SetColumn(gatewayPanel, 2);
            bg.Children.Add(gatewayPanel);

            // Show Current button
            showCurrentButton = new Button
            {
                Command = vm.ShowCurrentCommand,
                VerticalAlignment = VerticalAlignment.Center,
                Content = MakeIconLabel(VectorIcons.Kind.Eye, 15, "TextBrush", "Show Current", 8)
            };
            showCurrentButton.SetResourceReference(StyleProperty, "BannerButtonStyle");
            AutomationProperties.SetAutomationId(showCurrentButton, AutomationIds.MainShowCurrentButton);
            Grid.SetColumn(showCurrentButton, 3);
            bg.Children.Add(showCurrentButton);

            bannerBorder.Child = bg;
            header.Children.Add(bannerBorder);

            // --- Step 1 (uncarded, directly on main background in the exact same 240 | 16 | 1* grid as Steps 2 & 3) ---
            Grid step1Grid = new Grid();
            step1Grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) });
            step1Grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            step1Grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            step1Grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            step1Grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            UIElement step1 = MakeStepHeading("1", "Select your LAN interface");
            Grid.SetRow(step1, 0);
            Grid.SetColumn(step1, 0);
            step1Grid.Children.Add(step1);

            Grid comboRow = new Grid();
            comboRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            comboRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            comboRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            ComboBox adapterCombo = new ComboBox();
            adapterCombo.SetResourceReference(StyleProperty, "ThemedComboBoxStyle");
            adapterCombo.SetBinding(ItemsControl.ItemsSourceProperty, new Binding("Adapters"));
            adapterCombo.SetBinding(ComboBox.SelectedItemProperty, new Binding("SelectedAdapter") { Mode = BindingMode.TwoWay });
            AutomationProperties.SetAutomationId(adapterCombo, AutomationIds.MainAdapterCombo);
            Grid.SetColumn(adapterCombo, 0);
            comboRow.Children.Add(adapterCombo);

            Button refreshBtn = new Button
            {
                Command = vm.RefreshAdaptersCommand,
                Height = 34,
                Content = MakeIconLabel(VectorIcons.Kind.Refresh, 14, "TextBrush", "Refresh", 8)
            };
            refreshBtn.SetResourceReference(StyleProperty, "SecondaryButtonStyle");
            AutomationProperties.SetAutomationId(refreshBtn, AutomationIds.MainRefreshButton);
            Grid.SetColumn(refreshBtn, 2);
            comboRow.Children.Add(refreshBtn);

            Grid.SetRow(comboRow, 0);
            Grid.SetColumn(comboRow, 2);
            step1Grid.Children.Add(comboRow);

            // Row 2: checkboxes aligned directly under adapter dropdown (aligned with console left edge)
            StackPanel r2 = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 8, 0, 0),
                Height = 24
            };

            CheckBox chkAll = new CheckBox
            {
                Content = "Show all adapters (include virtual / cellular / VPN)",
                Margin = new Thickness(0, 0, 24, 0)
            };
            chkAll.SetResourceReference(StyleProperty, "ThemedCheckBoxStyle");
            chkAll.Resources["CheckBoxCornerRadius"] = new CornerRadius(2);
            chkAll.SetBinding(CheckBox.IsCheckedProperty, new Binding("ShowAllAdapters") { Mode = BindingMode.TwoWay });
            AutomationProperties.SetAutomationId(chkAll, AutomationIds.MainShowAllAdaptersCheck);

            CheckBox chkKeep = new CheckBox { Content = "Keep DHCP" };
            chkKeep.SetResourceReference(StyleProperty, "ThemedCheckBoxStyle");
            chkKeep.Resources["CheckBoxCornerRadius"] = new CornerRadius(2);
            chkKeep.SetBinding(CheckBox.IsCheckedProperty, new Binding("KeepDhcp") { Mode = BindingMode.TwoWay });
            chkKeep.SetBinding(UIElement.IsEnabledProperty, new Binding("KeepDhcpSupported"));
            AutomationProperties.SetAutomationId(chkKeep, AutomationIds.MainKeepDhcpCheck);

            r2.Children.Add(chkAll);
            r2.Children.Add(chkKeep);
            Grid.SetRow(r2, 1);
            Grid.SetColumn(r2, 2);
            step1Grid.Children.Add(r2);

            header.Children.Add(step1Grid);

            return header;
        }

        UIElement BuildLowerWorkspace()
        {
            Grid main = new Grid { Margin = new Thickness(16, 12, 16, 12) };
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) });
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // --- Left Rail (212 DIP): Step 2 + Step 3 ---
            Grid leftRail = new Grid();
            leftRail.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Step 2 heading
            leftRail.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Hint with CIDR link
            leftRail.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // IP TextBox
            leftRail.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Save / Restore
            leftRail.RowDefinitions.Add(new RowDefinition { Height = new GridLength(12) }); // gap
            leftRail.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Step 3 heading
            leftRail.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Apply button
            leftRail.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Return button

            UIElement step2 = MakeStepHeading("2", "IP addresses to bind");
            Grid.SetRow(step2, 0);
            leftRail.Children.Add(step2);

            // Hint: "One per line, CIDR (e.g. 192.168.1.98/24)" with CIDR as a clickable blue hyperlink
            TextBlock hint = new TextBlock
            {
                FontSize = 13,
                LineHeight = 19,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 8)
            };
            hint.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            hint.Inlines.Add(new Run("One per line, "));

            Hyperlink cidrLink = new Hyperlink(new Run("CIDR"))
            {
                Cursor = Cursors.Hand
            };
            cidrLink.Click += delegate
            {
                Dispatcher.BeginInvoke(new Action(delegate { vm.OpenCidrHelpCommand.Execute(null); }), System.Windows.Threading.DispatcherPriority.Background);
            };
            cidrLink.SetResourceReference(TextElement.ForegroundProperty, "AccentTextBrush");
            AutomationProperties.SetAutomationId(cidrLink, AutomationIds.MainCidrHelpLink);
            hint.Inlines.Add(cidrLink);
            hint.Inlines.Add(new LineBreak());
            hint.Inlines.Add(new Run("(e.g. 192.168.1.98/24)"));
            Grid.SetRow(hint, 1);
            leftRail.Children.Add(hint);

            TextBox ipBox = new TextBox { Margin = new Thickness(0, 0, 0, 8) };
            ipBox.SetResourceReference(StyleProperty, "IpListTextBoxStyle");
            ipBox.SetBinding(TextBox.TextProperty, new Binding("IpListText")
            {
                Mode = BindingMode.TwoWay,
                UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
            });
            AutomationProperties.SetAutomationId(ipBox, AutomationIds.MainIpListTextBox);
            Grid.SetRow(ipBox, 2);
            leftRail.Children.Add(ipBox);

            // Save List | Restore Defaults
            Grid ipActions = new Grid();
            ipActions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            ipActions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            ipActions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) });

            Button saveBtn = new Button { Content = "Save List", Command = vm.SaveListCommand, Padding = new Thickness(4, 0, 4, 0) };
            saveBtn.SetResourceReference(StyleProperty, "SecondaryButtonStyle");
            AutomationProperties.SetAutomationId(saveBtn, AutomationIds.MainSaveListButton);
            Grid.SetColumn(saveBtn, 0);
            ipActions.Children.Add(saveBtn);

            Button restoreBtn = new Button { Content = "Restore Defaults", Command = vm.RestoreDefaultsCommand, Padding = new Thickness(4, 0, 4, 0) };
            restoreBtn.SetResourceReference(StyleProperty, "SecondaryButtonStyle");
            AutomationProperties.SetAutomationId(restoreBtn, AutomationIds.MainRestoreDefaultsButton);
            Grid.SetColumn(restoreBtn, 2);
            ipActions.Children.Add(restoreBtn);

            Grid.SetRow(ipActions, 3);
            leftRail.Children.Add(ipActions);

            UIElement step3 = MakeStepHeading("3", "Apply or return to DHCP");
            Grid.SetRow(step3, 5);
            leftRail.Children.Add(step3);

            Button applyBtn = new Button
            {
                Command = vm.ApplyCommand,
                Margin = new Thickness(0, 8, 0, 8),
                Content = "Apply Static IPs"
            };
            applyBtn.SetResourceReference(StyleProperty, "ApplyButtonStyle");
            AutomationProperties.SetAutomationId(applyBtn, AutomationIds.MainApplyButton);
            Grid.SetRow(applyBtn, 6);
            leftRail.Children.Add(applyBtn);

            Button returnBtn = new Button
            {
                Command = vm.ReturnToDhcpCommand,
                Content = "Return to DHCP"
            };
            returnBtn.SetResourceReference(StyleProperty, "ReturnButtonStyle");
            AutomationProperties.SetAutomationId(returnBtn, AutomationIds.MainReturnToDhcpButton);
            Grid.SetRow(returnBtn, 7);
            leftRail.Children.Add(returnBtn);

            Grid.SetColumn(leftRail, 0);
            main.Children.Add(leftRail);

            // --- Console Panel (fills right side, full height) ---
            Border consoleCard = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                SnapsToDevicePixels = true
            };
            consoleCard.SetResourceReference(Border.BackgroundProperty, "ConsoleBrush");
            consoleCard.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");

            DockPanel consoleDock = new DockPanel { LastChildFill = true };

            // Console Header (48 DIP)
            Border consoleHead = new Border
            {
                Height = 48,
                BorderThickness = new Thickness(0, 0, 0, 1),
                CornerRadius = new CornerRadius(5, 5, 0, 0),
                Padding = new Thickness(16, 0, 12, 0),
                SnapsToDevicePixels = true
            };
            consoleHead.SetResourceReference(Border.BackgroundProperty, "ConsoleBrush");
            consoleHead.SetResourceReference(Border.BorderBrushProperty, "BorderSubtleBrush");

            DockPanel headRow = new DockPanel();
            Button clearBtn = new Button
            {
                Content = "Clear",
                Height = 28,
                Command = vm.ClearConsoleCommand,
                VerticalAlignment = VerticalAlignment.Center
            };
            clearBtn.SetResourceReference(StyleProperty, "SecondaryButtonStyle");
            AutomationProperties.SetAutomationId(clearBtn, AutomationIds.MainClearConsoleButton);
            DockPanel.SetDock(clearBtn, Dock.Right);
            headRow.Children.Add(clearBtn);

            StackPanel titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            UIElement termIcon = VectorIcons.CreateDynamic(VectorIcons.Kind.Terminal, 16, "MutedTextBrush");
            ((FrameworkElement)termIcon).Margin = new Thickness(0, 0, 8, 0);
            TextBlock consoleTitle = new TextBlock
            {
                Text = "Console output",
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            consoleTitle.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            titleRow.Children.Add(termIcon);
            titleRow.Children.Add(consoleTitle);
            headRow.Children.Add(titleRow);

            consoleHead.Child = headRow;
            DockPanel.SetDock(consoleHead, Dock.Top);
            consoleDock.Children.Add(consoleHead);

            // Console Log Scroller
            consoleRows = new StackPanel { Margin = new Thickness(16) };
            consoleScroller = new ScrollViewer
            {
                Content = consoleRows,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            AutomationProperties.SetAutomationId(consoleScroller, AutomationIds.MainConsoleOutput);
            consoleDock.Children.Add(consoleScroller);

            consoleCard.Child = consoleDock;
            Grid.SetColumn(consoleCard, 2);
            main.Children.Add(consoleCard);

            return main;
        }

        UIElement BuildFooter()
        {
            Border footer = new Border
            {
                Height = 44,
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(16, 0, 16, 0),
                SnapsToDevicePixels = true
            };
            footer.SetResourceReference(Border.BackgroundProperty, "BgBrush");
            footer.SetResourceReference(Border.BorderBrushProperty, "BorderSubtleBrush");

            DockPanel row = new DockPanel();

            // Right buttons: About | [reserved Help slot] | Settings
            StackPanel rightBtns = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };

            Button aboutBtn = new Button
            {
                Command = vm.OpenAboutCommand,
                Margin = new Thickness(0, 0, 8, 0),
                Content = MakeIconLabel(VectorIcons.Kind.InfoCircle, 14, "TextBrush", "About", 6)
            };
            aboutBtn.SetResourceReference(StyleProperty, "FooterButtonStyle");
            AutomationProperties.SetAutomationId(aboutBtn, AutomationIds.MainAboutButton);

            Button helpBtn = new Button
            {
                Command = vm.OpenHelpCommand,
                Margin = new Thickness(0, 0, 8, 0),
                Content = MakeIconLabel(VectorIcons.Kind.Book, 14, "TextBrush", "Help", 6)
            };
            helpBtn.SetResourceReference(StyleProperty, "FooterButtonStyle");
            AutomationProperties.SetAutomationId(helpBtn, AutomationIds.MainHelpButton);
            AutomationProperties.SetName(helpBtn, "Help");

            Button settingsBtn = new Button
            {
                Command = vm.OpenSettingsCommand,
                Content = MakeIconLabel(VectorIcons.Kind.Settings, 14, "TextBrush", "Settings", 6)
            };
            settingsBtn.SetResourceReference(StyleProperty, "FooterButtonStyle");
            AutomationProperties.SetAutomationId(settingsBtn, AutomationIds.MainSettingsButton);

            rightBtns.Children.Add(aboutBtn);
            rightBtns.Children.Add(helpBtn);
            rightBtns.Children.Add(settingsBtn);
            DockPanel.SetDock(rightBtns, Dock.Right);
            row.Children.Add(rightBtns);

            // Left status dot + text
            StackPanel leftStatus = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            statusDot = new Ellipse
            {
                Width = 6,
                Height = 6,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            statusDot.SetResourceReference(Shape.FillProperty, "GreenTextBrush");

            statusTextBlock = new TextBlock
            {
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center
            };
            statusTextBlock.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            AutomationProperties.SetAutomationId(statusTextBlock, AutomationIds.MainStatusText);

            leftStatus.Children.Add(statusDot);
            leftStatus.Children.Add(statusTextBlock);
            row.Children.Add(leftStatus);

            footer.Child = row;
            return footer;
        }

        static UIElement MakeStepHeading(string num, string text)
        {
            StackPanel sp = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Height = 24
            };
            Border badge = new Border
            {
                Width = 24,
                Height = 24,
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 8, 0),
                SnapsToDevicePixels = true
            };
            badge.SetResourceReference(Border.BackgroundProperty, "RaisedBrush");
            badge.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
            TextBlock numText = new TextBlock
            {
                Text = num,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            numText.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            badge.Child = numText;

            TextBlock lbl = new TextBlock
            {
                Text = text,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            lbl.SetResourceReference(TextBlock.FontSizeProperty, "StepHeadingFontSize");
            lbl.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");

            sp.Children.Add(badge);
            sp.Children.Add(lbl);
            return sp;
        }

        static UIElement MakeIconLabel(VectorIcons.Kind kind, double iconSize, string brushKey, string label, double gap, Brush fixedBrush = null)
        {
            StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            UIElement icon = fixedBrush != null
                ? VectorIcons.Create(kind, iconSize, fixedBrush)
                : VectorIcons.CreateDynamic(kind, iconSize, brushKey);
            ((FrameworkElement)icon).Margin = new Thickness(0, 0, gap, 0);
            TextBlock tb = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(icon);
            sp.Children.Add(tb);
            return sp;
        }

        void OnViewModelPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == "BannerKind" || e.PropertyName == "BannerTitle" || e.PropertyName == "BannerSubtitle")
                SyncBanner();
            else if (e.PropertyName == "GatewayEnabled" || e.PropertyName == "GatewaySummaryText")
                SyncGateway();
            else if (e.PropertyName == "StatusText")
                SyncStatus();
            else if (e.PropertyName == "UpdateBannerVisible" || e.PropertyName == "UpdateBannerText" || e.PropertyName == "UpdateActionText")
                SyncUpdateBanner();
        }

        void OnConsoleEntriesChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            RebuildConsole();
        }

        void SyncUpdateBanner()
        {
            if (updateBannerBorder == null) return;
            updateBannerBorder.Visibility = vm.UpdateBannerVisible ? Visibility.Visible : Visibility.Collapsed;
            updateBannerText.Text = vm.UpdateBannerText ?? "";
            updateNowButton.Content = vm.UpdateActionText ?? "Update now";
        }

        void SyncBanner()
        {
            bool amber = vm.BannerKind == BannerKind.Amber;
            bannerBorder.SetResourceReference(Border.BackgroundProperty, amber ? "AmberBgBrush" : "GreenBgBrush");
            bannerBorder.SetResourceReference(Border.BorderBrushProperty, amber ? "AmberBorderBrush" : "GreenBorderBrush");
            if (amber)
            {
                bannerBorder.BorderThickness = new Thickness(4, 0, 0, 0);
                bannerBorder.Padding = new Thickness(13, 0, 17, 0);
                bannerBorder.CornerRadius = new CornerRadius(0);
            }
            else
            {
                bannerBorder.BorderThickness = new Thickness(1);
                bannerBorder.Padding = new Thickness(16, 0, 16, 0);
                bannerBorder.CornerRadius = new CornerRadius(6);
            }
            gatewayDivider.SetResourceReference(Border.BackgroundProperty, "BannerDividerBrush");
            showCurrentButton.SetResourceReference(Control.BorderBrushProperty, "ShowCurrentBorderBrush");
            if (amber)
                bannerIconHost.Content = VectorIcons.CreateFilledWarning(22, Brushes.Black);
            else
                bannerIconHost.Content = VectorIcons.CreateDynamic(VectorIcons.Kind.CheckCircle, 22, "GreenTextBrush");
            bannerTitleText.Text = vm.BannerTitle ?? "";
            bannerSubtitleText.Text = vm.BannerSubtitle ?? "";
        }

        void SyncGateway()
        {
            gatewayPanel.Visibility = vm.GatewayEnabled ? Visibility.Visible : Visibility.Collapsed;
            gatewayLinkText.Text = vm.GatewaySummaryText ?? "";
        }

        void SyncStatus()
        {
            statusTextBlock.Text = vm.StatusText ?? "Ready.";
            string lvl = vm.StatusLevel ?? "INFO";
            string dotBrush = "GreenTextBrush";
            string textBrush = "MutedTextBrush";
            if (lvl == "OK") { dotBrush = "GreenTextBrush"; textBrush = "GreenTextBrush"; }
            else if (lvl == "WARN") { dotBrush = "AmberTextBrush"; textBrush = "FooterWarnTextBrush"; }
            else if (lvl == "ERR") { dotBrush = "ConsoleErrBrush"; textBrush = "ConsoleErrBrush"; }
            statusDot.SetResourceReference(Shape.FillProperty, dotBrush);
            statusTextBlock.SetResourceReference(TextBlock.ForegroundProperty, textBrush);
        }

        void RebuildConsole()
        {
            consoleRows.Children.Clear();
            FontFamily mono = new FontFamily("Consolas");
            foreach (LogEntry entry in vm.ConsoleEntries)
            {
                if (entry.IsSeparator)
                {
                    consoleRows.Children.Add(new Border { Height = 12 });
                    continue;
                }
                string brushKey = "LogInfoBrush";
                if (entry.Level == "OK") brushKey = "LogOkBrush";
                else if (entry.Level == "WARN") brushKey = "LogWarnBrush";
                else if (entry.Level == "ERR" || entry.Level == "ERROR") brushKey = "LogErrBrush";

                Grid row = new Grid { Margin = new Thickness(0, 0, 0, 4) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(72) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                TextBlock tTime = new TextBlock { Text = entry.Timestamp, FontFamily = mono, FontSize = 13 };
                tTime.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
                Grid.SetColumn(tTime, 0);

                TextBlock tLvl = new TextBlock { Text = entry.Level, FontFamily = mono, FontSize = 13 };
                tLvl.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
                Grid.SetColumn(tLvl, 1);

                TextBlock tMsg = new TextBlock
                {
                    Text = entry.Message,
                    FontFamily = mono,
                    FontSize = 13,
                    TextWrapping = TextWrapping.Wrap
                };
                tMsg.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
                Grid.SetColumn(tMsg, 2);

                row.Children.Add(tTime);
                row.Children.Add(tLvl);
                row.Children.Add(tMsg);
                consoleRows.Children.Add(row);
            }
            consoleScroller.ScrollToEnd();
        }
    }
}
