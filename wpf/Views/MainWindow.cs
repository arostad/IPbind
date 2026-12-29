using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media.Imaging;
using IPbind.Wpf.Infrastructure;
using IPbind.Wpf.ViewModels;

namespace IPbind.Wpf.Views
{
    public sealed class MainWindow : Window
    {
        public MainWindow(MainWindowViewModel viewModel, AppTheme theme)
        {
            if (viewModel == null) throw new ArgumentNullException("viewModel");

            Title = viewModel.WindowTitle;
            Width = 1120;
            Height = 720;
            MinWidth = 860;
            MinHeight = 580;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;

            ThemeManager.ApplyTheme(Resources, theme);
            SetResourceReference(BackgroundProperty, "BgBrush");

            TryLoadEmbeddedIcon();

            Content = new MainWindowView(viewModel);
            SourceInitialized += delegate { ThemeManager.ApplyDarkTitleBar(this); };
        }

        void TryLoadEmbeddedIcon()
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream s = asm.GetManifestResourceStream("IPbind.app.ico"))
                {
                    if (s == null) return;
                    BitmapFrame frame = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                    Icon = frame;
                }
            }
            catch { }
        }
    }
}
