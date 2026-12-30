using System;

namespace IPbind.Wpf.Services
{
    public sealed class UpdateCheckResult
    {
        public string RemoteVersion { get; set; }
        public bool IsNewer { get; set; }
        public string Error { get; set; }
    }

    public interface IUpdateService
    {
        UpdateCheckResult Check();
        void DownloadAndRestart();
        string DescribeError(Exception ex);
    }

    public sealed class RealUpdateService : IUpdateService
    {
        public UpdateCheckResult Check()
        {
            UpdateInfo info = UpdateChecker.Check();
            return new UpdateCheckResult
            {
                RemoteVersion = info != null ? info.RemoteVersion : null,
                IsNewer = info != null && info.IsNewer,
                Error = info != null ? info.Error : null
            };
        }

        public void DownloadAndRestart()
        {
            UpdateChecker.DownloadAndRestart();
        }

        public string DescribeError(Exception ex)
        {
            return UpdateChecker.DescribeError(ex);
        }
    }

    public sealed class FakeUpdateService : IUpdateService
    {
        public UpdateCheckResult NextCheckResult { get; set; }
        public Exception NextCheckException { get; set; }
        public Action DownloadAction { get; set; }
        public int CheckCalls { get; private set; }
        public int DownloadCalls { get; private set; }

        public FakeUpdateService(UpdateCheckResult result = null)
        {
            NextCheckResult = result ?? new UpdateCheckResult
            {
                RemoteVersion = BuildInfo.Version,
                IsNewer = false,
                Error = null
            };
        }

        public UpdateCheckResult Check()
        {
            CheckCalls++;
            if (NextCheckException != null) throw NextCheckException;
            return NextCheckResult;
        }

        public void DownloadAndRestart()
        {
            DownloadCalls++;
            if (DownloadAction != null) DownloadAction();
        }

        public string DescribeError(Exception ex)
        {
            return ex != null ? ex.Message : "Update failed.";
        }
    }
}
