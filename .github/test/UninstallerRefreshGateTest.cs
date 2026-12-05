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
// from a folder that looks installer-managed (unins000.exe beside the exe, a
// test-only uninstall key with an old UninstallString, 2.3.163 R3), with the download replaced by one that counts the
// call and fails the way the case says. Compiled for Beta and prod by
// run-apply-safety-tests.ps1, so both channels are covered.
//  N1 (2.3.158, gilfoyle): the repair download has its own short deadline
//      (RefreshDownloadTimeout, 30 s). A server that accepts the connection and
//      goes silent (simulated three ways: the whole download hangs, the HTTP request
//      hangs, the checksum body hangs) must not freeze the launch; it counts as an
//      ordinary transient failure (retry stamp, backoff, retried later). The normal
//      update download and the shared HttpClient (15 minutes) are unchanged. The
//      wait between retries grows with repeated failures (1 h, 6 h from the third,
//      24 h from the fifth).
//   4. 2.3.159 (gilfoyle N4): the repair's 30 s limit is a STALL limit, not total
//      time: a slow server that keeps sending bytes finishes (even when the whole
//      download takes many times the limit), a server that stops sending is cut
//      off about one limit after its last byte, and a trickle that never ends is
//      stopped by the overall cap (RefreshTotalTimeout).
using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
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

        static double lastSecs;

        sealed class SilentStream : Stream
        {
            public override bool CanRead { get { return true; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return false; } }
            public override long Length { get { throw new NotSupportedException(); } }
            public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
            public override void Flush() { }
            public override int Read(byte[] buffer, int offset, int count) { Thread.Sleep(Timeout.Infinite); return 0; }
            public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
            public override void SetLength(long value) { throw new NotSupportedException(); }
            public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
        }

        // Delivers `chunk` bytes of the payload every `delayMs` ms. After `stallAfter`
        // chunks it goes silent for good (-1 = never). `endless` repeats the payload.
        sealed class PacedStream : Stream
        {
            readonly byte[] data; readonly int chunk, delayMs, stallAfter; readonly bool endless;
            int pos, chunks;
            public PacedStream(byte[] data, int chunk, int delayMs, int stallAfter, bool endless)
            { this.data = data; this.chunk = chunk; this.delayMs = delayMs; this.stallAfter = stallAfter; this.endless = endless; }
            public override bool CanRead { get { return true; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return false; } }
            public override long Length { get { throw new NotSupportedException(); } }
            public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
            public override void Flush() { }
            public override int Read(byte[] buffer, int offset, int count)
            {
                if (stallAfter >= 0 && chunks >= stallAfter) Thread.Sleep(Timeout.Infinite);
                if (!endless && pos >= data.Length) return 0;
                Thread.Sleep(delayMs);
                if (endless && pos >= data.Length) pos = 0;
                int n = Math.Min(Math.Min(chunk, count), data.Length - pos);
                Buffer.BlockCopy(data, pos, buffer, offset, n);
                pos += n; chunks++;
                return n;
            }
            public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
            public override void SetLength(long value) { throw new NotSupportedException(); }
            public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
        }

        static bool RunChild(string work, string exe, string failure)
        {
            string reached = Path.Combine(work, "main-window-reached.txt");
            if (File.Exists(reached)) File.Delete(reached);
            ProcessStartInfo psi = new ProcessStartInfo(exe, "--child \"" + work + "\" " + failure);
            psi.UseShellExecute = false;
            psi.WorkingDirectory = work;
            bool hang = failure.IndexOf("hang", StringComparison.Ordinal) >= 0;
            Stopwatch clock = Stopwatch.StartNew();
            using (Process p = Process.Start(psi))
            {
                // A hang case must finish by itself well inside this; the kill only
                // makes a failing run (no deadline) fail fast instead of hanging.
                if (!p.WaitForExit(hang ? 25000 : 60000)) { try { p.Kill(); } catch { } lastSecs = clock.Elapsed.TotalSeconds; return false; }
                lastSecs = clock.Elapsed.TotalSeconds;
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

        // 2.3.163 (R3): the refresh now runs only for the user whose HKCU owns the install.
        // Give the child a test-only Uninstall key (old UninstallString, no /IPBINDPROMPT)
        // for its own folder, the way a 2.3.128/141 install looks, so it still needs a repair.
        static string FakeOwnInstallKey(string self)
        {
            string root = @"Software\IPbindTest\child-" + Guid.NewGuid().ToString("N");
            string dir = Path.GetDirectoryName(Path.GetFullPath(self));
            foreach (string id in new string[] { "{A42A329A-EDE5-4D63-B2C7-92947FE79E14}", "{3E0BECC0-9CDB-47D6-BFFB-5A6B0DEEFC27}" })
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(root + "\\" + id + "_is1"))
                {
                    k.SetValue("InstallLocation", dir + "\\");
                    k.SetValue("UninstallString", "\"" + Path.Combine(dir, "unins000.exe") + "\"");
                }
            IPbind.InstalledVersionSync.UninstallKeyRootOverride = root;
            return root;
        }

        static void DropFakeKey(string root)
        {
            IPbind.InstalledVersionSync.UninstallKeyRootOverride = null;
            try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(root); } catch { }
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
                    string fakeKey = FakeOwnInstallKey(self);
                    // The hang cases use a short deadline so the child finishes quickly;
                    // the parent checks the real default separately.
                    IPbind.UpdateChecker.RefreshDownloadTimeout = TimeSpan.FromSeconds(2);
                    if (kind == "realhang")
                    {
                        IPbind.UpdateChecker.RequestForTest = delegate(string url)
                        {
                            File.AppendAllText(Path.Combine(dir, "download-calls.txt"), url + Environment.NewLine);
                            Thread.Sleep(Timeout.Infinite);
                            return null;
                        };
                    }
                    else if (kind == "hangbody")
                    {
                        IPbind.UpdateChecker.RequestForTest = delegate(string url)
                        {
                            File.AppendAllText(Path.Combine(dir, "download-calls.txt"), url + Environment.NewLine);
                            HttpResponseMessage ok = new HttpResponseMessage(HttpStatusCode.OK);
                            ok.Content = new StreamContent(new SilentStream());
                            return ok;
                        };
                    }
                    else if (kind == "hang")
                    {
                        IPbind.UpdateChecker.RefreshDownloader = delegate(string v, string d, out string h)
                        {
                            File.AppendAllText(Path.Combine(dir, "download-calls.txt"), v + Environment.NewLine);
                            h = "";
                            Thread.Sleep(Timeout.Infinite);
                            return null;
                        };
                    }
                    else if (kind.StartsWith("real"))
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
                    DropFakeKey(fakeKey);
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

                // N1: the repair has its own short deadline and a timeout is transient.
                Expect(IPbind.UpdateChecker.RefreshDownloadTimeout >= TimeSpan.FromSeconds(15)
                    && IPbind.UpdateChecker.RefreshDownloadTimeout <= TimeSpan.FromSeconds(30),
                    channel + " repair deadline is 15 to 30 s (is " + IPbind.UpdateChecker.RefreshDownloadTimeout.TotalSeconds + " s)");
                foreach (string kind in new string[] { "hang", "realhang", "hangbody" })
                {
                    if (File.Exists(marker)) File.Delete(marker);
                    if (File.Exists(retry)) File.Delete(retry);

                    ok = RunChild(work, exe, kind);
                    calls++;
                    Expect(ok, channel + " " + kind + ": a hung repair does not freeze the launch (main window reached in " + lastSecs.ToString("0.0") + " s)");
                    Expect(lastSecs < 15, channel + " " + kind + ": the launch took under 15 s (" + lastSecs.ToString("0.0") + " s)");
                    Expect(Calls(work) == calls, channel + " " + kind + ": the repair was tried once (calls=" + Calls(work) + ")");
                    Expect(!File.Exists(marker), channel + " " + kind + ": a timeout is not final (no stop-retrying marker)");
                    string r = File.Exists(retry) ? File.ReadAllText(retry).Trim() : "(missing)";
                    Expect(r.StartsWith(ver + "|", StringComparison.Ordinal) && r.EndsWith("|1", StringComparison.Ordinal),
                        channel + " " + kind + ": retry stamp with failure count 1 (got " + r + ")");

                    ok = RunChild(work, exe, kind);
                    Expect(ok && Calls(work) == calls, channel + " " + kind + ": a second launch inside the backoff does not hang again (calls=" + Calls(work) + ", " + lastSecs.ToString("0.0") + " s)");

                    File.WriteAllText(retry, ver + "|" + DateTime.UtcNow.AddHours(-2).ToString("o"));
                    ok = RunChild(work, exe, kind);
                    calls++;
                    Expect(ok && Calls(work) == calls && lastSecs < 15, channel + " " + kind + ": a later launch retries and again returns within the deadline (calls=" + Calls(work) + ", " + lastSecs.ToString("0.0") + " s)");
                    r = File.Exists(retry) ? File.ReadAllText(retry).Trim() : "(missing)";
                    Expect(r.EndsWith("|2", StringComparison.Ordinal), channel + " " + kind + ": the failure count went to 2 (got " + r + ")");
                }

                // N1: the wait grows with repeated failures (retried, just less often).
                object[][] waits = new object[][] {
                    new object[] { 2, 3, false }, new object[] { 7, 3, true },
                    new object[] { 5, 4, false }, new object[] { 23, 5, false }, new object[] { 25, 5, true } };
                foreach (object[] w in waits)
                {
                    if (File.Exists(marker)) File.Delete(marker);
                    File.WriteAllText(retry, ver + "|" + DateTime.UtcNow.AddHours(-(int)w[0]).ToString("o") + "|" + (int)w[1]);
                    ok = RunChild(work, exe, "offline");
                    bool tried = Calls(work) == calls + 1;
                    if (tried) calls++;
                    Expect(ok && tried == (bool)w[2], channel + " failures=" + w[1] + " last attempt " + w[0] + " h ago: "
                        + ((bool)w[2] ? "retried" : "skipped") + " (calls=" + Calls(work) + ")");
                }
                File.WriteAllText(retry, ver + "|" + DateTime.UtcNow.AddHours(-2).ToString("o") + "|2");
                ok = RunChild(work, exe, "offline");
                calls++;
                string r2 = File.Exists(retry) ? File.ReadAllText(retry).Trim() : "(missing)";
                Expect(ok && Calls(work) == calls && r2.EndsWith("|3", StringComparison.Ordinal), channel + " failures=2, another failure: count goes to 3 (got " + r2 + ")");

                // N1: the normal update download is NOT given the repair deadline, and the
                // shared HttpClient keeps its 15 minute timeout.
                {
                    Type checker = typeof(IPbind.UpdateChecker);
                    HttpClient shared = (HttpClient)checker.GetField("Http", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
                    Expect(shared.Timeout == TimeSpan.FromMinutes(15), channel + " shared HttpClient timeout is still 15 min (is " + shared.Timeout + ")");

                    MethodInfo dl = checker.GetMethod("DownloadVerifiedInstaller", BindingFlags.NonPublic | BindingFlags.Static);
                    ParameterInfo[] dlp = dl.GetParameters();
                    object[] callArgs = new object[dlp.Length];
                    callArgs[0] = "2.3.1"; callArgs[1] = work;
                    for (int pi = 3; pi < dlp.Length; pi++)
                        callArgs[pi] = dlp[pi].ParameterType.IsValueType ? Activator.CreateInstance(dlp[pi].ParameterType) : null;
                    IPbind.UpdateChecker.RefreshDownloadTimeout = TimeSpan.FromSeconds(1);
                    IPbind.UpdateChecker.RequestForTest = delegate(string url)
                    {
                        Thread.Sleep(3500);
                        return new HttpResponseMessage(HttpStatusCode.NotFound);
                    };
                    Stopwatch clock = Stopwatch.StartNew();
                    string outcome;
                    try { dl.Invoke(null, callArgs); outcome = "no exception"; }
                    catch (TargetInvocationException tie) { outcome = tie.InnerException.GetType().Name; }
                    double took = clock.Elapsed.TotalSeconds;
                    IPbind.UpdateChecker.RequestForTest = null;
                    IPbind.UpdateChecker.RefreshDownloadTimeout = TimeSpan.FromSeconds(30);
                    Expect(outcome == "DownloadStatusException" && took >= 3.0,
                        channel + " normal download ignores the repair deadline: a 3.5 s answer was waited for (" + outcome + " after " + took.ToString("0.0") + " s)");
                }

                // N4: the repair limit is a STALL limit. Real download code (checksum, then the
                // installer body) over a paced fake server; 1.5 s limit, 60 s overall cap
                // unless a case sets its own.
                {
                    Type checker = typeof(IPbind.UpdateChecker);
                    BindingFlags any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
                    MethodInfo dfr = checker.GetMethod("DownloadForRefresh", any);
                    FieldInfo capField = checker.GetField("RefreshTotalTimeout", any);
                    Expect(capField != null, channel + " the repair has an overall cap (RefreshTotalTimeout exists)");
                    TimeSpan defaultCap = capField != null ? (TimeSpan)capField.GetValue(null) : TimeSpan.Zero;
                    byte[] payload = new byte[64 * 1024];
                    new Random(7).NextBytes(payload);
                    string hex;
                    using (SHA256 sha = SHA256.Create()) hex = BitConverter.ToString(sha.ComputeHash(payload)).Replace("-", "");
                    string slowDir = Path.Combine(work, "slow");
                    Directory.CreateDirectory(slowDir);

                    for (int c = 0; c < 3; c++)
                    {
                        string name = c == 0 ? "slow-but-progressing" : c == 1 ? "stalled" : "endless trickle";
                        IPbind.UpdateChecker.RefreshDownloadTimeout = TimeSpan.FromSeconds(1.5);
                        if (capField != null) capField.SetValue(null, TimeSpan.FromSeconds(c == 2 ? 3 : 60));
                        IPbind.UpdateChecker.RequestForTest = delegate(string url)
                        {
                            HttpResponseMessage resp = new HttpResponseMessage(HttpStatusCode.OK);
                            if (url.IndexOf(".sha256", StringComparison.Ordinal) >= 0)
                                resp.Content = new StringContent(hex + "  IPbind-Installer.exe\n");
                            else
                                resp.Content = new StreamContent(c == 0 ? new PacedStream(payload, 4096, 350, -1, false)
                                    : c == 1 ? new PacedStream(payload, 4096, 350, 3, false)
                                    : new PacedStream(payload, 4096, 300, -1, true));
                            return resp;
                        };
                        object[] a = new object[] { slowDir, null };
                        Stopwatch clock = Stopwatch.StartNew();
                        string outcome = ""; string file = null;
                        // Wall limit so a mutant that drops the overall cap (an
                        // endless trickle never stalls) still ends, as a failure.
                        // A Thread (not a Task) so a late throw cannot take down
                        // the process as an unobserved task exception.
                        Thread invoke = new Thread(delegate()
                        {
                            try { file = (string)dfr.Invoke(null, a); outcome = "finished"; }
                            catch (TargetInvocationException tie)
                            { outcome = tie.InnerException != null ? tie.InnerException.GetType().Name : "TargetInvocationException"; }
                            catch (Exception ex) { outcome = ex.GetType().Name; }
                        });
                        invoke.IsBackground = true;
                        invoke.Start();
                        if (!invoke.Join(8000) && outcome.Length == 0)
                            outcome = "TimeoutException";
                        double took = clock.Elapsed.TotalSeconds;
                        IPbind.UpdateChecker.RequestForTest = null;
                        string got = "";
                        if (file != null)
                        {
                            using (SHA256 sha = SHA256.Create()) got = BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(file))).Replace("-", "");
                            try { File.Delete(file); } catch { }
                        }
                        string t = took.ToString("0.0");
                        if (c == 0)
                            Expect(outcome == "finished" && took >= 3.0 && got == hex && (string)a[1] == hex.ToUpperInvariant(),
                                channel + " " + name + ": a 5.6 s download with a 1.5 s limit finishes, hash ok (" + outcome + " after " + t + " s)");
                        else if (c == 1)
                            Expect(outcome == "TimeoutException" && took >= 2.2 && took <= 5.0,
                                channel + " " + name + ": cut off about 1.5 s after the last byte, not after the first 1.5 s (" + outcome + " after " + t + " s)");
                        else
                            Expect(outcome == "TimeoutException" && took >= 2.7 && took <= 6.0,
                                channel + " " + name + ": a trickle that never ends is stopped by the overall cap (" + outcome + " after " + t + " s)");
                    }
                    IPbind.UpdateChecker.RefreshDownloadTimeout = TimeSpan.FromSeconds(30);
                    if (capField != null) capField.SetValue(null, defaultCap);
                    // 2.3.160 (N7): the buttonless "Finishing update" window can be held
                    // for at most the cap, so the default must be 1 to 2 minutes.
                    Expect(IPbind.UpdateChecker.RefreshDownloadTimeout == TimeSpan.FromSeconds(30)
                        && defaultCap >= TimeSpan.FromMinutes(1) && defaultCap <= TimeSpan.FromMinutes(2),
                        channel + " defaults: 30 s stall limit, overall cap 1 to 2 min (" + defaultCap.TotalSeconds + " s)");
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
            try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\IPbindTest"); } catch { }   // killed children
            Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAIL");
            return fails == 0 ? 0 : 1;
        }
    }
}
