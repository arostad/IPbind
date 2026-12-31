using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using IPbind.Wpf.Infrastructure;
using IPbind.Wpf.Services;
using IPbind.Wpf.ViewModels;

namespace IPbind.Wpf.Views
{
    public sealed class HelpView : UserControl
    {
        readonly HelpViewModel vm;
        readonly List<Border> topicNav = new List<Border>();
        TextBlock topicTitle;
        TextBlock topicSub;
        ScrollViewer scroller;

        public event Action CloseRequested;

        public HelpView(HelpViewModel viewModel)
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

            DockPanel fRow = new DockPanel();
            Button closeBtn = new Button
            {
                Content = "Close",
                VerticalAlignment = VerticalAlignment.Center
            };
            closeBtn.SetResourceReference(StyleProperty, "DialogSecondaryButtonStyle");
            closeBtn.Click += delegate { if (CloseRequested != null) CloseRequested(); };
            AutomationProperties.SetAutomationId(closeBtn, AutomationIds.HelpCloseButton);
            DockPanel.SetDock(closeBtn, Dock.Right);
            fRow.Children.Add(closeBtn);

            TextBlock exportStatus = new TextBlock
            {
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center
            };
            exportStatus.SetResourceReference(TextBlock.ForegroundProperty, "GreenTextBrush");
            exportStatus.SetBinding(TextBlock.TextProperty, new Binding("ExportStatus"));
            AutomationProperties.SetAutomationId(exportStatus, AutomationIds.HelpExportStatus);
            fRow.Children.Add(exportStatus);

            footer.Child = fRow;
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);

            // Split workspace: Left topic list (220 DIP) + Right topic content (*)
            Grid split = new Grid();
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Topic sidebar
            Border sidebar = new Border
            {
                BorderThickness = new Thickness(0, 0, 1, 0),
                Padding = new Thickness(12, 16, 12, 12),
                SnapsToDevicePixels = true
            };
            sidebar.SetResourceReference(Border.BackgroundProperty, "ChromeBrush");
            sidebar.SetResourceReference(Border.BorderBrushProperty, "BorderSubtleBrush");

