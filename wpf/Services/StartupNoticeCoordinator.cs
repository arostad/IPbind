using System;
using System.Collections.Generic;
using IPbind.Wpf.ViewModels;

namespace IPbind.Wpf.Services
{
    public sealed class StartupNoticeItem
    {
        public string Heading { get; set; }
        public string Message { get; set; }
        public bool ShowDontRemind { get; set; }
        public string LogLine { get; set; }
        public Action OnDismissed { get; set; }
    }

    public static class StartupNoticeCoordinator
    {
        public const string PortableFallbackHeading = "Portable settings fallback";

        public static List<StartupNoticeItem> Collect(
            string exeDirectory,
            MainWindowViewModel vm,
            ISettingsAppService settingsSvc,
            Func<bool> takeFallbackNotice = null)
        {
            List<StartupNoticeItem> items = new List<StartupNoticeItem>();

            if (!string.IsNullOrEmpty(exeDirectory))
            {
                string failedDetails = UpdateErrorNotice.Take(exeDirectory);
                if (failedDetails != null)
                {
                    items.Add(new StartupNoticeItem
                    {
                        Heading = UpdateErrorNotice.Heading,
                        Message = UpdateErrorNotice.Message(failedDetails),
                        ShowDontRemind = false,
                        LogLine = "The last update failed and the current version was kept: " + failedDetails
                    });
                }
            }

            bool fellBack = takeFallbackNotice != null ? takeFallbackNotice() : SettingsStore.TakeFallbackNotice();
            if (fellBack)
            {
                string loc = SettingsStore.StorageLocation;
                items.Add(new StartupNoticeItem
                {
                    Heading = PortableFallbackHeading,
                    Message = "The folder beside " + BuildInfo.AppName
                        + " isn\u2019t writable, so portable settings are stored in an isolated fallback folder:\n\n"
                        + loc
                        + "\n\nYour installed copy\u2019s settings are not affected.",
                    ShowDontRemind = false,
                    LogLine = "Portable settings fell back to " + loc
                });
            }

            if (vm != null && settingsSvc != null)
            {
                string heading, message;
                if (vm.TakePendingAdapterNotice(out heading, out message)
                    && !settingsSvc.IsAdapterMissingNoticeDismissed())
                {
                    items.Add(new StartupNoticeItem
                    {
                        Heading = heading,
                        Message = message,
                        ShowDontRemind = true,
                        OnDismissed = delegate { settingsSvc.DismissAdapterMissingNotice(); }
                    });
                }
            }

            return items;
        }
    }
}
