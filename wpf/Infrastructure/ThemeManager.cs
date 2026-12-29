using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;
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

        [DllImport("dwmapi.dll", PreserveSig = true)]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        const int DWMWA_USE_IMMERSIVE_DARK_MODE_OLD = 19;

        public static AppTheme DetectWindowsTheme()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(
                    @"SoftwareMicrosoftWindowsCurrentVersionThemesPersonalize"))
                {
                    if (key != null)
                    {
                        object v = key.GetValue("AppsUseLightTheme");
                        if (v is int && ((int)v) == 1) return AppTheme.Light;
                    }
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
                return (ResourceDictionary)XamlReader.Load(s);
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

        /// <summary>
        /// Keeps the native Windows title bar dark in both dark and light app themes.
        /// </summary>
        public static void ApplyDarkTitleBar(Window window)
        {
            if (window == null) return;
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            int dark = 1;
            if (DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int)) != 0)
                DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE_OLD, ref dark, sizeof(int));
        }
    }
}
