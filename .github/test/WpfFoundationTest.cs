using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using IPbind.Wpf.Infrastructure;
using IPbind.Wpf.Services;
using IPbind.Wpf.ViewModels;
using IPbind.Wpf.Views;

namespace IPbindTest
{
    public static class WpfFoundationTest
    {
        static int passed;
        static int failed;

        static void Assert(bool cond, string name)
        {
            if (cond) { passed++; Console.WriteLine("PASS " + name); }
            else { failed++; Console.WriteLine("FAIL " + name); }
        }

        [STAThread]
        public static int Main(string[] args)
        {
            string snapDir = null;
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], "--snapshots", StringComparison.OrdinalIgnoreCase))
                    snapDir = args[i + 1];
            }

            TestEmbeddedXamlThemes();
            TestViewModelWorkflow();
            TestAutomationIdsPresent();

            if (!string.IsNullOrEmpty(snapDir))
            {
                GenerateSnapshots(snapDir);
            }

            Console.WriteLine("SUMMARY: " + passed + " passed, " + failed + " failed.");
            return failed == 0 ? 0 : 1;
        }

        static void TestEmbeddedXamlThemes()
        {
            ResourceDictionary dark = ThemeManager.LoadEmbeddedDictionary(ThemeManager.DarkResourceName);
            ResourceDictionary light = ThemeManager.LoadEmbeddedDictionary(ThemeManager.LightResourceName);
            ResourceDictionary styles = ThemeManager.LoadEmbeddedDictionary(ThemeManager.StylesResourceName);

            Assert(dark != null && dark.Contains("AccentBrush"), "ThemeDark.xaml loads and defines AccentBrush");
            Assert(light != null && light.Contains("AccentBrush"), "ThemeLight.xaml loads and defines AccentBrush");
            Assert(styles != null && styles.Contains("ReturnButtonStyle"), "Styles.xaml loads and defines ReturnButtonStyle");

            SolidColorBrush darkAccent = (SolidColorBrush)dark["AccentBrush"];
            SolidColorBrush lightAccent = (SolidColorBrush)light["AccentBrush"];
            Color expected = Color.FromRgb(25, 90, 160);
            Assert(darkAccent.Color == expected, "Dark accent color is #195AA0");
            Assert(lightAccent.Color == expected, "Light accent color is #195AA0");

            SolidColorBrush darkLink = (SolidColorBrush)dark["AccentTextBrush"];
            Assert(darkLink.Color == Color.FromRgb(0x6F, 0xA8, 0xE0), "Dark link tint is #6FA8E0");
        }

        static void TestViewModelWorkflow()
        {
            FakeNetworkService fake = new FakeNetworkService(true);
            MainWindowViewModel vm = new MainWindowViewModel(fake, () => "19:12:30");
            vm.Initialize();

            Assert(vm.Adapters.Count == 1, "Wired-only initial adapter list has 1 adapter");
            Assert(vm.SelectedAdapter != null && vm.SelectedAdapter.Name == "Onboard Ethernet", "Remembered adapter selected");
            Assert(vm.BannerKind == BannerKind.Green, "Initial banner is green");
            Assert(vm.GatewayEnabled && vm.GatewaySummaryText.Contains("192.168.1.1"), "Gateway banner link visible when enabled");
            Assert(vm.KeepDhcp, "Keep DHCP defaults to on");

            // Show all adapters
            vm.ShowAllAdapters = true;
            Assert(vm.Adapters.Count == 2, "ShowAllAdapters=true reveals VPN adapter");
            vm.ShowAllAdapters = false;
            Assert(vm.Adapters.Count == 1, "ShowAllAdapters=false returns to wired-only");

            // Show current
            int beforeShow = vm.ConsoleEntries.Count;
            vm.ShowCurrentCommand.Execute(null);
            Assert(vm.ConsoleEntries.Count > beforeShow + 4, "ShowCurrent logs adapter IPv4 config");

            // Save list & Restore defaults
            vm.IpListText = "10.0.0.10/24\r\n10.0.0.11/24";
            vm.SaveListCommand.Execute(null);
            Assert(vm.ConsoleEntries[vm.ConsoleEntries.Count - 1].Level == "OK", "SaveList logs OK");
            vm.RestoreDefaultsCommand.Execute(null);
            Assert(vm.IpListText.Contains("192.168.1.98/24"), "RestoreDefaults restores default CIDR list");

            // Apply -> Amber banner; Return -> Green banner
            vm.ApplyCommand.Execute(null);
            Assert(vm.BannerKind == BannerKind.Amber, "Apply transitions banner to Amber");
            vm.ReturnToDhcpCommand.Execute(null);
            Assert(vm.BannerKind == BannerKind.Green, "ReturnToDhcp transitions banner back to Green");

            // CIDR link stub fires event
            bool cidrClicked = false;
            vm.CidrHelpRequested += () => cidrClicked = true;
            vm.OpenCidrHelpCommand.Execute(null);
            Assert(cidrClicked, "CIDR hyperlink invokes CidrHelpRequested");

            // Gateway disabled hides link
            fake.SetGatewayEnabled(false);
            vm.RefreshGatewaySummary();
            Assert(!vm.GatewayEnabled && vm.GatewaySummaryText == "", "Gateway link hidden when gateway support is off");

            // Clear console
            vm.ClearConsoleCommand.Execute(null);
            Assert(vm.ConsoleEntries.Count == 0, "ClearConsole empties log");
        }

        static void TestAutomationIdsPresent()
        {
            FakeNetworkService fake = new FakeNetworkService(true);
            MainWindowViewModel vm = new MainWindowViewModel(fake, () => "19:12:30");
            vm.Initialize();

            MainWindowView view = new MainWindowView(vm);
            ThemeManager.ApplyTheme(view.Resources, AppTheme.Dark);
            view.Measure(new Size(1120, 684));
            view.Arrange(new Rect(0, 0, 1120, 684));
            view.UpdateLayout();

            HashSet<string> found = new HashSet<string>(StringComparer.Ordinal);
            CollectAutomationIds(view, found);

            string[] required = new string[]
            {
                AutomationIds.MainBanner,
                AutomationIds.MainBannerTitle,
                AutomationIds.MainBannerSubtitle,
                AutomationIds.MainGatewayLink,
                AutomationIds.MainShowCurrentButton,
                AutomationIds.MainAdapterCombo,
                AutomationIds.MainRefreshButton,
                AutomationIds.MainShowAllAdaptersCheck,
                AutomationIds.MainKeepDhcpCheck,
                AutomationIds.MainCidrHelpLink,
                AutomationIds.MainIpListTextBox,
                AutomationIds.MainSaveListButton,
                AutomationIds.MainRestoreDefaultsButton,
                AutomationIds.MainApplyButton,
                AutomationIds.MainReturnToDhcpButton,
                AutomationIds.MainConsoleOutput,
                AutomationIds.MainClearConsoleButton,
                AutomationIds.MainStatusText,
                AutomationIds.MainAboutButton,
                AutomationIds.MainHelpButtonSlot,
                AutomationIds.MainSettingsButton
            };

            foreach (string id in required)
            {
                Assert(found.Contains(id), "AutomationId present: " + id);
            }
        }

        static void CollectAutomationIds(DependencyObject obj, HashSet<string> ids)
        {
            if (obj == null) return;
            string id = AutomationProperties.GetAutomationId(obj);
            if (!string.IsNullOrEmpty(id)) ids.Add(id);

            TextBlock tb = obj as TextBlock;
            if (tb != null)
            {
                foreach (Inline inl in tb.Inlines) CollectAutomationIds(inl, ids);
            }

            if (!(obj is Visual)) return;
            int count = VisualTreeHelper.GetChildrenCount(obj);
            for (int i = 0; i < count; i++)
                CollectAutomationIds(VisualTreeHelper.GetChild(obj, i), ids);
        }

        static void GenerateSnapshots(string outDir)
        {
            Directory.CreateDirectory(outDir);

            RenderSnapshot(outDir, "main-dark-100.png", AppTheme.Dark, 100);
            RenderSnapshot(outDir, "main-dark-175.png", AppTheme.Dark, 175);
            RenderSnapshot(outDir, "main-dark-225.png", AppTheme.Dark, 225);
            RenderSnapshot(outDir, "main-light-100.png", AppTheme.Light, 100);
        }

        static void RenderSnapshot(string outDir, string fileName, AppTheme theme, int dpiPercent)
        {
            FakeNetworkService fake = new FakeNetworkService(true);
            int tick = 0;
            string[] times = new string[] { "19:12:30", "19:12:30", "19:12:30", "19:12:42", "19:12:42", "19:12:42", "19:12:42", "19:12:42", "19:12:42", "19:13:05", "19:13:06", "19:13:06" };
            Func<string> clk = () => times[Math.Min(tick++, times.Length - 1)];

            MainWindowViewModel vm = new MainWindowViewModel(fake, clk);
            vm.Initialize();
            vm.ShowCurrentCommand.Execute(null);
            vm.SaveListCommand.Execute(null);
            vm.AppendLog("Gateway support on (remembered).", "INFO");
            vm.AppendLog("Gateway: 192.168.1.1. DNS servers will be set on Apply.", "INFO");

            // Frame with dark title bar (matches C-dark.png 1120x720)
            Grid frame = new Grid { Width = 1120, Height = 720, UseLayoutRounding = true, SnapsToDevicePixels = true };
            ThemeManager.ApplyTheme(frame.Resources, theme);
            frame.RowDefinitions.Add(new RowDefinition { Height = new GridLength(36) });
            frame.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            Border titleBar = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x18, 0x19, 0x1A)),
                Padding = new Thickness(16, 0, 16, 0)
            };
            TextBlock tbTitle = new TextBlock
            {
                Text = vm.WindowTitle,
                Foreground = new SolidColorBrush(Color.FromRgb(0xF1, 0xF1, 0xEF)),
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center
            };
            titleBar.Child = tbTitle;
            Grid.SetRow(titleBar, 0);
            frame.Children.Add(titleBar);

            MainWindowView view = new MainWindowView(vm);
            Grid.SetRow(view, 1);
            frame.Children.Add(view);

            double scale = dpiPercent / 100.0;
            double dpi = 96.0 * scale;
            int pxW = (int)Math.Round(1120 * scale);
            int pxH = (int)Math.Round(720 * scale);

            frame.Measure(new Size(1120, 720));
            frame.Arrange(new Rect(0, 0, 1120, 720));
            frame.UpdateLayout();

            RenderTargetBitmap rtb = new RenderTargetBitmap(pxW, pxH, dpi, dpi, PixelFormats.Pbgra32);
            rtb.Render(frame);

            string fullPath = Path.Combine(outDir, fileName);
            PngBitmapEncoder enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using (FileStream fs = File.Create(fullPath)) enc.Save(fs);

            Assert(File.Exists(fullPath) && new FileInfo(fullPath).Length > 10000,
                "Snapshot rendered: " + fileName + " (" + pxW + "x" + pxH + ")");
        }
    }
}
