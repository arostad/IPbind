// 2.3.149 (Andy, Dec 1 2026): the remembered adapter must survive a USB port
// change and must never be silently swapped for another adapter.
//  - adapter.txt keeps the Windows name on line 1 and "mac=<12 hex>" on line 2;
//    old name-only files still read.
//  - Load matches by name, then by MAC (and then re-saves the new name), and
//    when a remembered adapter is missing it selects NOTHING, warns, and leaves
//    adapter.txt alone. Only a first run (nothing saved) picks the first Up one.
//  - Selecting during load never saves; a user selection does.
//  - Apply / Return to DHCP refuse to run with no selection.
using System;
using System.Drawing;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Windows.Forms;

namespace IPbindTest
{
    static class AdapterMemoryTest
    {
        const BindingFlags F = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        static int fails;
        static Type MemT;
        static Type AdT;

        static void Expect(bool cond, string name)
        {
            Console.WriteLine((cond ? "PASS " : "FAIL ") + name);
            if (!cond) fails++;
        }

        static object Ad(string name, string mac, string status)
        {
            object a = Activator.CreateInstance(AdT);
            AdT.GetField("Name", F).SetValue(a, name);
            AdT.GetField("Description", F).SetValue(a, "Test adapter");
            AdT.GetField("Status", F).SetValue(a, status);
            FieldInfo m = AdT.GetField("Mac", F);
            if (m != null) m.SetValue(a, mac);
            return a;
        }

        static IList List(params object[] items)
        {
            IList l = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(AdT));
            foreach (object o in items) l.Add(o);
            return l;
        }

        static int Resolve(string name, string mac, IList adapters, out string reason)
        {
            MethodInfo m = MemT == null ? null : MemT.GetMethod("Resolve", F);
            reason = "(helper missing)";
            if (m == null) return -2;
            object[] args = new object[] { name, mac, adapters, null };
            int idx = (int)m.Invoke(null, args);
            reason = (string)args[3];
            return idx;
        }

        static string[] Parse(string text)
        {
            MethodInfo m = MemT == null ? null : MemT.GetMethod("Parse", F);
            if (m == null) return new string[] { "(missing)", "(missing)" };
            object[] args = new object[] { text, null, null };
            m.Invoke(null, args);
            return new string[] { (string)args[1], (string)args[2] };
        }

        static string Call(string method, params object[] args)
        {
            MethodInfo m = MemT == null ? null : MemT.GetMethod(method, F);
            if (m == null) return "(missing)";
            return (string)m.Invoke(null, args);
        }

        const string MacA = "001122334455";
        const string MacB = "AABBCCDDEEFF";
        const string MacC = "0A0B0C0D0E0F";

