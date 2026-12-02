// 2.3.149 (Andy, Dec 1 2026): the remembered adapter must survive a USB port
// change and must never be silently swapped for another adapter.
//  - adapter.txt keeps the Windows name on line 1 and "mac=<12 hex>" on line 2;
//    old name-only files still read.
//  - Load matches by name, then by MAC (and then re-saves the new name), and
//    when a remembered adapter is missing it selects NOTHING, warns, and leaves
//    adapter.txt alone. Only a first run (nothing saved) picks the first Up one.
//  - Selecting during load never saves; a user selection does.
//  - Apply / Return to DHCP refuse to run with no selection.
// 2.3.150 (Andy, Dec 1 2026): a missing remembered adapter also shows a popup at
// launch, once per launch, with "Don't remind me again" (adapter-popup-off.txt
// beside adapter.txt). The console WARN line is always logged, popup or not.
//  - shown once when missing; Refresh / Show all never re-pop it;
//  - not shown when the adapter is present by name or by MAC, or on first run;
//  - ticking the box writes adapter-popup-off.txt; with that file the popup is
//    suppressed but the WARN line still appears;
//  - the dialog's check box caption uses the same font as its message.
// 2.3.151 (Andy, Dec 1 2026): adapter.txt may hold a third line, desc=<Windows
// NetworkInterface.Description> (sanitized to a single line). Old name-only and
// name+mac files still read. A name or MAC match rewrites the file when the
// stored description is missing or different. The popup and the console WARN
// share AdapterMemory.MissingMessage:
//   name+desc+mac: '<name>' (<desc>, MAC AA-BB-CC-DD-EE-FF)
//   name+mac:      '<name>' (MAC AA-BB-CC-DD-EE-FF)
//   name only:     '<name>' (also when the MAC is missing, even if a desc exists)
// 2.3.152 (gilfoyle audit of 2.3.151, Andy via gilfoyle Dec 1 2026):
//  - M1: an empty adapter list still runs the resolution, WARN and popup.
//  - M2: a name match whose MAC differs from the saved MAC never wins; a unique
//    MAC match is preferred, else nothing is selected, a WARN names both MACs,
//    and adapter.txt is not rewritten.
//  - L4: About has "Show the missing-adapter popup at launch" to turn it back on
//    (2.3.153: replaced by "Reset dismissed warning popups", section I).
//  - L5: separate wording for not connected / MAC shared / hidden / changed.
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
            return Ad(name, mac, status, "Test adapter");
        }

        static object Ad(string name, string mac, string status, string desc)
        {
            object a = Activator.CreateInstance(AdT);
            AdT.GetField("Name", F).SetValue(a, name);
            AdT.GetField("Description", F).SetValue(a, desc);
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
            MethodInfo m = null;
            if (MemT != null)
                foreach (MethodInfo c in MemT.GetMethods(F))
                    if (c.Name == "Resolve" && c.GetParameters().Length == 4) m = c;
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
            if (m == null) return new string[] { "(missing)", "(missing)", "(missing)" };
            object[] args = new object[] { text, null, null, null };
            m.Invoke(null, args);
            return new string[] { (string)args[1], (string)args[2], (string)args[3] };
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
            Expect(p[0] == "Ethernet 3" && p[1] == null && p[2] == null, "old name-only adapter.txt still reads");
            p = Parse("Ethernet 3\r\nmac=" + MacA + "\r\n");
            Expect(p[0] == "Ethernet 3" && p[1] == MacA && p[2] == null, "legacy name + mac file still reads");
            p = Parse("  Ethernet 3  \nmac=00-11-22-33-44-55");
            Expect(p[0] == "Ethernet 3" && p[1] == MacA && p[2] == null, "padding and dashed MAC are tidied");
            p = Parse("");
            Expect(string.IsNullOrEmpty(p[0]) && p[1] == null && p[2] == null, "empty file means nothing saved");
            string f = Call("Format", "Ethernet 3", MacA, null);
            p = Parse(f);
            Expect(p[0] == "Ethernet 3" && p[1] == MacA && p[2] == null, "Format then Parse round-trips without a desc");
            Expect(Call("Format", "Ethernet 3", null, null).Trim() == "Ethernet 3", "no MAC and no desc writes the name only");
            const string DescA = "Intel(R) I210 Gigabit Network Connection";
            string f3 = Call("Format", "Ethernet 3", MacA, DescA);
            p = Parse(f3);
            Expect(p[0] == "Ethernet 3" && p[1] == MacA && p[2] == DescA, "name + mac + desc file round-trips");
            Expect(f3.Contains("mac=" + MacA) && f3.Contains("desc=" + DescA), "Format writes mac= and desc= lines");
            p = Parse("Ethernet 3\r\nmac=" + MacA + "\r\ndesc=" + DescA);
            Expect(p[0] == "Ethernet 3" && p[1] == MacA && p[2] == DescA, "3-line file reads in name, mac, desc order");
            p = Parse("Ethernet 3\ndesc=" + DescA + "\nmac=00-11-22-33-44-55");
            Expect(p[0] == "Ethernet 3" && p[1] == MacA && p[2] == DescA, "desc= before mac= still reads");
            p = Parse("Ethernet 3\ndesc=Realtek\r\n  USB GbE \n Family Controller");
            Expect(p[0] == "Ethernet 3" && p[2] == "Realtek", "desc is a single line; leftover lines are not joined");
            Expect(Call("SanitizeDesc", "Realtek\r\nUSB\tGbE  Family  Controller") == "Realtek USB GbE Family Controller",
                "SanitizeDesc collapses breaks and spaces to one line");
            Expect(Call("SanitizeDesc", "  \r\n\t  ") == null, "SanitizeDesc of only whitespace is empty");
            Expect(Call("SanitizeDesc", DescA) == DescA, "SanitizeDesc keeps (R) in the Windows description");
            Expect(Call("DisplayMac", "00:11:22:33:44:55") == "00-11-22-33-44-55", "DisplayMac is AA-BB-CC-DD-EE-FF");
            Expect(Call("NormalizeMac", "00:11:22:33:44:55") == MacA, "NormalizeMac strips separators");
            Expect(Call("NormalizeMac", "000000000000") == null, "all-zero MAC is not an identity");
            Expect(Call("NormalizeMac", "1234") == null, "short MAC is not an identity");

            string both = Call("MissingMessage", "Ethernet 9", DescA, MacA);
            string expectBoth = "The remembered adapter 'Ethernet 9' (" + DescA + ", MAC 00-11-22-33-44-55) isn\u2019t connected. Plug it in and click Refresh, or pick a different interface.";
            Expect(both == expectBoth, "MissingMessage with name, desc and MAC (got '" + both + "')");
            string macOnly = Call("MissingMessage", "Ethernet 9", null, MacA);
            string expectMac = "The remembered adapter 'Ethernet 9' (MAC 00-11-22-33-44-55) isn\u2019t connected. Plug it in and click Refresh, or pick a different interface.";
            Expect(macOnly == expectMac, "MissingMessage with name and MAC, no desc (got '" + macOnly + "')");
            string nameOnly = Call("MissingMessage", "Ethernet 9", null, null);
            string expectName = "The remembered adapter 'Ethernet 9' isn\u2019t connected. Plug it in and click Refresh, or pick a different interface.";
            Expect(nameOnly == expectName, "MissingMessage with name only (got '" + nameOnly + "')");
            string descNoMac = Call("MissingMessage", "Ethernet 9", DescA, null);
            Expect(descNoMac == nameOnly, "MissingMessage with desc but no MAC is just the name (got '" + descNoMac + "')");

            string r;
            IList list = List(Ad("Ethernet", MacB, "Up"), Ad("Ethernet 4", MacA, "Up"), Ad("Wi-Fi", MacC, "Up"));
            int i = Resolve("Ethernet 4", MacA, list, out r);
            Expect(i == 1 && r == "name", "exact name wins (" + i + "," + r + ")");
            i = Resolve("Ethernet 3", MacA, list, out r);
            Expect(i == 1 && r == "mac", "renamed adapter found by MAC (" + i + "," + r + ")");
            // M2 (was "name match beats a MAC that points elsewhere", a silent re-pin):
            // the saved MAC is unique elsewhere, so that adapter wins.
            i = Resolve("Ethernet 4", MacB, list, out r);
            Expect(i == 0 && r == "mac", "M2: name match with a different MAC prefers the unique MAC match (" + i + "," + r + ")");
            i = Resolve("Ethernet 4", "0102030405FF", list, out r);
            Expect(i == -1 && r == "conflict", "M2: name match with a different MAC and no MAC match selects nothing (" + i + "," + r + ")");
            i = Resolve("Ethernet 4", MacB, List(Ad("Ethernet 4", MacA, "Up"), Ad("X", MacB, "Up"), Ad("Y", MacB, "Up")), out r);
            Expect(i == -1 && r == "conflict", "M2: name match with a different MAC and two MAC matches selects nothing (" + i + "," + r + ")");
            i = Resolve("Ethernet 4", null, list, out r);
            Expect(i == 1 && r == "name", "old name-only file still matches by name (" + i + "," + r + ")");
            i = Resolve("Ethernet 4", MacA, List(Ad("Ethernet 4", null, "Up")), out r);
            Expect(i == 0 && r == "name", "adapter with no readable MAC still matches by name (" + i + "," + r + ")");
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
            Expect(i == -1 && r == "missing", "M1: no adapters at all is still a missing remembered adapter (" + i + "," + r + ")");
            i = Resolve(null, null, List(), out r);
            Expect(i == -1 && r == "first-run", "M1: first run with no adapters is not a missing adapter (" + i + "," + r + ")");
            i = Resolve("Ethernet 3", MacA, List(Ad("A", MacA, "Up"), Ad("B", MacA, "Up")), out r);
            Expect(i == -1 && r == "duplicate", "L5: two adapters share the MAC: ambiguous, select nothing, own reason (" + i + "," + r + ")");
            i = Resolve4("Wi-Fi", MacC, List(Ad("Ethernet", MacB, "Up")), List(Ad("Wi-Fi", MacC, "Up")), out r);
            Expect(i == -1 && r == "hidden", "L5: remembered adapter hidden by the filter (by name) (" + i + "," + r + ")");
            i = Resolve4("Old name", MacC, List(Ad("Ethernet", MacB, "Up")), List(Ad("Wi-Fi", MacC, "Up")), out r);
            Expect(i == -1 && r == "hidden", "L5: remembered adapter hidden by the filter (by MAC) (" + i + "," + r + ")");
            i = Resolve4("Ethernet 9", MacA, List(), List(Ad("Wi-Fi", MacC, "Up")), out r);
            Expect(i == -1 && r == "missing", "L5: hidden list without it is still not connected (" + i + "," + r + ")");

            // L5 wording, one per case, and headings.
            string dup = Call("DuplicateMacMessage", "Ethernet 9", DescA, MacA);
            Expect(dup == "IPbind didn\u2019t pick the remembered adapter 'Ethernet 9' (" + DescA + ", MAC 00-11-22-33-44-55) because more than one adapter in the list has that MAC address. Pick the right interface from the list.",
                "L5 duplicate-MAC wording (got '" + dup + "')");
            string hid = Call("HiddenMessage", "Wi-Fi", "Intel(R) Wi-Fi 6 AX201", MacC);
            Expect(hid == "The remembered adapter 'Wi-Fi' (Intel(R) Wi-Fi 6 AX201, MAC 0A-0B-0C-0D-0E-0F) is hidden because the list shows only wired, non-virtual adapters. Tick 'Show all adapters' to list it, or pick a different interface.",
                "L5 hidden wording points at Show all adapters (got '" + hid + "')");
            string con = Call("ConflictMessage", "Ethernet 4", DescA, MacB, "Realtek USB GbE Family Controller", MacA);
            Expect(con == "The name 'Ethernet 4' now belongs to a different adapter (Realtek USB GbE Family Controller, MAC 00-11-22-33-44-55) than the one IPbind remembers (" + DescA + ", MAC AA-BB-CC-DD-EE-FF), so nothing was selected. Plug in the remembered adapter and click Refresh, or pick an interface.",
                "M2/L5 conflict wording names both MACs (got '" + con + "')");
            string con2 = Call("ConflictMessage", "Ethernet 4", null, MacB, null, null);
            Expect(con2.Contains("(MAC unknown)") && con2.Contains("(MAC AA-BB-CC-DD-EE-FF)"), "conflict wording still names both MACs when one is unknown (got '" + con2 + "')");
            Expect(dup != both && hid != both && con != both && dup != hid, "L5: the four cases read differently");
            Expect(Call("Heading", "missing") == "Adapter not connected", "heading: missing");
            Expect(Call("Heading", "duplicate") == "Adapter MAC is shared", "heading: duplicate");
            Expect(Call("Heading", "hidden") == "Adapter is hidden", "heading: hidden");
            Expect(Call("Heading", "conflict") == "Adapter has changed", "heading: conflict");
        }

        static int Resolve4(string name, string mac, IList adapters, IList hidden, out string reason)
        {
            reason = "(helper missing)";
            MethodInfo m = null;
            if (MemT != null)
                foreach (MethodInfo c in MemT.GetMethods(F))
                    if (c.Name == "Resolve" && c.GetParameters().Length == 5) m = c;
            if (m == null) return -2;
            object[] args = new object[] { name, mac, adapters, hidden, null };
            int idx = (int)m.Invoke(null, args);
            reason = (string)args[4];
            return idx;
        }

        // ---- the real MainForm methods, driven without any real adapters ----
        static object NewForm(string dir, string saved, IList adapters, out ComboBox combo, out Control console)
        {
            Type mf = typeof(IPbind.MainForm);
            object form = FormatterServices.GetUninitializedObject(mf);
            mf.GetField("AppDir", F).SetValue(form, dir);
            mf.GetField("AdapterFile", F).SetValue(form, Path.Combine(dir, "adapter.txt"));
            FieldInfo pf = mf.GetField("AdapterPopupOffFile", F);
            if (pf != null) pf.SetValue(form, Path.Combine(dir, "adapter-popup-off.txt"));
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
                string missingWarn = Call("MissingMessage", "Ethernet 9", null, MacA);
                Expect(console.Text.Contains(missingWarn),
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

                // 3. exact name match selects it. A name-only or name+mac file
                // is rewritten with the live description (and MAC). A complete
                // matching file is left alone.
                string d2 = Path.Combine(root, "name"); Directory.CreateDirectory(d2);
                IList l2 = List(Ad("Ethernet", MacB, "Up"), Ad("Ethernet 4", MacA, "Up"));
                object f2 = NewForm(d2, "Ethernet 4", l2, out combo, out console);
                sel.Invoke(f2, null);
                Expect(combo.SelectedIndex == 1, "name match selects it");
                string[] bf = Parse(FileText(d2));
                Expect(bf[0] == "Ethernet 4" && bf[1] == MacA && bf[2] == "Test adapter",
                    "name match backfills mac + desc onto a name-only file");

                string d2b = Path.Combine(root, "name-mac"); Directory.CreateDirectory(d2b);
                object f2b = NewForm(d2b, "Ethernet 4\r\nmac=" + MacA, l2, out combo, out console);
                sel.Invoke(f2b, null);
                bf = Parse(FileText(d2b));
                Expect(bf[0] == "Ethernet 4" && bf[1] == MacA && bf[2] == "Test adapter",
                    "name match backfills desc onto a name+mac file and keeps the MAC");

                string complete = Call("Format", "Ethernet 4", MacA, "Test adapter");
                string d2c = Path.Combine(root, "name-complete"); Directory.CreateDirectory(d2c);
                object f2c = NewForm(d2c, complete, l2, out combo, out console);
                string beforeComplete = FileText(d2c);
                sel.Invoke(f2c, null);
                Expect(FileText(d2c) == beforeComplete, "name match does not rewrite adapter.txt when name, mac and desc already match");

                string d2d = Path.Combine(root, "name-stale-desc"); Directory.CreateDirectory(d2d);
                object f2d = NewForm(d2d, Call("Format", "Ethernet 4", MacA, "Old description"), l2, out combo, out console);
                sel.Invoke(f2d, null);
                bf = Parse(FileText(d2d));
                Expect(bf[0] == "Ethernet 4" && bf[1] == MacA && bf[2] == "Test adapter",
                    "name match rewrites a stored description that no longer matches");

                // 4. renamed adapter: MAC match selects it, logs OK, saves the new name.
                string d3 = Path.Combine(root, "mac"); Directory.CreateDirectory(d3);
                IList l3 = List(Ad("Ethernet", MacB, "Up"), Ad("Ethernet 4", MacA, "Up"));
                object f3 = NewForm(d3, "Ethernet 3\r\nmac=" + MacA, l3, out combo, out console);
                sel.Invoke(f3, null);
                Expect(combo.SelectedIndex == 1, "MAC match selects the renamed adapter");
                string[] sv = Parse(FileText(d3));
                Expect(sv[0] == "Ethernet 4" && sv[1] == MacA && sv[2] == "Test adapter", "MAC match saves the new name, keeps the MAC, and writes the desc");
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
                Expect(sv[0] == "A" && sv[1] == MacA && sv[2] == "Test adapter", "a user selection saves the name, MAC and desc");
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

                // 8. M2: the saved name now belongs to a different NIC and no adapter
                // has the saved MAC: nothing selected, WARN names both MACs, file untouched.
                string d6 = Path.Combine(root, "conflict"); Directory.CreateDirectory(d6);
                string savedConflict = Call("Format", "Ethernet 4", MacB, "Old USB adapter");
                object f6 = NewForm(d6, savedConflict, List(Ad("Ethernet", MacC, "Up"), Ad("Ethernet 4", MacA, "Up", "Other NIC")), out combo, out console);
                sel.Invoke(f6, null);
                Expect(combo.SelectedIndex == -1, "M2: name reused by another NIC: nothing selected (index " + combo.SelectedIndex + ")");
                Expect(FileText(d6) == savedConflict, "M2: adapter.txt is not re-pinned");
                Expect(console.Text.Contains(Call("ConflictMessage", "Ethernet 4", "Old USB adapter", MacB, "Other NIC", MacA)) && console.Text.Contains("WARN"),
                    "M2: WARN with the conflict wording");
                Expect(console.Text.Contains("AA-BB-CC-DD-EE-FF") && console.Text.Contains("00-11-22-33-44-55"), "M2: WARN names both MACs");
                Expect((string)mf.GetField("pendingMissingHeading", F).GetValue(f6) == "Adapter has changed", "M2: popup heading is 'Adapter has changed'");

                // 9. M2: the saved MAC is unique under another name: that one is
                // selected, re-saved with an OK line that says what happened.
                string d7 = Path.Combine(root, "conflict-mac"); Directory.CreateDirectory(d7);
                object f7 = NewForm(d7, Call("Format", "Ethernet 4", MacB, "Old USB adapter"),
                    List(Ad("Ethernet 4", MacA, "Up", "Other NIC"), Ad("Ethernet 7", MacB, "Up", "Old USB adapter")), out combo, out console);
                sel.Invoke(f7, null);
                Expect(combo.SelectedIndex == 1, "M2: unique MAC match under another name is selected");
                string[] cv = Parse(FileText(d7));
                Expect(cv[0] == "Ethernet 7" && cv[1] == MacB, "M2: file follows the MAC, not the reused name");
                Expect(console.Text.Contains("now belongs to a different adapter") && console.Text.Contains("OK"), "M2: OK line explains the reused name");

                // 10. name match never swaps the saved MAC for another adapter's MAC.
                string d8 = Path.Combine(root, "name-nomac"); Directory.CreateDirectory(d8);
                object f8 = NewForm(d8, Call("Format", "Ethernet 4", MacA, "Old"), List(Ad("Ethernet 4", null, "Up", "New desc")), out combo, out console);
                sel.Invoke(f8, null);
                cv = Parse(FileText(d8));
                Expect(combo.SelectedIndex == 0 && cv[1] == MacA && cv[2] == "New desc", "name match on an adapter with no MAC keeps the saved MAC");

                // 11. L5: duplicate MAC and hidden wording reach the WARN line.
                string d9 = Path.Combine(root, "dup"); Directory.CreateDirectory(d9);
                object f9 = NewForm(d9, "Ethernet 9\r\nmac=" + MacA, List(Ad("A", MacA, "Up"), Ad("B", MacA, "Up")), out combo, out console);
                sel.Invoke(f9, null);
                Expect(combo.SelectedIndex == -1 && console.Text.Contains(Call("DuplicateMacMessage", "Ethernet 9", null, MacA)),
                    "L5: duplicate MAC: nothing selected, duplicate wording in the WARN");
                Expect((string)mf.GetField("pendingMissingHeading", F).GetValue(f9) == "Adapter MAC is shared", "L5: duplicate heading");
                string d10 = Path.Combine(root, "hidden"); Directory.CreateDirectory(d10);
                object f10 = NewForm(d10, "Wi-Fi\r\nmac=" + MacC, List(Ad("Ethernet", MacB, "Up")), out combo, out console);
                mf.GetField("hiddenAdapters", F).SetValue(f10, List(Ad("Wi-Fi", MacC, "Up")));
                sel.Invoke(f10, null);
                Expect(combo.SelectedIndex == -1 && console.Text.Contains(Call("HiddenMessage", "Wi-Fi", null, MacC)),
                    "L5: hidden: nothing selected, hidden wording in the WARN");
                Expect(!console.Text.Contains("isn\u2019t connected"), "L5: hidden is not called 'isn't connected'");

                // 12. M1: an empty list still warns and queues the popup.
                MethodInfo finish = mf.GetMethod("FinishAdapterList", F);
                Expect(finish != null, "M1: MainForm.FinishAdapterList exists");
                if (finish != null)
                {
                    string d11 = Path.Combine(root, "empty"); Directory.CreateDirectory(d11);
                    string savedEmpty = Call("Format", "Test-LAN", MacA, "Realtek USB GbE Family Controller");
                    object f11 = NewForm(d11, savedEmpty, List(), out combo, out console);
                    MethodInfo show11 = WirePopup(f11);
                    hookCalls = new List<string>(); hookTick = false;
                    finish.Invoke(f11, null);
                    string emptyWarn = Call("MissingMessage", "Test-LAN", "Realtek USB GbE Family Controller", MacA);
                    Expect(console.Text.Contains("No wired LAN interfaces found."), "M1: empty list still says no wired interfaces");
                    Expect(console.Text.Contains(emptyWarn), "M1: empty list logs the missing-adapter WARN");
                    show11.Invoke(f11, null);
                    Expect(hookCalls.Count == 1 && hookCalls[0] == emptyWarn, "M1: empty list shows the launch popup once");
                    Expect(FileText(d11) == savedEmpty, "M1: empty list leaves adapter.txt alone");
                    string d12 = Path.Combine(root, "empty-first"); Directory.CreateDirectory(d12);
                    object f12 = NewForm(d12, null, List(), out combo, out console);
                    MethodInfo show12 = WirePopup(f12);
                    hookCalls = new List<string>();
                    finish.Invoke(f12, null); show12.Invoke(f12, null);
                    Expect(hookCalls.Count == 0 && !console.Text.Contains("remembered adapter"), "M1: empty list on first run: no popup, no missing WARN");
                }
            }
            finally { try { Directory.Delete(root, true); } catch { } }
        }


        // ---- the launch popup (2.3.150) ----
        static List<string> hookCalls;
        static bool hookTick;
        static bool Prompt(string name) { hookCalls.Add(name); return hookTick; }

        // Wires the test prompt in place of the real dialog; returns the pending-popup call.
        static MethodInfo WirePopup(object form)
        {
            Type mf = typeof(IPbind.MainForm);
            FieldInfo hf = mf.GetField("AdapterMissingPrompt", F);
            if (hf == null) return null;
            hf.SetValue(form, new Func<string, bool>(Prompt));
            return mf.GetMethod("ShowAdapterMissingPopupIfNeeded", F);
        }

        // Own Visible flag (the form is never shown, so Control.Visible is false).
        static bool Vis(Control c)
        {
            MethodInfo g = typeof(Control).GetMethod("GetState", BindingFlags.Instance | BindingFlags.NonPublic, null, new Type[] { typeof(int) }, null);
            return g != null ? (bool)g.Invoke(c, new object[] { 0x2 }) : c.Visible;
        }

        static bool Exists(string dir) { return File.Exists(Path.Combine(dir, "adapter-popup-off.txt")); }

        static void Popup()
        {
            Type mf = typeof(IPbind.MainForm);
            Type dlg = mf.Assembly.GetType("IPbind.AdapterMissingForm");
            Expect(dlg != null, "AdapterMissingForm exists");
            Expect(mf.GetField("AdapterMissingPrompt", F) != null, "MainForm has the AdapterMissingPrompt test seam");
            MethodInfo sel = mf.GetMethod("SelectRemembered", F);
            string root = Path.Combine(Path.GetTempPath(), "ipbind-adapterpopup-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                ComboBox combo; Control console;
                string warnLine = Call("MissingMessage", "Ethernet 9", null, MacA);

                // A. missing: popup once at launch, never again on Refresh / Show all.
                string dA = Path.Combine(root, "a"); Directory.CreateDirectory(dA);
                IList lA = List(Ad("Ethernet", MacB, "Up"));
                object fA = NewForm(dA, "Ethernet 9\r\nmac=" + MacA, lA, out combo, out console);
                MethodInfo showA = WirePopup(fA);
                Expect(showA != null, "MainForm.ShowAdapterMissingPopupIfNeeded exists");
                if (showA == null) return;
                hookCalls = new List<string>(); hookTick = false;
                sel.Invoke(fA, null);
                Expect(hookCalls.Count == 0, "popup: nothing shown while the window is still loading (" + hookCalls.Count + ")");
                showA.Invoke(fA, null);   // what OnShown does
                Expect(hookCalls.Count == 1 && hookCalls[0] == warnLine, "popup: shown once at launch with the missing-adapter message");
                sel.Invoke(fA, null); showA.Invoke(fA, null);   // Refresh, still missing
                sel.Invoke(fA, null); showA.Invoke(fA, null);   // Refresh again / Show all
                Expect(hookCalls.Count == 1, "popup: Refresh while still missing does not pop it again (" + hookCalls.Count + ")");
                Expect(!Exists(dA), "popup: not ticked, so no adapter-popup-off.txt");
                Expect(console.Text.Contains(warnLine), "popup: console WARN line still logged");

                // B. present by name: no popup.
                string dB = Path.Combine(root, "b"); Directory.CreateDirectory(dB);
                object fB = NewForm(dB, "Ethernet 4", List(Ad("Ethernet 4", MacA, "Up")), out combo, out console);
                MethodInfo showB = WirePopup(fB);
                hookCalls = new List<string>();
                sel.Invoke(fB, null); showB.Invoke(fB, null);
                Expect(hookCalls.Count == 0, "popup: not shown when the adapter is present by name");

                // C. present by MAC under a new name: no popup.
                string dC = Path.Combine(root, "c"); Directory.CreateDirectory(dC);
                object fC = NewForm(dC, "Ethernet 3\r\nmac=" + MacA, List(Ad("Ethernet 4", MacA, "Up")), out combo, out console);
                MethodInfo showC = WirePopup(fC);
                hookCalls = new List<string>();
                sel.Invoke(fC, null); showC.Invoke(fC, null);
                Expect(hookCalls.Count == 0, "popup: not shown when the adapter is found by MAC");

                // D. first run, no adapter.txt: no popup, no WARN.
                string dD = Path.Combine(root, "d"); Directory.CreateDirectory(dD);
                object fD = NewForm(dD, null, List(Ad("Ethernet", MacB, "Up")), out combo, out console);
                MethodInfo showD = WirePopup(fD);
                hookCalls = new List<string>();
                sel.Invoke(fD, null); showD.Invoke(fD, null);
                Expect(hookCalls.Count == 0, "popup: not shown on first run with no adapter.txt");
                Expect(!console.Text.Contains("isn't connected"), "popup: no missing-adapter WARN on first run");

                // E. ticking "Don't remind me again" writes the setting; next launch: no popup, WARN still there.
                string dE = Path.Combine(root, "e"); Directory.CreateDirectory(dE);
                object fE = NewForm(dE, "Ethernet 9\r\nmac=" + MacA, List(Ad("Ethernet", MacB, "Up")), out combo, out console);
                MethodInfo showE = WirePopup(fE);
                hookCalls = new List<string>(); hookTick = true;
                sel.Invoke(fE, null); showE.Invoke(fE, null);
                Expect(hookCalls.Count == 1, "suppress: popup shown the first time");
                Expect(Exists(dE), "suppress: ticking the box writes adapter-popup-off.txt next to adapter.txt");
                string[] av = Parse(FileText(dE));
                Expect(av[0] == "Ethernet 9" && av[1] == MacA && av[2] == null, "suppress: adapter.txt is untouched");
                object fE2 = NewForm(dE, null, List(Ad("Ethernet", MacB, "Up")), out combo, out console);   // relaunch, same folder
                MethodInfo showE2 = WirePopup(fE2);
                hookCalls = new List<string>(); hookTick = false;
                sel.Invoke(fE2, null); showE2.Invoke(fE2, null);
                Expect(hookCalls.Count == 0, "suppress: relaunch with the flag file shows no popup");
                Expect(console.Text.Contains(warnLine) && console.Text.Contains("WARN"),
                    "suppress: relaunch still logs the console WARN line");

                // F. picking another adapter replaces the remembered one, so the popup stops by itself.
                string dF = Path.Combine(root, "f"); Directory.CreateDirectory(dF);
                IList lF = List(Ad("Ethernet", MacB, "Up"), Ad("Wi-Fi", MacC, "Up"));
                object fF = NewForm(dF, "Ethernet 9\r\nmac=" + MacA, lF, out combo, out console);
                sel.Invoke(fF, null);
                combo.SelectedIndex = 0;
                object fF2 = NewForm(dF, null, lF, out combo, out console);
                MethodInfo showF2 = WirePopup(fF2);
                hookCalls = new List<string>();
                sel.Invoke(fF2, null); showF2.Invoke(fF2, null);
                Expect(hookCalls.Count == 0, "pick another adapter: next launch has no popup");

                // G. the dialog itself: text, default state, and one font for message and check box caption.
                if (dlg != null)
                    using (Form owner = new Form())
                    using (Form d = (Form)Activator.CreateInstance(dlg, F, null, new object[] { owner, true, 1f, "Ethernet 9", null, null }, null))
                    {
                        Label msg = (Label)dlg.GetField("message", F).GetValue(d);
                        Label cap = (Label)dlg.GetField("dontRemindLabel", F).GetValue(d);
                        CheckBox box = (CheckBox)dlg.GetField("dontRemindBox", F).GetValue(d);
                        Expect(msg.Text == Call("MissingMessage", "Ethernet 9", null, null),
                            "dialog text for name only (got '" + msg.Text + "')");
                        Expect(cap.Text == "Don\u2019t remind me again", "dialog check box caption (got '" + cap.Text + "')");
                        Expect(!box.Checked, "dialog check box starts unticked");
                        Expect(cap.Font.Name == msg.Font.Name && cap.Font.Size == msg.Font.Size && cap.Font.Style == msg.Font.Style,
                            "dialog: check box caption font matches the message font (" + cap.Font.Name + " " + cap.Font.Size + " vs " + msg.Font.Name + " " + msg.Font.Size + ")");
                        Expect(cap.ForeColor == msg.ForeColor, "dialog: check box caption color matches the message color");
                        Expect(d.Text == IPbind.BuildInfo.AppName + " - Adapter not connected", "dialog title (got '" + d.Text + "')");
                        Expect(d.AcceptButton != null && d.CancelButton != null, "dialog: Enter and Esc both close it");
                    }
                if (dlg != null)
                    using (Form owner2 = new Form())
                    using (Form d2 = (Form)Activator.CreateInstance(dlg, F, null, new object[] { owner2, true, 1f, "Ethernet 9", "Realtek USB GbE Family Controller", MacA }, null))
                    {
                        Label msg2 = (Label)dlg.GetField("message", F).GetValue(d2);
                        Expect(msg2.Text.Replace('\u00A0', ' ') == Call("MissingMessage", "Ethernet 9", "Realtek USB GbE Family Controller", MacA),
                            "dialog text for name, desc and MAC (got '" + msg2.Text + "')");
                        Expect(msg2.Text.Contains("MAC\u00A000-11-22-33-44-55"),
                            "2.3.152: the dialog keeps 'MAC' with its address (no-break space)");
                    }

                // H. 2.3.152 L5: the dialog heading and window title follow the reason.
                if (dlg != null)
                    using (Form owner3 = new Form())
                    using (Form d3 = (Form)Activator.CreateInstance(dlg, F, null, new object[] { owner3, true, 1f, "Adapter has changed", "body" }, null))
                    {
                        Label t3 = (Label)dlg.GetField("title", F).GetValue(d3);
                        Expect(t3.Text == "Adapter has changed" && d3.Text == IPbind.BuildInfo.AppName + " - Adapter has changed",
                            "dialog heading and title follow the reason (got '" + t3.Text + "' / '" + d3.Text + "')");
                    }

                // I. 2.3.153: About "Reset dismissed warning popups" replaces the 2.3.152
                // popup check box. It clears every dismissed-popup flag file.
                Type about = mf.Assembly.GetType("IPbind.AboutForm");
                Type dp = mf.Assembly.GetType("IPbind.DismissedPopups");
                string[] names = (string[])dp.GetField("FileNames", F).GetValue(null);
                Expect(names.Length == 2 && names[0] == "dhcp-reminder-dismissed.txt" && names[1] == "adapter-popup-off.txt",
                    "reset: the dismissable popups are the DHCP reminder and the missing-adapter popup (got " + string.Join(",", names) + ")");
                string dI = Path.Combine(root, "i"); Directory.CreateDirectory(dI);
                string[] flags = (string[])dp.GetMethod("FilesIn", F).Invoke(null, new object[] { dI });
                string upd = Path.Combine(dI, "update-check.txt");
                File.WriteAllText(flags[0], "Return to DHCP reminder dismissed in v2.3.152b\r\n");
                File.WriteAllText(flags[1], "Adapter-missing popup turned off in v2.3.152b\r\n");
                using (Form owner4 = new Form())
                using (Form a = (Form)Activator.CreateInstance(about, F, null, new object[] { owner4, true, 1f, upd, flags }, null))
                {
                    Button rb = (Button)about.GetField("resetPopupsButton", F).GetValue(a);
                    Button cb = (Button)about.GetField("checkButton", F).GetValue(a);
                    Label ll = (Label)about.GetField("launchCheckLabel", F).GetValue(a);
                    Label tl = (Label)about.GetField("tagline", F).GetValue(a);
                    Label st = (Label)about.GetField("statusLabel", F).GetValue(a);
                    Expect(about.GetField("popupCheckBox", F) == null, "reset: the 2.3.152 popup check box is gone");
                    Expect(Vis(rb) && rb.Enabled, "reset: with dismissed popups the button is shown and enabled");
                    Expect(rb.Text == "Reset dismissed warning popups", "reset: caption (got '" + rb.Text + "')");
                    Expect(rb.Font.Name == cb.Font.Name && rb.Font.Size == cb.Font.Size && rb.Font.Style == cb.Font.Style,
                        "reset: same font, size and weight as Check for updates");
                    Expect(rb.BackColor == cb.BackColor && rb.ForeColor == cb.ForeColor && rb.FlatStyle == cb.FlatStyle
                        && rb.FlatAppearance.BorderColor == cb.FlatAppearance.BorderColor && rb.Height == cb.Height,
                        "reset: same style, colors and height as Check for updates");
                    Expect(rb.Left == tl.Left && rb.Top >= ll.Bottom, "reset: left-aligned with the body, below the update row");
                    about.GetMethod("ResetPopupsClicked", F).Invoke(a, new object[] { rb, EventArgs.Empty });
                    Expect(!File.Exists(flags[0]) && !File.Exists(flags[1]), "reset: clicking deletes both flag files");
                    Expect(!rb.Enabled, "reset: the button is disabled once nothing is dismissed");
                    Expect(st.Text == "Warning popups will show again.", "reset: status line (got '" + st.Text + "')");
                    Expect(!File.Exists(upd), "reset: never touches update-check.txt");
                }
                using (Form owner5 = new Form())
                using (Form a2 = (Form)Activator.CreateInstance(about, F, null, new object[] { owner5, true, 1f, upd, flags }, null))
                {
                    Button rb2 = (Button)about.GetField("resetPopupsButton", F).GetValue(a2);
                    Expect(Vis(rb2) && !rb2.Enabled, "reset: with nothing dismissed the button is shown but disabled");
                }
                File.WriteAllText(flags[1], "x");
                using (Form owner6 = new Form())
                using (Form a4 = (Form)Activator.CreateInstance(about, F, null, new object[] { owner6, true, 1f, upd, flags }, null))
                {
                    Button rb4 = (Button)about.GetField("resetPopupsButton", F).GetValue(a4);
                    Expect(rb4.Enabled, "reset: one dismissed popup is enough to enable it");
                    about.GetMethod("ResetPopupsClicked", F).Invoke(a4, new object[] { rb4, EventArgs.Empty });
                    Expect(!File.Exists(flags[1]) && !rb4.Enabled, "reset: clears the single flag and disables");
                }
                using (Form owner7 = new Form())
                using (Form a3 = (Form)Activator.CreateInstance(about, F, null, new object[] { owner7, true, 1f, upd }, null))
                    Expect(!Vis((Button)about.GetField("resetPopupsButton", F).GetValue(a3)), "reset: the 4-argument About (no files) hides the button");
                // 2.3.156: the Beta note is one paragraph naming country and state or
                // province from the start (no bolted-on sentence); prod is country-only.
                MethodInfo pt = about.GetMethod("PrivacyText", F);
                string pb = (string)pt.Invoke(null, new object[] { true });
                string pp = (string)pt.Invoke(null, new object[] { false });
                string[] pbl = pb.Split(new string[] { "\r\n" }, StringSplitOptions.None);
                Expect(pbl.Length == 2 && pbl[1].StartsWith("It counts only the country and state or province the request came from,", StringComparison.Ordinal)
                    && pb.IndexOf("The Beta also counts", StringComparison.Ordinal) < 0,
                    "privacy: Beta names country and state/province in one paragraph (got '" + pb + "')");
                Expect(pp.Split(new string[] { "\r\n" }, StringSplitOptions.None).Length == 2 && pp.IndexOf("state", StringComparison.Ordinal) < 0,
                    "privacy: prod text is unchanged (two lines, no state/province)");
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
            Popup();
            Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAIL");
            return fails == 0 ? 0 : 1;
        }
    }
}
