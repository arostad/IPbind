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
            TextBlock a = new TextBlock { Text = HelpContent.WhatBlocks()[5].Text, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 22, 0) };
            a.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            row.Children.Add(a);
            row.Children.Add(LegendSwatch(false));
            TextBlock b = new TextBlock { Text = HelpContent.WhatBlocks()[6].Text, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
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
            IList<HelpBlock> blocks = HelpContent.WhatBlocks();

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
                Text = blocks[0].Text,
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8)
            };
            head.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            call.Children.Add(head);
            call.Children.Add(MakeParagraph(blocks[1].Text));
            call.Children.Add(MakeParagraph(blocks[2].Text));
            callout.Child = call;
            body.Children.Add(callout);

            Border fig = MakeCard();
            fig.Margin = new Thickness(0, 0, 0, 12);
            StackPanel figStack = new StackPanel();
            figStack.Children.Add(new HelpNetworkDiagram());
            TextBlock caption = new TextBlock
            {
                Text = blocks[4].Text,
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

            int i = 7;
            while (i < blocks.Count)
            {
                if (blocks[i].Kind != HelpBlockKind.SectionHeading)
                    throw new InvalidOperationException("Help content expected a section heading.");
                string heading = blocks[i].Text;
                i++;
                string italic = null;
                if (i < blocks.Count && blocks[i].Kind == HelpBlockKind.Italic)
                {
                    italic = blocks[i].Text;
                    i++;
                }
                List<string> paras = new List<string>();
                while (i < blocks.Count && blocks[i].Kind == HelpBlockKind.Paragraph)
                {
                    paras.Add(blocks[i].Text);
                    i++;
                }
                Border card = TextCard(heading, paras.ToArray(), italic);
                if (i >= blocks.Count) card.Margin = new Thickness(0);
                body.Children.Add(card);
            }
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
            intro.Children.Add(MakeHeading(HelpContent.CidrHeadingMeaning));
            intro.Children.Add(MakeParagraph(
                HelpContent.CidrPara1));
            intro.Children.Add(MakeParagraph(
                HelpContent.CidrPara2));
            introCard.Child = intro;
            body.Children.Add(introCard);

            Border gwCard = MakeCard();
            gwCard.Margin = new Thickness(0, 12, 0, 0);
            StackPanel gwIntro = new StackPanel();
            gwIntro.Children.Add(MakeHeading(HelpContent.CidrHeadingGateway));
            gwIntro.Children.Add(MakeParagraph(
                HelpContent.CidrGateway1));
            gwIntro.Children.Add(MakeParagraph(
                HelpContent.CidrGateway2));
            gwCard.Child = gwIntro;
            body.Children.Add(gwCard);

            // Full-width Private & Localhost Ranges card (ample breathing room, zero clipping)
            Border privCard = MakeCard();
            privCard.Margin = new Thickness(0, 12, 0, 12);
            StackPanel privPanel = new StackPanel();
            privPanel.Children.Add(MakeHeading(HelpContent.CidrHeadingPrivate));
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
            binPanel.Children.Add(MakeHeading(HelpContent.CidrHeadingBinary));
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
            chartPanel.Children.Add(MakeHeading(HelpContent.CidrHeadingChart));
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
