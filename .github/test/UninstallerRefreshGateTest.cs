// The first-launch uninstaller refresh downloads this version's installer from
// GitHub with no user action. Rules:
//  M2 (2.3.156): with update-check.txt = "manual" (launch check off) it does not
//      run at all, so the privacy page's "no network calls on its own" holds.
//  M1 (2.3.157, gilfoyle): only an HTTP 404 (the Beta's moving "beta" tag no
//      longer carries this version) stops retries for the version. Every
//      transient failure (offline, proxy, captive portal, GitHub 5xx, timeout)
//      is retried at a later launch; a launch within the backoff (1 hour) of a
//      failed one skips the attempt so there is no window flash or GitHub
//      request at every launch. 2.3.156 wrote its marker on ANY error and so
//      skipped the repair forever after one offline launch (and prod would have
//      inherited that at promotion).
// Each case runs the real startup sequence (Program.Run) in a child process
// from a folder that looks installer-managed (unins000.exe beside the exe, no
// matching uninstall key), with the download replaced by one that counts the
// call and fails the way the case says. Compiled for Beta and prod by
// run-apply-safety-tests.ps1, so both channels are covered.
using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;

namespace IPbindTest
{
    static class UninstallerRefreshGateTest
    {
        static int fails;

        static void Expect(bool ok, string what)
        {
            Console.WriteLine((ok ? "PASS " : "FAIL ") + what);
            if (!ok) fails++;
        }

        static int Calls(string work)
        {
            string f = Path.Combine(work, "download-calls.txt");
            return File.Exists(f) ? File.ReadAllLines(f).Length : 0;
        }

        static bool RunChild(string work, string exe, string failure)
        {
            string reached = Path.Combine(work, "main-window-reached.txt");
            if (File.Exists(reached)) File.Delete(reached);
            ProcessStartInfo psi = new ProcessStartInfo(exe, "--child \"" + work + "\" " + failure);
            psi.UseShellExecute = false;
            psi.WorkingDirectory = work;
            using (Process p = Process.Start(psi))
            {
                if (!p.WaitForExit(60000)) { try { p.Kill(); } catch { } return false; }
                return p.ExitCode == 0 && File.Exists(reached);
            }
        }

        static Exception MakeFailure(string kind)
        {
            switch (kind)
            {
                case "notfound": return new IPbind.DownloadStatusException(HttpStatusCode.NotFound);
                case "http503": return new IPbind.DownloadStatusException(HttpStatusCode.ServiceUnavailable);
                case "offline":
                    return new HttpRequestException("An error occurred while sending the request.",
                        new WebException("The remote name could not be resolved: 'github.com'", WebExceptionStatus.NameResolutionFailure));
                case "captive": return new InvalidOperationException("The update checksum was not readable.");
                case "timeout": return new TimeoutException("The request was canceled due to the configured HttpClient.Timeout.");
                // a 404 buried in the usual wrapper still counts as a 404
                case "wrapped404":
                    return new InvalidOperationException("Download failed.",
                        new IPbind.DownloadStatusException(HttpStatusCode.NotFound));
            }
            return new InvalidOperationException("unknown failure " + kind);
        }

