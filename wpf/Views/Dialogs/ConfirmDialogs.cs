using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using IPbind.Wpf.Infrastructure;
using IPbind.Wpf.Views;

namespace IPbind.Wpf.Views.Dialogs
{
    /// <summary>
    /// Themed replacement for the native message boxes: same frame, type and footer
    /// as the startup warning and the notice dialog.
    /// </summary>
    public abstract class ThemedPromptWindow : Window
    {
        protected ThemedPromptWindow(string heading, string message, AppTheme theme, bool confirmation)
        {
            Title = BuildInfo.AppName + " - " + heading;
            Width = 560;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 13;

            ThemeManager.ApplyTheme(Resources, theme);
            ThemeManager.AttachWindow(this, theme);
            ThemeManager.ApplyEmbeddedIcon(this);
            SetResourceReference(BackgroundProperty, "DialogBodyBrush");
            SetResourceReference(ForegroundProperty, "TextBrush");

            string prefix = confirmation ? AutomationIds.DisconnectedDialog : AutomationIds.StartupErrorDialog;
            AutomationProperties.SetAutomationId(this, prefix);
            AutomationProperties.SetName(this, heading);

            DockPanel root = new DockPanel { LastChildFill = true };
            AutomationProperties.SetAutomationId(root, prefix + ".Content");

            Border footer = new Border
            {
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(32, 18, 32, 22),
                SnapsToDevicePixels = true
            };
            footer.SetResourceReference(Border.BackgroundProperty, "DialogFooterBrush");
            footer.SetResourceReference(Border.BorderBrushProperty, "BorderSubtleBrush");
            StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            Button cancel;
            if (confirmation)
            {
                Button yes = new Button
                {
                    Content = "Yes",
                    IsDefault = false,
                    Margin = new Thickness(0, 0, 10, 0)
                };
                yes.SetResourceReference(StyleProperty, "LargeDialogSecondaryButtonStyle");
                yes.Click += delegate { DialogResult = true; };
                AutomationProperties.SetAutomationId(yes, prefix + ".YesButton");
                buttons.Children.Add(yes);
            }
            cancel = new Button
            {
                Content = confirmation ? "No" : "OK",
                IsDefault = true,
                IsCancel = true,
                Focusable = true
            };
            cancel.SetResourceReference(StyleProperty, "LargeDialogSecondaryButtonStyle");
            cancel.Click += delegate { DialogResult = false; };
            AutomationProperties.SetAutomationId(cancel, prefix + (confirmation ? ".NoButton" : ".OkButton"));
            buttons.Children.Add(cancel);
            footer.Child = buttons;
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);

            StackPanel body = new StackPanel();
            Grid header = new Grid { Margin = new Thickness(0, 0, 0, 16) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid icon = new Grid { Width = 36, Height = 36 };
            FrameworkElement stroked = (FrameworkElement)VectorIcons.CreateDynamic(VectorIcons.Kind.AlertTriangle, 36, "DialogAmberBrush");
            stroked.SetResourceReference(UIElement.OpacityProperty, "WarningStrokeOpacity");
            FrameworkElement filled = (FrameworkElement)VectorIcons.CreateFilledWarning(36, Brushes.Black);
            filled.SetResourceReference(UIElement.OpacityProperty, "WarningFilledOpacity");
            icon.Children.Add(stroked);
            icon.Children.Add(filled);
            icon.Margin = new Thickness(0, 0, 14, 0);
            icon.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetAutomationId(icon, prefix + ".WarningIcon");
            Grid.SetColumn(icon, 0);
            header.Children.Add(icon);

            TextBlock title = new TextBlock
            {
                Text = heading,
                FontSize = 22,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 440
            };
            title.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            AutomationProperties.SetAutomationId(title, prefix + ".Title");
            Grid.SetColumn(title, 1);
            header.Children.Add(title);
            body.Children.Add(header);

            TextBlock text = new TextBlock
            {
                Text = message ?? "",
                FontSize = 15,
                TextWrapping = TextWrapping.Wrap
            };
            text.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            AutomationProperties.SetAutomationId(text, prefix + ".Message");
            if (confirmation) body.Children.Add(text);
            else body.Children.Add(new ScrollViewer
            {
                Content = text,
                MaxHeight = 360,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            });
            Border warnPanel = new Border { CornerRadius = new CornerRadius(0), Margin = new Thickness(32, 28, 32, 28) };
            warnPanel.SetResourceReference(Border.BackgroundProperty, "WarningPanelBgBrush");
            warnPanel.SetResourceReference(Border.BorderBrushProperty, "WarningPanelBarBrush");
            warnPanel.SetResourceReference(Border.BorderThicknessProperty, "WarningPanelBorderThickness");
            warnPanel.SetResourceReference(Border.PaddingProperty, "WarningPanelPadding");
            AutomationProperties.SetAutomationId(warnPanel, prefix + ".WarningPanel");
            warnPanel.Child = body;
            root.Children.Add(warnPanel);
            Content = root;

            SourceInitialized += delegate { ThemeManager.ApplyTitleBarTheme(this, ThemeManager.GetWindowTheme(this)); };
            Loaded += delegate { cancel.Focus(); };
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
                    Dispatcher.BeginInvoke(new Action(delegate { dpiAdjusting = false; }), System.Windows.Threading.DispatcherPriority.Background);
                }), System.Windows.Threading.DispatcherPriority.Loaded);
            };
        }
        double keptDipW;
        double keptDipH;
        bool dpiAdjusting;

        internal static AppTheme ResolveTheme()
        {
            return ThemeController.CurrentOrDefault();
        }
    }

    public sealed class DisconnectedInterfaceDialogWindow : ThemedPromptWindow
    {
        public DisconnectedInterfaceDialogWindow(string message, AppTheme theme)
            : base("Interface not connected", message, theme, true)
        {
        }

        internal static bool Ask(string heading, string message)
        {
            Application app = Application.Current;
            if (app != null && !app.Dispatcher.CheckAccess())
                return (bool)app.Dispatcher.Invoke(new Func<bool>(delegate { return Ask(heading, message); }));
            DisconnectedInterfaceDialogWindow dlg = new DisconnectedInterfaceDialogWindow(message, ResolveTheme());
            if (app != null && app.MainWindow != null && app.MainWindow.IsVisible)
            {
                dlg.Owner = app.MainWindow;
                dlg.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }
            else dlg.ShowInTaskbar = true;
            return dlg.ShowDialog() == true;
        }
    }

    public sealed class StartupErrorDialogWindow : ThemedPromptWindow
    {
        public StartupErrorDialogWindow(string message, AppTheme theme)
            : base(BuildInfo.AppName + " error", message, theme, false)
        {
            ShowInTaskbar = true;
        }
    }
}
