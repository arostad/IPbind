using System.Windows.Media.TextFormatting;
using System.Windows.Controls.Primitives;
using IPbind;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using IPbind.Wpf.Infrastructure;
using IPbind.Wpf.Services;
using IPbind.Wpf.ViewModels;
using IPbind.Wpf.Views;
using IPbind.Wpf.Views.Dialogs;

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
            if (args.Length >= 2 && string.Equals(args[0], "--render-dark-baselines-96", StringComparison.OrdinalIgnoreCase))
            {
                SetThreadDpiAwarenessContext(new IntPtr(-1));
                string childOut = args[1];
                Directory.CreateDirectory(childOut);
                RenderFramed(childOut, "baseline-startup-dark-175.png", BuildInfo.AppName + " - Before you start", new DhcpReminderView(), 640, 760, AppTheme.Dark, 175, false);
                DisconnectedInterfaceDialogWindow childDw = new DisconnectedInterfaceDialogWindow("The interface 'Test-LAN' is currently 'Down', not connected.", AppTheme.Dark);
                UIElement childContent = childDw.Content as UIElement;
                childDw.Content = null;
                RenderFramed(childOut, "baseline-disconnected-dark-175.png", BuildInfo.AppName + " - Interface not connected", childContent, 560, 420, AppTheme.Dark, 175, false);
                return 0;
            }
            string snapDir = null;
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], "--snapshots", StringComparison.OrdinalIgnoreCase))
                    snapDir = args[i + 1];
            }

            TestEmbeddedXamlThemes();
            TestViewModelWorkflow();
            TestCidrMath();
            TestHelpAndPdfExport(snapDir);
            TestHelpPdfMatchesView(snapDir);
            TestReminderCardInkCenter(snapDir);
            TestWarningStyleD();
            TestDarkWarningBaselineAndPdfLayout(snapDir);
            TestRiskIconCentering();
            TestRiskIconCenteringInWindow();
            TestWarningDialogsSameStructure();
            TestSettingsViewModel();
            TestAboutViewModel();
            TestAllAutomationIdsPresent();
            TestAboutDeferredPrivacyPrompt();
            TestHeadlessEngineBridge();
            TestPart1AuditFixes();
            TestLaunchUpdateBannerReachesView();
            TestDisconnectedInterfaceDialog();
            TestStartupErrorFallsBackToMessageBox();
            TestThemeSettings();
            TestDeltaAuditFixes();
            TestVisualTreeLayoutAudit();
            TestDesignSpecAudit();
            TestStage2Checks();
            TestAboutSymmetry();
            TestAboutPrivacyExactText();
            TestStartupWarningMatchesProd();
            TestMainFooterHelpButton();
            TestNoticeDialogMatchesProd();
            TestStage7ProdGaps();
            TestStage8IconsAndFooters();
            TestStage9ProdGaps();
            TestStage10ButtonsAndGold();
            TestStage10BetaIconGold();
            TestHelpWhatSection();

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
            Assert(styles != null && styles.Contains("ReturnButtonStyle") && styles.Contains("ThemedTabControlStyle"), "Styles.xaml loads with all templates");

            Color expected = Color.FromRgb(25, 90, 160);
            Assert(((SolidColorBrush)dark["AccentBrush"]).Color == expected, "Dark accent color is #195AA0");
            Assert(((SolidColorBrush)light["AccentBrush"]).Color == expected, "Light accent color is #195AA0");
            Assert(((SolidColorBrush)dark["AccentTextBrush"]).Color == Color.FromRgb(0x6F, 0xA8, 0xE0), "Dark link tint is #6FA8E0");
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

            vm.ShowAllAdapters = true;
            Assert(vm.Adapters.Count == 2, "ShowAllAdapters=true reveals VPN adapter");
            vm.ShowAllAdapters = false;
            Assert(vm.Adapters.Count == 1, "ShowAllAdapters=false returns to wired-only");

            int beforeShow = vm.ConsoleEntries.Count;
            vm.ShowCurrentCommand.Execute(null);
            Assert(vm.ConsoleEntries.Count > beforeShow + 4, "ShowCurrent logs adapter IPv4 config");

            vm.IpListText = "10.0.0.10/24\r\n10.0.0.11/24";
            vm.SaveListCommand.Execute(null);
            Assert(vm.ConsoleEntries[vm.ConsoleEntries.Count - 1].Level == "OK", "SaveList logs OK");
            vm.RestoreDefaultsCommand.Execute(null);
            Assert(vm.IpListText.Contains("192.168.1.98/24"), "RestoreDefaults restores default CIDR list");

            vm.ApplyCommand.Execute(null);
            Assert(vm.BannerKind == BannerKind.Amber, "Apply transitions banner to Amber");
            Assert(vm.StatusText == "OK - Static IPs applied" && vm.StatusLevel == "OK", "StatusText reflects Apply OK");
            vm.ReturnToDhcpCommand.Execute(null);
            Assert(vm.BannerKind == BannerKind.Green, "ReturnToDhcp transitions banner back to Green");
            Assert(vm.StatusText == "OK - Returned to DHCP" && vm.StatusLevel == "OK", "StatusText reflects ReturnToDhcp OK");

            bool cidrClicked = false;
            vm.CidrHelpRequested += () => cidrClicked = true;
            vm.OpenCidrHelpCommand.Execute(null);
            Assert(cidrClicked, "CIDR hyperlink invokes CidrHelpRequested");

            fake.SetGatewayEnabled(false);
            vm.RefreshGatewaySummary();
            Assert(!vm.GatewayEnabled && vm.GatewaySummaryText == "", "Gateway link hidden when gateway support is off");

            vm.ClearConsoleCommand.Execute(null);
            Assert(vm.ConsoleEntries.Count == 0, "ClearConsole empties log");
            Assert(vm.StatusText == "Ready." && vm.StatusLevel == "INFO", "ClearConsole resets status to Ready.");
        }

        static void TestCidrMath()
        {
            IList<CidrRow> rows = CidrReference.BuildTable();
            Assert(rows.Count == 33, "CIDR table has 33 rows (/0 to /32)");

            // /0 edge case
            Assert(rows[0].Prefix == 0 && rows[0].SubnetMask == "0.0.0.0" && rows[0].AddressCount == 4294967296UL && rows[0].WildcardMask == "255.255.255.255",
                "CIDR /0 math exact (0.0.0.0, 4,294,967,296, 255.255.255.255)");
            // /8
            Assert(rows[8].SubnetMask == "255.0.0.0" && rows[8].AddressCount == 16777216UL && rows[8].WildcardMask == "0.255.255.255",
                "CIDR /8 math exact");
            // /16
            Assert(rows[16].SubnetMask == "255.255.0.0" && rows[16].AddressCount == 65536UL && rows[16].WildcardMask == "0.0.255.255",
                "CIDR /16 math exact");
            // /24
            Assert(rows[24].SubnetMask == "255.255.255.0" && rows[24].AddressCount == 256UL && rows[24].WildcardMask == "0.0.0.255",
                "CIDR /24 math exact");
            // /31 edge case
            Assert(rows[31].SubnetMask == "255.255.255.254" && rows[31].AddressCount == 2UL && rows[31].WildcardMask == "0.0.0.1",
                "CIDR /31 math exact (255.255.255.254, 2, 0.0.0.1)");
            // /32 edge case
            Assert(rows[32].SubnetMask == "255.255.255.255" && rows[32].AddressCount == 1UL && rows[32].WildcardMask == "0.0.0.0",
                "CIDR /32 math exact (255.255.255.255, 1, 0.0.0.0)");

            IList<PrivateRangeRow> priv = CidrReference.BuildPrivateRanges();
            Assert(priv.Count == 4 && priv[0].Cidr == "10.0.0.0/8" && priv[1].Cidr == "172.16.0.0/12" && priv[2].Cidr == "192.168.0.0/16" && priv[3].Cidr == "127.0.0.0/8",
                "Private ranges + localhost present");

            IList<LastOctetBinaryRow> bin = CidrReference.BuildLastOctetBinaryTable();
            Assert(bin.Count == 9 && bin[0].Prefix == 24 && bin[0].BinaryMask == "00000000" && bin[8].Prefix == 32 && bin[8].BinaryMask == "11111111" && bin[8].DecimalMask == 255,
                "Last-octet binary table /24 to /32 exact");
        }


        static void TestHelpWhatSection()
        {
            IList<HelpTopic> topics = HelpTopicRegistry.CreateAll();
            Assert(topics.Count >= 2 && topics[0].Id == HelpTopicRegistry.WhatTopicId,
                "What is this app actually doing? is the first Help topic");
            Assert(topics[0].NavTitle == "What is this app actually doing?",
                "First Help topic nav title is What is this app actually doing?");

            string whatSrc = ReadRepoFile("wpf/Services/HelpContent.cs");
            string[] required = new string[] {
                "The addresses in the list are given to YOUR laptop, not to the equipment.",
                "so the laptop gets one address in each range at the same time.",
                "Return to DHCP gives those houses back and moves the laptop home to its usual neighborhood",
                "Devices can only talk directly to neighbors on the same street.",
                "What DHCP is",
                "That’s the gap IPbind fills.",
                "nobody answers. Windows then gives itself a placeholder 169.254.x.x address",
                "you never have to set your computer’s IP address by hand.",
                "using Windows’ built-in netsh tool.",
                "Apply Static IPs adds every address in the ‘IP addresses to bind’ list to the network adapter you selected, using Windows’ built-in netsh tool. With Keep DHCP on (the default on Windows 10 version 1703 and later), those addresses sit alongside any address DHCP already gave the adapter. With Keep DHCP off, the listed addresses replace it. IPbind doesn’t add a gateway, so these addresses only reach equipment in their own ranges, and your laptop’s regular internet connection, like Wi-Fi, keeps working as usual.",
                "Advanced: Gateway support (optional)",
                "Most people never need this. If you’re just reaching equipment, you can skip this section.",
                "IPbind never uploads your address list or adapter choices."
            };
            foreach (string phrase in required)
                Assert(whatSrc.Contains(phrase), "Help section contains: " + phrase);
            Assert(!whatSrc.Contains("Devices talk directly only to neighbors on the same street.") && !whatSrc.Contains("Return to DHCP moves the laptop back to its normal home."),
                "Old street-analogy ending is gone");

            foreach (string copyFile in new string[] { "wpf/Services/HelpContent.cs", "wpf/Views/SettingsView.cs", "README.md" })
            {
                string copy = ReadRepoFile(copyFile);
                Assert(!copy.Contains("toward the equipment network") && !copy.Contains("adds no route to the internet"),
                    "Gateway copy avoids traffic-toward-equipment wording in " + copyFile);
                Assert(copy.Contains("only reach equipment in their own ranges"),
                    "Gateway copy says the addresses reach equipment in their own ranges in " + copyFile);
            }
            string releaseWorkflow = ReadRepoFile(".github/workflows/beta.yml");
            string[] notes167 = new string[] {
                "Beta now uses a new WPF interface (Layout C)",
                "added a Settings window with General",
                "portable copies now store settings in a .settings.ini file",
                "added a built-in Help window with a CIDR Notation & Subnet Reference topic",
                "wired launch and manual in-app update checks in the WPF UI",
                "fixed mixed-DPI window scaling and clipping"
            };
            foreach (string note in notes167)
                Assert(releaseWorkflow.Contains("- New in 2.3.167b: " + note),
                    "2.3.167b release note is pinned to its version: " + note);
            Assert(!releaseWorkflow.Contains("New in ${VERSION}"),
                "Beta release notes do not use a version placeholder that relabels historical bullets");

            foreach (string dnsFile in new string[] { "wpf/Views/SettingsView.cs", "wpf/Services/HelpContent.cs", "README.md" })
            {
                string dnsCopy = ReadRepoFile(dnsFile);
                Assert(!dnsCopy.Contains("and replaces the DNS servers"),
                    "DNS sentence uses plural verb agreement in " + dnsFile);
                if (dnsFile != "wpf/Services/HelpTopics.cs")
                    Assert(dnsCopy.Contains("and replace the DNS servers DHCP provided") || dnsCopy.Contains("replacing the ones DHCP provided"),
                        "DNS sentence says entered DNS servers replace DHCP DNS in " + dnsFile);
            }

            string main = ReadRepoFile("wpf/Views/MainWindow.cs");
            Assert(main.Contains("HelpRequested += delegate { Dispatcher.BeginInvoke(new Action(delegate { OpenHelp(HelpTopicRegistry.WhatTopicId);"),
                "Footer Help opens the What is this app actually doing? topic");
            Assert(main.Contains("OpenHelp(HelpTopicRegistry.CidrTopicId)"),
                "CIDR link still opens the CIDR topic");

            AppTheme[] themes = new AppTheme[] { AppTheme.Dark, AppTheme.Light };
            int[] dpis = new int[] { 100, 150, 175 };
            foreach (AppTheme theme in themes)
            {
                foreach (int dpi in dpis)
                {
                    HelpViewModel hvm = new HelpViewModel(HelpTopicRegistry.WhatTopicId);
                    HelpView help = new HelpView(hvm);
                    ThemeManager.ApplyTheme(help.Resources, theme);
                    LayoutControl(help, 980, 644);
                    HashSet<string> ids = CollectIds(help);
                    string tag = theme + "@" + dpi + "%";
                    Assert(ids.Contains("Help.WhatSection"), "What section present " + tag);
                    Assert(ids.Contains("Help.WhatDiagram"), "What diagram AutomationId present " + tag);
                    Assert(ids.Contains("Help.WhatLegend"), "Centered legend present " + tag);
                    Assert(ids.Contains("Help.Topic.what") && ids.Contains("Help.Topic.cidr"),
                        "Help navigation lists both topics " + tag);

                    FrameworkElement diagram = FindByAutomationId(help, "Help.WhatDiagram");
                    FrameworkElement section = FindByAutomationId(help, "Help.WhatSection");
                    Assert(diagram != null && diagram.ActualWidth > 200 && diagram.ActualHeight > 120,
                        "Diagram has a rendered size " + tag);
                    if (diagram != null && section != null)
                    {
                        Assert(diagram.ActualWidth <= section.ActualWidth + 1.0,
                            "Diagram fits the section width " + tag + " (" + diagram.ActualWidth.ToString("F1") + " <= " + section.ActualWidth.ToString("F1") + ")");
                        Point at = diagram.TransformToAncestor(help).Transform(new Point(0, 0));
                        Assert(at.X >= -0.5 && at.X + diagram.ActualWidth <= help.ActualWidth + 0.5,
                            "Diagram is not clipped horizontally " + tag);
                        AssertDiagramLabelsDoNotOverlap(diagram, tag);
                    }
                    ScrollViewer sv = FindByAutomationId(help, AutomationIds.HelpContentScroll) as ScrollViewer;
                    if (sv != null)
                        Assert(sv.ExtentWidth <= sv.ViewportWidth + 1.0,
                            "What section does not scroll sideways " + tag);

                    TextBlock title = FindByAutomationId(help, AutomationIds.HelpTopicTitle) as TextBlock;
                    Assert(title != null && title.Text == "What is this app actually doing?",
                        "What topic is reachable and titled " + tag);
                }
            }
        }


        static void AssertDiagramLabelsDoNotOverlap(FrameworkElement diagram, string tag)
        {
            List<FrameworkElement> items = new List<FrameworkElement>();
            CollectDiagramLabels(diagram, items);
            int names = 0, ips = 0;
            foreach (FrameworkElement el in items)
            {
                string id = AutomationProperties.GetAutomationId(el);
                if (id == "Help.WhatDeviceName") names++;
                if (id == "Help.WhatDeviceIp") ips++;
            }
            Assert(names == 5 && ips == 5, "Diagram has five device names and five device IPs " + tag + " (names=" + names + ", ips=" + ips + ")");
            for (int i = 0; i < items.Count; i++)
            {
                Rect a = items[i].TransformToAncestor(diagram).TransformBounds(new Rect(0, 0, items[i].ActualWidth, items[i].ActualHeight));
                Assert(a.Left >= -0.5 && a.Top >= -0.5 && a.Right <= diagram.ActualWidth + 0.5 && a.Bottom <= diagram.ActualHeight + 0.5,
                    "Diagram label stays inside the drawing " + tag + " " + AutomationProperties.GetAutomationId(items[i]));
                TextBlock tb = items[i] as TextBlock;
                if (tb != null)
                    Assert(tb.ActualWidth + 0.5 >= tb.DesiredSize.Width || tb.TextWrapping != TextWrapping.NoWrap,
                        "Device name is not clipped " + tag + " " + tb.Text);
                for (int j = i + 1; j < items.Count; j++)
                {
                    Rect b = items[j].TransformToAncestor(diagram).TransformBounds(new Rect(0, 0, items[j].ActualWidth, items[j].ActualHeight));
                    Rect hit = Rect.Intersect(a, b);
                    bool overlap = !hit.IsEmpty && hit.Width > 0.6 && hit.Height > 0.6;
                    Assert(!overlap, "Diagram labels do not overlap " + tag + " " + LabelText(items[i]) + " / " + LabelText(items[j]));
                }
            }
        }

        static string LabelText(FrameworkElement el)
        {
            TextBlock tb = el as TextBlock;
            if (tb != null) return tb.Text;
            Border b = el as Border;
            TextBlock inner = b == null ? null : b.Child as TextBlock;
            return inner == null ? AutomationProperties.GetAutomationId(el) : inner.Text;
        }

        static void CollectDiagramLabels(DependencyObject root, List<FrameworkElement> items)
        {
            int n = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(root, i);
                FrameworkElement fe = child as FrameworkElement;
                if (fe != null)
                {
                    string id = AutomationProperties.GetAutomationId(fe);
                    if (id == "Help.WhatDeviceName" || id == "Help.WhatDeviceIp") items.Add(fe);
                }
                CollectDiagramLabels(child, items);
            }
        }

        static FrameworkElement FindByAutomationId(DependencyObject root, string id)
        {
            if (root == null) return null;
            FrameworkElement fe = root as FrameworkElement;
            if (fe != null && AutomationProperties.GetAutomationId(fe) == id) return fe;
            int n = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                FrameworkElement hit = FindByAutomationId(VisualTreeHelper.GetChild(root, i), id);
                if (hit != null) return hit;
            }
            return null;
        }


        static void TestHelpPdfMatchesView(string snapDir)
        {
            string outDir = string.IsNullOrEmpty(snapDir)
                ? System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(WpfFoundationTest).Assembly.Location), "help-pdf")
                : snapDir;
            Directory.CreateDirectory(outDir);

            foreach (HelpTopic topic in HelpTopicRegistry.CreateAll())
            {
                HelpViewModel vm = new HelpViewModel(topic.Id);
                HelpView view = new HelpView(vm);
                view.Measure(new Size(980, 1400));
                view.Arrange(new Rect(0, 0, 980, 1400));
                view.UpdateLayout();

                List<string> expected = new List<string>();
                DependencyObject content = FindByAutomationId<DependencyObject>(view, AutomationIds.HelpContentScroll);
                CollectHelpText(content ?? view, expected);
                byte[] pdf = topic.BuildPdfBytes();
                string pdfPath = System.IO.Path.Combine(outDir, "help-" + topic.Id + ".pdf");
                File.WriteAllBytes(pdfPath, pdf);
                string extracted = ExtractPdfText(pdf);
                string normPdf = NormalizeHelpText(extracted);

                int cursor = 0;
                int missing = 0;
                foreach (string item in expected)
                {
                    string needle = NormalizeHelpText(item);
                    if (needle.Length == 0) continue;
                    int at = normPdf.IndexOf(needle, cursor, StringComparison.Ordinal);
                    if (at < 0)
                    {
                        missing++;
                        Console.WriteLine("FAIL Help PDF '" + topic.Id + "' missing or out of order: " + item);
                    }
                    else cursor = at + needle.Length;
                }
                Assert(expected.Count > 0, "Help view '" + topic.Id + "' exposes topic text");
                Assert(missing == 0, "Help PDF '" + topic.Id + "' contains every Help view heading and paragraph in order (" + expected.Count + " strings, " + missing + " missing)");

                if (topic.Id == HelpTopicRegistry.WhatTopicId)
                {
                    string raw = Encoding.ASCII.GetString(pdf);
                    Assert(raw.Contains("10.10.10.98") && raw.Contains("192.168.1.98") && raw.Contains("192.168.0.98"),
                        "What PDF draws the laptop branch addresses");
                    Assert(raw.Contains("Signal Controller") && raw.Contains("Xing Controller") && raw.Contains("Operator Panel") && raw.Contains("VFD") && raw.Contains("PLC"),
                        "What PDF draws the equipment names");
                    Assert(raw.Contains(" re f"), "What PDF uses filled header bands");
                }
            }
        }

        static void CollectHelpText(DependencyObject root, List<string> into)
        {
            if (root is HelpNetworkDiagram) return;
            TextBlock tb = root as TextBlock;
            if (tb != null && !string.IsNullOrWhiteSpace(tb.Text))
                into.Add(tb.Text);
            int n = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
                CollectHelpText(VisualTreeHelper.GetChild(root, i), into);
        }

        static string NormalizeHelpText(string s)
        {
            if (s == null) return "";
            StringBuilder sb = new StringBuilder();
            bool space = false;
            foreach (char ch in s)
            {
                char c = ch;
                if (c == '\u2018' || c == '\u2019') c = '\'';
                if (c == '\u201C' || c == '\u201D') c = '"';
                if (char.IsWhiteSpace(c))
                {
                    space = true;
                    continue;
                }
                if (space && sb.Length > 0) sb.Append(' ');
                space = false;
                sb.Append(c);
            }
            return sb.ToString();
        }

        static string ExtractPdfText(byte[] pdf)
        {
            string ascii = Encoding.ASCII.GetString(pdf);
            StringBuilder sb = new StringBuilder();
            System.Text.RegularExpressions.MatchCollection ms =
                System.Text.RegularExpressions.Regex.Matches(ascii, @"\((?:\\.|[^\\)])*\)\s*Tj");
            foreach (System.Text.RegularExpressions.Match m in ms)
            {
                string lit = m.Value;
                int end = lit.LastIndexOf(')');
                string body = lit.Substring(1, end - 1);
                StringBuilder one = new StringBuilder();
                for (int i = 0; i < body.Length; i++)
                {
                    if (body[i] == '\\' && i + 1 < body.Length)
                    {
                        if (body[i + 1] >= '0' && body[i + 1] <= '7')
                        {
                            int oct = 0, n = 0;
                            while (n < 3 && i + 1 < body.Length && body[i + 1] >= '0' && body[i + 1] <= '7') { oct = oct * 8 + (body[i + 1] - '0'); i++; n++; }
                            if (oct == 0x91) one.Append('\u2018');
                            else if (oct == 0x92) one.Append('\u2019');
                            else if (oct == 0x93) one.Append('\u201C');
                            else if (oct == 0x94) one.Append('\u201D');
                            else one.Append((char)oct);
                        }
                        else { one.Append(body[i + 1]); i++; }
                    }
                    else one.Append(body[i]);
                }
                sb.Append(one.ToString());
                sb.Append(' ');
            }
            return sb.ToString();
        }

        static void TestHelpAndPdfExport(string snapDir)
        {
            IList<HelpTopic> topics = HelpTopicRegistry.CreateAll();
            Assert(topics.Count >= 1, "HelpTopicRegistry has at least 1 topic");

            foreach (HelpTopic t in topics)
            {
                byte[] pdf = t.BuildPdfBytes();
                string ascii = Encoding.ASCII.GetString(pdf);
                Assert(ascii.StartsWith("%PDF-1.4"), "Topic '" + t.Id + "' PDF starts with %PDF-1.4");
                Assert(ascii.Contains("\nxref\n") && ascii.Contains("trailer\n") && ascii.Contains("%%EOF"),
                    "Topic '" + t.Id + "' PDF has valid xref, trailer, and %%EOF");

                if (t.Id == HelpTopicRegistry.CidrTopicId)
                {
                    Assert(ascii.Contains("4,294,967,296") && ascii.Contains("255.255.255.0") && ascii.Contains("10.0.0.0/8") && ascii.Contains("127.0.0.0/8") && ascii.Contains("11111111"),
                        "CIDR PDF contains key computed rows and private ranges");
                    int transform = ascii.IndexOf("q 1 0 0 1 0 -", StringComparison.Ordinal);
                    int footer = ascii.IndexOf("(IPbind v", StringComparison.Ordinal);
                    Assert(transform >= 0 && footer > transform && ascii.IndexOf("\nQ\n", transform, StringComparison.Ordinal) > transform &&
                           ascii.IndexOf("\nQ\n", transform, StringComparison.Ordinal) < footer,
                        "CIDR PDF centers its content and keeps the footer outside the translated block");
                    string[][] ranges = {
                        new string[] { "10.0.0.0", "10.255.255.255" },
                        new string[] { "172.16.0.0", "172.31.255.255" },
                        new string[] { "192.168.0.0", "192.168.255.255" },
                        new string[] { "127.0.0.0", "127.255.255.255" }
                    };
                    double[][] positions = new double[3][];
                    for (int j = 0; j < 3; j++) positions[j] = new double[ranges.Length];
                    System.Text.RegularExpressions.MatchCollection texts =
                        System.Text.RegularExpressions.Regex.Matches(ascii,
                            @"([\d.]+) ([\d.]+) Td \((\d+\.\d+\.\d+\.\d+)\) Tj");
                    bool allFound = true;
                    for (int row = 0; row < ranges.Length; row++)
                    {
                        System.Text.RegularExpressions.Match first = null;
                        string baseline = null;
                        foreach (System.Text.RegularExpressions.Match m in texts)
                        {
                            if (m.Groups[3].Value == ranges[row][0]) { first = m; baseline = m.Groups[2].Value; break; }
                        }
                        if (first == null) { allFound = false; continue; }
                        positions[0][row] = double.Parse(first.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                        string rowLine = System.Text.RegularExpressions.Regex.Escape(baseline);
                        System.Text.RegularExpressions.Match dash = System.Text.RegularExpressions.Regex.Match(ascii,
                            @"([\d.]+) " + rowLine + @" Td \(-\) Tj");
                        System.Text.RegularExpressions.Match end = System.Text.RegularExpressions.Regex.Match(ascii,
                            @"([\d.]+) " + rowLine + @" Td \(" + System.Text.RegularExpressions.Regex.Escape(ranges[row][1]) + @"\) Tj");
                        if (!dash.Success || !end.Success) { allFound = false; continue; }
                        positions[1][row] = double.Parse(dash.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                        positions[2][row] = double.Parse(end.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                    }
                    Assert(allFound, "CIDR PDF draws each address range as start, dash and end");
                    string[] rangeNames = { "start addresses", "dashes", "end addresses" };
                    for (int j = 0; j < 3; j++)
                    {
                        double min = positions[j][0], max = positions[j][0];
                        foreach (double v in positions[j]) { min = Math.Min(min, v); max = Math.Max(max, v); }
                        Assert(max - min <= 0.5, "CIDR PDF address range " + rangeNames[j] + " are aligned within 0.5 pt");
                    }
                }
            }

            if (!string.IsNullOrEmpty(snapDir))
            {
                Directory.CreateDirectory(snapDir);
                string pdfOut = System.IO.Path.Combine(snapDir, "IPbind-CIDR-Reference.pdf");
                HelpViewModel hvm = new HelpViewModel(HelpTopicRegistry.CidrTopicId);
                Assert(hvm.ExportSelectedTopicToFile(pdfOut) && File.Exists(pdfOut) && new FileInfo(pdfOut).Length > 2000,
                    "HelpViewModel exports valid CIDR PDF to disk");
            }
        }

        static void TestSettingsViewModel()
        {
            FakeSettingsAppService portableSvc = new FakeSettingsAppService(true);
            SettingsViewModel vm = new SettingsViewModel(portableSvc, SettingsTab.Gateway);
            Assert(vm.SelectedTabIndex == (int)SettingsTab.Gateway, "Settings opens directly to Gateway tab when requested");
            Assert(vm.IsPortable, "Portable copy shows Storage tab");
            Assert(vm.AnyDismissedPopups, "Dismissed popups detected");

            vm.ResetPopupsCommand.Execute(null);
            Assert(!vm.AnyDismissedPopups && vm.ResetPopupsStatus.Contains("2 cleared"), "Reset dismissed popups clears flags");

            bool saved = false;
            vm.SettingsSaved += () => saved = true;
            vm.GatewayAddress = "10.10.10.1";
            vm.SaveGatewayCommand.Execute(null);
            Assert(saved && portableSvc.LoadGatewayConfig().GatewayIp == "10.10.10.1", "SaveGateway persists config and notifies main window");

            vm.OpenStorageFolderCommand.Execute(null);
            Assert(portableSvc.OpenedFolder, "Open folder invokes storage service");

            Assert(vm.CanImportInstalled, "Import from installed enabled when portable ini not yet created");
            vm.ImportInstalledCommand.Execute(null);
            Assert(!vm.CanImportInstalled && vm.StorageStatus.Contains("Imported 4"), "Import from installed is one-time and reports count");

            vm.ResetStorageCommand.Execute(null);
            Assert(vm.StorageStatus.Contains("Portable settings were reset"), "Reset portable settings displays ResetResult message");

            FakeSettingsAppService installedSvc = new FakeSettingsAppService(false);
            SettingsViewModel vmInst = new SettingsViewModel(installedSvc, SettingsTab.Storage);
            Assert(!vmInst.IsPortable && vmInst.SelectedTabIndex == 0, "Installed copy hides Storage tab and falls back to General");
        }

        static void PumpDispatcher()
        {
            System.Windows.Threading.DispatcherFrame frame = new System.Windows.Threading.DispatcherFrame();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
                System.Windows.Threading.DispatcherPriority.Background,
                new Action(delegate { frame.Continue = false; }));
            System.Windows.Threading.Dispatcher.PushFrame(frame);
        }

        static void TestAboutViewModel()
        {
            FakeSettingsAppService svc = new FakeSettingsAppService(false);
            svc.LaunchUpdateCheckEnabled = false;
            bool consentAnswer = false;
            AboutViewModel vm = new AboutViewModel(svc, () => consentAnswer, () => "Up to date.");

            vm.LaunchUpdateCheck = true;
            PumpDispatcher();
            Assert(!vm.LaunchUpdateCheck && !svc.LaunchUpdateCheckEnabled, "Declining privacy consent keeps launch update check off");

            consentAnswer = true;
            vm.LaunchUpdateCheck = true;
            PumpDispatcher();
            Assert(vm.LaunchUpdateCheck && svc.LaunchUpdateCheckEnabled, "Accepting privacy consent turns launch update check on");

            vm.CheckForUpdatesCommand.Execute(null);
            Assert(vm.StatusText == "Up to date.", "CheckForUpdates updates status text");
        }

        static void TestAllAutomationIdsPresent()
        {
            // Main window
            FakeNetworkService fakeNet = new FakeNetworkService(true);
            MainWindowViewModel mainVm = new MainWindowViewModel(fakeNet, () => "19:12:30");
            mainVm.Initialize();
            MainWindowView mainView = new MainWindowView(mainVm);
            ThemeManager.ApplyTheme(mainView.Resources, AppTheme.Dark);
            LayoutControl(mainView, 1120, 684);
            HashSet<string> mainIds = CollectIds(mainView);
            foreach (string id in new string[] {
                AutomationIds.MainBanner, AutomationIds.MainGatewayLink, AutomationIds.MainShowCurrentButton,
                AutomationIds.MainAdapterCombo, AutomationIds.MainCidrHelpLink, AutomationIds.MainIpListTextBox,
                AutomationIds.MainApplyButton, AutomationIds.MainReturnToDhcpButton, AutomationIds.MainAboutButton,
                AutomationIds.MainHelpButton, AutomationIds.MainSettingsButton
            }) Assert(mainIds.Contains(id), "Main AutomationId present: " + id);

            // Settings window
            SettingsViewModel setVm = new SettingsViewModel(new FakeSettingsAppService(true), SettingsTab.General);
            SettingsView setView = new SettingsView(setVm);
            ThemeManager.ApplyTheme(setView.Resources, AppTheme.Dark);
            LayoutControl(setView, 600, 460);
            HashSet<string> setIds = CollectIds(setView);
            Assert(setIds.Contains(AutomationIds.SettingsTabControl) && setIds.Contains(AutomationIds.SettingsResetPopupsButton) && setIds.Contains(AutomationIds.SettingsSaveButton),
                "Settings AutomationIds present");

            // About window (confirm NO reset popups button)
            AboutView aboutView = new AboutView(new AboutViewModel(new FakeSettingsAppService(false)));
            ThemeManager.ApplyTheme(aboutView.Resources, AppTheme.Dark);
            LayoutControl(aboutView, 520, 400);
            HashSet<string> aboutIds = CollectIds(aboutView);
            Assert(aboutIds.Contains(AutomationIds.AboutAppName) && aboutIds.Contains(AutomationIds.AboutCheckUpdatesButton) && !aboutIds.Contains(AutomationIds.SettingsResetPopupsButton),
                "About AutomationIds present and Reset Popups removed from About");

            // Help window
            HelpView helpView = new HelpView(new HelpViewModel(HelpTopicRegistry.CidrTopicId));
            ThemeManager.ApplyTheme(helpView.Resources, AppTheme.Dark);
            LayoutControl(helpView, 980, 680);
            HashSet<string> helpIds = CollectIds(helpView);
            Assert(helpIds.Contains(AutomationIds.HelpTopicList) && helpIds.Contains(AutomationIds.HelpExportPdfButton) && helpIds.Contains(AutomationIds.HelpContentScroll),
                "Help AutomationIds present");

            // DHCP reminder popup
            DhcpReminderView dhcpView = new DhcpReminderView();
            ThemeManager.ApplyTheme(dhcpView.Resources, AppTheme.Dark);
            LayoutControl(dhcpView, 600, 510);
            HashSet<string> dhcpIds = CollectIds(dhcpView);
            Assert(dhcpIds.Contains(AutomationIds.DhcpReminderTitle) && dhcpIds.Contains(AutomationIds.DhcpReminderUnderstandCheck) && dhcpIds.Contains(AutomationIds.DhcpReminderContinueButton),
                "DhcpReminder AutomationIds present");
        }


        static DependencyObject FindLogicalByAutomationId(DependencyObject root, string id)
        {
            if (root == null) return null;
            if (string.Equals(System.Windows.Automation.AutomationProperties.GetAutomationId(root), id, StringComparison.Ordinal))
                return root;
            foreach (object child in LogicalTreeHelper.GetChildren(root))
            {
                DependencyObject d = child as DependencyObject;
                if (d == null) continue;
                DependencyObject found = FindLogicalByAutomationId(d, id);
                if (found != null) return found;
            }
            return null;
        }

        static void TestAboutDeferredPrivacyPrompt()
        {
            bool promptCalledSync = false;
            FakeSettingsAppService svc = new FakeSettingsAppService(true);
            svc.LaunchUpdateCheckEnabled = false;
            AboutViewModel vm = new AboutViewModel(svc, delegate { promptCalledSync = true; return false; });
            AboutView view = new AboutView(vm);
            CheckBox chk = FindLogicalByAutomationId(view, AutomationIds.AboutLaunchUpdateCheck) as CheckBox;
            Assert(chk != null, "AboutView exposes About.LaunchUpdateCheck CheckBox");
            ThemeManager.ApplyTheme(view.Resources, AppTheme.Dark);
            LayoutControl(view, AboutWindow.DefaultWidth, AboutWindow.DefaultHeight);
            chk.IsChecked = true;
            Assert(!promptCalledSync, "Toggling About.LaunchUpdateCheck defers privacy consent off synchronous UIA TogglePattern");
            Assert(chk.IsChecked == false, "About.LaunchUpdateCheck stays unchecked until privacy consent is given");
            PumpDispatcher();
            Assert(promptCalledSync, "Deferred privacy consent prompt runs after the toggle returns");
            Assert(chk.IsChecked == false && !svc.LaunchUpdateCheckEnabled, "Declining the deferred privacy consent keeps launch update check off");

            // MainWindow.CreateAboutViewModel supplies a dispatcher callback.
            // Exercise that same branch, which the default constructor path above does not use.
            bool appPromptCalled = false;
            var queue = new System.Collections.Generic.Queue<Action>();
            FakeSettingsAppService appSvc = new FakeSettingsAppService(true);
            appSvc.LaunchUpdateCheckEnabled = false;
            AboutViewModel appVm = new AboutViewModel(appSvc,
                delegate { appPromptCalled = true; return false; },
                null, null, delegate(Action action) { queue.Enqueue(action); });
            AboutView appView = new AboutView(appVm);
            CheckBox appChk = FindLogicalByAutomationId(appView, AutomationIds.AboutLaunchUpdateCheck) as CheckBox;
            Assert(appChk != null, "AboutView with the app dispatcher exposes About.LaunchUpdateCheck");
            ThemeManager.ApplyTheme(appView.Resources, AppTheme.Dark);
            LayoutControl(appView, AboutWindow.DefaultWidth, AboutWindow.DefaultHeight);
            appChk.IsChecked = true;
            Assert(!appPromptCalled && queue.Count == 1,
                "About with the app dispatcher defers privacy consent off the synchronous toggle");
            Assert(appChk.IsChecked == false,
                "About with the app dispatcher stays unchecked until privacy consent is given");
            while (queue.Count > 0) queue.Dequeue()();
            Assert(appPromptCalled && appChk.IsChecked == false && !appSvc.LaunchUpdateCheckEnabled,
                "About with the app dispatcher runs the deferred prompt and respects declined consent");
            Assert(ReadRepoFile("wpf/Views/MainWindow.cs").Contains("uiInvokeAction: delegate(Action a) { Dispatcher.BeginInvoke(a); },"),
                "MainWindow gives About the deferred production dispatcher");
        }

        static void TestHeadlessEngineBridge()
        {
            MainForm engine = new MainForm(true);
            Assert(engine != null, "Headless MainForm(true) constructs without NRE");
            GatewaySummary gw = engine.WpfLoadGatewaySummary();
            Assert(gw != null, "Headless WpfLoadGatewaySummary succeeds");
            bool upgraded;
            string ips = engine.WpfLoadIpList(out upgraded);
            Assert(ips != null, "Headless WpfLoadIpList returns text");
            BannerState banner = engine.WpfGetBannerState("");
            Assert(banner != null && banner.Kind == BannerKind.Green, "Headless WpfGetBannerState('') returns Green");
        }


        // Delta audit (gilfoyle, 2d4dbbe): D1 adapter-missing dismissal file, D3 Beta title.
        static void TestDeltaAuditFixes()
        {
            string dir = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(WpfFoundationTest).Assembly.Location), "wpf-d1-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                RealSettingsAppService svc = new RealSettingsAppService(dir);
                string legacy = System.IO.Path.Combine(dir, "adapter-popup-off.txt");
                string wrong = System.IO.Path.Combine(dir, "adapter-missing-dismissed.txt");

                Assert(!svc.IsAdapterMissingNoticeDismissed(), "D1: fresh settings: missing-adapter notice not dismissed");

                // Direction 1: a 2.3.166b-style dismissal (adapter-popup-off.txt) is honored by WPF.
                File.WriteAllText(legacy, "Adapter-missing popup turned off in v2.3.166b\r\n");
                Assert(svc.IsAdapterMissingNoticeDismissed(), "D1: existing adapter-popup-off.txt (2.3.166b dismissal) suppresses the WPF notice");
                File.Delete(legacy);

                // WPF dismissal writes the same file the engine and Reset use.
                svc.DismissAdapterMissingNotice();
                Assert(File.Exists(legacy), "D1: WPF dismissal writes adapter-popup-off.txt");
                Assert(!File.Exists(wrong), "D1: WPF dismissal does not write adapter-missing-dismissed.txt");
                Assert(svc.IsAdapterMissingNoticeDismissed(), "D1: WPF dismissal is read back");

                // Direction 2: Reset dismissed warning popups clears a WPF dismissal.
                Assert(svc.AnyDismissedPopups(), "D1: Reset is enabled when only the WPF missing-adapter notice was dismissed");
                int cleared = svc.ResetDismissedPopups();
                Assert(cleared == 1, "D1: Reset clears the WPF dismissal (cleared=" + cleared + ")");
                Assert(!svc.IsAdapterMissingNoticeDismissed() && !File.Exists(legacy), "D1: after Reset the WPF missing-adapter notice is no longer dismissed");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }

            MainWindowViewModel titleVm = new MainWindowViewModel(new FakeNetworkService(true), () => "12:00:00");
            string wantTitle = BuildInfo.AppName + " v" + BuildInfo.DisplayVersion;
            Assert(titleVm.WindowTitle == wantTitle, "D3: main window title is '" + wantTitle + "' (got '" + titleVm.WindowTitle + "')");
            Assert(!BuildInfo.IsBeta || titleVm.WindowTitle.StartsWith("IPbind Beta v", StringComparison.Ordinal), "D3: Beta main window title starts with 'IPbind Beta v'");
        }


        static FrameworkElement FindBannerElementById(DependencyObject root, string id)
        {
            if (root == null) return null;
            FrameworkElement fe = root as FrameworkElement;
            if (fe != null && AutomationProperties.GetAutomationId(fe) == id) return fe;
            foreach (object child in LogicalTreeHelper.GetChildren(root))
            {
                FrameworkElement hit = FindBannerElementById(child as DependencyObject, id);
                if (hit != null) return hit;
            }
            return null;
        }

        // Andy, Dec 30 2026 9:26 PM CT: 2.3.167b opened with automatic update checks on
        // did not show "updates available" on the main window, although About > Check for
        // updates found 2.3.168b. The launch check sets the view-model flag, but the view
        // only copied it once, in its constructor, and ignored later changes.
        static void TestLaunchUpdateBannerReachesView()
        {
            FakeNetworkService net = new FakeNetworkService(true);
            FakeSettingsAppService settings = new FakeSettingsAppService(false);
            settings.LaunchUpdateCheckEnabled = true;
            FakeUpdateService upd = new FakeUpdateService(new UpdateCheckResult { RemoteVersion = "2.3.999", IsNewer = true });
            MainWindowViewModel vm = new MainWindowViewModel(net, () => "12:00:00");
            vm.Initialize();
            MainWindow win = new MainWindow(vm, settings, AppTheme.Dark, upd, false);
            DependencyObject view = win.Content as DependencyObject;
            FrameworkElement banner = FindBannerElementById(view, AutomationIds.MainUpdateBanner);
            Assert(banner != null, "IPB-32: Main.UpdateBanner exists in the main window view");
            if (banner == null) return;
            Assert(banner.Visibility == Visibility.Collapsed, "IPB-32: update banner starts collapsed");

            // Same wiring as MainWindow.OnLoaded: background check, result marshalled to the UI thread.
            vm.StartLaunchUpdateCheck(
                settings,
                upd,
                delegate(Action a) { win.Dispatcher.BeginInvoke(a); },
                null);
            DateTime end = DateTime.UtcNow.AddSeconds(5);
            while (upd.CheckCalls == 0 && DateTime.UtcNow < end) { PumpDispatcher(); System.Threading.Thread.Sleep(20); }
            for (int i = 0; i < 5; i++) PumpDispatcher();

            Assert(upd.CheckCalls == 1 && vm.UpdateBannerVisible,
                "IPB-32: launch check with a newer version sets the view-model banner flag");
            Assert(banner.Visibility == Visibility.Visible,
                "IPB-32: launch check with a newer version makes Main.UpdateBanner visible (visibility=" + banner.Visibility + ")");
            TextBlock text = null;
            foreach (TextBlock tb in FindBannerTextBlocks(banner))
            {
                if ((tb.Text ?? "").Contains("is available")) { text = tb; break; }
            }
            Assert(text != null && text.Text.Contains("2.3.999b"),
                "IPB-32: visible banner text names the newer version (text=" + (text == null ? "<none>" : text.Text) + ")");

            vm.DismissUpdateBannerCommand.Execute(null);
            PumpDispatcher();
            Assert(banner.Visibility == Visibility.Collapsed,
                "IPB-32: Later hides Main.UpdateBanner again (visibility=" + banner.Visibility + ")");
            win.Close();
        }

        static List<TextBlock> FindBannerTextBlocks(DependencyObject root)
        {
            List<TextBlock> list = new List<TextBlock>();
            CollectBannerTextBlocks(root, list);
            return list;
        }

        static void CollectBannerTextBlocks(DependencyObject root, List<TextBlock> list)
        {
            if (root == null) return;
            TextBlock tb = root as TextBlock;
            if (tb != null) list.Add(tb);
            foreach (object child in LogicalTreeHelper.GetChildren(root))
                CollectBannerTextBlocks(child as DependencyObject, list);
        }


        sealed class DownAdapterForDialogTest : MainForm.IAdapterHost
        {
            public int Writes;
            public string SelectedAlias() { return "Ethernet 3"; }
            public bool Exists(string alias) { return true; }
            public string Status(string alias) { return "Down"; }
            public MainForm.AdapterInfo Info(string alias) { return null; }
            public string Netsh(string args) { Writes++; return ""; }
            public string NetshBatch(List<string> cmds) { Writes++; return ""; }
            public List<MainForm.ArpHit> Probe(List<string> ips, Dictionary<string, uint> set) { return new List<MainForm.ArpHit>(); }
            public string DnsRegister(string guid) { return ""; }
        }

        static void CollectDialogElements(DependencyObject root, List<DependencyObject> list)
        {
            if (root == null) return;
            list.Add(root);
            foreach (object child in LogicalTreeHelper.GetChildren(root))
                CollectDialogElements(child as DependencyObject, list);
        }

        static DependencyObject DialogElement(DependencyObject root, string id)
        {
            List<DependencyObject> all = new List<DependencyObject>();
            CollectDialogElements(root, all);
            foreach (DependencyObject e in all)
                if (AutomationProperties.GetAutomationId(e) == id) return e;
            return null;
        }

        // Returns the source lines compiled into the WPF Beta build.
        static List<string> WpfNativeDialogHits(string name, string source)
        {
            List<string> hits = new List<string>();
            Stack<bool[]> stack = new Stack<bool[]>(); // [parent active, own active]
            bool active = true;
            string[] lines = source.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string t = lines[i].Trim();
                if (t.StartsWith("#if "))
                {
                    string c = t.Substring(4).Trim();
                    bool cond = c == "IPBIND_WPF" ? true : c == "!IPBIND_WPF" ? false : true;
                    stack.Push(new bool[] { active, cond });
                    active = active && cond;
                    continue;
                }
                if (t.StartsWith("#else") && stack.Count > 0)
                {
                    bool[] f = stack.Pop();
                    f[1] = !f[1];
                    stack.Push(f);
                    active = f[0] && f[1];
                    continue;
                }
                if (t.StartsWith("#endif") && stack.Count > 0)
                {
                    active = stack.Pop()[0];
                    continue;
                }
                if (!active || t.StartsWith("//")) continue;
                // gilfoyle L4: the only allowed native box is the last-resort startup-error fallback.
                if (name.Replace('\\', '/').EndsWith("wpf/WpfProgram.cs", StringComparison.OrdinalIgnoreCase) &&
                    t.StartsWith("MessageBox.Show(ex.ToString(), BuildInfo.AppName + \" error\"", StringComparison.Ordinal)) continue;
                if (System.Text.RegularExpressions.Regex.IsMatch(lines[i], @"\b(MessageBox[A-Z]?|MsgBox|TaskDialog)\b"))
                    hits.Add(name + ":" + (i + 1) + ": " + t);
            }
            return hits;
        }

        // gilfoyle L4: if the themed startup-error dialog itself throws, the user must still see
        // the error through a native MessageBox instead of nothing.
        static void TestStartupErrorFallsBackToMessageBox()
        {
            string root = FindRepoRoot();
            string path = root == null ? null : System.IO.Path.Combine(root, "wpf", "WpfProgram.cs");
            string src = path != null && File.Exists(path) ? File.ReadAllText(path).Replace("\r\n", "\n") : "";
            int outer = src.IndexOf("Could not show the startup error dialog", StringComparison.Ordinal);
            int catchStart = outer < 0 ? -1 : src.LastIndexOf("catch (Exception dialogError)", outer, StringComparison.Ordinal);
            string body = catchStart < 0 ? "" : src.Substring(catchStart, Math.Min(src.Length - catchStart, (outer - catchStart) + 600));
            bool fallsBack = body.Contains("MessageBox.Show(") && body.Contains("ex.ToString()");
            Assert(fallsBack, "Startup error falls back to a native MessageBox when the themed error dialog fails");
        }

        static void TestDisconnectedInterfaceDialog()
        {
            string root = null;
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            for (int i = 0; i < 6 && dir != null; i++)
            {
                if (File.Exists(System.IO.Path.Combine(dir, "IPbind.cs")) && Directory.Exists(System.IO.Path.Combine(dir, "wpf"))) { root = dir; break; }
                dir = System.IO.Path.GetDirectoryName(dir);
            }
            Assert(root != null, "Native dialog scan: repository found");
            List<string> hits = new List<string>();
            if (root != null)
            {
                List<string> files = new List<string>(Directory.GetFiles(System.IO.Path.Combine(root, "wpf"), "*.cs", SearchOption.AllDirectories));
                files.Add(System.IO.Path.Combine(root, "IPbind.cs"));
                foreach (string f in files)
                    hits.AddRange(WpfNativeDialogHits(f.Substring(root.Length).TrimStart('\\', '/'), File.ReadAllText(f)));
            }
            foreach (string hit in hits) Console.WriteLine("NATIVE DIALOG " + hit);
            Assert(root != null && hits.Count == 0,
                "WPF Beta uses no native MessageBox for user prompts (found " + hits.Count + ")");

            System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            string expected =
                "The interface 'Ethernet 3' is currently 'Down', not connected.\r\n\r\n" +
                "Windows will not bind static addresses to a disconnected interface, so this likely " +
                "won't take effect until it is connected.\r\n\r\nApply anyway?";
            RealNetworkService real = new RealNetworkService();
            MainForm engine = (MainForm)typeof(RealNetworkService).GetField("engine", flags).GetValue(real);
            System.Reflection.FieldInfo prompt = typeof(MainForm).GetField("WpfDisconnectedPrompt", flags);
            Assert(prompt != null && prompt.GetValue(engine) != null,
                "Apply on Down: RealNetworkService wires the themed confirmation dialog");
            if (prompt != null && prompt.GetValue(engine) != null)
            {
                // Never enter the old native MessageBox path, which would block the test run.
                foreach (bool answer in new bool[] { false, true })
                {
                    DownAdapterForDialogTest host = new DownAdapterForDialogTest();
                    engine.TestHost = host;
                    int calls = 0;
                    string seenTitle = null, seenText = null;
                    prompt.SetValue(engine, new Func<string, string, bool>(delegate(string title, string text)
                    {
                        calls++;
                        seenTitle = title;
                        seenText = text;
                        return answer;
                    }));
                    List<string> logs = new List<string>();
                    System.Reflection.FieldInfo store = typeof(MainForm).GetField("StoreFile", flags);
                    string storePath = (string)store.GetValue(engine);
                    string saved = null;
                    bool hadSaved = false;
                    try
                    {
                        hadSaved = SettingsStore.Exists(storePath);
                        if (hadSaved) saved = string.Join("\n", SettingsStore.ReadAllLines(storePath));
                        // Empty address list: a Yes answer stops before any network change.
                        bool result = real.ApplyStaticIps("Ethernet 3", "", true, delegate(string m, string l) { logs.Add(m); });
                        string allLogs = string.Join(" | ", logs.ToArray());
                        Assert(calls == 1 && seenTitle == "Interface not connected" && seenText == expected,
                            "Apply on Down passes the prod title and exact text to the themed dialog (" + (answer ? "Yes" : "No") + ")");
                        Assert(!result && host.Writes == 0,
                            "Apply on Down test changes no network settings (" + (answer ? "Yes" : "No") + ")");
                        if (answer)
                            Assert(allLogs.Contains("Proceeding on a disconnected interface at user request."),
                                "Apply on Down: Yes continues");
                        else
                            Assert(allLogs.Contains("Apply cancelled - interface not connected."),
                                "Apply on Down: No cancels");
                    }
                    finally
                    {
                        engine.TestHost = null;
                        if (answer)
                        {
                            if (hadSaved) SettingsStore.WriteAllLines(storePath, saved.Length == 0 ? new string[0] : saved.Split('\n'));
                        }
                    }
                }
            }

            Type dialogType = typeof(MainWindow).Assembly.GetType("IPbind.Wpf.Views.Dialogs.DisconnectedInterfaceDialogWindow");
            Assert(dialogType != null && typeof(Window).IsAssignableFrom(dialogType),
                "Apply on Down: themed DisconnectedInterfaceDialogWindow exists");
            if (dialogType == null) return;
            foreach (AppTheme theme in new AppTheme[] { AppTheme.Dark, AppTheme.Light })
            {
                Window dlg = (Window)Activator.CreateInstance(dialogType, new object[] { expected, theme });
                try
                {
                    FrameworkElement content = dlg.Content as FrameworkElement;
                    Button yes = DialogElement(content, "Popup.DisconnectedInterface.YesButton") as Button;
                    Button no = DialogElement(content, "Popup.DisconnectedInterface.NoButton") as Button;
                    TextBlock msg = DialogElement(content, "Popup.DisconnectedInterface.Message") as TextBlock;
                    FrameworkElement icon = DialogElement(content, "Popup.DisconnectedInterface.WarningIcon") as FrameworkElement;
                    Assert(AutomationProperties.GetAutomationId(dlg) == "Popup.DisconnectedInterface",
                        "Disconnected dialog has a stable AutomationId " + theme);
                    Assert(msg != null && msg.Text == expected, "Disconnected dialog shows the exact prod text " + theme);
                    Assert(yes != null && (string)yes.Content == "Yes" && !yes.IsDefault && !yes.IsCancel &&
                           no != null && (string)no.Content == "No" && no.IsDefault && no.IsCancel,
                        "Disconnected dialog: Yes/No, default and Esc are No " + theme);
                    if (content != null) ThemeManager.ApplyTheme(content.Resources, theme);
                    object shared = dlg.TryFindResource("LargeDialogSecondaryButtonStyle");
                    double wantW = 0, wantH = 0;
                    foreach (ResourceDictionary merged in dlg.Resources.MergedDictionaries)
                    {
                        if (merged.Contains("LargeDialogButtonWidth")) wantW = (double)merged["LargeDialogButtonWidth"];
                        if (merged.Contains("LargeDialogButtonHeight")) wantH = (double)merged["LargeDialogButtonHeight"];
                    }
                    bool sharedButtons = yes != null && no != null && shared != null && wantW > 0 && wantH > 0;
                    if (sharedButtons)
                        foreach (Button b in new Button[] { yes, no })
                            if (b.Style == null || b.Width != wantW || b.Height != wantH) sharedButtons = false;
                    Assert(sharedButtons, "Disconnected dialog buttons use the shared dialog button style " + theme);
                    bool gold = false;
                    if (icon != null)
                    {
                        // Resolve dynamic resources by laying the view out inside the window resource tree.
                        ThemeManager.ApplyTheme(icon.Resources, theme);
                        Viewbox vb = icon as Viewbox;
                        Canvas canvas = vb != null ? vb.Child as Canvas : null;
                        if (canvas != null)
                        {
                            gold = canvas.Children.Count > 0;
                            foreach (UIElement child in canvas.Children)
                            {
                                System.Windows.Shapes.Shape shape = child as System.Windows.Shapes.Shape;
                                SolidColorBrush stroke = shape != null ? shape.Stroke as SolidColorBrush : null;
                                if (stroke == null || stroke.Color != Color.FromRgb(0xEF, 0xB1, 0x00) || shape.Fill != null)
                                    gold = false;
                            }
                        }
                    }
                    Assert(gold, "Disconnected dialog uses a stroked #EFB100 warning icon " + theme);
                    SolidColorBrush bg = dlg.TryFindResource("DialogBodyBrush") as SolidColorBrush;
                    ResourceDictionary themeDic = ThemeManager.LoadEmbeddedDictionary(theme == AppTheme.Light ? ThemeManager.LightResourceName : ThemeManager.DarkResourceName);
                    Assert(bg != null && themeDic["DialogBodyBrush"] is SolidColorBrush &&
                           bg.Color == ((SolidColorBrush)themeDic["DialogBodyBrush"]).Color,
                        "Disconnected dialog follows the " + theme + " theme");
                }
                finally { dlg.Close(); }
            }
        }
        static object ThemeCall(Type t, object target, string name, params object[] args)
        {
            foreach (System.Reflection.MethodInfo m in t.GetMethods(
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance))
            {
                if (m.Name == name && m.GetParameters().Length == args.Length)
                    return m.Invoke(target, args);
            }
            throw new MissingMethodException(t.FullName, name);
        }

        static Color ThemeWindowBackground(Window w)
        {
            PumpDispatcher();
            SolidColorBrush b = w.Background as SolidColorBrush;
            return b != null ? b.Color : Colors.Transparent;
        }

        static void TestThemeSettings()
        {
            System.Reflection.Assembly asm = typeof(MainWindow).Assembly;
            Type modeType = asm.GetType("IPbind.Wpf.Infrastructure.ThemeMode");
            Type storeType = asm.GetType("IPbind.Wpf.Infrastructure.ThemeSettings");
            Type ctrlType = asm.GetType("IPbind.Wpf.Infrastructure.ThemeController");
            bool exists = modeType != null && storeType != null && ctrlType != null;
            Assert(exists, "Theme: ThemeMode, ThemeSettings and ThemeController exist");

            SettingsWindow initial = new SettingsWindow(new SettingsViewModel(new FakeSettingsAppService(true), SettingsTab.General), AppTheme.Dark);
            ComboBox initialCombo = DialogElement(initial.Content as DependencyObject, "Settings.ThemeCombo") as ComboBox;
            Assert(initialCombo != null, "Theme: Settings General tab has Settings.ThemeCombo");
            initial.Close();

            Color gold = Color.FromRgb(0xEF, 0xB1, 0x00);
            foreach (AppTheme t in new AppTheme[] { AppTheme.Dark, AppTheme.Light })
            {
                ResourceDictionary d = ThemeManager.LoadEmbeddedDictionary(t == AppTheme.Light ? ThemeManager.LightResourceName : ThemeManager.DarkResourceName);
                Assert(((SolidColorBrush)d["DialogAmberBrush"]).Color == gold, "Theme: warning gold stays #EFB100 in " + t);
            }
            if (!exists) return;

            object dark = Enum.Parse(modeType, "Dark");
            object light = Enum.Parse(modeType, "Light");
            object auto = Enum.Parse(modeType, "Auto");
            Func<object, object, AppTheme> resolve = delegate(object mode, object win)
            {
                return (AppTheme)ThemeCall(typeof(ThemeManager), null, "ResolveTheme", mode, win);
            };
            Assert(resolve(dark, 1) == AppTheme.Dark && resolve(dark, 0) == AppTheme.Dark,
                "Theme resolver: Dark ignores the Windows setting");
            Assert(resolve(light, 0) == AppTheme.Light && resolve(light, 1) == AppTheme.Light,
                "Theme resolver: Light ignores the Windows setting");
            Assert(resolve(auto, 1) == AppTheme.Light && resolve(auto, 0) == AppTheme.Dark && resolve(auto, null) == AppTheme.Dark,
                "Theme resolver: Auto follows Windows, and is Dark when Windows gives no value");

            string dir = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(asm.Location), "wpf-theme-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            List<Window> windows = new List<Window>();
            System.Reflection.FieldInfo current = ctrlType.GetField("Current",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            object previous = current.GetValue(null);
            AppTheme previousFallback = AppTheme.Dark;
            System.Reflection.FieldInfo fallback = typeof(ThemeManager).GetField("FallbackTheme", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            if (fallback != null) previousFallback = (AppTheme)fallback.GetValue(null);
            try
            {
                RealSettingsAppService real = new RealSettingsAppService(dir);
                string file = System.IO.Path.Combine(dir, "theme.txt");
                Assert(ThemeCall(storeType, null, "Read", file).Equals(dark), "Theme: missing theme.txt defaults to Dark");
                File.WriteAllText(file, "not a theme");
                Assert(ThemeCall(storeType, null, "Read", file).Equals(dark), "Theme: invalid theme.txt defaults to Dark");
                File.WriteAllText(file, "light");
                using (FileStream locked = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    Assert(ThemeCall(storeType, null, "Read", file).Equals(dark), "Theme: unreadable theme.txt defaults to Dark");
                File.Delete(file);

                object windowsValue = 1;
                Func<object> readWindows = delegate { return windowsValue; };
                object ctrl = Activator.CreateInstance(ctrlType, new object[] { real, readWindows, null });
                current.SetValue(null, ctrl);
                System.Reflection.PropertyInfo effective = ctrlType.GetProperty("Effective");
                Assert((AppTheme)effective.GetValue(ctrl, null) == AppTheme.Dark,
                    "Theme: a new or upgraded install starts Dark even when Windows is light");

                MainWindowViewModel mvm = new MainWindowViewModel(new FakeNetworkService(true), () => "12:00:00");
                mvm.Initialize();
                MainWindow main = new MainWindow(mvm, real, AppTheme.Dark, new FakeUpdateService(), false);
                SettingsViewModel svm = new SettingsViewModel(real, SettingsTab.General);
                SettingsWindow settings = new SettingsWindow(svm, AppTheme.Dark);
                windows.Add(main);
                windows.Add(settings);
                windows.Add(new AboutWindow(main.CreateAboutViewModel(), AppTheme.Dark));
                windows.Add(new HelpWindow(new HelpViewModel(null), AppTheme.Dark));
                windows.Add(new NoticeDialogWindow("Notice", "Message", false, AppTheme.Dark));
                windows.Add(new DhcpReminderWindow(AppTheme.Dark));
                windows.Add(new PrivacyConsentWindow("Privacy", AppTheme.Dark));
                windows.Add(new DisconnectedInterfaceDialogWindow("Message", AppTheme.Dark));
                foreach (Window w in windows)
                    ThemeManager.ApplyTheme(w.Resources, AppTheme.Dark);

                ComboBox combo = DialogElement(settings.Content as DependencyObject, "Settings.ThemeCombo") as ComboBox;
                if (combo == null) return;
                SettingsView settingsView = (SettingsView)settings.Content;
                ThemeManager.ApplyTheme(settingsView.Resources, AppTheme.Dark);
                combo.GetBindingExpression(ComboBox.SelectedIndexProperty);
                PumpDispatcher();
                // Standalone views need their data context; force the binding to read its value.
                combo.DataContext = svm;
                BindingRefresh(combo);

                List<string> choices = new List<string>();
                foreach (object item in combo.Items) choices.Add(Convert.ToString(item));
                Assert(string.Join("|", choices.ToArray()) == "Dark|Light|Auto (match Windows)" && combo.SelectedIndex == 0,
                    "Theme: dropdown lists Dark, Light, Auto (match Windows), with Dark selected by default");
                Assert(combo.Style != null, "Theme: dropdown uses the themed combo box style");

                Color darkBg = ((SolidColorBrush)ThemeManager.LoadEmbeddedDictionary(ThemeManager.DarkResourceName)["BgBrush"]).Color;
                Color lightBg = ((SolidColorBrush)ThemeManager.LoadEmbeddedDictionary(ThemeManager.LightResourceName)["BgBrush"]).Color;

                combo.SelectedIndex = 1;
                combo.GetBindingExpression(ComboBox.SelectedIndexProperty).UpdateSource();
                PumpDispatcher();
                Assert(File.Exists(file) && File.ReadAllText(file).Trim() == "light", "Theme: choosing Light saves theme.txt");
                bool allLight = ThemeWindowBackground(main) == lightBg;
                foreach (Window w in windows)
                    if ((Color)GetThemeColor(w) != lightBg) allLight = false;
                Assert(allLight, "Theme: choosing Light updates the main window, Settings, About, Help and dialogs live");
                Assert(ResolveLaterPrompt() == AppTheme.Light, "Theme: prompts created later use the resolved Light theme");

                ThemeCall(ctrlType, ctrl, "WindowsPreferenceChanged");
                Assert((AppTheme)effective.GetValue(ctrl, null) == AppTheme.Light, "Theme: Light does not change with Windows");

                combo.SelectedIndex = 2;
                combo.GetBindingExpression(ComboBox.SelectedIndexProperty).UpdateSource();
                PumpDispatcher();
                Assert(File.ReadAllText(file).Trim() == "auto", "Theme: choosing Auto saves theme.txt");
                windowsValue = 0;
                ThemeCall(ctrlType, ctrl, "WindowsPreferenceChanged");
                Assert(ThemeWindowBackground(main) == darkBg && ResolveLaterPrompt() == AppTheme.Dark,
                    "Theme: Auto follows Windows changing to dark");
                windowsValue = 1;
                ThemeCall(ctrlType, ctrl, "WindowsPreferenceChanged");
                Assert(ThemeWindowBackground(main) == lightBg && ResolveLaterPrompt() == AppTheme.Light,
                    "Theme: Auto follows Windows changing to light");

                object overridden = Activator.CreateInstance(ctrlType, new object[] { real, readWindows, AppTheme.Dark });
                windowsValue = 1;
                ThemeCall(ctrlType, overridden, "WindowsPreferenceChanged");
                Assert((AppTheme)effective.GetValue(overridden, null) == AppTheme.Dark && File.ReadAllText(file).Trim() == "auto",
                    "Theme: --dark overrides the saved setting without changing it");
                Assert(Equals(ThemeCall(ctrlType, null, "ParseOverride", new object[] { new string[] { "--light" } }), AppTheme.Light) &&
                       Equals(ThemeCall(ctrlType, null, "ParseOverride", new object[] { new string[] { "--dark" } }), AppTheme.Dark) &&
                       ThemeCall(ctrlType, null, "ParseOverride", new object[] { new string[0] }) == null,
                    "Theme: --dark and --light command-line overrides are recognized");

                combo.SelectedIndex = 0;
                combo.GetBindingExpression(ComboBox.SelectedIndexProperty).UpdateSource();
                PumpDispatcher();
                Assert(File.ReadAllText(file).Trim() == "dark" && ThemeWindowBackground(main) == darkBg,
                    "Theme: choosing Dark saves it and restores the dark window");
                object restarted = Activator.CreateInstance(ctrlType, new object[] { new RealSettingsAppService(dir), readWindows, null });
                Assert((AppTheme)effective.GetValue(restarted, null) == AppTheme.Dark, "Theme: the saved choice is used at the next launch");
            }
            catch (Exception ex)
            {
                Assert(false, "Theme test threw: " + ex);
            }
            finally
            {
                current.SetValue(null, previous);
                if (fallback != null) fallback.SetValue(null, previousFallback);
                foreach (Window w in windows) { try { w.Close(); } catch { } }
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        static void BindingRefresh(ComboBox combo)
        {
            System.Windows.Data.BindingExpression e = combo.GetBindingExpression(ComboBox.SelectedIndexProperty);
            if (e != null) e.UpdateTarget();
        }

        static Color GetThemeColor(Window w)
        {
            SolidColorBrush b = w.TryFindResource("BgBrush") as SolidColorBrush;
            return b != null ? b.Color : Colors.Transparent;
        }

        static AppTheme ResolveLaterPrompt()
        {
            System.Reflection.MethodInfo m = typeof(DisconnectedInterfaceDialogWindow).BaseType.GetMethod(
                "ResolveTheme", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            return (AppTheme)m.Invoke(null, null);
        }

        static void TestPart1AuditFixes()
        {
            // --- C1: WPF update wiring (About manual check + launch check + DownloadAndRestart) ---
            FakeNetworkService c1Net = new FakeNetworkService(true);
            FakeSettingsAppService c1Settings = new FakeSettingsAppService(false);
            FakeUpdateService c1Upd = new FakeUpdateService(new UpdateCheckResult
            {
                RemoteVersion = "2.3.168",
                IsNewer = true,
                Error = null
            });
            MainWindowViewModel c1Vm = new MainWindowViewModel(c1Net, () => "12:00:00");
            c1Vm.Initialize();

            // MainWindow.CreateAboutViewModel must wire updateSvc
            MainWindow mw = new MainWindow(c1Vm, c1Settings, AppTheme.Dark, c1Upd, false);
            AboutViewModel mwAbout = mw.CreateAboutViewModel();
            Assert(mwAbout.HasUpdateService, "C1: MainWindow.CreateAboutViewModel wires IUpdateService");

            // Manual About check: up-to-date case
            FakeUpdateService upToDateSvc = new FakeUpdateService(new UpdateCheckResult { RemoteVersion = BuildInfo.Version, IsNewer = false });
            AboutViewModel avmUpToDate = new AboutViewModel(c1Settings, null, null, upToDateSvc);
            avmUpToDate.CheckForUpdatesCommand.Execute(null);
            Assert(upToDateSvc.CheckCalls == 1 && avmUpToDate.StatusText.Contains("latest version") && avmUpToDate.CheckButtonText == "Check for updates",
                "C1: About manual check calls UpdateChecker.Check and reports up-to-date");

            // Manual About check: newer version -> Update now -> DownloadAndRestart -> shutdown
            bool aboutShutdown = false;
            AboutViewModel avmNewer = new AboutViewModel(c1Settings, null, null, c1Upd, null, delegate { aboutShutdown = true; });
            avmNewer.CheckForUpdatesCommand.Execute(null);
            Assert(c1Upd.CheckCalls == 1 && avmNewer.UpdateAvailable && avmNewer.CheckButtonText == "Update now" && avmNewer.StatusText.Contains("2.3.168b"),
                "C1: About manual check shows newer version and switches button to Update now");
            avmNewer.CheckForUpdatesCommand.Execute(null);
            Assert(c1Upd.DownloadCalls == 1 && aboutShutdown,
                "C1: About Update now invokes DownloadAndRestart and shuts down for helper");

            // Launch check respects LaunchUpdateCheckEnabled=false
            c1Settings.LaunchUpdateCheckEnabled = false;
            FakeUpdateService launchDisabledSvc = new FakeUpdateService(new UpdateCheckResult { RemoteVersion = "2.3.168", IsNewer = true });
            MainWindowViewModel vmNoLaunch = new MainWindowViewModel(c1Net, () => "12:00:00");
            vmNoLaunch.Initialize();
            vmNoLaunch.StartLaunchUpdateCheck(c1Settings, launchDisabledSvc);
            Assert(launchDisabledSvc.CheckCalls == 0 && !vmNoLaunch.UpdateBannerVisible,
                "C1: Launch update check skipped when LaunchUpdateCheckEnabled is false");

            // Launch check when enabled shows banner and installs on click
            c1Settings.LaunchUpdateCheckEnabled = true;
            bool launchShutdown = false;
            FakeUpdateService launchEnabledSvc = new FakeUpdateService(new UpdateCheckResult { RemoteVersion = "2.3.168", IsNewer = true });
            MainWindowViewModel vmLaunch = new MainWindowViewModel(c1Net, () => "12:00:00");
            vmLaunch.Initialize();
            vmLaunch.StartLaunchUpdateCheck(c1Settings, launchEnabledSvc, null, delegate { launchShutdown = true; });
            Assert(launchEnabledSvc.CheckCalls == 1 && vmLaunch.UpdateBannerVisible && vmLaunch.UpdateBannerText.Contains("2.3.168b"),
                "C1: Launch update check runs when enabled and shows update banner");
            vmLaunch.InstallUpdateCommand.Execute(null);
            Assert(launchEnabledSvc.DownloadCalls == 1 && launchShutdown,
                "C1: Launch update banner Update now calls DownloadAndRestart and shuts down");

            // --- C2: update-check.txt format (missing, auto, manual, legacy 1/0) ---
            string c2Dir = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(WpfFoundationTest).Assembly.Location), "wpf-c2-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(c2Dir);
            try
            {
                string ucFile = System.IO.Path.Combine(c2Dir, "update-check.txt");
                RealSettingsAppService realSvc = new RealSettingsAppService(c2Dir);
                Assert(realSvc.LaunchUpdateCheckEnabled == true, "C2: missing update-check.txt defaults to enabled (true)");

                File.WriteAllText(ucFile, "auto");
                Assert(realSvc.LaunchUpdateCheckEnabled == true, "C2: 'auto' reads as true");

                File.WriteAllText(ucFile, "manual");
                Assert(realSvc.LaunchUpdateCheckEnabled == false, "C2: 'manual' reads as false");

                File.WriteAllText(ucFile, "1");
                Assert(realSvc.LaunchUpdateCheckEnabled == true, "C2: legacy '1' matches UpdateChecker.LaunchCheckEnabled (true)");

                File.WriteAllText(ucFile, "0");
                Assert(realSvc.LaunchUpdateCheckEnabled == UpdateChecker.LaunchCheckEnabled(ucFile),
                    "C2: legacy '0' matches UpdateChecker.LaunchCheckEnabled");

                realSvc.LaunchUpdateCheckEnabled = false;
                Assert(File.ReadAllText(ucFile).Trim() == "manual" && !UpdateChecker.LaunchCheckEnabled(ucFile),
                    "C2: setting false writes 'manual' and UpdateChecker.LaunchCheckEnabled returns false");

                realSvc.LaunchUpdateCheckEnabled = true;
                Assert(File.ReadAllText(ucFile).Trim() == "auto" && UpdateChecker.LaunchCheckEnabled(ucFile),
                    "C2: setting true writes 'auto' and UpdateChecker.LaunchCheckEnabled returns true");
            }
            finally
            {
                try { Directory.Delete(c2Dir, true); } catch { }
            }

            // --- H3: AdapterMemory MAC safety + 3 startup notices ---
            // 1) Swapped NIC (same name, different MAC) -> selects nothing + conflict notice
            FakeNetworkService h3Conflict = new FakeNetworkService(true);
            h3Conflict.SetRememberedAdapterRaw(AdapterMemory.Format("Onboard Ethernet", "AABBCCDDEEFF", "Old NIC"));
            MainWindowViewModel vmConflict = new MainWindowViewModel(h3Conflict, () => "12:00:00");
            vmConflict.Initialize();
            string nh, nm;
            bool hasConflictNotice = vmConflict.TakePendingAdapterNotice(out nh, out nm);
            Assert(vmConflict.SelectedAdapter == null && !vmConflict.ApplyCommand.CanExecute(null),
                "H3: MAC conflict selects nothing and disables Apply");
            Assert(hasConflictNotice && nh == AdapterMemory.Heading("conflict") && nm.Contains("AA-BB-CC-DD-EE-FF") && nm.Contains("00-11-22-33-44-55"),
                "H3: MAC conflict produces conflict notice naming both MACs");

            // 2) Renamed adapter with matching MAC -> matched by MAC
            FakeNetworkService h3Renamed = new FakeNetworkService(true);
            h3Renamed.SetRememberedAdapterRaw(AdapterMemory.Format("Old Alias", "001122334455", "Intel Ethernet Connection I219-LM"));
            MainWindowViewModel vmRenamed = new MainWindowViewModel(h3Renamed, () => "12:00:00");
            vmRenamed.Initialize();
            Assert(vmRenamed.SelectedAdapter != null && vmRenamed.SelectedAdapter.Name == "Onboard Ethernet",
                "H3: Renamed adapter matched by MAC via AdapterMemory");

            // 3) Hidden adapter (WireGuard Tunnel is hidden when wired-only) -> selects nothing + hidden notice
            FakeNetworkService h3Hidden = new FakeNetworkService(true);
            h3Hidden.SetRememberedAdapterRaw(AdapterMemory.Format("WireGuard Tunnel", "001122334466", "WireGuard Tunnel Adapter"));
            MainWindowViewModel vmHidden = new MainWindowViewModel(h3Hidden, () => "12:00:00");
            vmHidden.Initialize();
            Assert(vmHidden.SelectedAdapter == null, "H3: Hidden remembered adapter selects nothing");

            // 4) StartupNoticeCoordinator fires update-failed, portable-fallback, and missing-adapter notices
            string h3Dir = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(WpfFoundationTest).Assembly.Location), "wpf-h3-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(h3Dir);
            try
            {
                File.WriteAllText(System.IO.Path.Combine(h3Dir, UpdateErrorNotice.FileName), "Signature check failed");
                FakeNetworkService h3Missing = new FakeNetworkService(true);
                h3Missing.SetRememberedAdapterRaw(AdapterMemory.Format("Missing USB NIC", "DDEEFF001122", "USB Ethernet"));
                MainWindowViewModel vmMissing = new MainWindowViewModel(h3Missing, () => "12:00:00");
                vmMissing.Initialize();
                FakeSettingsAppService h3Settings = new FakeSettingsAppService(true);
                List<StartupNoticeItem> notices = StartupNoticeCoordinator.Collect(h3Dir, vmMissing, h3Settings, delegate { return true; });
                Assert(notices.Count == 3, "H3: StartupNoticeCoordinator fires all 3 notices (got " + notices.Count + ")");
                Assert(notices.Count >= 1 && notices[0].Heading == UpdateErrorNotice.Heading && notices[0].Message.Contains("Signature check failed") && !File.Exists(System.IO.Path.Combine(h3Dir, UpdateErrorNotice.FileName)),
                    "H3: update-failed notice fires and consumes update-error.txt");
                Assert(notices.Count >= 2 && notices[1].Heading == StartupNoticeCoordinator.PortableFallbackHeading,
                    "H3: portable-fallback notice fires when TakeFallbackNotice returns true");
                Assert(notices.Count >= 3 && notices[2].Heading == AdapterMemory.Heading("missing") && notices[2].ShowDontRemind,
                    "H3: missing-adapter notice fires with DontRemind option");
                notices[2].OnDismissed();
                Assert(h3Settings.IsAdapterMissingNoticeDismissed(), "H3: dismissing missing-adapter notice persists opt-out");
            }
            finally
            {
                try { Directory.Delete(h3Dir, true); } catch { }
            }

            // --- H4: ThemeManager Personalize registry path ---
            Assert(ThemeManager.PersonalizeSubKey == @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "H4: PersonalizeSubKey has valid backslashes");
            using (RegistryKey pk = Registry.CurrentUser.OpenSubKey(ThemeManager.PersonalizeSubKey))
            {
                Assert(pk != null, "H4: HKCU Personalize registry key opens cleanly on Windows");
            }
            Assert(ThemeManager.ThemeFromAppsUseLightThemeValue(1) == AppTheme.Light
                && ThemeManager.ThemeFromAppsUseLightThemeValue(0) == AppTheme.Dark
                && ThemeManager.ThemeFromAppsUseLightThemeValue(null) == AppTheme.Dark,
                "H4: AppsUseLightTheme maps 1->Light, 0/null->Dark");

            // --- M2: OpenStorageFolder quotes explorer.exe path with spaces ---
            string spacedPath = @"C:\Users\Test User\AppData\Roaming\IPbind Beta\portable-fallback";
            ProcessStartInfo psi = RealSettingsAppService.BuildOpenFolderStartInfo(spacedPath);
            Assert(psi.FileName == "explorer.exe" && psi.Arguments == "\"" + spacedPath + "\"" && psi.UseShellExecute,
                "M2: OpenStorageFolder quotes path with spaces for explorer.exe");

            // --- H2: Fleet About Window Standard (Standards v0.1.63) ---
            AboutViewModel h2Vm = new AboutViewModel(new FakeSettingsAppService(false));
            AboutView h2View = new AboutView(h2Vm);
            ThemeManager.ApplyTheme(h2View.Resources, AppTheme.Dark);
            h2View.Measure(new Size(AboutWindow.DefaultWidth, AboutWindow.DefaultHeight));
            h2View.Arrange(new Rect(0, 0, AboutWindow.DefaultWidth, AboutWindow.DefaultHeight));
            h2View.UpdateLayout();
            TextBlock h2Ver = FindByAutomationId<TextBlock>(h2View, AutomationIds.AboutVersion);
            CheckBox h2Chk = FindByAutomationId<CheckBox>(h2View, AutomationIds.AboutLaunchUpdateCheck);
            Button h2CheckBtn = FindByAutomationId<Button>(h2View, AutomationIds.AboutCheckUpdatesButton);
            Button h2CloseBtn = FindByAutomationId<Button>(h2View, AutomationIds.AboutCloseButton);
            Assert(h2Ver != null && h2Ver.FontWeight == FontWeights.Bold, "H2: About version text is bold");
            Assert(h2Chk != null && string.Equals(h2Chk.Content as string, "Check for updates at launch (recommended)", StringComparison.Ordinal),
                "H2: About checkbox text matches Standards v0.1.63");
            Assert(h2CheckBtn != null && h2CloseBtn != null
                && h2CheckBtn.TransformToAncestor(h2View).Transform(new Point(0, 0)).X < h2CloseBtn.TransformToAncestor(h2View).Transform(new Point(0, 0)).X,
                "H2: About Check for updates is on the left and Close is on the right");
            string h2AllText = CollectAllText(h2View);
            Assert(h2AllText.Contains("ipbind.com") && h2AllText.Contains("GitHub project page"),
                "H2: About header has ipbind.com and GitHub project page links");
            Assert(h2AllText.Contains("App created by Andy Rostad") && !h2AllText.Contains("App created by Andy Rostad."),
                "H2: About has exact 'App created by Andy Rostad' credit without trailing period");
            Assert(h2AllText.Contains("Released under the MIT License"),
                "H2: About has 'Released under the MIT License'");

            // --- M3: Title bar follows AppTheme ---
            Assert(ThemeManager.TitleBarDarkModeValue(AppTheme.Dark) == 1 && ThemeManager.TitleBarDarkModeValue(AppTheme.Light) == 0,
                "M3: Title bar dark mode value follows AppTheme (Dark=1, Light=0)");
        }

        

        static void TestStage2Checks()
        {
            // 1. IP list viewport fits all 8 default addresses without scrolling (100/150/175, dark & light)
            int[] dpis = new int[] { 100, 150, 175 };
            foreach (AppTheme theme in new AppTheme[] { AppTheme.Dark, AppTheme.Light })
            {
                foreach (int dpi in dpis)
                {
                    string tag = theme + "@" + dpi + "%";
                    MainWindowViewModel mvm = new MainWindowViewModel(new FakeNetworkService(true));
                    mvm.Initialize();
                    MainWindowView mv = new MainWindowView(mvm);
                    ThemeManager.ApplyTheme(mv.Resources, theme);
                    // Client area of the default window: outer size minus the ~32 DIP title bar and borders.
                    LayoutControl(mv, 1120 - 16, MainWindow.DefaultHeightForTest - 40);
                    TextBox ipBox = FindByAutomationId<TextBox>(mv, AutomationIds.MainIpListTextBox);
                    int lines = 0;
                    if (ipBox != null)
                        foreach (string s in ipBox.Text.Replace("\r", "").Split('\n'))
                            if (s.Trim().Length > 0) lines++;
                    double lineH = 0, viewH = 0;
                    if (ipBox != null)
                    {
                        FormattedText ft = new FormattedText("10.10.10.98/24", System.Globalization.CultureInfo.InvariantCulture,
                            FlowDirection.LeftToRight, new Typeface(ipBox.FontFamily, ipBox.FontStyle, ipBox.FontWeight, ipBox.FontStretch),
                            ipBox.FontSize, Brushes.Black, 1.0);
                        lineH = ft.Height;
                        viewH = ipBox.ViewportHeight > 0 ? ipBox.ViewportHeight : ipBox.ActualHeight - ipBox.Padding.Top - ipBox.Padding.Bottom - 2;
                    }
                    bool fits = ipBox != null && lines == 8 && viewH + 0.5 >= 8 * lineH && ipBox.ExtentHeight <= ipBox.ViewportHeight + 0.5;
                    Assert(fits, "Stage2 IP list viewport fits all 8 default addresses without scrolling (" + tag + "): lines=" + lines
                        + " viewport=" + viewH.ToString("F1") + " extent=" + (ipBox != null ? ipBox.ExtentHeight.ToString("F1") : "null")
                        + " lineH=" + lineH.ToString("F2") + " need=" + (8 * lineH).ToString("F1"));
                }
            }

            // 2. Settings copy fixes
            SettingsView gen = new SettingsView(new SettingsViewModel(new FakeSettingsAppService(true), SettingsTab.General));
            ThemeManager.ApplyTheme(gen.Resources, AppTheme.Dark);
            LayoutControl(gen, 700, 520);
            string genText = CollectAllText(gen);
            Assert(genText.Contains("If you turned off any of these popups, you can turn them back on here."),
                "Stage2 Settings General uses generic dismissed-popups wording");
            Assert(!genText.Contains("Don't show this again") && !genText.Contains("ticked"),
                "Stage2 Settings General no longer quotes a checkbox label that does not exist");

            SettingsView gw = new SettingsView(new SettingsViewModel(new FakeSettingsAppService(true), SettingsTab.Gateway));
            ThemeManager.ApplyTheme(gw.Resources, AppTheme.Dark);
            LayoutControl(gw, 700, 520);
            string gwText = CollectAllText(gw);
            Assert(!gwText.Contains("steals internet routes"), "Stage2 Gateway copy no longer says equipment steals internet routes");
            Assert(gwText.Contains("By default IPbind doesn't add a gateway") && gwText.Contains("the added addresses only reach equipment in their own ranges") && gwText.Contains("regular internet connection, like Wi-Fi, keeps working as usual"),
                "Stage2 Gateway copy says IPbind adds no gateway by default and keeps the regular internet connection working");
            Assert(gwText.Contains("9999"), "Stage2 Gateway copy keeps the 9999 metric wording");
            Assert(gwText.Contains("adapter-wide") && gwText.Contains("and replace the DNS servers DHCP provided") && !gwText.Contains("and replaces the DNS servers") && gwText.Contains("Return to DHCP") && gwText.Contains("Keep DHCP"),
                "Stage2 Gateway copy says DNS is adapter-wide and replaces DHCP DNS until Return to DHCP, including Keep DHCP");
            Assert(gwText.Contains("Attach to address") && gwText.Contains("only to the gateway"),
                "Stage2 Gateway copy says Attach to address applies only to the gateway");

            string readme = ReadRepoFile("README.md");
            Assert(readme.Contains("adapter-wide") && readme.Contains("Return to DHCP"),
                "Stage2 README says DNS is adapter-wide until Return to DHCP");
            string help = ReadRepoFile("wpf/Services/HelpContent.cs");
            Assert(help.Contains("adapter-wide") && help.Contains("Return to DHCP"),
                "Stage2 Help text says DNS is adapter-wide until Return to DHCP");

            // 3. Privacy consent must not open synchronously from the setter (also when the view is loaded)
            bool promptSync = false;
            FakeSettingsAppService svc = new FakeSettingsAppService(true);
            svc.LaunchUpdateCheckEnabled = false;
            AboutViewModel avm = new AboutViewModel(svc, delegate { promptSync = true; return false; });
            avm.LaunchUpdateCheck = true;
            Assert(!promptSync, "Stage2 Setting AboutViewModel.LaunchUpdateCheck=true does not open privacy consent synchronously");
            Assert(!avm.LaunchUpdateCheck && !svc.LaunchUpdateCheckEnabled,
                "Stage2 Launch update check stays off until privacy consent is given");
        }

        static string ReadRepoFile(string rel)
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            for (int i = 0; i < 6 && dir != null; i++)
            {
                string cand = System.IO.Path.Combine(dir, rel);
                if (File.Exists(cand)) return File.ReadAllText(cand);
                dir = System.IO.Path.GetDirectoryName(dir);
            }
            return "";
        }








        static void TestStage10ButtonsAndGold()
        {
            Color gold = Color.FromRgb(0xEF, 0xB1, 0x00);
            // Prod 2.3.166 UiCopy constants and the colours WinForms derives for FlatStyle.Flat buttons.
            Color apply = Color.FromRgb(46, 125, 50);        // #2E7D32
            Color applyHover = Color.FromRgb(0x37, 0x96, 0x3C);
            Color applyPressed = Color.FromRgb(0x75, 0xBC, 0x79);
            Color applyDisabledText = Color.FromRgb(0x10, 0x29, 0x11);
            Color ret = Color.FromRgb(25, 90, 160);           // #195AA0
            Color retHover = Color.FromRgb(0x1E, 0x6C, 0xC0);
            Color retPressed = Color.FromRgb(0x68, 0x99, 0xD1);
            Color retDisabledText = Color.FromRgb(0x09, 0x1E, 0x35);

            foreach (AppTheme theme in new AppTheme[] { AppTheme.Dark, AppTheme.Light })
            {
                string tag = theme.ToString();
                DhcpReminderView warn = new DhcpReminderView();
                ThemeManager.ApplyTheme(warn.Resources, theme);
                LayoutControl(warn, 640, 700);

                // 1. Gold
                foreach (string key in new string[] { "DialogAmberBrush", "AmberTextBrush" })
                {
                    object o = warn.TryFindResource(key);
                    Assert(BrushColor(o as Brush) == gold, "Gold token " + key + " is #EFB100 (" + tag + "): " + BrushColor(o as Brush));
                }
                TextBlock eyebrow = null;
                List<DependencyObject> wt = new List<DependencyObject>();
                S9Walk(warn, wt);
                foreach (DependencyObject d in wt) { TextBlock tb = d as TextBlock; if (tb != null && tb.Text == "BEFORE YOU START") eyebrow = tb; }
                Color eyebrowWant = theme == AppTheme.Light ? Color.FromRgb(0x1C, 0x1D, 0x1F) : gold;
                Assert(eyebrow != null && BrushColor(eyebrow.Foreground) == eyebrowWant, "BEFORE YOU START eyebrow follows the warning-style rule (" + tag + "): " + BrushColor(eyebrow == null ? null : eyebrow.Foreground));
                List<Shape> tri = new List<Shape>();
                foreach (DependencyObject d in wt) { Shape s = d as Shape; if (s != null) tri.Add(s); }
                int goldShapes = 0, otherAmber = 0;
                foreach (Shape s in tri)
                {
                    Color f = BrushColor(s.Fill), st = BrushColor(s.Stroke);
                    if (f == gold || st == gold) goldShapes++;
                    if ((f.A > 0 && f != gold && IsAmberish(f)) || (st.A > 0 && st != gold && IsAmberish(st))) otherAmber++;
                }
                Assert(goldShapes >= 4 && otherAmber == 0, "Warning triangle and risk icons are #EFB100 (" + tag + "): gold shapes=" + goldShapes + " other amber=" + otherAmber);
                Color logWarnWant = theme == AppTheme.Light ? Color.FromRgb(0x1C, 0x1D, 0x1F) : gold;
                Assert(BrushColor(warn.TryFindResource("LogWarnBrush") as Brush) == logWarnWant, "LogWarnBrush follows the warning-style rule (" + tag + ")");

                MainWindowViewModel mainVm = new MainWindowViewModel(new FakeNetworkService(true), () => "19:12:30");
                mainVm.Initialize();
                MainWindowView main = new MainWindowView(mainVm);
                ThemeManager.ApplyTheme(main.Resources, theme);
                LayoutControl(main, 1120, 782);
                foreach (string key in new string[] { "DialogAmberBrush", "AmberTextBrush" })
                    Assert(BrushColor(main.TryFindResource(key) as Brush) == gold, "Main gold token " + key + " is #EFB100 (" + tag + "): " + BrushColor(main.TryFindResource(key) as Brush));
                Color mainLogWant = theme == AppTheme.Light ? Color.FromRgb(0x1C, 0x1D, 0x1F) : gold;
                Assert(BrushColor(main.TryFindResource("LogWarnBrush") as Brush) == mainLogWant, "Main LogWarnBrush follows the warning-style rule (" + tag + ")");

                // 2. Apply / Return colours, borders, glyphs, size, type
                Button applyBtn = FindByAutomationId<Button>(main, AutomationIds.MainApplyButton);
                Button retBtn = FindByAutomationId<Button>(main, AutomationIds.MainReturnToDhcpButton);
                S10Action(applyBtn, "Apply", apply, applyHover, applyPressed, applyDisabledText, tag);
                S10Action(retBtn, "Return", ret, retHover, retPressed, retDisabledText, tag);
                Assert(applyBtn != null && applyBtn.Content is string && (string)applyBtn.Content == "Apply Static IPs", "Apply has no glyph prefix, as in prod (" + tag + "): " + (applyBtn == null ? "null" : applyBtn.Content.GetType().Name));
                Assert(retBtn != null && retBtn.Content is string && (string)retBtn.Content == "Return to DHCP", "Return has no glyph prefix, as in prod (" + tag + "): " + (retBtn == null ? "null" : retBtn.Content.GetType().Name));
                Assert(applyBtn != null && Math.Abs(applyBtn.Height - 58) < 0.1 && Math.Abs(applyBtn.FontSize - 16) < 0.1 && applyBtn.FontWeight == FontWeights.Bold, "Apply keeps 58 DIP and 16 Bold (" + tag + ")");
                Assert(retBtn != null && Math.Abs(retBtn.Height - 58) < 0.1 && Math.Abs(retBtn.FontSize - 16) < 0.1 && retBtn.FontWeight == FontWeights.Bold, "Return keeps 58 DIP and 16 Bold (" + tag + ")");

                // 3. Replica identical to main Return
                Border replica = null;
                foreach (DependencyObject d in wt)
                {
                    Border b = d as Border;
                    TextBlock t = b == null ? null : b.Child as TextBlock;
                    if (t != null && t.Text == "Return to DHCP") replica = b;
                }
                TextBlock rt = replica == null ? null : replica.Child as TextBlock;
                Assert(replica != null && BrushColor(replica.Background) == ret, "Replica fill equals main Return #195AA0 (" + tag + "): " + BrushColor(replica == null ? null : replica.Background));
                Assert(replica != null && S9Radius(replica.CornerRadius, 0), "Replica corners are square like main Return (" + tag + "): " + (replica == null ? "null" : replica.CornerRadius.ToString()));
                Assert(replica != null && replica.BorderThickness.Left == 0 && replica.BorderThickness.Top == 0, "Replica has no border, like prod Return (" + tag + ")");
                Assert(rt != null && retBtn != null && Math.Abs(rt.FontSize - retBtn.FontSize) < 0.1 && rt.FontWeight == retBtn.FontWeight && BrushColor(rt.Foreground) == Colors.White, "Replica type equals main Return 16 Bold white (" + tag + "): " + (rt == null ? "null" : rt.FontSize + " " + rt.FontWeight));
                Assert(replica != null && replica.Child is TextBlock, "Replica has no glyph, like main Return (" + tag + ")");

                // 4. Dialog footer buttons share the main secondary style family
                Button saveList = FindByAutomationId<Button>(main, AutomationIds.MainSaveListButton);
                NoticeDialogView notice = new NoticeDialogView("Adapter not connected", "The adapter is not connected.", true);
                PrivacyConsentView privacy = new PrivacyConsentView("Privacy");
                AboutView about = new AboutView(new AboutViewModel(new FakeSettingsAppService(false)));
                SettingsView settings = new SettingsView(new SettingsViewModel(new FakeSettingsAppService(true), SettingsTab.General));
                HelpView help = new HelpView(new HelpViewModel(HelpTopicRegistry.CidrTopicId));
                FrameworkElement[] roots = new FrameworkElement[] { warn, warn, notice, privacy, privacy, about, about, settings, settings, help };
                string[] ids = new string[] { AutomationIds.DhcpReminderContinueButton, AutomationIds.DhcpReminderExitButton, AutomationIds.NoticeOkButton, AutomationIds.PrivacyAgreeButton, AutomationIds.PrivacyCancelButton, AutomationIds.AboutCheckUpdatesButton, AutomationIds.AboutCloseButton, AutomationIds.SettingsSaveButton, AutomationIds.SettingsCloseButton, AutomationIds.HelpCloseButton };
                for (int i = 0; i < roots.Length; i++)
                {
                    ThemeManager.ApplyTheme(roots[i].Resources, theme);
                    LayoutControl(roots[i], roots[i] == help ? 980 : roots[i] == notice ? 520 : 640, 700);
                    Button b = FindByAutomationId<Button>(roots[i], ids[i]);
                    Border bd = b == null ? null : FindTemplateBorder(b);
                    Border sb = saveList == null ? null : FindTemplateBorder(saveList);
                    bool same = b != null && saveList != null && bd != null && sb != null
                        && BrushColor(b.Background) == BrushColor(saveList.Background)
                        && BrushColor(b.BorderBrush) == BrushColor(saveList.BorderBrush)
                        && b.BorderThickness == saveList.BorderThickness
                        && bd.CornerRadius == sb.CornerRadius
                        && Math.Abs(b.FontSize - saveList.FontSize) < 0.1
                        && b.FontWeight == saveList.FontWeight
                        && S10TriggerBrush(b, "IsMouseOver") == S10TriggerBrush(saveList, "IsMouseOver")
                        && S10TriggerBrush(b, "IsPressed") == S10TriggerBrush(saveList, "IsPressed");
                    Assert(same, "Dialog footer button " + ids[i] + " shares main secondary style (" + tag + "): fill=" + BrushColor(b == null ? null : b.Background) + " vs " + BrushColor(saveList == null ? null : saveList.Background) + " border=" + BrushColor(b == null ? null : b.BorderBrush) + " vs " + BrushColor(saveList == null ? null : saveList.BorderBrush) + " font=" + (b == null ? 0 : b.FontSize) + "/" + (b == null ? "" : b.FontWeight.ToString()) + " vs " + (saveList == null ? 0 : saveList.FontSize));
                }

                // 5. Every button radius 0
                FrameworkElement[] all = new FrameworkElement[] { warn, notice, privacy, about, settings, help, main };
                foreach (FrameworkElement root in all)
                {
                    List<DependencyObject> tree = new List<DependencyObject>();
                    S9Walk(root, tree);
                    int n = 0, bad = 0;
                    foreach (DependencyObject d in tree)
                    {
                        Button b = d as Button;
                        if (b == null) continue;
                        Border bd = FindTemplateBorder(b);
                        if (bd == null) continue;
                        n++;
                        if (!S9Radius(bd.CornerRadius, 0)) bad++;
                    }
                    Assert(n > 0 && bad == 0, "All buttons have radius 0 (" + root.GetType().Name + ", " + tag + "): buttons=" + n + " rounded=" + bad);
                }
                object tok = main.TryFindResource("ButtonCornerRadius");
                Assert(tok is CornerRadius && S9Radius((CornerRadius)tok, 0), "Design token ButtonCornerRadius is 0 (" + tag + ")");
                Assert(BrushColor(main.TryFindResource("ApplyBgBrush") as Brush) == apply && BrushColor(main.TryFindResource("ReturnBgBrush") as Brush) == ret, "Apply/Return tokens equal prod constants (" + tag + ")");
            }
        }

        static bool IsAmberish(Color c)
        {
            return c.R > 120 && c.G > 70 && c.B < 140 && c.R >= c.G && c.G > c.B + 20;
        }

        static Color S10TriggerBrush(Button b, string property)
        {
            if (b == null || b.Template == null) return Colors.Transparent;
            foreach (Trigger t in b.Template.Triggers)
            {
                if (t.Property == null || t.Property.Name != property) continue;
                foreach (SetterBase sb in t.Setters)
                {
                    Setter s = sb as Setter;
                    if (s == null || s.Property != Border.BackgroundProperty) continue;
                    Brush direct = s.Value as Brush;
                    if (direct != null) return BrushColor(direct);
                    DynamicResourceExtension dyn = s.Value as DynamicResourceExtension;
                    if (dyn != null) return BrushColor(b.TryFindResource(dyn.ResourceKey) as Brush);
                }
            }
            return Colors.Transparent;
        }

        static void S10Action(Button b, string name, Color normal, Color hover, Color pressed, Color disabledText, string tag)
        {
            Border bd = b == null ? null : FindTemplateBorder(b);
            Assert(b != null && BrushColor(b.Background) == normal, name + " normal fill equals prod " + normal + " (" + tag + "): " + BrushColor(b == null ? null : b.Background));
            Assert(b != null && S10TriggerBrush(b, "IsMouseOver") == hover, name + " hover fill equals prod flat hover " + hover + " (" + tag + "): " + S10TriggerBrush(b, "IsMouseOver"));
            Assert(b != null && S10TriggerBrush(b, "IsPressed") == pressed, name + " pressed fill equals prod flat pressed " + pressed + " (" + tag + "): " + S10TriggerBrush(b, "IsPressed"));
            Assert(bd != null && bd.BorderThickness.Left == 0 && bd.BorderThickness.Top == 0, name + " has prod BorderSize 0 (" + tag + "): " + (bd == null ? "null" : bd.BorderThickness.ToString()));
            if (b != null)
            {
                b.IsEnabled = false;
                b.ApplyTemplate();
                LayoutControl(b, b.ActualWidth > 0 ? b.ActualWidth : 200, 58);
                bd = FindTemplateBorder(b);
                Color fill = BrushColor(bd == null ? null : bd.Background);
                Assert(Math.Abs(b.Opacity - 1) < 0.01 && fill == normal && BrushColor(b.Foreground) == disabledText,
                    name + " disabled keeps prod fill and uses prod disabled text " + disabledText + " (" + tag + "): opacity=" + b.Opacity + " fill=" + fill + " text=" + BrushColor(b.Foreground));
                b.IsEnabled = true;
            }
        }


        static void TestStage10BetaIconGold()
        {
            string path = System.IO.Path.Combine(Environment.CurrentDirectory, "app-beta.ico");
            if (!File.Exists(path)) path = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "app-beta.ico");
            Assert(File.Exists(path), "Beta icon app-beta.ico found for gold check: " + path);
            if (!File.Exists(path)) return;
            int gold = 0, oldAmber = 0;
            using (FileStream fs = File.OpenRead(path))
            {
                IconBitmapDecoder dec = new IconBitmapDecoder(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                foreach (BitmapFrame frame in dec.Frames)
                {
                    FormatConvertedBitmap conv = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
                    int stride = conv.PixelWidth * 4;
                    byte[] px = new byte[stride * conv.PixelHeight];
                    conv.CopyPixels(px, stride, 0);
                    for (int i = 0; i < px.Length; i += 4)
                    {
                        if (px[i + 3] < 250) continue;
                        if (px[i + 2] == 0xEF && px[i + 1] == 0xB1 && px[i] == 0x00) gold++;
                        if (px[i + 2] == 0xFF && px[i + 1] == 0xC8 && px[i] == 0x3D) oldAmber++;
                    }
                }
            }
            Assert(gold > 0 && oldAmber == 0, "Beta icon glyph is #EFB100: gold=" + gold + " old #FFC83D=" + oldAmber);
        }

        static void TestStage9ProdGaps()
        {
            foreach (AppTheme theme in new AppTheme[] { AppTheme.Dark, AppTheme.Light })
            {
                string tag = theme.ToString();
                bool dark = theme == AppTheme.Dark;
                Color muted = dark ? Color.FromRgb(0xC8, 0xC8, 0xC8) : Color.FromRgb(0x5A, 0x5A, 0x5A);
                Color panel = dark ? Color.FromRgb(0x1F, 0x1F, 0x1F) : Colors.White;
                Color panelBorder = dark ? Color.FromRgb(0x3A, 0x3A, 0x3A) : Color.FromRgb(0xC8, 0xC8, 0xC8);
                Color footerColor = dark ? Color.FromRgb(0x20, 0x20, 0x20) : Color.FromRgb(0xEB, 0xEB, 0xEB);

                DhcpReminderView warn = new DhcpReminderView();
                ThemeManager.ApplyTheme(warn.Resources, theme);
                LayoutControl(warn, 640, 700);
                List<DependencyObject> all = new List<DependencyObject>();
                S9Walk(warn, all);
                string[] mutedTexts = new string[] {
                    "Clicking it removes the addresses you bound and returns your selected interface to DHCP, ready for a live network.",
                    "If you skip it and plug into a live network (office, home, or public):",
                    "No web, email, or network drives until the addresses are removed.",
                    "One of your addresses may already belong to something on that network.",
                    "Network admins may block your laptop until it\u2019s sorted out."
                };
                foreach (string s in mutedTexts)
                {
                    TextBlock found = null;
                    foreach (DependencyObject d in all)
                    {
                        TextBlock tb = d as TextBlock;
                        if (tb != null && tb.Text == s) found = tb;
                    }
                    Color c = BrushColor(found == null ? null : found.Foreground);
                    Color wantMuted = muted;
                    Assert(found != null && c == wantMuted, "Warning muted text matches prod " + wantMuted + " (" + tag + "): " + c + " / " + s);
                }
                Border card = null;
                foreach (DependencyObject d in all)
                {
                    TextBlock tb = d as TextBlock;
                    if (tb != null && tb.Text == "Look for this button in the main window")
                    {
                        DependencyObject p = VisualTreeHelper.GetParent(tb);
                        while (p != null && !(p is Border)) p = VisualTreeHelper.GetParent(p);
                        card = p as Border;
                    }
                }
                Color cardColor = BrushColor(card == null ? null : card.Background);
                Color cardEdge = BrushColor(card == null ? null : card.BorderBrush);
                Assert(card != null && cardColor == panel, "Warning replica panel matches prod " + panel + " (" + tag + "): " + cardColor);
                Assert(card != null && cardEdge == panelBorder, "Warning replica panel border matches prod " + panelBorder + " (" + tag + "): " + cardEdge);

                NoticeDialogView notice = new NoticeDialogView("Adapter not connected", "The remembered adapter 'Nonexistent-UIA-Adapter' (Test Missing NIC, MAC AA-BB-CC-DD-EE-FF) isn't connected. Plug it in and click Refresh, or pick a different interface.", true);
                NoticeDialogView update = new NoticeDialogView("Update failed", "The update failed.", false);
                PrivacyConsentView privacy = new PrivacyConsentView("Privacy");
                AboutView about = new AboutView(new AboutViewModel(new FakeSettingsAppService(false)));
                SettingsView settings = new SettingsView(new SettingsViewModel(new FakeSettingsAppService(true), SettingsTab.General));
                HelpView help = new HelpView(new HelpViewModel(HelpTopicRegistry.CidrTopicId));
                MainWindowViewModel mainVm = new MainWindowViewModel(new FakeNetworkService(true), () => "19:12:30");
                mainVm.Initialize();
                MainWindowView main = new MainWindowView(mainVm);
                FrameworkElement[] views = new FrameworkElement[] { warn, notice, update, privacy, about, settings, help, main };
                string[] names = new string[] { "warning", "notice", "update failed", "privacy", "about", "settings", "help", "main" };
                for (int i = 0; i < views.Length; i++)
                {
                    ThemeManager.ApplyTheme(views[i].Resources, theme);
                    double w = views[i] == main ? 1120 : views[i] == help ? 980 : views[i] == notice || views[i] == update ? 520 : 640;
                    double h = views[i] == main ? 782 : 700;
                    LayoutControl(views[i], w, h);
                    List<DependencyObject> tree = new List<DependencyObject>();
                    S9Walk(views[i], tree);
                    int buttonCount = 0, badButtons = 0, checkCount = 0, badChecks = 0;
                    double expectedCheckRadius = views[i] == main ? 2 : 3;
                    string details = "";
                    foreach (DependencyObject d in tree)
                    {
                        Button b = d as Button;
                        if (b != null)
                        {
                            b.ApplyTemplate();
                            Border bd = b.Template == null ? null : b.Template.FindName("Bd", b) as Border;
                            if (bd != null)
                            {
                                buttonCount++;
                                if (!S9Radius(bd.CornerRadius, 0)) { badButtons++; details += " " + (b.Content as string ?? AutomationProperties.GetAutomationId(b)) + "=" + bd.CornerRadius.TopLeft; }
                            }
                        }
                        CheckBox cb = d as CheckBox;
                        if (cb != null)
                        {
                            Border box = FindNamedBorder(cb, "Box");
                            if (box != null)
                            {
                                checkCount++;
                                if (!S9Radius(box.CornerRadius, expectedCheckRadius)) badChecks++;
                            }
                        }
                    }
                    Assert(buttonCount > 0 && badButtons == 0, "Buttons are square as in prod: " + names[i] + " (" + tag + "), checked=" + buttonCount + ", rounded=" + badButtons + details);
                    if (checkCount > 0)
                        Assert(badChecks == 0, "Checkboxes use prod " + expectedCheckRadius + " DIP radius: " + names[i] + " (" + tag + "), checked=" + checkCount + ", different=" + badChecks);
                }
                CheckBox ack = FindByAutomationId<CheckBox>(warn, AutomationIds.DhcpReminderUnderstandCheck);
                if (ack != null)
                {
                    ack.IsChecked = true;
                    LayoutControl(warn, 640, 700);
                    Border box = FindNamedBorder(ack, "Box");
                    Assert(box != null && BrushColor(box.Background) == Color.FromRgb(25, 90, 160), "Checked warning checkbox keeps #195AA0 (" + tag + ")");
                }

                TextBlock msg = FindByAutomationId<TextBlock>(notice, AutomationIds.NoticeMessage);
                TextBlock natural = new TextBlock
                {
                    Text = msg == null ? "" : msg.Text,
                    FontFamily = notice.FontFamily,
                    FontSize = 15,
                    TextWrapping = TextWrapping.Wrap
                };
                TextOptions.SetTextFormattingMode(natural, TextFormattingMode.Display);
                double msgWidth = msg == null ? 456 : msg.ActualWidth;
                natural.Measure(new Size(msgWidth, double.PositiveInfinity));
                if (msg != null) msg.Measure(new Size(msgWidth, double.PositiveInfinity));
                Assert(msg != null && double.IsNaN(msg.LineHeight) && Math.Abs(msg.ActualHeight - natural.DesiredSize.Height) <= 1.5,
                    "Notice message uses natural prod line spacing (" + tag + "): lineHeight=" + (msg == null ? double.NaN : msg.LineHeight) + " actual=" + (msg == null ? 0 : msg.ActualHeight) + " natural=" + natural.DesiredSize.Height);

                CheckBox dontShow = FindByAutomationId<CheckBox>(warn, AutomationIds.DhcpReminderDontShowCheck);
                Assert(dontShow != null && BrushColor(dontShow.Foreground) == muted, "Warning don't-show text matches prod muted " + muted + " (" + tag + "): " + BrushColor(dontShow == null ? null : dontShow.Foreground));

                S9Footer(settings, AutomationIds.SettingsCloseButton, footerColor, "Settings", tag);
                S9Footer(help, AutomationIds.HelpCloseButton, footerColor, "Help", tag);
            }
        }

        static void S9Footer(FrameworkElement root, string id, Color expected, string name, string tag)
        {
            DependencyObject p = FindByAutomationId<Button>(root, id);
            if (p != null) p = VisualTreeHelper.GetParent(p);
            while (p != null)
            {
                Border b = p as Border;
                if (b != null && b.BorderThickness.Top > 0 && b.ActualWidth >= root.ActualWidth - 1)
                {
                    Color c = BrushColor(b.Background);
                    Assert(c == expected, name + " footer uses dialog band " + expected + " (" + tag + "): " + c);
                    return;
                }
                p = VisualTreeHelper.GetParent(p);
            }
            Assert(false, name + " footer band found (" + tag + ")");
        }

        static bool S9Radius(CornerRadius r, double v)
        {
            return Math.Abs(r.TopLeft - v) < 0.01 && Math.Abs(r.TopRight - v) < 0.01 && Math.Abs(r.BottomLeft - v) < 0.01 && Math.Abs(r.BottomRight - v) < 0.01;
        }

        static void S9Walk(DependencyObject root, List<DependencyObject> list)
        {
            if (root == null) return;
            list.Add(root);
            int n = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++) S9Walk(VisualTreeHelper.GetChild(root, i), list);
        }

        static void TestStage8IconsAndFooters()
        {
            foreach (AppTheme theme in new AppTheme[] { AppTheme.Dark, AppTheme.Light })
            {
                string tag = theme.ToString();
                Color amber = Color.FromRgb(0xEF, 0xB1, 0x00); // Andy: every gold/amber element is #EFB100
                DhcpReminderView view = new DhcpReminderView();
                ThemeManager.ApplyTheme(view.Resources, theme);
                LayoutControl(view, 640, 700);
                string[] heads = new string[] { "Your laptop may not have internet", "You could knock an existing device offline", "You could set off security alerts" };
                for (int i = 0; i < 3; i++)
                {
                    FrameworkElement icon = S8RowIcon(view, heads[i]);
                    List<Shape> shapes = new List<Shape>();
                    S8Shapes(icon, shapes);
                    Assert(icon != null && Math.Abs(icon.Width - 22) < 0.01 && Math.Abs(icon.Height - 22) < 0.01 && Math.Abs(icon.ActualWidth - 22) <= 0.5 && Math.Abs(icon.ActualHeight - 22) <= 0.5,
                        "Risk icon " + (i + 1) + " is prod 22 DIP (" + tag + "): " + (icon == null ? "null" : icon.ActualWidth + "x" + icon.ActualHeight + " desired " + icon.Width));
                    string geometry = "";
                    bool colorOk = shapes.Count > 0, strokeOk = shapes.Count > 0;
                    foreach (Shape sh in shapes)
                    {
                        System.Windows.Shapes.Path path = sh as System.Windows.Shapes.Path;
                        if (path != null && path.Data != null && BrushColor(path.Stroke) == amber) geometry += NormalizePath(path.Data) + ";";
                        else if (path != null && path.Data != null) geometry += NormalizePath(path.Data) + ";";
                    }
                    Viewbox vb = icon as Viewbox;
                    Canvas canvas = vb == null ? null : vb.Child as Canvas;
                    bool strokes = shapes.Count > 0;
                    double scale = canvas != null && canvas.Width > 0 && icon != null ? icon.ActualWidth / canvas.Width : 1;
                    int amberCount = 0;
                    foreach (Shape sh in shapes)
                    {
                        Color c = BrushColor(sh.Stroke);
                        if (c == amber) { amberCount++; if (Math.Abs(sh.StrokeThickness * scale - 1.6) > 0.05) strokes = false; }
                        else if (c != Colors.Transparent)
                        {
                            Color body = BrushColor(view.Background);
                            if (c != body && c != Color.FromRgb(0xFF, 0xF8, 0xDB)) { colorOk = false; strokes = false; }
                        }
                    }
                    colorOk = colorOk && amberCount > 0;
                    Assert(colorOk, "Risk icon " + (i + 1) + " uses prod amber " + amber + " (" + tag + ")");
                    Assert(strokes, "Risk icon " + (i + 1) + " uses prod 1.6 stroke (" + tag + ")");
                    if ((i == 0 || i == 1) && canvas != null)
                    {
                        Rect bounds = Rect.Empty;
                        foreach (Shape sh in shapes)
                        {
                            if (BrushColor(sh.Stroke) != amber) continue;
                            GeneralTransform tr = sh.TransformToAncestor(canvas);
                            Geometry rendered = sh.RenderedGeometry;
                            if (rendered != null) bounds.Union(tr.TransformBounds(rendered.Bounds));
                        }
                        // Prod geometry centerlines: globe spans x=3..19; devices span x=2.5..19.5.
                        double left = i == 0 ? 3.0 : 2.5;
                        double right = i == 0 ? 19.0 : 19.5;
                        Assert(!bounds.IsEmpty && Math.Abs(bounds.Left - left) <= 0.3 && Math.Abs(bounds.Right - right) <= 0.3,
                            "Risk icon " + (i + 1) + " rendered bounds match prod (" + tag + "): " + bounds);
                    }
                    bool shapeOk = canvas != null && Math.Abs(canvas.Width - 22) < 0.1;
                    if (i == 0) shapeOk = shapeOk && geometry.Contains("M3,11") && geometry.Contains("C");
                    if (i == 1) shapeOk = shapeOk && geometry.Contains("M6,10");
                    if (i == 2) shapeOk = shapeOk && geometry.Contains("M11,7.5");
                    Assert(shapeOk, "Risk icon " + (i + 1) + " matches prod glyph shape (" + tag + "): " + geometry);
                }
            }

            foreach (bool both in new bool[] { true, false })
            {
                NoticeDialogView notice = new NoticeDialogView("Adapter not connected", "The adapter is not connected.", both);
                ThemeManager.ApplyTheme(notice.Resources, AppTheme.Dark);
                notice.Measure(new Size(520, double.PositiveInfinity));
                LayoutControl(notice, 520, 360);
                string tag = both ? "adapter" : "update failed";
                Border footer = FindByAutomationId<Border>(notice, AutomationIds.NoticeFooter);
                Button ok = FindByAutomationId<Button>(notice, AutomationIds.NoticeOkButton);
                CheckBox chk = FindByAutomationId<CheckBox>(notice, AutomationIds.NoticeDontRemindCheck);
                Assert(ok != null && Math.Abs(ok.ActualWidth - 150) < 0.6 && Math.Abs(ok.ActualHeight - 40) < 0.6,
                    "Notice OK is prod 150x40 (" + tag + "): " + (ok == null ? "null" : ok.ActualWidth + "x" + ok.ActualHeight));
                Assert(ok != null && Math.Abs(ok.FontSize - 13.5) < 0.1 && ok.FontWeight == FontWeights.Normal,
                    "Notice OK uses the shared secondary button type, 13.5 regular (" + tag + ")");
                if (footer != null && ok != null)
                {
                    Point p = ok.TranslatePoint(new Point(0, 0), footer);
                    double right = footer.ActualWidth - p.X - ok.ActualWidth;
                    double bottom = footer.ActualHeight - p.Y - ok.ActualHeight;
                    Assert(Math.Abs(right - 32) <= 1 && Math.Abs(bottom - 22) <= 1,
                        "Notice OK keeps prod footer padding 32 right / 22 bottom (" + tag + "): " + right + "," + bottom);
                    if (both)
                    {
                        Assert(footer.ActualHeight >= 18 + 26 + 16 + 40 + 22 && footer.ActualHeight <= 18 + 32 + 16 + 40 + 22 + 2,
                            "Notice footer is prod stacked height (" + tag + "): " + footer.ActualHeight);
                        if (chk != null)
                        {
                            Point c = chk.TranslatePoint(new Point(0, 0), footer);
                            Assert(Math.Abs(c.X - 32) <= 1 && c.Y >= 17 && p.Y >= c.Y + chk.ActualHeight + 15,
                                "Notice checkbox sits above OK with prod spacing (" + tag + ")");
                        }
                        else Assert(false, "Notice checkbox present (" + tag + ")");
                    }
                    else
                    {
                        Assert(footer.ActualHeight >= 80 && footer.ActualHeight <= 82,
                            "Notice footer without checkbox is prod 80 DIP (" + tag + "): " + footer.ActualHeight);
                    }
                }
                else Assert(false, "Notice footer and OK present (" + tag + ")");
            }

            DhcpReminderView warn = new DhcpReminderView();
            ThemeManager.ApplyTheme(warn.Resources, AppTheme.Dark);
            LayoutControl(warn, 640, 700);
            S8Button(warn, AutomationIds.DhcpReminderContinueButton, 150, 150, 40);
            S8Button(warn, AutomationIds.DhcpReminderExitButton, 150, 150, 40);

            PrivacyConsentView privacy = new PrivacyConsentView("Privacy");
            ThemeManager.ApplyTheme(privacy.Resources, AppTheme.Dark);
            LayoutControl(privacy, 540, 420);
            S8Button(privacy, AutomationIds.PrivacyAgreeButton, 100, 100, 32);
            S8Button(privacy, AutomationIds.PrivacyCancelButton, 98, 98, 32);

            AboutView about = new AboutView(new AboutViewModel(new FakeSettingsAppService(false)));
            ThemeManager.ApplyTheme(about.Resources, AppTheme.Dark);
            LayoutControl(about, 520, 460);
            S8Button(about, AutomationIds.AboutCheckUpdatesButton, 96, 0, 32);
            S8Button(about, AutomationIds.AboutCloseButton, 96, 0, 32);

            SettingsView settings = new SettingsView(new SettingsViewModel(new FakeSettingsAppService(true), SettingsTab.General));
            ThemeManager.ApplyTheme(settings.Resources, AppTheme.Dark);
            LayoutControl(settings, 600, 600);
            S8Button(settings, AutomationIds.SettingsSaveButton, 96, 0, 32);
            S8Button(settings, AutomationIds.SettingsCloseButton, 96, 0, 32);

            HelpView help = new HelpView(new HelpViewModel(HelpTopicRegistry.CidrTopicId));
            ThemeManager.ApplyTheme(help.Resources, AppTheme.Dark);
            LayoutControl(help, 980, 680);
            S8Button(help, AutomationIds.HelpCloseButton, 96, 0, 32);
        }

        static void S8Button(FrameworkElement root, string id, double width, double exact, double height)
        {
            Button b = FindByAutomationId<Button>(root, id);
            bool ok = b != null && Math.Abs(b.ActualHeight - height) < 0.6 && Math.Abs(b.FontSize - 13.5) < 0.1
                && (exact > 0 ? Math.Abs(b.ActualWidth - exact) < 0.6 : b.ActualWidth >= width - 0.6 && Math.Abs(b.MinWidth - width) < 0.6);
            Assert(ok, "Dialog footer button " + id + " uses prod size tokens: " + (b == null ? "null" : b.ActualWidth + "x" + b.ActualHeight + " font=" + b.FontSize + " min=" + b.MinWidth));
        }

        static string NormalizePath(Geometry g)
        {
            // PathGeometry string form may differ; keep original when available.
            return g.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        static FrameworkElement S8RowIcon(DependencyObject root, string head)
        {
            Grid g = root as Grid;
            if (g != null && g.Children.Count == 2)
            {
                StackPanel sp = g.Children[1] as StackPanel;
                if (sp != null && sp.Children.Count > 0)
                {
                    TextBlock t = sp.Children[0] as TextBlock;
                    if (t != null && t.Text == head) return g.Children[0] as FrameworkElement;
                }
            }
            int n = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                FrameworkElement found = S8RowIcon(VisualTreeHelper.GetChild(root, i), head);
                if (found != null) return found;
            }
            return null;
        }

        static void S8Shapes(DependencyObject root, List<Shape> list)
        {
            if (root == null) return;
            Shape sh = root as Shape;
            if (sh != null) list.Add(sh);
            int n = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++) S8Shapes(VisualTreeHelper.GetChild(root, i), list);
        }

        static void TestStage7ProdGaps()
        {
            DhcpReminderView view = new DhcpReminderView();
            ThemeManager.ApplyTheme(view.Resources, AppTheme.Dark);
            view.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            LayoutControl(view, 640, 700);

            FrameworkElement icon = FindByAutomationId<FrameworkElement>(view, AutomationIds.DhcpReminderWarningIcon);
            bool filled = false;
            if (icon != null) filled = HasFilledTriangle(icon);
            Assert(filled, "Startup warning header triangle is a filled amber vector");

            Button cont = FindByAutomationId<Button>(view, AutomationIds.DhcpReminderContinueButton);
            Assert(cont != null && !cont.IsEnabled, "Continue is disabled for disabled-look check");
            Border bd = cont == null ? null : FindTemplateBorder(cont);
            Color bg = BrushColor(bd == null ? null : bd.Background);
            Assert(cont != null && Math.Abs(cont.Opacity - 0.45) < 0.01, "Disabled Continue uses the shared secondary disabled look (opacity 0.45): " + (cont == null ? "null" : cont.Opacity.ToString()));
            Assert(IsGray(bg), "Disabled primary button uses prod gray fill, got " + bg);

            CheckBox ack = FindByAutomationId<CheckBox>(view, AutomationIds.DhcpReminderUnderstandCheck);
            Border box = ack == null ? null : FindNamedBorder(ack, "Box");
            Assert(box != null && Math.Abs(box.CornerRadius.TopLeft - 3) < 0.01 && Math.Abs(box.CornerRadius.TopRight - 3) < 0.01, "Checkbox corners use prod 3 DIP radius, radius=" + (box == null ? "null" : box.CornerRadius.TopLeft.ToString()));

            Border footer = FindByAutomationId<Border>(view, AutomationIds.DhcpReminderFooter);
            Color footerC = BrushColor(footer == null ? null : footer.Background);
            Color bodyC = BrushColor(view.Background);
            Assert(footer != null && footerC.R == 0x20 && footerC.G == 0x20 && footerC.B == 0x20, "Warning footer band is prod dark #202020, got " + footerC);
            Assert(footerC.R < bodyC.R || footerC.G < bodyC.G, "Warning footer band is darker than the body footer=" + footerC + " body=" + bodyC);

            NoticeDialogView notice = new NoticeDialogView("Saved adapter not found", "The adapter is not connected.", true);
            ThemeManager.ApplyTheme(notice.Resources, AppTheme.Dark);
            LayoutControl(notice, 520, 280);
            Border nf = FindByAutomationId<Border>(notice, AutomationIds.NoticeFooter);
            Color nc = BrushColor(nf == null ? null : nf.Background);
            Assert(nf != null && nc.R == 0x20 && nc.G == 0x20 && nc.B == 0x20, "Notice footer band is prod dark #202020, got " + nc);

        }

        static bool HasFilledTriangle(DependencyObject root)
        {
            System.Windows.Shapes.Path p = root as System.Windows.Shapes.Path;
            if (p != null && p.Fill != null && !(p.Fill is SolidColorBrush && ((SolidColorBrush)p.Fill).Color.A == 0))
                return true;
            int n = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++) if (HasFilledTriangle(VisualTreeHelper.GetChild(root, i))) return true;
            return false;
        }

        static Border FindTemplateBorder(Control c)
        {
            c.ApplyTemplate();
            if (c.Template == null) return null;
            return c.Template.FindName("Bd", c) as Border;
        }

        static Border FindNamedBorder(Control c, string name)
        {
            c.ApplyTemplate();
            if (c.Template == null) return null;
            return c.Template.FindName(name, c) as Border;
        }

        static Color BrushColor(Brush b)
        {
            SolidColorBrush s = b as SolidColorBrush;
            return s == null ? Colors.Transparent : s.Color;
        }

        static bool IsGray(Color c)
        {
            return c.A == 255 && Math.Abs(c.R - c.G) < 8 && Math.Abs(c.G - c.B) < 8 && c.R < 0x60;
        }

        static void TestStartupWarningMatchesProd()
        {
            DhcpReminderView view = new DhcpReminderView();
            view.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            LayoutControl(view, 640, 620);
            string all = CollectText(view);
            string[] required = new string[] {
                "Return to DHCP before joining a live network",
                "The addresses you bind using this app stay on your selected interface until you click the ",
                "Look for this button in the main window",
                "If you skip it and plug into a live network (office, home, or public):",
                "Your laptop may not have internet",
                "No web, email, or network drives until the addresses are removed.",
                "You could knock an existing device offline",
                "One of your addresses may already belong to something on that network.",
                "You could set off security alerts",
                "I\u2019ll click Return to DHCP before I plug into a live network",
                "Don\u2019t show this again"
            };
            foreach (string s in required)
                Assert(all.Contains(s), "Startup warning contains prod copy: " + s);
            Assert(!all.Contains("No internet or corporate access"), "Startup warning does not use rewritten bullet copy");
            Assert(!all.Contains("I understand I must click"), "Startup warning acknowledgement matches prod wording");
            Assert(!all.Contains("Don't show this reminder again"), "Startup warning dont-show label matches prod wording");

            CheckBox ack = FindByAutomationId<CheckBox>(view, AutomationIds.DhcpReminderUnderstandCheck);
            CheckBox again = FindByAutomationId<CheckBox>(view, AutomationIds.DhcpReminderDontShowCheck);
            Button cont = FindByAutomationId<Button>(view, AutomationIds.DhcpReminderContinueButton);
            Assert(ack != null && ack.IsChecked != true, "Startup warning acknowledgement starts unchecked");
            Assert(again != null && again.IsChecked != true, "Startup warning dont-show starts unchecked");
            Assert(cont != null && !cont.IsEnabled, "Startup warning Continue starts disabled until acknowledgement is ticked");

            TextBlock title = FindByAutomationId<TextBlock>(view, AutomationIds.DhcpReminderTitle);
            Assert(title != null && Math.Abs(title.FontSize - 22) < 0.1, "Startup warning title is prod 22px: " + (title == null ? "null" : title.FontSize.ToString()));
            Assert(Math.Abs(DhcpReminderWindow.DefaultWidth - 640) < 0.1, "Startup warning window width is prod 640: " + DhcpReminderWindow.DefaultWidth);
        }

        static string CollectText(DependencyObject root)
        {
            StringBuilder sb = new StringBuilder();
            CollectTextInto(root, sb);
            return sb.ToString();
        }

        static void CollectTextInto(DependencyObject root, StringBuilder sb)
        {
            if (root == null) return;
            TextBlock tb = root as TextBlock;
            if (tb != null)
            {
                if (!string.IsNullOrEmpty(tb.Text)) sb.Append(tb.Text).Append('\n');
                foreach (Inline inl in tb.Inlines)
                {
                    Run run = inl as Run;
                    if (run != null) sb.Append(run.Text);
                }
                sb.Append('\n');
            }
            CheckBox cb = root as CheckBox;
            if (cb != null && cb.Content is string) sb.Append((string)cb.Content).Append('\n');
            int n = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++) CollectTextInto(VisualTreeHelper.GetChild(root, i), sb);
        }


        static void TestNoticeDialogMatchesProd()
        {
            NoticeDialogView view = new NoticeDialogView("Saved adapter not found", "The adapter IPbind used last time is not connected.", true);
            view.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            LayoutControl(view, 520, 280);
            TextBlock title = FindByAutomationId<TextBlock>(view, AutomationIds.NoticeTitle);
            TextBlock msg = FindByAutomationId<TextBlock>(view, AutomationIds.NoticeMessage);
            CheckBox again = FindByAutomationId<CheckBox>(view, AutomationIds.NoticeDontRemindCheck);
            Assert(title != null && Math.Abs(title.FontSize - 22) < 0.1, "Notice title is prod 22px: " + (title == null ? "null" : title.FontSize.ToString()));
            Assert(msg != null && Math.Abs(msg.FontSize - 15) < 0.1, "Notice message is prod 15px: " + (msg == null ? "null" : msg.FontSize.ToString()));
            Assert(again != null && (again.Content as string) == "Don\u2019t remind me again", "Notice dont-remind label matches prod curly apostrophe");
            Assert(Math.Abs(NoticeDialogWindow.DefaultWidth - 520) < 0.1, "Notice window width is prod 520: " + NoticeDialogWindow.DefaultWidth);
        }

        static void TestMainFooterHelpButton()
        {
            MainWindowViewModel vm = new MainWindowViewModel(new FakeNetworkService(true));
            MainWindowView view = new MainWindowView(vm);
            view.Measure(new Size(1120, 782));
            LayoutControl(view, 1120, 782);
            Button about = FindByAutomationId<Button>(view, AutomationIds.MainAboutButton);
            Button help = FindByAutomationId<Button>(view, AutomationIds.MainHelpButton);
            Button settings = FindByAutomationId<Button>(view, AutomationIds.MainSettingsButton);
            Assert(help != null, "Main footer has Help button with AutomationId Main.HelpButton");
            if (about != null && help != null && settings != null)
            {
                Point a = about.TranslatePoint(new Point(0, 0), view);
                Point h = help.TranslatePoint(new Point(0, 0), view);
                Point s = settings.TranslatePoint(new Point(0, 0), view);
                Assert(a.X < h.X && h.X < s.X, "Main footer order is About, Help, Settings: about=" + a.X.ToString("F0") + " help=" + h.X.ToString("F0") + " settings=" + s.X.ToString("F0"));
            }
            else Assert(false, "Main footer About, Help, Settings buttons all present");
        }

        static void TestAboutPrivacyExactText()
        {
            string expected = AboutForm.PrivacyText(true);
            FakeSettingsAppService fake = new FakeSettingsAppService(false);
            Assert(fake.GetAboutPrivacyText() == expected,
                "FakeSettingsAppService.GetAboutPrivacyText equals prod AboutForm.PrivacyText(true)");
            AboutViewModel vm = new AboutViewModel(fake);
            AboutView av = new AboutView(vm);
            ThemeManager.ApplyTheme(av.Resources, AppTheme.Dark);
            LayoutControl(av, 520, 520);
            TextBlock privacy = FindByAutomationId<TextBlock>(av, AutomationIds.AboutPrivacyNote);
            string shown = privacy == null ? "" : (privacy.Text ?? "");
            Assert(shown == expected,
                "About privacy note equals prod PrivacyLine1/PrivacyLine2Beta text: got " + shown.Replace("\r", " ").Replace("\n", " "));
        }

        static void TestAboutSymmetry()
        {
            int[] dpis = new int[] { 100, 150, 175 };
            foreach (AppTheme theme in new AppTheme[] { AppTheme.Dark, AppTheme.Light })
            {
                foreach (int dpi in dpis)
                {
                    string tag = theme + "@" + dpi + "%";
                    AboutViewModel avm = new AboutViewModel(new RealSettingsAppService());
                    AboutView av = new AboutView(avm);
                    ThemeManager.ApplyTheme(av.Resources, theme);
                    av.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    double w = AboutWindow.SizeToContentWidth ? av.DesiredSize.Width : AboutWindow.DefaultWidth;
                    double h = Math.Max(av.DesiredSize.Height, 300);
                    LayoutControl(av, w, h);

                    double leftPad = 28;
                    double maxRight = 0;
                    string longest = "";
                    List<TextBlock> blocks = new List<TextBlock>();
                    CollectTextBlocks(av, blocks);
                    foreach (TextBlock tb in blocks)
                    {
                        string text = tb.Text;
                        if (string.IsNullOrEmpty(text)) text = InlineText(tb);
                        if (string.IsNullOrEmpty(text)) continue;
                        double lineW = MaxLineWidth(tb, text);
                        Point origin = tb.TranslatePoint(new Point(0, 0), av);
                        double right = origin.X + lineW;
                        if (right > maxRight) { maxRight = right; longest = text.Length > 40 ? text.Substring(0, 40) : text; }
                    }
                    CheckBox chk = FindByAutomationId<CheckBox>(av, AutomationIds.AboutLaunchUpdateCheck);
                    if (chk != null)
                    {
                        Point o = chk.TranslatePoint(new Point(0, 0), av);
                        string label = chk.Content as string ?? "";
                        FormattedText cft = new FormattedText(label, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                            new Typeface(chk.FontFamily, chk.FontStyle, chk.FontWeight, chk.FontStretch), chk.FontSize, Brushes.Black, 1.0);
                        double right = o.X + 18 + 10 + cft.WidthIncludingTrailingWhitespace;
                        if (right > maxRight) { maxRight = right; longest = "checkbox:" + label; }
                    }
                    double rightGap = av.ActualWidth - maxRight;
                    Assert(Math.Abs(rightGap - leftPad) <= 1.0,
                        "About right gap equals left padding within 1 DIP (" + tag + "): left=" + leftPad.ToString("F1")
                        + " right=" + rightGap.ToString("F1") + " width=" + av.ActualWidth.ToString("F1")
                        + " longestRight=" + maxRight.ToString("F1") + " (" + longest + ")");

                    TextBlock tagline = FindTextBlockContaining(av, "One-click Static IP Binder");
                    if (tagline != null)
                    {
                        List<string> lines = LineTexts(tagline, tagline.Text);
                        bool prodBreak = lines.Count == 2 && lines[0].TrimEnd().EndsWith("equipment") && lines[1].TrimStart().StartsWith("spread");
                        Assert(prodBreak, "About description keeps prod line break after 'equipment' (" + tag + "): " + string.Join(" | ", lines.ToArray()));
                    }
                }
            }
        }

        static void CollectTextBlocks(DependencyObject root, List<TextBlock> list)
        {
            if (root == null) return;
            TextBlock tb = root as TextBlock;
            if (tb != null) list.Add(tb);
            int n = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++) CollectTextBlocks(VisualTreeHelper.GetChild(root, i), list);
        }

        static string InlineText(TextBlock tb)
        {
            StringBuilder sb = new StringBuilder();
            foreach (Inline inl in tb.Inlines)
            {
                Run r = inl as Run;
                if (r != null) sb.Append(r.Text);
                Span sp = inl as Span;
                if (sp != null)
                    foreach (Inline sub in sp.Inlines) { Run rr = sub as Run; if (rr != null) sb.Append(rr.Text); }
            }
            return sb.ToString();
        }

        static double MaxLineWidth(TextBlock tb, string text)
        {
            double max = 0;
            foreach (string line in LineTexts(tb, text))
            {
                FormattedText ft = new FormattedText(line, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    new Typeface(tb.FontFamily, tb.FontStyle, tb.FontWeight, tb.FontStretch), tb.FontSize, Brushes.Black, 1.0);
                if (ft.WidthIncludingTrailingWhitespace > max) max = ft.WidthIncludingTrailingWhitespace;
            }
            return max;
        }

        static List<string> LineTexts(TextBlock tb, string text)
        {
            List<string> lines = new List<string>();
            TextFormatter fmt = TextFormatter.Create(TextFormattingMode.Display);
            double wrap = tb.ActualWidth > 0 ? tb.ActualWidth : double.PositiveInfinity;
            SimpleSource src = new SimpleSource(text, tb);
            int start = 0;
            while (start < text.Length)
            {
                TextLine line = fmt.FormatLine(src, start, wrap, new TextParagraphPropertiesImpl(tb), null);
                int len = line.Length;
                if (len <= 0) { line.Dispose(); break; }
                int take = Math.Min(len, text.Length - start);
                lines.Add(text.Substring(start, take));
                len = take;
                start += len;
                line.Dispose();
            }
            if (lines.Count == 0) lines.Add(text);
            return lines;
        }

        sealed class SimpleSource : TextSource
        {
            readonly string text;
            readonly TextBlock tb;
            public SimpleSource(string t, TextBlock b) { text = t; tb = b; }
            public override TextRun GetTextRun(int index)
            {
                if (index >= text.Length) return new TextEndOfParagraph(1);
                return new TextCharacters(text, index, text.Length - index, new SimpleProps(tb));
            }
            public override TextSpan<CultureSpecificCharacterBufferRange> GetPrecedingText(int index)
            {
                return new TextSpan<CultureSpecificCharacterBufferRange>(0, new CultureSpecificCharacterBufferRange(System.Globalization.CultureInfo.CurrentUICulture, new CharacterBufferRange(string.Empty, 0, 0)));
            }
            public override int GetTextEffectCharacterIndexFromTextSourceCharacterIndex(int index) { return index; }
        }

        sealed class SimpleProps : TextRunProperties
        {
            readonly TextBlock tb;
            public SimpleProps(TextBlock b) { tb = b; }
            public override Typeface Typeface { get { return new Typeface(tb.FontFamily, tb.FontStyle, tb.FontWeight, tb.FontStretch); } }
            public override double FontRenderingEmSize { get { return tb.FontSize; } }
            public override double FontHintingEmSize { get { return tb.FontSize; } }
            public override TextDecorationCollection TextDecorations { get { return null; } }
            public override Brush ForegroundBrush { get { return Brushes.Black; } }
            public override Brush BackgroundBrush { get { return null; } }
            public override System.Globalization.CultureInfo CultureInfo { get { return System.Globalization.CultureInfo.CurrentUICulture; } }
            public override TextEffectCollection TextEffects { get { return null; } }
        }

        sealed class TextParagraphPropertiesImpl : TextParagraphProperties
        {
            readonly TextBlock tb;
            public TextParagraphPropertiesImpl(TextBlock b) { tb = b; }
            public override FlowDirection FlowDirection { get { return FlowDirection.LeftToRight; } }
            public override TextAlignment TextAlignment { get { return TextAlignment.Left; } }
            public override double LineHeight { get { return double.NaN; } }
            public override bool FirstLineInParagraph { get { return true; } }
            public override TextRunProperties DefaultTextRunProperties { get { return new SimpleProps(tb); } }
            public override TextWrapping TextWrapping { get { return TextWrapping.Wrap; } }
            public override TextMarkerProperties TextMarkerProperties { get { return null; } }
            public override double Indent { get { return 0; } }
        }

        static void TestDesignSpecAudit()
        {
            const string ExpectedProdTagline = "One-click Static IP Binder for easily accessing air-gapped equipment spread across multiple IP ranges";
            const string ExpectedMainSubtitle = "Static IP Binder for easily accessing air-gapped equipment spread across multiple IP ranges";

            ResourceDictionary styles = ThemeManager.LoadEmbeddedDictionary(ThemeManager.StylesResourceName);
            string[] requiredTokens = new string[]
            {
                "AboutTitleFontSize", "AboutVersionFontSize", "AboutBodyFontSize",
                "AboutPrivacyFontSize", "AboutIconSize",
                "MainTitleFontSize", "MainSubtitleFontSize",
                "ActionButtonHeight", "ActionButtonFontSize",
                "DialogButtonFontSize", "DialogButtonHeight", "DialogButtonMinWidth"
            };
            foreach (string tok in requiredTokens)
                Assert(styles != null && styles.Contains(tok), "DesignSpec token present in Styles.xaml: " + tok);

            Assert(AboutWindow.DefaultWidth >= 496 && AboutWindow.DefaultWidth <= 516,
                "DesignSpec AboutWindow.DefaultWidth matches prod (~500 client DIP): got " + AboutWindow.DefaultWidth);

            foreach (AppTheme theme in new AppTheme[] { AppTheme.Dark, AppTheme.Light })
            {
                string tname = theme.ToString();
                AboutViewModel avm = new AboutViewModel(new FakeSettingsAppService(false));
                AboutView av = new AboutView(avm);
                ThemeManager.ApplyTheme(av.Resources, theme);
                LayoutControl(av, AboutWindow.DefaultWidth, AboutWindow.DefaultHeight);

                TextBlock appName = FindByAutomationId<TextBlock>(av, AutomationIds.AboutAppName);
                Assert(appName != null && appName.FontSize >= 22.0,
                    "DesignSpec About AppName FontSize >= 22 (" + tname + "): got " + (appName != null ? appName.FontSize.ToString() : "null"));

                TextBlock verTb = FindByAutomationId<TextBlock>(av, AutomationIds.AboutVersion);
                Assert(verTb != null && verTb.FontSize >= 14.0,
                    "DesignSpec About Version FontSize >= 14 (" + tname + "): got " + (verTb != null ? verTb.FontSize.ToString() : "null"));

                string allAboutText = CollectAllText(av);
                Assert(allAboutText.Replace("\r", " ").Replace("\n", " ").Contains(ExpectedProdTagline),
                    "DesignSpec About has exact prod description copy (" + tname + ")");

                TextBlock taglineTb = FindTextBlockContaining(av, "One-click Static IP Binder");
                Assert(taglineTb != null && taglineTb.FontSize >= 14.0,
                    "DesignSpec About description FontSize >= 14 (" + tname + "): got " + (taglineTb != null ? taglineTb.FontSize.ToString() : "null"));

                CheckBox launchChk = FindByAutomationId<CheckBox>(av, AutomationIds.AboutLaunchUpdateCheck);
                Assert(launchChk != null && launchChk.FontSize >= 14.0,
                    "DesignSpec About launch checkbox FontSize >= 14 (" + tname + "): got " + (launchChk != null ? launchChk.FontSize.ToString() : "null"));

                TextBlock privacyTb = FindByAutomationId<TextBlock>(av, AutomationIds.AboutPrivacyNote);
                bool privacyUnboxed = privacyTb != null && !IsInsideCardBorder(privacyTb, (DependencyObject)av.Content);
                Assert(privacyTb != null && privacyTb.FontSize >= 12.0 && privacyUnboxed,
                    "DesignSpec About privacy note is unboxed plain text >= 12 DIP (" + tname + "): font=" + (privacyTb != null ? privacyTb.FontSize.ToString() : "null") + " unboxed=" + privacyUnboxed);

                double iconSize = FindAboutIconSize(av);
                Assert(iconSize >= 64.0,
                    "DesignSpec About icon tile size >= 64 DIP (" + tname + "): got " + iconSize);

                Button checkBtn = FindByAutomationId<Button>(av, AutomationIds.AboutCheckUpdatesButton);
                Button closeBtn = FindByAutomationId<Button>(av, AutomationIds.AboutCloseButton);
                Assert(checkBtn != null && Math.Abs(checkBtn.FontSize - 13.5) < 0.1 && checkBtn.ActualHeight >= 32.0 && checkBtn.MinWidth >= 96.0,
                    "DesignSpec About Check button shared secondary 13.5 DIP font, >=32 H, >=96 MinW (" + tname + "): font=" + (checkBtn != null ? checkBtn.FontSize.ToString() : "null") + " h=" + (checkBtn != null ? checkBtn.ActualHeight.ToString() : "null") + " minW=" + (checkBtn != null ? checkBtn.MinWidth.ToString() : "null"));
                Assert(closeBtn != null && Math.Abs(closeBtn.FontSize - 13.5) < 0.1 && closeBtn.ActualHeight >= 32.0 && closeBtn.MinWidth >= 96.0 && closeBtn.FontWeight == FontWeights.Normal,
                    "DesignSpec About Close button shared secondary 13.5 DIP, >=32 H, >=96 MinW (" + tname + "): font=" + (closeBtn != null ? closeBtn.FontSize.ToString() : "null") + " h=" + (closeBtn != null ? closeBtn.ActualHeight.ToString() : "null") + " minW=" + (closeBtn != null ? closeBtn.MinWidth.ToString() : "null"));
            }

            int[] dpis = new int[] { 100, 150, 175 };
            foreach (AppTheme theme in new AppTheme[] { AppTheme.Dark, AppTheme.Light })
            {
                foreach (int dpi in dpis)
                {
                    string tag = theme + "@" + dpi + "%";
                    MainWindowViewModel mvm = new MainWindowViewModel(new FakeNetworkService(true));
                    mvm.Initialize();
                    MainWindowView mv = new MainWindowView(mvm);
                    ThemeManager.ApplyTheme(mv.Resources, theme);
                    LayoutControl(mv, 1120, 740);

                    if (dpi == 100)
                    {
                        TextBlock titleTb = FindByAutomationId<TextBlock>(mv, "Main.AppTitle");
                        Assert(titleTb != null && titleTb.FontSize >= 21.0 && titleTb.FontWeight == FontWeights.Bold,
                            "DesignSpec Main app title >= 21 DIP Bold (" + tag + "): got " + (titleTb != null ? (titleTb.FontSize + " " + titleTb.FontWeight) : "null"));

                        TextBlock subTb = FindByAutomationId<TextBlock>(mv, "Main.AppSubtitle");
                        Assert(subTb != null && subTb.Text == ExpectedMainSubtitle && subTb.FontStyle == FontStyles.Italic && subTb.FontSize >= 12.0,
                            "DesignSpec Main app subtitle exact italic >= 12 DIP (" + tag + "): got " + (subTb != null ? (subTb.FontSize + " " + subTb.FontStyle) : "null"));

                        Button applyBtn = FindByAutomationId<Button>(mv, AutomationIds.MainApplyButton);
                        Button returnBtn = FindByAutomationId<Button>(mv, AutomationIds.MainReturnToDhcpButton);
                        Assert(applyBtn != null && applyBtn.ActualHeight >= 56.0 && applyBtn.FontSize >= 16.0 && applyBtn.FontWeight == FontWeights.Bold,
                            "DesignSpec Main Apply button >=56 H, >=16 Bold (" + tag + "): h=" + (applyBtn != null ? applyBtn.ActualHeight.ToString() : "null") + " font=" + (applyBtn != null ? (applyBtn.FontSize + " " + applyBtn.FontWeight) : "null"));
                        Assert(returnBtn != null && returnBtn.ActualHeight >= 56.0 && returnBtn.FontSize >= 16.0 && returnBtn.FontWeight == FontWeights.Bold,
                            "DesignSpec Main Return button >=56 H, >=16 Bold (" + tag + "): h=" + (returnBtn != null ? returnBtn.ActualHeight.ToString() : "null") + " font=" + (returnBtn != null ? (returnBtn.FontSize + " " + returnBtn.FontWeight) : "null"));
                    }

                    Border b1 = FindStepBadge(mv, "1");
                    Border b2 = FindStepBadge(mv, "2");
                    Border b3 = FindStepBadge(mv, "3");
                    if (b1 == null || b2 == null || b3 == null)
                    {
                        Assert(false, "DesignSpec Step 1/2/3 badges all found (" + tag + ")");
                    }
                    else
                    {
                        Point p1 = b1.TranslatePoint(new Point(b1.ActualWidth / 2.0, 0), mv);
                        Point p2 = b2.TranslatePoint(new Point(b2.ActualWidth / 2.0, 0), mv);
                        Point p3 = b3.TranslatePoint(new Point(b3.ActualWidth / 2.0, 0), mv);
                        double dx12 = Math.Abs(p1.X - p2.X);
                        double dx23 = Math.Abs(p2.X - p3.X);
                        bool sameSize = Math.Abs(b1.ActualWidth - b2.ActualWidth) < 0.5 && Math.Abs(b2.ActualWidth - b3.ActualWidth) < 0.5
                            && Math.Abs(b1.ActualHeight - b2.ActualHeight) < 0.5 && Math.Abs(b2.ActualHeight - b3.ActualHeight) < 0.5;
                        Assert(dx12 <= 0.5 && dx23 <= 0.5 && sameSize,
                            "DesignSpec Step 1/2/3 badges aligned within 0.5 DIP & same size (" + tag + "): X=(" + p1.X.ToString("F1") + "," + p2.X.ToString("F1") + "," + p3.X.ToString("F1") + ") size=(" + b1.ActualWidth.ToString("F0") + "," + b2.ActualWidth.ToString("F0") + "," + b3.ActualWidth.ToString("F0") + ")");
                    }
                }
            }
        }

        static TextBlock FindTextBlockContaining(DependencyObject root, string snippet)
        {
            if (root == null) return null;
            TextBlock tb = root as TextBlock;
            if (tb != null && !string.IsNullOrEmpty(tb.Text) && tb.Text.Contains(snippet)) return tb;
            int n = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                TextBlock f = FindTextBlockContaining(VisualTreeHelper.GetChild(root, i), snippet);
                if (f != null) return f;
            }
            return null;
        }

        static bool IsInsideCardBorder(DependencyObject node, DependencyObject stopAt)
        {
            DependencyObject cur = VisualTreeHelper.GetParent(node);
            while (cur != null && cur != stopAt)
            {
                Border b = cur as Border;
                if (b != null)
                {
                    bool hasBorder = b.BorderThickness.Left > 0 || b.BorderThickness.Top > 0 || b.BorderThickness.Right > 0 || b.BorderThickness.Bottom > 0;
                    bool hasBg = b.Background != null && b.Background != Brushes.Transparent;
                    if (hasBorder || hasBg) return true;
                }
                cur = VisualTreeHelper.GetParent(cur);
            }
            return false;
        }

        static double FindAboutIconSize(DependencyObject root)
        {
            if (root == null) return 0;
            Image img = root as Image;
            if (img != null && img.Width >= 32) return img.Width;
            Border b = root as Border;
            if (b != null && b.Width >= 32 && Math.Abs(b.Width - b.Height) < 0.5 && b.CornerRadius.TopLeft >= 8) return b.Width;
            int n = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                double s = FindAboutIconSize(VisualTreeHelper.GetChild(root, i));
                if (s > 0) return s;
            }
            return 0;
        }

        static Border FindStepBadge(DependencyObject root, string num)
        {
            if (root == null) return null;
            Border b = root as Border;
            if (b != null && b.Child is TextBlock && ((TextBlock)b.Child).Text == num && b.CornerRadius.TopLeft >= 10)
                return b;
            int n = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                Border f = FindStepBadge(VisualTreeHelper.GetChild(root, i), num);
                if (f != null) return f;
            }
            return null;
        }

        static void TestVisualTreeLayoutAudit()
        {
            int[] scales = new int[] { 100, 150, 175, 225 };
            AppTheme[] themes = new AppTheme[] { AppTheme.Dark, AppTheme.Light };
            HashSet<string> allowedScrolls = new HashSet<string>(StringComparer.Ordinal)
            {
                AutomationIds.MainConsoleOutput,
                AutomationIds.MainIpListTextBox,
                AutomationIds.HelpContentScroll,
                AutomationIds.PrivacyTextBox
            };

            foreach (AppTheme theme in themes)
            {
                foreach (int scale in scales)
                {
                    string tag = theme + "@" + scale + "%";

                    // Main window
                    FakeNetworkService fNet = new FakeNetworkService(true);
                    MainWindowViewModel mVm = new MainWindowViewModel(fNet, () => "19:12:30");
                    mVm.Initialize();
                    AuditScreen("Main(" + tag + ")", new MainWindowView(mVm), 1120, 684, theme, allowedScrolls);

                    // Settings tabs (General, Gateway, Storage)
                    AuditScreen("Settings-General(" + tag + ")", new SettingsView(new SettingsViewModel(new FakeSettingsAppService(true), SettingsTab.General)), SettingsWindow.DefaultWidth, SettingsWindow.DefaultHeight - 36, theme, allowedScrolls);
                    AuditScreen("Settings-Gateway(" + tag + ")", new SettingsView(new SettingsViewModel(new FakeSettingsAppService(true), SettingsTab.Gateway)), SettingsWindow.DefaultWidth, SettingsWindow.DefaultHeight - 36, theme, allowedScrolls);
                    AuditScreen("Settings-Storage(" + tag + ")", new SettingsView(new SettingsViewModel(new FakeSettingsAppService(true), SettingsTab.Storage)), SettingsWindow.DefaultWidth, SettingsWindow.DefaultHeight - 36, theme, allowedScrolls);

                    // About
                    AuditScreen("About(" + tag + ")", new AboutView(new AboutViewModel(new FakeSettingsAppService(false))), AboutWindow.DefaultWidth, AboutWindow.DefaultHeight - 38, theme, allowedScrolls);

                    // Help (CIDR)
                    AuditScreen("Help-CIDR(" + tag + ")", new HelpView(new HelpViewModel(HelpTopicRegistry.CidrTopicId)), 980, 644, theme, allowedScrolls);

                    // Popups
                    AuditScreen("Popup-DhcpReminder(" + tag + ")", new DhcpReminderView(), 640, 760, theme, allowedScrolls);
                    foreach (bool noticeCheck in new bool[] { true, false })
                    {
                        NoticeDialogView noticeAudit = new NoticeDialogView("Adapter not connected", "The remembered adapter 'Onboard Ethernet' is not connected.", noticeCheck);
                        ThemeManager.ApplyTheme(noticeAudit.Resources, theme);
                        noticeAudit.Measure(new Size(520, double.PositiveInfinity));
                        AuditScreen("Popup-Notice(" + tag + (noticeCheck ? "" : ", no checkbox") + ")", noticeAudit, 520, Math.Ceiling(noticeAudit.DesiredSize.Height), theme, allowedScrolls);
                    }
                    AuditScreen("Popup-Privacy(" + tag + ")", new PrivacyConsentView(new FakeSettingsAppService(false).GetFullPrivacyDocument()), 540, 384, theme, allowedScrolls);
                }
            }
        }

        static void AuditScreen(string name, FrameworkElement view, double width, double height, AppTheme theme, HashSet<string> allowedScrolls)
        {
            ThemeManager.ApplyTheme(view.Resources, theme);
            view.Width = width;
            view.Height = height;
            LayoutControl(view, width, height);

            List<string> issues = new List<string>();
            WalkAudit(view, view, allowedScrolls, false, issues);

            if (issues.Count == 0)
            {
                passed++;
            }
            else
            {
                failed++;
                Console.WriteLine("FAIL LayoutAudit " + name + ": " + string.Join(" | ", issues.ToArray()));
            }
        }

        static void WalkAudit(FrameworkElement root, DependencyObject obj, HashSet<string> allowedScrolls, bool insideAllowedScroll, List<string> issues)
        {
            if (obj == null || !(obj is Visual)) return;
            FrameworkElement fe = obj as FrameworkElement;
            if (fe != null && fe.Visibility != Visibility.Visible) return;

            bool nowInsideAllowed = insideAllowedScroll;
            ScrollViewer sv = obj as ScrollViewer;
            if (sv != null)
            {
                string id = AutomationProperties.GetAutomationId(sv) ?? "";
                bool isTextBoxHost = sv.Name == "PART_ContentHost";
                if (allowedScrolls.Contains(id) || isTextBoxHost)
                {
                    nowInsideAllowed = true;
                }
                else
                {
                    if (sv.ExtentHeight > sv.ViewportHeight + 0.5)
                        issues.Add("Unintended vertical clip in ScrollViewer (ExtentH=" + sv.ExtentHeight.ToString("F1") + " > ViewportH=" + sv.ViewportHeight.ToString("F1") + ")");
                    if (sv.ExtentWidth > sv.ViewportWidth + 0.5)
                        issues.Add("Unintended horizontal clip in ScrollViewer (ExtentW=" + sv.ExtentWidth.ToString("F1") + " > ViewportW=" + sv.ViewportWidth.ToString("F1") + ")");
                }
            }

            if (fe != null && fe != root && !nowInsideAllowed && fe.ActualWidth > 0 && fe.ActualHeight > 0)
            {
                if (fe is Border || fe is Button || fe is CheckBox || fe is ComboBox || fe is TextBlock)
                {
                    Rect r = fe.TransformToAncestor(root).TransformBounds(new Rect(0, 0, fe.ActualWidth, fe.ActualHeight));
                    if (r.Right > root.ActualWidth + 1.0 || r.Bottom > root.ActualHeight + 1.0 || r.Left < -1.0 || r.Top < -1.0)
                    {
                        string id = AutomationProperties.GetAutomationId(fe);
                        issues.Add((fe.GetType().Name + (string.IsNullOrEmpty(id) ? "" : "[" + id + "]")) +
                            " clipped outside root (" + r.Right.ToString("F1") + "x" + r.Bottom.ToString("F1") + " vs " + root.ActualWidth + "x" + root.ActualHeight + ")");
                    }
                }
            }

            // Sibling overlap check on StackPanel / Grid (skip ComboBox internal overlay Grid)
            Panel panel = obj as Panel;
            if (panel != null && !(panel is Canvas) && !(panel.TemplatedParent is ComboBox) && !(panel.TemplatedParent is ToggleButton))
            {
                List<Rect> childRects = new List<Rect>();
                List<string> childNames = new List<string>();
                foreach (UIElement child in panel.Children)
                {
                    FrameworkElement cfe = child as FrameworkElement;
                    if (cfe == null || cfe.Visibility != Visibility.Visible || cfe.ActualWidth <= 0 || cfe.ActualHeight <= 0) continue;
                    Rect cr = cfe.TransformToAncestor(root).TransformBounds(new Rect(0, 0, cfe.ActualWidth, cfe.ActualHeight));
                    for (int k = 0; k < childRects.Count; k++)
                    {
                        Rect inter = Rect.Intersect(cr, childRects[k]);
                        if (!inter.IsEmpty && inter.Width > 1.5 && inter.Height > 1.5)
                        {
                            issues.Add("Sibling overlap in " + panel.GetType().Name + ": " + childNames[k] + " vs " + cfe.GetType().Name);
                        }
                    }
                    childRects.Add(cr);
                    childNames.Add(cfe.GetType().Name);
                }
            }

            int count = VisualTreeHelper.GetChildrenCount(obj);
            for (int i = 0; i < count; i++)
                WalkAudit(root, VisualTreeHelper.GetChild(obj, i), allowedScrolls, nowInsideAllowed, issues);
        }

        static void LayoutControl(FrameworkElement el, double w, double h)
        {
            el.Measure(new Size(w, h));
            el.Arrange(new Rect(0, 0, w, h));
            el.UpdateLayout();
        }

        static HashSet<string> CollectIds(DependencyObject root)
        {
            HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
            CollectAutomationIds(root, ids);
            return ids;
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

            // 1. Main window (fixed gateway icon + native-style title bar frame)
            RenderMain(outDir, "main-dark-100.png", AppTheme.Dark, 100);
            RenderMain(outDir, "main-dark-175.png", AppTheme.Dark, 175);
            RenderMain(outDir, "main-dark-225.png", AppTheme.Dark, 225);
            RenderMain(outDir, "main-light-100.png", AppTheme.Light, 100);
            RenderMain(outDir, "main-light-175.png", AppTheme.Light, 175);

            // 2. Settings window (General, Gateway, Storage)
            RenderSettings(outDir, "settings-general-dark-100.png", SettingsTab.General, AppTheme.Dark, 100);
            RenderSettings(outDir, "settings-gateway-dark-100.png", SettingsTab.Gateway, AppTheme.Dark, 100);
            RenderSettings(outDir, "settings-gateway-dark-175.png", SettingsTab.Gateway, AppTheme.Dark, 175);
            RenderSettings(outDir, "settings-gateway-dark-225.png", SettingsTab.Gateway, AppTheme.Dark, 225);
            RenderSettings(outDir, "settings-gateway-light-100.png", SettingsTab.Gateway, AppTheme.Light, 100);
            RenderSettings(outDir, "settings-storage-dark-100.png", SettingsTab.Storage, AppTheme.Dark, 100);

            // 3. About window
            RenderAbout(outDir, "about-dark-100.png", AppTheme.Dark, 100);
            RenderAbout(outDir, "about-dark-175.png", AppTheme.Dark, 175);
            RenderAbout(outDir, "about-dark-225.png", AppTheme.Dark, 225);
            RenderAbout(outDir, "about-light-100.png", AppTheme.Light, 100);
            RenderAbout(outDir, "about-light-175.png", AppTheme.Light, 175);

            // 4. Help window (CIDR topic)
            RenderHelp(outDir, "help-cidr-dark-100.png", AppTheme.Dark, 100);
            RenderHelp(outDir, "help-cidr-dark-175.png", AppTheme.Dark, 175);
            RenderHelp(outDir, "help-cidr-dark-225.png", AppTheme.Dark, 225);
            RenderHelp(outDir, "help-cidr-light-100.png", AppTheme.Light, 100);
            RenderHelpTopic(outDir, "help-what-dark-100.png", HelpTopicRegistry.WhatTopicId, AppTheme.Dark, 100);
            RenderHelpTopic(outDir, "help-what-dark-150.png", HelpTopicRegistry.WhatTopicId, AppTheme.Dark, 150);
            RenderHelpTopic(outDir, "help-what-dark-175.png", HelpTopicRegistry.WhatTopicId, AppTheme.Dark, 175);
            RenderHelpTopic(outDir, "help-what-light-100.png", HelpTopicRegistry.WhatTopicId, AppTheme.Light, 100);
            RenderHelpTopic(outDir, "help-what-light-150.png", HelpTopicRegistry.WhatTopicId, AppTheme.Light, 150);
            RenderHelpTopic(outDir, "help-what-light-175.png", HelpTopicRegistry.WhatTopicId, AppTheme.Light, 175);
            RenderFramed(outDir, "help-what-full-dark-100.png", "Help - " + BuildInfo.AppName, new HelpView(new HelpViewModel(HelpTopicRegistry.WhatTopicId)), 980, 1280, AppTheme.Dark, 100, true);
            RenderFramed(outDir, "help-what-full-light-100.png", "Help - " + BuildInfo.AppName, new HelpView(new HelpViewModel(HelpTopicRegistry.WhatTopicId)), 980, 1280, AppTheme.Light, 100, true);

            // 5. Popups (DHCP reminder), sized to content like the live window.
            foreach (AppTheme reminderTheme in new AppTheme[] { AppTheme.Dark, AppTheme.Light })
            {
                DhcpReminderView reminder = new DhcpReminderView();
                ThemeManager.ApplyTheme(reminder.Resources, reminderTheme);
                reminder.Measure(new Size(640, double.PositiveInfinity));
                double reminderHeight = 36 + Math.Ceiling(reminder.DesiredSize.Height);
                RenderFramed(outDir, "popup-dhcp-reminder-" + (reminderTheme == AppTheme.Dark ? "dark" : "light") + "-100.png",
                    BuildInfo.AppName + " - Before you start", reminder, 640, reminderHeight, reminderTheme, 100, false);
            }
        }

        static void RenderMain(string outDir, string name, AppTheme theme, int dpi)
        {
            FakeNetworkService fake = new FakeNetworkService(true);
            int tick = 0;
            string[] times = new string[] { "19:12:30", "19:12:30", "19:12:30", "19:12:42", "19:12:42", "19:12:42", "19:12:42", "19:12:42", "19:12:42", "19:13:05", "19:13:06", "19:13:06" };
            MainWindowViewModel vm = new MainWindowViewModel(fake, () => times[Math.Min(tick++, times.Length - 1)]);
            vm.Initialize();
            vm.ShowCurrentCommand.Execute(null);
            vm.SaveListCommand.Execute(null);
            vm.AppendLog("Gateway support on (remembered).", "INFO");
            vm.AppendLog("Gateway: 192.168.1.1. DNS servers will be set on Apply.", "INFO");
            RenderFramed(outDir, name, vm.WindowTitle, new MainWindowView(vm), 1120, 782, theme, dpi, true);
        }

        static void RenderSettings(string outDir, string name, SettingsTab tab, AppTheme theme, int dpi)
        {
            SettingsViewModel vm = new SettingsViewModel(new FakeSettingsAppService(true), tab);
            RenderFramed(outDir, name, "Settings - " + BuildInfo.AppName, new SettingsView(vm), SettingsWindow.DefaultWidth, SettingsWindow.DefaultHeight, theme, dpi, false);
        }

        static void RenderAbout(string outDir, string name, AppTheme theme, int dpi)
        {
            AboutViewModel vm = new AboutViewModel(new FakeSettingsAppService(false));
            RenderFramed(outDir, name, "About " + BuildInfo.AppName, new AboutView(vm), AboutWindow.DefaultWidth, AboutWindow.DefaultHeight, theme, dpi, false);
        }

        static void RenderHelpTopic(string outDir, string name, string topicId, AppTheme theme, int dpi)
        {
            HelpViewModel vm = new HelpViewModel(topicId);
            RenderFramed(outDir, name, "Help - " + BuildInfo.AppName, new HelpView(vm), 980, 680, theme, dpi, true);
        }

        static void RenderHelp(string outDir, string name, AppTheme theme, int dpi)
        {
            HelpViewModel vm = new HelpViewModel(HelpTopicRegistry.CidrTopicId);
            RenderFramed(outDir, name, "Help - " + BuildInfo.AppName, new HelpView(vm), 980, 680, theme, dpi, true);
        }

        static void RenderFramed(string outDir, string fileName, string title, UIElement content, double width, double height, AppTheme theme, int dpiPercent, bool showMinMax)
        {
            Grid frame = new Grid { Width = width, Height = height, UseLayoutRounding = true, SnapsToDevicePixels = true };
            ThemeManager.ApplyTheme(frame.Resources, theme);
            frame.RowDefinitions.Add(new RowDefinition { Height = new GridLength(36) });
            frame.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Simulated native Windows dark DWM title bar for offscreen RenderTargetBitmap snapshots
            // (real Windows use native DWM dark title bar via DwmSetWindowAttribute).
            bool isLight = theme == AppTheme.Light;
            Border titleBar = new Border
            {
                Background = new SolidColorBrush(isLight ? Color.FromRgb(0xF3, 0xF3, 0xF3) : Color.FromRgb(0x18, 0x19, 0x1A)),
                Padding = new Thickness(14, 0, 0, 0)
            };
            DockPanel tbDock = new DockPanel();

            StackPanel capBtns = new StackPanel { Orientation = Orientation.Horizontal };
            Brush capStroke = new SolidColorBrush(isLight ? Color.FromRgb(0x22, 0x22, 0x22) : Color.FromRgb(0xD8, 0xD8, 0xD8));
            if (showMinMax)
            {
                capBtns.Children.Add(MakeCaptionGlyph("M 1,5 L 11,5", capStroke));
                capBtns.Children.Add(MakeCaptionGlyph("M 1,1 L 11,1 L 11,11 L 1,11 Z", capStroke));
            }
            capBtns.Children.Add(MakeCaptionGlyph("M 1,1 L 11,11 M 11,1 L 1,11", capStroke));
            DockPanel.SetDock(capBtns, Dock.Right);
            tbDock.Children.Add(capBtns);

            StackPanel leftTitle = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Border appDot = new Border
            {
                Width = 16,
                Height = 16,
                CornerRadius = new CornerRadius(3),
                Background = new SolidColorBrush(Color.FromRgb(0xD9, 0x77, 0x06)),
                Margin = new Thickness(0, 0, 8, 0)
            };
            appDot.Child = VectorIcons.Create(VectorIcons.Kind.GatewayRoute, 11, Brushes.White);
            leftTitle.Children.Add(appDot);
            leftTitle.Children.Add(new TextBlock
            {
                Text = title,
                Foreground = new SolidColorBrush(isLight ? Color.FromRgb(0x1A, 0x1A, 0x1A) : Color.FromRgb(0xF1, 0xF1, 0xEF)),
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center
            });
            tbDock.Children.Add(leftTitle);

            titleBar.Child = tbDock;
            Grid.SetRow(titleBar, 0);
            frame.Children.Add(titleBar);

            Grid.SetRow(content, 1);
            frame.Children.Add(content);

            double scale = dpiPercent / 100.0;
            double dpi = 96.0 * scale;
            int pxW = (int)Math.Round(width * scale);
            int pxH = (int)Math.Round(height * scale);

            frame.Measure(new Size(width, height));
            frame.Arrange(new Rect(0, 0, width, height));
            frame.UpdateLayout();

            RenderTargetBitmap rtb = new RenderTargetBitmap(pxW, pxH, dpi, dpi, PixelFormats.Pbgra32);
            rtb.Render(frame);

            string fullPath = System.IO.Path.Combine(outDir, fileName);
            PngBitmapEncoder enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using (FileStream fs = File.Create(fullPath)) enc.Save(fs);

            Assert(File.Exists(fullPath) && new FileInfo(fullPath).Length > 5000,
                "Snapshot rendered: " + fileName + " (" + pxW + "x" + pxH + ")");
        }

        static T FindByAutomationId<T>(DependencyObject root, string id) where T : DependencyObject
        {
            if (root == null) return null;
            if (root is T && AutomationProperties.GetAutomationId(root) == id) return (T)root;
            int n = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                T found = FindByAutomationId<T>(VisualTreeHelper.GetChild(root, i), id);
                if (found != null) return found;
            }
            return null;
        }

        static string CollectAllText(DependencyObject root)
        {
            StringBuilder sb = new StringBuilder();
            CollectTextWalk(root, sb);
            return sb.ToString();
        }

        static void CollectTextWalk(DependencyObject node, StringBuilder sb)
        {
            if (node == null) return;
            TextBlock tb = node as TextBlock;
            if (tb != null)
            {
                if (tb.Inlines.Count > 0)
                {
                    foreach (Inline inl in tb.Inlines)
                    {
                        Run r = inl as Run;
                        if (r != null) sb.Append(r.Text);
                        Span sp = inl as Span;
                        if (sp != null)
                            foreach (Inline sub in sp.Inlines)
                                if (sub is Run) sb.Append(((Run)sub).Text);
                    }
                    sb.AppendLine();
                }
                else if (!string.IsNullOrEmpty(tb.Text))
                {
                    sb.AppendLine(tb.Text);
                }
            }
            int n = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < n; i++) CollectTextWalk(VisualTreeHelper.GetChild(node, i), sb);
        }

        static UIElement MakeCaptionGlyph(string pathData, Brush stroke)
        {
            Border b = new Border { Width = 46, Height = 36, Background = Brushes.Transparent };
            System.Windows.Shapes.Path p = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(pathData),
                Stroke = stroke,
                StrokeThickness = 1.1,
                Width = 12,
                Height = 12,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            b.Child = p;
            return b;
        }

        static void TestReminderCardInkCenter(string snapDir)
        {
            string outDir = string.IsNullOrEmpty(snapDir)
                ? System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(WpfFoundationTest).Assembly.Location), "reminder-ink")
                : snapDir;
            Directory.CreateDirectory(outDir);
            foreach (int pct in new int[] { 100, 150, 175 })
            {
                DhcpReminderView view = new DhcpReminderView();
                ThemeManager.ApplyTheme(view.Resources, AppTheme.Dark);
                double scale = pct / 100.0;
                double dpi = 96.0 * scale;
                const double width = 640;
                const double height = 760;
                view.Measure(new Size(width, height));
                view.Arrange(new Rect(0, 0, width, height));
                view.UpdateLayout();
                int pxW = (int)Math.Round(width * scale);
                int pxH = (int)Math.Round(height * scale);
                RenderTargetBitmap rtb = new RenderTargetBitmap(pxW, pxH, dpi, dpi, PixelFormats.Pbgra32);
                rtb.Render(view);
                int stride = pxW * 4;
                byte[] px = new byte[stride * pxH];
                rtb.CopyPixels(px, stride, 0);

                Border replica = FindByAutomationId<Border>(view, "DhcpReminder.ButtonReplica");
                TextBlock head = FindByAutomationId<TextBlock>(view, "DhcpReminder.ReplicaHeading");
                TextBlock desc = FindByAutomationId<TextBlock>(view, "DhcpReminder.ReplicaDescription");
                if (replica == null || head == null || desc == null)
                {
                    Assert(false, "Before you start card exposes the button replica and its text at " + pct + "%");
                    continue;
                }
                Rect rb = replica.TransformToAncestor(view).TransformBounds(new Rect(0, 0, replica.ActualWidth, replica.ActualHeight));
                Rect hb = head.TransformToAncestor(view).TransformBounds(new Rect(0, 0, head.ActualWidth, head.ActualHeight));
                Rect db = desc.TransformToAncestor(view).TransformBounds(new Rect(0, 0, desc.ActualWidth, desc.ActualHeight));

                int x0 = (int)Math.Floor(Math.Min(hb.Left, db.Left) * scale) - 1;
                int x1 = (int)Math.Ceiling(Math.Max(hb.Right, db.Right) * scale) + 1;
                int y0 = (int)Math.Floor(rb.Top * scale) - (int)Math.Ceiling(30 * scale);
                int y1 = (int)Math.Ceiling(rb.Bottom * scale) + (int)Math.Ceiling(30 * scale);
                x0 = Math.Max(0, x0); y0 = Math.Max(0, y0);
                x1 = Math.Min(pxW - 1, x1); y1 = Math.Min(pxH - 1, y1);

                // Card background: sample just left of the text column, above the text.
                int bgX = Math.Max(0, x0 - (int)Math.Round(6 * scale));
                int bgY = Math.Max(0, (int)Math.Floor(rb.Top * scale) - (int)Math.Round(8 * scale));
                int bi = bgY * stride + bgX * 4;
                int bgB = px[bi], bgG = px[bi + 1], bgR = px[bi + 2];

                int inkTop = -1, inkBottom = -1;
                for (int y = y0; y <= y1; y++)
                {
                    bool rowInk = false;
                    for (int x = x0; x <= x1; x++)
                    {
                        int i = y * stride + x * 4;
                        int d = Math.Abs(px[i] - bgB) + Math.Abs(px[i + 1] - bgG) + Math.Abs(px[i + 2] - bgR);
                        if (d > 90) { rowInk = true; break; }
                    }
                    if (rowInk)
                    {
                        if (inkTop < 0) inkTop = y;
                        inkBottom = y;
                    }
                }

                // Button vertical extent from its own blue fill, in the middle of the replica.
                int bx = (int)Math.Round((rb.Left + rb.Width / 2) * scale);
                int btnTop = -1, btnBottom = -1;
                Color rc = ((SolidColorBrush)replica.Background).Color;
                for (int y = y0; y <= y1; y++)
                {
                    int i = y * stride + bx * 4;
                    if (Math.Abs(px[i] - rc.B) < 12 && Math.Abs(px[i + 1] - rc.G) < 12 && Math.Abs(px[i + 2] - rc.R) < 12)
                    {
                        if (btnTop < 0) btnTop = y;
                        btnBottom = y;
                    }
                }

                double inkCenterDip = ((inkTop + inkBottom + 1) / 2.0) / scale;
                double btnCenterDip = ((btnTop + btnBottom + 1) / 2.0) / scale;
                double delta = inkCenterDip - btnCenterDip;
                Console.WriteLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "REMINDER INK {0}%: button px {1}-{2}, text ink px {3}-{4}, ink center {5:F2} DIP, button center {6:F2} DIP, delta {7:F2} DIP, bg {8},{9},{10}",
                    pct, btnTop, btnBottom, inkTop, inkBottom, inkCenterDip, btnCenterDip, delta, bgR, bgG, bgB));
                Assert(inkTop >= 0 && btnTop >= 0 && Math.Abs(delta) <= 2.0,
                    string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "Before you start: card text ink is centered on the Return to DHCP replica within 2 DIP at {0}% (delta {1:F2} DIP)", pct, delta));

                int cx0 = Math.Max(0, (int)Math.Floor(rb.Left * scale) - (int)Math.Round(20 * scale));
                int cy0 = y0;
                int cw = Math.Min(pxW - cx0, x1 - cx0 + 1 + (int)Math.Round(20 * scale));
                int ch = Math.Min(pxH - cy0, y1 - cy0 + 1);
                CroppedBitmap crop = new CroppedBitmap(rtb, new Int32Rect(cx0, cy0, cw, ch));
                PngBitmapEncoder enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(crop));
                using (FileStream fs = File.Create(System.IO.Path.Combine(outDir, "reminder-card-" + pct + ".png"))) enc.Save(fs);
            }
        }

        static List<DependencyObject> DialogVisuals(DependencyObject root)
        {
            List<DependencyObject> list = new List<DependencyObject>();
            WalkDialogVisuals(root, list);
            return list;
        }

        static void WalkDialogVisuals(DependencyObject node, List<DependencyObject> list)
        {
            if (node == null) return;
            list.Add(node);
            int n = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < n; i++) WalkDialogVisuals(VisualTreeHelper.GetChild(node, i), list);
        }

        static void SetTestDpi(Visual root, double scale)
        {
            // Use the same DPI for layout as for the rendered bitmap.
            System.Reflection.MethodInfo m = typeof(VisualTreeHelper).GetMethod("SetRootDpi",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            if (m == null) throw new InvalidOperationException("Offscreen test cannot set the layout DPI");
            if (m != null) m.Invoke(null, new object[] { root, new DpiScale(scale, scale) });
        }

        static void CheckIconRow(FrameworkElement root, FrameworkElement icon, TextBlock title, byte[] px,
            int pxW, int pxH, double scale, string label, bool goldOnly)
        {
            CheckIconRow(root, icon, title, null, px, pxW, pxH, scale, label, goldOnly);
        }

        // Andy (Dec 31 2026): an icon beside a block of text is centered on the whole text block.
        // When group is given, the target is the midpoint of the whole group (title plus description).
        static void CheckIconRow(FrameworkElement root, FrameworkElement icon, TextBlock title, FrameworkElement group, byte[] px,
            int pxW, int pxH, double scale, string label, bool goldOnly)
        {
            Rect ib = icon.TransformToAncestor(root).TransformBounds(new Rect(0, 0, icon.ActualWidth, icon.ActualHeight));
            Rect tb = title.TransformToAncestor(root).TransformBounds(new Rect(0, 0, title.ActualWidth, title.ActualHeight));
            int x0 = Math.Max(0, (int)Math.Floor(ib.Left * scale) - 2);
            int x1 = Math.Min(pxW - 1, (int)Math.Ceiling(Math.Min(ib.Right, tb.Left - 1) * scale) + 2);
            int y0 = Math.Max(0, (int)Math.Floor(ib.Top * scale) - 4);
            int y1 = Math.Min(pxH - 1, (int)Math.Ceiling(ib.Bottom * scale) + 4);
            int top = -1, bottom = -1;
            int stride = pxW * 4;
            for (int y = y0; y <= y1; y++)
            {
                bool ink = false;
                for (int x = x0; x <= x1; x++)
                {
                    int i = y * stride + x * 4;
                    int b = px[i], g = px[i + 1], r = px[i + 2], a = px[i + 3];
                    // Gold ink: red and green clearly above blue. Backgrounds are neutral or pale.
                    if (a > 0 && r - b > 70 && g - b > 40)
                    {
                        ink = true;
                        break;
                    }
                }
                if (ink)
                {
                    if (top < 0) top = y;
                    bottom = y;
                }
            }
            double iconCenter = ((top + bottom + 1) / 2.0) / scale;
            double blockTop;
            double blockBottom;
            if (group != null)
            {
                // Measure the rendered text ink: top of the title ink through the bottom of the description ink.
                Rect gr = group.TransformToAncestor(root).TransformBounds(new Rect(0, 0, group.ActualWidth, group.ActualHeight));
                int tx0 = Math.Max(0, (int)Math.Floor(gr.Left * scale));
                int tx1 = Math.Min(pxW - 1, (int)Math.Ceiling(gr.Right * scale));
                int ty0 = Math.Max(0, (int)Math.Floor(gr.Top * scale) - 2);
                int ty1 = Math.Min(pxH - 1, (int)Math.Ceiling(gr.Bottom * scale) + 2);
                int bgx = Math.Min(pxW - 1, tx1 + 8);
                int bgi = ((ty0 + ty1) / 2) * stride + bgx * 4;
                int bgB = px[bgi], bgG = px[bgi + 1], bgR = px[bgi + 2];
                int textTop = -1, textBottom = -1;
                for (int y = ty0; y <= ty1; y++)
                {
                    bool textInk = false;
                    for (int x = tx0; x <= tx1; x++)
                    {
                        int i = y * stride + x * 4;
                        int db = Math.Abs(px[i] - bgB) + Math.Abs(px[i + 1] - bgG) + Math.Abs(px[i + 2] - bgR);
                        if (db > 40) { textInk = true; break; }
                    }
                    if (textInk)
                    {
                        if (textTop < 0) textTop = y;
                        textBottom = y;
                    }
                }
                blockTop = textTop / scale;
                blockBottom = (textBottom + 1) / scale;
                if (textTop < 0) { blockTop = gr.Top; blockBottom = gr.Bottom; }
            }
            else
            {
                blockTop = tb.Top;
                blockBottom = tb.Bottom;
            }
            double titleCenter = (blockTop + blockBottom) / 2.0;
            double delta = iconCenter - titleCenter;
            bool ok = top >= 0 && Math.Abs(delta) <= 0.5;
            if (group != null)
            {
                // Andy (Dec 31 2026): simple layout-based centering, within one device pixel.
                double iconPx = iconCenter * scale;
                double textPx = titleCenter * scale;
                double deltaPx = (iconCenter - titleCenter) * scale;
                double allowedPx = 1.0;
                ok = top >= 0 && Math.Abs(deltaPx) <= allowedPx + 0.001;
                Assert(ok, string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "Risk icon is centered on its whole two-line text group ({0}): icon center {1:F2} px, group midpoint {2:F2} px, delta {3:F2} px, allowed {4:F1} px",
                    label, iconPx, textPx, deltaPx, allowedPx));
                Console.WriteLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "ICON CENTER {0}: icon ink {1:F2}..{2:F2} center {3:F2}, text ink {4:F2}..{5:F2} center {6:F2}, delta {7:F2} DIP",
                    label, top / scale, (bottom + 1) / scale, iconCenter, blockTop, blockBottom, titleCenter, delta));
                Console.WriteLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "ICON PIXELS {0}: icon center {1:F2} px, group midpoint {2:F2} px, delta {3:F2} px",
                    label, iconPx, textPx, deltaPx));
                return;
            }
            ok = top >= 0 && Math.Abs(delta) <= 0.5;
            Console.WriteLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "ICON CENTER {0}: icon ink {1:F2}..{2:F2} center {3:F2}, text ink {4:F2}..{5:F2} center {6:F2}, delta {7:F2} DIP",
                label, top / scale, (bottom + 1) / scale, iconCenter, blockTop, blockBottom, titleCenter, delta));
            Assert(ok, string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "Icon is vertically centered on its text block ({0}): delta {1:F2} DIP, tolerance 0.5", label, delta));
        }

        // Render the startup dialog inside its actual window, including window layout rounding.
        static void TestRiskIconCenteringInWindow()
        {
            foreach (AppTheme theme in new AppTheme[] { AppTheme.Light, AppTheme.Dark })
            {
                foreach (int pct in new int[] { 100, 150, 175 })
                {
                    DhcpReminderWindow win = new DhcpReminderWindow(theme);
                    try
                    {
                        win.WindowStartupLocation = WindowStartupLocation.Manual;
                        win.ShowActivated = false;
                        win.ShowInTaskbar = false;
                        win.Left = -20000;
                        win.Top = -20000;
                        win.Show();
                        SetTestDpi(win, pct / 100.0);
                        win.UpdateLayout();
                        PumpDispatcher();
                        win.UpdateLayout();

                        win.InvalidateArrange();
                        foreach (DependencyObject node in DialogVisuals(win)) { UIElement el = node as UIElement; if (el != null) { el.InvalidateMeasure(); el.InvalidateArrange(); } }
                        win.UpdateLayout();
                        Visual warm = PresentationSource.FromVisual(win).RootVisual;
                        RenderTargetBitmap warmBitmap = new RenderTargetBitmap(1, 1, 96, 96, PixelFormats.Pbgra32);
                        warmBitmap.Render(warm);
                        PumpDispatcher();
                        win.UpdateLayout();
                        Visual root = PresentationSource.FromVisual(win).RootVisual;
                        FrameworkElement rootElement = root as FrameworkElement;
                        if (rootElement == null) throw new InvalidOperationException("Startup window has no visual root");
                        double scale = VisualTreeHelper.GetDpi(win).DpiScaleY;
                        Assert(Math.Abs(scale - pct / 100.0) < 0.001,
                            "Startup window uses requested scale " + pct + "% (" + theme + ")");
                        FrameworkElement content = (FrameworkElement)win.Content;
                        Rect cb = content.TransformToAncestor(root).TransformBounds(new Rect(content.RenderSize));
                        int pw = (int)Math.Ceiling(cb.Right * scale) + 1;
                        int ph = (int)Math.Ceiling(cb.Bottom * scale) + 1;
                        RenderTargetBitmap rtb = new RenderTargetBitmap(pw, ph, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                        DrawingVisual backdrop = new DrawingVisual();
                        using (DrawingContext dc = backdrop.RenderOpen())
                            dc.DrawRectangle(content is Control ? ((Control)content).Background : Brushes.White, null,
                                new Rect(0, 0, pw / scale, ph / scale));
                        rtb.Render(backdrop);
                        rtb.Render(root);
                        byte[] px = new byte[pw * ph * 4];
                        rtb.CopyPixels(px, pw * 4, 0);
                        int rows = 0;
                        foreach (DependencyObject d in DialogVisuals(content))
                        {
                            Grid row = d as Grid;
                            if (row == null || row.Children.Count != 2 || row.ColumnDefinitions.Count != 2) continue;
                            Viewbox icon = row.Children[0] as Viewbox;
                            StackPanel text = row.Children[1] as StackPanel;
                            if (icon == null || text == null || text.Children.Count != 2) continue;
                            TextBlock title = text.Children[0] as TextBlock;
                            if (title == null) continue;
                            if (title.Text != "Your laptop may not have internet" &&
                                title.Text != "You could knock an existing device offline" &&
                                title.Text != "You could set off security alerts") continue;
                            rows++;
                            CheckIconRow(rootElement, icon, title, text, px, pw, ph, scale,
                                "startup window " + theme + " " + pct + "% '" + title.Text + "'", true);
                        }
                        Assert(rows == 3, "Startup window has three risk icon rows (" + theme + " " + pct + "%): " + rows);
                    }
                    finally { win.Close(); }
                }
            }
        }

        static void TestRiskIconCentering()
        {
            foreach (AppTheme theme in new AppTheme[] { AppTheme.Light, AppTheme.Dark })
            {
                foreach (int pct in new int[] { 100, 150, 175 })
                {
                    double scale = pct / 100.0;
                    DhcpReminderView view = new DhcpReminderView();
                    ThemeManager.ApplyTheme(view.Resources, theme);
                    SetTestDpi(view, scale);
                    view.Measure(new Size(640, double.PositiveInfinity));
                    double h = Math.Ceiling(view.DesiredSize.Height);
                    LayoutControl(view, 640, h);
                    int pxW = (int)Math.Round(640 * scale), pxH = (int)Math.Round(h * scale);
                    RenderTargetBitmap rtb = new RenderTargetBitmap(pxW, pxH, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                    rtb.Render(view);
                    byte[] px = new byte[pxW * pxH * 4];
                    rtb.CopyPixels(px, pxW * 4, 0);

                    int rows = 0;
                    foreach (DependencyObject d in DialogVisuals(view))
                    {
                        Grid row = d as Grid;
                        if (row == null || row.Children.Count != 2) continue;
                        Viewbox icon = row.Children[0] as Viewbox;
                        StackPanel text = row.Children[1] as StackPanel;
                        if (icon == null || text == null || text.Children.Count != 2 || row.ColumnDefinitions.Count != 2) continue;
                        TextBlock title = text.Children[0] as TextBlock;
                        if (title == null) continue;
                        if (title.Text != "Your laptop may not have internet" &&
                            title.Text != "You could knock an existing device offline" &&
                            title.Text != "You could set off security alerts") continue;
                        rows++;
                        CheckIconRow(view, icon, title, text, px, pxW, pxH, scale,
                            "startup " + theme + " " + pct + "% '" + title.Text + "'", true);
                    }
                    Assert(rows == 3, "Startup dialog has three risk icon rows (" + theme + " " + pct + "%): " + rows);

                    DisconnectedInterfaceDialogWindow dw = new DisconnectedInterfaceDialogWindow(
                        "The interface 'Test-LAN' is currently 'Down', not connected.", theme);
                    FrameworkElement content = dw.Content as FrameworkElement;
                    dw.Content = null;
                    ThemeManager.ApplyTheme(content.Resources, theme);
                    Border host = new Border { Child = content };
                    ThemeManager.ApplyTheme(host.Resources, theme);
                    host.SetResourceReference(Border.BackgroundProperty, "DialogBodyBrush");
                    TextOptions.SetTextFormattingMode(host, TextFormattingMode.Display);
                    host.SetValue(TextElement.FontFamilyProperty, new FontFamily("Segoe UI"));
                    SetTestDpi(host, scale);
                    host.Measure(new Size(560, double.PositiveInfinity));
                    double ch = Math.Ceiling(host.DesiredSize.Height);
                    LayoutControl(host, 560, ch);
                    int cw = (int)Math.Round(560 * scale), chh = (int)Math.Round(ch * scale);
                    RenderTargetBitmap cr = new RenderTargetBitmap(cw, chh, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                    cr.Render(host);
                    byte[] cp = new byte[cw * chh * 4];
                    cr.CopyPixels(cp, cw * 4, 0);
                    FrameworkElement ci = FindByAutomationId<FrameworkElement>(host, AutomationIds.DisconnectedDialog + ".WarningIcon");
                    TextBlock ct = FindByAutomationId<TextBlock>(host, AutomationIds.DisconnectedDialog + ".Title");
                    Assert(ci != null && ct != null, "Confirm dialog exposes its warning icon and title (" + theme + " " + pct + "%)");
                    if (ci != null && ct != null)
                        CheckIconRow(host, ci, ct, cp, cw, chh, scale, "confirm " + theme + " " + pct + "%", true);
                    dw.Close();
                }
            }
        }

        static void CheckRestoredWarningDialog(FrameworkElement root, string name, string tag)
        {
            int tinted = 0;
            foreach (DependencyObject d in DialogVisuals(root))
            {
                string id = AutomationProperties.GetAutomationId(d);
                if (id == "DhcpReminder.RiskPanel" || id.EndsWith(".WarningPanel", StringComparison.Ordinal)) tinted++;
                Border b = d as Border;
                if (b != null && (BrushColor(b.Background) == Color.FromRgb(0xFF, 0xF8, 0xDB) ||
                                  BrushColor(b.BorderBrush) == Color.FromRgb(0xEF, 0xB1, 0x00))) tinted++;
            }
            Assert(tinted == 0, "The " + name + " dialog has its original layout without the D panel (" + tag + ")");
        }

        static List<string> DialogStructure(FrameworkElement root)
        {
            List<string> result = new List<string>();
            foreach (DependencyObject d in DialogVisuals(root))
            {
                string line = d.GetType().FullName + " #" + AutomationProperties.GetAutomationId(d);
                Visual v = d as Visual;
                if (v != null)
                {
                    FrameworkElement f = d as FrameworkElement;
                    Size size = f != null ? f.RenderSize : new Size(0, 0);
                    Rect r = ReferenceEquals(v, root) ? new Rect(new Point(0, 0), size) :
                        v.TransformToAncestor(root).TransformBounds(new Rect(new Point(0, 0), size));
                    line += string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        " [{0:F2},{1:F2},{2:F2},{3:F2}]", r.X, r.Y, r.Width, r.Height);
                }
                UIElement u = d as UIElement;
                if (u != null) line += " visibility=" + u.Visibility + " opacity=" + u.Opacity.ToString(System.Globalization.CultureInfo.InvariantCulture);
                TextBlock t = d as TextBlock;
                if (t != null) line += " text=" + t.Text + " font=" + t.FontSize.ToString(System.Globalization.CultureInfo.InvariantCulture);
                result.Add(line);
            }
            return result;
        }

        static FrameworkElement BuildDialogForTheme(bool confirm, AppTheme theme)
        {
            if (!confirm)
            {
                DhcpReminderView view = new DhcpReminderView();
                ThemeManager.ApplyTheme(view.Resources, theme);
                view.Measure(new Size(640, double.PositiveInfinity));
                LayoutControl(view, 640, Math.Ceiling(view.DesiredSize.Height));
                return view;
            }
            DisconnectedInterfaceDialogWindow dw = new DisconnectedInterfaceDialogWindow(
                "The interface 'Test-LAN' is currently 'Down', not connected.", theme);
            FrameworkElement content = dw.Content as FrameworkElement;
            dw.Content = null;
            Border host = new Border { Child = content };
            ThemeManager.ApplyTheme(host.Resources, theme);
            host.SetValue(TextElement.FontFamilyProperty, new FontFamily("Segoe UI"));
            host.Measure(new Size(560, double.PositiveInfinity));
            LayoutControl(host, 560, Math.Ceiling(host.DesiredSize.Height));
            dw.Close();
            return host;
        }

        static void TestWarningDialogsSameStructure()
        {
            foreach (bool confirm in new bool[] { false, true })
            {
                string name = confirm ? "confirm" : "startup";
                List<string> light = DialogStructure(BuildDialogForTheme(confirm, AppTheme.Light));
                List<string> dark = DialogStructure(BuildDialogForTheme(confirm, AppTheme.Dark));
                int differences = Math.Abs(light.Count - dark.Count);
                for (int i = 0; i < Math.Min(light.Count, dark.Count); i++)
                {
                    if (light[i] != dark[i])
                    {
                        differences++;
                        Console.WriteLine("THEME STRUCTURE DIFF " + name + " " + i + ": light " + light[i] + " | dark " + dark[i]);
                    }
                }
                Console.WriteLine("THEME STRUCTURE " + name + ": light " + light.Count + " nodes, dark " + dark.Count + " nodes, differences " + differences);
                Assert(light.Count > 5 && differences == 0,
                    "The " + name + " dialog has the same visual tree and layout bounds in Light and Dark (" + differences + " differences)");
            }
        }

        static void CollectBannerElements(DependencyObject node, List<DependencyObject> list)
        {
            if (node == null || list.Contains(node)) return;
            list.Add(node);
            if (node is Visual || node is System.Windows.Media.Media3D.Visual3D)
            {
                int n = VisualTreeHelper.GetChildrenCount(node);
                for (int i = 0; i < n; i++) CollectBannerElements(VisualTreeHelper.GetChild(node, i), list);
            }
            foreach (object child in LogicalTreeHelper.GetChildren(node))
            {
                DependencyObject d = child as DependencyObject;
                if (d != null) CollectBannerElements(d, list);
            }
        }

        static void TestWarningStyleD()
        {
            foreach (AppTheme theme in new AppTheme[] { AppTheme.Light, AppTheme.Dark })
            {
                string tag = theme.ToString();
                DhcpReminderView warn = new DhcpReminderView();
                ThemeManager.ApplyTheme(warn.Resources, theme);
                LayoutControl(warn, 640, 760);
                CheckRestoredWarningDialog(warn, "startup", tag);
                TextBlock eyebrow = null;
                foreach (DependencyObject d in DialogVisuals(warn))
                {
                    TextBlock tb = d as TextBlock;
                    if (tb != null && tb.Text == "BEFORE YOU START") eyebrow = tb;
                }
                Color eyebrowWant = theme == AppTheme.Light ? BrushColor(warn.TryFindResource("TextBrush") as Brush) : Color.FromRgb(0xEF, 0xB1, 0x00);
                Assert(eyebrow != null && BrushColor(eyebrow.Foreground) == eyebrowWant,
                    "Startup eyebrow is primary text in Light and gold in Dark (" + tag + ")");

                DisconnectedInterfaceDialogWindow dlg = new DisconnectedInterfaceDialogWindow("The interface 'Test-LAN' is currently 'Down', not connected.", theme);
                FrameworkElement dlgContent = dlg.Content as FrameworkElement;
                dlg.Content = null;
                ThemeManager.ApplyTheme(dlgContent.Resources, theme);
                LayoutControl(dlgContent, 560, 300);
                CheckRestoredWarningDialog(dlgContent, "confirm", tag);
                dlg.Close();

                MainWindowViewModel vm = new MainWindowViewModel(new FakeNetworkService(true), () => "19:12:30");
                vm.Initialize();
                vm.ApplyCommand.Execute(null);
                MainWindowView main = new MainWindowView(vm);
                ThemeManager.ApplyTheme(main.Resources, theme);
                LayoutControl(main, 1120, 782);
                Border banner = FindByAutomationId<Border>(main, AutomationIds.MainBanner);
                Assert(banner != null && vm.BannerKind == BannerKind.Amber, "Main banner is the bound-addresses warning (" + tag + ") kind=" + vm.BannerKind);
                if (banner != null)
                {
                    Assert(banner.BorderThickness.Left == 4 && banner.BorderThickness.Top == 0 && banner.BorderThickness.Right == 0 && banner.BorderThickness.Bottom == 0,
                        "Bound-addresses banner has a 4 DIP left bar (" + tag + "): " + banner.BorderThickness);
                    Assert(banner.CornerRadius.TopLeft == 0, "Bound-addresses banner has square corners (" + tag + ")");
                    Assert(BrushColor(banner.BorderBrush) == Color.FromRgb(0xEF, 0xB1, 0x00), "Bound-addresses banner left bar is #EFB100 (" + tag + ")");
                    Color tint = theme == AppTheme.Light ? Color.FromRgb(0xFF, 0xF8, 0xDB) : Color.FromRgb(0x37, 0x33, 0x28);
                    Assert(BrushColor(banner.Background) == tint, "Bound-addresses banner tint (" + tag + "): " + BrushColor(banner.Background));
                }
                Button show = FindByAutomationId<Button>(main, AutomationIds.MainShowCurrentButton);
                Button link = FindByAutomationId<Button>(main, AutomationIds.MainGatewayLink);
                bool bannerReady = banner != null && link != null && show != null && link.ActualWidth > 0 && show.ActualWidth > 0;
                List<string> between = new List<string>();
                double gap = -1;
                if (bannerReady)
                {
                    Rect linkRect = link.TransformToAncestor(banner).TransformBounds(new Rect(link.RenderSize));
                    Rect showRect = show.TransformToAncestor(banner).TransformBounds(new Rect(show.RenderSize));
                    gap = showRect.Left - linkRect.Right;
                    HashSet<DependencyObject> excluded = new HashSet<DependencyObject>();
                    foreach (FrameworkElement control in new FrameworkElement[] { link, show, FindByAutomationId<FrameworkElement>(main, AutomationIds.MainBannerTitle), FindByAutomationId<FrameworkElement>(main, AutomationIds.MainBannerSubtitle) })
                    {
                        if (control == null) continue;
                        List<DependencyObject> inside = new List<DependencyObject>();
                        CollectBannerElements(control, inside);
                        foreach (DependencyObject d in inside) excluded.Add(d);
                        for (DependencyObject parent = control; parent != null; parent = LogicalTreeHelper.GetParent(parent) ?? ((parent is Visual) ? VisualTreeHelper.GetParent(parent) : null))
                        {
                            excluded.Add(parent);
                            if (parent == banner) break;
                        }
                    }
                    List<DependencyObject> all = new List<DependencyObject>();
                    CollectBannerElements(banner, all);
                    foreach (DependencyObject d in all)
                    {
                        FrameworkElement fe = d as FrameworkElement;
                        if (fe == null || fe == banner) continue;
                        string id = (fe.Name + " " + AutomationProperties.GetAutomationId(fe)).ToLowerInvariant();
                        bool named = id.Contains("divider") || id.Contains("separator") || fe is Separator;
                        bool inOrder = false;
                        // Structural check also catches collapsed dividers that have no arranged size.
                        Grid grid = fe.Parent as Grid;
                        if (grid != null && Grid.GetColumn(fe) == Grid.GetColumn(link.Parent as UIElement) && !excluded.Contains(fe)) inOrder = true;
                        Panel owner = fe.Parent as Panel;
                        if (owner != null && owner.Children.Contains(link) && fe != link) inOrder = true;
                        bool visualBetween = false;
                        if (!excluded.Contains(fe))
                        {
                            bool connected = false;
                            Rect rect = Rect.Empty;
                            for (DependencyObject v = fe; v != null; v = (v is Visual) ? VisualTreeHelper.GetParent(v) : null)
                            {
                                if (v == banner) { connected = true; break; }
                            }
                            if (connected)
                            {
                                rect = fe.TransformToAncestor(banner).TransformBounds(new Rect(fe.RenderSize));
                                double center = (rect.Left + rect.Right) / 2;
                                visualBetween = fe.ActualWidth > 0 && fe.ActualHeight > 0 &&
                                    center > linkRect.Right - 0.5 && center < showRect.Left + 0.5;
                            }
                        }
                        if (named || inOrder || visualBetween)
                            between.Add(fe.GetType().Name + "(" + fe.Width + "x" + fe.Height + ")");
                    }
                }
                Assert(bannerReady && between.Count == 0, "Banner has no divider between the gateway link and Show Current (" + tag + "): " + string.Join(", ", between.ToArray()));
                Assert(bannerReady && gap >= 16 && gap <= 28, "Gateway link and Show Current have a balanced gap (" + tag + "): " + gap + " DIP");
                Color showWant = theme == AppTheme.Light ? Color.FromRgb(0xC8, 0xC8, 0xC8) : Color.FromRgb(0x80, 0x80, 0x80);
                Assert(show != null && BrushColor(show.BorderBrush) == showWant, "Show Current has its own neutral border (" + tag + "): " + BrushColor(show == null ? null : show.BorderBrush));
            }
        }

        static void TestDarkWarningBaselineAndPdfLayout(string snapDir)
        {
            string outDir = string.IsNullOrEmpty(snapDir)
                ? System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(WpfFoundationTest).Assembly.Location), "warn-base")
                : snapDir;
            Directory.CreateDirectory(outDir);
            // 2.3.169b (gilfoyle H1): the dark startup and Interface not connected dialogs changed on
            // purpose when the startup risk icons were centered on their whole two-line text groups, and the header icon stayed centered on its title, in both
            // themes. The baselines are stored PNGs rendered at a 96 DPI system scale, the scale CI
            // runners use, and compared as decoded pixels. MateBookX runs at 175%, and layout rounding
            // and Display text formatting follow the system scale, so the render below runs with the
            // thread switched to DPI-unaware (96 DPI) and then restored. That makes the local run
            // match CI.
            // WPF caches the system scale once it is first used, so a thread DPI switch inside this
            // process has no effect after earlier tests. A fresh child process of this same exe
            // switches to DPI-unaware before its first WPF call and renders both dialogs.
            int baselineChildExit = RenderDarkBaselinesInChild(outDir);
            Assert(baselineChildExit == 0, "Dark baseline child render (96 DPI system scale) exited 0 (exit " + baselineChildExit + ")");
            foreach (string rendered in new string[] { "baseline-startup-dark-175.png", "baseline-disconnected-dark-175.png" })
            {
                string rp = System.IO.Path.Combine(outDir, rendered);
                Assert(File.Exists(rp) && new FileInfo(rp).Length > 5000, "Snapshot rendered: " + rendered);
            }

            CompareDarkBaseline(outDir, "baseline-startup-dark-175.png", "startup-dark-175-96dpi.png",
                "Dark startup dialog matches the centered-icon baseline (decoded pixels, 96 DPI system scale)");
            CompareDarkBaseline(outDir, "baseline-disconnected-dark-175.png", "disconnected-dark-175-96dpi.png",
                "Dark Interface not connected dialog matches the centered-icon baseline (decoded pixels, 96 DPI system scale)");

            byte[] pdf = HelpTopicRegistry.CreateAll()[0].BuildPdfBytes();
            string ascii = Encoding.GetEncoding(28591).GetString(pdf);
            int pages = System.Text.RegularExpressions.Regex.Matches(ascii, @"/Type /Page\b").Count;
            Assert(pages == 2, "What PDF stays at 2 pages (" + pages + ")");
            int split = ascii.IndexOf("/Count 2", StringComparison.Ordinal);
            int same = ascii.IndexOf("(Same street, same range)", StringComparison.Ordinal);
            int page2 = ascii.IndexOf("Page 2 of 2", StringComparison.Ordinal);
            // Page streams are in order; the first footer marks the end of page 1.
            int page1Footer = ascii.IndexOf("Page 1 of 2", StringComparison.Ordinal);
            Assert(same > page1Footer && page1Footer > 0, "What PDF puts Same street, same range on page 2");

            System.Text.RegularExpressions.MatchCollection texts = System.Text.RegularExpressions.Regex.Matches(ascii, @"/F([123]) ([0-9.]+) Tf ([0-9.]+) ([0-9.]+) Td \(((?:\\.|[^\\)])*)\) Tj");
            bool straight = false;
            foreach (System.Text.RegularExpressions.Match m in texts)
            {
                string body = m.Groups[5].Value;
                if (body.IndexOf('"') >= 0 || body.IndexOf('\'') >= 0) straight = true;
            }
            Assert(!straight, "Help PDF content has no straight quotes");

            double prevY = double.NaN;
            double prevSize = 0;
            bool leadingOk = true;
            int leadingPairs = 0;
            foreach (System.Text.RegularExpressions.Match m in texts)
            {
                double size = double.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
                double y = double.Parse(m.Groups[4].Value, System.Globalization.CultureInfo.InvariantCulture);
                if (Math.Abs(size - 10) < 0.01 && !double.IsNaN(prevY) && Math.Abs(prevSize - 10) < 0.01)
                {
                    double gap = prevY - y;
                    if (gap > 8.0 && gap < 16.5)
                    {
                        leadingPairs++;
                        if (gap / size < 1.35) leadingOk = false;
                    }
                }
                prevY = y;
                prevSize = size;
            }
            Assert(leadingOk && leadingPairs >= 4, "Help PDF body leading is at least 1.35 (" + leadingPairs + " line pairs)");

            bool leftOk = true;
            int leftCount = 0;
            foreach (System.Text.RegularExpressions.Match m in texts)
            {
                double size = double.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
                double x = double.Parse(m.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture);
                string body = m.Groups[5].Value;
                bool diagramButton = body == "Apply Static IPs" || body == "Return to DHCP";
                bool prose = Math.Abs(size - 10) < 0.01 || Math.Abs(size - 18) < 0.01 || body.StartsWith("IPbind v", StringComparison.Ordinal) || (m.Groups[1].Value == "2" && Math.Abs(size - 12) < 0.01) || (m.Groups[1].Value == "2" && Math.Abs(size - 11) < 0.01);
                if (prose && !diagramButton)
                {
                    leftCount++;
                    if (Math.Abs(x - 35.0) > 1.0) leftOk = false;
                }
            }
            Assert(leftOk && leftCount >= 8, "Help PDF prose and band titles share one left edge at 35 pt (" + leftCount + " starts)");
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern IntPtr SetThreadDpiAwarenessContext(IntPtr dpiContext);

        static int RenderDarkBaselinesInChild(string outDir)
        {
            string exe = typeof(WpfFoundationTest).Assembly.Location;
            ProcessStartInfo psi = new ProcessStartInfo(exe, "--render-dark-baselines-96 \"" + outDir + "\"");
            psi.UseShellExecute = false;
            psi.WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory;
            psi.RedirectStandardOutput = true;
            using (Process child = Process.Start(psi))
            {
                child.StandardOutput.ReadToEnd();
                if (!child.WaitForExit(120000)) { try { child.Kill(); } catch { } return -1; }
                return child.ExitCode;
            }
        }

        static byte[] DecodePixels(string path, out int width, out int height)
        {
            using (FileStream fs = File.OpenRead(path))
            {
                BitmapDecoder dec = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                FormatConvertedBitmap conv = new FormatConvertedBitmap(dec.Frames[0], PixelFormats.Bgra32, null, 0);
                width = conv.PixelWidth;
                height = conv.PixelHeight;
                byte[] px = new byte[width * height * 4];
                conv.CopyPixels(px, width * 4, 0);
                return px;
            }
        }

        static string FindRepoRoot()
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            for (int i = 0; i < 6 && dir != null; i++)
            {
                if (File.Exists(System.IO.Path.Combine(dir, "IPbind.cs")) && Directory.Exists(System.IO.Path.Combine(dir, "wpf"))) return dir;
                dir = System.IO.Path.GetDirectoryName(dir);
            }
            return null;
        }

        static void CompareDarkBaseline(string outDir, string actualName, string baselineName, string label)
        {
            string root = FindRepoRoot();
            string baseline = root == null ? null : System.IO.Path.Combine(root, ".github", "test", "fixtures", "dark-warning-baselines", baselineName);
            if (baseline == null || !File.Exists(baseline))
            {
                Assert(false, label + " (baseline file missing: " + baselineName + ")");
                return;
            }
            int aw, ah, bw, bh;
            byte[] actual = DecodePixels(System.IO.Path.Combine(outDir, actualName), out aw, out ah);
            byte[] expected = DecodePixels(baseline, out bw, out bh);
            if (aw != bw || ah != bh)
            {
                Assert(false, label + " (size " + aw + "x" + ah + " vs baseline " + bw + "x" + bh + ")");
                return;
            }
            int diff = 0, minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1, maxDelta = 0;
            for (int i = 0; i < actual.Length; i += 4)
            {
                int d = 0;
                for (int k = 0; k < 4; k++) d = Math.Max(d, Math.Abs(actual[i + k] - expected[i + k]));
                if (d == 0) continue;
                diff++;
                maxDelta = Math.Max(maxDelta, d);
                int pix = i / 4, x = pix % aw, y = pix / aw;
                minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
            }
            string detail = diff == 0 ? "" : " (" + diff + " pixels differ, max channel delta " + maxDelta + ", box (" + minX + "," + minY + ")-(" + maxX + "," + maxY + "); actual kept at " + System.IO.Path.Combine(outDir, actualName) + ")";
            Assert(diff == 0, label + detail);
        }

        static string Sha256File(string path)
        {
            using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
            using (FileStream fs = File.OpenRead(path))
            {
                byte[] hash = sha.ComputeHash(fs);
                StringBuilder sb = new StringBuilder();
                foreach (byte b in hash) sb.Append(b.ToString("X2"));
                return sb.ToString();
            }
        }

    }
}