        static void Pure()
        {
            Expect(MemT != null, "AdapterMemory helper exists");
            Expect(AdT.GetField("Mac", F) != null, "Adapter records its MAC address");

            string[] p = Parse("Ethernet 3");
            Expect(p[0] == "Ethernet 3" && p[1] == null, "old name-only adapter.txt still reads");
            p = Parse("Ethernet 3\r\nmac=" + MacA + "\r\n");
            Expect(p[0] == "Ethernet 3" && p[1] == MacA, "name + mac file reads");
            p = Parse("  Ethernet 3  \nmac=00-11-22-33-44-55");
            Expect(p[0] == "Ethernet 3" && p[1] == MacA, "padding and dashed MAC are tidied");
            p = Parse("");
            Expect(string.IsNullOrEmpty(p[0]) && p[1] == null, "empty file means nothing saved");
            string f = Call("Format", "Ethernet 3", MacA);
            p = Parse(f);
            Expect(p[0] == "Ethernet 3" && p[1] == MacA, "Format then Parse round-trips");
            Expect(Call("Format", "Ethernet 3", null).Trim() == "Ethernet 3", "no MAC writes the name only");
            Expect(Call("NormalizeMac", "00:11:22:33:44:55") == MacA, "NormalizeMac strips separators");
            Expect(Call("NormalizeMac", "000000000000") == null, "all-zero MAC is not an identity");
            Expect(Call("NormalizeMac", "1234") == null, "short MAC is not an identity");

            string r;
            IList list = List(Ad("Ethernet", MacB, "Up"), Ad("Ethernet 4", MacA, "Up"), Ad("Wi-Fi", MacC, "Up"));
            int i = Resolve("Ethernet 4", MacA, list, out r);
            Expect(i == 1 && r == "name", "exact name wins (" + i + "," + r + ")");
            i = Resolve("Ethernet 3", MacA, list, out r);
            Expect(i == 1 && r == "mac", "renamed adapter found by MAC (" + i + "," + r + ")");
            i = Resolve("Ethernet 4", MacB, list, out r);
            Expect(i == 1 && r == "name", "name match beats a MAC that points elsewhere (" + i + "," + r + ")");
            i = Resolve("Ethernet 3", "0102030405FF", list, out r);
            Expect(i == -1 && r == "missing", "neither matches: select nothing, not the first Up adapter (" + i + "," + r + ")");
            i = Resolve("Ethernet 3", null, list, out r);
            Expect(i == -1 && r == "missing", "old name-only file with a missing adapter selects nothing (" + i + "," + r + ")");
            i = Resolve(null, null, list, out r);
            Expect(i == 0 && r == "first-run", "first run picks the first Up adapter (" + i + "," + r + ")");
            i = Resolve("", null, List(Ad("A", MacA, "Down"), Ad("B", MacB, "Up")), out r);
            Expect(i == 1 && r == "first-run", "first run skips a Down adapter (" + i + "," + r + ")");
            i = Resolve(null, null, List(Ad("A", MacA, "Down")), out r);
            Expect(i == 0 && r == "first-run", "first run with nothing Up picks the first one (" + i + "," + r + ")");
            i = Resolve("X", MacA, List(), out r);
            Expect(i == -1, "no adapters selects nothing (" + i + ")");
            i = Resolve("Ethernet 3", MacA, List(Ad("A", MacA, "Up"), Ad("B", MacA, "Up")), out r);
            Expect(i == -1 && r == "missing", "two adapters share the MAC: ambiguous, select nothing (" + i + "," + r + ")");
        }

        // ---- the real MainForm methods, driven without any real adapters ----
        static object NewForm(string dir, string saved, IList adapters, out ComboBox combo, out Control console)
        {
            Type mf = typeof(IPbind.MainForm);
            object form = FormatterServices.GetUninitializedObject(mf);
            mf.GetField("AppDir", F).SetValue(form, dir);
            mf.GetField("AdapterFile", F).SetValue(form, Path.Combine(dir, "adapter.txt"));
            if (saved != null) File.WriteAllText(Path.Combine(dir, "adapter.txt"), saved);
            FieldInfo cf = mf.GetField("console", F);
            console = (Control)Activator.CreateInstance(cf.FieldType);
            console.Size = new System.Drawing.Size(700, 300);
            TextBoxBase tb = console as TextBoxBase;
            if (tb != null) { tb.Multiline = true; tb.ReadOnly = true; }
            cf.SetValue(form, console);
            combo = new ComboBox();
            combo.DropDownStyle = ComboBoxStyle.DropDownList;
            mf.GetField("combo", F).SetValue(form, combo);
            FieldInfo af = mf.GetField("adapters", F);
            af.SetValue(form, adapters);
            foreach (object a in adapters) combo.Items.Add((string)AdT.GetField("Name", F).GetValue(a));
            MethodInfo h = mf.GetMethod("OnAdapterChanged", F);
            if (h != null) combo.SelectedIndexChanged += (EventHandler)Delegate.CreateDelegate(typeof(EventHandler), form, h);
            return form;
        }

        static string FileText(string dir)
        {
            string p = Path.Combine(dir, "adapter.txt");
            return File.Exists(p) ? File.ReadAllText(p) : null;
        }

