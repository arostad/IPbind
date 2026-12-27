// 2.3.163 (security item 9): the elevated update helper only accepts what the
// updater itself creates, and only a file validly signed by "CN=Andrew Rostad".
// Covers the three rules (a name and place of the staged file, b the helper's own
// name, c Authenticode signer) plus the cleanup rule (d). The end-to-end part runs
// the real helper (TryRunApplyUpdate) against a stand-in installer (this exe) with a
// pending file whose hash MATCHES the argv hash, so only the signature can stop it.
using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;

namespace IPbindTest
{
    static class UpdateHelperHardeningTest
    {
        static int fails;
        static void Expect(bool ok, string what)
        {
            Console.WriteLine((ok ? "PASS " : "FAIL ") + what);
            if (!ok) fails++;
        }
        static string ExpectedExeName() { return IPbind.BuildInfo.IsBeta ? "IPbind Beta.exe" : "IPbind.exe"; }
        static string Sha256(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream fs = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "");
        }
        static string Hex32() { return Guid.NewGuid().ToString("N"); }
        // The relaunched stand-in app may still be exiting; wait for it to let go of the file.
        static void CopyRetry(string from, string to)
        {
            for (int i = 0; ; i++)
            {
                try { File.Copy(from, to, true); return; }
                catch (IOException) { if (i >= 40) throw; Thread.Sleep(250); }
            }
        }
        static bool Throws(Action a, string part)
        {
            try { a(); return false; }
            catch (InvalidOperationException ex) { return part == null || ex.Message.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0; }
            catch { return false; }
        }

        [STAThread]
        static int Main(string[] args)
        {
            string self = System.Reflection.Assembly.GetExecutingAssembly().Location;
            if (args.Length > 0 && string.Equals(args[0], "/VERYSILENT", StringComparison.OrdinalIgnoreCase))
            {
                foreach (string a in args)
                    if (a.StartsWith("/DIR=", StringComparison.OrdinalIgnoreCase))
                    {
                        string dir = a.Substring(5).Trim('"');
                        Directory.CreateDirectory(dir);
                        File.WriteAllText(Path.Combine(dir, "ran.txt"), "the stand-in installer ran");
                        // A just-written exe can be held for a moment by a virus scanner; retry like Inno does.
                        for (int attempt = 0; ; attempt++)
                        {
                            try { File.Copy(self, Path.Combine(dir, ExpectedExeName()), true); break; }
                            catch { if (attempt >= 20) return 3; Thread.Sleep(250); }
                        }
                        return 0;
                    }
                return 2;
            }
            if (args.Length > 0 && args[0] == "--cleanup-update-helper")
            {
                File.WriteAllText(Path.Combine(Path.GetDirectoryName(self), "relaunched.txt"), "relaunched");
                return 0;
            }

            Environment.SetEnvironmentVariable("IPBIND_TEST_ALLOW_UNSIGNED_UPDATE", null);
            string work = TestScratch.Create("helperhard");
            string inst = Path.Combine(work, "inst");
            Directory.CreateDirectory(inst);
            string helper = Path.Combine(work, ".IPbind-update-helper-" + Hex32() + ".exe");
            string good = "IPbind-Installer-v2.3.163b-beta.exe." + Hex32() + ".new";
            try
            {
                IPbind.UpdateChecker.HelperPathForChecks = helper;
                string localDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), IPbind.BuildInfo.AppName);

