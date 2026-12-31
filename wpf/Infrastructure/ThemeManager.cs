using System.Collections.Generic;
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

        public static AppTheme ResolveTheme(ThemeMode mode, object windowsValue)
        {
            if (mode == ThemeMode.Light) return AppTheme.Light;
            if (mode == ThemeMode.Auto) return ThemeFromAppsUseLightThemeValue(windowsValue);
            return AppTheme.Dark;
        }

        public static object ReadWindowsThemeValue()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(PersonalizeSubKey))
                {
                    if (key != null) return key.GetValue("AppsUseLightTheme");
                }
            }
            catch { }
            return null;
        }

        public static AppTheme DetectWindowsTheme()
        {
            return ThemeFromAppsUseLightThemeValue(ReadWindowsThemeValue());
        }

        internal static AppTheme FallbackTheme = AppTheme.Dark;

        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Window, WindowTheme> windowThemes =
            new System.Runtime.CompilerServices.ConditionalWeakTable<Window, WindowTheme>();
        static readonly List<WeakReference> trackedWindows = new List<WeakReference>();

        sealed class WindowTheme
        {
            public AppTheme Value;
        }

        internal static void AttachWindow(Window window, AppTheme theme)
        {
            WindowTheme entry = windowThemes.GetValue(window, delegate { return new WindowTheme(); });
            entry.Value = theme;
            trackedWindows.RemoveAll(delegate(WeakReference r)
            {
                object t = r.Target;
                return t == null || object.ReferenceEquals(t, window);
            });
            trackedWindows.Add(new WeakReference(window));
            window.Closed += delegate
            {
                trackedWindows.RemoveAll(delegate(WeakReference r)
                {
                    object t = r.Target;
                    return t == null || object.ReferenceEquals(t, window);
                });
            };
        }

        internal static AppTheme GetWindowTheme(Window window)
        {
            WindowTheme entry;
            if (window != null && windowThemes.TryGetValue(window, out entry)) return entry.Value;
            return ThemeController.CurrentOrDefault();
        }

        internal static void ApplyToWindow(Window window, AppTheme theme)
        {
            WindowTheme entry = windowThemes.GetValue(window, delegate { return new WindowTheme(); });
            entry.Value = theme;
            ApplyTheme(window.Resources, theme);
            if (new WindowInteropHelper(window).Handle != IntPtr.Zero)
                ApplyTitleBarTheme(window, theme);
            window.InvalidateVisual();
        }

        internal static void ApplyToOpenWindows(AppTheme theme, Action<Window, AppTheme> apply)
        {
            List<Window> all = new List<Window>();
            foreach (WeakReference r in trackedWindows.ToArray())
            {
                Window w = r.Target as Window;
                if (w != null && !all.Contains(w)) all.Add(w);
            }
            if (Application.Current != null && Application.Current.Dispatcher.CheckAccess())
            {
                foreach (Window w in Application.Current.Windows)
                    if (!all.Contains(w)) all.Add(w);
            }
            foreach (Window w in all)
                if (w.Dispatcher.CheckAccess() && !w.Dispatcher.HasShutdownStarted)
                    apply(w, theme);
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
