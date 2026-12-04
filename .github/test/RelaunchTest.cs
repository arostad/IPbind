// 2.3.153 (Andy, Dec 1 2026): after an installer update the helper must restart
// the app. It checked and started IPbind.exe, but the Beta installs
// "IPbind Beta.exe", so a Beta update installed, wrote update-error.txt
// ("The updated executable is missing.") and never restarted.
//
// This test runs the real helper (UpdateChecker.TryRunApplyUpdate with
// --apply-installer-update) against a stand-in installer: this same test exe.
// Started with /VERYSILENT it copies itself into /DIR= under the channel's exe
// name, like Inno does. Started with --cleanup-update-helper (what the helper
// passes when it restarts the app) it writes relaunched.txt next to itself.
// Compiled twice by run-apply-safety-tests.ps1: Beta (expects
// "IPbind Beta.exe") and prod (expects "IPbind.exe", unchanged behavior).
using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;

namespace IPbindTest
{
    static class RelaunchTest
    {
        static int fails;

        static void Expect(bool ok, string what)
        {
            Console.WriteLine((ok ? "PASS " : "FAIL ") + what);
            if (!ok) fails++;
        }

        static string ExpectedExeName()
        {
            return IPbind.BuildInfo.IsBeta ? "IPbind Beta.exe" : "IPbind.exe";
        }

        static string Sha256(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream fs = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "");
        }

        [STAThread]
        static int Main(string[] args)
        {
            string self = System.Reflection.Assembly.GetExecutingAssembly().Location;
            if (args.Length > 0 && string.Equals(args[0], "/VERYSILENT", StringComparison.OrdinalIgnoreCase))
            {
                // Stand-in installer.
                foreach (string a in args)
                    if (a.StartsWith("/DIR=", StringComparison.OrdinalIgnoreCase))
                    {
                        string dir = a.Substring(5).Trim('"');
                        Directory.CreateDirectory(dir);
                        File.Copy(self, Path.Combine(dir, ExpectedExeName()), true);
                        return 0;
                    }
                return 2;
            }
            if (args.Length > 0 && args[0] == "--cleanup-update-helper")
            {
                // Stand-in for the restarted app.
                File.WriteAllText(Path.Combine(Path.GetDirectoryName(self), "relaunched.txt"), "relaunched");
                return 0;
            }

            string work = TestScratch.Create("relaunch");
            string inst = Path.Combine(work, "inst");
            Directory.CreateDirectory(inst);
            try
            {
                // 2.3.163 (item 9): the helper only takes an updater-made name in the install folder, from an
                // updater-made helper copy, and (this stand-in is unsigned) only with the test flag.
                IPbind.UpdateChecker.HelperPathForChecks = Path.Combine(work, ".IPbind-update-helper-" + Guid.NewGuid().ToString("N") + ".exe");
                Environment.SetEnvironmentVariable("IPBIND_TEST_ALLOW_UNSIGNED_UPDATE", "1");
                string pending = Path.Combine(inst, "IPbind-Installer-v2.3.163b-beta.exe." + Guid.NewGuid().ToString("N") + ".new");
                File.Copy(self, pending, true);
                string hash = Sha256(pending);
                bool handled = IPbind.UpdateChecker.TryRunApplyUpdate(
                    new string[] { "--apply-installer-update", pending, inst, hash, "999999" });
                Expect(handled, "helper handled --apply-installer-update");
                string target = Path.Combine(inst, ExpectedExeName());
                Expect(File.Exists(target), "the stand-in installer put " + ExpectedExeName() + " in the install folder");
                string err = Path.Combine(inst, "update-error.txt");
                Expect(!File.Exists(err), "no update-error.txt after the update"
                    + (File.Exists(err) ? " (got: " + File.ReadAllText(err).Trim() + ")" : ""));
                string marker = Path.Combine(inst, "relaunched.txt");
                for (int i = 0; i < 100 && !File.Exists(marker); i++) Thread.Sleep(100);
                Expect(File.Exists(marker), "the helper restarted " + ExpectedExeName() + " ("
                    + (IPbind.BuildInfo.IsBeta ? "Beta" : "prod") + ")");
                Expect(!File.Exists(Path.Combine(inst, IPbind.BuildInfo.IsBeta ? "IPbind.exe" : "IPbind Beta.exe")),
                    "nothing was written under the other channel's exe name");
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