            DockPanel sideDock = new DockPanel { LastChildFill = true };
            StackPanel sideHead = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(4, 0, 0, 12)
            };
            UIElement bookIcon = VectorIcons.CreateDynamic(VectorIcons.Kind.Book, 16, "MutedTextBrush");
            ((FrameworkElement)bookIcon).Margin = new Thickness(0, 0, 8, 0);
            TextBlock sideTitle = new TextBlock
            {
                Text = "Help topics",
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            sideTitle.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            sideHead.Children.Add(bookIcon);
            sideHead.Children.Add(sideTitle);
            DockPanel.SetDock(sideHead, Dock.Top);
            sideDock.Children.Add(sideHead);

            StackPanel topicButtons = new StackPanel();
            AutomationProperties.SetAutomationId(topicButtons, AutomationIds.HelpTopicList);
            foreach (HelpTopic topic in vm.Topics)
            {
                HelpTopic t = topic;
                Border item = new Border
                {
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(10, 8, 10, 8),
                    Margin = new Thickness(0, 0, 0, 4),
                    SnapsToDevicePixels = true,
                    Cursor = System.Windows.Input.Cursors.Hand
                };
                TextBlock lbl = new TextBlock
                {
                    Text = string.IsNullOrEmpty(t.NavTitle) ? t.Title : t.NavTitle,
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    TextWrapping = TextWrapping.Wrap
                };
                item.Child = lbl;
                item.Tag = t;
                AutomationProperties.SetAutomationId(item, "Help.Topic." + t.Id);
                item.MouseLeftButtonUp += delegate
                {
                    vm.SelectedTopic = t;
                };
                topicButtons.Children.Add(item);
                topicNav.Add(item);
            }
            StyleTopicNav();
            sideDock.Children.Add(topicButtons);
            sidebar.Child = sideDock;
            Grid.SetColumn(sidebar, 0);
            split.Children.Add(sidebar);

            // Topic content area
            DockPanel contentDock = new DockPanel { LastChildFill = true };

            // Topic header bar with Export PDF button
            Border topBar = new Border
            {
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(20, 14, 20, 14),
                SnapsToDevicePixels = true
            };
            topBar.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
            topBar.SetResourceReference(Border.BorderBrushProperty, "BorderSubtleBrush");

            DockPanel barRow = new DockPanel();
            Button exportBtn = new Button
            {
                VerticalAlignment = VerticalAlignment.Center,
                Content = MakeExportLabel()
            };
            exportBtn.Click += delegate
            {
                Dispatcher.BeginInvoke(new Action(delegate { vm.ExportPdfCommand.Execute(null); }), System.Windows.Threading.DispatcherPriority.Background);
            };
            exportBtn.SetResourceReference(StyleProperty, "PrimaryButtonStyle");
            AutomationProperties.SetAutomationId(exportBtn, AutomationIds.HelpExportPdfButton);
            DockPanel.SetDock(exportBtn, Dock.Right);
            barRow.Children.Add(exportBtn);

            StackPanel titleStack = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
            topicTitle = new TextBlock
            {
                Text = vm.SelectedTopic != null ? vm.SelectedTopic.Title : "Help",
                FontSize = 17,
                FontWeight = FontWeights.SemiBold
            };
            topicTitle.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            AutomationProperties.SetAutomationId(topicTitle, AutomationIds.HelpTopicTitle);

            topicSub = new TextBlock
            {
                Text = vm.SelectedTopic != null ? vm.SelectedTopic.Subtitle : "",
                FontSize = 12,
                Margin = new Thickness(0, 2, 0, 0)
            };
            topicSub.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");

            titleStack.Children.Add(topicTitle);
            titleStack.Children.Add(topicSub);
            barRow.Children.Add(titleStack);

            topBar.Child = barRow;
            DockPanel.SetDock(topBar, Dock.Top);
            contentDock.Children.Add(topBar);

            // Scrollable CIDR topic body
            scroller = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            AutomationProperties.SetAutomationId(scroller, AutomationIds.HelpContentScroll);
            scroller.Content = BuildSelectedContent();
            vm.PropertyChanged += delegate(object sender, System.ComponentModel.PropertyChangedEventArgs e)
            {
                if (e.PropertyName == "SelectedTopic") ShowSelectedTopic();
            };
            contentDock.Children.Add(scroller);

            Grid.SetColumn(contentDock, 1);
            split.Children.Add(contentDock);

            root.Children.Add(split);
            return root;
        }


        UIElement BuildSelectedContent()
        {
            if (vm.SelectedTopic != null && vm.SelectedTopic.Id == HelpTopicRegistry.WhatTopicId)
                return BuildWhatContent();
            return BuildCidrContent();
        }

        void ShowSelectedTopic()
        {
            if (topicTitle != null)
                topicTitle.Text = vm.SelectedTopic != null ? vm.SelectedTopic.Title : "Help";
            if (topicSub != null)
                topicSub.Text = vm.SelectedTopic != null ? vm.SelectedTopic.Subtitle : "";
            if (scroller != null)
            {
                scroller.Content = BuildSelectedContent();
                scroller.ScrollToTop();
            }
            StyleTopicNav();
        }

        void StyleTopicNav()
        {
            foreach (Border item in topicNav)
            {
                HelpTopic t = item.Tag as HelpTopic;
                bool on = vm.SelectedTopic != null && t != null && t.Id == vm.SelectedTopic.Id;
                TextBlock lbl = item.Child as TextBlock;
                if (on)
                {
                    item.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
                    if (lbl != null) lbl.Foreground = Brushes.White;
                }
                else
                {
                    item.Background = Brushes.Transparent;
                    if (lbl != null) lbl.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                }
            }
        }


        static UIElement BuildDiagramLegend()
        {
            StackPanel row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 8, 0, 0)
            };
            AutomationProperties.SetAutomationId(row, "Help.WhatLegend");
            row.Children.Add(LegendSwatch(true));
            TextBlock a = new TextBlock { Text = "Your laptop's address", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 22, 0) };
            a.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            row.Children.Add(a);
            row.Children.Add(LegendSwatch(false));
            TextBlock b = new TextBlock { Text = "Equipment address", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
            b.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            row.Children.Add(b);
            return row;
        }

        static Border LegendSwatch(bool laptop)
        {
            Border b = new Border
            {
                Width = 22,
                Height = 14,
                CornerRadius = new CornerRadius(2),
                BorderThickness = new Thickness(laptop ? 0 : 1.25),
                VerticalAlignment = VerticalAlignment.Center
            };
            if (laptop) b.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
            else
            {
                b.Background = Brushes.Transparent;
                b.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
            }
            return b;
        }

        UIElement BuildWhatContent()
        {
            StackPanel body = new StackPanel { Margin = new Thickness(20, 16, 20, 20) };
            AutomationProperties.SetAutomationId(body, "Help.WhatSection");

            Border callout = new Border
            {
                BorderThickness = new Thickness(3, 0, 0, 0),
                Padding = new Thickness(14, 12, 14, 12),
                Margin = new Thickness(0, 0, 0, 12),
                SnapsToDevicePixels = true
            };
            callout.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
            callout.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
            StackPanel call = new StackPanel();
            TextBlock head = new TextBlock
            {
                Text = "The addresses in the list are given to YOUR laptop, not to the equipment.",
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8)
            };
            head.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            call.Children.Add(head);
            call.Children.Add(MakeParagraph(
                "Your equipment is at 192.168.1.10. The list entry 192.168.1.98/24 gives YOUR laptop the address 192.168.1.98, so it's in the same range and can talk to 192.168.1.10. The .98 is your laptop's address, not the equipment's."));
            call.Children.Add(MakeParagraph(
                "Several entries exist because different equipment lives in different ranges, so the laptop gets one address in each range at the same time."));
            callout.Child = call;
            body.Children.Add(callout);

            Border fig = MakeCard();
            fig.Margin = new Thickness(0, 0, 0, 12);
            StackPanel figStack = new StackPanel();
            figStack.Children.Add(new HelpNetworkDiagram());
            TextBlock caption = new TextBlock
            {
                Text = "Each line gives your laptop an address in that equipment's range.",
                FontSize = 12,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 8, 0, 0)
            };
            caption.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            figStack.Children.Add(caption);
            figStack.Children.Add(BuildDiagramLegend());
            fig.Child = figStack;
            body.Children.Add(fig);

            body.Children.Add(TextCard("Same street, same range", new string[] {
                "Think of each subnet as a street. Devices can only talk directly to neighbors on the same street. Equipment often lives on streets your laptop isn't on, so IPbind gives your laptop a house on each of those streets: the addresses in the list. Return to DHCP gives those houses back and moves the laptop home to its usual neighborhood, where it's handed an address automatically."
            }, null));

            body.Children.Add(TextCard("What DHCP is", new string[] {
                "On most networks, like at the office or at home, you never have to set your computer's IP address by hand. A DHCP server, usually built into the router or firewall, takes care of it. When your laptop connects, it calls out to the whole network: \"I'm new here, can someone give me an address?\" The DHCP server answers with an offer: an address, the way out to the internet (the gateway), and the DNS servers that turn names like google.com into addresses. Your laptop accepts, the server confirms, and you're connected, usually within a second or two. The address is only on loan, and the laptop quietly renews it while it stays connected.",
                "Equipment networks usually have no DHCP server, so when your laptop calls out, nobody answers. Windows then gives itself a placeholder 169.254.x.x address that can't reach anything. That's the gap IPbind fills."
            }, null));

            body.Children.Add(TextCard("What Apply Static IPs does", new string[] {
                "Apply Static IPs adds every address in the 'IP addresses to bind' list to the network adapter you selected, using Windows' built-in netsh tool. With Keep DHCP on (the default on Windows 10 version 1703 and later), those addresses sit alongside any address DHCP already gave the adapter. With Keep DHCP off, the listed addresses replace it. IPbind doesn't add a gateway, so these addresses only reach equipment in their own ranges, and your laptop's regular internet connection, like Wi-Fi, keeps working as usual."
            }, null));

            body.Children.Add(TextCard("What Return to DHCP does", new string[] {
                "The addresses you apply stay on the adapter until you click Return to DHCP, even after you close IPbind or restart. Return to DHCP removes exactly the addresses IPbind added, undoes any DNS change it made, and switches the adapter back to automatic (DHCP), so the next network you plug into can hand it a normal address. Click it before you plug into a live network (office, home or public), so your laptop doesn't carry equipment addresses onto it."
            }, null));

            body.Children.Add(TextCard("Advanced: Gateway support (optional)", new string[] {
                "Gateway support lets you point one of your addresses at a router, for setups where a router shares the wire with the equipment but doesn't hand out addresses. For example, a site might have a cellular router or firewall with its DHCP server turned off, sitting on the same network as the equipment but in a different address range. Add an address in the router's range, set the gateway to the router, choose which address it's attached to, and enter DNS servers in Settings. You can then reach the internet through that router and the equipment at the same time.",
                "The gateway is added with a very high route metric (9999), so it never takes over from a normal internet connection like Wi-Fi. DNS servers you enter apply to the whole adapter, replacing the ones DHCP provided, until you click Return to DHCP."
            }, "Most people never need this. If you're just reaching equipment, you can skip this section."));

            Border not = TextCard("What IPbind does not do", new string[] {
                "IPbind never uploads your address list or adapter choices. Its only internet traffic is the update check, which asks for the latest version number. It doesn't install a background service."
            }, null);
            not.Margin = new Thickness(0);
            body.Children.Add(not);
            return body;
        }

        static Border TextCard(string heading, string[] paragraphs, string italicLead)
        {
            Border card = MakeCard();
            card.Margin = new Thickness(0, 0, 0, 12);
            StackPanel panel = new StackPanel();
            panel.Children.Add(MakeHeading(heading));
            if (!string.IsNullOrEmpty(italicLead))
            {
                TextBlock it = MakeParagraph(italicLead);
                it.FontStyle = FontStyles.Italic;
                panel.Children.Add(it);
            }
            foreach (string para in paragraphs)
                panel.Children.Add(MakeParagraph(para));
            card.Child = panel;
            return card;
        }

        UIElement BuildCidrContent()
        {
            StackPanel body = new StackPanel { Margin = new Thickness(20, 16, 20, 20) };

            // Plain-English explanation
            Border introCard = MakeCard();
            StackPanel intro = new StackPanel();
            intro.Children.Add(MakeHeading("What CIDR notation means"));
            intro.Children.Add(MakeParagraph(
                "CIDR (Classless Inter-Domain Routing) writes an IPv4 address followed by a slash and a prefix length from /0 to /32, such as 192.168.1.98/24."));
            intro.Children.Add(MakeParagraph(
                "The number after the slash tells Windows how many leading bits of the 32-bit address identify the network. " +
                "The remaining bits identify individual devices on that subnet. For /24, the first 24 bits (three octets, mask 255.255.255.0) are fixed, giving 256 addresses from 192.168.1.0 through 192.168.1.255."));
            introCard.Child = intro;
            body.Children.Add(introCard);

            Border gwCard = MakeCard();
            gwCard.Margin = new Thickness(0, 12, 0, 0);
            StackPanel gwIntro = new StackPanel();
            gwIntro.Children.Add(MakeHeading("Gateway and DNS support"));
            gwIntro.Children.Add(MakeParagraph(
                "By default IPbind doesn't add a gateway, so the added addresses only reach equipment in their own ranges, and the laptop's regular internet connection, like Wi-Fi, keeps working as usual. With Gateway support on, the gateway is added with a high route metric of 9999 and \"Attach to address\" chooses which bound address it is attached to."));
            gwIntro.Children.Add(MakeParagraph(
                "DNS is adapter-wide: DNS servers entered in Settings apply to the whole selected adapter, including in Keep DHCP mode, and replace the DNS servers DHCP provided until Return to DHCP. \"Attach to address\" applies only to the gateway."));
            gwCard.Child = gwIntro;
            body.Children.Add(gwCard);

            // Full-width Private & Localhost Ranges card (ample breathing room, zero clipping)
            Border privCard = MakeCard();
            privCard.Margin = new Thickness(0, 12, 0, 12);
            StackPanel privPanel = new StackPanel();
            privPanel.Children.Add(MakeHeading("Private & Localhost Ranges"));
            List<string[]> privRows = new List<string[]>();
            foreach (PrivateRangeRow r in vm.PrivateRanges)
                privRows.Add(new string[] { r.Cidr, r.Range, r.Label });
            privPanel.Children.Add(BuildMonoTable(
                new string[] { "CIDR", "Address Range", "Type" },
                privRows,
                new double[] { 130, 270, 200 }));
            privCard.Child = privPanel;
            body.Children.Add(privCard);

            // Full-width Last-Octet Binary (/24 - /32) card
            Border binCard = MakeCard();
            binCard.Margin = new Thickness(0, 0, 0, 12);
            StackPanel binPanel = new StackPanel();
            binPanel.Children.Add(MakeHeading("Last-Octet Binary Reference (/24 to /32)"));
            List<string[]> binRows = new List<string[]>();
            foreach (LastOctetBinaryRow r in vm.LastOctetBinaryRows)
                binRows.Add(new string[]
                {
                    r.PrefixText,
                    r.DecimalMask.ToString(CultureInfo.InvariantCulture),
                    r.BinaryMask,
                    r.Addresses.ToString("N0", CultureInfo.InvariantCulture),
                    r.Wildcard.ToString(CultureInfo.InvariantCulture)
                });
            binPanel.Children.Add(BuildMonoTable(
                new string[] { "Prefix", "Last Octet", "Binary (8 bits)", "Addresses", "Wildcard" },
                binRows,
                new double[] { 80, 100, 150, 120, 100 }));
            binCard.Child = binPanel;
            body.Children.Add(binCard);

            // Full /0 to /32 computed subnet chart
            Border chartCard = MakeCard();
            StackPanel chartPanel = new StackPanel();
            chartPanel.Children.Add(MakeHeading("IPv4 Subnet Mask Chart (/0 to /32)"));
            List<string[]> allRows = new List<string[]>();
            foreach (CidrRow r in vm.CidrRows)
                allRows.Add(new string[] { r.PrefixText, r.SubnetMask, r.AddressCountText, r.WildcardMask });
            chartPanel.Children.Add(BuildMonoTable(
                new string[] { "Prefix", "Subnet Mask", "Number of Addresses", "Wildcard" },
                allRows,
                new double[] { 80, 175, 185, 175 }));
            chartCard.Child = chartPanel;
            body.Children.Add(chartCard);

            return body;
        }

        static UIElement BuildMonoTable(string[] headers, IList<string[]> rows, double[] widths)
        {
            StackPanel table = new StackPanel();
            FontFamily mono = new FontFamily("Consolas");

            // Header row
            Border headBd = new Border
            {
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(4, 5, 4, 5),
                SnapsToDevicePixels = true
            };
            headBd.SetResourceReference(Border.BackgroundProperty, "RaisedBrush");
            headBd.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
            Grid hGrid = MakeTableGrid(widths);
            for (int c = 0; c < headers.Length; c++)
            {
                TextBlock tb = new TextBlock
                {
                    Text = headers[c],
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold
                };
                tb.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                Grid.SetColumn(tb, c);
                hGrid.Children.Add(tb);
            }
            headBd.Child = hGrid;
            table.Children.Add(headBd);

            // Data rows
            for (int r = 0; r < rows.Count; r++)
            {
                Border rowBd = new Border
                {
                    BorderThickness = new Thickness(0, 0, 0, 1),
                    Padding = new Thickness(4, 3.5, 4, 3.5),
                    SnapsToDevicePixels = true
                };
                rowBd.SetResourceReference(Border.BorderBrushProperty, "BorderSubtleBrush");
                Grid rGrid = MakeTableGrid(widths);
                for (int c = 0; c < widths.Length && c < rows[r].Length; c++)
                {
                    TextBlock tb = new TextBlock
                    {
                        Text = rows[r][c],
                        FontFamily = mono,
                        FontSize = 12
                    };
                    tb.SetResourceReference(TextBlock.ForegroundProperty, c == 0 ? "AccentTextBrush" : "TextBrush");
                    Grid.SetColumn(tb, c);
                    rGrid.Children.Add(tb);
                }
                rowBd.Child = rGrid;
                table.Children.Add(rowBd);
            }
            return table;
        }

        static Grid MakeTableGrid(double[] widths)
        {
            Grid g = new Grid();
            for (int i = 0; i < widths.Length; i++)
            {
                g.ColumnDefinitions.Add(new ColumnDefinition
                {
                    Width = i == widths.Length - 1
                        ? new GridLength(1, GridUnitType.Star)
                        : new GridLength(widths[i])
                });
            }
            return g;
        }

        static Border MakeCard()
        {
            Border b = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(14),
                SnapsToDevicePixels = true
            };
            b.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
            b.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
            return b;
        }

        static TextBlock MakeHeading(string text)
        {
            TextBlock tb = new TextBlock
            {
                Text = text,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 8)
            };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            return tb;
        }

        static TextBlock MakeParagraph(string text)
        {
            TextBlock tb = new TextBlock
            {
                Text = text,
                FontSize = 13,
                LineHeight = 19,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 6)
            };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            return tb;
        }

        static UIElement MakeExportLabel()
        {
            StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            UIElement icon = VectorIcons.Create(VectorIcons.Kind.Download, 14, Brushes.White);
            ((FrameworkElement)icon).Margin = new Thickness(0, 0, 6, 0);
            sp.Children.Add(icon);
            sp.Children.Add(new TextBlock { Text = "Export PDF", VerticalAlignment = VerticalAlignment.Center });
            return sp;
        }
    }

    public sealed class HelpWindow : Window
    {
        public HelpWindow(HelpViewModel viewModel, AppTheme theme)
        {
            Title = "Help - " + BuildInfo.AppName;
            Width = 980;
            Height = 680;
            MinWidth = 820;
            MinHeight = 520;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;

            ThemeManager.ApplyTheme(Resources, theme);
            ThemeManager.AttachWindow(this, theme);
            ThemeManager.ApplyEmbeddedIcon(this);
            SetResourceReference(BackgroundProperty, "BgBrush");

            HelpView view = new HelpView(viewModel);
            view.CloseRequested += delegate { Close(); };
            Content = view;
            SourceInitialized += delegate { ThemeManager.ApplyTitleBarTheme(this, ThemeManager.GetWindowTheme(this)); };
        }
    }
}
