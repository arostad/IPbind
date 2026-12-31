using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using IPbind.Wpf.Infrastructure;
using IPbind.Wpf.ViewModels;

namespace IPbind.Wpf.Views
{
    public sealed class SettingsView : UserControl
    {
        readonly SettingsViewModel vm;

        public event Action CloseRequested;

        public SettingsView(SettingsViewModel viewModel)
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
            footer.SetResourceReference(Border.BackgroundProperty, "DialogFooterBrush");
            footer.SetResourceReference(Border.BorderBrushProperty, "BorderSubtleBrush");

            StackPanel btnRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };

            Button saveBtn = new Button
            {
                Content = "Save",
                Command = vm.SaveGatewayCommand,
                Margin = new Thickness(0, 0, 8, 0)
            };
            saveBtn.SetResourceReference(StyleProperty, "DialogSecondaryButtonStyle");
            AutomationProperties.SetAutomationId(saveBtn, AutomationIds.SettingsSaveButton);

            Button closeBtn = new Button { Content = "Close" };
            closeBtn.SetResourceReference(StyleProperty, "DialogSecondaryButtonStyle");
            closeBtn.Click += delegate { if (CloseRequested != null) CloseRequested(); };
            AutomationProperties.SetAutomationId(closeBtn, AutomationIds.SettingsCloseButton);