        [STAThread]
        static int Main(string[] args)
        {
            string self = System.Reflection.Assembly.GetExecutingAssembly().Location;
            if (args.Length > 2 && args[0] == "--child")
            {
                string dir = args[1];
                string kind = args[2];
                try
                {
                    IPbind.DebugLog.SetLogDirectoryForTest(Path.Combine(dir, "logs"));
                    IPbind.UpdateChecker.SettingsDirOverride = Path.Combine(dir, "settings");
                    if (kind.StartsWith("real"))
                    {
                        // The real download code reads the .sha256 first; answer that
                        // request with an HTTP error and let it raise its own exception.
                        HttpStatusCode code = kind == "real404" ? HttpStatusCode.NotFound : HttpStatusCode.BadGateway;
                        IPbind.UpdateChecker.RequestForTest = delegate(string url)
                        {
                            File.AppendAllText(Path.Combine(dir, "download-calls.txt"), url + Environment.NewLine);
                            return new HttpResponseMessage(code);
                        };
                    }
                    else
                    {
                        IPbind.UpdateChecker.RefreshDownloader = delegate(string v, string d, out string h)
                        {
                            File.AppendAllText(Path.Combine(dir, "download-calls.txt"), v + Environment.NewLine);
                            h = "";
                            throw MakeFailure(kind);
                        };
                    }
                    IPbind.Program.Run(new string[0], delegate
                    {
                        File.WriteAllText(Path.Combine(dir, "main-window-reached.txt"), "ok");
                    });
                    return 0;
                }
                catch (Exception ex)
                {
                    File.WriteAllText(Path.Combine(dir, "child-crash.txt"), ex.GetType().Name + ": " + ex.Message);
                    return 1;
                }
            }

            string work = TestScratch.Create("refresh-gate");
            string settings = Path.Combine(work, "settings");
            Directory.CreateDirectory(settings);
            try
            {
                string exe = Path.Combine(work, "refresh-gate-child.exe");
                File.Copy(self, exe, true);
                File.WriteAllText(Path.Combine(work, "unins000.exe"), "stand-in uninstaller");
                string mode = Path.Combine(settings, "update-check.txt");
                string marker = Path.Combine(settings, IPbind.UpdateChecker.RefreshFailedFileName);
                string retry = Path.Combine(settings, IPbind.UpdateChecker.RefreshRetryFileName);
                string channel = IPbind.BuildInfo.IsBeta ? "beta" : "prod";
                string ver = IPbind.BuildInfo.Version;

                // M2: launch check off -> no download at all, nothing recorded.
                File.WriteAllText(mode, "manual");
                bool ok = RunChild(work, exe, "offline");
                Expect(ok, channel + " manual: startup reaches the main window");
                Expect(Calls(work) == 0, channel + " manual: no refresh download (calls=" + Calls(work) + ")");
                Expect(!File.Exists(marker) && !File.Exists(retry), channel + " manual: nothing recorded");

                File.WriteAllText(mode, "auto");
                int calls = 0;

                // M1: each transient failure is retried at a later launch.
                foreach (string kind in new string[] { "offline", "captive", "http503", "timeout", "real502" })
                {
                    if (File.Exists(marker)) File.Delete(marker);
                    if (File.Exists(retry)) File.Delete(retry);

                    ok = RunChild(work, exe, kind);
                    calls++;
                    Expect(ok, channel + " " + kind + ": startup reaches the main window after a failed refresh");
                    Expect(Calls(work) == calls, channel + " " + kind + ": the refresh was tried (calls=" + Calls(work) + ")");
                    Expect(!File.Exists(marker), channel + " " + kind + ": no stop-retrying marker (a transient failure is not final)");
                    string r = File.Exists(retry) ? File.ReadAllText(retry).Trim() : "(missing)";
                    Expect(r.StartsWith(ver + "|", StringComparison.Ordinal), channel + " " + kind + ": a retry stamp for " + ver + " is recorded (got " + r + ")");

                    // Right after a failure the backoff skips the attempt.
                    ok = RunChild(work, exe, kind);
                    Expect(ok && Calls(work) == calls, channel + " " + kind + ": a second launch inside the backoff does not hit GitHub again (calls=" + Calls(work) + ")");

                    // A later launch (stamp older than the backoff) tries again.
                    File.WriteAllText(retry, ver + "|" + DateTime.UtcNow.AddHours(-2).ToString("o"));
                    ok = RunChild(work, exe, kind);
                    calls++;
                    Expect(ok && Calls(work) == calls, channel + " " + kind + ": a later launch retries the refresh (calls=" + Calls(work) + ")");
                    Expect(!File.Exists(marker), channel + " " + kind + ": still no stop-retrying marker after the retry");
                }

                // A retry stamp for another version, or an unreadable one, never blocks this version.
                foreach (string stamp in new string[] { "2.3.1|" + DateTime.UtcNow.ToString("o"), "garbage" })
                {
                    File.WriteAllText(retry, stamp);
                    ok = RunChild(work, exe, "offline");
                    calls++;
                    Expect(ok && Calls(work) == calls, channel + " retry stamp '" + stamp.Split('|')[0] + "' does not block this version (calls=" + Calls(work) + ")");
                }

                // 404 (the installer is not there): tried once, then never again for this version.
                foreach (string kind in new string[] { "notfound", "wrapped404", "real404" })
                {
                    if (File.Exists(marker)) File.Delete(marker);
                    if (File.Exists(retry)) File.Delete(retry);
                    ok = RunChild(work, exe, kind);
                    calls++;
                    Expect(ok && Calls(work) == calls, channel + " " + kind + ": tried once (calls=" + Calls(work) + ")");
                    string m = File.Exists(marker) ? File.ReadAllText(marker).Trim() : "(missing)";
                    Expect(m == ver, channel + " " + kind + ": stop-retrying marker holds " + ver + " (got " + m + ")");
                    Expect(!File.Exists(retry), channel + " " + kind + ": no retry stamp for a 404");

                    ok = RunChild(work, exe, kind);
                    Expect(ok && Calls(work) == calls, channel + " " + kind + ": second launch does not retry (calls=" + Calls(work) + ")");
                    File.WriteAllText(retry, ver + "|" + DateTime.UtcNow.AddHours(-2).ToString("o"));
                    ok = RunChild(work, exe, kind);
                    Expect(ok && Calls(work) == calls, channel + " " + kind + ": a much later launch still does not retry (calls=" + Calls(work) + ")");
                }

                // A 404 marker for another version does not block this one.
                File.WriteAllText(marker, "2.3.1");
                if (File.Exists(retry)) File.Delete(retry);
                ok = RunChild(work, exe, "offline");
                calls++;
                Expect(ok && Calls(work) == calls, channel + " other-version 404 marker: this version tries again (calls=" + Calls(work) + ")");

                // No update-check.txt at all (portable-style) behaves like auto.
                File.Delete(mode);
                File.Delete(marker);
                if (File.Exists(retry)) File.Delete(retry);
                ok = RunChild(work, exe, "offline");
                calls++;
                Expect(ok && Calls(work) == calls, channel + " no update-check.txt: the refresh runs like auto (calls=" + Calls(work) + ")");
            }
            finally
            {
                for (int i = 0; i < 20; i++)
                {
                    try { Directory.Delete(work, true); break; } catch { Thread.Sleep(250); }
                }
            }
            Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAIL");
            return fails == 0 ? 0 : 1;
        }
    }
}
