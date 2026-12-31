using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace IPbind.Wpf.Infrastructure
{
    public enum AppTheme
    {
        Dark,
        Light
    }

    public static class ThemeManager
    {
        public const string DarkResourceName = "IPbind.wpf.Themes.ThemeDark.xaml";
        public const string LightResourceName = "IPbind.wpf.Themes.ThemeLight.xaml";
        public const string StylesResourceName = "IPbind.wpf.Themes.Styles.xaml";
        public const string PersonalizeSubKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

        [DllImport("dwmapi.dll", PreserveSig = true)]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        const int DWMWA_USE_IMMERSIVE_DARK_MODE_OLD = 19;

        public static AppTheme ThemeFromAppsUseLightThemeValue(object value)
        {
            if (value is int && ((int)value) == 1) return AppTheme.Light;
            return AppTheme.Dark;
        }

        public static AppTheme DetectWindowsTheme()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(PersonalizeSubKey))
                {
                    if (key != null)
                        return ThemeFromAppsUseLightThemeValue(key.GetValue("AppsUseLightTheme"));
                }
            }
            catch { }
            return AppTheme.Dark;
        }

        public static ResourceDictionary LoadEmbeddedDictionary(string resourceName)
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream s = asm.GetManifestResourceStream(resourceName))
            {
                if (s == null)
                    throw new InvalidOperationException("Missing embedded XAML resource: " + resourceName);
                ResourceDictionary loaded = (ResourceDictionary)XamlReader.Load(s);
                // CornerRadius has no standalone XAML element; store the prod checkbox radius here.
                if (resourceName == StylesResourceName)
                    loaded["CheckBoxCornerRadius"] = new CornerRadius(3);
                return loaded;
            }
        }

        public static void ApplyTheme(ResourceDictionary target, AppTheme theme)
        {
            if (target == null) throw new ArgumentNullException("target");
            target.MergedDictionaries.Clear();
            target.MergedDictionaries.Add(LoadEmbeddedDictionary(
                theme == AppTheme.Light ? LightResourceName : DarkResourceName));
            target.MergedDictionaries.Add(LoadEmbeddedDictionary(StylesResourceName));
        }

        public static int TitleBarDarkModeValue(AppTheme theme)
        {
            return theme == AppTheme.Dark ? 1 : 0;
        }

        public static ImageSource TryLoadEmbeddedIconSource()
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream s = asm.GetManifestResourceStream("IPbind.app.ico"))
                {
                    if (s == null) return null;
                    IconBitmapDecoder dec = new IconBitmapDecoder(s, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                    BitmapFrame best = null;
                    foreach (BitmapFrame f in dec.Frames)
                    {
                        if (best == null || f.PixelWidth > best.PixelWidth) best = f;
                    }
                    return best;
                }
            }
            catch { return null; }
        }

        public static void ApplyEmbeddedIcon(Window window)
        {
            if (window == null) return;
            ImageSource src = TryLoadEmbeddedIconSource();
            if (src != null) window.Icon = src;
        }

        /// <summary>
        /// Sets the native Windows title bar to match the active app theme (dark or light).
        /// </summary>
        public static void ApplyTitleBarTheme(Window window, AppTheme theme)
        {
            if (window == null) return;
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            int dark = TitleBarDarkModeValue(theme);
            if (DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int)) != 0)
                DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE_OLD, ref dark, sizeof(int));
        }
    }
}