                // (a) name and place of the staged file, (b) the helper's own name
                Expect(!Throws(delegate { IPbind.UpdateChecker.CheckHelperArguments(Path.Combine(inst, good), inst, null, true); }, null),
                    "a: an updater-made installer file in the install folder is accepted");
                Expect(!Throws(delegate { IPbind.UpdateChecker.CheckHelperArguments(Path.Combine(inst, "IPbind.exe." + Hex32() + ".new"), inst, "IPbind.exe", false); }, null),
                    "a: an updater-made exe file with target IPbind.exe is accepted");
                Expect(!Throws(delegate { IPbind.UpdateChecker.CheckHelperArguments(Path.Combine(localDir, good), inst, null, true); }, null),
                    "a: the local update folder is accepted too");
                Expect(Throws(delegate { IPbind.UpdateChecker.CheckHelperArguments(Path.Combine(inst, "pending-setup.exe"), inst, null, true); }, "file name"),
                    "a: a file name the updater never makes is refused");
                Expect(Throws(delegate { IPbind.UpdateChecker.CheckHelperArguments(Path.Combine(inst, "IPbind-Installer-evil.exe"), inst, null, true); }, "file name"),
                    "a: an installer-looking name that is not <name>.<32 hex>.new is refused");
                Expect(Throws(delegate { IPbind.UpdateChecker.CheckHelperArguments(Path.Combine(inst, "IPbind.exe.notahexguid.new"), inst, "IPbind.exe", false); }, "file name"),
                    "a: an exe-looking name without the 32-hex staging id is refused");                Expect(Throws(delegate { IPbind.UpdateChecker.CheckHelperArguments(Path.Combine(work, good), inst, null, true); }, "folder"),
                    "a: a well-named file in some other folder is refused");
                Expect(Throws(delegate { IPbind.UpdateChecker.CheckHelperArguments(Path.Combine(inst, "IPbind.exe." + Hex32() + ".new"), inst, "evil.exe", false); }, "target"),
                    "a: an exe-update target that is not IPbind.exe / IPbind Beta.exe is refused");
                Expect(Throws(delegate { IPbind.UpdateChecker.CheckHelperArguments(Path.Combine(inst, good), inst, "IPbind.exe", false); }, "file name"),
                    "a: an installer file given to the exe update (kind mismatch) is refused");
                IPbind.UpdateChecker.HelperPathForChecks = Path.Combine(work, "IPbind.exe");
                Expect(Throws(delegate { IPbind.UpdateChecker.CheckHelperArguments(Path.Combine(inst, good), inst, null, true); }, "helper"),
                    "b: a helper that is not the updater's own copy is refused");
                IPbind.UpdateChecker.HelperPathForChecks = helper;

