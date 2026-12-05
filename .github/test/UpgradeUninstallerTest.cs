using System;
using System.IO;
using IPbind;

namespace IPbindTest
{
    internal static class UpgradeUninstallerTest
    {
        static int fails;

        static void Expect(bool cond, string msg)
        {
            if (cond) return;
            fails++;
            Console.WriteLine("FAIL: " + msg);
        }

        static void ExpectEq(string got, string want, string msg)
        {
            if (got == want) return;
            fails++;
            Console.WriteLine("FAIL: " + msg + " got '" + got + "' want '" + want + "'");
        }

        static void ExpectThrows(string msg, Action action)
        {
            try
            {
                action();
                fails++;
                Console.WriteLine("FAIL: " + msg + " did not throw");
            }
            catch (ArgumentException)
            {
            }
            catch (Exception ex)
            {
                fails++;
                Console.WriteLine("FAIL: " + msg + " threw " + ex.GetType().Name);
            }
        }

        static int Main()
        {
            ExpectEq(
                UpdateChecker.InstallerFileName("2.3.142", false),
                "IPbind-Installer-v2.3.142.exe",
                "prod installer filename");
            ExpectEq(
                UpdateChecker.InstallerFileName("2.3.142", true),
                "IPbind-Installer-v2.3.142b-beta.exe",
                "beta installer filename (2.3.153: always the b name)");
            // 2.3.153: the Beta publishes only the b-named installer and a b
            // version.txt (no version-b.txt). The updater ignores a trailing b when
            // comparing. Prod names never change.
            ExpectEq(
                UpdateChecker.InstallerFileName("2.3.152b", true),
                "IPbind-Installer-v2.3.152b-beta.exe",
                "beta installer filename from a b version");
            ExpectEq(
                UpdateChecker.InstallerFileName("2.3.152", true),
                "IPbind-Installer-v2.3.152b-beta.exe",
                "beta installer filename from a numeric version (2.3.153: b name too)");
            ExpectEq(
                UpdateChecker.InstallerFileName("2.3.152b", false),
                "IPbind-Installer-v2.3.152.exe",
                "prod installer filename never carries a b");
            Expect(UpdateChecker.IsNewerVersion("2.3.152b", "2.3.151"), "2.3.152b > 2.3.151");
            Expect(UpdateChecker.IsNewerVersion("2.3.152b", "2.3.151b"), "2.3.152b > 2.3.151b");
            Expect(UpdateChecker.IsNewerVersion("2.3.152", "2.3.151b"), "2.3.152 (numeric version.txt) > 2.3.151b");
            Expect(!UpdateChecker.IsNewerVersion("2.3.152b", "2.3.152"), "2.3.152b is not newer than 2.3.152 (equal)");
            Expect(!UpdateChecker.IsNewerVersion("2.3.152", "2.3.152b"), "2.3.152 is not newer than 2.3.152b (equal)");
            Expect(!UpdateChecker.IsNewerVersion("2.3.152b", "2.3.152b"), "2.3.152b equals 2.3.152b");
            Expect(UpdateChecker.IsNewerVersion("2.3.149", "2.3.148"), "prod format: 2.3.149 > 2.3.148");
            Expect(!UpdateChecker.IsNewerVersion("2.3.148", "2.3.148"), "prod format: equal is not newer");
            Expect(!UpdateChecker.IsNewerVersion("2.3.151b", "2.3.152"), "older b version is not newer");
            Expect(!UpdateChecker.IsNewerVersion("garbage", "2.3.151"), "unreadable remote is never newer");
            Expect(!UpdateChecker.IsNewerVersion("2.3.152bb", "2.3.151"), "only one trailing b is accepted");
            Expect(UpdateChecker.IsNewerVersion("2.3.153b", "2.3.152b"), "2.3.153b > 2.3.152b");
            ExpectEq(UpdateChecker.InstallerFileName("2.3.153b", true), "IPbind-Installer-v2.3.153b-beta.exe",
                "Beta 2.3.152b reads beta/version.txt = 2.3.153b (after its version-b.txt 404) and gets this name");
            ExpectEq(UpdateChecker.InstallerFileName("2.3.148", false), "IPbind-Installer-v2.3.148.exe",
                "prod name unchanged");
            ExpectThrows("empty version", delegate
            {
                UpdateChecker.InstallerFileName("", false);
            });
            ExpectThrows("invalid version", delegate
            {
                UpdateChecker.InstallerFileName("not-a-version", false);
            });

            string hash;
            Expect(
                UpdateChecker.TryParseChecksum(
                    "c239b0ea9ac0cf8d78d11a60e3657250fcfb09414ccc11edd06e0d211ab824de  IPbind.exe",
                    out hash)
                && hash == "C239B0EA9AC0CF8D78D11A60E3657250FCFB09414CCC11EDD06E0D211AB824DE",
                "parse exe checksum");
            Expect(
                UpdateChecker.TryParseChecksum(
                    "3009ab6cb4f571765d3dc24e53bde218c5724151007c60169c9caa8f8b02ef5b  IPbind-Installer-v2.3.128.exe\n",
                    out hash)
                && hash == "3009AB6CB4F571765D3DC24E53BDE218C5724151007C60169C9CAA8F8B02EF5B",
                "parse installer checksum with newline");
            Expect(
                !UpdateChecker.TryParseChecksum("not a checksum", out hash),
                "reject garbage checksum");
            Expect(
                !UpdateChecker.TryParseChecksum(
                    "c239b0ea9ac0cf8d78d11a60e3657250fcfb09414ccc11edd06e0d211ab824d  IPbind.exe",
                    out hash),
                "reject short hash");

            Expect(
                UpdateChecker.UninstallStringIsCurrent(
                    "\"C:\\Users\\a\\IPbind\\unins000.exe\" /SILENT /IPBINDPROMPT"),
                "current UninstallString");
            Expect(
                UpdateChecker.UninstallStringIsCurrent(
                    "\"C:\\Users\\a\\IPbind\\unins000.exe\" /silent /ipbindprompt"),
                "current UninstallString is case-insensitive");
            Expect(
                !UpdateChecker.UninstallStringIsCurrent(
                    "\"C:\\Users\\a\\IPbind\\unins000.exe\""),
                "old UninstallString is not current");
            Expect(
                !UpdateChecker.UninstallStringIsCurrent(""),
                "empty UninstallString is not current");
            Expect(
                !UpdateChecker.UninstallStringIsCurrent(null),
                "null UninstallString is not current");

            string temp = TestScratch.Create("unins-unit");
            Directory.CreateDirectory(temp);
            try
            {
                Expect(!UpdateChecker.IsInstallerManaged(temp), "dir without unins000 is portable");
                Expect(!UpdateChecker.IsInstallerManaged(""), "empty dir is not managed");
                Expect(!UpdateChecker.IsInstallerManaged(null), "null dir is not managed");
                File.WriteAllText(Path.Combine(temp, "unins000.exe"), "placeholder");
                Expect(UpdateChecker.IsInstallerManaged(temp), "dir with unins000 is installer-managed");
                // 2.3.163 (R3): no key in this user's HKCU = other user / OTS elevation: never repair.
                Expect(
                    !UpdateChecker.UninstallerNeedsRefresh(temp),
                    "managed dir with no matching uninstall key (other user) is not repaired");
                string root = @"Software\IPbindTest\r3-" + Guid.NewGuid().ToString("N");
                InstalledVersionSync.UninstallKeyRootOverride = root;
                try
                {
                    Expect(
                        !UpdateChecker.UninstallerNeedsRefresh(temp),
                        "R3 override root with no key: not repaired");
                    foreach (string id in new string[] { "{A42A329A-EDE5-4D63-B2C7-92947FE79E14}", "{3E0BECC0-9CDB-47D6-BFFB-5A6B0DEEFC27}" })
                        using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(root + "\\" + id + "_is1"))
                        {
                            k.SetValue("InstallLocation", temp + "\\");
                            k.SetValue("UninstallString", "\"" + Path.Combine(temp, "unins000.exe") + "\"");
                        }
                    Expect(
                        UpdateChecker.UninstallerNeedsRefresh(temp),
                        "R3 this user's key with an old UninstallString (2.3.128/141 upgrade) needs refresh");
                    foreach (string id in new string[] { "{A42A329A-EDE5-4D63-B2C7-92947FE79E14}", "{3E0BECC0-9CDB-47D6-BFFB-5A6B0DEEFC27}" })
                        using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(root + "\\" + id + "_is1"))
                            k.SetValue("UninstallString", "\"" + Path.Combine(temp, "unins000.exe") + "\" /SILENT /IPBINDPROMPT");
                    Expect(
                        !UpdateChecker.UninstallerNeedsRefresh(temp),
                        "R3 this user's key with the current UninstallString needs no refresh");
                    foreach (string id in new string[] { "{A42A329A-EDE5-4D63-B2C7-92947FE79E14}", "{3E0BECC0-9CDB-47D6-BFFB-5A6B0DEEFC27}" })
                        using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(root + "\\" + id + "_is1"))
                        {
                            k.SetValue("InstallLocation", @"C:\Users\someoneelse\AppData\Local\Programs\IPbind Beta");
                            k.SetValue("UninstallString", "\"C:\\x\\unins000.exe\"");
                        }
                    Expect(
                        !UpdateChecker.UninstallerNeedsRefresh(temp),
                        "R3 a key for a different folder (other install) is not repaired");
                }
                finally
                {
                    InstalledVersionSync.UninstallKeyRootOverride = null;
                    try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\IPbindTest"); } catch { }
                }
            }
            finally
            {
                try { Directory.Delete(temp, true); } catch { }
            }

            if (fails > 0)
            {
                Console.WriteLine(fails + " upgrade-uninstaller unit test(s) failed");
                return 1;
            }
            Console.WriteLine("Upgrade-uninstaller unit tests passed");
            return 0;
        }
    }
}