        static void Form()
        {
            Type mf = typeof(IPbind.MainForm);
            string root = Path.Combine(Path.GetTempPath(), "ipbind-adaptermem-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                MethodInfo sel = mf.GetMethod("SelectRemembered", F);
                Expect(sel != null, "MainForm.SelectRemembered exists");
                Expect(mf.GetMethod("OnAdapterChanged", F) != null, "MainForm.OnAdapterChanged exists");
                if (sel == null) return;
                ComboBox combo; Control console;

                // 1. remembered adapter is gone and no MAC match: nothing selected, file untouched.
                string d1 = Path.Combine(root, "missing"); Directory.CreateDirectory(d1);
                IList l1 = List(Ad("Ethernet", MacB, "Up"), Ad("Wi-Fi", MacC, "Up"));
                object f1 = NewForm(d1, "Ethernet 9\r\nmac=" + MacA, l1, out combo, out console);
                string before = FileText(d1);
                sel.Invoke(f1, null);
                Expect(combo.SelectedIndex == -1, "missing adapter: nothing is selected (index " + combo.SelectedIndex + ")");
                Expect(FileText(d1) == before, "missing adapter: adapter.txt is not overwritten");
                Expect(console.Text.Contains("The remembered adapter 'Ethernet 9' isn't connected. Plug it in and click Refresh, or pick an interface."),
                    "missing adapter: WARN line in the log");
                Expect(console.Text.Contains("WARN"), "missing adapter: logged as WARN");

                // 2. Apply and Return to DHCP refuse with no selection.
                bool bind = (bool)mf.GetMethod("InvokeBind", F).Invoke(f1, null);
                Expect(!bind, "Apply refuses with no selection");
                bool dhcp = (bool)mf.GetMethod("InvokeDhcp", F).Invoke(f1, null);
                Expect(!dhcp, "Return to DHCP refuses with no selection");
                Expect(console.Text.Contains("No interface selected."), "refusal is logged");
                Expect(FileText(d1) == before, "refusing does not touch adapter.txt");

                // 2b. The status line must not claim a failed apply/return when
                // nothing ran. These would fail on the old EndBusy(false) path,
                // which set a red "Failed to apply static IPs" / "Failed to
                // return to DHCP".
                Label status = new Label();
                status.Text = "Ready.";
                mf.GetField("lblStatus", F).SetValue(f1, status);
                mf.GetField("btnBind", F).SetValue(f1, new Button());
                mf.GetField("btnDhcp", F).SetValue(f1, new Button());
                mf.GetField("dark", F).SetValue(f1, true);
                Color warn = (Color)typeof(IPbind.MainForm).Assembly.GetType("IPbind.ConsoleBox").GetField("WarnColor").GetValue(null);
                Color err = (Color)typeof(IPbind.MainForm).Assembly.GetType("IPbind.ConsoleBox").GetField("ErrColor").GetValue(null);
                MethodInfo apply = mf.GetMethod("OnApply", F);
                MethodInfo ret = mf.GetMethod("OnReturnToDhcp", F);
                Expect(apply != null && ret != null, "OnApply and OnReturnToDhcp exist");
                apply.Invoke(f1, null);
                Expect(status.Text == "Pick an interface first",
                    "Apply with no selection: status is 'Pick an interface first' (was '" + status.Text + "')");
                Expect(status.Text != "Failed to apply static IPs",
                    "Apply with no selection must not say it failed");
                Expect(status.ForeColor.ToArgb() == warn.ToArgb(),
                    "Apply with no selection: status is amber, not red (" + status.ForeColor + ")");
                ret.Invoke(f1, null);
                Expect(status.Text == "Pick an interface first",
                    "Return to DHCP with no selection: same status wording (was '" + status.Text + "')");
                Expect(status.Text != "Failed to return to DHCP",
                    "Return to DHCP with no selection must not say it failed");
                Expect(status.ForeColor.ToArgb() == warn.ToArgb(),
                    "Return to DHCP with no selection: status is amber, not red (" + status.ForeColor + ")");
                // A real failure still uses the red EndBusy path.
                mf.GetMethod("EndBusy", F).Invoke(f1, new object[] { false, "Static IPs applied", "Failed to apply static IPs" });
                Expect(status.Text == "Failed to apply static IPs" && status.ForeColor.ToArgb() == err.ToArgb(),
                    "a real failure still shows red 'Failed to apply static IPs'");

                // 3. exact name match selects it and does not rewrite the file.
                string d2 = Path.Combine(root, "name"); Directory.CreateDirectory(d2);
                IList l2 = List(Ad("Ethernet", MacB, "Up"), Ad("Ethernet 4", MacA, "Up"));
                object f2 = NewForm(d2, "Ethernet 4", l2, out combo, out console);
                sel.Invoke(f2, null);
                Expect(combo.SelectedIndex == 1, "name match selects it");
                Expect(FileText(d2) == "Ethernet 4", "name match does not rewrite adapter.txt");

                // 4. renamed adapter: MAC match selects it, logs OK, saves the new name.
                string d3 = Path.Combine(root, "mac"); Directory.CreateDirectory(d3);
                IList l3 = List(Ad("Ethernet", MacB, "Up"), Ad("Ethernet 4", MacA, "Up"));
                object f3 = NewForm(d3, "Ethernet 3\r\nmac=" + MacA, l3, out combo, out console);
                sel.Invoke(f3, null);
                Expect(combo.SelectedIndex == 1, "MAC match selects the renamed adapter");
                string[] sv = Parse(FileText(d3));
                Expect(sv[0] == "Ethernet 4" && sv[1] == MacA, "MAC match saves the new name and keeps the MAC");
                Expect(console.Text.Contains("Ethernet 3") && console.Text.Contains("Ethernet 4") && console.Text.Contains("new name"),
                    "MAC match logs the old and new names");

                // 5. first run: first Up adapter selected, nothing saved.
                string d4 = Path.Combine(root, "first"); Directory.CreateDirectory(d4);
                IList l4 = List(Ad("A", MacA, "Down"), Ad("B", MacB, "Up"));
                object f4 = NewForm(d4, null, l4, out combo, out console);
                sel.Invoke(f4, null);
                Expect(combo.SelectedIndex == 1, "first run selects the first Up adapter");
                Expect(FileText(d4) == null, "first run does not save a guess");

                // 6. a user selection saves name + MAC.
                combo.SelectedIndex = 0;
                sv = Parse(FileText(d4));
                Expect(sv[0] == "A" && sv[1] == MacA, "a user selection saves the name and MAC");
                Expect(console.Text.Contains("Interface set to 'A' (remembered)."), "a user selection logs 'Interface set to'");

                // 7. Refresh re-runs the same logic: plug the adapter back in, Refresh finds it.
                string d5 = Path.Combine(root, "refresh"); Directory.CreateDirectory(d5);
                IList l5 = List(Ad("Ethernet", MacB, "Up"));
                object f5 = NewForm(d5, "Ethernet 9\r\nmac=" + MacA, l5, out combo, out console);
                sel.Invoke(f5, null);
                Expect(combo.SelectedIndex == -1, "refresh before plug-in: nothing selected");
                l5.Add(Ad("Ethernet 9", MacA, "Up"));
                combo.Items.Add("Ethernet 9");
                sel.Invoke(f5, null);
                Expect(combo.SelectedIndex == 1, "refresh after plug-in selects the remembered adapter");
            }
            finally { try { Directory.Delete(root, true); } catch { } }
        }

        [STAThread]
        static int Main()
        {
            MemT = typeof(IPbind.MainForm).Assembly.GetType("IPbind.AdapterMemory");
            AdT = typeof(IPbind.MainForm).Assembly.GetType("IPbind.Adapter");
            Pure();
            Form();
            Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAIL");
            return fails == 0 ? 0 : 1;
        }
    }
}