                // H1: Portable and renamed copies. On the exe-update path the target must be an
                // existing .exe in the helper's own folder whose current file is signed by Andrew
                // Rostad (the seam stands in for the signature; the real check is used where noted).
                string instHelper = Path.Combine(inst, ".IPbind-update-helper-" + Hex32() + ".exe");
                Func<string, string> signedOk = delegate(string sp0) { return null; };
                Func<string, string> notSigned = delegate(string sp0) { return "its signature is missing or not valid (test)"; };
                foreach (string tn in new string[] { "IPbind-Portable-beta.exe", "IPbind-Portable.exe", "IPbind-Portable (1).exe", "my renamed ipbind.exe" })
                {
                    string tname = tn;
                    File.WriteAllText(Path.Combine(inst, tname), "stand-in portable");
                    IPbind.UpdateChecker.HelperPathForChecks = instHelper;
                    IPbind.UpdateChecker.TargetSignatureCheckForTests = signedOk;
                    Expect(!Throws(delegate { IPbind.UpdateChecker.CheckHelperArguments(Path.Combine(inst, "IPbind.exe." + Hex32() + ".new"), inst, tname, false); }, null),
                        "h1: a signed portable/renamed target '" + tname + "' in the helper's folder is accepted");
                }
                File.WriteAllText(Path.Combine(work, "IPbind-Portable.exe"), "stand-in outside the folder");
                File.WriteAllText(Path.Combine(inst, "IPbind-Portable.txt"), "not an exe");
                IPbind.UpdateChecker.HelperPathForChecks = instHelper;
                IPbind.UpdateChecker.TargetSignatureCheckForTests = notSigned;
                Expect(Throws(delegate { IPbind.UpdateChecker.CheckHelperArguments(Path.Combine(inst, "IPbind.exe." + Hex32() + ".new"), inst, "IPbind-Portable.exe", false); }, "target"),
                    "h1: an existing .exe target that is NOT signed by Andrew Rostad is refused");
                IPbind.UpdateChecker.TargetSignatureCheckForTests = signedOk;
                Expect(Throws(delegate { IPbind.UpdateChecker.CheckHelperArguments(Path.Combine(inst, "IPbind.exe." + Hex32() + ".new"), inst, "gone.exe", false); }, "target"),
                    "h1: a target that does not exist is refused");
                Expect(Throws(delegate { IPbind.UpdateChecker.CheckHelperArguments(Path.Combine(inst, "IPbind.exe." + Hex32() + ".new"), inst, "IPbind-Portable.txt", false); }, "target"),
                    "h1: a non-.exe target is refused");
                Expect(Throws(delegate { IPbind.UpdateChecker.CheckHelperArguments(Path.Combine(inst, "IPbind.exe." + Hex32() + ".new"), inst, @"..\IPbind-Portable.exe", false); }, "target"),
                    "h1: a target outside the helper's folder (..\\) is refused");
                IPbind.UpdateChecker.HelperPathForChecks = Path.Combine(work, ".IPbind-update-helper-" + Hex32() + ".exe");
                Expect(Throws(delegate { IPbind.UpdateChecker.CheckHelperArguments(Path.Combine(inst, "IPbind.exe." + Hex32() + ".new"), inst, "IPbind-Portable.exe", false); }, "target"),
                    "h1: a signed target in a folder other than the helper's own is refused");
                IPbind.UpdateChecker.HelperPathForChecks = instHelper;
                IPbind.UpdateChecker.TargetSignatureCheckForTests = null;
                Expect(Throws(delegate { IPbind.UpdateChecker.CheckHelperArguments(Path.Combine(inst, "IPbind.exe." + Hex32() + ".new"), inst, "IPbind-Portable.exe", false); }, "target"),
                    "h1: with the real signature check, an unsigned portable target is refused");
                IPbind.UpdateChecker.HelperPathForChecks = helper;

                // (d) cleanup only deletes the updater's own helper copy next to the running exe
                string running = Path.Combine(inst, ExpectedExeName());
                Expect(IPbind.UpdateChecker.IsHelperCleanupTarget(Path.Combine(inst, ".IPbind-update-helper-" + Hex32() + ".exe"), running),
                    "d: cleanup accepts .IPbind-update-helper-<32 hex>.exe in the running exe's folder");
                Expect(!IPbind.UpdateChecker.IsHelperCleanupTarget(Path.Combine(inst, ExpectedExeName()), running),
                    "d: cleanup refuses a file with any other name");
                Expect(!IPbind.UpdateChecker.IsHelperCleanupTarget(Path.Combine(work, ".IPbind-update-helper-" + Hex32() + ".exe"), running),
                    "d: cleanup refuses a well-named file in another folder");