            btnRow.Children.Add(saveBtn);
            btnRow.Children.Add(closeBtn);
            footer.Child = btnRow;
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);

            // Tabs
            TabControl tabs = new TabControl();
            tabs.SetResourceReference(StyleProperty, "ThemedTabControlStyle");
            tabs.SetBinding(TabControl.SelectedIndexProperty, new Binding("SelectedTabIndex") { Mode = BindingMode.TwoWay });
            AutomationProperties.SetAutomationId(tabs, AutomationIds.SettingsTabControl);

            TabItem generalTab = new TabItem { Header = "General", Content = BuildGeneralTab() };
            AutomationProperties.SetAutomationId(generalTab, AutomationIds.SettingsGeneralTab);
            tabs.Items.Add(generalTab);

            TabItem gatewayTab = new TabItem { Header = "Gateway", Content = BuildGatewayTab() };
            AutomationProperties.SetAutomationId(gatewayTab, AutomationIds.SettingsGatewayTab);
            tabs.Items.Add(gatewayTab);

            if (vm.IsPortable)
            {
                TabItem storageTab = new TabItem { Header = "Storage", Content = BuildStorageTab() };
                AutomationProperties.SetAutomationId(storageTab, AutomationIds.SettingsStorageTab);
                tabs.Items.Add(storageTab);
            }

            root.Children.Add(tabs);
            return root;
        }

        UIElement BuildGeneralTab()
        {
            StackPanel sp = new StackPanel { Margin = new Thickness(20) };

            // The default page must still show every General setting without clipping.
            Border themeCard = MakeCard();
            themeCard.Margin = new Thickness(0, 0, 0, 16);
            StackPanel themeInner = new StackPanel();
            themeInner.Children.Add(MakeSectionTitle("Appearance"));
            themeInner.Children.Add(MakeMutedText("Choose the app's theme. The change applies right away and is remembered for the next launch."));
            ComboBox themeCombo = new ComboBox
            {
                ItemsSource = SettingsViewModel.ThemeChoices,
                Width = 280,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 12, 0, 4)
            };
            themeCombo.SetResourceReference(StyleProperty, "ThemedComboBoxStyle");
            themeCombo.SetBinding(ComboBox.SelectedIndexProperty, new Binding("ThemeIndex")
            {
                Mode = BindingMode.TwoWay,
                UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
            });
            AutomationProperties.SetAutomationId(themeCombo, AutomationIds.SettingsThemeCombo);
            AutomationProperties.SetName(themeCombo, "Theme");
            themeInner.Children.Add(themeCombo);
            TextBlock themeStatus = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap };
            themeStatus.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            themeStatus.SetBinding(TextBlock.TextProperty, new Binding("ThemeStatus"));
            AutomationProperties.SetAutomationId(themeStatus, AutomationIds.SettingsThemeStatus);
            themeInner.Children.Add(themeStatus);
            themeCard.Child = themeInner;
            sp.Children.Add(themeCard);

            Border card = MakeCard();
            StackPanel inner = new StackPanel();
            inner.Children.Add(MakeSectionTitle("Warning popups"));
            inner.Children.Add(MakeMutedText(
                "IPbind shows safety reminders such as the DHCP reminder at launch and missing-adapter notices. " +
                "If you turned off any of these popups, you can turn them back on here."));

            Button resetBtn = new Button
            {
                Content = "Reset dismissed warning popups",
                Command = vm.ResetPopupsCommand,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 12, 0, 8)
            };
            resetBtn.SetResourceReference(StyleProperty, "SecondaryButtonStyle");
            AutomationProperties.SetAutomationId(resetBtn, AutomationIds.SettingsResetPopupsButton);
            inner.Children.Add(resetBtn);

            TextBlock status = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap };
            status.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            status.SetBinding(TextBlock.TextProperty, new Binding("ResetPopupsStatus"));
            AutomationProperties.SetAutomationId(status, AutomationIds.SettingsResetPopupsStatus);
            inner.Children.Add(status);

            card.Child = inner;
            sp.Children.Add(card);
            return sp;
        }

        UIElement BuildGatewayTab()
        {
            ScrollViewer sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            StackPanel sp = new StackPanel { Margin = new Thickness(20) };

            Border card = MakeCard();
            StackPanel inner = new StackPanel();
            inner.Children.Add(MakeSectionTitle("Optional Gateway & DNS"));
            inner.Children.Add(MakeMutedText(
                "By default IPbind doesn't add a gateway, so the added addresses only reach equipment in their own ranges, and the laptop's regular internet connection, like Wi-Fi, keeps working as usual. " +
                "Turn this on only when one bound subnet needs a gateway (added with a high route metric of 9999) and DNS servers."));

            CheckBox chkEnable = new CheckBox
            {
                Content = "Enable gateway and DNS support on Apply",
                Margin = new Thickness(0, 12, 0, 14)
            };
            chkEnable.SetResourceReference(StyleProperty, "ThemedCheckBoxStyle");
            chkEnable.SetBinding(CheckBox.IsCheckedProperty, new Binding("GatewayEnabled") { Mode = BindingMode.TwoWay });
            AutomationProperties.SetAutomationId(chkEnable, AutomationIds.SettingsGatewayEnableCheck);
            inner.Children.Add(chkEnable);

            Grid form = new Grid();
            form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(185) });
            form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i < 4; i++)
                form.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            ComboBox ipCombo = new ComboBox { Margin = new Thickness(0, 0, 0, 10) };
            ipCombo.SetResourceReference(StyleProperty, "ThemedComboBoxStyle");
            ipCombo.SetBinding(ItemsControl.ItemsSourceProperty, new Binding("AvailableIps"));
            ipCombo.SetBinding(ComboBox.SelectedItemProperty, new Binding("SelectedGatewayIp") { Mode = BindingMode.TwoWay });
            ipCombo.SetBinding(UIElement.IsEnabledProperty, new Binding("GatewayEnabled"));
            AutomationProperties.SetAutomationId(ipCombo, AutomationIds.SettingsGatewayIpCombo);
            AddFormRow(form, 0, "Attach to address", ipCombo);

            TextBox gwText = new TextBox { Margin = new Thickness(0, 0, 0, 10) };
            gwText.SetResourceReference(StyleProperty, "ThemedTextBoxStyle");
            gwText.SetBinding(TextBox.TextProperty, new Binding("GatewayAddress") { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
            gwText.SetBinding(UIElement.IsEnabledProperty, new Binding("GatewayEnabled"));
            AutomationProperties.SetAutomationId(gwText, AutomationIds.SettingsGatewayAddressText);
            AddFormRow(form, 1, "Gateway IPv4", gwText);

            TextBox dns1Text = new TextBox { Margin = new Thickness(0, 0, 0, 10) };
            dns1Text.SetResourceReference(StyleProperty, "ThemedTextBoxStyle");
            dns1Text.SetBinding(TextBox.TextProperty, new Binding("Dns1") { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
            dns1Text.SetBinding(UIElement.IsEnabledProperty, new Binding("GatewayEnabled"));
            AutomationProperties.SetAutomationId(dns1Text, AutomationIds.SettingsDns1Text);
            AddFormRow(form, 2, "Primary DNS (optional)", dns1Text);

            TextBox dns2Text = new TextBox { Margin = new Thickness(0, 0, 0, 4) };
            dns2Text.SetResourceReference(StyleProperty, "ThemedTextBoxStyle");
            dns2Text.SetBinding(TextBox.TextProperty, new Binding("Dns2") { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
            dns2Text.SetBinding(UIElement.IsEnabledProperty, new Binding("GatewayEnabled"));
            AutomationProperties.SetAutomationId(dns2Text, AutomationIds.SettingsDns2Text);
            AddFormRow(form, 3, "Secondary DNS (optional)", dns2Text);

            inner.Children.Add(form);

            inner.Children.Add(MakeMutedText(
                "DNS is adapter-wide: the DNS servers you enter apply to the whole selected adapter, including in Keep DHCP mode, " +
                "and replace the DNS servers DHCP provided until Return to DHCP. \"Attach to address\" applies only to the gateway."));

            TextBlock status = new TextBlock { FontSize = 12, Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap };
            status.SetResourceReference(TextBlock.ForegroundProperty, "GreenTextBrush");
            status.SetBinding(TextBlock.TextProperty, new Binding("GatewayStatus"));
            inner.Children.Add(status);

            card.Child = inner;
            sp.Children.Add(card);
            sv.Content = sp;
            return sv;
        }

        UIElement BuildStorageTab()
        {
            StackPanel sp = new StackPanel { Margin = new Thickness(20) };

            Border card = MakeCard();
            StackPanel inner = new StackPanel();
            inner.Children.Add(MakeSectionTitle("Portable settings storage"));
            inner.Children.Add(MakeMutedText(
                "You are running a portable copy of IPbind. Settings are stored beside the executable instead of in your installed profile."));

            TextBlock locLabel = new TextBlock
            {
                Text = "Current storage location:",
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 12, 0, 4)
            };
            locLabel.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            inner.Children.Add(locLabel);

            Border locBox = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(10, 8, 10, 8),
                SnapsToDevicePixels = true
            };
            locBox.SetResourceReference(Border.BackgroundProperty, "InputBrush");
            locBox.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
            TextBlock locText = new TextBlock
            {
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap
            };
            locText.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            locText.SetBinding(TextBlock.TextProperty, new Binding("StorageLocation"));
            AutomationProperties.SetAutomationId(locText, AutomationIds.SettingsStorageLocationText);
            locBox.Child = locText;
            inner.Children.Add(locBox);

            StackPanel actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 14, 0, 10)
            };

            Button openBtn = new Button
            {
                Command = vm.OpenStorageFolderCommand,
                Margin = new Thickness(0, 0, 8, 0),
                Content = MakeIconLabel(VectorIcons.Kind.Folder, 14, "Open folder")
            };
            openBtn.SetResourceReference(StyleProperty, "SecondaryButtonStyle");
            AutomationProperties.SetAutomationId(openBtn, AutomationIds.SettingsOpenFolderButton);

            Button importBtn = new Button
            {
                Content = "Import from installed",
                Command = vm.ImportInstalledCommand,
                Margin = new Thickness(0, 0, 8, 0)
            };
            importBtn.SetResourceReference(StyleProperty, "PrimaryButtonStyle");
            AutomationProperties.SetAutomationId(importBtn, AutomationIds.SettingsImportInstalledButton);

            Button resetBtn = new Button
            {
                Content = "Reset portable settings",
                Command = vm.ResetStorageCommand
            };
            resetBtn.SetResourceReference(StyleProperty, "SecondaryButtonStyle");
            AutomationProperties.SetAutomationId(resetBtn, AutomationIds.SettingsResetStorageButton);

            actions.Children.Add(openBtn);
            actions.Children.Add(importBtn);
            actions.Children.Add(resetBtn);
            inner.Children.Add(actions);

            TextBlock status = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap };
            status.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            status.SetBinding(TextBlock.TextProperty, new Binding("StorageStatus"));
            AutomationProperties.SetAutomationId(status, AutomationIds.SettingsStorageStatusText);
            inner.Children.Add(status);

            card.Child = inner;
            sp.Children.Add(card);
            return sp;
        }

        static Border MakeCard()
        {
            Border b = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(16),
                SnapsToDevicePixels = true
            };
            b.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
            b.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
            return b;
        }

        static TextBlock MakeSectionTitle(string text)
        {
            TextBlock tb = new TextBlock
            {
                Text = text,
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 6)
            };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            return tb;
        }

        static TextBlock MakeMutedText(string text)
        {
            TextBlock tb = new TextBlock
            {
                Text = text,
                FontSize = 13,
                LineHeight = 19,
                TextWrapping = TextWrapping.Wrap
            };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            return tb;
        }

        static void AddFormRow(Grid grid, int row, string label, UIElement input)
        {
            TextBlock lbl = new TextBlock
            {
                Text = label,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 10)
            };
            lbl.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            Grid.SetRow(lbl, row);
            Grid.SetColumn(lbl, 0);
            Grid.SetRow(input, row);
            Grid.SetColumn(input, 1);
            grid.Children.Add(lbl);
            grid.Children.Add(input);
        }

        static UIElement MakeIconLabel(VectorIcons.Kind kind, double size, string label)
        {
            StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            UIElement icon = VectorIcons.CreateDynamic(kind, size, "TextBrush");
            ((FrameworkElement)icon).Margin = new Thickness(0, 0, 6, 0);
            sp.Children.Add(icon);
            sp.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            return sp;
        }
    }

    public sealed class SettingsWindow : Window
    {
        public const double DefaultWidth = 600;
        public const double DefaultHeight = 600;
        public SettingsWindow(SettingsViewModel viewModel, AppTheme theme)
        {
            Title = "Settings - " + BuildInfo.AppName;
            Width = DefaultWidth;
            Height = DefaultHeight;
            MinWidth = 520;
            MinHeight = 560;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = ResizeMode.NoResize;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;

            ThemeManager.ApplyTheme(Resources, theme);
            ThemeManager.AttachWindow(this, theme);
            ThemeManager.ApplyEmbeddedIcon(this);
            SetResourceReference(BackgroundProperty, "BgBrush");

            SettingsView view = new SettingsView(viewModel);
            view.CloseRequested += delegate { Close(); };
            Content = view;
            SourceInitialized += delegate { ThemeManager.ApplyTitleBarTheme(this, ThemeManager.GetWindowTheme(this)); };
        }
    }
}
