// 2.3.148: every IPbind window paints its own title bar in its BackColor, so
// the caption is the same dark surface whether the window is active or not
// (DWMWA_CAPTION_COLOR 35, DWMWA_BORDER_COLOR 34, DWMWA_TEXT_COLOR 36). Windows
// cannot read caption colors back (DwmGetWindowAttribute 35 is E_INVALIDARG),
// so the test records the real calls through WindowTheme.SetWindowAttribute.
// Also: the "Before you start" dialog has its own title, not just "IPbind".
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace IPbindTest
{
    static class TitleBarTest
    {
        const BindingFlags F = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        static int fails;
        static readonly Dictionary<IntPtr, Dictionary<int, int>> calls = new Dictionary<IntPtr, Dictionary<int, int>>();

        static void Expect(bool cond, string name)
        {
            Console.WriteLine((cond ? "PASS " : "FAIL ") + name);
            if (!cond) fails++;
        }

        static int Record(IntPtr hwnd, int attr, int value)
        {
            Dictionary<int, int> d;
            if (!calls.TryGetValue(hwnd, out d)) { d = new Dictionary<int, int>(); calls[hwnd] = d; }
            d[attr] = value;
            return 0;
        }

        static int ColorRef(Color c) { return c.R | (c.G << 8) | (c.B << 16); }

        static void CheckForm(string name, Form f)
        {
            IntPtr h = f.Handle;   // creates the handle, so OnHandleCreated runs
            Dictionary<int, int> d;
            calls.TryGetValue(h, out d);
            int want = ColorRef(f.BackColor);
            int v;
            Expect(d != null && d.TryGetValue(35, out v) && v == want,
                name + ": caption color (35) equals BackColor " + f.BackColor);
            Expect(d != null && d.TryGetValue(34, out v) && v == want,
                name + ": border color (34) equals BackColor");
            Expect(d != null && d.TryGetValue(36, out v) && v != want,
                name + ": caption text color (36) is set and readable");
        }

        [STAThread]
        static int Main()
        {
            Type theme = typeof(IPbind.MainForm).Assembly.GetType("IPbind.WindowTheme");
            FieldInfo hook = theme.GetField("SetWindowAttribute", F);
            Expect(hook != null, "WindowTheme.SetWindowAttribute exists (one path for every DWM title bar call)");
            using (Form titleOwner = new Form())
            using (Form titled = (Form)Activator.CreateInstance(
                typeof(IPbind.MainForm).Assembly.GetType("IPbind.DhcpReminderForm"), F, null,
                new object[] { titleOwner, true, 1f }, null))
                Expect(titled.Text == IPbind.BuildInfo.AppName + " - Before you start",
                    "Before you start dialog title is '" + IPbind.BuildInfo.AppName + " - Before you start' (got '" + titled.Text + "')");
            if (hook != null)
            {
                hook.SetValue(null, Delegate.CreateDelegate(hook.FieldType,
                    typeof(TitleBarTest).GetMethod("Record", F)));

                Form owner = new Form();
                string tmp = Path.Combine(Path.GetTempPath(), "ipbind-titlebar-test-" + Guid.NewGuid().ToString("N") + ".txt");

                using (Form about = (Form)Activator.CreateInstance(
                    typeof(IPbind.MainForm).Assembly.GetType("IPbind.AboutForm"), F, null,
                    new object[] { owner, true, 1f, tmp }, null))
                    CheckForm("About", about);

                using (Form consent = (Form)Activator.CreateInstance(
                    typeof(IPbind.MainForm).Assembly.GetType("IPbind.PrivacyConsentForm"), F, null,
                    new object[] { true, 1f }, null))
                    CheckForm("Privacy", consent);

                using (Form reminder = (Form)Activator.CreateInstance(
                    typeof(IPbind.MainForm).Assembly.GetType("IPbind.DhcpReminderForm"), F, null,
                    new object[] { owner, true, 1f }, null))
                {
                    CheckForm("Before you start", reminder);
                }

                using (Form missing = (Form)Activator.CreateInstance(
                    typeof(IPbind.MainForm).Assembly.GetType("IPbind.AdapterMissingForm"), F, null,
                    new object[] { owner, true, 1f, "Ethernet 9" }, null))
                    CheckForm("Adapter not connected", missing);

                // MainForm themes itself after its handle exists (ApplyDark), so the
                // caption must follow later BackColor changes too.
                using (Form plain = new Form())
                {
                    plain.BackColor = Color.White;
                    IntPtr h = plain.Handle;
                    theme.GetMethod("ApplyTitleBar", F).Invoke(null, new object[] { plain, true });
                    plain.BackColor = Color.FromArgb(32, 32, 32);
                    CheckForm("Main (BackColor set after handle)", plain);
                }

                Type upd = typeof(IPbind.MainForm).Assembly.GetType("IPbind.UpdateChecker");
                MethodInfo finishing = upd == null ? null : upd.GetMethod("CreateFinishingUpdateForm", F);
                Expect(finishing != null, "CreateFinishingUpdateForm found");
                if (finishing != null)
                    using (Form fin = (Form)finishing.Invoke(null, null))
                        if (IPbind.WindowTheme.IsAppDark()) CheckForm("Finishing update", fin);
                        else Console.WriteLine("SKIP Finishing update form (light app theme on this machine)");
                try { File.Delete(tmp); } catch { }
            }
            Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAIL");
            return fails == 0 ? 0 : 1;
        }
    }
}