                // (c) signature and signer
                string unsignedExe = Path.Combine(work, "unsigned.exe");
                File.Copy(self, unsignedExe, true);
                string p1 = IPbind.UpdateChecker.SignatureProblem(unsignedExe);
                Expect(p1 != null && p1.IndexOf("signature", StringComparison.OrdinalIgnoreCase) >= 0, "c: an unsigned exe is refused (" + p1 + ")");
                // A valid EMBEDDED signature from someone else must still be refused. Candidates:
                // Inno Setup's compiler (signed by its author) and Edge (Microsoft); first that verifies.
                string pf86 = Environment.GetEnvironmentVariable("ProgramFiles(x86)") ?? @"C:\Program Files (x86)";
                string[] others = new string[] {
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Inno Setup 6\ISCC.exe"),
                    Path.Combine(pf86, @"Inno Setup 6\ISCC.exe"),
                    Path.Combine(pf86, @"Microsoft\Edge\Application\msedge.exe") };
                string other = null;
                foreach (string c in others)
                    if (File.Exists(c) && IPbind.UpdateChecker.WinVerifyTrustFile(c) == 0) { other = c; break; }
                if (other != null)
                {
                    string p2 = IPbind.UpdateChecker.SignatureProblem(other);
                    Expect(p2 != null && p2.IndexOf("not signed by Andrew Rostad", StringComparison.Ordinal) >= 0,
                        "c: a VALID signature from someone else is refused (" + Path.GetFileName(other) + ": " + p2 + ")");
                }
                else Console.WriteLine("SKIP c: no validly signed third-party exe found");                string signedBeta = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    @"Programs\IPbind Beta\IPbind Beta.exe");
                if (File.Exists(signedBeta) && IPbind.UpdateChecker.WinVerifyTrustFile(signedBeta) == 0)
                {
                    string p3 = IPbind.UpdateChecker.SignatureProblem(signedBeta);
                    Expect(p3 == null, "c: a published, signed Beta exe is accepted (signed-to-signed updates keep working) (" + p3 + ")");
                }
                else Console.WriteLine("SKIP c: no signed installed Beta exe on this machine (the sign jobs in beta.yml and build.yml run this test on the signed release files via IPBIND_TEST_SIGNED_FILES)");
                // L3: the signer is the certificate's simple name, exactly.
                Expect(IPbind.UpdateChecker.IsRequiredSigner("Andrew Rostad"), "l3: the simple name 'Andrew Rostad' is the required signer");
                Expect(!IPbind.UpdateChecker.IsRequiredSigner("Andrew Rostad Holdings"), "l3: 'Andrew Rostad Holdings' is not the required signer");
                Expect(!IPbind.UpdateChecker.IsRequiredSigner("Not Andrew Rostad"), "l3: 'Not Andrew Rostad' is not the required signer");
                Expect(!IPbind.UpdateChecker.IsRequiredSigner("andrew rostad"), "l3: the match is case-sensitive");
                Expect(!IPbind.UpdateChecker.IsRequiredSigner(null) && !IPbind.UpdateChecker.IsRequiredSigner(""), "l3: an empty name is not the required signer");
                Expect(Throws(delegate { IPbind.UpdateChecker.RequireSignedUpdate(unsignedExe); }, "refused"),
                    "c: RequireSignedUpdate refuses an unsigned file when the test flag is off");
                Environment.SetEnvironmentVariable("IPBIND_TEST_ALLOW_UNSIGNED_UPDATE", "1");
                Expect(!Throws(delegate { IPbind.UpdateChecker.RequireSignedUpdate(unsignedExe); }, null),
                    "c: the test flag skips the check only for an unsigned build (this test exe)");
                Environment.SetEnvironmentVariable("IPBIND_TEST_ALLOW_UNSIGNED_UPDATE", null);

                // End to end through the real helper: tampered pending with a MATCHING hash.
                string pending = Path.Combine(inst, good);
                File.Copy(self, pending, true);
                string hash = Sha256(pending);
                bool handled = IPbind.UpdateChecker.TryRunApplyUpdate(
                    new string[] { "--apply-installer-update", pending, inst, hash, "999999" });
                Expect(handled, "e2e: helper handled the request");
                string err = Path.Combine(inst, "update-error.txt");
                Expect(File.Exists(err) && File.ReadAllText(err).IndexOf("refused", StringComparison.OrdinalIgnoreCase) >= 0,
                    "e2e tampered pending (hash matches argv): update-error.txt says it was refused"
                    + (File.Exists(err) ? " (" + File.ReadAllText(err).Trim() + ")" : " (no file)"));
                Expect(!File.Exists(Path.Combine(inst, "ran.txt")), "e2e tampered pending: the installer was NOT run");
                Expect(!File.Exists(Path.Combine(inst, ExpectedExeName())), "e2e tampered pending: nothing was installed");
                Expect(!File.Exists(pending), "e2e tampered pending: the staged file was deleted");

                // Same request with only the test flag on: it runs, so the signature check was the only blocker.
                try { File.Delete(err); } catch { }
                string pending2 = Path.Combine(inst, "IPbind-Installer-v2.3.163b-beta.exe." + Hex32() + ".new");
                File.Copy(self, pending2, true);
                Environment.SetEnvironmentVariable("IPBIND_TEST_ALLOW_UNSIGNED_UPDATE", "1");
                IPbind.UpdateChecker.TryRunApplyUpdate(
                    new string[] { "--apply-installer-update", pending2, inst, Sha256(pending2), "999999" });
                Environment.SetEnvironmentVariable("IPBIND_TEST_ALLOW_UNSIGNED_UPDATE", null);
                Expect(File.Exists(Path.Combine(inst, "ran.txt")) && !File.Exists(err),
                    "e2e same request with the test flag: the installer ran (control)"
                    + (File.Exists(err) ? " (" + File.ReadAllText(err).Trim() + ")" : ""));
                for (int i = 0; i < 50 && !File.Exists(Path.Combine(inst, "relaunched.txt")); i++) Thread.Sleep(100);
                // (a) end to end, test flag ON (so the signature cannot be what stops it):
                // a well-named file in the wrong folder must not run.
                try { File.Delete(Path.Combine(inst, "ran.txt")); File.Delete(err); File.Delete(Path.Combine(inst, "relaunched.txt")); } catch { }
                string stray = Path.Combine(work, "IPbind-Installer-v2.3.163b-beta.exe." + Hex32() + ".new");
                File.Copy(self, stray, true);
                Environment.SetEnvironmentVariable("IPBIND_TEST_ALLOW_UNSIGNED_UPDATE", "1");
                IPbind.UpdateChecker.TryRunApplyUpdate(
                    new string[] { "--apply-installer-update", stray, inst, Sha256(stray), "999999" });
                Expect(!File.Exists(Path.Combine(inst, "ran.txt")) && File.Exists(err),
                    "e2e staged file in the wrong folder (flag on): the installer was NOT run");

                // Exe update path: a tampered pending with a matching hash must not replace the target.
                string target = Path.Combine(inst, ExpectedExeName());
                CopyRetry(self, target);
                string targetHash = Sha256(target);
                Environment.SetEnvironmentVariable("IPBIND_TEST_ALLOW_UNSIGNED_UPDATE", null);
                string pendingExe = Path.Combine(inst, "IPbind.exe." + Hex32() + ".new");
                File.Copy(self, pendingExe, true);
                using (FileStream fs = new FileStream(pendingExe, FileMode.Append)) { byte[] junk = new byte[] { 1, 2, 3, 4 }; fs.Write(junk, 0, junk.Length); }
                IPbind.UpdateChecker.TryRunApplyUpdate(
                    new string[] { "--apply-update", pendingExe, target, Sha256(pendingExe), "999999" });
                Expect(Sha256(target) == targetHash, "e2e exe update, tampered pending with a matching hash: the target is unchanged");
                Expect(!File.Exists(pendingExe), "e2e exe update, tampered pending: the staged file was deleted");

                // paul blart High (prod PR #81): a REFUSED update must not launch the target.
                // The helper used to start target whenever it existed, even after the update
                // was refused, so a caller could get an unsigned exe started by the elevated helper.
                // The stand-in target (this unsigned test exe) writes relaunched.txt next to
                // itself when it is started with --cleanup-update-helper.
                string rlDir = Path.Combine(work, "refused-relaunch");
                Directory.CreateDirectory(rlDir);
                string rlMarker = Path.Combine(rlDir, "relaunched.txt");
                string rlErr = Path.Combine(rlDir, "update-error.txt");
                IPbind.UpdateChecker.HelperPathForChecks = Path.Combine(rlDir, ".IPbind-update-helper-" + Hex32() + ".exe");
                Environment.SetEnvironmentVariable("IPBIND_TEST_ALLOW_UNSIGNED_UPDATE", null);
                // (1) exe update: unsigned pending, unsigned target named like the installed exe.
                string rlTarget = Path.Combine(rlDir, ExpectedExeName());
                CopyRetry(self, rlTarget);
                string rlPending = Path.Combine(rlDir, "IPbind.exe." + Hex32() + ".new");
                File.Copy(self, rlPending, true);
                IPbind.UpdateChecker.TryRunApplyUpdate(
                    new string[] { "--apply-update", rlPending, rlTarget, Sha256(rlPending), "999999" });
                for (int i = 0; i < 30 && !File.Exists(rlMarker); i++) Thread.Sleep(100);
                Thread.Sleep(500);
                Expect(File.Exists(rlErr) && File.ReadAllText(rlErr).IndexOf("refused", StringComparison.OrdinalIgnoreCase) >= 0,
                    "e2e refused exe update (unsigned target, flag off): update-error.txt says it was refused"
                    + (File.Exists(rlErr) ? " (" + File.ReadAllText(rlErr).Trim() + ")" : " (no file)"));
                Expect(!File.Exists(rlMarker), "e2e refused exe update (unsigned target, flag off): the unsigned target was NOT launched");
                // (2) exe update whose target name is refused by CheckHelperArguments (evil.exe), flag off.
                try { File.Delete(rlMarker); File.Delete(rlErr); } catch { }
                string rlEvil = Path.Combine(rlDir, "evil.exe");
                CopyRetry(self, rlEvil);
                string rlPending2 = Path.Combine(rlDir, "IPbind.exe." + Hex32() + ".new");
                File.Copy(self, rlPending2, true);
                IPbind.UpdateChecker.TryRunApplyUpdate(
                    new string[] { "--apply-update", rlPending2, rlEvil, Sha256(rlPending2), "999999" });
                for (int i = 0; i < 30 && !File.Exists(rlMarker); i++) Thread.Sleep(100);
                Thread.Sleep(500);
                Expect(File.Exists(rlErr), "e2e refused exe update to evil.exe (flag off): update-error.txt was written");
                Expect(!File.Exists(rlMarker), "e2e refused exe update to evil.exe (flag off): the unsigned target was NOT launched");
                // (3) installer update refused (unsigned pending installer), unsigned installed exe present.
                try { File.Delete(rlMarker); File.Delete(rlErr); } catch { }
                string rlPending3 = Path.Combine(rlDir, "IPbind-Installer-v2.3.163b-beta.exe." + Hex32() + ".new");
                File.Copy(self, rlPending3, true);
                IPbind.UpdateChecker.TryRunApplyUpdate(
                    new string[] { "--apply-installer-update", rlPending3, rlDir, Sha256(rlPending3), "999999" });
                for (int i = 0; i < 30 && !File.Exists(rlMarker); i++) Thread.Sleep(100);
                Thread.Sleep(500);
                Expect(File.Exists(rlErr) && File.ReadAllText(rlErr).IndexOf("refused", StringComparison.OrdinalIgnoreCase) >= 0,
                    "e2e refused installer update (unsigned installed exe, flag off): update-error.txt says it was refused"
                    + (File.Exists(rlErr) ? " (" + File.ReadAllText(rlErr).Trim() + ")" : " (no file)"));
                Expect(!File.Exists(rlMarker), "e2e refused installer update (unsigned installed exe, flag off): the unsigned target was NOT launched");
                // Control: with the unsigned-test flag on (unsigned test build), a refused update still
                // restarts the unsigned target, so unsigned local test builds keep working.
                try { File.Delete(rlMarker); File.Delete(rlErr); } catch { }
                // A well-named staged file in the wrong folder is refused even with the flag on.
                string rlPending4 = Path.Combine(work, "IPbind.exe." + Hex32() + ".new");
                File.Copy(self, rlPending4, true);
                Environment.SetEnvironmentVariable("IPBIND_TEST_ALLOW_UNSIGNED_UPDATE", "1");
                IPbind.UpdateChecker.TryRunApplyUpdate(
                    new string[] { "--apply-update", rlPending4, rlTarget, Sha256(rlPending4), "999999" });
                Environment.SetEnvironmentVariable("IPBIND_TEST_ALLOW_UNSIGNED_UPDATE", null);
                for (int i = 0; i < 50 && !File.Exists(rlMarker); i++) Thread.Sleep(100);
                Expect(File.Exists(rlErr), "e2e refused exe update (test flag on): the staged file in the wrong folder was refused");
                Expect(File.Exists(rlMarker), "e2e refused exe update (test flag on, unsigned test build): the unsigned target was restarted (control)");
                for (int i = 0; i < 40; i++) { try { File.Delete(rlTarget); break; } catch { Thread.Sleep(250); } }
                IPbind.UpdateChecker.HelperPathForChecks = helper;
                // Exe update, test flag ON, but the target is not an IPbind exe name: refused, nothing replaced.
                string evil = Path.Combine(inst, "evil.exe");
                CopyRetry(self, evil);
                string evilHash = Sha256(evil);
                string pendingExe2 = Path.Combine(inst, "IPbind.exe." + Hex32() + ".new");
                File.Copy(self, pendingExe2, true);
                using (FileStream fs = new FileStream(pendingExe2, FileMode.Append)) { byte[] junk = new byte[] { 9, 9 }; fs.Write(junk, 0, junk.Length); }
                Environment.SetEnvironmentVariable("IPBIND_TEST_ALLOW_UNSIGNED_UPDATE", "1");
                IPbind.UpdateChecker.TryRunApplyUpdate(
                    new string[] { "--apply-update", pendingExe2, evil, Sha256(pendingExe2), "999999" });
                Environment.SetEnvironmentVariable("IPBIND_TEST_ALLOW_UNSIGNED_UPDATE", null);
                Expect(Sha256(evil) == evilHash, "e2e exe update to evil.exe (flag on): the target is not replaced");

                // H1 end to end: an exe update of a Portable-named copy whose current file is signed
                // (seam) is applied; with the real check the unsigned stand-in target is left alone.
                IPbind.UpdateChecker.HelperPathForChecks = instHelper;
                string portable = Path.Combine(inst, "IPbind-Portable-beta.exe");
                CopyRetry(self, portable);
                string portableOld = Sha256(portable);
                string pendingP = Path.Combine(inst, "IPbind.exe." + Hex32() + ".new");
                File.Copy(self, pendingP, true);
                using (FileStream fs = new FileStream(pendingP, FileMode.Append)) { byte[] junk = new byte[] { 7, 7, 7 }; fs.Write(junk, 0, junk.Length); }
                string pendingPHash = Sha256(pendingP);
                Environment.SetEnvironmentVariable("IPBIND_TEST_ALLOW_UNSIGNED_UPDATE", "1");
                IPbind.UpdateChecker.TargetSignatureCheckForTests = null;
                IPbind.UpdateChecker.TryRunApplyUpdate(
                    new string[] { "--apply-update", pendingP, portable, pendingPHash, "999999" });
                Expect(Sha256(portable) == portableOld, "h1 e2e exe update of an unsigned portable target (real check): the target is not replaced");
                string pendingP2 = Path.Combine(inst, "IPbind.exe." + Hex32() + ".new");
                File.Copy(self, pendingP2, true);
                using (FileStream fs = new FileStream(pendingP2, FileMode.Append)) { byte[] junk = new byte[] { 7, 7, 7 }; fs.Write(junk, 0, junk.Length); }
                IPbind.UpdateChecker.TargetSignatureCheckForTests = signedOk;
                IPbind.UpdateChecker.TryRunApplyUpdate(
                    new string[] { "--apply-update", pendingP2, portable, pendingPHash, "999999" });
                IPbind.UpdateChecker.TargetSignatureCheckForTests = null;
                Environment.SetEnvironmentVariable("IPBIND_TEST_ALLOW_UNSIGNED_UPDATE", null);
                for (int i = 0; i < 40 && Sha256(portable) != pendingPHash; i++) Thread.Sleep(250);
                Expect(Sha256(portable) == pendingPHash, "h1 e2e exe update of a signed IPbind-Portable-beta.exe target: the target IS replaced");
                IPbind.UpdateChecker.HelperPathForChecks = helper;

                // M1: the real signed release files (sign jobs set IPBIND_TEST_SIGNED_FILES). The updater's
                // own rules must accept them; this FAILS (never skips) when they do not.
                string signedList = Environment.GetEnvironmentVariable("IPBIND_TEST_SIGNED_FILES");
                if (!string.IsNullOrEmpty(signedList))
                {
                    IPbind.UpdateChecker.TargetSignatureCheckForTests = null;
                    foreach (string sp in signedList.Split(';'))
                    {
                        string spath = sp.Trim();
                        if (spath.Length == 0) continue;
                        bool present = File.Exists(spath);
                        Expect(present, "m1: signed release file present: " + spath);
                        if (!present) continue;
                        string spName = Path.GetFileName(spath);
                        string spDir = Path.GetDirectoryName(spath);
                        string spProblem = IPbind.UpdateChecker.SignatureProblem(spath);
                        Expect(spProblem == null, "m1: " + spName + " passes SignatureProblem (real Andrew Rostad signature)" + (spProblem == null ? "" : " (" + spProblem + ")"));
                        bool spInstaller = spName.StartsWith("IPbind-Installer-", StringComparison.Ordinal);
                        IPbind.UpdateChecker.HelperPathForChecks = Path.Combine(spDir, ".IPbind-update-helper-" + Hex32() + ".exe");
                        if (spInstaller)
                        {
                            Expect(!Throws(delegate { IPbind.UpdateChecker.CheckHelperArguments(spath, spDir, null, true); }, null),
                                "m1: " + spName + " passes CheckHelperArguments as an installer update");
                        }
                        else
                        {
                            string renamed = Path.Combine(spDir, "IPbind-Portable-renamed.exe");
                            File.Copy(spath, renamed, true);
                            Expect(!Throws(delegate { IPbind.UpdateChecker.CheckHelperArguments(spath, spDir, "IPbind-Portable-renamed.exe", false); }, null),
                                "m1: " + spName + " as an exe update over a renamed signed copy passes CheckHelperArguments (real signature check)");
                            try { File.Delete(renamed); } catch { }
                        }
                    }
                    IPbind.UpdateChecker.HelperPathForChecks = helper;
                }

                // (d) end to end: --cleanup-update-helper deletes only the updater's own helper copy.
                string selfDir = Path.GetDirectoryName(self);
                string victim = Path.Combine(selfDir, "helperhard-victim-" + Hex32() + ".txt");
                string ownHelper = Path.Combine(selfDir, ".IPbind-update-helper-" + Hex32() + ".exe");
                File.WriteAllText(victim, "keep me"); File.WriteAllText(ownHelper, "stand-in helper");
                IPbind.UpdateChecker.BeginHelperCleanup(new string[] { "--cleanup-update-helper", victim });
                IPbind.UpdateChecker.BeginHelperCleanup(new string[] { "--cleanup-update-helper", ownHelper });
                for (int i = 0; i < 40 && File.Exists(ownHelper); i++) Thread.Sleep(100);
                Thread.Sleep(500);
                Expect(!File.Exists(ownHelper), "d e2e: the updater's own helper copy was deleted");
                Expect(File.Exists(victim), "d e2e: a file with any other name was NOT deleted");
                try { File.Delete(victim); File.Delete(ownHelper); } catch { }
            }
            finally
            {
                IPbind.UpdateChecker.HelperPathForChecks = null;
                Environment.SetEnvironmentVariable("IPBIND_TEST_ALLOW_UNSIGNED_UPDATE", null);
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