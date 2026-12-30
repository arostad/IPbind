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
                    SnapsToDevicePixels = true
                };
                item.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
                TextBlock lbl = new TextBlock
                {
                    Text = string.IsNullOrEmpty(t.NavTitle) ? t.Title : t.NavTitle,
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Brushes.White,
                    TextWrapping = TextWrapping.Wrap
                };
                item.Child = lbl;
                topicButtons.Children.Add(item);
            }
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
            TextBlock topicTitle = new TextBlock
            {
                Text = vm.SelectedTopic != null ? vm.SelectedTopic.Title : "Help",
                FontSize = 17,
                FontWeight = FontWeights.SemiBold
            };
            topicTitle.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            AutomationProperties.SetAutomationId(topicTitle, AutomationIds.HelpTopicTitle);

            TextBlock topicSub = new TextBlock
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
            ScrollViewer scroller = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            AutomationProperties.SetAutomationId(scroller, AutomationIds.HelpContentScroll);
            scroller.Content = BuildCidrContent();
            contentDock.Children.Add(scroller);

            Grid.SetColumn(contentDock, 1);
            split.Children.Add(contentDock);

            root.Children.Add(split);
            return root;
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
                "By default IPbind adds no default route, so the laptop's internet traffic never goes toward the equipment network. With Gateway support on, the gateway is added with a high route metric of 9999 and \"Attach to address\" chooses which bound address it is attached to."));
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
            ThemeManager.ApplyEmbeddedIcon(this);
            SetResourceReference(BackgroundProperty, "BgBrush");

            HelpView view = new HelpView(viewModel);
            view.CloseRequested += delegate { Close(); };
            Content = view;
            SourceInitialized += delegate { ThemeManager.ApplyTitleBarTheme(this, theme); };
        }
    }
}
