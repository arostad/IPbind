using System;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using IPbindTest;

namespace IPbindTest
{
    // 2.3.167: Settings window + portable settings ini.
    static class SettingsStoreTest
    {
        static int failures;
        static int passes;

        static void Expect(bool cond, string name)
        {
            if (cond) { passes++; Console.WriteLine("PASS " + name); }
            else { failures++; Console.WriteLine("FAIL " + name); }
        }

        static string FakeKey(string dir, string location)
        {
            string root = @"Software\IPbindTest\settings-" + Guid.NewGuid().ToString("N");
            foreach (string id in new string[] { "{A42A329A-EDE5-4D63-B2C7-92947FE79E14}", "{3E0BECC0-9CDB-47D6-BFFB-5A6B0DEEFC27}" })
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(root + "\\" + id + "_is1"))
                    k.SetValue("InstallLocation", location ?? (dir + "\\"));
            return root;
        }

        static void DropKey(string root)
        {
            IPbind.InstalledVersionSync.UninstallKeyRootOverride = null;
            try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(root); } catch { }
        }

        static void Use(string exe, string appData, bool? installed)
        {
            IPbind.SettingsStore.ExePathOverride = exe;
            IPbind.SettingsStore.AppDataDirOverride = appData;
            IPbind.SettingsStore.InstalledOverride = installed;
            IPbind.SettingsStore.ResetDecision();
        }

        static readonly string[] Names = new string[] {
            "ip-list.txt", "adapter.txt", "update-check.txt", "gateway.txt", "keep-dhcp.txt",
            "dhcp-reminder-dismissed.txt", "adapter-popup-off.txt",
            "dns-register-1234abcd.txt", "keep-dhcp-1234abcd.txt",
            "uninstaller-refresh-failed.txt", "uninstaller-refresh-retry.txt" };

        [STAThread]
        static int Main()
        {
            string root = TestScratch.Create("settingsstore");
            try
            {
                Type store = typeof(IPbind.MainForm).Assembly.GetType("IPbind.SettingsStore");
                Expect(store != null, "SettingsStore exists");
                if (store == null) return 1;

                // 1. Installed vs portable detection.
                string inst = Path.Combine(root, "installed"); Directory.CreateDirectory(inst);
                string port = Path.Combine(root, "portable"); Directory.CreateDirectory(port);
                string exeI = Path.Combine(inst, "IPbind.exe"); File.WriteAllText(exeI, "x");
                string exeP = Path.Combine(port, "IPbind-Portable.exe"); File.WriteAllText(exeP, "x");
                string key = FakeKey(inst, null);
                IPbind.InstalledVersionSync.UninstallKeyRootOverride = key;
                Expect(!IPbind.SettingsStore.IsInstalledCopy(exeI), "detect: uninstall entry but no unins000.exe is portable");
                File.WriteAllText(Path.Combine(inst, "unins000.exe"), "x");
                Expect(IPbind.SettingsStore.IsInstalledCopy(exeI), "detect: unins000.exe + matching InstallLocation is installed");
                Expect(!IPbind.SettingsStore.IsInstalledCopy(exeP), "detect: portable exe elsewhere is portable");
                File.WriteAllText(Path.Combine(port, "unins000.exe"), "x");
                Expect(!IPbind.SettingsStore.IsInstalledCopy(exeP), "detect: unins000.exe copied to another folder is still portable");
                File.Delete(Path.Combine(port, "unins000.exe"));
                DropKey(key);
                string key2 = FakeKey(inst, Path.Combine(root, "somewhere-else"));
                IPbind.InstalledVersionSync.UninstallKeyRootOverride = key2;
                Expect(!IPbind.SettingsStore.IsInstalledCopy(exeI), "detect: InstallLocation naming another folder is portable");
                DropKey(key2);
                Expect(IPbind.SettingsStore.IniPathFor(exeP) == Path.Combine(port, "IPbind-Portable.settings.ini"),
                    "ini name: <exe name without .exe>.settings.ini (got " + IPbind.SettingsStore.IniPathFor(exeP) + ")");

                // 2. Installed copy: files in AppData exactly as before, no ini.
                string appData = Path.Combine(root, "appdata"); Directory.CreateDirectory(appData);
                Use(exeI, appData, true);
                string list = Path.Combine(appData, "ip-list.txt");
                IPbind.SettingsStore.WriteAllLines(list, new string[] { "10.0.0.1/24" });
                Expect(File.Exists(list) && File.ReadAllText(list).Contains("10.0.0.1/24"), "installed: writes the real file in AppData");
                Expect(!File.Exists(Path.Combine(inst, "IPbind.settings.ini")), "installed: no ini next to the exe");
                Expect(!IPbind.SettingsStore.IsPortable, "installed: IsPortable false");

                // 3. Portable: every setting round-trips through the ini, nothing new in AppData.
                string appData2 = Path.Combine(root, "appdata2");
                Use(exeP, appData2, false);
                string ini = Path.Combine(port, "IPbind-Portable.settings.ini");
                Expect(IPbind.SettingsStore.IsPortable && IPbind.SettingsStore.IniActive, "portable: ini mode active in a writable folder");
                IPbind.SettingsStore.EnsureDirectory(appData2);
                Expect(!Directory.Exists(appData2), "portable: does not create %APPDATA%\\<AppName>");
                int i = 0;
                foreach (string n in Names)
                {
                    string p = Path.Combine(appData2, n);
                    Expect(!IPbind.SettingsStore.Exists(p), "portable: " + n + " missing before write");
                    string body = "value " + i + " for " + n + "\r\nsecond line [not a section]\r\n";
                    IPbind.SettingsStore.WriteAllText(p, body);
                    Expect(IPbind.SettingsStore.Exists(p), "portable: " + n + " exists after write");
                    Expect(IPbind.SettingsStore.ReadAllText(p) == body, "portable: " + n + " round trip");
                    string[] lines = IPbind.SettingsStore.ReadAllLines(p);
                    Expect(lines.Length == 2 && lines[1] == "second line [not a section]", "portable: " + n + " ReadAllLines keeps a '[' line");
                    i++;
                }
                Expect(File.Exists(ini), "portable: ini created next to the exe");
                Expect(!Directory.Exists(appData2), "portable: nothing written under AppData");
                string iniText = File.ReadAllText(ini);
                Expect(iniText.Contains("[ip-list.txt]") && iniText.Contains("[keep-dhcp-1234abcd.txt]"), "portable: one section per setting");
                Expect((File.GetAttributes(ini) & FileAttributes.Hidden) == 0, "portable: ini is visible (not hidden)");

                // lines write + delete
                string gw = Path.Combine(appData2, "gateway.txt");
                IPbind.SettingsStore.WriteAllLines(gw, new string[] { "enabled=1", "gateway=10.0.0.254" });
                string[] gl = IPbind.SettingsStore.ReadAllLines(gw);
                Expect(gl.Length == 2 && gl[1] == "gateway=10.0.0.254", "portable: WriteAllLines round trip");
                IPbind.SettingsStore.Delete(Path.Combine(appData2, "adapter-popup-off.txt"));
                Expect(!IPbind.SettingsStore.Exists(Path.Combine(appData2, "adapter-popup-off.txt")), "portable: Delete removes one setting");
                Expect(IPbind.SettingsStore.Exists(Path.Combine(appData2, "dhcp-reminder-dismissed.txt")), "portable: Delete leaves the others");

                // 4. Atomic record write: temp section then move/replace.
                string rec = Path.Combine(appData2, "keep-dhcp-ffff0000.txt");
                IPbind.SettingsStore.WriteAllLines(rec + ".tmp", new string[] { "mode=keepdhcp", "dns=0" });
                IPbind.SettingsStore.Move(rec + ".tmp", rec);
                Expect(IPbind.SettingsStore.Exists(rec) && !IPbind.SettingsStore.Exists(rec + ".tmp"), "portable: temp then Move becomes the record");
                IPbind.SettingsStore.WriteAllLines(rec + ".tmp", new string[] { "mode=keepdhcp", "dns=1" });
                IPbind.SettingsStore.Replace(rec + ".tmp", rec, null);
                Expect(IPbind.SettingsStore.ReadAllText(rec).Contains("dns=1") && !IPbind.SettingsStore.Exists(rec + ".tmp"), "portable: temp then Replace updates the record");
                string[] leftovers = Directory.GetFiles(port, "*.tmp");
                Expect(leftovers.Length == 0, "atomic: no temp file left beside the ini (got " + leftovers.Length + ")");
                Expect(Directory.GetFiles(port).Length == 2, "portable: folder holds only the exe and the ini (got " + string.Join(",", Array.ConvertAll(Directory.GetFiles(port), Path.GetFileName)) + ")");

                // Paths outside AppData are untouched real files.
                string other = Path.Combine(root, "other.txt");
                IPbind.SettingsStore.WriteAllText(other, "plain");
                Expect(File.ReadAllText(other) == "plain", "portable: a path outside AppData is a normal file");

                // Reload from disk: a fresh decision reads the same ini.
                IPbind.SettingsStore.ResetDecision();
                Expect(IPbind.SettingsStore.ReadAllText(gw).Contains("gateway=10.0.0.254"), "portable: settings survive a restart");

                // 5. Import from installed settings.
                Directory.CreateDirectory(appData2);
                File.WriteAllText(Path.Combine(appData2, "ip-list.txt"), "172.16.0.9/24\r\n");
                Expect(!IPbind.SettingsStore.CanImport(), "import: not offered when the ini already exists");
                File.Delete(ini);
                IPbind.SettingsStore.ResetDecision();
                Expect(IPbind.SettingsStore.CanImport(), "import: offered when AppData settings exist and no ini yet");
                int imported = IPbind.SettingsStore.ImportInstalled();
                Expect(imported == 1 && IPbind.SettingsStore.ReadAllText(Path.Combine(appData2, "ip-list.txt")) == "172.16.0.9/24\r\n",
                    "import: copies the installed settings into the ini (got " + imported + ")");
                Expect(File.Exists(Path.Combine(appData2, "ip-list.txt")), "import: leaves the installed settings in place");

                // 6. Reset deletes the ini.
                IPbind.SettingsStore.ResetPortableSettings();
                Expect(!File.Exists(ini), "reset: deletes the ini");
                Expect(!IPbind.SettingsStore.Exists(gw), "reset: settings are back to defaults");

                // 7. Read-only exe folder: fall back to AppData, one-time notice.
                string ro = Path.Combine(root, "readonly"); Directory.CreateDirectory(ro);
                string exeR = Path.Combine(ro, "IPbind-Portable.exe"); File.WriteAllText(exeR, "x");
                string appData3 = Path.Combine(root, "appdata3");
                SecurityIdentifier me = WindowsIdentity.GetCurrent().User;
                DirectorySecurity ds = Directory.GetAccessControl(ro);
                FileSystemAccessRule deny = new FileSystemAccessRule(me, FileSystemRights.CreateFiles | FileSystemRights.WriteData,
                    AccessControlType.Deny);
                ds.AddAccessRule(deny);
                Directory.SetAccessControl(ro, ds);
                try
                {
                    Use(exeR, appData3, false);
                    bool writable = IPbind.SettingsStore.FolderWritable(ro);
                    Expect(!writable, "fallback: deny-write folder reads as not writable");
                    Expect(IPbind.SettingsStore.IsPortable && IPbind.SettingsStore.FellBackToAppData && !IPbind.SettingsStore.IniActive,
                        "fallback: portable in a read-only folder falls back to AppData");
                    string p3 = Path.Combine(appData3, "ip-list.txt");
                    IPbind.SettingsStore.EnsureDirectory(appData3);
                    IPbind.SettingsStore.WriteAllText(p3, "1.1.1.1/24");
                    Expect(File.Exists(p3), "fallback: settings written to AppData as files");
                    Expect(!File.Exists(Path.Combine(ro, "IPbind-Portable.settings.ini")), "fallback: no ini in the read-only folder");
                    Expect(IPbind.SettingsStore.TakeFallbackNotice(), "fallback: notice shown the first time");
                    Expect(!IPbind.SettingsStore.TakeFallbackNotice(), "fallback: notice not shown again");
                }
                finally
                {
                    ds.RemoveAccessRule(deny);
                    Directory.SetAccessControl(ro, ds);
                }

            }
            catch (Exception ex)
            {
                failures++;
                Console.WriteLine("FAIL exception " + ex);
            }
            Console.WriteLine("SettingsStoreTest: " + passes + " passed, " + failures + " failed");
            return failures == 0 ? 0 : 1;
        }
    }
}
