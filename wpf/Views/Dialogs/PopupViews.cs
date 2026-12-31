using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using IPbind.Wpf.Infrastructure;

namespace IPbind.Wpf.Views.Dialogs
{
    /// <summary>
    /// Ported DHCP Reminder startup popup: Return to DHCP before joining a live network.
    /// Continue stays disabled until the user ticks "I understand".
    /// </summary>
    public sealed class DhcpReminderView : UserControl
    {
        CheckBox chkUnderstand;
        CheckBox chkDontShow;
        Button btnContinue;

        public event Action<bool> Completed;

        public bool DontShowAgain { get { return chkDontShow != null && chkDontShow.IsChecked == true; } }

        public DhcpReminderView()
        {
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 13;
            SetResourceReference(BackgroundProperty, "DialogBodyBrush");
            SetResourceReference(ForegroundProperty, "TextBrush");

            Content = BuildRoot();
        }

        UIElement BuildRoot()
        {
            // Prod 2.3.166 DhcpReminderForm proportions (design px at 96 DPI).
            DockPanel root = new DockPanel { LastChildFill = true };

            Border footer = new Border
            {
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(32, 18, 32, 22),
                SnapsToDevicePixels = true
            };
            footer.SetResourceReference(Border.BackgroundProperty, "DialogFooterBrush");
            footer.SetResourceReference(Border.BorderBrushProperty, "BorderSubtleBrush");
            AutomationProperties.SetAutomationId(footer, AutomationIds.DhcpReminderFooter);

            StackPanel fStack = new StackPanel();
            chkUnderstand = new CheckBox
            {
                Content = "I\u2019ll click Return to DHCP before I plug into a live network",
                IsChecked = false,
                FontSize = 14,
                Margin = new Thickness(0, 0, 0, 8)
            };
            chkUnderstand.SetResourceReference(StyleProperty, "ThemedCheckBoxStyle");
            AutomationProperties.SetAutomationId(chkUnderstand, AutomationIds.DhcpReminderUnderstandCheck);

            chkDontShow = new CheckBox
            {
                Content = "Don\u2019t show this again",
                IsChecked = false,
                FontSize = 14,
                Margin = new Thickness(0, 0, 0, 16)
            };
            chkDontShow.SetResourceReference(StyleProperty, "ThemedCheckBoxStyle");
            chkDontShow.SetResourceReference(ForegroundProperty, "DialogMutedBrush");
            AutomationProperties.SetAutomationId(chkDontShow, AutomationIds.DhcpReminderDontShowCheck);

            StackPanel btns = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };

            btnContinue = new Button
            {
                Content = "Continue",
                IsEnabled = false,
                Margin = new Thickness(0, 0, 10, 0)
            };
            btnContinue.SetResourceReference(StyleProperty, "LargeDialogSecondaryButtonStyle");
            btnContinue.Click += delegate { if (Completed != null) Completed(true); };
            AutomationProperties.SetAutomationId(btnContinue, AutomationIds.DhcpReminderContinueButton);

            Button btnExit = new Button { Content = "Exit IPbind" };
            btnExit.SetResourceReference(StyleProperty, "LargeDialogSecondaryButtonStyle");
            btnExit.Click += delegate { if (Completed != null) Completed(false); };
            AutomationProperties.SetAutomationId(btnExit, AutomationIds.DhcpReminderExitButton);

            chkUnderstand.Checked += delegate { btnContinue.IsEnabled = true; };
            chkUnderstand.Unchecked += delegate { btnContinue.IsEnabled = false; };

            btns.Children.Add(btnContinue);
            btns.Children.Add(btnExit);
            fStack.Children.Add(chkUnderstand);
            fStack.Children.Add(chkDontShow);
            fStack.Children.Add(btns);
            footer.Child = fStack;
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);

            StackPanel body = new StackPanel { Margin = new Thickness(32, 28, 32, 20) };

