using System;
using System.Threading;
using IPbind.Wpf.Infrastructure;
using IPbind.Wpf.Services;

namespace IPbind.Wpf.ViewModels
{
    public sealed class AboutViewModel : ViewModelBase
    {
        readonly ISettingsAppService svc;
        readonly Func<bool> confirmPrivacyConsent;
        readonly Func<string> runUpdateCheck;
        readonly IUpdateService updateSvc;
        readonly Action<Action> uiInvoke;
        readonly Action shutdownApp;

        bool launchUpdateCheck;
        string statusText = "";
        string checkButtonText = "Check for updates";
        bool isBusy;
        bool consentPending;
        UpdateCheckResult availableUpdate;

        public AboutViewModel(
            ISettingsAppService service,
            Func<bool> privacyConsentPrompt = null,
            Func<string> updateCheckAction = null,
            IUpdateService updateService = null,
            Action<Action> uiInvokeAction = null,
            Action shutdownApplication = null)
        {
            if (service == null) throw new ArgumentNullException("service");
            svc = service;
            confirmPrivacyConsent = privacyConsentPrompt;
            runUpdateCheck = updateCheckAction;
            updateSvc = updateService;
            uiInvoke = uiInvokeAction;
            shutdownApp = shutdownApplication;

            launchUpdateCheck = svc.LaunchUpdateCheckEnabled;
            CheckForUpdatesCommand = new RelayCommand(ExecuteCheckForUpdates, () => !isBusy);
        }

        public string AppName { get { return BuildInfo.AppName; } }
        public string VersionText { get { return "Version " + BuildInfo.DisplayVersion; } }
        public string Tagline { get { return "One-click Static IP Binder for easily accessing air-gapped equipment spread across multiple IP ranges"; } }
        public string SiteUrl { get { return "https://ipbind.com"; } }
        public string RepoUrl { get { return "https://github.com/arostad/IPbind"; } }
        public string AuthorUrl { get { return "https://github.com/arostad"; } }
        public string LicenseUrl { get { return "https://github.com/arostad/IPbind/blob/main/LICENSE"; } }
        public string PrivacyNote { get { return svc.GetAboutPrivacyText(); } }
        public bool HasUpdateService { get { return updateSvc != null; } }
        public bool UpdateAvailable { get { return availableUpdate != null && availableUpdate.IsNewer; } }

        public bool LaunchUpdateCheck
        {
            get { return launchUpdateCheck; }
            set
            {
                if (value == launchUpdateCheck) return;
                if (!value || confirmPrivacyConsent == null)
                {
                    launchUpdateCheck = value;
                    svc.LaunchUpdateCheckEnabled = value;
                    OnPropertyChanged("LaunchUpdateCheck");
                    return;
                }
                // Turning it on needs privacy consent. Never open that modal from inside the
                // setter: UI Automation's Toggle and keyboard toggles call it synchronously and
                // would block until the dialog closes. Keep the box off and ask afterwards.
                OnPropertyChanged("LaunchUpdateCheck");
                if (consentPending) return;
                consentPending = true;
                Action ask = delegate
                {
                    bool ok;
                    try { ok = confirmPrivacyConsent(); }
                    finally { consentPending = false; }
                    if (ok)
                    {
                        launchUpdateCheck = true;
                        svc.LaunchUpdateCheckEnabled = true;
                    }
                    OnPropertyChanged("LaunchUpdateCheck");
                };
                if (uiInvoke != null) uiInvoke(ask);
                else System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(ask);
            }
        }

        public string StatusText
        {
            get { return statusText; }
            private set { SetProperty(ref statusText, value); }
        }

        public string CheckButtonText
        {
            get { return checkButtonText; }
            private set { SetProperty(ref checkButtonText, value); }
        }

        public bool IsBusy
        {
            get { return isBusy; }
            private set
            {
                if (SetProperty(ref isBusy, value))
                    CheckForUpdatesCommand.RaiseCanExecuteChanged();
            }
        }

        public RelayCommand CheckForUpdatesCommand { get; private set; }

        void ExecuteCheckForUpdates()
        {
            if (isBusy) return;

            if (updateSvc != null)
            {
                if (availableUpdate != null && availableUpdate.IsNewer)
                {
                    StartDownloadAndRestart();
                    return;
                }
                StartUpdateCheck();
                return;
            }

            if (runUpdateCheck != null)
            {
                StatusText = runUpdateCheck();
            }
            else
            {
                StatusText = "You are running " + BuildInfo.AppName + " v" + BuildInfo.DisplayVersion + ".";
            }
        }

        void StartUpdateCheck()
        {
            IsBusy = true;
            StatusText = "Checking...";
            Action work = delegate
            {
                UpdateCheckResult info;
                try { info = updateSvc.Check(); }
                catch (Exception ex)
                {
                    info = new UpdateCheckResult
                    {
                        Error = updateSvc.DescribeError(ex),
                        IsNewer = false
                    };
                }
                Action finish = delegate
                {
                    IsBusy = false;
                    if (info == null || !info.IsNewer)
                    {
                        StatusText = (info != null && !string.IsNullOrEmpty(info.Error))
                            ? info.Error
                            : "You\u2019re on the latest version (" + BuildInfo.DisplayVersion + ").";
                        return;
                    }
                    availableUpdate = info;
                    StatusText = "Version " + VersionTextForDisplay(info.RemoteVersion) + " is available.";
                    CheckButtonText = "Update now";
                };
                RunOnUi(finish);
            };
            if (uiInvoke != null)
            {
                Thread t = new Thread(new ThreadStart(work));
                t.IsBackground = true;
                t.Start();
            }
            else
            {
                work();
            }
        }

        void StartDownloadAndRestart()
        {
            IsBusy = true;
            StatusText = "Downloading. The app will restart when it is ready.";
            Action work = delegate
            {
                try
                {
                    updateSvc.DownloadAndRestart();
                    RunOnUi(delegate
                    {
                        if (shutdownApp != null) shutdownApp();
                    });
                }
                catch (Exception ex)
                {
                    string err = updateSvc.DescribeError(ex);
                    RunOnUi(delegate
                    {
                        StatusText = err;
                        IsBusy = false;
                    });
                }
            };
            if (uiInvoke != null)
            {
                Thread t = new Thread(new ThreadStart(work));
                t.IsBackground = true;
                t.Start();
            }
            else
            {
                work();
            }
        }

        void RunOnUi(Action action)
        {
            if (uiInvoke != null) uiInvoke(action);
            else action();
        }

        static string VersionTextForDisplay(string raw)
        {
            return IPbind.VersionText.ForDisplay(raw);
        }
    }
}
