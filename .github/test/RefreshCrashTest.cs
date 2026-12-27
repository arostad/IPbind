// 2.3.154 (Andy, Dec 2 2026): the launch crashed when the first-launch
// "uninstaller refresh" download failed. Program.Main ran
// UpdateChecker.TryStartUninstallerRefresh() BEFORE
// Application.SetCompatibleTextRenderingDefault(false). The refresh shows a
// "Finishing the IPbind update..." window first, so when the download then
// failed and returned false, Main went on to SetCompatibleTextRenderingDefault,
// which throws "SetCompatibleTextRenderingDefault must be called before the
// first IWin32Window object is created in the application." and killed the app.
//
// This test runs the real startup sequence (Program.Run) in a child process (the
// call can only be made once per process) from a folder that looks installer-
// managed (an unins000.exe beside the exe, and since 2.3.163 R3 a test-only uninstall key with an old UninstallString), with the
// installer download replaced by one that fails. Expected: the child reaches the
// main window step, exits 0, and (Beta, which logs) the log has a WARN for the
// failed refresh. Compiled for Beta and prod by run-apply-safety-tests.ps1.
using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading;

namespace IPbindTest
{
    static class RefreshCrashTest
    {
        static int fails;

        static void Expect(bool ok, string what)
        {
            Console.WriteLine((ok ? "PASS " : "FAIL ") + what);
            if (!ok) fails++;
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
            if (args.Length > 1 && args[0] == "--child")
            {
                string dir = args[1];
                try
                {
                    IPbind.DebugLog.SetLogDirectoryForTest(Path.Combine(dir, "logs"));
                    // 2.3.156: the refresh obeys update-check.txt and a failure
                    // marker in the settings folder. Use an empty private folder
                    // (launch check on) so CI's real "manual" file can't skip it.
                    IPbind.UpdateChecker.SettingsDirOverride = Path.Combine(dir, "settings");
                    string fakeKey = FakeOwnInstallKey(self);
                    IPbind.UpdateChecker.RefreshDownloader = delegate(string v, string d, out string h)
                    {
                        File.WriteAllText(Path.Combine(dir, "download-tried.txt"), "ok");
                        h = "";
                        throw new HttpRequestException("Response status code does not indicate success: 404 (Not Found).");
                    };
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

            string work = TestScratch.Create("refresh");
            Directory.CreateDirectory(work);
            try
            {
                string exe = Path.Combine(work, "refresh-child.exe");
                File.Copy(self, exe, true);
                File.WriteAllText(Path.Combine(work, "unins000.exe"), "stand-in uninstaller");
                ProcessStartInfo psi = new ProcessStartInfo(exe, "--child \"" + work + "\"");
                psi.UseShellExecute = false;
                psi.WorkingDirectory = work;
                int code;
                using (Process p = Process.Start(psi))
                {
                    if (!p.WaitForExit(60000)) { try { p.Kill(); } catch { } code = -1; }
                    else code = p.ExitCode;
                }
                string crash = Path.Combine(work, "child-crash.txt");
                Expect(!File.Exists(crash), "a failed uninstaller-refresh download does not crash startup"
                    + (File.Exists(crash) ? " (got: " + File.ReadAllText(crash) + ")" : ""));
                Expect(File.Exists(Path.Combine(work, "main-window-reached.txt")),
                    "startup goes on to the main window after the refresh fails");
                Expect(code == 0, "the child exits cleanly (exit code " + code + ")");
                Expect(File.Exists(Path.Combine(work, "download-tried.txt")),
                    "the refresh really ran and its download failed (not skipped)");
                if (IPbind.BuildInfo.IsBeta)
                {
                    string logs = Path.Combine(work, "logs");
                    string text = "";
                    if (Directory.Exists(logs))
                        foreach (string f in Directory.GetFiles(logs, "*.log"))
                            text += File.ReadAllText(f);
                    bool warn = false;
                    foreach (string line in text.Split('\n'))
                        if (line.Contains(" WARN ") && line.Contains("uninstaller refresh")) warn = true;
                    Expect(warn, "the failed refresh is logged as a WARN");
                }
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
