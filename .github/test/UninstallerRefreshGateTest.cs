// 2.3.156 (gilfoyle M2 + L3): the first-launch uninstaller refresh downloads
// this version's installer from GitHub with no user action. Two rules:
//  M2: with update-check.txt = "manual" (launch check off) it does not run at
//      all, so the privacy page's "no network calls on its own" stays true.
//  L3: after one failed download it is not retried for the same version (no
//      "Finishing the IPbind update..." flash and GitHub request every launch).
//      A different version tries again.
// Each case runs the real startup sequence (Program.Run) in a child process
// from a folder that looks installer-managed (unins000.exe beside the exe, no
// matching uninstall key), with the download replaced by one that counts the
// call and fails with a 404. Compiled for Beta and prod by
// run-apply-safety-tests.ps1.
using System;
using System.Diagnostics;
using System.IO;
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

        static bool RunChild(string work, string exe)
        {
            string reached = Path.Combine(work, "main-window-reached.txt");
            if (File.Exists(reached)) File.Delete(reached);
            ProcessStartInfo psi = new ProcessStartInfo(exe, "--child \"" + work + "\"");
            psi.UseShellExecute = false;
            psi.WorkingDirectory = work;
            using (Process p = Process.Start(psi))
            {
                if (!p.WaitForExit(60000)) { try { p.Kill(); } catch { } return false; }
                return p.ExitCode == 0 && File.Exists(reached);
            }
        }

        [STAThread]
        static int Main(string[] args)
        {
            string self = System.Reflection.Assembly.GetExecutingAssembly().Location;
            if (args.Length > 1 && args[0] == "--child")
            {
                string dir = args[1];
                try
                {
                    IPbind.DebugLog.SetLogDirectoryForTest(Path.Combine(dir, "logs"));
                    IPbind.UpdateChecker.SettingsDirOverride = Path.Combine(dir, "settings");
                    IPbind.UpdateChecker.RefreshDownloader = delegate(string v, string d, out string h)
                    {
                        File.AppendAllText(Path.Combine(dir, "download-calls.txt"), v + Environment.NewLine);
                        h = "";
                        throw new HttpRequestException("Response status code does not indicate success: 404 (Not Found).");
                    };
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

            string work = Path.Combine(Path.GetTempPath(), "ipbind-refresh-gate-" + Guid.NewGuid().ToString("N"));
            string settings = Path.Combine(work, "settings");
            Directory.CreateDirectory(settings);
            try
            {
                string exe = Path.Combine(work, "refresh-gate-child.exe");
                File.Copy(self, exe, true);
                File.WriteAllText(Path.Combine(work, "unins000.exe"), "stand-in uninstaller");
                string mode = Path.Combine(settings, "update-check.txt");
                string marker = Path.Combine(settings, IPbind.UpdateChecker.RefreshFailedFileName);

                // M2: launch check off -> no download at all.
                File.WriteAllText(mode, "manual");
                bool ok = RunChild(work, exe);
                Expect(ok, "manual: startup reaches the main window");
                Expect(Calls(work) == 0, "manual: no refresh download (calls=" + Calls(work) + ")");
                Expect(!File.Exists(marker), "manual: no failure marker written");

                // Launch check on (auto) -> tried once, fails, marker holds this version.
                File.WriteAllText(mode, "auto");
                ok = RunChild(work, exe);
                Expect(ok, "auto: startup reaches the main window after a failed refresh");
                Expect(Calls(work) == 1, "auto: the refresh download was tried once (calls=" + Calls(work) + ")");
                string m = File.Exists(marker) ? File.ReadAllText(marker).Trim() : "(missing)";
                Expect(m == IPbind.BuildInfo.Version, "auto: failure marker holds " + IPbind.BuildInfo.Version + " (got " + m + ")");

                // L3: same version -> not retried.
                ok = RunChild(work, exe);
                Expect(ok, "second launch: startup reaches the main window");
                Expect(Calls(work) == 1, "second launch: no retry for the same version (calls=" + Calls(work) + ")");

                // A marker for another version does not block this one.
                File.WriteAllText(marker, "2.3.1");
                ok = RunChild(work, exe);
                Expect(ok, "other-version marker: startup reaches the main window");
                Expect(Calls(work) == 2, "other-version marker: this version tries again (calls=" + Calls(work) + ")");

                // No update-check.txt at all (portable-style) behaves like auto.
                File.Delete(mode);
                File.Delete(marker);
                ok = RunChild(work, exe);
                Expect(ok && Calls(work) == 3, "no update-check.txt: the refresh runs like auto (calls=" + Calls(work) + ")");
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
