// 2.3.155 (Andy, Dec 2 2026): CI runners and test launches were counted as usage
// by the update-ping Workers (UI suite shots, walk installs and the upgrade
// test all start the app, and the app checks for updates at launch). With
// IPBIND_SKIP_UPDATE_PING=1 the update check must make no request to the ping
// Worker and read only GitHub's version.txt. Without it, behavior is unchanged:
// the Worker is asked first and GitHub is the fallback.
//
// UpdateChecker.RequestForTest replaces the one place every version-check
// request goes through, so this test sees each URL and never touches the network.
// Compiled for Beta and prod by run-apply-safety-tests.ps1 (each channel has its
// own Worker URL).
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;

namespace IPbindTest
{
    static class UpdatePingSkipTest
    {
        static int fails;
        static readonly List<string> urls = new List<string>();
        static bool workerFails;
        static bool githubFails;

        static void Expect(bool ok, string what)
        {
            Console.WriteLine((ok ? "PASS " : "FAIL ") + what);
            if (!ok) fails++;
        }

        static HttpResponseMessage Fake(string url)
        {
            urls.Add(url);
            bool isWorker = url == IPbind.UpdateChecker.PingVersionUrl;
            if (isWorker && workerFails)
                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            if (!isWorker && githubFails)
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("9.9.9\n") };
        }

        static IPbind.UpdateInfo Run(string env)
        {
            Environment.SetEnvironmentVariable("IPBIND_SKIP_UPDATE_PING", env);
            urls.Clear();
            return IPbind.UpdateChecker.Check();
        }

        static bool AnyWorker()
        {
            foreach (string u in urls)
                if (u.IndexOf("workers.dev", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        static bool OnlyGitHubVersion()
        {
            if (urls.Count != 1) return false;
            return urls[0].StartsWith("https://github.com/arostad/IPbind/releases/download/", StringComparison.Ordinal)
                && urls[0].EndsWith("/version.txt", StringComparison.Ordinal);
        }

        static int Main()
        {
            string worker = IPbind.UpdateChecker.PingVersionUrl;
            Console.WriteLine("channel=" + (IPbind.BuildInfo.IsBeta ? "beta" : "prod") + " worker=" + worker);
            string tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ipbind-pingskip-" + Guid.NewGuid().ToString("N"));
            IPbind.DebugLog.SetLogDirectoryForTest(tmp);
            IPbind.UpdateChecker.RequestForTest = Fake;
            try
            {
                Expect(worker.IndexOf("workers.dev", StringComparison.OrdinalIgnoreCase) >= 0,
                    "the ping URL under test is a Worker URL");

                // 1. Env set: no request reaches the Worker; GitHub is read; the result is right.
                workerFails = false;
                IPbind.UpdateInfo info = Run("1");
                Expect(!AnyWorker(), "IPBIND_SKIP_UPDATE_PING=1: no request to the Worker (requests: " + string.Join(", ", urls.ToArray()) + ")");
                Expect(OnlyGitHubVersion(), "IPBIND_SKIP_UPDATE_PING=1: exactly one request, GitHub's version.txt");
                Expect(info.Error == null && info.IsNewer && info.RemoteVersion == "9.9.9",
                    "IPBIND_SKIP_UPDATE_PING=1: the update result still comes back (newer 9.9.9)");

                // 2. Env set and GitHub down: an error, and still no Worker request.
                githubFails = true;
                info = Run("1");
                Expect(!AnyWorker() && info.Error != null && !info.IsNewer,
                    "IPBIND_SKIP_UPDATE_PING=1 with GitHub down: an error, never a fallback to the Worker");
                githubFails = false;

                // 3. Env unset: the Worker is asked first (the real ping), as before.
                workerFails = false;
                info = Run(null);
                Expect(urls.Count == 1 && urls[0] == worker, "env unset: the first and only request is the Worker (requests: " + string.Join(", ", urls.ToArray()) + ")");
                Expect(info.Error == null && info.IsNewer, "env unset: the update result comes from the Worker");

                // 4. Env unset, Worker failing: GitHub is the fallback, as before.
                workerFails = true;
                info = Run(null);
                Expect(urls.Count == 2 && urls[0] == worker, "env unset, Worker down: the Worker is tried first");
                Expect(urls.Count == 2 && urls[1].StartsWith("https://github.com/arostad/IPbind/releases/download/", StringComparison.Ordinal),
                    "env unset, Worker down: GitHub is the fallback");
                Expect(info.Error == null && info.IsNewer, "env unset, Worker down: the update result comes from GitHub");

                // 5. Only the exact value 1 skips the ping.
                workerFails = false;
                foreach (string other in new string[] { "0", "", "true", "yes", " 1" })
                {
                    Run(other);
                    Expect(urls.Count >= 1 && urls[0] == worker, "IPBIND_SKIP_UPDATE_PING='" + other + "' still pings the Worker");
                }
            }
            finally
            {
                Environment.SetEnvironmentVariable("IPBIND_SKIP_UPDATE_PING", null);
                IPbind.UpdateChecker.RequestForTest = null;
                try { System.IO.Directory.Delete(tmp, true); } catch { }
            }
            Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAIL");
            return fails == 0 ? 0 : 1;
        }
    }
}
