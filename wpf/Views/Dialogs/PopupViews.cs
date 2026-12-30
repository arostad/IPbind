using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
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
            SetResourceReference(BackgroundProperty, "BgBrush");
            SetResourceReference(ForegroundProperty, "TextBrush");

            Content = BuildRoot();
        }

        UIElement BuildRoot()
        {
            DockPanel root = new DockPanel { LastChildFill = true };

            // Footer with checkboxes + Continue / Exit IPbind
            Border footer = new Border
            {
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(20, 14, 20, 14),
                SnapsToDevicePixels = true
            };
            footer.SetResourceReference(Border.BackgroundProperty, "ChromeBrush");
            footer.SetResourceReference(Border.BorderBrushProperty, "BorderSubtleBrush");

            StackPanel fStack = new StackPanel();
            chkUnderstand = new CheckBox
            {
                Content = "I understand I must click Return to DHCP before plugging into a live network",
                Margin = new Thickness(0, 0, 0, 8)
            };
            chkUnderstand.SetResourceReference(StyleProperty, "ThemedCheckBoxStyle");
            AutomationProperties.SetAutomationId(chkUnderstand, AutomationIds.DhcpReminderUnderstandCheck);

            chkDontShow = new CheckBox
            {
                Content = "Don't show this reminder again",
                Margin = new Thickness(0, 0, 0, 12)
            };
            chkDontShow.SetResourceReference(StyleProperty, "ThemedCheckBoxStyle");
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
                Margin = new Thickness(0, 0, 8, 0)
            };
            btnContinue.SetResourceReference(StyleProperty, "PrimaryButtonStyle");
            btnContinue.Click += delegate { if (Completed != null) Completed(true); };
            AutomationProperties.SetAutomationId(btnContinue, AutomationIds.DhcpReminderContinueButton);

            Button btnExit = new Button { Content = "Exit IPbind" };
            btnExit.SetResourceReference(StyleProperty, "SecondaryButtonStyle");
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

            // Body
            StackPanel body = new StackPanel { Margin = new Thickness(24, 20, 24, 16) };

            StackPanel header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
            UIElement warnIcon = VectorIcons.CreateDynamic(VectorIcons.Kind.AlertTriangle, 28, "AmberTextBrush");
            ((FrameworkElement)warnIcon).Margin = new Thickness(0, 2, 12, 0);

            StackPanel headText = new StackPanel();
            TextBlock eyebrow = new TextBlock
            {
                Text = "BEFORE YOU START",
                FontSize = 11,
                FontWeight = FontWeights.SemiBold
            };
            eyebrow.SetResourceReference(TextBlock.ForegroundProperty, "AmberTextBrush");

            TextBlock title = new TextBlock
            {
                Text = "Return to DHCP before joining a live network",
                FontSize = 18,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap
            };
            title.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            AutomationProperties.SetAutomationId(title, AutomationIds.DhcpReminderTitle);

            headText.Children.Add(eyebrow);
            headText.Children.Add(title);
            header.Children.Add(warnIcon);
            header.Children.Add(headText);
            body.Children.Add(header);

            // Replica card showing the Return to DHCP button
            Border card = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(14),
                Margin = new Thickness(0, 0, 0, 14),
                SnapsToDevicePixels = true
            };
            card.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
            card.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");

            Grid cardGrid = new Grid();
            cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Border replica = new Border
            {
                Height = 40,
                Padding = new Thickness(14, 0, 14, 0),
                CornerRadius = new CornerRadius(5),
                VerticalAlignment = VerticalAlignment.Center
            };
            replica.SetResourceReference(Border.BackgroundProperty, "ReturnBgBrush");
            StackPanel repContent = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            UIElement undoIcon = VectorIcons.Create(VectorIcons.Kind.Undo, 15, Brushes.White);
            ((FrameworkElement)undoIcon).Margin = new Thickness(0, 0, 8, 0);
            repContent.Children.Add(undoIcon);
            repContent.Children.Add(new TextBlock
            {
                Text = "Return to DHCP",
                Foreground = Brushes.White,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            });
            replica.Child = repContent;
            Grid.SetColumn(replica, 0);
            cardGrid.Children.Add(replica);

            StackPanel cardCopy = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            TextBlock cardHead = new TextBlock { Text = "Look for this button in the main window", FontWeight = FontWeights.SemiBold };
            cardHead.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            TextBlock cardDesc = new TextBlock
            {
                Text = "Clicking it removes the addresses you bound and returns your selected interface to DHCP, ready for a live network.",
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 3, 0, 0)
            };
            cardDesc.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            cardCopy.Children.Add(cardHead);
            cardCopy.Children.Add(cardDesc);
            Grid.SetColumn(cardCopy, 2);
            cardGrid.Children.Add(cardCopy);

            card.Child = cardGrid;
            body.Children.Add(card);

            TextBlock lead = new TextBlock
            {
                Text = "If you skip it and plug into a live network (office, home, or public):",
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 8)
            };
            lead.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            body.Children.Add(lead);

            body.Children.Add(MakeBullet(VectorIcons.Kind.NoInternet, "No internet or corporate access", "Static addresses stay bound until you return the adapter to DHCP."));
            body.Children.Add(MakeBullet(VectorIcons.Kind.Devices, "Possible IP address conflicts", "A bound address may collide with another device on the live network."));
            body.Children.Add(MakeBullet(VectorIcons.Kind.Shield, "Quick recovery", "Open IPbind any time and click Return to DHCP to restore normal networking."));

            root.Children.Add(body);
            return root;
        }

        static UIElement MakeBullet(VectorIcons.Kind kind, string head, string desc)
        {
            Grid g = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            UIElement ic = VectorIcons.CreateDynamic(kind, 16, "MutedTextBrush");
            ((FrameworkElement)ic).VerticalAlignment = VerticalAlignment.Top;
            ((FrameworkElement)ic).Margin = new Thickness(0, 2, 0, 0);
            Grid.SetColumn(ic, 0);
            g.Children.Add(ic);

            StackPanel sp = new StackPanel();
            TextBlock h = new TextBlock { Text = head, FontWeight = FontWeights.SemiBold, FontSize = 13 };
            h.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            TextBlock d = new TextBlock { Text = desc, FontSize = 12, TextWrapping = TextWrapping.Wrap };
            d.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            sp.Children.Add(h);
            sp.Children.Add(d);
            Grid.SetColumn(sp, 1);
            g.Children.Add(sp);
            return g;
        }
    }

    public sealed class DhcpReminderWindow : Window
    {
        readonly DhcpReminderView view;

        public bool DontShowAgain { get { return view.DontShowAgain; } }

        public DhcpReminderWindow(AppTheme theme)
        {
            Title = BuildInfo.AppName + " - Before you start";
            Width = 600;
            Height = 510;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.NoResize;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;

            ThemeManager.ApplyTheme(Resources, theme);
            ThemeManager.ApplyEmbeddedIcon(this);
            SetResourceReference(BackgroundProperty, "BgBrush");

            view = new DhcpReminderView();
            view.Completed += delegate(bool ok) { DialogResult = ok; Close(); };
            Content = view;
            SourceInitialized += delegate { ThemeManager.ApplyTitleBarTheme(this, theme); };
        }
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
            SetResourceReference(BackgroundProperty, "BgBrush");
            SetResourceReference(ForegroundProperty, "TextBrush");

            DockPanel root = new DockPanel { LastChildFill = true };

            Border footer = new Border
            {
                Height = 54,
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(16, 0, 16, 0),
                SnapsToDevicePixels = true
            };
            footer.SetResourceReference(Border.BackgroundProperty, "ChromeBrush");
            footer.SetResourceReference(Border.BorderBrushProperty, "BorderSubtleBrush");

            DockPanel fRow = new DockPanel();
            Button okBtn = new Button { Content = "OK", VerticalAlignment = VerticalAlignment.Center };
            okBtn.SetResourceReference(StyleProperty, "PrimaryButtonStyle");
            okBtn.Click += delegate { if (OkClicked != null) OkClicked(); };
            AutomationProperties.SetAutomationId(okBtn, AutomationIds.NoticeOkButton);
            DockPanel.SetDock(okBtn, Dock.Right);
            fRow.Children.Add(okBtn);

            if (showDontRemind)
            {
                chkDontRemind = new CheckBox { Content = "Don't remind me again", VerticalAlignment = VerticalAlignment.Center };
                chkDontRemind.SetResourceReference(StyleProperty, "ThemedCheckBoxStyle");
                AutomationProperties.SetAutomationId(chkDontRemind, AutomationIds.NoticeDontRemindCheck);
                fRow.Children.Add(chkDontRemind);
            }

            footer.Child = fRow;
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);

            StackPanel body = new StackPanel { Margin = new Thickness(22, 18, 22, 16) };
            TextBlock h = new TextBlock
            {
                Text = heading ?? "",
                FontSize = 17,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 10),
                TextWrapping = TextWrapping.Wrap
            };
            h.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            AutomationProperties.SetAutomationId(h, AutomationIds.NoticeTitle);

            TextBlock m = new TextBlock
            {
                Text = message ?? "",
                FontSize = 13,
                LineHeight = 20,
                TextWrapping = TextWrapping.Wrap
            };
            m.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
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

        public NoticeDialogWindow(string heading, string message, bool showDontRemind, AppTheme theme)
        {
            Title = BuildInfo.AppName + " - " + (heading ?? "Notice");
            Width = 480;
            Height = 250;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = ResizeMode.NoResize;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;

            ThemeManager.ApplyTheme(Resources, theme);
            ThemeManager.ApplyEmbeddedIcon(this);
            SetResourceReference(BackgroundProperty, "BgBrush");

            view = new NoticeDialogView(heading, message, showDontRemind);
            view.OkClicked += delegate { DialogResult = true; Close(); };
            Content = view;
            SourceInitialized += delegate { ThemeManager.ApplyTitleBarTheme(this, theme); };
        }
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
            SetResourceReference(BackgroundProperty, "BgBrush");
            SetResourceReference(ForegroundProperty, "TextBrush");

            DockPanel root = new DockPanel { LastChildFill = true };

            Border footer = new Border
            {
                Height = 52,
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(16, 0, 16, 0),
                SnapsToDevicePixels = true
            };
            footer.SetResourceReference(Border.BackgroundProperty, "ChromeBrush");
            footer.SetResourceReference(Border.BorderBrushProperty, "BorderSubtleBrush");

            StackPanel btns = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            Button agreeBtn = new Button { Content = "I Agree", Margin = new Thickness(0, 0, 8, 0) };
            agreeBtn.SetResourceReference(StyleProperty, "PrimaryButtonStyle");
            agreeBtn.Click += delegate { if (Completed != null) Completed(true); };
            AutomationProperties.SetAutomationId(agreeBtn, AutomationIds.PrivacyAgreeButton);

            Button cancelBtn = new Button { Content = "Cancel" };
            cancelBtn.SetResourceReference(StyleProperty, "SecondaryButtonStyle");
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
            ThemeManager.ApplyEmbeddedIcon(this);
            SetResourceReference(BackgroundProperty, "BgBrush");

            PrivacyConsentView view = new PrivacyConsentView(privacyDocument);
            view.Completed += delegate(bool ok) { DialogResult = ok; Close(); };
            Content = view;
            SourceInitialized += delegate { ThemeManager.ApplyTitleBarTheme(this, theme); };
        }
    }
}
