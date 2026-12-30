// Throwaway 2.3.137 UI harness: reminder and About shots and layout checks, font
// weights, simulated and real WM_DPICHANGED (live monitor-scale changes through
// DisplayConfigSetDeviceInfo), checkbox close-ups after a high-to-low DPI move,
// and icon checks. Not part of the app.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace IPbindTest
{
    static class UiShot
    {
        const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        const int WM_DPICHANGED = 0x02E0;
        const int WM_GETDPISCALEDSIZE = 0x02E4;

        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr value);
        [DllImport("user32.dll")] static extern int GetDpiForWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern int GetDpiForSystem();
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref Point p);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, int flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO mi);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern int PrivateExtractIcons(string file, int index, int cx, int cy, IntPtr[] icons, int[] ids, int n, int flags);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
        [DllImport("user32.dll")] static extern bool DrawIconEx(IntPtr hdc, int x, int y, IntPtr icon, int cx, int cy, int step, IntPtr brush, int flags);

        // Icon.ToBitmap throws on PNG-compressed frames; draw the HICON natively.
        static Bitmap IconBitmap(IntPtr hicon, int px)
        {
            Bitmap b = new Bitmap(px, px, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.Clear(Color.Transparent);
                IntPtr hdc = g.GetHdc();
                try { DrawIconEx(hdc, 0, 0, hicon, px, px, 0, IntPtr.Zero, 3); }
                finally { g.ReleaseHdc(hdc); }
            }
            return b;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public int dwFlags; }

        static readonly IntPtr PMv2 = new IntPtr(-4);

        [STAThread]
        static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs e)
            { File.AppendAllText("shots/exceptions.txt", e.Exception + "\r\n"); };
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            { File.AppendAllText("shots/exceptions.txt", e.ExceptionObject + "\r\n"); };

            string kind = args[0];
            if (kind == "popup") return ShotPopup(args[1] == "dark", Flt(args[2]), args[3], args[4]);
            if (kind == "about") return ShotAbout(args[1] == "dark", Flt(args[2]), args[3], args[4]);
            if (kind == "dpi") return SimDpi(args[1], args[2]);
            if (kind == "dpirtrip") return RoundTripDpi(args[1], args[2]);
            if (kind == "realdpi") return RealDpi(args[1], args[2]);
            if (kind == "setscale") { string r = ScaleControl.Set(int.Parse(args[1])); Console.WriteLine(r); File.WriteAllText(args[2], r); return r.StartsWith("OK") ? 0 : 1; }
            if (kind == "icons") return Icons(args[1], args[2], args[3]);
            if (kind == "main") return ShotMain(args[1], args[2]);
            if (kind == "tallwidth") return TallWidth(args[1]);
            if (kind == "tallshot") return TallShot(args[1], args[2]);
            if (kind == "aboutcheck") return AboutCheck(args[1], args[2]);
            if (kind == "comboflicker") return ComboFlicker(args[1], args[2]);
            if (kind == "scrollhide") return ScrollHide(args[1], args[2]);
            return 2;
        }

        static float Flt(string s) { return float.Parse(s, System.Globalization.CultureInfo.InvariantCulture); }

        static void Pump(int ms)
        {
            DateTime end = DateTime.Now.AddMilliseconds(ms);
            while (DateTime.Now < end) { Application.DoEvents(); System.Threading.Thread.Sleep(15); }
        }

        // ---------- native geometry in PMv2 context (no virtualization) ----------
        static Rectangle WinRect(IntPtr h)
        {
            IntPtr prev = SetThreadDpiAwarenessContext(PMv2);
            try { RECT r; GetWindowRect(h, out r); return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom); }
            finally { SetThreadDpiAwarenessContext(prev); }
        }
        static Rectangle ClientRectScreen(IntPtr h)
        {
            IntPtr prev = SetThreadDpiAwarenessContext(PMv2);
            try { RECT r; GetClientRect(h, out r); Point p = Point.Empty; ClientToScreen(h, ref p); return new Rectangle(p.X, p.Y, r.Right, r.Bottom); }
            finally { SetThreadDpiAwarenessContext(prev); }
        }
        static Rectangle WorkArea(IntPtr h)
        {
            IntPtr prev = SetThreadDpiAwarenessContext(PMv2);
            try
            {
                MONITORINFO mi = new MONITORINFO(); mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
                GetMonitorInfo(MonitorFromWindow(h, 2), ref mi);
                return Rectangle.FromLTRB(mi.rcWork.Left, mi.rcWork.Top, mi.rcWork.Right, mi.rcWork.Bottom);
            }
            finally { SetThreadDpiAwarenessContext(prev); }
        }
        static void Capture(IntPtr h, string png)
        {
            IntPtr prev = SetThreadDpiAwarenessContext(PMv2);
            try
            {
                Rectangle b = WinRect(h);
                using (Bitmap bmp = new Bitmap(Math.Max(1, b.Width), Math.Max(1, b.Height)))
                {
                    using (Graphics g = Graphics.FromImage(bmp)) g.CopyFromScreen(b.Location, Point.Empty, b.Size);
                    bmp.Save(png, ImageFormat.Png);
                }
            }
            catch (Exception ex) { File.AppendAllText("shots/capture-errors.txt", png + " " + ex.Message + "\r\n"); }
            finally { SetThreadDpiAwarenessContext(prev); }
        }

        // ---------- geometry assertions shared by the DPI tests ----------
        static int CheckGeometry(Form f, string tag, List<string> lines, bool requireFit)
        {
            // Assert the form's own layout and control bounds, and the client
            // size it requested. Do not fail because a 1080p runner OS-clamped
            // the HWND of a simulated 4K layout (CI dpirtrip on 4f4490a).
            int faults = 0;
            IPbind.PerMonitorDialog d = f as IPbind.PerMonitorDialog;
            Rectangle win = WinRect(f.Handle);
            Rectangle client = ClientRectScreen(f.Handle);
            Rectangle realWork = WorkArea(f.Handle);
            int wdpi = GetDpiForWindow(f.Handle);
            Size layout = d.LayoutClientSize;
            Rectangle layoutRect = new Rectangle(0, 0, layout.Width, layout.Height);
            // Copy the field first: CS1690 (marshal-by-ref Form) if we read Width on it.
            Rectangle simArea = d.SimulatedWorkArea;
            bool simulated = simArea.Width > 0 && simArea.Height > 0;
            Rectangle work = simulated ? simArea : realWork;
            string line = tag + " dpi=" + wdpi + " scale=" + d.LayoutScale + " window=" + win + " hwndClient=" + client.Size
                + " layout=" + layout + " work=" + work;
            if (simulated) line += " hwndWork=" + realWork;
            // Only compare the HWND client to layout when Windows was actually
            // able to honor the requested size (no simulated 4K on 1080p).
            if (!simulated && client.Size != layout) { line += "  FAIL client!=layout"; faults++; }
            if (Math.Abs(d.LayoutScale - wdpi / 96f) > 0.001f && wdpi > 0 && requireFit) { line += "  FAIL scale!=dpi"; faults++; }
            foreach (string name in new string[] { "continueButton", "exitButton", "closeButton", "checkButton" })
            {
                FieldInfo fi = f.GetType().GetField(name, F);
                if (fi == null) continue;
                Control b = (Control)fi.GetValue(f);
                if (b == null) continue;
                Rectangle br = b.Bounds;
                bool inside = layout.Width > 0 && layout.Height > 0 && layoutRect.Contains(br);
                line += " " + name + "=" + br + (inside ? " in" : " OUT");
                if (!inside) { faults++; line += "  FAIL button outside layout"; }
            }
            bool titleOn;
            bool fits;
            if (simulated)
            {
                // Requested window must fit the simulated work area. The HWND
                // may be clamped to the real 1080p screen; that is not a fault.
                int chromeW = Math.Max(0, win.Width - client.Width);
                int chromeH = Math.Max(0, win.Height - client.Height);
                Size requested = new Size(layout.Width + chromeW, layout.Height + chromeH);
                line += " requested=" + requested;
                titleOn = true;
                fits = requested.Width <= work.Width + 1 && requested.Height <= work.Height + 1;
            }
            else
            {
                titleOn = win.Top >= work.Top && win.Left >= work.Left - 1 && win.Right <= work.Right + 1;
                fits = win.Bottom <= work.Bottom && titleOn;
                if (!titleOn) { faults++; line += "  FAIL title bar off screen"; }
            }
            line += " titleOnScreen=" + titleOn + " fitsWork=" + fits;
            if (requireFit && !fits) { faults++; line += "  FAIL window outside work area"; }
            lines.Add((faults == 0 ? "OK " : "FAIL ") + line);
            return faults;
        }

        static string SendDpi(Form f, int toDpi)
        {
            Rectangle cur = WinRect(f.Handle);
            int fromDpi = (int)Math.Round(((IPbind.PerMonitorDialog)f).LayoutScale * 96);
            RECT r = new RECT();
            r.Left = cur.Left; r.Top = cur.Top;
            r.Right = r.Left + (int)Math.Round(cur.Width * (toDpi / (double)fromDpi));
            r.Bottom = r.Top + (int)Math.Round(cur.Height * (toDpi / (double)fromDpi));
            IntPtr mem = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(RECT)));
            try
            {
                Marshal.StructureToPtr(r, mem, false);
                SendMessage(f.Handle, WM_DPICHANGED, (IntPtr)(toDpi | (toDpi << 16)), mem);
                return null;
            }
            catch (Exception ex) { return ex.GetType().Name + ": " + ex.Message; }
            finally { Marshal.FreeHGlobal(mem); }
        }

        static void SendGetDpiScaledSize(Form f, int toDpi)
        {
            IntPtr mem = Marshal.AllocHGlobal(8);
            try
            {
                Marshal.WriteInt32(mem, 0, 0);
                Marshal.WriteInt32(mem, 4, 0);
                SendMessage(f.Handle, WM_GETDPISCALEDSIZE, (IntPtr)(toDpi | (toDpi << 16)), mem);
            }
            finally { Marshal.FreeHGlobal(mem); }
        }

        static Rectangle FieldBounds(Form f, string name)
        {
            FieldInfo fi = f.GetType().GetField(name, F);
            if (fi == null) return Rectangle.Empty;
            Control c = fi.GetValue(f) as Control;
            if (c == null) return Rectangle.Empty;
            return c.Bounds;
        }

        static int CheckRoundTrip(Form f, string tag, Size originWin, Size originClient,
            Rectangle[] originCtrls, string[] ctrlNames, int slop, List<string> lines)
        {
            int faults = 0;
            IPbind.PerMonitorDialog d = (IPbind.PerMonitorDialog)f;
            // originClient / client are LayoutClientSize — the size the form
            // requested. Do not assert the OS-clamped HWND (f.Size / originWin).
            Size client = d.LayoutClientSize;
            string line = tag + " scale=" + d.LayoutScale + " hwndWin=" + f.Size + " layout=" + client
                + " originLayout=" + originClient + " originHwnd=" + originWin;
            if (Math.Abs(client.Width - originClient.Width) > slop || Math.Abs(client.Height - originClient.Height) > slop)
            {
                line += "  FAIL client size drifted";
                faults++;
            }
            for (int i = 0; i < ctrlNames.Length; i++)
            {
                Rectangle now = FieldBounds(f, ctrlNames[i]);
                Rectangle was = originCtrls[i];
                line += " " + ctrlNames[i] + "=" + now;
                if (was.IsEmpty || now.IsEmpty) continue;
                if (Math.Abs(now.X - was.X) > slop || Math.Abs(now.Y - was.Y) > slop
                    || Math.Abs(now.Width - was.Width) > slop || Math.Abs(now.Height - was.Height) > slop)
                {
                    line += "  FAIL was " + was;
                    faults++;
                }
            }
            lines.Add((faults == 0 ? "OK " : "FAIL ") + line);
            return faults;
        }

        // Andy's 2.3.139 catch: first launch on a high-scale 4K screen looks right,
        // a drag to a 100% monitor looks right, but dragging back leaves the DHCP
        // popup far too wide (layout used the 100% work area, then skipped a
        // relayout because sc already matched). Simulate that work-area change and
        // the real Windows message order (WM_GETDPISCALEDSIZE then WM_DPICHANGED).
        // Must fail on 2.3.139 and pass after the ApplyDpi always-relayout fix.
        static int RoundTripDpi(string outDir, string report)
        {
            Directory.CreateDirectory(outDir);
            List<string> lines = new List<string>();
            int faults = 0;
            const int slop = 6;
            Rectangle large = new Rectangle(0, 0, 3840, 2280);
            Rectangle small = new Rectangle(0, 0, 1920, 1040);
            Form owner = new Form();
            owner.ShowInTaskbar = false;
            owner.StartPosition = FormStartPosition.Manual;
            owner.Location = new Point(40, 40);
            owner.Size = new Size(400, 200);
            owner.Show();
            lines.Add("system dpi " + GetDpiForSystem());
            string[] whichList = new string[] { "popup", "about" };
            for (int w = 0; w < whichList.Length; w++)
            {
                string which = whichList[w];
                string updateFile = TestScratch.File("uishot", "ipb-rtrip-update-check.txt");
                File.WriteAllText(updateFile, "auto");
                Form f = which == "popup" ? (Form)new IPbind.DhcpReminderForm(owner, true, 2f)
                    : new IPbind.AboutForm(owner, true, 2f, updateFile, AboutPopupFile);
                IPbind.PerMonitorDialog d = (IPbind.PerMonitorDialog)f;
                d.SimulatedWorkArea = large;
                f.StartPosition = FormStartPosition.Manual;
                f.Location = new Point(20, 20);
                f.Show(owner);
                Pump(400);
                d.RelayoutForTest();
                Pump(200);
                PrepareChecked(f);
                string[] ctrlNames = which == "popup"
                    ? new string[] { "cardHead", "title", "continueButton", "exitButton" }
                    : new string[] { "nameLabel", "versionLabel", "closeButton", "checkButton" };
                Size originWin = f.Size;
                Size originClient = d.LayoutClientSize;
                Rectangle[] originCtrls = new Rectangle[ctrlNames.Length];
                for (int i = 0; i < ctrlNames.Length; i++)
                    originCtrls[i] = FieldBounds(f, ctrlNames[i]);
                string startPng = Path.Combine(outDir, which + "-rtrip-start-192.png");
                Capture(f.Handle, startPng);
                lines.Add(which + " start window=" + originWin + " client=" + originClient
                    + " scale=" + d.LayoutScale + " cardOrName=" + originCtrls[0]);
                if (originClient.Width < 8 || originWin.Width < 8)
                {
                    lines.Add("FAIL " + which + " empty start size");
                    faults++;
                }
                for (int trip = 1; trip <= 3; trip++)
                {
                    d.SimulatedWorkArea = small;
                    SendGetDpiScaledSize(f, 96);
                    string err = SendDpi(f, 96);
                    Pump(300);
                    string lowName = which + "-rtrip-" + trip + "-to-96";
                    Capture(f.Handle, Path.Combine(outDir, lowName + ".png"));
                    if (err != null) { lines.Add("FAIL " + lowName + " " + err); faults++; }
                    faults += CheckGeometry(f, lowName, lines, false);
                    if (Math.Abs(d.LayoutScale - 1f) > 0.001f)
                    {
                        lines.Add("FAIL " + lowName + " scale=" + d.LayoutScale + " expected 1");
                        faults++;
                    }

                    // GETDPISCALEDSIZE still sees the 100% monitor work area, just
                    // as Windows does before the window has crossed back.
                    SendGetDpiScaledSize(f, 192);
                    d.SimulatedWorkArea = large;
                    err = SendDpi(f, 192);
                    Pump(300);
                    string backName = which + "-rtrip-" + trip + "-back-192";
                    Capture(f.Handle, Path.Combine(outDir, backName + ".png"));
                    if (err != null) { lines.Add("FAIL " + backName + " " + err); faults++; }
                    faults += CheckGeometry(f, backName, lines, false);
                    faults += CheckRoundTrip(f, backName, originWin, originClient, originCtrls, ctrlNames, slop, lines);
                }
                foreach (string l in d.DpiLog) lines.Add("  log " + l);
                f.Close();
                f.Dispose();
            }
            owner.Close();
            if (File.Exists("shots/exceptions.txt"))
            {
                lines.Add("UNHANDLED:");
                lines.Add(File.ReadAllText("shots/exceptions.txt"));
                faults++;
            }
            lines.Add("FAULTS=" + faults);
            File.WriteAllLines(report, lines.ToArray());
            return faults == 0 ? 0 : 1;
        }

        // Simulated WM_DPICHANGED (window DPI really stays at the runner's DPI).
        static int SimDpi(string outDir, string report)
        {
            Directory.CreateDirectory(outDir);
            List<string> lines = new List<string>();
            int faults = 0;
            Form owner = new Form(); owner.ShowInTaskbar = false; owner.StartPosition = FormStartPosition.Manual;
            owner.Location = new Point(40, 40); owner.Size = new Size(400, 200); owner.Show();
            lines.Add("system dpi " + GetDpiForSystem());
            foreach (string which in new string[] { "popup", "about" })
            {
                string updateFile = TestScratch.File("uishot", "ipb-sim-update-check.txt");
                File.WriteAllText(updateFile, "auto");
                Form f = which == "popup" ? (Form)new IPbind.DhcpReminderForm(owner, true, 1.5f)
                    : new IPbind.AboutForm(owner, true, 1.5f, updateFile, AboutPopupFile);
                f.StartPosition = FormStartPosition.Manual; f.Location = new Point(10, 10);
                f.Show(owner); Pump(600);
                PrepareChecked(f);
                faults += CheckGeometry(f, which + "-start-144sim", lines, false);
                int[] steps = new int[] { 96, 144, 96, 192, 96, 144, 192 };
                int prevDpi = 144;
                for (int i = 0; i < steps.Length; i++)
                {
                    string err = SendDpi(f, steps[i]);
                    Pump(500);
                    string name = which + "-sim-" + i + "-" + steps[i];
                    if (steps[i] == 96 && prevDpi > 96) name += "-after-" + prevDpi;
                    string png = Path.Combine(outDir, name + ".png");
                    Capture(f.Handle, png);
                    if (err != null) { lines.Add("FAIL " + name + " " + err); faults++; }
                    faults += CheckGeometry(f, name, lines, false);
                    float scNow = ((IPbind.PerMonitorDialog)f).LayoutScale;
                    faults += CheckCheckBoxPaint(f, png, Path.Combine(outDir, name + "-check"), lines, scNow);
                    IPbind.AboutForm about = f as IPbind.AboutForm;
                    if (about != null) faults += CheckAboutGaps(about, lines, scNow);
                    prevDpi = steps[i];
                }
                foreach (string l in ((IPbind.PerMonitorDialog)f).DpiLog) lines.Add("  log " + l);
                f.Close(); f.Dispose();
            }
            owner.Close();
            if (File.Exists("shots/exceptions.txt")) { lines.Add("UNHANDLED:"); lines.Add(File.ReadAllText("shots/exceptions.txt")); faults++; }
            lines.Add("FAULTS=" + faults);
            File.WriteAllLines(report, lines.ToArray());
            return faults == 0 ? 0 : 1;
        }

        // Real per-monitor DPI changes: change the monitor's scale live while the
        // dialog is open. Windows then sends a genuine WM_DPICHANGED and changes
        // the window's frame metrics, as when dragging to another monitor.
        static int RealDpi(string outDir, string report)
        {
            Directory.CreateDirectory(outDir);
            List<string> lines = new List<string>();
            int faults = 0;
            int sys = GetDpiForSystem();
            lines.Add("system dpi " + sys + " scale state " + ScaleControl.Describe());
            Form owner = new Form(); owner.ShowInTaskbar = false; owner.StartPosition = FormStartPosition.Manual;
            owner.Location = new Point(40, 40); owner.Size = new Size(400, 200); owner.Show();
            foreach (string which in new string[] { "popup", "about" })
            {
                // Start on the system scale, exactly as MainForm does.
                string start = ScaleControl.Set(sys * 100 / 96);
                Pump(1500);
                lines.Add("reset to system scale: " + start);
                float sc = sys / 96f;
                string updateFile = TestScratch.File("uishot", "ipb-real-update-check.txt");
                File.WriteAllText(updateFile, "auto");
                Form f = which == "popup" ? (Form)new IPbind.DhcpReminderForm(owner, true, sc)
                    : new IPbind.AboutForm(owner, true, sc, updateFile, AboutPopupFile);
                f.StartPosition = FormStartPosition.CenterScreen;
                f.Show(owner); Pump(1200);
                PrepareChecked(f);
                string startPng = Path.Combine(outDir, which + "-real-start-" + GetDpiForWindow(f.Handle) + ".png");
                Capture(f.Handle, startPng);
                faults += CheckGeometry(f, which + "-real-start", lines, true);
                float startSc = ((IPbind.PerMonitorDialog)f).LayoutScale;
                faults += CheckCheckBoxPaint(f, startPng, Path.Combine(outDir, which + "-real-start-check"), lines, startSc);
                IPbind.AboutForm startAbout = f as IPbind.AboutForm;
                if (startAbout != null) faults += CheckAboutGaps(startAbout, lines, startSc);
                int[] pcts = new int[] { 100, 150, 100, 200, 100, 150, 200 };
                int prevPct = sys * 100 / 96;
                for (int i = 0; i < pcts.Length; i++)
                {
                    string r = ScaleControl.Set(pcts[i]);
                    int want = pcts[i] * 96 / 100;
                    DateTime end = DateTime.Now.AddSeconds(6);
                    while (DateTime.Now < end && GetDpiForWindow(f.Handle) != want) Pump(100);
                    Pump(1200);
                    int got = GetDpiForWindow(f.Handle);
                    string name = which + "-real-" + i + "-" + pcts[i];
                    if (pcts[i] == 100 && prevPct > 100) name += "-after-" + prevPct;
                    lines.Add("set " + pcts[i] + "%: " + r + " -> window dpi " + got);
                    if (!r.StartsWith("OK")) { lines.Add("SKIP " + name + " (scale not available on this display)"); prevPct = pcts[i]; continue; }
                    string png = Path.Combine(outDir, name + ".png");
                    Capture(f.Handle, png);
                    faults += CheckGeometry(f, name, lines, pcts[i] <= 150);
                    float scNow = ((IPbind.PerMonitorDialog)f).LayoutScale;
                    faults += CheckCheckBoxPaint(f, png, Path.Combine(outDir, name + "-check"), lines, scNow);
                    IPbind.AboutForm about = f as IPbind.AboutForm;
                    if (about != null) faults += CheckAboutGaps(about, lines, scNow);
                    prevPct = pcts[i];
                }
                foreach (string l in ((IPbind.PerMonitorDialog)f).DpiLog) lines.Add("  log " + l);
                f.Close(); f.Dispose();
                Pump(300);
            }
            owner.Close();
            lines.Add("restore: " + ScaleControl.Set(sys * 100 / 96));
            if (File.Exists("shots/exceptions.txt")) { lines.Add("UNHANDLED:"); lines.Add(File.ReadAllText("shots/exceptions.txt")); faults++; }
            lines.Add("FAULTS=" + faults);
            File.WriteAllLines(report, lines.ToArray());
            return faults == 0 ? 0 : 1;
        }

        // ---------- static shots ----------
        static int ShotPopup(bool dark, float scale, string png, string report)
        {
            Form owner = new Form(); owner.ShowInTaskbar = false; owner.StartPosition = FormStartPosition.Manual;
            owner.Location = new Point(40, 40); owner.Size = new Size(800, 700); owner.Show();
            IPbind.DhcpReminderForm f = new IPbind.DhcpReminderForm(owner, dark, scale);
            f.StartPosition = FormStartPosition.Manual; f.Location = new Point(0, 0);
            List<string> lines = new List<string>();
            int rc = 0;
            Timer t = new Timer(); t.Interval = 2000;
            t.Tick += delegate
            {
                t.Stop();
                Capture(f.Handle, png);
                CheckLayout(f, lines, "popup sc=" + scale + " dark=" + dark);
                Label[] heads = (Label[])typeof(IPbind.DhcpReminderForm).GetField("rowHeads", F).GetValue(f);
                lines.Add("bullet0='" + (heads != null && heads.Length > 0 ? heads[0].Text : "") + "' " + (heads != null && heads.Length > 0 ? heads[0].Bounds.ToString() : ""));
                if (heads == null || heads.Length < 1 || heads[0].Text != "Your laptop may not have internet")
                    lines.Add("BULLET WORDING");
                CheckGlyphAlignment(f, lines, scale);
                DumpFonts(f, lines);
                Size layout = f.LayoutClientSize;
                Rectangle client = ClientRectScreen(f.Handle);
                Rectangle win = WinRect(f.Handle);
                lines.Add("window " + win.Size + " client " + client.Size + " layout " + layout);
                lines.Add("FITS_1080P_WORK=" + (win.Width <= 1920 && win.Height <= 1040) + " (vs 1920x1040)");
                if (client.Size != layout) lines.Add("CLIENT MISMATCH");
                // checked state shot
                CheckCheckBoxPaint(f, png, png.Replace(".png", "-check"), lines, scale);
                CheckUncheckedBoxes(f, png, lines);
                CheckBox box = (CheckBox)typeof(IPbind.DhcpReminderForm).GetField("understandBox", F).GetValue(f);
                box.Checked = true; Pump(300);
                string ack = png.Replace(".png", "-ack.png");
                Capture(f.Handle, ack);
                CheckCheckBoxPaint(f, ack, png.Replace(".png", "-ack-check"), lines, scale);
                File.WriteAllLines(report, lines.ToArray());
                foreach (string line in lines)
                    if ((line.StartsWith("PROBLEMS=") && line != "PROBLEMS=0") || line.IndexOf("GLYPH NOT CENTERED") >= 0
                        || line.IndexOf("CLIENT MISMATCH") >= 0 || line.IndexOf("UNEXPECTED BOLD") >= 0
                        || line.IndexOf("BULLET WORDING") >= 0 || line.IndexOf("TEXT CLIPPED") >= 0) rc = 1;
                f.Close(); owner.Close();
            };
            f.Shown += delegate { f.Activate(); t.Start(); };
            f.ShowDialog(owner);
            return rc;
        }

        static int ShotAbout(bool dark, float scale, string png, string report)
        {
            Form owner = new Form(); owner.ShowInTaskbar = false; owner.StartPosition = FormStartPosition.Manual;
            owner.Location = new Point(40, 40); owner.Size = new Size(800, 700); owner.Show();
            IPbind.AboutForm f = new IPbind.AboutForm(owner, dark, scale, TestScratch.File("uishot", "ipb-about-update-check.txt"), AboutPopupFile);
            f.StartPosition = FormStartPosition.Manual; f.Location = new Point(0, 0);
            List<string> lines = new List<string>();
            int rc = 0;
            Timer t = new Timer(); t.Interval = 2000;
            t.Tick += delegate
            {
                t.Stop();
                Capture(f.Handle, png);
                CheckLayout(f, lines, "about sc=" + scale + " dark=" + dark + " app=" + IPbind.BuildInfo.AppName);
                DumpFonts(f, lines);
                Control site = (Control)typeof(IPbind.AboutForm).GetField("website", F).GetValue(f);
                Control sep = (Control)typeof(IPbind.AboutForm).GetField("siteSeparator", F).GetValue(f);
                Control src = (Control)typeof(IPbind.AboutForm).GetField("sourceLink", F).GetValue(f);
                Control credit = (Control)typeof(IPbind.AboutForm).GetField("creditLink", F).GetValue(f);
                Control lic = (Control)typeof(IPbind.AboutForm).GetField("licenseLink", F).GetValue(f);
                bool oneLine = sep.Visible && src.Top == site.Top && sep.Left > site.Left && src.Left > sep.Left;
                lines.Add("header line: site=" + site.Bounds + " sep=" + sep.Bounds + " github='" + src.Text + "' " + src.Bounds + " oneLine=" + oneLine);
                if (!oneLine) lines.Add("HEADER NOT ONE LINE");
                LinkLabel sl = (LinkLabel)src, wl = (LinkLabel)site;
                if (sl.LinkColor != wl.LinkColor || !sl.Font.Equals(wl.Font)) lines.Add("LINK STYLE MISMATCH");
                bool stacked = credit.Left == lic.Left && lic.Top > credit.Bottom;
                int rightOf = 0;
                foreach (Control c in Walk(f))
                    if (c != credit && c != lic && c.Visible && c.Parent == f && c.Left > credit.Left
                        && c.Bottom > credit.Top && c.Top < lic.Bottom) rightOf++;
                lines.Add("credit=" + credit.Bounds + " license=" + lic.Bounds + " stacked=" + stacked + " controlsToRight=" + rightOf);
                if (!stacked || rightOf > 0) lines.Add("CREDIT NOT STACKED ALONE");
                CheckBox lc = (CheckBox)typeof(IPbind.AboutForm).GetField("launchCheckBox", F).GetValue(f);
                Label cap = (Label)typeof(IPbind.AboutForm).GetField("launchCheckLabel", F).GetValue(f);
                Size lt = TextRenderer.MeasureText(cap.Text, cap.Font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
                bool lcFits = lc.Visible && cap.Visible
                    && cap.Text == "Check for updates at launch (recommended)"
                    && lt.Height <= cap.Height + 2 && cap.Right <= f.ClientSize.Width + 2
                    && lc.Right <= cap.Left + 2;
                lines.Add("launchCheckBox visible=" + lc.Visible + " checked=" + lc.Checked + " bounds=" + lc.Bounds
                    + " label='" + cap.Text + "' " + cap.Bounds + " text=" + lt + " fits=" + lcFits);
                if (!lcFits) lines.Add("LAUNCH CHECKBOX CLIPPED OR HIDDEN");
                Label priv = (Label)typeof(IPbind.AboutForm).GetField("privacyLabel", F).GetValue(f);
                string[] privLines = (priv.Text ?? "").Replace("\r\n", "\n").Split('\n');
                lines.Add("privacy lines=" + privLines.Length + " text=" + (priv.Text ?? "").Replace("\r\n", " | ") + " bounds=" + priv.Bounds);
                // 2.3.156: two lines in both channels. The Beta's second line names
                // country and region from the start; prod says the same since 2.3.166.
                if (privLines.Length != 2
                    || privLines[0] != "Each update check sends one anonymous request to the IPbind update server."
                    || privLines[1] != (IPbind.BuildInfo.IsBeta
                        ? "It counts only the country and region the request came from, for a rough guesstimate of the app\u2019s popularity (or lack thereof) for my own curiosity. Your IP address is never stored, and no identifiers, cookies, or telemetry are used."
                        : "It counts only the country and region the request came from, for a rough guesstimate of the app\u2019s popularity (or lack thereof) for my own curiosity. Your IP address is never stored, and no identifiers, cookies, or telemetry are used."))
                    lines.Add("PRIVACY WORDING");
                Size privNeed = TextRenderer.MeasureText(priv.Text ?? "", priv.Font, new Size(priv.Width, int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                lines.Add("privacy need=" + privNeed + " labelH=" + priv.Height);
                if (privNeed.Height > priv.Height + 2) lines.Add("PRIVACY CLIPPED");
                CheckAboutGaps(f, lines, scale);
                CheckCheckBoxPaint(f, png, png.Replace(".png", "-check"), lines, scale);
                Rectangle client = ClientRectScreen(f.Handle);
                lines.Add("window " + WinRect(f.Handle).Size + " client " + client.Size + " layout " + f.LayoutClientSize);
                if (client.Size != f.LayoutClientSize) lines.Add("CLIENT MISMATCH");
                File.WriteAllLines(report, lines.ToArray());
                foreach (string line in lines)
                    if ((line.StartsWith("PROBLEMS=") && line != "PROBLEMS=0") || line.IndexOf("HEADER NOT ONE LINE") >= 0
                        || line.IndexOf("CREDIT NOT STACKED") >= 0 || line.IndexOf("CLIENT MISMATCH") >= 0
                        || line.IndexOf("LINK STYLE MISMATCH") >= 0 || line.IndexOf("LAUNCH CHECKBOX") >= 0
                        || line.IndexOf("PRIVACY WORDING") >= 0 || line.IndexOf("PRIVACY CLIPPED") >= 0 || line.IndexOf("GAP CHANGED") >= 0
                        || line.IndexOf("ABOUT DOES NOT FIT WORK AREA") >= 0) rc = 1;
                f.Close(); owner.Close();
            };
            f.Shown += delegate { f.Activate(); t.Start(); };
            f.ShowDialog(owner);
            return rc;
        }

        static int ShotMain(string outPrefix, string report)
        {
            List<string> lines = new List<string>();
            IPbind.MainForm main = new IPbind.MainForm();
            main.Show(); Pump(2500);
            lines.Add("system dpi " + GetDpiForSystem() + " window " + WinRect(main.Handle) + " work " + WorkArea(main.Handle));
            int problems = 0;
            foreach (bool gw in new bool[] { false, true })
            {
                CheckBox g = (CheckBox)typeof(IPbind.MainForm).GetField("chkGateway", F).GetValue(main);
                g.Checked = gw; Pump(600);
                string png = outPrefix + (gw ? "-gateway" : "") + ".png";
                Capture(main.Handle, png);
                CheckLayout(main, lines, "main gateway=" + gw);
                problems += CheckAlign(main, png, lines);
                problems += CheckAboutPlacement(main, lines);
                problems += CheckComboChrome(main, png, lines);
                problems += CheckUncheckedBoxes(main, png, lines);
                // overlaps between visible siblings (ignore labels inside the update banner)
                List<Control> vis = new List<Control>();
                foreach (Control c in main.Controls) if (c.Visible) vis.Add(c);
                for (int i = 0; i < vis.Count; i++)
                    for (int j = i + 1; j < vis.Count; j++)
                        if (vis[i].Bounds.IntersectsWith(vis[j].Bounds)
                            && !GutterOverlayPair(vis[i], vis[j]))
                        {
                            lines.Add("OVERLAP " + vis[i].GetType().Name + " '" + Short(vis[i].Text) + "' " + vis[i].Bounds
                                + " x " + vis[j].GetType().Name + " '" + Short(vis[j].Text) + "' " + vis[j].Bounds);
                            problems++;
                        }
                Rectangle w = WinRect(main.Handle), work = WorkArea(main.Handle);
                bool fits = work.Contains(w);
                lines.Add("window " + w + " fitsWork=" + fits);
                if (!fits) problems++;
                foreach (string l in lines) if (l.StartsWith("PROBLEMS=") && l != "PROBLEMS=0") problems++;
            }
            CheckBox g2 = (CheckBox)typeof(IPbind.MainForm).GetField("chkGateway", F).GetValue(main);
            g2.Checked = false; Pump(300);
            lines.Add("MAIN_PROBLEMS=" + problems);
            File.WriteAllLines(report, lines.ToArray());
            main.Close();
            return problems == 0 ? 0 : 1;
        }

        // Right edge of "Gateway support" text vs Refresh's right edge, from the screen
        // capture. Also writes a 6x zoom crop of the area.
        static int CheckAlign(IPbind.MainForm main, string png, List<string> lines)
        {
            CheckBox gw = (CheckBox)typeof(IPbind.MainForm).GetField("chkGateway", F).GetValue(main);
            CheckBox keep = (CheckBox)typeof(IPbind.MainForm).GetField("chkKeepDhcp", F).GetValue(main);
            Button refresh = null;
            foreach (Control c in main.Controls) if (c is Button && c.Text == "Refresh") refresh = (Button)c;
            if (refresh == null) { lines.Add("ALIGN no Refresh button"); return 1; }
            Rectangle win = WinRect(main.Handle);
            Rectangle gwS = gw.RectangleToScreen(gw.ClientRectangle);
            Rectangle rfS = refresh.RectangleToScreen(refresh.ClientRectangle);
            Rectangle kpS = keep.RectangleToScreen(keep.ClientRectangle);
            int ink = -1;
            using (Bitmap b = new Bitmap(png))
            {
                int ox = win.X, oy = win.Y;
                Color bg = b.GetPixel(gwS.Right - 1 - ox, gwS.Top + 1 - oy);
                for (int x = Math.Min(b.Width - 1, gwS.Right - 1 - ox); x >= gwS.Left - ox && ink < 0; x--)
                    for (int y = gwS.Top - oy; y < gwS.Bottom - oy; y++)
                    {
                        Color c = b.GetPixel(x, y);
                        if (Math.Abs(c.R - bg.R) + Math.Abs(c.G - bg.G) + Math.Abs(c.B - bg.B) > 3 * 100) { ink = x + ox + 1; break; }
                    }
                Rectangle all = Rectangle.Union(Rectangle.Union(kpS, gwS), rfS);
                Rectangle crop = Rectangle.FromLTRB(all.Left - 8 - ox, all.Top - 6 - oy, all.Right + 10 - ox, all.Bottom + 6 - oy);
                crop.Intersect(new Rectangle(0, 0, b.Width, b.Height));
                int z = 6;
                using (Bitmap zb = new Bitmap(crop.Width * z, crop.Height * z))
                {
                    using (Graphics g = Graphics.FromImage(zb))
                    {
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
                        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
                        g.DrawImage(b, new Rectangle(0, 0, zb.Width, zb.Height), crop, GraphicsUnit.Pixel);
                        using (Pen pen = new Pen(Color.Red, 1))
                        {
                            int lx = (rfS.Right - ox - crop.X) * z;
                            g.DrawLine(pen, lx, 0, lx, zb.Height);
                        }
                    }
                    zb.Save(png.Replace(".png", "-align-zoom.png"), ImageFormat.Png);
                }
            }
            int delta = ink - rfS.Right;
            int gap = gwS.Left - kpS.Right;
            lines.Add("ALIGN gatewayTextRight=" + ink + " refreshRight=" + rfS.Right + " delta=" + delta + " keep=" + kpS + " gateway=" + gwS + " refresh=" + rfS + " controlGap=" + gap
                + " sameRow=" + (kpS.Top == gwS.Top) + " aboveRefresh=" + (gwS.Bottom <= rfS.Top));
            int bad = 0;
            if (Math.Abs(delta) > 1) { lines.Add("ALIGN OFF"); bad++; }
            if (kpS.Top != gwS.Top || gwS.Bottom > rfS.Top) { lines.Add("ROW NOT ABOVE REFRESH"); bad++; }
            return bad;
        }

        // Select each main-window dropdown, then move the mouse over the combo,
        // around it, and over the rest of the window for 10+ seconds. Fail if
        // paints keep going after the cursor stops (a repaint loop) or if the
        // 10-second pass paints an implausible number of times.
        const int WM_MOUSEMOVE = 0x0200;

        static int ComboFlicker(string outPrefix, string report)
        {
            List<string> lines = new List<string>();
            IPbind.MainForm main = new IPbind.MainForm();
            main.Show(); Pump(2500);
            CheckBox gw = (CheckBox)typeof(IPbind.MainForm).GetField("chkGateway", F).GetValue(main);
            gw.Checked = true; Pump(600);
            IPbind.ThemedComboBox adapter = (IPbind.ThemedComboBox)typeof(IPbind.MainForm).GetField("combo", F).GetValue(main);
            IPbind.ThemedComboBox gateway = (IPbind.ThemedComboBox)typeof(IPbind.MainForm).GetField("cboGwIp", F).GetValue(main);
            int problems = 0;
            problems += FlickerOne(main, adapter, "adapter", lines);
            problems += FlickerOne(main, gateway, "gateway", lines);
            Capture(main.Handle, outPrefix + "-after.png");
            lines.Add("COMBOFLICKER_PROBLEMS=" + problems);
            File.WriteAllLines(report, lines.ToArray());
            main.Close();
            return problems == 0 ? 0 : 1;
        }

        static int FlickerOne(IPbind.MainForm main, IPbind.ThemedComboBox box, string name, List<string> lines)
        {
            if (box == null) { lines.Add("COMBO FLICKER missing " + name); return 1; }
            box.Enabled = true;
            box.Focus();
            Pump(400);
            int start = box.DebugPaintCount;
            DateTime until = DateTime.UtcNow.AddSeconds(10);
            Rectangle formR = main.RectangleToScreen(main.ClientRectangle);
            Rectangle boxR = box.RectangleToScreen(box.ClientRectangle);
            int step = 0;
            while (DateTime.UtcNow < until)
            {
                Point p = FlickerPoint(step++, formR, boxR);
                IPbind.AutoHideScrollBars.TestCursorOverride = p;
                Point client = main.PointToClient(p);
                int lp = (client.Y << 16) | (client.X & 0xFFFF);
                SendMessage(main.Handle, WM_MOUSEMOVE, IntPtr.Zero, new IntPtr(lp));
                Point boxClient = box.PointToClient(p);
                if (box.ClientRectangle.Contains(boxClient))
                {
                    int lpBox = (boxClient.Y << 16) | (boxClient.X & 0xFFFF);
                    SendMessage(box.Handle, WM_MOUSEMOVE, IntPtr.Zero, new IntPtr(lpBox));
                }
                Application.DoEvents();
                System.Threading.Thread.Sleep(30);
            }
            int during = box.DebugPaintCount - start;
            // Park the cursor still, keep the combo focused, and watch for a loop.
            Point park = new Point(formR.X + formR.Width / 2, formR.Y + formR.Height / 2);
            IPbind.AutoHideScrollBars.TestCursorOverride = park;
            Pump(200);
            int idleStart = box.DebugPaintCount;
            DateTime idleUntil = DateTime.UtcNow.AddSeconds(2);
            while (DateTime.UtcNow < idleUntil)
            {
                Application.DoEvents();
                System.Threading.Thread.Sleep(50);
            }
            int idle = box.DebugPaintCount - idleStart;
            lines.Add("combo flicker " + name + " focused=" + box.Focused + " dark=" + box.UseDarkChrome
                + " during=" + during + " idle=" + idle);
            int problems = 0;
            if (idle > 8)
            {
                lines.Add("COMBO FLICKER LOOP " + name + " idlePaints=" + idle);
                problems++;
            }
            if (during > 2000)
            {
                lines.Add("COMBO FLICKER HEAVY " + name + " paints=" + during);
                problems++;
            }
            return problems;
        }

        static Point FlickerPoint(int step, Rectangle formR, Rectangle boxR)
        {
            int phase = step % 12;
            if (phase < 4)
            {
                int t = phase;
                return new Point(boxR.X + (t * Math.Max(1, boxR.Width - 1) / 3), boxR.Y + boxR.Height / 2);
            }
            if (phase < 8)
            {
                int t = phase - 4;
                int pad = 16;
                if (t == 0) return new Point(boxR.X - pad, boxR.Y - pad);
                if (t == 1) return new Point(boxR.Right + pad, boxR.Y - pad);
                if (t == 2) return new Point(boxR.Right + pad, boxR.Bottom + pad);
                return new Point(boxR.X - pad, boxR.Bottom + pad);
            }
            int k = phase - 8;
            if (k == 0) return new Point(formR.X + 8, formR.Y + 8);
            if (k == 1) return new Point(formR.Right - 8, formR.Y + 8);
            if (k == 2) return new Point(formR.Right - 8, formR.Bottom - 8);
            return new Point(formR.X + formR.Width / 2, formR.Y + formR.Height / 2);
        }


        static int ScrollHide(string outPrefix, string report)
        {
            List<string> lines = new List<string>();
            int problems = 0;
            IPbind.MainForm main = new IPbind.MainForm();
            main.Show(); Pump(2000);
            IPbind.IAutoHideArea console = typeof(IPbind.MainForm).GetField("console", F).GetValue(main) as IPbind.IAutoHideArea;
            IPbind.AutoHideScrollBox ips = typeof(IPbind.MainForm).GetField("txtIPs", F).GetValue(main) as IPbind.AutoHideScrollBox;
            if (console == null || ips == null)
            {
                lines.Add("SCROLLHIDE missing AutoHideScrollBox fields");
                File.WriteAllLines(report, lines.ToArray());
                main.Close();
                return 1;
            }
            MethodInfo log = typeof(IPbind.MainForm).GetMethod("Log", F, null, new Type[] { typeof(string), typeof(string) }, null);
            if (log == null) log = typeof(IPbind.MainForm).GetMethod("Log", F);
            for (int i = 0; i < 80; i++)
            {
                if (log != null) log.Invoke(main, new object[] { "scroll test line " + i + " " + new string('x', 40), ScrollLevels[i % ScrollLevels.Length] });
            }
            StringBuilder ipText = new StringBuilder();
            for (int i = 0; i < 40; i++) ipText.AppendLine("10.10." + (i % 250) + ".98/24");
            ips.Text = ipText.ToString();
            Pump(500);
            lines.Add("console lines=" + console.LineCount() + " vis=" + console.VisibleLineCount() + " maxFirst=" + console.MaxFirstLine() + " gutter=" + console.GutterWidth);
            lines.Add("ips lines=" + ips.LineCount() + " vis=" + ips.VisibleLineCount() + " maxFirst=" + ips.MaxFirstLine() + " gutter=" + ips.GutterWidth);
            if (console.MaxFirstLine() <= 0) { lines.Add("SCROLLHIDE console does not overflow"); problems++; }
            if (ips.MaxFirstLine() <= 0) { lines.Add("SCROLLHIDE ips does not overflow"); problems++; }
            problems += CheckGutter(console, "console", lines);
            problems += CheckGutter(ips, "ips", lines);

            Rectangle formR = main.RectangleToScreen(main.ClientRectangle);
            Point away = new Point(formR.X + 8, formR.Y + 8);
            problems += ScrollHideOne(main, console, "console", away, outPrefix, lines, log, true);
            problems += ScrollHideOne(main, ips, "ips", away, outPrefix, lines, null, false);

            lines.Add("SCROLLHIDE_PROBLEMS=" + problems);
            File.WriteAllLines(report, lines.ToArray());
            main.Close();
            return problems == 0 ? 0 : 1;
        }


        static int CountGutterThumb(string png, IPbind.MainForm main, IPbind.IAutoHideArea box, List<string> lines, string tag)
        {
            if (!File.Exists(png) || !box.IsHandleCreated) { lines.Add("gutter thumb " + tag + " missing shot"); return 0; }
            Rectangle win = WinRect(main.Handle);
            Rectangle ov = box.OverlayScreenRect;
            Rectangle area = new Rectangle(ov.X - win.X, ov.Y - win.Y, ov.Width, ov.Height);
            int mid = 0, total = 0;
            using (Bitmap b = new Bitmap(png))
            {
                area.Intersect(new Rectangle(0, 0, b.Width, b.Height));
                for (int y = area.Top; y < area.Bottom; y++)
                    for (int x = area.Left; x < area.Right; x++)
                    {
                        Color c = b.GetPixel(x, y);
                        total++;
                        int avg = (c.R + c.G + c.B) / 3;
                        if (avg >= 80 && avg <= 200 && Math.Abs(c.R - c.G) < 25 && Math.Abs(c.G - c.B) < 25)
                            mid++;
                    }
            }
            lines.Add("gutter thumb " + tag + " midPx=" + mid + " area=" + area + " of " + total);
            return mid;
        }

        // Mixed levels so the scroll shots also show the 2.3.143 console colors.
        static readonly string[] ScrollLevels = new string[] { "INFO", "OK", "WARN", "ERR" };

        static int CheckGutter(IPbind.IAutoHideArea box, string name, List<string> lines)
        {
            RECT r = new RECT();
            SendMessageRect(box.Handle, 0x00B2, IntPtr.Zero, ref r);
            int right = r.Right;
            int client = box.ClientSize.Width;
            int gutter = box.GutterWidth;
            lines.Add("gutter " + name + " formatRight=" + right + " clientW=" + client + " gutter=" + gutter);
            if (right > client - gutter + 2)
            {
                lines.Add("SCROLLHIDE GUTTER TOO SMALL " + name);
                return 1;
            }
            return 0;
        }

        static int ScrollHideOne(IPbind.MainForm main, IPbind.IAutoHideArea box, string name,
            Point away, string outPrefix, List<string> lines, MethodInfo log, bool full)
        {
            int problems = 0;
            if (box.MaxFirstLine() <= 0) return 0;
            IPbind.AutoHideScrollBars.TestCursorOverride = away;
            Pump(5800);
            lines.Add(name + " after 5.8s away shown=" + box.BarShown + " pointer=" + box.State.PointerOver);
            if (box.BarShown) { lines.Add("SCROLLHIDE STILL SHOWN after idle " + name); problems++; }
            string hiddenPng = outPrefix + "-" + name + "-hidden.png";
            Capture(main.Handle, hiddenPng);
            int hiddenPx = CountGutterThumb(hiddenPng, main, box, lines, "hidden");
            Rectangle winR = WinRect(main.Handle);
            Rectangle ovR = box.OverlayScreenRect;
            // At 175% on 1080p the console (and its gutter) sit on the form's
            // auto-scroll edge; mid-gray there is the window/scroll chrome, not our thumb.
            bool atFormEdge = ovR.Right >= winR.Right - 8;
            if (hiddenPx >= 20 && !atFormEdge) { lines.Add("SCROLLHIDE THUMB STILL PAINTED after idle " + name); problems++; }
            else if (hiddenPx >= 20 && atFormEdge) lines.Add("gutter thumb hidden ignored at form edge " + name);

            Rectangle bar = box.OverlayScreenRect;
            if (bar.IsEmpty) { lines.Add("SCROLLHIDE no overlay " + name); return problems + 1; }
            Point onBar = new Point(bar.X + Math.Max(1, bar.Width / 2), bar.Y + bar.Height / 2);
            IPbind.AutoHideScrollBars.TestCursorOverride = onBar;
            Pump(800);
            lines.Add(name + " on bar shown=" + box.BarShown + " rect=" + bar);
            if (!box.BarShown) { lines.Add("SCROLLHIDE NOT SHOWN on hover " + name); problems++; }
            string hoverPng = outPrefix + "-" + name + "-hover.png";
            Capture(main.Handle, hoverPng);
            int hoverPx = CountGutterThumb(hoverPng, main, box, lines, "hover");
            if (hoverPx < 10) { lines.Add("SCROLLHIDE THUMB NOT PAINTED on hover " + name); problems++; }

            // Cursor parked on the bar: must stay visible past 5s.
            Pump(6000);
            lines.Add(name + " parked 6s shown=" + box.BarShown);
            if (!box.BarShown) { lines.Add("SCROLLHIDE HID UNDER CURSOR " + name); problems++; }

            if (log != null)
            {
                for (int i = 0; i < 8; i++) log.Invoke(main, new object[] { "append while hovered " + i, "INFO" });
                Pump(400);
                lines.Add(name + " append hovered shown=" + box.BarShown);
                if (!box.BarShown) { lines.Add("SCROLLHIDE HID ON HOVERED APPEND " + name); problems++; }
            }

            IPbind.AutoHideScrollBars.TestCursorOverride = away;
            Pump(400);
            if (log != null)
            {
                for (int i = 0; i < 8; i++) log.Invoke(main, new object[] { "append while away " + i, "INFO" });
            }
            Pump(5800);
            lines.Add(name + " after append-away shown=" + box.BarShown);
            if (box.BarShown) { lines.Add("SCROLLHIDE APPEND RESET TIMER " + name); problems++; }
            Capture(main.Handle, outPrefix + "-" + name + "-after-append-away.png");

            // Wheel over the area should show the bar.
            Rectangle area = box.RectangleToScreen(box.ClientRectangle);
            Point mid = new Point(area.X + area.Width / 2, area.Y + area.Height / 2);
            IPbind.AutoHideScrollBars.TestCursorOverride = mid;
            Pump(400);
            box.HandleWheel(-120 << 16);
            Pump(300);
            lines.Add(name + " after wheel shown=" + box.BarShown + " first=" + box.FirstVisibleLine());
            if (!box.BarShown) { lines.Add("SCROLLHIDE WHEEL DID NOT SHOW " + name); problems++; }

            if (full)
            {
                IPbind.AutoHideScrollBars.TestCursorOverride = away;
                Pump(400);
                box.ScrollToFirst(Math.Max(1, box.MaxFirstLine() / 3));
                Pump(200);
                int keyBefore = box.FirstVisibleLine();
                box.Focus(); Pump(200);
                // D4: keys go to the box's own HWND (no global keyboard input).
                SendMessage(box.Handle, 0x0100, (IntPtr)0x22, IntPtr.Zero); // WM_KEYDOWN VK_NEXT
                SendMessage(box.Handle, 0x0101, (IntPtr)0x22, IntPtr.Zero); // WM_KEYUP VK_NEXT
                Pump(400);
                lines.Add(name + " after pgdn shown=" + box.BarShown + " first=" + box.FirstVisibleLine() + " (was " + keyBefore + ")");
                if (!box.BarShown) { lines.Add("SCROLLHIDE KEYBOARD DID NOT SHOW " + name); problems++; }
                if (box.FirstVisibleLine() == keyBefore) { lines.Add("SCROLLHIDE KEYBOARD DID NOT MOVE " + name); problems++; }

                IPbind.AutoHideScrollBars.TestCursorOverride = onBar;
                Pump(400);
                box.ScrollToFirst(Math.Max(1, box.MaxFirstLine() / 3));
                Pump(400);
                Rectangle thumb = box.ThumbScreenRect;
                lines.Add(name + " thumb=" + thumb);
                if (!thumb.IsEmpty)
                {
                    int before = box.FirstVisibleLine();
                    Point dragFrom = new Point(thumb.X + thumb.Width / 2, thumb.Y + thumb.Height / 2);
                    Point dragTo = new Point(dragFrom.X, Math.Min(area.Bottom - 4, dragFrom.Y + Math.Max(30, area.Height / 3)));
                    IPbind.AutoHideScrollBars.TestCursorOverride = dragFrom;
                    Pump(200);
                    // D4: drag the thumb with mouse messages on the overlay bar's own HWND.
                    IntPtr ov = OverlayHandle(box);
                    Point cFrom = OverlayClient(box, ov, dragFrom);
                    Point cTo = OverlayClient(box, ov, dragTo);
                    SendMessage(ov, 0x0201, (IntPtr)1, MakeLParam(cFrom)); // WM_LBUTTONDOWN MK_LBUTTON
                    Pump(80);
                    SendMessage(ov, 0x0200, (IntPtr)1, MakeLParam(cTo)); // WM_MOUSEMOVE MK_LBUTTON
                    Pump(200);
                    SendMessage(ov, 0x0202, IntPtr.Zero, MakeLParam(cTo)); // WM_LBUTTONUP
                    Pump(300);
                    Pump(300);
                    int after = box.FirstVisibleLine();
                    lines.Add(name + " drag first " + before + " -> " + after + " shown=" + box.BarShown);
                    if (after == before) { lines.Add("SCROLLHIDE DRAG DID NOT MOVE " + name); problems++; }
                    if (!box.BarShown) { lines.Add("SCROLLHIDE DRAG HID BAR " + name); problems++; }
                }
                else lines.Add("SCROLLHIDE no thumb to drag " + name);
            }

            IPbind.AutoHideScrollBars.TestCursorOverride = away;
            Pump(5800);
            int paints0 = box.DebugPaintCount;
            Pump(2000);
            int paints = box.DebugPaintCount - paints0;
            lines.Add(name + " idle paints=" + paints + " shown=" + box.BarShown);
            if (box.BarShown) { lines.Add("SCROLLHIDE STILL SHOWN after final idle " + name); problems++; }
            if (paints > 8) { lines.Add("SCROLLHIDE FLICKER " + name + " idlePaints=" + paints); problems++; }
            return problems;
        }

        [DllImport("user32.dll", EntryPoint = "SendMessage", CharSet = CharSet.Auto)]
        static extern IntPtr SendMessageRect(IntPtr hWnd, int msg, IntPtr wParam, ref RECT lParam);
        static IntPtr MakeLParam(Point p) { return (IntPtr)(((p.Y & 0xFFFF) << 16) | (p.X & 0xFFFF)); }

        // The overlay scrollbar HWND of an auto-hide area (console or IP list).
        static IntPtr OverlayHandle(object box)
        {
            object core = box;
            System.Reflection.FieldInfo cf = box.GetType().GetField("core", F);
            if (cf != null) core = cf.GetValue(box);
            System.Reflection.FieldInfo of = core.GetType().GetField("overlay", F);
            System.Windows.Forms.Control ov = (System.Windows.Forms.Control)of.GetValue(core);
            return ov.Handle;
        }

        static Point OverlayClient(object box, IntPtr overlay, Point screen)
        {
            System.Windows.Forms.Control ov = System.Windows.Forms.Control.FromHandle(overlay);
            return ov.PointToClient(screen);
        }


        // The auto-hide overlay is meant to sit in the text box's reserved right margin.
        static bool GutterOverlayPair(Control a, Control b)
        {
            string an = a.GetType().Name, bn = b.GetType().Name;
            bool aBox = an == "AutoHideScrollBox" || an == "ConsoleBox";
            bool bBox = bn == "AutoHideScrollBox" || bn == "ConsoleBox";
            return (an == "OverlayBar" && bBox) || (bn == "OverlayBar" && aBox);
        }

        static int CheckUncheckedBoxes(Form form, string png, List<string> lines)
        {
            System.Reflection.FieldInfo darkField = form.GetType().GetField("dark", F);
            bool dark = darkField != null && (bool)darkField.GetValue(form);
            if (!dark) return 0;
            if (!File.Exists(png)) { lines.Add("UNCHECKED BOX missing shot " + png); return 1; }
            int bad = 0;
            using (Bitmap b = new Bitmap(png))
            {
                Rectangle win = WinRect(form.Handle);
                string[] fields = new string[] { "chkAll", "chkGateway", "understandBox", "dontShowBox", "launchCheckBox" };
                for (int i = 0; i < fields.Length; i++)
                {
                    System.Reflection.FieldInfo fi = form.GetType().GetField(fields[i], F);
                    if (fi == null) continue;
                    CheckBox box = fi.GetValue(form) as CheckBox;
                    if (box == null || !box.Visible) continue;
                    if (box.Checked) continue;
                    Rectangle scr = box.RectangleToScreen(box.ClientRectangle);
                    int glyph = Math.Min(scr.Height, Math.Max(12, scr.Height - 2));
                    Rectangle area = new Rectangle(
                        scr.X - win.X,
                        scr.Y - win.Y + Math.Max(0, (scr.Height - glyph) / 2),
                        glyph, glyph);
                    int white = CountNearWhite(b, area);
                    lines.Add("unchecked box " + fields[i] + " whitePct=" + white + " area=" + area);
                    if (white >= 25)
                    {
                        lines.Add("UNCHECKED BOX BRIGHT WHITE " + fields[i] + " whitePct=" + white);
                        bad++;
                    }
                }
            }
            return bad;
        }

        static int CheckAboutPlacement(IPbind.MainForm main, List<string> lines)
        {
            if (typeof(IPbind.MainForm).GetField("lblVersion", F) != null)
            {
                lines.Add("VERSION LABEL STILL PRESENT");
                return 1;
            }
            foreach (Control c in main.Controls)
            {
                if (c is Label && c.Text == ("v" + IPbind.BuildInfo.DisplayVersion))
                {
                    lines.Add("VERSION LABEL STILL PRESENT text='" + c.Text + "' " + c.Bounds);
                    return 1;
                }
            }
            Button about = (Button)typeof(IPbind.MainForm).GetField("btnAbout", F).GetValue(main);
            Control console = (Control)typeof(IPbind.MainForm).GetField("console", F).GetValue(main);
            float sc = (float)typeof(IPbind.MainForm).GetField("sc", F).GetValue(main);
            int gap = (int)Math.Round(10 * sc);
            int wantW = (int)Math.Round(96 * sc);
            int wantH = (int)Math.Round(26 * sc);
            int slop = 1;
            lines.Add("about " + about.Bounds + " console " + console.Bounds + " rightDelta=" + (about.Right - console.Right)
                + " belowDelta=" + (about.Top - (console.Bottom + gap)) + " sizeWant=" + wantW + "x" + wantH);
            int bad = 0;
            if (Math.Abs(about.Right - console.Right) > slop) { lines.Add("ABOUT NOT RIGHT ALIGNED"); bad++; }
            if (Math.Abs(about.Top - (console.Bottom + gap)) > slop) { lines.Add("ABOUT VERTICAL CHANGED"); bad++; }
            if (Math.Abs(about.Width - wantW) > slop || Math.Abs(about.Height - wantH) > slop)
            { lines.Add("ABOUT SIZE CHANGED"); bad++; }
            return bad;
        }

        // Crop a child HWND out of a window screenshot, with a little padding.
        static void CropFromWindow(string windowPng, IntPtr window, IntPtr child, string dest, int pad)
        {
            Rectangle win = WinRect(window);
            Rectangle ch = WinRect(child);
            using (Bitmap b = new Bitmap(windowPng))
            {
                Rectangle crop = new Rectangle(ch.X - win.X - pad, ch.Y - win.Y - pad, ch.Width + pad * 2, ch.Height + pad * 2);
                crop.Intersect(new Rectangle(0, 0, b.Width, b.Height));
                if (crop.Width <= 0 || crop.Height <= 0) return;
                using (Bitmap c = b.Clone(crop, b.PixelFormat))
                    c.Save(dest, ImageFormat.Png);
            }
        }

        // Share of near-white pixels in a rectangle, or the whole image if area is empty.
        static int CountNearWhite(Bitmap b, Rectangle area)
        {
            if (area.IsEmpty) area = new Rectangle(0, 0, b.Width, b.Height);
            area.Intersect(new Rectangle(0, 0, b.Width, b.Height));
            if (area.Width <= 0 || area.Height <= 0) return 0;
            int n = 0;
            for (int y = area.Top; y < area.Bottom; y++)
                for (int x = area.Left; x < area.Right; x++)
                {
                    Color c = b.GetPixel(x, y);
                    if (c.R >= 220 && c.G >= 220 && c.B >= 220) n++;
                }
            return n * 100 / Math.Max(1, area.Width * area.Height);
        }

        // Sample the drop-arrow well, avoiding the centered chevron, which may be light on purpose.
        static int ButtonWellBrightness(Bitmap b, Rectangle button)
        {
            Point[] pts = new Point[]
            {
                new Point(button.Left + 2, button.Top + 2),
                new Point(button.Right - 3, button.Top + 2),
                new Point(button.Left + 2, button.Bottom - 3),
                new Point(button.Right - 3, button.Bottom - 3)
            };
            int s = 0, n = 0;
            for (int i = 0; i < pts.Length; i++)
            {
                if (pts[i].X < 0 || pts[i].Y < 0 || pts[i].X >= b.Width || pts[i].Y >= b.Height) continue;
                Color c = b.GetPixel(pts[i].X, pts[i].Y);
                s += (c.R + c.G + c.B) / 3;
                n++;
            }
            return n == 0 ? 255 : s / n;
        }

        static int CheckComboChrome(IPbind.MainForm main, string png, List<string> lines)
        {
            bool dark = (bool)typeof(IPbind.MainForm).GetField("dark", F).GetValue(main);
            ComboBox adapter = (ComboBox)typeof(IPbind.MainForm).GetField("combo", F).GetValue(main);
            ComboBox gateway = (ComboBox)typeof(IPbind.MainForm).GetField("cboGwIp", F).GetValue(main);
            int bad = 0;
            string adapterCrop = png.Replace(".png", "-combo-adapter.png");
            CropFromWindow(png, main.Handle, adapter.Handle, adapterCrop, 2);
            bad += ReportComboCrop(adapterCrop, "adapter-closed", dark, lines);
            if (gateway.Visible)
            {
                string gwCrop = png.Replace(".png", "-combo-gateway.png");
                CropFromWindow(png, main.Handle, gateway.Handle, gwCrop, 2);
                bad += ReportComboCrop(gwCrop, "gateway-closed-empty", dark, lines);

                bool wasEnabled = gateway.Enabled;
                gateway.Enabled = false; Pump(200);
                Capture(main.Handle, png.Replace(".png", "-combo-gateway-disabled-window.png"));
                string gwOff = png.Replace(".png", "-combo-gateway-disabled.png");
                CropFromWindow(png.Replace(".png", "-combo-gateway-disabled-window.png"), main.Handle, gateway.Handle, gwOff, 2);
                bad += ReportComboCrop(gwOff, "gateway-disabled", dark, lines);
                gateway.Enabled = wasEnabled; Pump(100);
            }

            if (dark)
            {
                adapter.Items.Add("Ethernet   |   Test adapter   [Up]");
                adapter.Items.Add("Wi-Fi   |   Test wifi   [Up]");
                adapter.DroppedDown = true; Pump(400);
                IPbind.WindowTheme.ComboBoxInfo info;
                if (IPbind.WindowTheme.TryGetComboBoxInfo(adapter.Handle, out info) && info.hwndList != IntPtr.Zero)
                {
                    string listPng = png.Replace(".png", "-combo-adapter-list.png");
                    Capture(info.hwndList, listPng);
                    bad += ReportComboCrop(listPng, "adapter-open-list", true, lines);
                }
                else
                {
                    lines.Add("COMBO LIST HWND missing");
                    bad++;
                }
                adapter.DroppedDown = false; Pump(200);
                // Put the closed field back how it was (empty, no selection).
                adapter.Items.Clear();
                adapter.Invalidate(); Pump(200);
                Capture(main.Handle, png);
            }
            return bad;
        }

        static int ReportComboCrop(string png, string tag, bool dark, List<string> lines)
        {
            if (!File.Exists(png))
            {
                lines.Add("combo " + tag + " MISSING " + png);
                return 1;
            }
            using (Bitmap b = new Bitmap(png))
            {
                int overall = CountNearWhite(b, Rectangle.Empty);
                // Closed combos are wide; treat the right-hand square as the arrow well.
                bool closed = b.Width > b.Height * 2;
                int fieldPct = overall, well = -1, buttonPct = -1;
                if (closed)
                {
                    int bw = Math.Max(16, b.Height - 4);
                    Rectangle button = new Rectangle(b.Width - bw, 0, bw, b.Height);
                    Rectangle field = new Rectangle(0, 0, Math.Max(1, b.Width - bw), b.Height);
                    fieldPct = CountNearWhite(b, field);
                    buttonPct = CountNearWhite(b, button);
                    well = ButtonWellBrightness(b, button);
                    lines.Add("combo " + tag + " whitePct=" + overall + " fieldWhite=" + fieldPct
                        + " buttonWhite=" + buttonPct + " buttonWell=" + well + " file=" + png);
                }
                else
                    lines.Add("combo " + tag + " whitePct=" + overall + " file=" + png);

                if (!dark) return 0;
                // A dark field may have light text; a dark arrow well may have a light
                // chevron. The bug is a glaring white field or a white button well
                // (measured ~240 on the system chrome, vs ~24-50 once themed).
                if (closed && (fieldPct > 25 || buttonPct > 50 || well >= 180))
                {
                    lines.Add("COMBO WHITE " + tag);
                    return 1;
                }
                if (!closed && overall > 25)
                {
                    lines.Add("COMBO WHITE " + tag);
                    return 1;
                }
                return 0;
            }
        }

        static void DumpFonts(Form f, List<string> lines)
        {
            Dictionary<string, int> seen = new Dictionary<string, int>();
            foreach (Control c in Walk(f))
            {
                if (!c.Visible && c != f) continue;
                Font font = c.Font;
                string key = c.GetType().Name + " '" + Short(c.Text) + "' -> " + font.Name + " " + font.Style + " " + font.Size.ToString("0.##") + font.Unit;
                lines.Add("font " + key);
            }
            FieldInfo intro = f.GetType().GetField("intro", F);
            if (intro != null)
            {
                object runs = intro.GetValue(f);
                FieldInfo wordsF = runs.GetType().GetField("words", F);
                foreach (object w in (System.Collections.IEnumerable)wordsF.GetValue(runs))
                {
                    Font wf = (Font)w.GetType().GetField("Font", F).GetValue(w);
                    string txt = (string)w.GetType().GetField("Text", F).GetValue(w);
                    if (wf.Name.IndexOf("Semibold") >= 0 || wf.Style != FontStyle.Regular) lines.Add("font intro-run '" + txt.Trim() + "' -> " + wf.Name + " " + wf.Style);
                }
            }
            // Only the replica (700 in the mockup) and About's version line may be Bold.
            foreach (Control c in Walk(f))
            {
                if (!c.Visible || c == f) continue;
                if ((c.Font.Style & FontStyle.Bold) != 0 && c.GetType().Name != "ButtonReplica" && c.Text != ("Version " + IPbind.BuildInfo.DisplayVersion))
                    lines.Add("UNEXPECTED BOLD " + c.GetType().Name + " '" + Short(c.Text) + "'");
                if (!c.Font.Name.StartsWith("Segoe UI"))
                    lines.Add("UNEXPECTED FAMILY " + c.Font.Name);
                ButtonBase bb = c as ButtonBase;
                Label lb = c as Label;
                if ((bb != null && bb.UseCompatibleTextRendering) || (lb != null && lb.UseCompatibleTextRendering))
                    lines.Add("GDI+ TEXT " + c.GetType().Name + " '" + Short(c.Text) + "'");
            }
        }

        static string Short(string s) { s = (s ?? "").Replace("\r\n", " / "); return s.Length > 40 ? s.Substring(0, 40) + "..." : s; }

        // ---------- icons ----------
        static string Classify(Bitmap b)
        {
            int amber = 0, orange = 0, gray = 0, teal = 0, opaque = 0;
            for (int y = 0; y < b.Height; y++)
                for (int x = 0; x < b.Width; x++)
                {
                    Color c = b.GetPixel(x, y);
                    if (c.A < 128) continue;
                    opaque++;
                    if (c.R > 200 && c.G > 150 && c.G < 225 && c.B < 120) amber++;
                    else if (c.R > 200 && c.G > 70 && c.G < 150 && c.B < 90) orange++;
                    else if (Math.Abs(c.R - 46) < 14 && Math.Abs(c.G - 46) < 14 && Math.Abs(c.B - 48) < 14) gray++;
                    else if (c.G > 140 && c.B > 120 && c.R < 100) teal++;
                }
            string verdict = (orange > amber || orange * 20 > opaque) ? "ORANGE" : (teal > amber ? "TEAL" : (gray > opaque / 3 && amber > 0 ? "GRAY+AMBER" : "UNKNOWN"));
            return verdict + " (px " + b.Width + " opaque=" + opaque + " gray=" + gray + " amber=" + amber + " orange=" + orange + " teal=" + teal + ")";
        }

        static void SaveIcon(Bitmap b, string dir, string name) { try { b.Save(Path.Combine(dir, name + ".png"), ImageFormat.Png); } catch { } }

        static int Icons(string exe, string outDir, string report)
        {
            Directory.CreateDirectory(outDir);
            List<string> lines = new List<string>();
            int bad = 0;
            int[] sizes = new int[] { 16, 20, 24, 32, 48, 64, 256 };
            foreach (int s in sizes)
            {
                IntPtr[] h = new IntPtr[1]; int[] id = new int[1];
                int n = PrivateExtractIcons(exe, 0, s, s, h, id, 1, 0);
                if (n < 1 || h[0] == IntPtr.Zero) { lines.Add("exe " + s + ": none"); bad++; continue; }
                using (Bitmap b = IconBitmap(h[0], s))
                {
                    string v = Classify(b); lines.Add("exe-embedded " + s + ": " + v); SaveIcon(b, outDir, "exe-" + s);
                    if (!v.StartsWith("GRAY+AMBER")) bad++;
                }
                DestroyIcon(h[0]);
            }
            File.WriteAllText(TestScratch.File("uishot", "ipb-icons-update-check.txt"), "manual");
            IPbind.MainForm main = new IPbind.MainForm();
            main.StartPosition = FormStartPosition.Manual; main.Location = new Point(20, 20);
            main.Show(); Pump(1500);
            Form popup = new IPbind.DhcpReminderForm(main, true, 1f);
            popup.StartPosition = FormStartPosition.Manual; popup.Location = new Point(60, 60);
            popup.Show(main); Pump(600);
            Form about = new IPbind.AboutForm(main, true, 1f, TestScratch.File("uishot", "ipb-icons-update-check.txt"), AboutPopupFile);
            about.StartPosition = FormStartPosition.Manual; about.Location = new Point(100, 100);
            about.Show(main); Pump(600);
            foreach (Form f in new Form[] { main, popup, about })
            {
                string tag = f.GetType().Name;
                foreach (int s in sizes)
                {
                    using (Icon sized = new Icon(f.Icon, s, s)) using (Bitmap b = IconBitmap(sized.Handle, s))
                    {
                        string v = Classify(b); lines.Add(tag + " Form.Icon " + s + ": " + v); SaveIcon(b, outDir, tag + "-formicon-" + s);
                        if (!v.StartsWith("GRAY+AMBER")) bad++;
                    }
                }
                foreach (int which in new int[] { 1, 0, 2 })
                {
                    IntPtr hi = SendMessage(f.Handle, 0x007F, (IntPtr)which, IntPtr.Zero); // WM_GETICON
                    string name = which == 1 ? "ICON_BIG" : which == 0 ? "ICON_SMALL" : "ICON_SMALL2";
                    if (hi == IntPtr.Zero) { lines.Add(tag + " WM_GETICON " + name + ": none"); if (which != 2) bad++; continue; }
                    using (Bitmap b = IconBitmap(hi, which == 1 ? 32 : 16))
                    {
                        string v = Classify(b); lines.Add(tag + " WM_GETICON " + name + ": " + v); SaveIcon(b, outDir, tag + "-wmgeticon-" + name);
                        if (!v.StartsWith("GRAY+AMBER")) bad++;
                    }
                }
            }
            about.Close(); popup.Close(); main.Close();
            lines.Add("BAD=" + bad);
            File.WriteAllLines(report, lines.ToArray());
            return bad == 0 ? 0 : 1;
        }

        // ---------- 2.3.134: width on tall high-resolution screens ----------
        // Lays the reminder out against a given work area (as the dialog does for
        // the monitor it opens on) and reports the logical width. On a screen that
        // has room, the width must be the design 640 at every scale.
        static int TallWidth(string report)
        {
            List<string> lines = new List<string>();
            int bad = 0;
            Form owner = new Form(); owner.ShowInTaskbar = false;
            FieldInfo workF = typeof(IPbind.PerMonitorDialog).GetField("layoutWork", F);
            MethodInfo layout = typeof(IPbind.DhcpReminderForm).GetMethod("LayoutContent", F);
            Rectangle[] works = new Rectangle[] {
                new Rectangle(0, 0, 1920, 1032), new Rectangle(0, 0, 2560, 1392),
                new Rectangle(0, 0, 3440, 1392), new Rectangle(0, 0, 3840, 2088) };
            foreach (Rectangle work in works)
                foreach (float sc in new float[] { 1f, 1.25f, 1.5f, 1.75f, 2f })
                {
                    IPbind.DhcpReminderForm f = new IPbind.DhcpReminderForm(owner, true, sc);
                    workF.SetValue(f, work);
                    layout.Invoke(f, null);
                    workF.SetValue(f, Rectangle.Empty);
                    Size c = f.LayoutClientSize;
                    float logicalW = c.Width / sc, logicalH = c.Height / sc;
                    // Content needs about 630 logical px plus a frame; if that fits the
                    // work area, nothing should be widened.
                    bool room = 680 * sc <= work.Height;
                    bool ok = !room || (Math.Abs(logicalW - 640) < 1.5f && logicalH >= 620);
                    lines.Add((ok ? "OK " : "FAIL ") + "work " + work.Width + "x" + work.Height + " scale " + sc
                        + " client " + c + " logical " + logicalW.ToString("0") + "x" + logicalH.ToString("0")
                        + (room ? " (room: expect 640 wide)" : " (short screen: may widen)"));
                    if (!ok) bad++;
                    f.Dispose();
                }
            owner.Dispose();
            lines.Add("BAD=" + bad);
            File.WriteAllLines(report, lines.ToArray());
            return bad == 0 ? 0 : 1;
        }

        // Picture of the reminder as laid out for a 3840x2088 work area (4K at
        // 175/200%). The runner display is 1080p, so the dialog is hosted as a
        // borderless child of a small form and painted with DrawToBitmap.
        static int TallShot(string outDir, string report)
        {
            Directory.CreateDirectory(outDir);
            List<string> lines = new List<string>();
            FieldInfo workF = typeof(IPbind.PerMonitorDialog).GetField("layoutWork", F);
            MethodInfo layout = typeof(IPbind.DhcpReminderForm).GetMethod("LayoutContent", F);
            Form owner = new Form(); owner.ShowInTaskbar = false;
            foreach (float sc in new float[] { 1f, 1.5f, 1.75f, 2f })
            {
                try
                {
                    IPbind.DhcpReminderForm f = new IPbind.DhcpReminderForm(owner, true, sc);
                    f.TopLevel = false;
                    f.FormBorderStyle = FormBorderStyle.None;
                    Form host = new Form(); host.ShowInTaskbar = false; host.StartPosition = FormStartPosition.Manual;
                    host.Location = new Point(0, 0); host.Size = new Size(300, 200);
                    host.Controls.Add(f);
                    host.Show(); f.Show(); Pump(300);
                    workF.SetValue(f, new Rectangle(0, 0, 3840, 2088));
                    layout.Invoke(f, null);
                    workF.SetValue(f, Rectangle.Empty);
                    Size c = f.LayoutClientSize;
                    f.Size = c; Pump(300);
                    using (Bitmap b = new Bitmap(c.Width, c.Height))
                    {
                        f.DrawToBitmap(b, new Rectangle(Point.Empty, c));
                        b.Save(Path.Combine(outDir, "popup-4k-" + ((int)Math.Round(sc * 100)) + ".png"), ImageFormat.Png);
                    }
                    lines.Add("scale " + sc + " client " + c + " logical " + (c.Width / sc).ToString("0") + "x" + (c.Height / sc).ToString("0") + " drawn " + f.Size);
                    host.Close(); f.Dispose();
                }
                catch (Exception ex) { lines.Add("scale " + sc + " ERROR " + ex.GetType().Name + ": " + ex.Message); }
            }
            File.WriteAllLines(report, lines.ToArray());
            return 0;
        }

        // About's update checkbox: always shown; turning it on goes through the
        // privacy consent (auto-accepted here), turning it off saves "manual".
        static int AboutCheck(string outDir, string report)
        {
            Directory.CreateDirectory(outDir);
            List<string> lines = new List<string>();
            int bad = 0;
            string file = TestScratch.File("uishot", "ipb-aboutcheck-update-check.txt");
            Form owner = new Form(); owner.ShowInTaskbar = false; owner.StartPosition = FormStartPosition.Manual;
            owner.Location = new Point(40, 40); owner.Size = new Size(400, 200); owner.Show();
            foreach (string start in new string[] { "manual", "auto" })
            {
                File.WriteAllText(file, start);
                IPbind.AboutForm f = new IPbind.AboutForm(owner, true, 1f, file, AboutPopupFile);
                f.StartPosition = FormStartPosition.Manual; f.Location = new Point(60, 60);
                f.Show(owner); Pump(800);
                CheckBox lc = (CheckBox)typeof(IPbind.AboutForm).GetField("launchCheckBox", F).GetValue(f);
                Label cap = (Label)typeof(IPbind.AboutForm).GetField("launchCheckLabel", F).GetValue(f);
                bool expect = start == "auto";
                lines.Add("start=" + start + " visible=" + lc.Visible + " checked=" + lc.Checked + " label='" + cap.Text + "'");
                if (!lc.Visible || !cap.Visible || lc.Checked != expect) { lines.Add("FAIL initial state"); bad++; }
                if (cap.Text != "Check for updates at launch (recommended)") { lines.Add("FAIL label"); bad++; }
                Capture(f.Handle, Path.Combine(outDir, "about-start-" + start + ".png"));
                // Cancel the consent first: stays off.
                if (!expect)
                {
                    bool consentSeen = false;
                    Timer cancel = new Timer(); cancel.Interval = 700;
                    cancel.Tick += delegate
                    {
                        foreach (Form o in Application.OpenForms)
                            if (o is IPbind.PrivacyConsentForm) { consentSeen = true; cancel.Stop(); o.DialogResult = DialogResult.Cancel; break; }
                    };
                    cancel.Start();
                    lc.Checked = true; Pump(300); cancel.Stop();
                    string after = File.ReadAllText(file).Trim();
                    lines.Add("check+cancel: consentShown=" + consentSeen + " checked=" + lc.Checked + " file=" + after);
                    if (!consentSeen || lc.Checked || after != "manual") { lines.Add("FAIL cancel"); bad++; }
                    bool seen2 = false;
                    Timer agree = new Timer(); agree.Interval = 700;
                    agree.Tick += delegate
                    {
                        foreach (Form o in Application.OpenForms)
                            if (o is IPbind.PrivacyConsentForm) { seen2 = true; agree.Stop(); o.DialogResult = DialogResult.OK; break; }
                    };
                    agree.Start();
                    lc.Checked = true; Pump(600); agree.Stop();
                    after = File.ReadAllText(file).Trim();
                    lines.Add("check+agree: consentShown=" + seen2 + " checked=" + lc.Checked + " file=" + after);
                    if (!seen2 || !lc.Checked || after != "auto") { lines.Add("FAIL agree"); bad++; }
                    Capture(f.Handle, Path.Combine(outDir, "about-after-agree.png"));
                }
                lc.Checked = false; Pump(600);
                string off = File.ReadAllText(file).Trim();
                lines.Add("uncheck: checked=" + lc.Checked + " file=" + off);
                if (lc.Checked || off != "manual") { lines.Add("FAIL uncheck"); bad++; }
                Capture(f.Handle, Path.Combine(outDir, "about-after-uncheck-" + start + ".png"));
                f.Close(); f.Dispose(); Pump(300);
            }
            owner.Close();
            lines.Add("BAD=" + bad);
            File.WriteAllLines(report, lines.ToArray());
            return bad == 0 ? 0 : 1;
        }

        static void PrepareChecked(Form f)
        {
            IPbind.DhcpReminderForm popup = f as IPbind.DhcpReminderForm;
            if (popup != null)
            {
                CheckBox box = (CheckBox)typeof(IPbind.DhcpReminderForm).GetField("understandBox", F).GetValue(popup);
                box.Checked = true;
            }
            IPbind.AboutForm about = f as IPbind.AboutForm;
            if (about != null)
            {
                // Already opened with "auto" in the update-check file; keep it ticked
                // without going through the privacy consent dialog.
                CheckBox box = (CheckBox)typeof(IPbind.AboutForm).GetField("launchCheckBox", F).GetValue(about);
                FieldInfo silent = typeof(IPbind.AboutForm).GetField("settingLaunchCheck", F);
                silent.SetValue(about, true);
                try { box.Checked = true; }
                finally { silent.SetValue(about, false); }
            }
            Pump(300);
        }


        // 2.3.153: About gets the dismissed-popup flag files so the "Reset dismissed
        // warning popups" button row is laid out and checked.
        static readonly string[] AboutPopupFile = IPbind.DismissedPopups.FilesIn(TestScratch.Dir("uishot/ipb-about-popups"));

        static int CheckAboutGaps(IPbind.AboutForm f, List<string> lines, float scale)
        {
            int slop = 1;
            int faults = 0;
            Label tagline = (Label)typeof(IPbind.AboutForm).GetField("tagline", F).GetValue(f);
            Label credit = (Label)typeof(IPbind.AboutForm).GetField("creditLink", F).GetValue(f);
            Label lic = (Label)typeof(IPbind.AboutForm).GetField("licenseLink", F).GetValue(f);
            Label cap = (Label)typeof(IPbind.AboutForm).GetField("launchCheckLabel", F).GetValue(f);
            // 2.3.153: the "Reset dismissed warning popups" button sits under the
            // update row; the privacy gap is measured from the last row.
            Control reset = (Control)typeof(IPbind.AboutForm).GetField("resetPopupsButton", F).GetValue(f);
            Control lastCap = reset != null && reset.Visible ? reset : (Control)cap;
            Label status = (Label)typeof(IPbind.AboutForm).GetField("statusLabel", F).GetValue(f);
            Label priv = (Label)typeof(IPbind.AboutForm).GetField("privacyLabel", F).GetValue(f);
            Panel footer = (Panel)typeof(IPbind.AboutForm).GetField("footer", F).GetValue(f);
            int[] got = new int[] {
                credit.Top - tagline.Bottom,
                lic.Top - credit.Bottom,
                cap.Top - lic.Bottom,
                priv.Top - (status.Visible ? status.Bottom : lastCap.Bottom),
                footer.Top - priv.Bottom
            };
            int[] want = new int[] {
                (int)Math.Round(18 * scale),
                (int)Math.Round(8 * scale),
                (int)Math.Round(16 * scale),
                (int)Math.Round(18 * scale),
                (int)Math.Round(20 * scale)
            };
            string[] names = new string[] { "tagline-credit", "credit-license", "license-checkbox", "checkbox-privacy", "privacy-footer" };
            for (int i = 0; i < got.Length; i++)
            {
                string row = "gap " + names[i] + " got=" + got[i] + " want=" + want[i];
                if (Math.Abs(got[i] - want[i]) > slop)
                {
                    row += " GAP CHANGED";
                    faults++;
                }
                lines.Add(row);
            }
            Rectangle win = WinRect(f.Handle);
            Rectangle work = WorkArea(f.Handle);
            bool fits = work.IsEmpty || work.Contains(win);
            lines.Add("fitsWork=" + fits + " window=" + win + " work=" + work);
            if (!fits)
            {
                lines.Add("ABOUT DOES NOT FIT WORK AREA");
                faults++;
            }
            return faults;
        }

        // Crop each RoundCheckBox from the window shot and fail if the check or
        // square overflows the control (the 2.3.135 mixed-DPI blow-out).
        static int CheckCheckBoxPaint(Form f, string windowPng, string cropPrefix, List<string> lines, float scale)
        {
            int faults = 0;
            if (!File.Exists(windowPng))
            {
                lines.Add("CHECKBOX no window shot " + windowPng);
                return 1;
            }
            Rectangle win = WinRect(f.Handle);
            using (Bitmap src = new Bitmap(windowPng))
            {
                int n = 0;
                foreach (Control c in Walk(f))
                {
                    IPbind.RoundCheckBox box = c as IPbind.RoundCheckBox;
                    if (box == null || !box.Visible || !box.IsHandleCreated) continue;
                    Rectangle screen = ControlScreenRect(box);
                    int x = screen.X - win.X, y = screen.Y - win.Y;
                    if (screen.Width < 8 || screen.Height < 8) continue;
                    Rectangle cropRc = new Rectangle(x, y, screen.Width, screen.Height);
                    cropRc.Intersect(new Rectangle(0, 0, src.Width, src.Height));
                    if (cropRc.Width < 8 || cropRc.Height < 8)
                    {
                        lines.Add("CHECKBOX crop missed " + box.AccessibleName + " screen=" + screen + " win=" + win);
                        faults++;
                        continue;
                    }
                    using (Bitmap crop = src.Clone(cropRc, src.PixelFormat))
                    {
                        string png = cropPrefix + "-" + n + ".png";
                        crop.Save(png, ImageFormat.Png);
                        int expectSide = IPbind.RoundCheckBox.SideFor(scale);
                        Color surface = box.Surface;
                        int minX = crop.Width, minY = crop.Height, maxX = -1, maxY = -1, ink = 0, edgeInk = 0;
                        for (int py = 0; py < crop.Height; py++)
                            for (int px = 0; px < crop.Width; px++)
                            {
                                Color p = crop.GetPixel(px, py);
                                int d = Math.Abs(p.R - surface.R) + Math.Abs(p.G - surface.G) + Math.Abs(p.B - surface.B);
                                if (d < 36) continue;
                                ink++;
                                if (px < minX) minX = px;
                                if (py < minY) minY = py;
                                if (px > maxX) maxX = px;
                                if (py > maxY) maxY = py;
                                if (px <= 1 || py <= 1 || px >= crop.Width - 2 || py >= crop.Height - 2) edgeInk++;
                            }
                        int inkW = maxX >= 0 ? maxX - minX + 1 : 0;
                        int inkH = maxY >= 0 ? maxY - minY + 1 : 0;
                        int edges = 0;
                        if (minX <= 1) edges++;
                        if (minY <= 1) edges++;
                        if (maxX >= crop.Width - 2) edges++;
                        if (maxY >= crop.Height - 2) edges++;
                        // A correct 20px box in a 26px control leaves a ring. A blown-out
                        // glyph fills the control and touches most edges.
                        bool blown = (edges >= 3 && edgeInk > Math.Max(8, crop.Width))
                            || inkW > expectSide + Math.Max(3, (int)Math.Round(4 * scale))
                            || inkH > expectSide + Math.Max(3, (int)Math.Round(4 * scale))
                            || crop.Width > expectSide + Math.Max(6, (int)Math.Round(8 * scale))
                            || crop.Height > expectSide + Math.Max(6, (int)Math.Round(8 * scale));
                        string row = "CHECKBOX '" + (box.AccessibleName ?? "") + "' checked=" + box.Checked
                            + " crop=" + crop.Width + "x" + crop.Height + " expectSide=" + expectSide
                            + " ink=" + inkW + "x" + inkH + " at " + minX + "," + minY
                            + " edges=" + edges + " edgeInk=" + edgeInk + " scale=" + scale
                            + " file=" + Path.GetFileName(png);
                        if (blown)
                        {
                            row += " BLOWN OUT";
                            faults++;
                        }
                        lines.Add(row);
                        n++;
                    }
                }
                if (n == 0)
                {
                    lines.Add("CHECKBOX none found on " + f.GetType().Name);
                    faults++;
                }
            }
            return faults;
        }

        static Rectangle ControlScreenRect(Control c)
        {
            IntPtr prev = SetThreadDpiAwarenessContext(PMv2);
            try
            {
                RECT r;
                if (GetWindowRect(c.Handle, out r)) return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
            }
            finally { SetThreadDpiAwarenessContext(prev); }
            return Rectangle.Empty;
        }

        // ---------- layout checks (from 2.3.132) ----------
        static void CheckGlyphAlignment(Form f, List<string> lines, float scale)
        {
            int slop = Math.Max(2, (int)Math.Round(2 * scale));
            foreach (Control c in Walk(f))
            {
                CheckBox box = c as CheckBox;
                if (box == null || !box.Visible) continue;
                Label caption = null; int best = int.MaxValue;
                foreach (Control sib in box.Parent.Controls)
                {
                    Label lab = sib as Label;
                    if (lab == null || !lab.Visible || string.IsNullOrEmpty(lab.Text)) continue;
                    int d = Math.Abs(lab.Left - box.Right) + Math.Abs(lab.Top - box.Top);
                    if (d < best) { best = d; caption = lab; }
                }
                if (caption == null) continue;
                int firstH = TextRenderer.MeasureText(caption.Text, caption.Font, new Size(int.MaxValue, int.MaxValue),
                    TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Height;
                if (firstH < caption.Font.Height) firstH = caption.Font.Height;
                int boxMid = box.Top + box.Height / 2, lineMid = caption.Top + firstH / 2;
                int delta = Math.Abs(boxMid - lineMid);
                lines.Add("glyph '" + caption.Text + "' box=" + box.Bounds + " boxMid=" + boxMid + " lineMid=" + lineMid + " delta=" + delta);
                if (delta > slop) lines.Add("GLYPH NOT CENTERED");
            }
        }

        static void CheckLayout(Form f, List<string> lines, string tag)
        {
            lines.Add("== " + tag);
            Rectangle client = f.ClientRectangle;
            int problems = 0;
            foreach (Control c in Walk(f))
            {
                if (!c.Visible || c == f) continue;
                Rectangle abs = f.RectangleToClient(c.Parent.RectangleToScreen(c.Bounds));
                string line = c.GetType().Name + " '" + Short(c.Text) + "' " + abs;
                if (abs.Right > client.Width + 2 || abs.Bottom > client.Height + 2 || abs.X < -2 || abs.Y < -2)
                { line += "  OUTSIDE CLIENT"; problems++; }
                if (!string.IsNullOrEmpty(c.Text) && !(c is CheckBox) && !(c is Button) && !(c is TextBox) && c.Width > 0)
                {
                    Size wrapped = TextRenderer.MeasureText(c.Text, c.Font, new Size(c.Width, int.MaxValue),
                        TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl);
                    if (wrapped.Height > c.Height + 2) { line += "  TEXT CLIPPED"; problems++; }
                }
                lines.Add(line);
            }
            lines.Add("PROBLEMS=" + problems);
        }

        static IEnumerable<Control> Walk(Control root)
        {
            yield return root;
            foreach (Control child in root.Controls)
                foreach (Control x in Walk(child)) yield return x;
        }
    }
}
