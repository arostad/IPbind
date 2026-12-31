using IPbind;
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;
using IPbind.Wpf.Services;

namespace IPbind.Wpf.Infrastructure
{
    public enum ThemeMode
    {
        Dark,
        Light,
        Auto
    }

    public static class ThemeSettings
    {
        public const string FileName = "theme.txt";

        public static ThemeMode Parse(string value)
        {
            string v = (value ?? "").Trim();
            if (string.Equals(v, "light", StringComparison.OrdinalIgnoreCase)) return ThemeMode.Light;
            if (string.Equals(v, "auto", StringComparison.OrdinalIgnoreCase)) return ThemeMode.Auto;
            return ThemeMode.Dark;
        }

        public static string Serialize(ThemeMode mode)
        {
            if (mode == ThemeMode.Light) return "light";
            if (mode == ThemeMode.Auto) return "auto";
            return "dark";
        }

        public static ThemeMode Read(string path)
        {
            try
            {
                if (!SettingsStore.Exists(path)) return ThemeMode.Dark;
                return Parse(SettingsStore.ReadAllText(path));
            }
            catch { return ThemeMode.Dark; }
        }

        public static void Write(string dir, ThemeMode mode)
        {
            SettingsStore.EnsureDirectory(dir);
            SettingsStore.WriteAllText(Path.Combine(dir, FileName), Serialize(mode));
        }
    }

    /// <summary>
    /// Owns the active theme for this run. Settings, startup windows and later prompts
    /// all read the same controller, so a change reaches every open window at once.
    /// </summary>
    public sealed class ThemeController : IDisposable
    {
        internal static ThemeController Current;

        readonly IThemeSettingsService settings;
        readonly Func<object> readWindows;
        readonly Action<Window, AppTheme> apply;
        AppTheme? commandOverride;
        bool watching;
        System.Windows.Threading.Dispatcher dispatcher;

        public ThemeMode Mode { get; private set; }
        public AppTheme Effective { get; private set; }
        public event Action Changed;

        public ThemeController(IThemeSettingsService settings, Func<object> readWindows, AppTheme? commandOverride)
        {
            if (settings == null) throw new ArgumentNullException("settings");
            this.settings = settings;
            this.readWindows = readWindows ?? new Func<object>(ThemeManager.ReadWindowsThemeValue);
            this.commandOverride = commandOverride;
            apply = ThemeManager.ApplyToWindow;
            Mode = settings.ThemeMode;
            Effective = Compute();
        }

        AppTheme Compute()
        {
            if (commandOverride.HasValue) return commandOverride.Value;
            object win = null;
            try { win = readWindows(); } catch { }
            return ThemeManager.ResolveTheme(Mode, win);
        }

        public void SetMode(ThemeMode mode)
        {
            settings.ThemeMode = mode; // Persist first; a failed write leaves the current theme.
            Mode = mode;
            commandOverride = null;
            Refresh(true);
        }

        // After resetting or importing portable settings.
        public void Reload()
        {
            Mode = settings.ThemeMode;
            commandOverride = null;
            Refresh(true);
        }

        public void WindowsPreferenceChanged()
        {
            if (Mode == ThemeMode.Auto && !commandOverride.HasValue)
                Refresh(false);
        }

        void Refresh(bool force)
        {
            AppTheme next = Compute();
            if (!force && next == Effective) return;
            Effective = next;
            ThemeManager.ApplyToOpenWindows(next, apply);
            Action h = Changed;
            if (h != null) h();
        }

        public void WatchWindows(System.Windows.Threading.Dispatcher ui)
        {
            if (watching) return;
            dispatcher = ui;
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            watching = true;
        }

        void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            System.Windows.Threading.Dispatcher d = dispatcher;
            if (d == null || d.HasShutdownStarted || d.HasShutdownFinished) return;
            d.BeginInvoke(new Action(delegate
            {
                if (watching) WindowsPreferenceChanged();
            }));
        }

        public void Dispose()
        {
            if (watching)
            {
                SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
                watching = false;
            }
            if (object.ReferenceEquals(Current, this)) Current = null;
        }

        public static AppTheme? ParseOverride(string[] args)
        {
            AppTheme? result = null;
            if (args == null) return result;
            foreach (string a in args)
            {
                if (string.Equals(a, "--dark", StringComparison.OrdinalIgnoreCase)) result = AppTheme.Dark;
                else if (string.Equals(a, "--light", StringComparison.OrdinalIgnoreCase)) result = AppTheme.Light;
            }
            return result;
        }

        public static AppTheme CurrentOrDefault()
        {
            if (Current != null) return Current.Effective;
            return ThemeManager.FallbackTheme;
        }
    }
}
