using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;

// Drives the real installer and uninstaller for the uninstall/reinstall regression.
static class UninstallReinstallTest
{
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);

    static string appName;

    static int Main(string[] args)
    {
        SetThreadDpiAwarenessContext(new IntPtr(-4));
        try
        {
            if (args.Length < 4) throw new ArgumentException("usage: uninstall|probe appName exe out [dir] [screenshot]");
            appName = args[1];
            if (args[0] == "uninstall") return Uninstall(args[2], args[3]);
            if (args[0] == "probe") return Probe(args[2], args[3], args[4]);
            if (args[0] == "app") return RunApp(args[2]);
            throw new ArgumentException("unknown mode");
        }
        catch (Exception ex) { Console.WriteLine("ERROR " + ex); return 2; }
    }

    static List<AutomationElement> Windows()
    {
        var result = new List<AutomationElement>();
        foreach (AutomationElement w in AutomationElement.RootElement.FindAll(TreeScope.Children, Condition.TrueCondition))
        {
            try
            {
                string n = w.Current.Name ?? "";
                string pn = "";
                try { pn = Process.GetProcessById(w.Current.ProcessId).ProcessName; } catch { }
                if (n.StartsWith("Setup - " + appName, StringComparison.OrdinalIgnoreCase) ||
                    n.Equals("Uninstall " + appName, StringComparison.OrdinalIgnoreCase) ||
                    n.Equals("Folder Exists", StringComparison.OrdinalIgnoreCase) ||
                    n.Equals(appName + " Uninstall", StringComparison.OrdinalIgnoreCase) ||
                    pn.StartsWith("_unins", StringComparison.OrdinalIgnoreCase) ||
                    pn.StartsWith("IPbind-Installer", StringComparison.OrdinalIgnoreCase) ||
                    (pn.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) && n.IndexOf(appName, StringComparison.OrdinalIgnoreCase) >= 0))
                    result.Add(w);
            }
            catch (ElementNotAvailableException) { }
        }
        return result;
    }

    static string Name(AutomationElement e)
    {
        try { return (e.Current.Name ?? "").Replace("&", "").Trim(); }
        catch { return ""; }
    }
    static string Cls(AutomationElement e)
    {
        try { return e.Current.ClassName ?? ""; }
        catch { return ""; }
    }
    static List<AutomationElement> All(AutomationElement root)
    {
        var r = new List<AutomationElement>();
        try
        {
            foreach (AutomationElement e in root.FindAll(TreeScope.Descendants, Condition.TrueCondition))
                r.Add(e);
        }
        catch (ElementNotAvailableException) { }
        return r;
    }
    static string Text(AutomationElement root)
    {
        var s = new StringBuilder(Name(root));
        foreach (var e in All(root))
        {
            string n = Name(e);
            if (n.Length > 0) s.Append(" | ").Append(n);
        }
        return s.ToString();
    }
    static AutomationElement Button(AutomationElement root, params string[] names)
    {
        if (root == null) return null;
        var list = All(root);
        foreach (string name in names)
            foreach (var e in list)
            {
                string c = Cls(e);
                if ((c == "TNewButton" || c == "Button" || c == "TButton") &&
                    string.Equals(Name(e), name, StringComparison.OrdinalIgnoreCase))
                    return e;
            }
        return null;
    }
    static bool Enabled(AutomationElement e)
    {
        try { return e != null && e.Current.IsEnabled && !e.Current.IsOffscreen; }
        catch { return false; }
    }
    static void Click(AutomationElement e)
    {
        if (e == null) throw new Exception("control to click not found");
        IntPtr h = new IntPtr(e.Current.NativeWindowHandle);
        if (h != IntPtr.Zero) PostMessage(h, 0x00F5, IntPtr.Zero, IntPtr.Zero);
        else ((InvokePattern)e.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
    }
    static AutomationElement FindWindow(Func<AutomationElement, bool> pred)
    {
        var roots = Windows();
        foreach (var w in roots)
        {
            if (pred(w)) return w;
            foreach (var e in All(w))
            {
                try
                {
                    if (e.Current.ControlType == ControlType.Window && pred(e)) return e;
                }
                catch (ElementNotAvailableException) { }
            }
        }
        return null;
    }
    static void Shot(AutomationElement w, string path)
    {
        if (string.IsNullOrEmpty(path) || w == null) return;
        IntPtr h = new IntPtr(w.Current.NativeWindowHandle);
        SetForegroundWindow(h);
        Thread.Sleep(300);
        RECT r;
        GetWindowRect(h, out r);
        using (var b = new Bitmap(Math.Max(1, r.R - r.L), Math.Max(1, r.B - r.T)))
        using (var g = Graphics.FromImage(b))
        {
            g.CopyFromScreen(r.L, r.T, 0, 0, b.Size);
            b.Save(path, ImageFormat.Png);
        }
        Console.WriteLine("SHOT " + path);
    }

    static int Uninstall(string exe, string shot)
    {
        Process.Start(new ProcessStartInfo(exe, "/SILENT /IPBINDPROMPT") { UseShellExecute = false });
        AutomationElement dlg = null;
        DateTime end = DateTime.Now.AddSeconds(30);
        while (DateTime.Now < end && dlg == null)
        {
            dlg = FindWindow(delegate(AutomationElement w) { return Name(w) == "Uninstall " + appName; });
            if (dlg == null) Thread.Sleep(300);
        }
        if (dlg == null) throw new Exception("uninstall prompt not found");
        Thread.Sleep(500);
        AutomationElement box = null;
        foreach (var e in All(dlg))
            if (Cls(e) == "TNewCheckBox") { box = e; break; }
        if (box == null)
        {
            // Older prompts may still expose a check box through UIA.
            box = dlg.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.CheckBox));
        }
        if (box == null) throw new Exception("remove-data checkbox not found: " + Text(dlg));
        IntPtr bh = new IntPtr(box.Current.NativeWindowHandle);
        AutomationElement dataLabel = null;
        foreach (var e in All(dlg))
            if (Cls(e) == "TNewStaticText" && Name(e).StartsWith("Also remove all", StringComparison.OrdinalIgnoreCase))
            { dataLabel = e; break; }
        if (dataLabel != null && dataLabel.Current.NativeWindowHandle != 0)
        {
            IntPtr lh = new IntPtr(dataLabel.Current.NativeWindowHandle);
            IntPtr xy = new IntPtr((6 << 16) | 6);
            IntPtr initial = SendMessage(bh, 0x00F0, IntPtr.Zero, IntPtr.Zero);
            PostMessage(lh, 0x0201, new IntPtr(1), xy);
            PostMessage(lh, 0x0202, IntPtr.Zero, xy);
            Thread.Sleep(500);
            IntPtr changed = SendMessage(bh, 0x00F0, IntPtr.Zero, IntPtr.Zero);
            if (changed == initial) throw new Exception("clicking the remove-data label did not toggle the checkbox");
            Console.WriteLine("PASS clicking the label toggles the remove-data checkbox");
        }
        if (SendMessage(bh, 0x00F0, IntPtr.Zero, IntPtr.Zero) != new IntPtr(1))
        {
            Click(box);
            Thread.Sleep(500);
        }
        if (SendMessage(bh, 0x00F0, IntPtr.Zero, IntPtr.Zero) != new IntPtr(1))
            throw new Exception("remove-data checkbox did not become checked");
        Console.WriteLine("remove-data checkbox checked");
        Shot(dlg, shot);
        Click(Button(dlg, "Uninstall"));

        end = DateTime.Now.AddSeconds(60);
        while (DateTime.Now < end)
        {
            Thread.Sleep(500);
            bool running = false;
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    string n = p.ProcessName;
                    // The driver itself is named UninstallReinstallTest.
                    if (p.Id == Process.GetCurrentProcess().Id) continue;
                    if (n.StartsWith("unins", StringComparison.OrdinalIgnoreCase) ||
                        n.StartsWith("_unins", StringComparison.OrdinalIgnoreCase) ||
                        n.StartsWith("_iu", StringComparison.OrdinalIgnoreCase))
                        running = true;
                }
                catch { }
            }
            if (!running)
            {
                Console.WriteLine("UNINSTALLED");
                return 0;
            }
        }
        throw new Exception("uninstaller did not exit");
    }

    static int Probe(string installer, string dir, string shot)
    {
        var started = DateTime.Now;
        Process p = Process.Start(new ProcessStartInfo(installer, "/DIR=\"" + dir + "\" /NORESTART") { UseShellExecute = false });
        int result = 2;
        bool submitted = false;
        try
        {
            DateTime end = DateTime.Now.AddSeconds(90);
            while (DateTime.Now < end)
            {
                Thread.Sleep(600);
                AutomationElement warn = FindWindow(delegate(AutomationElement w)
                {
                    string n = Name(w);
                    if (n == "Folder Exists") return true;
                    return false;
                });
                if (warn != null)
                {
                    Console.WriteLine("FOLDER_EXISTS " + Text(warn).Replace("\r", " ").Replace("\n", " "));
                    Shot(warn, shot);
                    Click(Button(warn, "No"));
                    Thread.Sleep(500);
                    result = 10;
                    return result;
                }
                AutomationElement wiz = FindWindow(delegate(AutomationElement w)
                {
                    return Name(w).StartsWith("Setup - " + appName, StringComparison.OrdinalIgnoreCase);
                });
                if (wiz == null) continue;
                string t = Text(wiz);
                if (submitted && !t.Contains("Select Destination Location"))
                {
                    Console.WriteLine("NO_FOLDER_EXISTS next page reached");
                    result = 0;
                    return result;
                }
                foreach (var e in All(wiz))
                {
                    if (Cls(e) == "TNewRadioButton" && Name(e).StartsWith("I accept", StringComparison.OrdinalIgnoreCase))
                    {
                        IntPtr h = new IntPtr(e.Current.NativeWindowHandle);
                        if (SendMessage(h, 0x00F0, IntPtr.Zero, IntPtr.Zero) != new IntPtr(1))
                        { Click(e); Thread.Sleep(300); }
                    }
                }
                if (t.Contains("Select Destination Location"))
                {
                    if (!submitted)
                    {
                        AutomationElement next = Button(wiz, "Next >", "Next");
                        if (Enabled(next)) { submitted = true; Click(next); Thread.Sleep(800); }
                    }
                    continue;
                }
                AutomationElement install = Button(wiz, "Install");
                if (Enabled(install))
                {
                    throw new Exception("reached Install without seeing the destination page");
                }
                AutomationElement nx = Button(wiz, "Next >", "Next");
                if (Enabled(nx)) Click(nx);
            }
            throw new Exception("timed out waiting for the destination page");
        }
        finally
        {
            // Close only installer processes started by this probe.
            foreach (var pr in Process.GetProcesses())
            {
                try
                {
                    string n = pr.ProcessName;
                    string expected = System.IO.Path.GetFileNameWithoutExtension(installer);
                    if ((pr.Id == p.Id || n.Equals(expected, StringComparison.OrdinalIgnoreCase) ||
                         (n.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) &&
                          pr.MainWindowTitle.StartsWith("Setup - " + appName, StringComparison.OrdinalIgnoreCase)))
                        && pr.StartTime >= started.AddSeconds(-2))
                        pr.Kill();
                }
                catch { }
            }
            Thread.Sleep(500);
        }
    }

    static int RunApp(string exe)
    {
        Process p = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = System.IO.Path.GetDirectoryName(exe) });
        Thread.Sleep(6000);
        foreach (var pr in Process.GetProcesses())
        {
            try
            {
                string expected = System.IO.Path.GetFileNameWithoutExtension(exe);
                if (pr.ProcessName.Equals(expected, StringComparison.OrdinalIgnoreCase))
                {
                    Console.WriteLine("ran app pid=" + pr.Id + " title=" + pr.MainWindowTitle);
                    pr.CloseMainWindow();
                    if (!pr.WaitForExit(3000)) { pr.Kill(); pr.WaitForExit(3000); }
                }
            }
            catch { }
        }
        return 0;
    }
}