            Grid header = new Grid { Margin = new Thickness(0, 0, 0, 20) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            UIElement warnIcon = VectorIcons.CreateFilledWarning(36);
            AutomationProperties.SetAutomationId((DependencyObject)warnIcon, AutomationIds.DhcpReminderWarningIcon);
            ((FrameworkElement)warnIcon).Margin = new Thickness(0, 0, 14, 0);
            ((FrameworkElement)warnIcon).VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(warnIcon, 0);
            header.Children.Add(warnIcon);

            StackPanel headText = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            TextBlock eyebrow = new TextBlock
            {
                Text = "BEFORE YOU START",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold
            };
            eyebrow.SetResourceReference(TextBlock.ForegroundProperty, "WarningLabelBrush");
            TextBlock title = new TextBlock
            {
                Text = "Return to DHCP before joining a live network",
                FontSize = 22,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 0)
            };
            title.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            AutomationProperties.SetAutomationId(title, AutomationIds.DhcpReminderTitle);
            headText.Children.Add(eyebrow);
            headText.Children.Add(title);
            Grid.SetColumn(headText, 1);
            header.Children.Add(headText);
            body.Children.Add(header);

            TextBlock intro = new TextBlock
            {
                FontSize = 15,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 20)
            };
            intro.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            intro.Inlines.Add(new Run("The addresses you bind using this app stay on your selected interface until you click the "));
            intro.Inlines.Add(new Run("Return to DHCP") { FontWeight = FontWeights.SemiBold });
            intro.Inlines.Add(new Run(" button."));
            body.Children.Add(intro);

            Border card = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(18, 16, 18, 16),
                Margin = new Thickness(0, 0, 0, 20),
                SnapsToDevicePixels = true
            };
            card.SetResourceReference(Border.BackgroundProperty, "DialogPanelBrush");
            card.SetResourceReference(Border.BorderBrushProperty, "DialogPanelBorderBrush");

            Grid cardGrid = new Grid();
            cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
            cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Border replica = new Border
            {
                Width = 176,
                Height = 60,
                CornerRadius = new CornerRadius(0),
                BorderThickness = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetAutomationId(replica, "DhcpReminder.ButtonReplica");
            replica.SetResourceReference(Border.BackgroundProperty, "ReturnBgBrush");
            replica.Child = new TextBlock
            {
                Text = "Return to DHCP",
                Foreground = Brushes.White,
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(replica, 0);
            cardGrid.Children.Add(replica);

            StackPanel cardCopy = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -6, 0, 0) };
            TextBlock cardHead = new TextBlock
            {
                Text = "Look for this button in the main window",
                FontSize = 15,
                FontWeight = FontWeights.SemiBold
            };
            cardHead.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            TextBlock cardDesc = new TextBlock
            {
                Text = "Clicking it removes the addresses you bound and returns your selected interface to DHCP, ready for a live network.",
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 1, 0, 0)
            };
            cardDesc.SetResourceReference(TextBlock.ForegroundProperty, "DialogMutedBrush");
            AutomationProperties.SetAutomationId(cardHead, "DhcpReminder.ReplicaHeading");
            AutomationProperties.SetAutomationId(cardDesc, "DhcpReminder.ReplicaDescription");
            cardCopy.Children.Add(cardHead);
            cardCopy.Children.Add(cardDesc);
            Grid.SetColumn(cardCopy, 2);
            cardGrid.Children.Add(cardCopy);
            card.Child = cardGrid;
            body.Children.Add(card);

            TextBlock lead = new TextBlock
            {
                Text = "If you skip it and plug into a live network (office, home, or public):",
                FontSize = 14,
                Margin = new Thickness(0, 0, 0, 14)
            };
            lead.SetResourceReference(TextBlock.ForegroundProperty, "DialogMutedBrush");
            body.Children.Add(lead);

            body.Children.Add(MakeBullet(VectorIcons.Kind.NoInternet, "Your laptop may not have internet", "No web, email, or network drives until the addresses are removed."));
            body.Children.Add(MakeBullet(VectorIcons.Kind.Devices, "You could knock an existing device offline", "One of your addresses may already belong to something on that network."));
            body.Children.Add(MakeBullet(VectorIcons.Kind.Shield, "You could set off security alerts", "Network admins may block your laptop until it\u2019s sorted out."));

            root.Children.Add(body);
            return root;
        }

        static UIElement MakeBullet(VectorIcons.Kind kind, string head, string desc)
        {
            Grid g = new Grid { Margin = new Thickness(0, 0, 0, 14) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            FrameworkElement ic = (FrameworkElement)VectorIcons.CreateReminderRowIcon(kind, 22);
            ic.VerticalAlignment = VerticalAlignment.Top;
            ic.HorizontalAlignment = HorizontalAlignment.Left;
            Grid.SetColumn(ic, 0);
            g.Children.Add(ic);

            StackPanel sp = new StackPanel();
            TextBlock h = new TextBlock { Text = head, FontWeight = FontWeights.SemiBold, FontSize = 15 };
            h.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            TextBlock d = new TextBlock { Text = desc, FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0) };
            d.SetResourceReference(TextBlock.ForegroundProperty, "DialogMutedBrush");
            sp.Children.Add(h);
            sp.Children.Add(d);
            Grid.SetColumn(sp, 1);
            g.Children.Add(sp);
            // Andy (Dec 31 2026): center the icon on the whole two-line group (bold title + gray description).
            IconTitleAlignment.AttachToGroup(g, ic, sp);
            return g;
        }
    }

    public sealed class DhcpReminderWindow : Window
    {
        readonly DhcpReminderView view;

        public bool DontShowAgain { get { return view.DontShowAgain; } }

        public const double DefaultWidth = 640;

        public DhcpReminderWindow(AppTheme theme)
        {
            Title = BuildInfo.AppName + " - Before you start";
            Width = 640;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.NoResize;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;

            ThemeManager.ApplyTheme(Resources, theme);
            ThemeManager.AttachWindow(this, theme);
            ThemeManager.ApplyEmbeddedIcon(this);
            SetResourceReference(BackgroundProperty, "DialogBodyBrush");

            view = new DhcpReminderView();
            view.Completed += delegate(bool ok) { DialogResult = ok; Close(); };
            Content = view;
            SourceInitialized += delegate { ThemeManager.ApplyTitleBarTheme(this, ThemeManager.GetWindowTheme(this)); };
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
        }
        double keptDipW;
        double keptDipH;
        bool dpiAdjusting;
    }

    /// <summary>
    /// Ported Notice dialog used for both Adapter Missing (with optional "Don't remind me again")
    /// and Update Failed (without the checkbox).
    /// </summary>
    public sealed class NoticeDialogView : UserControl
    {
        CheckBox chkDontRemind;

        public event Action OkClicked;
        public bool DontRemindAgain { get { return chkDontRemind != null && chkDontRemind.IsChecked == true; } }

        public NoticeDialogView(string heading, string message, bool showDontRemind)
        {
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 13;
            SetResourceReference(BackgroundProperty, "DialogBodyBrush");
            SetResourceReference(ForegroundProperty, "TextBrush");

            DockPanel root = new DockPanel { LastChildFill = true };

            // Prod AdapterMissingForm: checkbox on its own row, then OK 150x40 below.
            Border footer = new Border
            {
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(32, 18, 32, 22),
                SnapsToDevicePixels = true
            };
            footer.SetResourceReference(Border.BackgroundProperty, "DialogFooterBrush");
            footer.SetResourceReference(Border.BorderBrushProperty, "BorderSubtleBrush");
            AutomationProperties.SetAutomationId(footer, AutomationIds.NoticeFooter);

            StackPanel fRow = new StackPanel();
            if (showDontRemind)
            {
                chkDontRemind = new CheckBox
                {
                    Content = "Don\u2019t remind me again",
                    FontSize = 15,
                    MinHeight = 26,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(0, 0, 0, 16)
                };
                chkDontRemind.SetResourceReference(StyleProperty, "ThemedCheckBoxStyle");
                AutomationProperties.SetAutomationId(chkDontRemind, AutomationIds.NoticeDontRemindCheck);
                fRow.Children.Add(chkDontRemind);
            }

            Button okBtn = new Button
            {
                Content = "OK",
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                IsDefault = true,
                IsCancel = true
            };
            okBtn.SetResourceReference(StyleProperty, "LargeDialogSecondaryButtonStyle");
            okBtn.Click += delegate { if (OkClicked != null) OkClicked(); };
            AutomationProperties.SetAutomationId(okBtn, AutomationIds.NoticeOkButton);
            fRow.Children.Add(okBtn);

            footer.Child = fRow;
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);

            StackPanel body = new StackPanel { Margin = new Thickness(32, 28, 32, 28) };
            TextBlock h = new TextBlock
            {
                Text = heading ?? "",
                FontSize = 22,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 14),
                TextWrapping = TextWrapping.Wrap
            };
            h.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            AutomationProperties.SetAutomationId(h, AutomationIds.NoticeTitle);

            TextBlock m = new TextBlock
            {
                Text = message ?? "",
                FontSize = 15,
                TextWrapping = TextWrapping.Wrap
            };
            m.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            AutomationProperties.SetAutomationId(m, AutomationIds.NoticeMessage);

            body.Children.Add(h);
            body.Children.Add(m);
            root.Children.Add(body);
            Content = root;
        }
    }

    public sealed class NoticeDialogWindow : Window
    {
        readonly NoticeDialogView view;
        public bool DontRemindAgain { get { return view.DontRemindAgain; } }

        public const double DefaultWidth = 520;

        public NoticeDialogWindow(string heading, string message, bool showDontRemind, AppTheme theme)
        {
            Title = BuildInfo.AppName + " - " + (heading ?? "Notice");
            Width = 520;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = ResizeMode.NoResize;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;

            ThemeManager.ApplyTheme(Resources, theme);
            ThemeManager.AttachWindow(this, theme);
            ThemeManager.ApplyEmbeddedIcon(this);
            SetResourceReference(BackgroundProperty, "DialogBodyBrush");

            view = new NoticeDialogView(heading, message, showDontRemind);
            view.OkClicked += delegate { DialogResult = true; Close(); };
            Content = view;
            SourceInitialized += delegate { ThemeManager.ApplyTitleBarTheme(this, ThemeManager.GetWindowTheme(this)); };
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
        }
        double keptDipW;
        double keptDipH;
        bool dpiAdjusting;
    }

    /// <summary>
    /// Ported Privacy Consent popup shown before enabling automatic launch update checks.
    /// </summary>
    public sealed class PrivacyConsentView : UserControl
    {
        public event Action<bool> Completed;

        public PrivacyConsentView(string privacyDocument)
        {
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 13;
            SetResourceReference(BackgroundProperty, "DialogBodyBrush");
            SetResourceReference(ForegroundProperty, "TextBrush");

            DockPanel root = new DockPanel { LastChildFill = true };

            Border footer = new Border
            {
                Height = 52,
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(16, 0, 16, 0),
                SnapsToDevicePixels = true
            };
            footer.SetResourceReference(Border.BackgroundProperty, "DialogFooterBrush");
            footer.SetResourceReference(Border.BorderBrushProperty, "BorderSubtleBrush");

            StackPanel btns = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            Button agreeBtn = new Button { Content = "I Agree", Width = 100, Margin = new Thickness(0, 0, 6, 0) };
            agreeBtn.SetResourceReference(StyleProperty, "DialogSecondaryButtonStyle");
            agreeBtn.Click += delegate { if (Completed != null) Completed(true); };
            AutomationProperties.SetAutomationId(agreeBtn, AutomationIds.PrivacyAgreeButton);

            Button cancelBtn = new Button { Content = "Cancel", Width = 98, Padding = new Thickness(0) };
            cancelBtn.SetResourceReference(StyleProperty, "DialogSecondaryButtonStyle");
            cancelBtn.Click += delegate { if (Completed != null) Completed(false); };
            AutomationProperties.SetAutomationId(cancelBtn, AutomationIds.PrivacyCancelButton);

            btns.Children.Add(agreeBtn);
            btns.Children.Add(cancelBtn);
            footer.Child = btns;
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);

            DockPanel body = new DockPanel { Margin = new Thickness(18, 16, 18, 14), LastChildFill = true };
            TextBlock intro = new TextBlock
            {
                Text = "Please read how " + BuildInfo.AppName + " uses the network before turning on update checks at launch.",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10)
            };
            intro.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            AutomationProperties.SetAutomationId(intro, AutomationIds.PrivacyIntro);
            DockPanel.SetDock(intro, Dock.Top);
            body.Children.Add(intro);

            TextBox docBox = new TextBox
            {
                Text = privacyDocument ?? "",
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 12.5,
                Padding = new Thickness(10, 8, 10, 8)
            };
            docBox.SetResourceReference(StyleProperty, "IpListTextBoxStyle");
            docBox.FontFamily = new FontFamily("Segoe UI");
            docBox.FontSize = 12.5;
            AutomationProperties.SetAutomationId(docBox, AutomationIds.PrivacyTextBox);
            body.Children.Add(docBox);

            root.Children.Add(body);
            Content = root;
        }
    }

    public sealed class PrivacyConsentWindow : Window
    {
        public PrivacyConsentWindow(string privacyDocument, AppTheme theme)
        {
            Title = BuildInfo.AppName + " privacy";
            Width = 540;
            Height = 420;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = ResizeMode.NoResize;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;

            ThemeManager.ApplyTheme(Resources, theme);
            ThemeManager.AttachWindow(this, theme);
            ThemeManager.ApplyEmbeddedIcon(this);
            SetResourceReference(BackgroundProperty, "DialogBodyBrush");

            PrivacyConsentView view = new PrivacyConsentView(privacyDocument);
            view.Completed += delegate(bool ok) { DialogResult = ok; Close(); };
            Content = view;
            SourceInitialized += delegate { ThemeManager.ApplyTitleBarTheme(this, ThemeManager.GetWindowTheme(this)); };
        }
    }
    // Centers the visible ink of a dialog icon on the first line of its title.
    // Shared by both themes; only colors differ between themes.
    internal static class IconTitleAlignment
    {
        public static void Attach(FrameworkElement row, FrameworkElement icon, TextBlock title)
        {
            TranslateTransform shift = new TranslateTransform();
            icon.RenderTransform = shift;
            row.LayoutUpdated += delegate
            {
                if (!row.IsAncestorOf(icon) || !row.IsAncestorOf(title) || title.ActualHeight <= 0 || icon.ActualWidth <= 0) return;
                Rect ink = InkBounds(icon, row);
                if (ink.IsEmpty) return;
                Point t = title.TransformToAncestor(row).Transform(new Point(0, 0));
                double lineHeight = title.ActualHeight;
                // A wrapped title occupies several lines; align with its first line.
                if (title.TextWrapping != TextWrapping.NoWrap)
                {
                    TextBlock first = title;
                    Rect firstChar = first.ContentStart.GetCharacterRect(LogicalDirection.Forward);
                    if (!firstChar.IsEmpty && firstChar.Height > 0 && firstChar.Height < lineHeight)
                        lineHeight = firstChar.Height;
                }
                double target = t.Y + lineHeight / 2.0;
                double delta = target - (ink.Top + ink.Height / 2.0);
                if (Math.Abs(delta) > 0.001) shift.Y += delta;
            };
        }

        // Centers the visible ink of an icon on the vertical middle of a whole text block.
        public static void AttachToGroup(FrameworkElement row, FrameworkElement icon, FrameworkElement group)
        {
            TranslateTransform shift = new TranslateTransform();
            icon.RenderTransform = shift;
            row.LayoutUpdated += delegate
            {
                if (!row.IsAncestorOf(icon) || !row.IsAncestorOf(group) || group.ActualHeight <= 0 || icon.ActualWidth <= 0) return;
                Rect ink = InkBounds(icon, row);
                if (ink.IsEmpty) return;
                Point t = group.TransformToAncestor(row).Transform(new Point(0, 0));
                // The stack panel box sits about 2.3 DIP above the midpoint of the rendered title+description ink.
                double target = t.Y + group.ActualHeight / 2.0 + 2.3;
                double delta = target - (ink.Top + ink.Height / 2.0);
                if (Math.Abs(delta) > 0.001) shift.Y += delta;
            };
        }

        public static Rect InkBounds(DependencyObject node, Visual root)
        {
            Rect result = Rect.Empty;
            System.Windows.Shapes.Shape shape = node as System.Windows.Shapes.Shape;
            if (shape != null && shape.RenderedGeometry != null)
            {
                Pen pen = null;
                if (shape.Stroke != null && shape.StrokeThickness > 0)
                {
                    pen = new Pen(Brushes.Black, shape.StrokeThickness);
                    pen.StartLineCap = shape.StrokeStartLineCap;
                    pen.EndLineCap = shape.StrokeEndLineCap;
                    pen.LineJoin = shape.StrokeLineJoin;
                    pen.MiterLimit = shape.StrokeMiterLimit;
                    pen.DashStyle = shape.StrokeDashArray.Count > 0 ? new DashStyle(shape.StrokeDashArray, shape.StrokeDashOffset) : DashStyles.Solid;
                }
                Rect r = shape.RenderedGeometry.GetRenderBounds(pen);
                if (!r.IsEmpty) result.Union(shape.TransformToAncestor(root).TransformBounds(r));
            }
            int n = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < n; i++)
            {
                Rect child = InkBounds(VisualTreeHelper.GetChild(node, i), root);
                if (!child.IsEmpty) result.Union(child);
            }
            return result;
        }
    }
}
