using System;
using IPbind.Wpf.Infrastructure;
using IPbind.Wpf.Services;

namespace IPbind.Wpf.ViewModels
{
    public sealed class AboutViewModel : ViewModelBase
    {
        readonly ISettingsAppService svc;
        readonly Func<bool> confirmPrivacyConsent;
        readonly Func<string> runUpdateCheck;

        bool launchUpdateCheck;
        string statusText = "";

        public AboutViewModel(
            ISettingsAppService service,
            Func<bool> privacyConsentPrompt = null,
            Func<string> updateCheckAction = null)
        {
            if (service == null) throw new ArgumentNullException("service");
            svc = service;
            confirmPrivacyConsent = privacyConsentPrompt;
            runUpdateCheck = updateCheckAction;

            launchUpdateCheck = svc.LaunchUpdateCheckEnabled;
            CheckForUpdatesCommand = new RelayCommand(ExecuteCheckForUpdates);
        }

        public string AppName { get { return BuildInfo.AppName; } }
        public string VersionText { get { return "Version " + BuildInfo.DisplayVersion; } }
        public string Tagline { get { return "Static IPv4 binder for accessing air-gapped industrial equipment across multiple subnets."; } }
        public string RepoUrl { get { return "https://github.com/arostad/IPbind"; } }
        public string PrivacyNote { get { return svc.GetAboutPrivacyText(); } }

        public bool LaunchUpdateCheck
        {
            get { return launchUpdateCheck; }
            set
            {
                if (value == launchUpdateCheck) return;
                if (value && confirmPrivacyConsent != null && !confirmPrivacyConsent())
                {
                    OnPropertyChanged("LaunchUpdateCheck");
                    return;
                }
                launchUpdateCheck = value;
                svc.LaunchUpdateCheckEnabled = value;
                OnPropertyChanged("LaunchUpdateCheck");
            }
        }

        public string StatusText
        {
            get { return statusText; }
            private set { SetProperty(ref statusText, value); }
        }

        public RelayCommand CheckForUpdatesCommand { get; private set; }

        void ExecuteCheckForUpdates()
        {
            if (runUpdateCheck != null)
            {
                StatusText = runUpdateCheck();
            }
            else
            {
                StatusText = "You are running " + BuildInfo.AppName + " v" + BuildInfo.DisplayVersion + ".";
            }
        }
    }
}
