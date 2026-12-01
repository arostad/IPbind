// 2.3.148 (Andy, Nov 29 2026): after Save List, close and reopen, Apply left the
// previous list's addresses on the adapter. Apply must use exactly what the
// textbox shows (saved or not), and with Keep DHCP an Apply must also remove
// leftover IPbind default-list addresses that no Keep DHCP record covers.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Windows.Forms;

namespace IPbindTest
{
    static class ApplyListTest
    {
        const BindingFlags F = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        static int fails;

        static void Expect(bool cond, string name)
        {
            Console.WriteLine((cond ? "PASS " : "FAIL ") + name);
            if (!cond) fails++;
        }

        static object NewForm(string dir)
        {
            object main = FormatterServices.GetUninitializedObject(typeof(IPbind.MainForm));
            typeof(IPbind.MainForm).GetField("AppDir", F).SetValue(main, dir);
            typeof(IPbind.MainForm).GetField("StoreFile", F).SetValue(main, Path.Combine(dir, "ip-list.txt"));
            TextBox box = new TextBox();
            box.Multiline = true;
            typeof(IPbind.MainForm).GetField("txtIPs", F).SetValue(main, box);
            return main;
        }

        static TextBox Box(object form) { return (TextBox)typeof(IPbind.MainForm).GetField("txtIPs", F).GetValue(form); }

        static string Join(IEnumerable<string[]> entries)
        {
            List<string> s = new List<string>();
            if (entries != null) foreach (string[] e in entries) s.Add(e[0] + "/" + e[1]);
            return string.Join(",", s.ToArray());
        }

        static string Shown(object form)
        {
            List<string> s = new List<string>();
            foreach (string l in Box(form).Lines) if ((l ?? "").Trim().Length > 0) s.Add(l.Trim());
            return string.Join(",", s.ToArray());
        }

        static string Entries(object form)
        {
            MethodInfo m = typeof(IPbind.MainForm).GetMethod("ApplyEntries", F);
            if (m == null) return null;
            List<string[]> e = (List<string[]>)m.Invoke(form, new object[] { new List<string>() });
            return Join(e);
        }

        static List<string[]> L(params string[] cidrs)
        {
            List<string[]> l = new List<string[]>();
            foreach (string c in cidrs) { string[] p = c.Split('/'); l.Add(new string[] { p[0], p[1] }); }
            return l;
        }

        [STAThread]
        static int Main()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ipbind-applylist-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                Expect(typeof(IPbind.MainForm).GetMethod("ApplyEntries", F) != null,
                    "MainForm.ApplyEntries exists (Apply reads the textbox through one tested path)");

                // An earlier session saved the shipped defaults.
                MethodInfo save = typeof(IPbind.MainForm).GetMethod("SaveList", F);
                MethodInfo load = typeof(IPbind.MainForm).GetMethod("LoadList", F);
                string[] defaults = (string[])typeof(IPbind.MainForm).GetField("DefaultIPs", F).GetValue(null);
                object first = NewForm(dir);
                Box(first).Lines = defaults;
                save.Invoke(first, new object[] { true });

                // Andy edits the list and clicks Save List.
                string[] andy = { "10.0.0.98/24", "169.254.1.98/16", "192.168.0.98/24", "192.168.1.98/24" };
                Box(first).Lines = andy;
                save.Invoke(first, new object[] { true });

                // Close and reopen: a fresh form loads the saved file.
                object second = NewForm(dir);
                load.Invoke(second, null);
                Expect(Shown(second) == string.Join(",", andy), "reopened textbox shows the saved list (" + Shown(second) + ")");
                string e2 = Entries(second);
                Expect(e2 == string.Join(",", andy), "Apply after reopen uses exactly the textbox lines (" + e2 + ")");

                // Edited but not saved: Apply still uses what is shown.
                Box(second).Lines = new string[] { "172.16.0.98/24", "  ", "10.0.0.98" };
                string e3 = Entries(second);
                Expect(e3 == "172.16.0.98/24,10.0.0.98/24", "unsaved edit: Apply uses the shown lines (" + e3 + ")");

                // Stale addresses: the adapter still holds the old default list
                // (no Keep DHCP record), plus one address IPbind never shipped.
                MethodInfo stale = typeof(IPbind.MainForm).GetMethod("StaleDefaultAddresses", F);
                Expect(stale != null, "MainForm.StaleDefaultAddresses exists");
                if (stale != null)
                {
                    List<string[]> onAdapter = L(defaults);
                    onAdapter.AddRange(L("10.0.0.98/24", "172.16.9.9/24", "192.168.1.98/16"));
                    string got = Join((List<string[]>)stale.Invoke(null, new object[] { onAdapter, null }));
                    Expect(got == Join(L(defaults)), "no record: every leftover default-list address is removed, nothing else (" + got + ")");

                    string[] old117 = ((string[][])typeof(IPbind.MainForm).GetField("PreviousDefaultSets", F).GetValue(null))[0];
                    got = Join((List<string[]>)stale.Invoke(null, new object[] { L(old117), null }));
                    Expect(got == Join(L(old117)), "no record: addresses from an older shipped default list are removed too");

                    got = Join((List<string[]>)stale.Invoke(null, new object[] { L(defaults), L("192.168.0.98/24") }));
                    Expect(!got.Contains("192.168.0.98/24") && got.Contains("10.10.10.98/24"),
                        "with a record: recorded addresses are left to the record's undo (" + got + ")");
                }
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
            Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAIL");
            return fails == 0 ? 0 : 1;
        }
    }
}
