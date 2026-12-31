// IPbind - Static IP Binder for accessing air-gapped industrial automation systems
// A genuine compiled .NET WinForms application (no script wrapper).
// Binds multiple static IPv4 addresses to a chosen LAN interface for reaching
// air-gapped equipment web GUIs across different IP ranges, with one-click DHCP revert.
// By default no gateway or DNS is set; optional Gateway support adds a gateway (with a
// high route metric) and DNS servers for one chosen address. Keep DHCP (Windows 10 1703+)
// adds the static addresses alongside the DHCP address instead of replacing it. Local network configuration is the app's purpose; update checks are the
// only intentional outbound internet traffic.
//
// DPI handling: the layout is scaled explicitly in code from the real device DPI read
// at startup, so it renders correctly at any Windows scaling (100/125/150/175%) without
// relying on WinForms auto-scaling. Version metadata is generated per-build in Version.cs.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Globalization;
using System.IO;
using Microsoft.Win32;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyDescription("Easily accesses air-gapped equipment across multiple IP ranges by binding static IPv4 addresses to a LAN interface, with one-click DHCP revert.")]
[assembly: AssemblyCompany("Andy Rostad")]
[assembly: AssemblyCopyright("Copyright © 2026 Andy Rostad. MIT License.")]
// AssemblyTitle / AssemblyProduct / AssemblyVersion / AssemblyFileVersion /
// AssemblyInformationalVersion and BuildInfo (Version, Channel, DisplayVersion,
// AppName, ReleaseTag) are generated fresh on every compile into Version.cs by
// Build-Exe.ps1. -Channel beta builds the separate "IPbind Beta" app.
// DisplayVersion is Version plus a trailing "b" in Beta, and every on-screen
// version in Beta must use it (title bar, About, main-window update text,
// console, prompts, installer wizard, and Apps & Features). Since 2.3.152 the
// Beta ProductVersion string, release title and the v<ver>b tag carry the b;
// since 2.3.153 beta/version.txt ("2.3.153b") and the only Beta installer
// (IPbind-Installer-v<ver>b-beta.exe) do too. File versions stay four numeric
// integers. Updater comparisons strip a trailing b (VersionText /
// UpdateChecker.IsNewerVersion). Prod is unchanged (numeric everywhere).

namespace IPbind
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            Run(args, delegate
            {
                WindowTheme.ApplyPreferredAppMode();
                Application.Run(new MainForm());
            });
        }

        // The whole startup sequence. runMainWindow stands in for the main window
        // so RefreshCrashTest can run the real sequence without opening one.
        internal static void Run(string[] args, Action runMainWindow)
        {
            DebugLog.Start();
            try
            {
                // 2.3.154: before ANY window exists. The first-launch uninstaller
                // refresh below shows a "Finishing the IPbind update..." window,
                // and a failed refresh used to fall through to
                // SetCompatibleTextRenderingDefault after that window, which
                // throws and killed the app at launch.
                InitWinForms();
                if (UpdateChecker.TryRunApplyUpdate(args)) return;
                UpdateChecker.BeginHelperCleanup(args);
                InstalledVersionSync.Run();
                // Older in-app updates only replaced IPbind.exe, so a 2.3.128
                // (or 2.3.141) install can already be running this build while
                // still using the original unins000.exe. Refresh that before
                // the main window appears. Returns true when a helper was
                // started and this process should exit.
                if (UpdateChecker.TryStartUninstallerRefresh()) return;

                runMainWindow();
            }
            finally
            {
                DebugLog.Stop();
            }
        }

        // Both calls must come before the first window is created. If a window
        // somehow exists already, start anyway (default text rendering) and log a
        // WARN instead of dying.
        static void InitWinForms()
        {
            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
            }
            catch (Exception ex)
            {
                DebugLog.Warn("WinForms setup after a window was created; continuing: " + ex.Message);
            }
        }
    }

    static class DebugLog
    {
        public static readonly bool Enabled = BuildInfo.IsBeta;

        const int KeepDays = 14;
        const long MaxTotalBytes = 10L * 1024L * 1024L;
        const int FlushEveryMs = 5000;
        const int FlushAtCount = 500;
        const int UiStallMs = 250;
        const int PaintWarnPerMinute = 300;
        const int FirstChanceMaxPerWindow = 20;
        const int FirstChanceWindowMs = 10000;

        static readonly ConcurrentQueue<string> queue = new ConcurrentQueue<string>();
        static readonly AutoResetEvent pulse = new AutoResetEvent(false);
        static readonly object startGate = new object();
        static readonly object diskGate = new object();
        static Thread writer;
        static volatile bool started;
        static volatile bool stopping;
        static string logDir;
        static string logDirOverride;
        static int queuedCount;
        static int diskWrites;
        static readonly System.Collections.Generic.List<int> diskWriteSizes = new System.Collections.Generic.List<int>();
        static System.Threading.Timer rotateTimer;
        static SynchronizationContext uiContext;
        static int lastUiTick;
        static int lastStallLogTick;
        static Thread watchdog;
        static System.Threading.Timer metricsTimer;
        static System.Threading.Timer paintTimer;
        static readonly List<PaintHook> paintHooks = new List<PaintHook>();
        static readonly object hookGate = new object();
        static readonly Queue<long> workingSets = new Queue<long>();
        static readonly Queue<int> gdiCounts = new Queue<int>();
        static readonly Queue<int> userCounts = new Queue<int>();
        static int firstChanceCount;
        static int firstChanceWindowStart;
        static bool firstChanceSuppressed;
        static readonly Dictionary<string, string> linkState = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        [DllImport("user32.dll")]
        static extern int GetGuiResources(IntPtr hProcess, int flags);
        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool GetTokenInformation(IntPtr token, int cls, IntPtr buf, int len, out int ret);
        [DllImport("shcore.dll")]
        static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);
        [StructLayout(LayoutKind.Sequential)]
        struct POINT { public int X, Y; }
        [DllImport("user32.dll")]
        static extern IntPtr MonitorFromPoint(POINT pt, int flags);

        public static void Start()
        {
            if (!Enabled) return;
            lock (startGate)
            {
                if (started) return;
                started = true;
            }
            try
            {
                if (!string.IsNullOrEmpty(logDirOverride))
                    logDir = logDirOverride;
                else
                    logDir = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        BuildInfo.AppName, "logs");
                Directory.CreateDirectory(logDir);
                Rotate(CurrentLogPath());
                rotateTimer = new System.Threading.Timer(delegate
                {
                    try
                    {
                        if (!string.IsNullOrEmpty(logDir)) Rotate(CurrentLogPath());
                    }
                    catch { }
                }, null, 60 * 60 * 1000, 60 * 60 * 1000);
            }
            catch (Exception ex)
            {
                started = false;
                try { System.Diagnostics.Debug.WriteLine("DebugLog start failed: " + ex.Message); } catch { }
                return;
            }

            writer = new Thread(WriterLoop);
            writer.IsBackground = true;
            writer.Name = "IPbind-DebugLog";
            writer.Start();

            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += OnThreadException;
            AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
            AppDomain.CurrentDomain.FirstChanceException += OnFirstChance;

            try
            {
                NetworkChange.NetworkAddressChanged += OnNetworkAddressChanged;
                NetworkChange.NetworkAvailabilityChanged += OnNetworkAvailabilityChanged;
            }
            catch { }
            try
            {
                SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
                SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
                SystemEvents.PowerModeChanged += OnPowerModeChanged;
            }
            catch { }

            lastUiTick = Environment.TickCount;
            watchdog = new Thread(WatchdogLoop);
            watchdog.IsBackground = true;
            watchdog.Name = "IPbind-UiWatchdog";
            watchdog.Start();

            metricsTimer = new System.Threading.Timer(delegate { SampleMetrics(); }, null, 30 * 1000, 5 * 60 * 1000);
            paintTimer = new System.Threading.Timer(delegate { ReportPaints(); }, null, 60 * 1000, 60 * 1000);

            Write("INFO", "Debug log started (local only, never sent). fileDir=" + logDir);
            LogStartup();
            LogElevation();
            Flush();
        }

        public static void Stop()
        {
            if (!Enabled || !started) return;
            stopping = true;
            try
            {
                Application.ThreadException -= OnThreadException;
                AppDomain.CurrentDomain.UnhandledException -= OnUnhandledException;
                AppDomain.CurrentDomain.FirstChanceException -= OnFirstChance;
                NetworkChange.NetworkAddressChanged -= OnNetworkAddressChanged;
                NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged;
                SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
                SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
                SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            }
            catch { }
            try { if (metricsTimer != null) metricsTimer.Dispose(); } catch { }
            try { if (paintTimer != null) paintTimer.Dispose(); } catch { }
            try { if (rotateTimer != null) rotateTimer.Dispose(); } catch { }
            pulse.Set();
            try { if (writer != null) writer.Join(2000); } catch { }
            FlushToDisk();
        }

        // Test hook: redirect logs away from the real Beta logs folder.
        public static void SetLogDirectoryForTest(string dir)
        {
            logDirOverride = dir;
        }

        public static int DiskWriteCount
        {
            get { return diskWrites; }
        }

        public static void ResetDiskWriteCount()
        {
            Interlocked.Exchange(ref diskWrites, 0);
            lock (diskWriteSizes) { diskWriteSizes.Clear(); }
        }

        public static int[] DiskWriteSizes
        {
            get { lock (diskWriteSizes) { return diskWriteSizes.ToArray(); } }
        }

        public static int QueuedCount
        {
            get { return queuedCount; }
        }

        public static void Write(string level, string message)
        {
            if (!Enabled || !started) return;
            if (message == null) message = "";
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)
                + " " + level + " " + message;
            queue.Enqueue(line);
            int n = Interlocked.Increment(ref queuedCount);
            // Do not pulse the writer for every line (SSD wear). ERROR flushes
            // immediately; other levels wait for the 5 s loop or a 500-line batch.
            if (level != null && string.Equals(level, "ERROR", StringComparison.OrdinalIgnoreCase))
                FlushToDisk();
            else if (n == FlushAtCount)
                pulse.Set();
        }

        public static void Debug(string message) { Write("DEBUG", message); }
        public static void Info(string message) { Write("INFO", message); }
        public static void Warn(string message) { Write("WARN", message); }
        public static void Error(string message) { Write("ERROR", message); }

        public static void Exception(string where, System.Exception ex)
        {
            if (!Enabled || !started) return;
            if (ex == null) { Write("ERROR", where + ": (null exception)"); return; }
            Write("ERROR", where + ": " + ex.GetType().FullName + ": " + ex.Message + "\r\n" + ex.ToString());
        }

        public static void Flush()
        {
            if (!Enabled || !started) return;
            FlushToDisk();
        }

        public static IDisposable Time(string name)
        {
            return new ActionTimer(name);
        }

        public static void WatchForm(Form form)
        {
            if (!Enabled || !started || form == null) return;
            form.Load += delegate
            {
                uiContext = SynchronizationContext.Current;
                LogForm("open", form);
                HookPaints(form);
                try { form.BeginInvoke(new MethodInvoker(delegate { Heartbeat(); })); } catch { }
            };
            form.FormClosed += delegate { LogForm("close", form); };
            form.Shown += delegate { LogForm("shown", form); };
        }

        public static void Heartbeat()
        {
            lastUiTick = Environment.TickCount;
            if (uiContext == null) uiContext = SynchronizationContext.Current;
        }

        public static void LogSettingsFile(string path, string action)
        {
            if (!Enabled || !started) return;
            try
            {
                if (!SettingsStore.Exists(path))
                {
                    Write("INFO", "settings " + action + " missing " + path);
                    return;
                }
                string body = SettingsStore.ReadAllText(path);
                if (body.Length > 8000) body = body.Substring(0, 8000) + "\r\n...[truncated]";
                Write("INFO", "settings " + action + " " + path + " (" + body.Length + " chars)\r\n" + body);
            }
            catch (Exception ex)
            {
                Write("WARN", "settings " + action + " " + path + " failed: " + ex.Message);
            }
        }

        public static void LogProc(string file, string args, int exit, string output, string stderr, long ms)
        {
            if (!Enabled || !started) return;
            string err = string.IsNullOrEmpty(stderr) ? "" : " stderr=" + OneLine(stderr);
            string outp = string.IsNullOrEmpty(output) ? "" : " stdout=" + OneLine(output);
            Write("DEBUG", "proc " + file + " " + args + " exit=" + exit + " " + ms + "ms" + err + outp);
        }

        public static void LogHttp(string url, int status, string detail)
        {
            if (!Enabled || !started) return;
            Write("INFO", "http GET " + url + " status=" + status + (string.IsNullOrEmpty(detail) ? "" : " " + detail));
        }

        static string OneLine(string s)
        {
            if (s == null) return "";
            s = s.Replace("\r", " ").Replace("\n", " ").Trim();
            if (s.Length > 2000) s = s.Substring(0, 2000) + "...";
            return s;
        }

        static int MonitorDpi(Screen screen)
        {
            try
            {
                POINT pt = new POINT();
                pt.X = screen.Bounds.X + 1;
                pt.Y = screen.Bounds.Y + 1;
                IntPtr mon = MonitorFromPoint(pt, 2);
                uint x, y;
                if (mon != IntPtr.Zero && GetDpiForMonitor(mon, 0, out x, out y) == 0 && x > 0)
                    return (int)x;
            }
            catch { }
            return DpiWindow.SystemDpi();
        }

        static void LogStartup()
        {
            try
            {
                OperatingSystem os = Environment.OSVersion;
                string osBuild = "";
                try
                {
                    object v = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber", "");
                    object ubr = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "UBR", null);
                    osBuild = (v ?? "").ToString();
                    if (ubr != null) osBuild += "." + ubr.ToString();
                }
                catch { }
                Write("INFO", "startup version=" + BuildInfo.DisplayVersion
                    + " channel=" + BuildInfo.Channel
                    + " os=" + os.VersionString
                    + " build=" + osBuild
                    + " bitness=" + (Environment.Is64BitProcess ? "64" : "32")
                    + " clr=" + Environment.Version);
                foreach (Screen screen in Screen.AllScreens)
                {
                    int dpi = MonitorDpi(screen);
                    Write("INFO", "monitor " + (screen.Primary ? "primary" : "secondary")
                        + " bounds=" + screen.Bounds
                        + " work=" + screen.WorkingArea
                        + " dpi=" + dpi
                        + " scale=" + (dpi / 96f).ToString("0.##", CultureInfo.InvariantCulture));
                }
            }
            catch (Exception ex)
            {
                Write("WARN", "startup probe failed: " + ex.Message);
            }
        }

        static void LogElevation()
        {
            try
            {
                WindowsIdentity id = WindowsIdentity.GetCurrent();
                WindowsPrincipal principal = new WindowsPrincipal(id);
                bool admin = principal.IsInRole(WindowsBuiltInRole.Administrator);
                int elevType = 0;
                try
                {
                    int ret;
                    IntPtr buf = Marshal.AllocHGlobal(4);
                    try
                    {
                        if (GetTokenInformation(id.Token, 18, buf, 4, out ret) && ret >= 4)
                            elevType = Marshal.ReadInt32(buf);
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                }
                catch { }
                string typeName = elevType == 1 ? "Default" : elevType == 2 ? "Full" : elevType == 3 ? "Limited" : ("unknown-" + elevType);
                Write("INFO", "elevation isAdmin=" + admin + " tokenType=" + typeName + " user=" + id.Name);
            }
            catch (Exception ex)
            {
                Write("WARN", "elevation probe failed: " + ex.Message);
            }
        }

        static void LogForm(string action, Form form)
        {
            try
            {
                string title = form.Text ?? form.GetType().Name;
                Rectangle b = form.Bounds;
                Screen screen = null;
                try { screen = Screen.FromControl(form); } catch { }
                int dpi = DpiWindow.SystemDpi();
                try { if (form.IsHandleCreated) { int w = DpiWindow.WindowDpi(form.Handle); if (w > 0) dpi = w; } } catch { }
                Write("INFO", "form " + action + " type=" + form.GetType().Name
                    + " title='" + title + "'"
                    + " bounds=" + b
                    + " monitor=" + (screen == null ? "?" : screen.DeviceName + " " + screen.Bounds)
                    + " dpi=" + dpi
                    + " scale=" + (dpi / 96f).ToString("0.##", CultureInfo.InvariantCulture));
            }
            catch (Exception ex)
            {
                Write("WARN", "form " + action + " log failed: " + ex.Message);
            }
        }

        static string CurrentLogPath()
        {
            string name = "ipbind-beta-" + DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".log";
            return Path.Combine(logDir, name);
        }

        static void WriterLoop()
        {
            while (true)
            {
                pulse.WaitOne(FlushEveryMs);
                FlushToDisk();
                while (queuedCount >= FlushAtCount)
                    FlushToDisk();
                if (stopping && queue.IsEmpty) break;
            }
        }

        static void FlushToDisk()
        {
            if (string.IsNullOrEmpty(logDir)) return;
            lock (diskGate)
            {
                string path = CurrentLogPath();
                StringBuilder batch = new StringBuilder();
                string line;
                int taken = 0;
                while (queue.TryDequeue(out line))
                {
                    batch.Append(line).Append("\r\n");
                    taken++;
                }
                if (taken > 0) Interlocked.Add(ref queuedCount, -taken);
                if (batch.Length == 0) return;
                try
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(batch.ToString());
                    using (FileStream fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read))
                    {
                        fs.Write(bytes, 0, bytes.Length);
                        fs.Flush();
                    }
                    Interlocked.Increment(ref diskWrites);
                    lock (diskWriteSizes) { diskWriteSizes.Add(taken); }
                }
                catch { }
            }
        }

        static void Rotate(string currentPath)
        {
            try
            {
                DateTime cutoff = DateTime.Now.Date.AddDays(-KeepDays);
                List<FileInfo> files = new List<FileInfo>();
                foreach (string f in Directory.GetFiles(logDir, "ipbind-beta-*.log"))
                    files.Add(new FileInfo(f));
                files.Sort(delegate(FileInfo a, FileInfo b) { return a.LastWriteTime.CompareTo(b.LastWriteTime); });
                long total = 0;
                foreach (FileInfo fi in files) total += fi.Length;
                foreach (FileInfo fi in files)
                {
                    bool old = fi.LastWriteTime < cutoff;
                    bool over = total > MaxTotalBytes && !string.Equals(fi.FullName, currentPath, StringComparison.OrdinalIgnoreCase);
                    if (!old && !over) continue;
                    try
                    {
                        total -= fi.Length;
                        fi.Delete();
                    }
                    catch { }
                }
            }
            catch { }
        }

        static void WatchdogLoop()
        {
            while (!stopping)
            {
                Thread.Sleep(50);
                HeartbeatKick();
                if (uiContext == null) continue;
                int idle = Environment.TickCount - lastUiTick;
                if (idle > UiStallMs && lastUiTick != 0)
                {
                    int now = Environment.TickCount;
                    if (now - lastStallLogTick > 2000)
                    {
                        lastStallLogTick = now;
                        Write("WARN", "UI thread stall " + idle + "ms (threshold " + UiStallMs + "ms)");
                    }
                }
            }
        }

        static void HeartbeatKick()
        {
            SynchronizationContext ctx = uiContext;
            if (ctx == null) return;
            try { ctx.Post(delegate { Heartbeat(); }, null); } catch { }
        }

        static void SampleMetrics()
        {
            if (stopping) return;
            try
            {
                Process proc = Process.GetCurrentProcess();
                proc.Refresh();
                long ws = proc.WorkingSet64;
                int gdi = 0, user = 0;
                try { gdi = GetGuiResources(proc.Handle, 0); } catch { }
                try { user = GetGuiResources(proc.Handle, 1); } catch { }
                Write("DEBUG", "metrics workingSet=" + ws + " gdi=" + gdi + " user=" + user
                    + " handles=" + proc.HandleCount + " threads=" + proc.Threads.Count);
                lock (hookGate)
                {
                    workingSets.Enqueue(ws);
                    gdiCounts.Enqueue(gdi);
                    userCounts.Enqueue(user);
                    while (workingSets.Count > 3) { workingSets.Dequeue(); gdiCounts.Dequeue(); userCounts.Dequeue(); }
                    if (workingSets.Count == 3 && IsRising(workingSets) && IsRisingInt(gdiCounts) && IsRisingInt(userCounts))
                        Write("WARN", "possible leak: working set, GDI, and USER handles all kept growing over the last 15 minutes (ws=" + ws + " gdi=" + gdi + " user=" + user + ")");
                }
            }
            catch (Exception ex)
            {
                Write("DEBUG", "metrics failed: " + ex.Message);
            }
        }

        static bool IsRising(Queue<long> q)
        {
            long prev = -1;
            foreach (long v in q)
            {
                if (prev >= 0 && v <= prev) return false;
                prev = v;
            }
            return true;
        }

        static bool IsRisingInt(Queue<int> q)
        {
            int prev = -1;
            foreach (int v in q)
            {
                if (prev >= 0 && v <= prev) return false;
                prev = v;
            }
            return true;
        }

        static void ReportPaints()
        {
            if (stopping) return;
            List<PaintHook> hooks;
            lock (hookGate) hooks = new List<PaintHook>(paintHooks);
            StringBuilder sb = new StringBuilder();
            foreach (PaintHook hook in hooks)
            {
                int n = Interlocked.Exchange(ref hook.Counter.Value, 0);
                if (n <= 0) continue;
                sb.Append(hook.Name).Append("=").Append(n).Append(" ");
                if (n >= PaintWarnPerMinute)
                    Write("WARN", "paint loop? " + hook.Name + " painted " + n + " times in the last minute (threshold " + PaintWarnPerMinute + ")");
            }
            if (sb.Length > 0) Write("DEBUG", "paints/min " + sb.ToString().Trim());
        }

        public static void HookPaints(Control root)
        {
            if (!Enabled || !started || root == null) return;
            HookOne(root);
            foreach (Control child in root.Controls) HookPaints(child);
        }

        static void HookOne(Control c)
        {
            try
            {
                if (c.IsHandleCreated) AttachHook(c);
                c.HandleCreated += delegate { AttachHook(c); };
            }
            catch { }
        }

        static void AttachHook(Control c)
        {
            try
            {
                if (!c.IsHandleCreated) return;
                PaintHook hook = new PaintHook();
                hook.Name = c.GetType().Name + (string.IsNullOrEmpty(c.Name) ? (string.IsNullOrEmpty(c.Text) ? "" : (":" + TrimName(c.Text))) : (":" + c.Name));
                hook.AssignHandle(c.Handle);
                lock (hookGate) paintHooks.Add(hook);
            }
            catch { }
        }

        static string TrimName(string s)
        {
            s = (s ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            if (s.Length > 40) s = s.Substring(0, 40);
            return s;
        }

        sealed class PaintCount
        {
            public int Value;
        }

        sealed class PaintHook : NativeWindow
        {
            public string Name = "";
            public readonly PaintCount Counter = new PaintCount();
            public int Count { get { return Counter.Value; } set { Counter.Value = value; } }
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x000F) Interlocked.Increment(ref Counter.Value);
                base.WndProc(ref m);
            }
        }

        sealed class ActionTimer : IDisposable
        {
            readonly string name;
            readonly Stopwatch watch;
            public ActionTimer(string name)
            {
                this.name = name;
                watch = Stopwatch.StartNew();
            }
            public void Dispose()
            {
                watch.Stop();
                Write("DEBUG", "ui action '" + name + "' " + watch.ElapsedMilliseconds + "ms");
                Heartbeat();
            }
        }

        static void OnThreadException(object sender, ThreadExceptionEventArgs e)
        {
            Exception("Application.ThreadException", e.Exception);
        }

        static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            System.Exception ex = e.ExceptionObject as System.Exception;
            if (ex == null) ex = new System.Exception(Convert.ToString(e.ExceptionObject));
            Exception("AppDomain.UnhandledException (term=" + e.IsTerminating + ")", ex);
        }

        static void OnFirstChance(object sender, System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs e)
        {
            if (!Enabled || !started || e == null || e.Exception == null) return;
            int now = Environment.TickCount;
            if (now - firstChanceWindowStart > FirstChanceWindowMs)
            {
                firstChanceWindowStart = now;
                firstChanceCount = 0;
                firstChanceSuppressed = false;
            }
            firstChanceCount++;
            if (firstChanceCount > FirstChanceMaxPerWindow)
            {
                if (!firstChanceSuppressed)
                {
                    firstChanceSuppressed = true;
                    Write("DEBUG", "first-chance exceptions rate-limited (" + FirstChanceMaxPerWindow + " / " + (FirstChanceWindowMs / 1000) + "s)");
                }
                return;
            }
            System.Exception ex = e.Exception;
            string loc = "?";
            if (ex.TargetSite != null)
                loc = (ex.TargetSite.DeclaringType != null ? ex.TargetSite.DeclaringType.FullName + "." : "") + ex.TargetSite.Name;
            Write("DEBUG", "first-chance " + ex.GetType().FullName + " at " + loc + ": " + ex.Message);
        }

        static void OnNetworkAddressChanged(object sender, EventArgs e)
        {
            Write("INFO", "NetworkChange.NetworkAddressChanged");
            LogLinkStates();
        }

        static void OnNetworkAvailabilityChanged(object sender, NetworkAvailabilityEventArgs e)
        {
            Write("INFO", "NetworkChange.NetworkAvailabilityChanged available=" + e.IsAvailable);
        }

        static void LogLinkStates()
        {
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    string st = ni.OperationalStatus.ToString();
                    string prev;
                    lock (linkState)
                    {
                        if (!linkState.TryGetValue(ni.Id, out prev)) prev = null;
                        linkState[ni.Id] = st;
                    }
                    if (prev != st)
                        Write("INFO", "link " + (st == "Up" ? "up" : (st == "Down" ? "down" : st))
                            + " name='" + ni.Name + "' id=" + ni.Id + " type=" + ni.NetworkInterfaceType
                            + (prev == null ? " (first seen)" : (" was " + prev)));
                }
            }
            catch (Exception ex)
            {
                Write("DEBUG", "link probe failed: " + ex.Message);
            }
        }

        static void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            Write("INFO", "SystemEvents.DisplaySettingsChanged");
            LogStartup();
        }

        static void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category == UserPreferenceCategory.VisualStyle
                || e.Category == UserPreferenceCategory.Color
                || e.Category == UserPreferenceCategory.General)
            {
                bool highContrast = false;
                try { highContrast = SystemInformation.HighContrast; } catch { }
                Write("INFO", "SystemEvents.UserPreferenceChanged category=" + e.Category + " highContrast=" + highContrast);
            }
        }

        static void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            Write("INFO", "SystemEvents.PowerModeChanged " + e.Mode);
        }
    }

    // Beta "b" suffix. File versions and compares stay numeric; strip a
    // trailing "b" before parsing (beta/version.txt, display strings).
    internal static class VersionText
    {
        public static string Numeric(string version)
        {
            if (string.IsNullOrEmpty(version)) return version;
            char last = version[version.Length - 1];
            if (last == 'b' || last == 'B')
            {
                string trimmed = version.Substring(0, version.Length - 1);
                System.Version parsed;
                if (System.Version.TryParse(trimmed, out parsed))
                    return trimmed;
            }
            return version;
        }

        public static string ForDisplay(string version)
        {
            if (string.IsNullOrEmpty(version)) return version;
            string numeric = Numeric(version);
            if (BuildInfo.IsBeta) return numeric + "b";
            return numeric;
        }

        public static bool TryParse(string version, out System.Version result)
        {
            return System.Version.TryParse(Numeric(version), out result);
        }
    }

    // The in-app updater swaps only the exe, so the installer's Apps & Features entry
    // (which winget reads) would keep the old version. On launch, an installed copy
    // raises DisplayVersion to the running display version (Beta includes the trailing
    // "b"). Portable copies, other users' installs and any error are skipped silently.
    // Never lowers the numeric version. A numeric 2.3.139 entry is rewritten as
    // 2.3.139b on Beta so Settings > Installed apps matches the title bar.
    static class InstalledVersionSync
    {
        const string UninstallKeyFormat =
            @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{0}_is1";
        const string ProdAppId = "{A42A329A-EDE5-4D63-B2C7-92947FE79E14}";
        const string BetaAppId = "{3E0BECC0-9CDB-47D6-BFFB-5A6B0DEEFC27}";
        // 2.3.163 (R3): test-only. When set, TryReadUninstallString reads
        // HKCU\<override>\{AppId}_is1 instead of the real Uninstall key.
        internal static string UninstallKeyRootOverride { get; set; }

        public static void Run()
        {
            try
            {
                string dir = Path.GetDirectoryName(Path.GetFullPath(Application.ExecutablePath));
                if (string.IsNullOrEmpty(dir) || !File.Exists(Path.Combine(dir, "unins000.exe")))
                    return;
                string keyPath = string.Format(
                    UninstallKeyFormat, BuildInfo.IsBeta ? BetaAppId : ProdAppId);
                using (Microsoft.Win32.RegistryKey key =
                    Microsoft.Win32.Registry.CurrentUser.OpenSubKey(keyPath, true))
                {
                    if (key == null) return;
                    string location = key.GetValue("InstallLocation") as string;
                    if (string.IsNullOrEmpty(location)
                        || !string.Equals(
                            Path.GetFullPath(location).TrimEnd('\\'), dir.TrimEnd('\\'),
                            StringComparison.OrdinalIgnoreCase))
                        return;
                    string current = key.GetValue("DisplayVersion") as string;
                    string writeValue;
                    if (!ShouldWrite(current, BuildInfo.Version, BuildInfo.DisplayVersion, out writeValue))
                        return;
                    key.SetValue("DisplayVersion", writeValue,
                        Microsoft.Win32.RegistryValueKind.String);
                }
            }
            catch { }
        }

        // currentDisplay is the Apps & Features value (may be numeric or end in b).
        // runningNumeric is BuildInfo.Version; runningDisplay is BuildInfo.DisplayVersion.
        public static bool TryReadUninstallString(string installDirectory, out string uninstallString)
        {
            uninstallString = "";
            if (string.IsNullOrEmpty(installDirectory)) return false;
            string dir;
            try { dir = Path.GetFullPath(installDirectory).TrimEnd('\\'); }
            catch { return false; }
            string keyPath = string.Format(
                UninstallKeyFormat, BuildInfo.IsBeta ? BetaAppId : ProdAppId);
            if (!string.IsNullOrEmpty(UninstallKeyRootOverride))
                keyPath = UninstallKeyRootOverride + "\\" + (BuildInfo.IsBeta ? BetaAppId : ProdAppId) + "_is1";
            try
            {
                using (Microsoft.Win32.RegistryKey key =
                    Microsoft.Win32.Registry.CurrentUser.OpenSubKey(keyPath, false))
                {
                    if (key == null) return false;
                    string location = key.GetValue("InstallLocation") as string;
                    if (string.IsNullOrEmpty(location)
                        || !string.Equals(
                            Path.GetFullPath(location).TrimEnd('\\'), dir,
                            StringComparison.OrdinalIgnoreCase))
                        return false;
                    uninstallString = key.GetValue("UninstallString") as string ?? "";
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool ShouldWrite(string currentDisplay, string runningNumeric, string runningDisplay, out string writeValue)
        {
            writeValue = runningDisplay;
            if (string.Equals(currentDisplay, runningDisplay, StringComparison.Ordinal))
                return false;
            System.Version running, listed;
            if (!VersionText.TryParse(runningNumeric, out running))
                return false;
            if (!string.IsNullOrEmpty(currentDisplay)
                && VersionText.TryParse(currentDisplay, out listed)
                && listed > running)
                return false;
            return true;
        }
    }

    static class PrivateFile
    {
        static FileSecurity CurrentUserSecurity(FileSystemRights rights)
        {
            SecurityIdentifier user = WindowsIdentity.GetCurrent().User;
            if (user == null)
                throw new InvalidOperationException("Could not identify the current Windows user.");

            FileSecurity security = new FileSecurity();
            security.SetAccessRuleProtection(true, false);
            security.AddAccessRule(new FileSystemAccessRule(
                user, rights, InheritanceFlags.None, PropagationFlags.None,
                AccessControlType.Allow));
            return security;
        }

        public static FileStream Create(string path, FileSystemRights rights)
        {
            return new FileStream(
                path, FileMode.CreateNew, rights, FileShare.None, 4096,
                FileOptions.None, CurrentUserSecurity(rights));
        }

        public static void WriteAllText(string path, string contents)
        {
            try { File.Delete(path); } catch { }
            FileSystemRights rights =
                FileSystemRights.Read | FileSystemRights.Write | FileSystemRights.Modify;
            using (FileStream stream = Create(path, rights))
            using (StreamWriter writer = new StreamWriter(stream, new UTF8Encoding(false)))
                writer.Write(contents);
        }

        public static void CopyExecutable(string source, string destination)
        {
            FileSystemRights rights = FileSystemRights.Read | FileSystemRights.Write |
                FileSystemRights.Modify | FileSystemRights.ExecuteFile;
            using (FileStream input = new FileStream(
                source, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (FileStream output = Create(destination, rights))
                input.CopyTo(output);
        }
    }

    class Adapter
    {
        public string Name;         // Windows connection name (real ID); never tidied
        public string Description;  // hardware description as Windows reports it
        public string Status;
        public string Mac;          // 12 hex digits, upper case; null when Windows reports none
    }

    // The remembered adapter (adapter.txt): line 1 is the Windows connection
    // name, line 2 is "mac=<12 hex>", line 3 is "desc=<Windows description>".
    // Old files may hold only the name, or name + mac. A USB Ethernet adapter
    // moved to another port can come back under a new name ("Ethernet 4"), so
    // the MAC is the backup way to find it. The description is only for the
    // missing-adapter message; it is never used to match. Pure and testable;
    // MainForm does the selecting, saving and logging.
    internal static class AdapterMemory
    {
        public static string NormalizeMac(string mac)
        {
            if (string.IsNullOrEmpty(mac)) return null;
            StringBuilder sb = new StringBuilder();
            foreach (char c in mac)
                if (Uri.IsHexDigit(c)) sb.Append(char.ToUpperInvariant(c));
            string m = sb.ToString();
            if (m.Length != 12 || m == "000000000000") return null;
            return m;
        }

        // AA-BB-CC-DD-EE-FF, or null when the MAC is not a usable identity.
        public static string DisplayMac(string mac)
        {
            string m = NormalizeMac(mac);
            if (m == null) return null;
            return m.Substring(0, 2) + "-" + m.Substring(2, 2) + "-" + m.Substring(4, 2)
                + "-" + m.Substring(6, 2) + "-" + m.Substring(8, 2) + "-" + m.Substring(10, 2);
        }

        // Single-line form of NetworkInterface.Description for adapter.txt.
        // Control characters and line breaks become spaces; empty after tidy is
        // stored as no desc line. This is not AdapterDisplay.CleanDescription
        // (that strips (R)/(TM) for the dropdown only).
        public static string SanitizeDesc(string desc)
        {
            if (string.IsNullOrEmpty(desc)) return null;
            StringBuilder sb = new StringBuilder();
            foreach (char c in desc)
            {
                if (c == '\r' || c == '\n' || c == '\t') sb.Append(' ');
                else if (c >= 32) sb.Append(c);
            }
            string s = Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
            return s.Length == 0 ? null : s;
        }

        public static string Format(string name, string mac, string desc)
        {
            string m = NormalizeMac(mac);
            string d = SanitizeDesc(desc);
            string text = name;
            if (m != null) text += Environment.NewLine + "mac=" + m;
            if (d != null) text += Environment.NewLine + "desc=" + d;
            return text;
        }

        public static void Parse(string text, out string name, out string mac, out string desc)
        {
            name = null; mac = null; desc = null;
            if (string.IsNullOrEmpty(text)) return;
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                if (name == null) { name = line; continue; }
                if (line.StartsWith("mac=", StringComparison.OrdinalIgnoreCase))
                    mac = NormalizeMac(line.Substring(4));
                else if (line.StartsWith("desc=", StringComparison.OrdinalIgnoreCase))
                    desc = SanitizeDesc(line.Substring(5));
            }
        }

        // Popup and console WARN use the same wording. Typographic apostrophe
        // in "isn't" matches the other IPbind dialogs. A missing description
        // drops that part; a missing MAC drops the parenthetical altogether.
        public static string MissingMessage(string name, string desc, string mac)
        {
            return "The remembered adapter " + Who(name, desc, mac) + " isn\u2019t connected. Plug it in and click Refresh, or pick a different interface.";
        }

        // "'<name>' (<desc>, MAC AA-..)", "'<name>' (MAC AA-..)", or just "'<name>'".
        static string Who(string name, string desc, string mac)
        {
            return "'" + name + "'" + Paren(desc, mac, false);
        }

        // " (<desc>, MAC AA-..)" / " (MAC AA-..)" / "". With alwaysMac, a missing
        // MAC still prints "MAC unknown" so a conflict line always names both.
        static string Paren(string desc, string mac, bool alwaysMac)
        {
            string d = SanitizeDesc(desc);
            string m = DisplayMac(mac);
            if (m == null)
            {
                if (!alwaysMac) return "";
                m = "unknown";
            }
            return d != null ? " (" + d + ", MAC " + m + ")" : " (MAC " + m + ")";
        }

        // 2.3.152 (gilfoyle audit L5): each reason gets its own wording. The popup
        // and the console WARN always share the text for the same case.
        // Two or more listed adapters carry the remembered MAC and none has the
        // remembered name, so IPbind can't tell which one it was.
        public static string DuplicateMacMessage(string name, string desc, string mac)
        {
            return "IPbind didn\u2019t pick the remembered adapter " + Who(name, desc, mac)
                + " because more than one adapter in the list has that MAC address. Pick the right interface from the list.";
        }

        // The remembered adapter is on this PC but the wired-only / non-virtual
        // filter keeps it out of the list.
        public static string HiddenMessage(string name, string desc, string mac)
        {
            return "The remembered adapter " + Who(name, desc, mac)
                + " is hidden because the list shows only wired, non-virtual adapters. Tick 'Show all adapters' to list it, or pick a different interface.";
        }

        // M2: the remembered name now belongs to an adapter with a different MAC
        // and no single adapter has the remembered MAC. Names both MACs.
        public static string ConflictMessage(string name, string savedDesc, string savedMac, string nowDesc, string nowMac)
        {
            return "The name '" + name + "' now belongs to a different adapter" + Paren(nowDesc, nowMac, true)
                + " than the one IPbind remembers" + Paren(savedDesc, savedMac, true)
                + ", so nothing was selected. Plug in the remembered adapter and click Refresh, or pick an interface.";
        }

        // Popup heading (and window title suffix) for each reason.
        public static string Heading(string reason)
        {
            switch (reason)
            {
                case "duplicate": return "Adapter MAC is shared";
                case "hidden": return "Adapter is hidden";
                case "conflict": return "Adapter has changed";
                default: return "Adapter not connected";
            }
        }

        // Returns the index to select, or -1 for nothing. reason: "name", "mac",
        // "missing" (something was remembered but is not here: select nothing so
        // Apply can never hit another adapter), or "first-run" (nothing was ever
        // remembered: first Up adapter, else the first one).
        public static int Resolve(string savedName, string savedMac, IList<Adapter> adapters, out string reason)
        {
            return Resolve(savedName, savedMac, adapters, null, out reason);
        }

        // 2.3.152 reasons when nothing is selected (gilfoyle audit M1, M2, L5):
        // "missing" (not on this PC as far as IPbind can see), "duplicate" (no name
        // match and 2+ listed adapters share the MAC), "hidden" (only in `hidden`,
        // the adapters the wired-only / virtual filter left out), "conflict" (the
        // name matches an adapter whose MAC differs from the saved one, and no
        // single listed adapter has the saved MAC). A name match whose MAC differs
        // never wins: a unique MAC match is preferred ("mac"), else nothing.
        public static int Resolve(string savedName, string savedMac, IList<Adapter> adapters, IList<Adapter> hidden, out string reason)
        {
            reason = "missing";
            int n = adapters == null ? 0 : adapters.Count;
            if (string.IsNullOrEmpty(savedName))
            {
                reason = "first-run";
                if (n == 0) return -1;
                for (int i = 0; i < n; i++)
                    if (adapters[i].Status == "Up") return i;
                return 0;
            }
            string mac = NormalizeMac(savedMac);
            int macFound = -1, macCount = 0;
            if (mac != null)
                for (int i = 0; i < n; i++)
                    if (NormalizeMac(adapters[i].Mac) == mac) { macFound = i; macCount++; }
            for (int i = 0; i < n; i++)
            {
                if (adapters[i].Name != savedName) continue;
                string here = NormalizeMac(adapters[i].Mac);
                // Old name-only file, or an adapter with no readable MAC: the name is all we have.
                if (mac == null || here == null || here == mac) { reason = "name"; return i; }
                if (macCount == 1) { reason = "mac"; return macFound; }
                reason = "conflict";
                return -1;
            }
            if (macCount == 1) { reason = "mac"; return macFound; }
            if (macCount > 1) { reason = "duplicate"; return -1; }
            if (hidden != null)
                foreach (Adapter h in hidden)
                    if (h != null && (h.Name == savedName || (mac != null && NormalizeMac(h.Mac) == mac)))
                    {
                        reason = "hidden";
                        return -1;
                    }
            return -1;
        }
    }

    // Display-only tidy for the interface dropdown. Matching, the remembered
    // adapter, and every netsh/WMI call keep using Adapter.Name and the raw
    // description; this string is never fed back into those paths.
    public static class AdapterDisplay
    {
        public static string CleanDescription(string description)
        {
            if (string.IsNullOrEmpty(description)) return "";
            string s = description;
            // (R) / (TM), with or without spaces, any case; also the symbol forms.
            s = Regex.Replace(s, @"\(\s*R\s*\)", " ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\(\s*TM\s*\)", " ", RegexOptions.IgnoreCase);
            s = s.Replace("®", " ").Replace("™", " ");
            // Intel-style generation tags: "(16)", "(7)", "( 16 )". Parentheses
            // that are part of a real model name (letters or punctuation) stay.
            s = Regex.Replace(s, @"\(\s*\d+\s*\)", " ");
            s = Regex.Replace(s, @"\s+", " ").Trim();
            return s;
        }

        public static string Format(string name, string description, string status)
        {
            string n = name ?? "";
            string d = CleanDescription(description);
            string st = status ?? "";
            string text = d.Length > 0
                ? n + " | " + d + " [" + st + "]"
                : n + " [" + st + "]";
            return Regex.Replace(text, @"\s+", " ").Trim();
        }
    }

    sealed class UpdateInfo
    {
        public string RemoteVersion;
        public bool IsNewer;
        public string Error;
    }

    // 2.3.157 (gilfoyle M1): a download that got an HTTP answer other than 200
    // carries the status, so the uninstaller refresh can tell "the file is not
    // there" (404, stop retrying) from every transient failure (retry later).
    internal sealed class DownloadStatusException : HttpRequestException
    {
        public readonly HttpStatusCode StatusCode;

        public DownloadStatusException(HttpStatusCode status)
            : base(string.Format(CultureInfo.InvariantCulture,
                "Response status code does not indicate success: {0} ({1}).",
                (int)status, status))
        {
            StatusCode = status;
        }
    }

    static class UpdateChecker
    {
        // Each channel asks its own ping Worker first (usage count) and falls back
        // to its own GitHub release: prod uses ipbind-update-pings and "latest";
        // since 2.3.153 the Beta uses ipbind-beta-update-pings and the "beta"
        // pre-release. So a Beta copy only ever updates from beta and a prod copy
        // only from prod. IPBIND_SKIP_UPDATE_PING=1 skips the Worker (CI/tests).
        const string WorkerVersionUrl =
            "https://ipbind-update-pings.dataspike.workers.dev/version.txt";
        const string ReleaseBaseUrl =
            "https://github.com/arostad/IPbind/releases/download/" + BuildInfo.ReleaseTag + "/";
        const string VersionUrl = ReleaseBaseUrl + "version.txt";
        // 2.3.153 Beta: beta/version.txt carries the b ("2.3.153b") and only the
        // b-named installer is published. Prod's version.txt stays numeric.
        // Beta's privacy ping (country + region); prod never calls it.
        const string BetaWorkerVersionUrl =
            "https://ipbind-beta-update-pings.dataspike.workers.dev/version.txt";
        const string ExeUrl = ReleaseBaseUrl + "IPbind.exe";
        const string ChecksumUrl = ReleaseBaseUrl + "IPbind.exe.sha256";
        const string ExeFileName = "IPbind.exe";

        // The exe the installer puts in the install folder: "IPbind Beta.exe" for
        // the Beta (installer ExeName), "IPbind.exe" for prod. The installer-update
        // helper checks and restarts this file (2.3.153: it used ExeFileName, so
        // Beta updates installed but never restarted).
        public static string InstalledExeFileName
        {
            get { return BuildInfo.IsBeta ? "IPbind Beta.exe" : "IPbind.exe"; }
        }
        const long MinExeBytes = 20L * 1024L;
        const long MaxExeBytes = 500L * 1024L * 1024L;
        const int MaxRedirects = 5;

        static readonly HashSet<string> TrustedDownloadHosts = CreateTrustedHosts();

        static HashSet<string> CreateTrustedHosts()
        {
            HashSet<string> hosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "ipbind-update-pings.dataspike.workers.dev",
                "github.com",
                "objects.githubusercontent.com",
                "release-assets.githubusercontent.com"
            };
            if (BuildInfo.IsBeta) hosts.Add("ipbind-beta-update-pings.dataspike.workers.dev");
            return hosts;
        }

        static readonly HttpClient Http = CreateClient();
        // sha256sum format: "<hash>  <filename>". Filename is IPbind.exe for
        // in-app exe updates and IPbind-Installer-v*.exe for installer updates.
        static readonly Regex ChecksumPattern = new Regex(
            @"\A(?<hash>[0-9a-fA-F]{64})  \S+[ \t]*(?:\r?\n)?\z",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        public static bool IsInstallerManaged(string installDirectory)
        {
            return !string.IsNullOrEmpty(installDirectory)
                && File.Exists(Path.Combine(installDirectory, "unins000.exe"));
        }

        public static string InstallerFileName(string version)
        {
            return InstallerFileName(version, BuildInfo.IsBeta);
        }

        // 2.3.153: the Beta publishes only the b-named installer
        // (IPbind-Installer-v2.3.153b-beta.exe), whether or not the version text
        // has the b. Prod is always numeric (IPbind-Installer-v2.3.148.exe).
        public static string InstallerFileName(string version, bool isBeta)
        {
            Version parsed;
            if (string.IsNullOrEmpty(version) || !VersionText.TryParse(version, out parsed))
                throw new ArgumentException("version");
            string numeric = VersionText.Numeric(version);
            if (isBeta)
                return "IPbind-Installer-v" + numeric + "b-beta.exe";
            return "IPbind-Installer-v" + numeric + ".exe";
        }

        // True when remote is a higher version than current. A trailing "b" on
        // either side is ignored (2.3.152b vs 2.3.151, 2.3.151b, or 2.3.152).
        public static bool IsNewerVersion(string remote, string current)
        {
            Version r, c;
            if (!VersionText.TryParse(remote, out r)) return false;
            if (!VersionText.TryParse(current, out c)) c = new Version(0, 0);
            return r.CompareTo(c) > 0;
        }

        // GitHub version.txt of this channel (latest or beta).
        static bool TryReadChannelVersion(out string remoteText, out Version remote, out string error)
        {
            return TryReadVersion(VersionUrl, out remoteText, out remote, out error);
        }

        // The privacy ping Worker for this channel (Beta since 2.3.153 and prod
        // since 2.3.166: country + region). GitHub is the fallback.
        public static string PingVersionUrl
        {
            get { return BuildInfo.IsBeta ? BetaWorkerVersionUrl : WorkerVersionUrl; }
        }

        public static string InstallerUrl(string version)
        {
            string fileName = InstallerFileName(version);
            // Prod uses the permanent v<version> release so a first-launch
            // uninstaller refresh for this build still works after a later
            // Latest publish. The Beta has no per-version release (the one
            // "beta" pre-release is edited in place; v<ver>b is only a git tag),
            // so it uses the moving beta tag. Once a newer Beta is published
            // that 404s; since 2.3.157 only that 404 stops the refresh for the
            // version (see RefreshFailedFileName); any other failure is retried
            // at a later launch.
            if (BuildInfo.IsBeta)
                return ReleaseBaseUrl + fileName;
            return "https://github.com/arostad/IPbind/releases/download/v"
                + VersionText.Numeric(version) + "/" + fileName;
        }

        public static bool TryParseChecksum(string text, out string hash)
        {
            hash = "";
            if (string.IsNullOrEmpty(text)) return false;
            Match match = ChecksumPattern.Match(text);
            if (!match.Success) return false;
            hash = match.Groups["hash"].Value.ToUpperInvariant();
            return true;
        }

        public static bool UninstallStringIsCurrent(string uninstallString)
        {
            return !string.IsNullOrEmpty(uninstallString)
                && uninstallString.IndexOf(
                    "/IPBINDPROMPT", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool UninstallerNeedsRefresh(string installDirectory)
        {
            if (!IsInstallerManaged(installDirectory)) return false;
            string uninstallString;
            // 2.3.163 (R3): no matching key in THIS user's HKCU means another Windows
            // user installed it, or the app runs elevated as a different admin (over-the-
            // shoulder UAC). Never repair then: it would download and install a second
            // copy of the installer under the wrong user's Apps & Features.
            if (!InstalledVersionSync.TryReadUninstallString(
                    installDirectory, out uninstallString))
                return false;
            return !UninstallStringIsCurrent(uninstallString);
        }

        static HttpClient CreateClient()
        {
            EnableModernTls();

            IWebProxy systemProxy = WebRequest.GetSystemWebProxy();
            systemProxy.Credentials = CredentialCache.DefaultCredentials;
            HttpClientHandler handler = new HttpClientHandler();
            handler.AllowAutoRedirect = false;
            handler.UseProxy = true;
            handler.Proxy = systemProxy;

            HttpClient client = new HttpClient(handler);
            client.Timeout = TimeSpan.FromMinutes(15);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("IPbind");
            client.DefaultRequestHeaders.CacheControl = new CacheControlHeaderValue
            {
                NoCache = true,
                NoStore = true
            };
            client.DefaultRequestHeaders.Pragma.ParseAdd("no-cache");
            return client;
        }

        static void EnableModernTls()
        {
            // Numeric casts keep this source buildable on Framework reference assemblies
            // that predate the enum names. TLS 1.2 = 3072; TLS 1.3 = 12288.
            SecurityProtocolType current = ServicePointManager.SecurityProtocol;
            SecurityProtocolType tls12 = (SecurityProtocolType)3072;
            SecurityProtocolType tls13 = (SecurityProtocolType)12288;
            try
            {
                ServicePointManager.SecurityProtocol = current | tls12 | tls13;
            }
            catch (NotSupportedException)
            {
                // Older Framework/Windows combinations reject the TLS 1.3 value.
                ServicePointManager.SecurityProtocol = current | tls12;
            }
        }

        static string MostSpecificMessage(Exception exception)
        {
            string message = "";
            Exception current = exception;
            for (int depth = 0; current != null && depth < 12; depth++)
            {
                if (!string.IsNullOrWhiteSpace(current.Message))
                    message = current.Message.Trim();
                current = current.InnerException;
            }
            return message;
        }

        static string DescribeWebFailure(WebException exception)
        {
            HttpWebResponse response = exception.Response as HttpWebResponse;
            if (response != null)
            {
                return "HTTP " + (int)response.StatusCode + " " +
                    response.StatusDescription;
            }

            switch (exception.Status)
            {
                case WebExceptionStatus.TrustFailure:
                    return "TLS certificate trust failure";
                case WebExceptionStatus.SecureChannelFailure:
                    return "TLS secure-channel failure";
                case WebExceptionStatus.ConnectFailure:
                    return "connection failed or was refused";
                case WebExceptionStatus.NameResolutionFailure:
                    return "DNS name resolution failed";
                case WebExceptionStatus.ProxyNameResolutionFailure:
                    return "proxy name resolution failed";
                case WebExceptionStatus.Timeout:
                    return "request timed out";
                default:
                    return exception.Status.ToString();
            }
        }

        static string DescribeError(Exception exception, string prefix)
        {
            if (exception == null) return prefix + ".";

            WebException web = null;
            System.Net.Sockets.SocketException socket = null;
            Exception current = exception;
            for (int depth = 0; current != null && depth < 12; depth++)
            {
                if (web == null) web = current as WebException;
                if (socket == null)
                    socket = current as System.Net.Sockets.SocketException;
                current = current.InnerException;
            }

            string detail = MostSpecificMessage(exception);
            if (web != null)
            {
                string summary = prefix + " (" + DescribeWebFailure(web) + ")";
                return string.IsNullOrEmpty(detail) ? summary + "." : summary + ": " + detail;
            }
            if (socket != null)
            {
                string socketFailure =
                    socket.SocketErrorCode == System.Net.Sockets.SocketError.ConnectionRefused
                    ? "connection refused"
                    : "socket " + socket.SocketErrorCode;
                string summary = prefix + " (" + socketFailure + ")";
                return string.IsNullOrEmpty(detail) ? summary + "." : summary + ": " + detail;
            }

            return string.IsNullOrEmpty(detail) ? prefix + "." : prefix + ": " + detail;
        }

        public static string DescribeError(Exception exception)
        {
            return DescribeError(exception, "Update failed");
        }

        static string FreshUrl(string url)
        {
            string separator = url.IndexOf('?') >= 0 ? "&" : "?";
            long unixMilliseconds =
                (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds;
            return url + separator + "t=" + unixMilliseconds;
        }

        static HttpResponseMessage GetTrusted(
            string url, CancellationToken token = default(CancellationToken))
        {
            if (RequestForTest != null) return RequestForTest(url);
            Uri current = new Uri(FreshUrl(url), UriKind.Absolute);
            for (int redirect = 0; ; redirect++)
            {
                EnsureTrustedUri(current);
                HttpResponseMessage response = Http.GetAsync(
                    current, HttpCompletionOption.ResponseHeadersRead, token).GetAwaiter().GetResult();
                if (!IsRedirect(response.StatusCode)) return response;

                if (redirect >= MaxRedirects)
                {
                    response.Dispose();
                    throw new HttpRequestException("The download used too many redirects.");
                }

                Uri location = response.Headers.Location;
                response.Dispose();
                if (location == null)
                    throw new HttpRequestException("The download redirect had no destination.");
                current = location.IsAbsoluteUri ? location : new Uri(current, location);
            }
        }

        static void EnsureTrustedUri(Uri uri)
        {
            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                || !TrustedDownloadHosts.Contains(uri.IdnHost)
                || !string.IsNullOrEmpty(uri.UserInfo))
            {
                throw new HttpRequestException(
                    "The download was redirected to an untrusted location.");
            }
        }

        static bool IsRedirect(HttpStatusCode status)
        {
            int code = (int)status;
            return code == 301 || code == 302 || code == 303 || code == 307 || code == 308;
        }

        static void EnsureDownloadStatus(HttpResponseMessage response)
        {
            if (!response.IsSuccessStatusCode)
                throw new DownloadStatusException(response.StatusCode);
        }

        static string ReadChecksum()
        {
            return ReadChecksum(ChecksumUrl);
        }

        static string ReadChecksum(
            string url, CancellationToken token = default(CancellationToken),
            RefreshWatch watch = null)
        {
            using (HttpResponseMessage response = GetTrusted(url, token))
            using (token.Register(delegate { try { response.Dispose(); } catch { } }))
            {
                if (watch != null) watch.Touch();
                EnsureDownloadStatus(response);
                using (Stream input = response.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
                using (StreamReader reader = new StreamReader(
                    input, Encoding.ASCII, false))
                {
                    char[] buffer = new char[1025];
                    int count = reader.ReadBlock(buffer, 0, buffer.Length);
                    if (count > 1024)
                        throw new InvalidOperationException(
                            "The update checksum was not readable.");

                    if (watch != null) watch.Touch();
                    string hash;
                    if (!TryParseChecksum(new string(buffer, 0, count), out hash))
                        throw new InvalidOperationException(
                            "The update checksum was not readable.");
                    return hash;
                }
            }
        }

        static void DownloadExe(string destination)
        {
            DownloadTrustedFile(ExeUrl, destination);
        }

        static void DownloadTrustedFile(
            string url, string destination, CancellationToken token = default(CancellationToken),
            RefreshWatch watch = null)
        {
            using (HttpResponseMessage response = GetTrusted(url, token))
            using (token.Register(delegate { try { response.Dispose(); } catch { } }))
            {
                if (watch != null) watch.Touch();
                EnsureDownloadStatus(response);
                long? contentLength = response.Content.Headers.ContentLength;
                if (contentLength.HasValue && contentLength.Value > MaxExeBytes)
                    throw new InvalidOperationException(
                        "The update download was unexpectedly large.");

                using (Stream input = response.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
                using (FileStream output = new FileStream(
                    destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    byte[] buffer = new byte[81920];
                    long total = 0;
                    long lastLogged = 0;
                    int read;
                    while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        token.ThrowIfCancellationRequested();
                        if (watch != null) watch.Touch();
                        total += read;
                        if (total > MaxExeBytes)
                            throw new InvalidOperationException(
                                "The update download was unexpectedly large.");
                        output.Write(buffer, 0, read);
                        if (total - lastLogged >= 256 * 1024)
                        {
                            lastLogged = total;
                            DebugLog.Debug("updater download progress " + total + " bytes");
                        }
                    }
                    DebugLog.Info("updater download finished bytes=" + total);
                }
            }
        }

        static string Sha256(string path)
        {
            using (Stream input = File.OpenRead(path))
            using (SHA256 sha = SHA256.Create())
            {
                byte[] bytes = sha.ComputeHash(input);
                StringBuilder text = new StringBuilder(bytes.Length * 2);
                foreach (byte b in bytes) text.Append(b.ToString("X2"));
                return text.ToString();
            }
        }

        static string LocalUpdateDirectory()
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                BuildInfo.AppName);
        }

        static bool LooksLikeSingleFileExtractPath(string path)
        {
            string full = Path.GetFullPath(path);
            string temp = Path.GetFullPath(Path.GetTempPath()).TrimEnd(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!full.StartsWith(
                    temp + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(full, temp, StringComparison.OrdinalIgnoreCase))
                return false;

            return full.IndexOf(
                Path.DirectorySeparatorChar + ".net" + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static string ResolveInstalledExe()
        {
            string processPath = Application.ExecutablePath;
            if (!string.IsNullOrEmpty(processPath) && !LooksLikeSingleFileExtractPath(processPath))
                return Path.GetFullPath(processPath);

            return Path.GetFullPath(Path.Combine(LocalUpdateDirectory(), ExeFileName));
        }

        static string ChooseStagingDirectory(string installDirectory)
        {
            string probe = Path.Combine(
                installDirectory, ".IPbind-write-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                Directory.CreateDirectory(installDirectory);
                using (new FileStream(
                    probe, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
                File.Delete(probe);
                return installDirectory;
            }
            catch
            {
                try { File.Delete(probe); } catch { }
                string fallback = LocalUpdateDirectory();
                Directory.CreateDirectory(fallback);
                return fallback;
            }
        }

        static string DownloadVerifiedExe(string installDirectory, out string expectedHash)
        {
            expectedHash = ReadChecksum();
            string stagingDirectory = ChooseStagingDirectory(installDirectory);
            for (int attempt = 0; attempt < 2; attempt++)
            {
                string pending = Path.Combine(
                    stagingDirectory, ExeFileName + "." + Guid.NewGuid().ToString("N") + ".new");
                try
                {
                    DownloadExe(pending);
                    long size = new FileInfo(pending).Length;
                    if (size < MinExeBytes)
                        throw new InvalidOperationException("Download failed.");
                    string actual = Sha256(pending);
                    DebugLog.Info("updater sha256 expected=" + expectedHash + " actual=" + actual
                        + (string.Equals(actual, expectedHash, StringComparison.OrdinalIgnoreCase) ? " ok" : " MISMATCH"));
                    if (string.Equals(
                        actual, expectedHash, StringComparison.OrdinalIgnoreCase))
                        return pending;

                    try { File.Delete(pending); } catch { }
                    if (attempt == 1)
                        throw new InvalidOperationException(
                            "The downloaded update failed its integrity check.");
                }
                catch
                {
                    try { File.Delete(pending); } catch { }
                    throw;
                }
            }

            throw new InvalidOperationException(
                "The downloaded update failed its integrity check.");
        }

        // Beta builds only: the prod Latest version, read straight from the GitHub
        // latest release (never the Worker, so it adds no usage count). Used by About
        // to show "Matches the current release" when beta and prod are the same version.
        const string ProdLatestVersionUrl =
            "https://github.com/arostad/IPbind/releases/download/latest/version.txt";

        public static bool BetaMatchesProdLatest()
        {
            if (!BuildInfo.IsBeta) return false;
            string remoteText;
            Version remote;
            string error;
            Version current;
            if (!TryReadVersion(ProdLatestVersionUrl, out remoteText, out remote, out error)) return false;
            if (!Version.TryParse(BuildInfo.Version, out current)) return false;
            return remote.CompareTo(current) == 0;
        }

        // 2.3.155 (Andy, Dec 2 2026): CI and tests set IPBIND_SKIP_UPDATE_PING=1 so
        // GitHub runners and test launches never count as usage. With it set, the
        // update check skips the ping Worker and reads only GitHub's version.txt.
        // Unset (every real user), nothing changes.
        public static bool SkipUpdatePing
        {
            get { return Environment.GetEnvironmentVariable("IPBIND_SKIP_UPDATE_PING") == "1"; }
        }

        // Test seam: replaces every version-check request (null in production).
        internal static Func<string, HttpResponseMessage> RequestForTest { get; set; }

        public static UpdateInfo Check()
        {
            string remoteText;
            Version remote;
            string error;
            bool skipPing = SkipUpdatePing;
            if (skipPing)
                DebugLog.Info("update check: ping Worker skipped (IPBIND_SKIP_UPDATE_PING=1), reading GitHub only");
            if ((!skipPing && TryReadVersion(PingVersionUrl, out remoteText, out remote, out error))
                || TryReadChannelVersion(out remoteText, out remote, out error))
            {
                bool newer = IsNewerVersion(remoteText, BuildInfo.Version);
                DebugLog.Info("update check current=" + BuildInfo.Version + " remote=" + remoteText
                    + " compare=" + (newer ? "newer" : "same-or-older"));
                return new UpdateInfo
                {
                    RemoteVersion = remoteText,
                    IsNewer = newer,
                    Error = null
                };
            }

            return new UpdateInfo
            {
                RemoteVersion = remoteText,
                IsNewer = false,
                Error = error
            };
        }

        static bool TryReadVersion(
            string url, out string remoteText, out Version remote, out string error)
        {
            remoteText = "";
            remote = new Version(0, 0);
            error = "";
            try
            {
                using (HttpResponseMessage response = GetTrusted(url))
                {
                    DebugLog.LogHttp(url, (int)response.StatusCode, "update-check");
                    response.EnsureSuccessStatusCode();
                    string body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                    if (string.IsNullOrWhiteSpace(body))
                    {
                        error = "Could not read the latest version.";
                        return false;
                    }

                    string[] lines = body.Trim().Split(new char[] { '\n', '\r' });
                    remoteText = lines[0].Trim();
                    Version parsed;
                    if (!VersionText.TryParse(remoteText, out parsed))
                    {
                        error = "Latest version string was not readable.";
                        return false;
                    }

                    remote = parsed;
                    return true;
                }
            }
            catch (Exception ex)
            {
                error = DescribeError(ex, "Update check failed");
                return false;
            }
        }

        static string QuoteArgument(string value)
        {
            if (value == null) return "\"\"";

            StringBuilder quoted = new StringBuilder();
            quoted.Append('"');
            int backslashes = 0;
            foreach (char c in value)
            {
                if (c == '\\')
                {
                    backslashes++;
                    continue;
                }
                if (c == '"')
                {
                    quoted.Append('\\', backslashes * 2 + 1);
                    quoted.Append('"');
                    backslashes = 0;
                    continue;
                }
                quoted.Append('\\', backslashes);
                backslashes = 0;
                quoted.Append(c);
            }
            quoted.Append('\\', backslashes * 2);
            quoted.Append('"');
            return quoted.ToString();
        }

        static void StartApplication(string target, string helperPath)
        {
            ProcessStartInfo start = new ProcessStartInfo();
            start.FileName = target;
            start.Arguments = "--cleanup-update-helper " + QuoteArgument(helperPath);
            start.CreateNoWindow = false;
            start.UseShellExecute = false;
            if (Process.Start(start) == null)
                throw new InvalidOperationException("Could not restart IPbind.");
        }

        static void ReplaceTarget(string pending, string target)
        {
            bool sameVolume = string.Equals(
                Path.GetPathRoot(pending), Path.GetPathRoot(target),
                StringComparison.OrdinalIgnoreCase);

            for (int attempt = 0; attempt < 8; attempt++)
            {
                try
                {
                    if (File.Exists(target))
                    {
                        if (sameVolume)
                            File.Replace(pending, target, null);
                        else
                        {
                            File.Copy(pending, target, true);
                            File.Delete(pending);
                        }
                    }
                    else if (sameVolume)
                        File.Move(pending, target);
                    else
                    {
                        File.Copy(pending, target, false);
                        File.Delete(pending);
                    }
                    return;
                }
                catch
                {
                    if (attempt == 7) throw;
                    Thread.Sleep(1000);
                }
            }
        }

        // ---- 2.3.163 (security item 9): what the elevated update helper accepts ----
        // The helper runs with the app's rights and gets its paths and hash on the
        // command line, so a same-user process could start it with its own file.
        // (a) the staged file must be a name the updater creates, in the install
        // folder or the local update folder; (b) the helper must be the updater's own
        // copy; (c) the staged file must carry a valid Authenticode signature from
        // "CN=Andrew Rostad" (the same rule CI uses) before it is run or swapped in.
        static readonly Regex PendingNameRegex = new Regex(
            @"\A(IPbind\.exe|IPbind-Installer-v[0-9.]+b?(-beta)?\.exe)\.[0-9a-f]{32}\.new\z",
            RegexOptions.CultureInvariant);
        static readonly Regex HelperNameRegex = new Regex(
            @"\A\.IPbind-update-helper-[0-9a-f]{32}\.exe\z", RegexOptions.CultureInvariant);
        // The certificate's simple name (its CN) must be exactly this. Review L3: a substring match
        // also accepted names such as "Andrew Rostad Holdings". A future change of the Artifact
        // Signing identity needs a bridge release first, signed by the old identity.
        public const string RequiredSignerName = "Andrew Rostad";
        // Test seam only (tests compile this file in): the path the helper checks for rule (b).
        internal static string HelperPathForChecks = null;
        // Test seam only: stands in for the Authenticode check of an existing exe-update target.
        internal static Func<string, string> TargetSignatureCheckForTests = null;
        // Rule (c) signer test on the certificate's simple name (CN).
        internal static bool IsRequiredSigner(string simpleName)
        {
            return string.Equals(simpleName, RequiredSignerName, StringComparison.Ordinal);
        }

        static bool SameFolder(string a, string b)
        {
            try
            {
                return string.Equals(
                    Path.GetFullPath(a).TrimEnd('\\', '/'),
                    Path.GetFullPath(b).TrimEnd('\\', '/'),
                    StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        static bool SignedExeTargetInHelperFolder(string folder, string targetFileName)
        {
            try
            {
                if (string.IsNullOrEmpty(targetFileName)
                    || !string.Equals(targetFileName, Path.GetFileName(targetFileName), StringComparison.Ordinal)
                    || !targetFileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    return false;
                string helperDir = Path.GetDirectoryName(Path.GetFullPath(HelperPathForChecks ?? Application.ExecutablePath));
                if (!SameFolder(helperDir, folder)) return false;
                string target = Path.Combine(folder, targetFileName);
                if (!File.Exists(target)) return false;
                Func<string, string> check = TargetSignatureCheckForTests ?? SignatureProblem;
                return check(target) == null;
            }
            catch { return false; }
        }

        // Rules (a) and (b). folder = the target's folder (exe update) or the install folder.
        internal static void CheckHelperArguments(
            string pending, string folder, string targetFileName, bool installer)
        {
            string pendingName = Path.GetFileName(pending);
            if (!PendingNameRegex.IsMatch(pendingName)
                || pendingName.StartsWith("IPbind-Installer-", StringComparison.Ordinal) != installer)
                throw new InvalidOperationException("The update file name is not one the updater creates.");
            string pendingFolder = Path.GetDirectoryName(pending);
            if (!SameFolder(pendingFolder, folder) && !SameFolder(pendingFolder, LocalUpdateDirectory()))
                throw new InvalidOperationException("The update file is not in the install folder or the update folder.");
            if (!installer)
            {
                // Installed copies are named IPbind.exe / IPbind Beta.exe. A Portable copy keeps the
                // release file name (IPbind-Portable-beta.exe), a browser suffix, or any name the user
                // chose, so any other target is accepted only when it is an existing .exe in the
                // helper's own folder whose current file is signed by Andrew Rostad (review H1).
                bool installedName = string.Equals(targetFileName, "IPbind.exe", StringComparison.Ordinal)
                    || string.Equals(targetFileName, "IPbind Beta.exe", StringComparison.Ordinal);
                if (!installedName && !SignedExeTargetInHelperFolder(folder, targetFileName))
                    throw new InvalidOperationException("The update target is not an IPbind executable.");
            }
            string helperName = Path.GetFileName(HelperPathForChecks ?? Application.ExecutablePath);
            if (!HelperNameRegex.IsMatch(helperName ?? ""))
                throw new InvalidOperationException("The update helper is not the updater's own copy.");
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WinTrustFileInfo
        {
            public uint cbStruct;
            [MarshalAs(UnmanagedType.LPWStr)] public string pcwszFilePath;
            public IntPtr hFile;
            public IntPtr pgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct WinTrustData
        {
            public uint cbStruct;
            public IntPtr pPolicyCallbackData;
            public IntPtr pSIPClientData;
            public uint dwUIChoice;
            public uint fdwRevocationChecks;
            public uint dwUnionChoice;
            public IntPtr pFile;
            public uint dwStateAction;
            public IntPtr hWVTStateData;
            public IntPtr pwszURLReference;
            public uint dwProvFlags;
            public uint dwUIContext;
            public IntPtr pSignatureSettings;
        }

        [DllImport("wintrust.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, IntPtr data);

        // WinVerifyTrust (WINTRUST_ACTION_GENERIC_VERIFY_V2): 0 means a valid, trusted signature.
        internal static int WinVerifyTrustFile(string path)
        {
            Guid action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
            WinTrustFileInfo file = new WinTrustFileInfo();
            file.cbStruct = (uint)Marshal.SizeOf(typeof(WinTrustFileInfo));
            file.pcwszFilePath = path;
            IntPtr pFile = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WinTrustFileInfo)));
            IntPtr pData = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WinTrustData)));
            try
            {
                Marshal.StructureToPtr(file, pFile, false);
                WinTrustData data = new WinTrustData();
                data.cbStruct = (uint)Marshal.SizeOf(typeof(WinTrustData));
                data.dwUIChoice = 2;            // WTD_UI_NONE
                data.fdwRevocationChecks = 0;   // WTD_REVOKE_NONE (no network from the elevated helper)
                data.dwUnionChoice = 1;         // WTD_CHOICE_FILE
                data.pFile = pFile;
                data.dwStateAction = 0;         // WTD_STATEACTION_IGNORE
                data.dwProvFlags = 0x1000;      // WTD_CACHE_ONLY_URL_RETRIEVAL
                Marshal.StructureToPtr(data, pData, false);
                return WinVerifyTrust(new IntPtr(-1), ref action, pData);
            }
            finally
            {
                Marshal.FreeHGlobal(pData);
                Marshal.FreeHGlobal(pFile);
            }
        }

        // Rule (c). Returns null when the file is validly signed by the required signer,
        // else the reason.
        internal static string SignatureProblem(string path)
        {
            int trust = WinVerifyTrustFile(path);
            if (trust != 0)
                return "its signature is missing or not valid (WinVerifyTrust 0x"
                    + trust.ToString("X8") + ")";
            string subject, signerName;
            try
            {
                System.Security.Cryptography.X509Certificates.X509Certificate2 cert =
                    new System.Security.Cryptography.X509Certificates.X509Certificate2(
                        System.Security.Cryptography.X509Certificates.X509Certificate.CreateFromSignedFile(path));
                subject = cert.Subject;
                signerName = cert.GetNameInfo(System.Security.Cryptography.X509Certificates.X509NameType.SimpleName, false);
            }
            catch (Exception ex) { return "its signer could not be read (" + ex.Message + ")"; }
            if (!IsRequiredSigner(signerName))
                return "it is not signed by Andrew Rostad (signer: " + subject + ")";
            return null;
        }

        // Test builds only: IPBIND_TEST_ALLOW_UNSIGNED_UPDATE=1 skips rule (c), and only
        // when this exe is itself not validly signed. A released (signed) build never
        // honors it, so it cannot be used to bypass the check.
        static bool UnsignedTestSkipAllowed()
        {
            if (Environment.GetEnvironmentVariable("IPBIND_TEST_ALLOW_UNSIGNED_UPDATE") != "1")
                return false;
            try { return WinVerifyTrustFile(Application.ExecutablePath) != 0; }
            catch { return false; }
        }

        internal static void RequireSignedUpdate(string pending)
        {
            if (UnsignedTestSkipAllowed()) return;
            string problem = SignatureProblem(pending);
            if (problem != null)
                throw new InvalidOperationException(
                    "The downloaded update was refused: " + problem + ".");
        }

        internal static bool IsHelperCleanupTarget(string helperPath, string runningExePath)
        {
            string name = Path.GetFileName(helperPath);
            if (!HelperNameRegex.IsMatch(name ?? "")) return false;
            string folder = Path.GetDirectoryName(Path.GetFullPath(helperPath));
            return SameFolder(folder, Path.GetDirectoryName(runningExePath))
                || SameFolder(folder, LocalUpdateDirectory());
        }
        static void ApplyUpdate(string[] args)
        {
            if (args.Length != 5)
                throw new ArgumentException("The update helper arguments were invalid.");

            string pending = Path.GetFullPath(args[1]);
            string target = Path.GetFullPath(args[2]);
            string expectedHash = args[3];
            int parentPid;
            if (!Regex.IsMatch(expectedHash ?? "", @"\A[0-9a-fA-F]{64}\z")
                || !int.TryParse(args[4], out parentPid) || parentPid <= 0
                || string.Equals(pending, target, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("The update helper arguments were invalid.");
            }

            CheckHelperArguments(pending, Path.GetDirectoryName(target), Path.GetFileName(target), false);
            WaitForParent(parentPid);

            FileInfo downloaded = new FileInfo(pending);
            if (!downloaded.Exists || downloaded.Length < MinExeBytes
                || downloaded.Length > MaxExeBytes)
            {
                throw new InvalidOperationException(
                    "The downloaded update has an unexpected size.");
            }
            if (!string.Equals(
                Sha256(pending), expectedHash, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "The downloaded update failed its integrity check.");
            }

            RequireSignedUpdate(pending);
            ReplaceTarget(pending, target);
            if (!File.Exists(target))
                throw new InvalidOperationException("The updated executable is missing.");
        }

        static void WaitForParent(int parentPid)
        {
            try
            {
                using (Process parent = Process.GetProcessById(parentPid))
                    parent.WaitForExit();
            }
            catch (ArgumentException)
            {
                // The parent already exited before the helper queried it.
            }
        }

        static void ApplyInstallerUpdate(string[] args)
        {
            if (args.Length != 5)
                throw new ArgumentException("The update helper arguments were invalid.");

            if (string.IsNullOrEmpty(args[1]) || string.IsNullOrEmpty(args[2]))
                throw new ArgumentException("The update helper arguments were invalid.");
            string pending = Path.GetFullPath(args[1]);
            string installDir = Path.GetFullPath(args[2]);
            string expectedHash = args[3];
            int parentPid;
            if (!Regex.IsMatch(expectedHash ?? "", @"\A[0-9a-fA-F]{64}\z")
                || !int.TryParse(args[4], out parentPid) || parentPid <= 0
                || string.Equals(pending, installDir, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("The update helper arguments were invalid.");
            }

            CheckHelperArguments(pending, installDir, null, true);
            WaitForParent(parentPid);

            FileInfo downloaded = new FileInfo(pending);
            if (!downloaded.Exists || downloaded.Length < MinExeBytes
                || downloaded.Length > MaxExeBytes)
            {
                throw new InvalidOperationException(
                    "The downloaded update has an unexpected size.");
            }
            if (!string.Equals(
                Sha256(pending), expectedHash, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "The downloaded update failed its integrity check.");
            }

            RequireSignedUpdate(pending);
            ProcessStartInfo setup = new ProcessStartInfo();
            setup.FileName = pending;
            setup.Arguments = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART "
                + "/NORESTARTAPPLICATIONS /DIR=" + QuoteArgument(installDir);
            // 2.3.153 (Beta only): tell the Beta installer this helper restarts the
            // app itself, so its old-helper relaunch entry stays off. Prod's
            // arguments are unchanged.
            if (BuildInfo.IsBeta)
                setup.Arguments += " /IPBINDHELPERRELAUNCHES";
            // 2.3.165 (RC item 3, R3): this app shows update-error.txt itself when
            // it restarts, so the installer skips its own update-failed notice.
            // Helpers before 2.3.165 do not pass this and still get the notice.
            setup.Arguments += " /IPBINDAPPSHOWSUPDATEERROR";
            setup.UseShellExecute = false;
            setup.CreateNoWindow = true;
            using (Process process = Process.Start(setup))
            {
                if (process == null)
                    throw new InvalidOperationException("Could not start the installer.");
                process.WaitForExit();
                if (process.ExitCode != 0)
                    throw new InvalidOperationException(
                        "The installer exited with code "
                        + process.ExitCode.ToString() + ".");
            }

            string target = Path.Combine(installDir, InstalledExeFileName);
            if (!File.Exists(target))
                throw new InvalidOperationException("The updated executable is missing.");
        }

        public static bool TryRunApplyUpdate(string[] args)
        {
            if (args == null || args.Length == 0)
                return false;
            bool installerUpdate = string.Equals(
                args[0], "--apply-installer-update", StringComparison.Ordinal);
            if (!installerUpdate
                && !string.Equals(args[0], "--apply-update", StringComparison.Ordinal))
                return false;

            string pending = args.Length > 1 ? args[1] : "";
            string helperPath = Application.ExecutablePath;
            string errorFile = "";
            string target = "";
            try
            {
                if (installerUpdate)
                {
                    if (args.Length > 2)
                    {
                        string installDir = Path.GetFullPath(args[2]);
                        target = Path.Combine(installDir, InstalledExeFileName);
                        errorFile = Path.Combine(installDir, "update-error.txt");
                    }
                    ApplyInstallerUpdate(args);
                    DebugLog.Info(
                        "update helper ApplyInstallerUpdate completed target=" + target);
                }
                else
                {
                    target = args.Length > 2 ? args[2] : "";
                    if (!string.IsNullOrEmpty(target))
                    {
                        target = Path.GetFullPath(target);
                        string directory = Path.GetDirectoryName(target);
                        if (!string.IsNullOrEmpty(directory))
                            errorFile = Path.Combine(directory, "update-error.txt");
                    }

                    ApplyUpdate(args);
                    DebugLog.Info("update helper ApplyUpdate completed target=" + target);
                }
                if (!string.IsNullOrEmpty(errorFile))
                    try { File.Delete(errorFile); } catch { }
            }
            catch (Exception ex)
            {
                DebugLog.Exception("update helper ApplyUpdate", ex);
                if (!string.IsNullOrEmpty(errorFile))
                {
                    try
                    {
                        PrivateFile.WriteAllText(
                            errorFile, "Update failed: " + MostSpecificMessage(ex));
                    }
                    catch { }
                }
            }
            finally
            {
                if (!string.IsNullOrEmpty(pending))
                    try { File.Delete(pending); } catch { }
            }

            if (!string.IsNullOrEmpty(target) && File.Exists(target))
            {
                // paul blart High (prod PR #81): this runs after a refused update too, and the
                // helper is elevated, so only restart a target that is itself validly signed by
                // Andrew Rostad. The unsigned-test escape applies only to an unsigned test build.
                // A target rejected by CheckHelperArguments is covered as well: an installed or
                // portable IPbind is signed, and an unsigned target is never started.
                try
                {
                    if (UnsignedTestSkipAllowed() || SignatureProblem(target) == null)
                        StartApplication(target, helperPath);
                }
                catch { }
            }
            return true;
        }

        public static void BeginHelperCleanup(string[] args)
        {
            if (args == null || args.Length != 2
                || !string.Equals(
                    args[0], "--cleanup-update-helper", StringComparison.Ordinal))
                return;

            string helperPath;
            try { helperPath = Path.GetFullPath(args[1]); }
            catch { return; }
            if (string.Equals(
                helperPath, Application.ExecutablePath, StringComparison.OrdinalIgnoreCase))
                return;

            if (!IsHelperCleanupTarget(helperPath, Application.ExecutablePath))
                return;

            Thread cleanup = new Thread(delegate()
            {
                for (int attempt = 0; attempt < 20; attempt++)
                {
                    try
                    {
                        File.Delete(helperPath);
                        return;
                    }
                    catch { Thread.Sleep(250); }
                }
            });
            cleanup.IsBackground = true;
            cleanup.Start();
        }

        static string ReadReleaseVersion()
        {
            // Read GitHub version.txt (latest or beta), never the Worker.
            string remoteText;
            Version remote;
            string error;
            if (!TryReadChannelVersion(out remoteText, out remote, out error)
                || string.IsNullOrEmpty(remoteText))
            {
                throw new InvalidOperationException(
                    string.IsNullOrEmpty(error)
                        ? "Could not read the latest version."
                        : error);
            }
            return remoteText;
        }

        static string DownloadVerifiedInstaller(
            string version, string installDirectory, out string expectedHash,
            CancellationToken token = default(CancellationToken),
            RefreshWatch watch = null)
        {
            string url = InstallerUrl(version);
            expectedHash = ReadChecksum(url + ".sha256", token, watch);
            string stagingDirectory = ChooseStagingDirectory(installDirectory);
            string fileName = InstallerFileName(version);
            for (int attempt = 0; attempt < 2; attempt++)
            {
                string pending = Path.Combine(
                    stagingDirectory,
                    fileName + "." + Guid.NewGuid().ToString("N") + ".new");
                try
                {
                    DownloadTrustedFile(url, pending, token, watch);
                    long size = new FileInfo(pending).Length;
                    if (size < MinExeBytes)
                        throw new InvalidOperationException("Download failed.");
                    string actual = Sha256(pending);
                    DebugLog.Info(
                        "updater installer sha256 expected=" + expectedHash
                        + " actual=" + actual
                        + (string.Equals(actual, expectedHash, StringComparison.OrdinalIgnoreCase)
                            ? " ok" : " MISMATCH"));
                    if (string.Equals(
                        actual, expectedHash, StringComparison.OrdinalIgnoreCase))
                        return pending;

                    try { File.Delete(pending); } catch { }
                    if (attempt == 1)
                        throw new InvalidOperationException(
                            "The downloaded update failed its integrity check.");
                }
                catch
                {
                    try { File.Delete(pending); } catch { }
                    throw;
                }
            }

            throw new InvalidOperationException(
                "The downloaded update failed its integrity check.");
        }

        static void StartInstallerHelper(
            string pending, string installDirectory, string expectedHash)
        {
            string stagingDirectory = ChooseStagingDirectory(installDirectory);
            string helper = Path.Combine(
                stagingDirectory,
                ".IPbind-update-helper-" + Guid.NewGuid().ToString("N") + ".exe");
            try
            {
                PrivateFile.CopyExecutable(Application.ExecutablePath, helper);

                ProcessStartInfo start = new ProcessStartInfo();
                start.FileName = helper;
                start.Arguments = "--apply-installer-update " + QuoteArgument(pending)
                    + " " + QuoteArgument(installDirectory) + " "
                    + QuoteArgument(expectedHash) + " "
                    + Process.GetCurrentProcess().Id.ToString(
                        System.Globalization.CultureInfo.InvariantCulture);
                start.CreateNoWindow = true;
                start.UseShellExecute = false;
                if (Process.Start(start) == null)
                    throw new InvalidOperationException("Could not start the update helper.");
            }
            catch
            {
                try { File.Delete(helper); } catch { }
                try { File.Delete(pending); } catch { }
                throw;
            }
        }

        static Form CreateFinishingUpdateForm()
        {
            Form form = new Form();
            form.Text = BuildInfo.AppName;
            form.FormBorderStyle = FormBorderStyle.FixedDialog;
            form.StartPosition = FormStartPosition.CenterScreen;
            form.ControlBox = false;
            form.MaximizeBox = false;
            form.MinimizeBox = false;
            form.ShowInTaskbar = true;
            form.ClientSize = new System.Drawing.Size(360, 72);
            if (WindowTheme.IsAppDark())
            {
                form.BackColor = System.Drawing.Color.FromArgb(32, 32, 32);
                form.ForeColor = System.Drawing.Color.FromArgb(230, 230, 230);
                form.HandleCreated += delegate { WindowTheme.ApplyTitleBar(form, true); };
            }
            Label label = new Label();
            label.Text = "Finishing the IPbind update...";
            label.AutoSize = false;
            label.Dock = DockStyle.Fill;
            label.TextAlign = System.Drawing.ContentAlignment.MiddleCenter;
            form.Controls.Add(label);
            return form;
        }

        // Called on startup when this install still has an older Inno
        // uninstaller (no /IPBINDPROMPT). Downloads this build's installer
        // and lets a helper run it silently after this process exits.
        // Returns true when the helper was started and Main should return.
        // Test seam: replaces the installer download in TryStartUninstallerRefresh.
        internal delegate string InstallerDownloader(
            string version, string installDirectory, out string expectedHash);
        internal static InstallerDownloader RefreshDownloader { get; set; }

        // Test seam: the settings folder (%APPDATA%\<AppName>) the refresh reads
        // update-check.txt from and writes its failure marker to.
        internal static string SettingsDirOverride { get; set; }

        static string SettingsDir
        {
            get
            {
                if (!string.IsNullOrEmpty(SettingsDirOverride)) return SettingsDirOverride;
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    BuildInfo.AppName);
            }
        }

        // 2.3.157 (gilfoyle M1). 2.3.156 wrote this marker on ANY failed refresh,
        // so one offline first launch (proxy, captive portal, GitHub outage,
        // timeout, 5xx) skipped the repair for that version forever, and prod
        // would have inherited that at promotion. Now:
        //  - RefreshFailedFileName holds the version whose installer is not
        //    there (HTTP 404; the Beta's moving "beta" tag no longer has this
        //    version). Only that stops retries for the version.
        //  - RefreshRetryFileName holds "<version>|<UTC time>|<failures>" (2.3.158
        //    adds the count; older stamps count as 1) of the last other failure, so
        //    a launch within the backoff of it skips the attempt (no window flash and
        //    no GitHub request on every launch) and any later launch tries again.
        //    The backoff is RefreshRetryBackoff, longer after repeated failures.
        public const string RefreshFailedFileName = "uninstaller-refresh-failed.txt";
        public const string RefreshRetryFileName = "uninstaller-refresh-retry.txt";
        internal static TimeSpan RefreshRetryBackoff = TimeSpan.FromHours(1);

        // True when the exception (or anything it wraps) is an HTTP 404.
        internal static bool IsNotFoundFailure(Exception exception)
        {
            Exception current = exception;
            for (int depth = 0; current != null && depth < 12; depth++)
            {
                DownloadStatusException status = current as DownloadStatusException;
                if (status != null && status.StatusCode == HttpStatusCode.NotFound)
                    return true;
                current = current.InnerException;
            }
            return false;
        }

        // True when a transient failure for this version was recorded less than
        // RefreshRetryBackoff ago. A stamp in the future (clock change) or for
        // another version does not count.
        internal static bool RefreshRetryIsBackedOff(string retryFile, DateTime utcNow)
        {
            DateTime when;
            int failures;
            if (!TryReadRefreshRetry(retryFile, out when, out failures)) return false;
            TimeSpan age = utcNow - when;
            return age >= TimeSpan.Zero && age < RefreshBackoffFor(failures);
        }

        // 2.3.158: the wait grows with repeated failures for the same version (still
        // retried, just less often): base for 1-2 failures, 6x for 3-4, 24x from 5.
        internal static TimeSpan RefreshBackoffFor(int failures)
        {
            if (failures >= 5) return TimeSpan.FromTicks(RefreshRetryBackoff.Ticks * 24);
            if (failures >= 3) return TimeSpan.FromTicks(RefreshRetryBackoff.Ticks * 6);
            return RefreshRetryBackoff;
        }

        // Stamp: "<version>|<UTC o-format>" or "<version>|<UTC>|<failures>" (2.3.158).
        // Another version's, a garbled or a missing stamp reads as "no stamp".
        static bool TryReadRefreshRetry(string retryFile, out DateTime when, out int failures)
        {
            when = DateTime.MinValue;
            failures = 1;
            try
            {
                if (!SettingsStore.Exists(retryFile)) return false;
                string[] parts = SettingsStore.ReadAllText(retryFile).Trim().Split('|');
                if ((parts.Length != 2 && parts.Length != 3)
                    || !string.Equals(parts[0], BuildInfo.Version, StringComparison.Ordinal))
                    return false;
                if (!DateTime.TryParse(parts[1], CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out when))
                    return false;
                int n;
                if (parts.Length == 3 && int.TryParse(parts[2], NumberStyles.None,
                    CultureInfo.InvariantCulture, out n) && n >= 1)
                    failures = n;
                return true;
            }
            catch { return false; }
        }

        // update-check.txt is written by the installer: "auto" (default) or
        // "manual". Only an explicit "manual" turns off the launch check; a
        // missing or unreadable file keeps automatic checks, so portable copies
        // behave as before. Manual checks from About always work.
        public static bool LaunchCheckEnabled(string updateCheckFile)
        {
            try
            {
                if (!SettingsStore.Exists(updateCheckFile)) return true;
                string mode = SettingsStore.ReadAllText(updateCheckFile).Trim();
                return !string.Equals(mode, "manual", StringComparison.OrdinalIgnoreCase);
            }
            catch { return true; }
        }

        // 2.3.158 (gilfoyle N1): the first-launch repair runs before the main window,
        // and the shared HttpClient allows 15 minutes (right for a user-chosen
        // update download). A proxy or captive portal that accepts the connection and
        // then goes silent could therefore freeze a launch for 15 minutes, once an
        // hour, forever. The repair alone gets its own limits. A timeout is an
        // ordinary transient failure: retry stamp, backoff, retried later. The
        // normal update download does not use them and keeps the 15 minute client
        // timeout.
        // 2.3.159 (gilfoyle N4): 2.3.158's single 30 s limit covered the whole
        // download, so a slow but working link (under about 75 KB/s) could never
        // finish the repair. Now RefreshDownloadTimeout (30 s) is a STALL limit: it
        // restarts whenever bytes arrive (RefreshWatch.Touch), so a stalled server is
        // still cut off in about 30 s, and RefreshTotalTimeout is the hard cap on the
        // whole attempt (a link that trickles forever must still end).
        // 2.3.160 (gilfoyle N7): the cap is 2 minutes, not 5. The "Finishing update"
        // window has no buttons, so the cap is how long a trickling link can hold
        // the launch.
        internal static TimeSpan RefreshDownloadTimeout = TimeSpan.FromSeconds(30);
        internal static TimeSpan RefreshTotalTimeout = TimeSpan.FromMinutes(2);

        // Time since the repair started and since it last made progress (response
        // headers, a checksum read, or bytes of the installer). Touch is called by
        // the worker; the UI thread's wait loop reads it. A Stopwatch, not
        // DateTime.UtcNow (2.3.160, gilfoyle N7), so moving the system clock back
        // cannot pause the stall limit or the cap.
        internal sealed class RefreshWatch
        {
            readonly Stopwatch clock = Stopwatch.StartNew();
            long lastTicks; // clock ticks (TimeSpan) at the last progress; 0 = start

            public void Touch()
            {
                System.Threading.Interlocked.Exchange(ref lastTicks, clock.Elapsed.Ticks);
            }

            public TimeSpan Elapsed
            {
                get { return clock.Elapsed; }
            }

            public TimeSpan SinceProgress
            {
                get
                {
                    return clock.Elapsed
                        - TimeSpan.FromTicks(System.Threading.Interlocked.Read(ref lastTicks));
                }
            }
        }

        // Runs the repair download on a worker thread and waits for it, keeping the
        // status window repainted: it gives up when there has been no progress for
        // RefreshDownloadTimeout, or after RefreshTotalTimeout in all. The worker
        // is cancelled on timeout and a late result is deleted. The original
        // exception (for example a 404 DownloadStatusException) is rethrown as is.
        internal static string DownloadForRefresh(
            string directory, out string expectedHash)
        {
            // Not disposed on the timeout path: the abandoned worker may still touch
            // its token, and a CancellationTokenSource holds no handle until asked.
            CancellationTokenSource cancel = new CancellationTokenSource();
            CancellationToken token = cancel.Token;
            RefreshWatch watch = new RefreshWatch();
            string hashResult = "";
            string version = BuildInfo.Version;
            System.Threading.Tasks.Task<string> work = System.Threading.Tasks.Task.Factory.StartNew(
                delegate
                {
                    string hash;
                    string file = RefreshDownloader != null
                        ? RefreshDownloader(version, directory, out hash)
                        : DownloadVerifiedInstaller(version, directory, out hash, token, watch);
                    hashResult = hash;
                    return file;
                },
                CancellationToken.None,
                System.Threading.Tasks.TaskCreationOptions.LongRunning,
                System.Threading.Tasks.TaskScheduler.Default);

            bool capped = false;
            WaitHandle done = ((IAsyncResult)work).AsyncWaitHandle;
            while (!done.WaitOne(100))
            {
                try { Application.DoEvents(); } catch { }
                if (watch.Elapsed >= RefreshTotalTimeout) { capped = true; break; }
                if (watch.SinceProgress >= RefreshDownloadTimeout) break;
            }
            if (!work.IsCompleted)
            {
                cancel.Cancel();
                work.ContinueWith(delegate(System.Threading.Tasks.Task<string> late)
                {
                    if (late.Status == System.Threading.Tasks.TaskStatus.RanToCompletion)
                    {
                        try { File.Delete(late.Result); } catch { }
                    }
                    else
                    {
                        Exception ignored = late.Exception;
                    }
                });
                throw new TimeoutException(capped
                    ? string.Format(CultureInfo.InvariantCulture,
                        "The uninstaller repair download did not finish within {0} seconds.",
                        (int)RefreshTotalTimeout.TotalSeconds)
                    : string.Format(CultureInfo.InvariantCulture,
                        "The uninstaller repair download made no progress for {0} seconds.",
                        (int)RefreshDownloadTimeout.TotalSeconds));
            }
            string pending = work.GetAwaiter().GetResult();
            expectedHash = hashResult;
            cancel.Dispose();
            return pending;
        }

        public static bool TryStartUninstallerRefresh()
        {
            string directory;
            try
            {
                string exe = ResolveInstalledExe();
                directory = Path.GetDirectoryName(exe);
            }
            catch
            {
                return false;
            }
            if (string.IsNullOrEmpty(directory) || !UninstallerNeedsRefresh(directory))
                return false;

            // 2.3.156 (gilfoyle M2): the privacy page promises no network calls on
            // its own when the launch check is off, so the refresh download obeys
            // that setting too. The old uninstaller still works, and the next
            // in-app update (which runs the full installer) replaces it anyway.
            string settings = SettingsDir;
            if (!LaunchCheckEnabled(Path.Combine(settings, "update-check.txt")))
            {
                DebugLog.Info("uninstaller refresh skipped: update checks at launch are off");
                return false;
            }
            string failedFile = Path.Combine(settings, RefreshFailedFileName);
            string retryFile = Path.Combine(settings, RefreshRetryFileName);
            try
            {
                if (SettingsStore.Exists(failedFile)
                    && string.Equals(SettingsStore.ReadAllText(failedFile).Trim(), BuildInfo.Version, StringComparison.Ordinal))
                {
                    DebugLog.Info("uninstaller refresh skipped: the installer for " + BuildInfo.Version + " was not found");
                    return false;
                }
            }
            catch { }
            if (RefreshRetryIsBackedOff(retryFile, DateTime.UtcNow))
            {
                DebugLog.Info("uninstaller refresh skipped: the last attempt for " + BuildInfo.Version + " failed less than an hour ago");
                return false;
            }

            Form status = null;
            try
            {
                try
                {
                    status = CreateFinishingUpdateForm();
                    status.Show();
                    Application.DoEvents();
                }
                catch
                {
                    status = null;
                }

                string expectedHash;
                string pending = DownloadForRefresh(directory, out expectedHash);
                StartInstallerHelper(pending, directory, expectedHash);
                DebugLog.Info(
                    "uninstaller refresh helper started version=" + BuildInfo.Version);
                return true;
            }
            catch (Exception ex)
            {
                // Not fatal: the app starts normally. Only a 404 is final for this
                // version; anything else (offline, proxy, captive portal, timeout,
                // GitHub 5xx) is retried at a later launch after the backoff.
                DebugLog.Warn("uninstaller refresh failed, starting normally: " + MostSpecificMessage(ex));
                try
                {
                    SettingsStore.EnsureDirectory(settings);
                    if (IsNotFoundFailure(ex))
                        SettingsStore.WriteAllText(failedFile, BuildInfo.Version);
                    else
                    {
                        DateTime previousWhen;
                        int failures;
                        if (!TryReadRefreshRetry(retryFile, out previousWhen, out failures))
                            failures = 0;
                        SettingsStore.WriteAllText(retryFile, BuildInfo.Version + "|"
                            + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture)
                            + "|" + (failures + 1).ToString(CultureInfo.InvariantCulture));
                    }
                }
                catch { }
                return false;
            }
            finally
            {
                if (status != null)
                {
                    try { status.Close(); } catch { }
                    try { status.Dispose(); } catch { }
                }
            }
        }

        public static void DownloadAndRestart()
        {
            string exe = ResolveInstalledExe();
            string directory = Path.GetDirectoryName(exe);
            if (string.IsNullOrEmpty(directory))
                throw new InvalidOperationException("Could not resolve the install directory.");
            Directory.CreateDirectory(directory);

            if (IsInstallerManaged(directory))
            {
                string version = ReadReleaseVersion();
                string installerHash;
                string installerPending = DownloadVerifiedInstaller(
                    version, directory, out installerHash);
                StartInstallerHelper(installerPending, directory, installerHash);
                return;
            }

            string expectedHash;
            string pending = DownloadVerifiedExe(directory, out expectedHash);
            string stagingDirectory = ChooseStagingDirectory(directory);
            string helper = Path.Combine(
                stagingDirectory,
                ".IPbind-update-helper-" + Guid.NewGuid().ToString("N") + ".exe");
            try
            {
                PrivateFile.CopyExecutable(Application.ExecutablePath, helper);

                ProcessStartInfo start = new ProcessStartInfo();
                start.FileName = helper;
                start.Arguments = "--apply-update " + QuoteArgument(pending) + " " +
                    QuoteArgument(exe) + " " + QuoteArgument(expectedHash) + " " +
                    Process.GetCurrentProcess().Id.ToString(
                        System.Globalization.CultureInfo.InvariantCulture);
                start.CreateNoWindow = true;
                start.UseShellExecute = false;
                if (Process.Start(start) == null)
                    throw new InvalidOperationException("Could not start the update helper.");
            }
            catch
            {
                try { File.Delete(helper); } catch { }
                try { File.Delete(pending); } catch { }
                throw;
            }
        }
    }

    static class WindowTheme
    {
        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        public static extern int SetWindowTheme(IntPtr hWnd, string subApp, string subId);

        // uxtheme ordinal 135 (Win10 1903+): 0=Default, 1=AllowDark, 2=ForceDark.
        [DllImport("uxtheme.dll", EntryPoint = "#135")]
        static extern int SetPreferredAppMode(int mode);

        // uxtheme ordinal 133 (Win10 1809+).
        [DllImport("uxtheme.dll", EntryPoint = "#133")]
        static extern int AllowDarkModeForWindow(IntPtr hWnd, int allow);

        [DllImport("user32.dll")]
        static extern bool GetComboBoxInfo(IntPtr hwndCombo, ref ComboBoxInfo info);

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left, Top, Right, Bottom;
            public Rectangle ToRectangle()
            {
                return Rectangle.FromLTRB(Left, Top, Right, Bottom);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct ComboBoxInfo
        {
            public int cbSize;
            public RECT rcItem;
            public RECT rcButton;
            public int stateButton;
            public IntPtr hwndCombo;
            public IntPtr hwndItem;
            public IntPtr hwndList;
        }

        public static bool IsAppDark()
        {
            try
            {
                object v = Microsoft.Win32.Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "AppsUseLightTheme", 1);
                if (v is int) return ((int)v) == 0;   // 0 = dark, 1 = light
            }
            catch { }
            return false;
        }

        // Call once before any window is created so combo lists and other
        // common-controls popups can use DarkMode_CFD / DarkMode_Explorer.
        public static void ApplyPreferredAppMode()
        {
            try { SetPreferredAppMode(IsAppDark() ? 2 : 0); } catch { }   // ForceDark or Default
        }

        // Every DWM title bar call goes through here. Windows cannot read caption
        // colors back, so TitleBarTest swaps in a recorder.
        internal static Func<IntPtr, int, int, int> SetWindowAttribute = delegate (IntPtr hwnd, int attr, int value)
        {
            return DwmSetWindowAttribute(hwnd, attr, ref value, 4);
        };

        const int DwmColorDefault = unchecked((int)0xFFFFFFFF);
        static readonly Color CaptionText = Color.FromArgb(230, 230, 230);
        static readonly Dictionary<Form, bool> titleBarDark = new Dictionary<Form, bool>();

        // Tint a form's non-client title bar after its handle has been created.
        // Immersive dark mode alone lets Windows pick the ACTIVE caption color (its
        // own dark shade, or the accent color when "Show accent color on title bars"
        // is on), so the caption only matched the form when inactive. With dark on,
        // the caption and border (DWMWA_CAPTION_COLOR 35, DWMWA_BORDER_COLOR 34) are
        // the form's BackColor and the text (DWMWA_TEXT_COLOR 36) is light, in both
        // states. They follow later BackColor changes. Builds before Windows 11 ignore
        // 34-36 and keep the immersive dark caption.
        public static void ApplyTitleBar(Form form, bool dark)
        {
            try
            {
                int on = dark ? 1 : 0;
                // attribute 20 = DWMWA_USE_IMMERSIVE_DARK_MODE (Win10 2004+/Win11);
                // older builds used 19, so fall back to it.
                if (SetWindowAttribute(form.Handle, 20, on) != 0)
                    SetWindowAttribute(form.Handle, 19, on);
                if (!titleBarDark.ContainsKey(form))
                {
                    form.BackColorChanged += TitleBarBackColorChanged;
                    form.Disposed += TitleBarFormDisposed;
                }
                titleBarDark[form] = dark;
                ApplyTitleBarColors(form, dark);
            }
            catch { }
        }

        static void ApplyTitleBarColors(Form form, bool dark)
        {
            if (!form.IsHandleCreated) return;
            int caption = dark ? ColorRef(form.BackColor) : DwmColorDefault;
            SetWindowAttribute(form.Handle, 35, caption);
            SetWindowAttribute(form.Handle, 34, caption);
            SetWindowAttribute(form.Handle, 36, dark ? ColorRef(CaptionText) : DwmColorDefault);
        }

        static void TitleBarBackColorChanged(object sender, EventArgs e)
        {
            Form form = sender as Form;
            bool dark;
            if (form == null || !titleBarDark.TryGetValue(form, out dark)) return;
            try { ApplyTitleBarColors(form, dark); } catch { }
        }

        static void TitleBarFormDisposed(object sender, EventArgs e)
        {
            Form form = sender as Form;
            if (form != null) titleBarDark.Remove(form);
        }

        static int ColorRef(Color c) { return c.R | (c.G << 8) | (c.B << 16); }

        public static bool TryGetComboBoxInfo(IntPtr hwnd, out ComboBoxInfo info)
        {
            info = new ComboBoxInfo();
            info.cbSize = Marshal.SizeOf(typeof(ComboBoxInfo));
            try { return hwnd != IntPtr.Zero && GetComboBoxInfo(hwnd, ref info); }
            catch { return false; }
        }

        // DarkMode_Explorer does not style combo chrome (field, drop arrow, list).
        // DarkMode_CFD does, on the combo HWND and on its dropdown list HWND.
        public static void ApplyCombo(ComboBox box, bool dark)
        {
            if (box == null || !box.IsHandleCreated) return;
            try { AllowDarkModeForWindow(box.Handle, dark ? 1 : 0); } catch { }
            try { SetWindowTheme(box.Handle, dark ? "DarkMode_CFD" : null, null); } catch { }
            ComboBoxInfo info;
            if (!TryGetComboBoxInfo(box.Handle, out info)) return;
            if (info.hwndItem != IntPtr.Zero)
            {
                try { AllowDarkModeForWindow(info.hwndItem, dark ? 1 : 0); } catch { }
                try { SetWindowTheme(info.hwndItem, dark ? "DarkMode_CFD" : null, null); } catch { }
            }
            if (info.hwndList != IntPtr.Zero)
            {
                try { AllowDarkModeForWindow(info.hwndList, dark ? 1 : 0); } catch { }
                try { SetWindowTheme(info.hwndList, dark ? "DarkMode_CFD" : null, null); } catch { }
            }
        }
    }

    // Main-window dropdown (LAN interface and "Use gateway on"). Owner-draw
    // keeps the closed field free of the system-blue focus highlight. In dark
    // mode the OS still paints a white field and arrow (especially when the
    // box is empty and DrawItem never runs), so we theme with DarkMode_CFD and
    // overpaint the closed chrome ourselves. Layout is unchanged.
    sealed class ThemedComboBox : ComboBox
    {
        const int WM_PAINT = 0x000F;
        const int WM_ERASEBKGND = 0x0014;
        const int WM_PRINTCLIENT = 0x0318;

        [StructLayout(LayoutKind.Sequential)]
        struct PAINTSTRUCT
        {
            public IntPtr hdc;
            public int fErase;
            public int left, top, right, bottom;
            public int fRestore;
            public int fIncUpdate;
            public int r0, r1, r2, r3, r4, r5, r6, r7;
        }

        [DllImport("user32.dll")]
        static extern IntPtr BeginPaint(IntPtr hWnd, ref PAINTSTRUCT lpPaint);
        [DllImport("user32.dll")]
        static extern bool EndPaint(IntPtr hWnd, ref PAINTSTRUCT lpPaint);

        public bool UseDarkChrome;
        public int DebugPaintCount;

        public ThemedComboBox()
        {
            DrawMode = DrawMode.OwnerDrawFixed;
            DropDownStyle = ComboBoxStyle.DropDownList;
        }

        public void ApplyDark(bool dark)
        {
            UseDarkChrome = dark;
            if (dark) FlatStyle = FlatStyle.Standard;
            if (IsHandleCreated) WindowTheme.ApplyCombo(this, dark);
            Invalidate();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (UseDarkChrome) WindowTheme.ApplyCombo(this, true);
        }

        protected override void OnDropDown(EventArgs e)
        {
            if (UseDarkChrome) WindowTheme.ApplyCombo(this, true);
            base.OnDropDown(e);
        }

        protected override void OnDropDownClosed(EventArgs e)
        {
            base.OnDropDownClosed(e);
            Invalidate();
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            if (UseDarkChrome) WindowTheme.ApplyCombo(this, true);
            Invalidate();
        }

        // Dark closed chrome must be painted once, on the WM_PAINT DC.
        // The 2.3.136 path called base.WndProc (system paints the light/hot
        // chrome, then EndPaint) and then overpainted with Graphics.FromHwnd
        // after EndPaint. A focused DropDownList is also repainted on
        // mouse-move hot-track, so that two-pass paint flashed continuously
        // and FromHwnd-after-EndPaint could invalidate and loop.
        protected override void WndProc(ref Message m)
        {
            if (UseDarkChrome && m.Msg == WM_ERASEBKGND)
            {
                m.Result = (IntPtr)1;
                return;
            }
            if (UseDarkChrome && m.Msg == WM_PAINT)
            {
                DebugPaintCount++;
                PAINTSTRUCT ps = new PAINTSTRUCT();
                IntPtr hdc = BeginPaint(Handle, ref ps);
                try
                {
                    if (hdc != IntPtr.Zero)
                    {
                        using (Graphics g = Graphics.FromHdc(hdc))
                            DrawClosedChrome(g);
                    }
                }
                finally
                {
                    EndPaint(Handle, ref ps);
                }
                return;
            }
            if (UseDarkChrome && m.Msg == WM_PRINTCLIENT && m.WParam != IntPtr.Zero)
            {
                DebugPaintCount++;
                using (Graphics g = Graphics.FromHdc(m.WParam))
                    DrawClosedChrome(g);
                return;
            }
            base.WndProc(ref m);
        }

        void DrawClosedChrome(Graphics dest)
        {
            if (!IsHandleCreated) return;
            Rectangle client = ClientRectangle;
            if (client.Width <= 0 || client.Height <= 0) return;
            try
            {
                using (Bitmap bmp = new Bitmap(client.Width, client.Height))
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(BackColor);
                    WindowTheme.ComboBoxInfo info;
                    bool have = WindowTheme.TryGetComboBoxInfo(Handle, out info);
                    Color field = BackColor;
                    Color border = Color.FromArgb(80, 80, 80);
                    Color fore = Enabled ? ForeColor : Color.FromArgb(150, 150, 150);

                    using (SolidBrush brush = new SolidBrush(field))
                    {
                        g.FillRectangle(brush, client);
                        if (have)
                        {
                            Rectangle button = info.rcButton.ToRectangle();
                            if (button.Width <= 0)
                                button = new Rectangle(
                                    client.Right - Math.Max(16, client.Height),
                                    client.Top, Math.Max(16, client.Height), client.Height);
                            g.FillRectangle(brush, button);
                            DrawChevron(g, button, fore);
                        }
                    }

                    using (Pen pen = new Pen(border))
                        g.DrawRectangle(pen, client.X, client.Y, client.Width - 1, client.Height - 1);

                    string text = Text;
                    if (string.IsNullOrEmpty(text) && SelectedIndex >= 0 && SelectedIndex < Items.Count)
                        text = Items[SelectedIndex].ToString();
                    Rectangle item = have ? info.rcItem.ToRectangle() : client;
                    int pad = Math.Max(3, (int)Math.Round(3 * g.DpiX / 96f));
                    Rectangle textBounds = new Rectangle(
                        item.X + pad, item.Y,
                        Math.Max(0, item.Width - pad * 2), item.Height);
                    if (!string.IsNullOrEmpty(text) && textBounds.Width > 0)
                    {
                        TextRenderer.DrawText(
                            g, text, Font, textBounds, fore,
                            TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                            TextFormatFlags.NoPadding);
                    }
                    dest.DrawImageUnscaled(bmp, 0, 0);
                }
            }
            catch { }
        }

        static void DrawChevron(Graphics g, Rectangle button, Color color)
        {
            if (button.Width <= 0 || button.Height <= 0) return;
            int cx = button.X + button.Width / 2;
            int cy = button.Y + button.Height / 2;
            int w = Math.Max(3, button.Height / 5);
            int h = Math.Max(2, button.Height / 7);
            Point[] pts = new Point[]
            {
                new Point(cx - w, cy - h / 2),
                new Point(cx + w, cy - h / 2),
                new Point(cx, cy + h + h / 2)
            };
            SmoothingMode old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (SolidBrush brush = new SolidBrush(color))
                g.FillPolygon(brush, pts);
            g.SmoothingMode = old;
        }
    }

    // Native sizing for the per-monitor dialogs (About, setup reminder). WinForms on
    // .NET Framework turns a client size into a window size with AdjustWindowRectEx,
    // which uses the frame metrics of the system DPI, not the window's own DPI, and it
    // reads screens through a cache. On a monitor whose scale differs from the system
    // scale that gives the wrong window size. These helpers size, place and measure
    // the window in physical pixels for the DPI the window really has.
    static class DpiWindow
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public int dwFlags; }

        [StructLayout(LayoutKind.Sequential)]
        struct POINT { public int X, Y; }

        const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
        const uint SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010;
        const int MONITOR_DEFAULTTONEAREST = 2;

        [DllImport("user32.dll")] static extern int GetDpiForWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern int GetDpiForSystem();
        [DllImport("user32.dll")] static extern bool AdjustWindowRectExForDpi(ref RECT rect, int style, bool menu, int exStyle, int dpi);
        [DllImport("user32.dll")] static extern bool AdjustWindowRectEx(ref RECT rect, int style, bool menu, int exStyle);
        [DllImport("user32.dll", EntryPoint = "GetWindowLong")] static extern int GetWindowLong32(IntPtr hwnd, int index);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromRect(ref RECT rect, int flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd, out RECT rect);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hwnd, ref POINT point);
        [DllImport("user32.dll")] static extern IntPtr GetWindowDpiAwarenessContext(IntPtr hwnd);
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

        public static readonly IntPtr PerMonitorV2 = new IntPtr(-4);

        // Runs native calls in the window's own DPI context so no coordinate
        // virtualization happens, whatever context the calling thread is in.
        static IntPtr Enter(IntPtr hwnd)
        {
            try
            {
                IntPtr ctx = hwnd != IntPtr.Zero ? GetWindowDpiAwarenessContext(hwnd) : PerMonitorV2;
                if (ctx == IntPtr.Zero) ctx = PerMonitorV2;
                return SetThreadDpiAwarenessContext(ctx);
            }
            catch { return IntPtr.Zero; }
        }

        static void Leave(IntPtr previous)
        {
            if (previous == IntPtr.Zero) return;
            try { SetThreadDpiAwarenessContext(previous); } catch { }
        }

        public static int WindowDpi(IntPtr hwnd)
        {
            try { return hwnd != IntPtr.Zero ? GetDpiForWindow(hwnd) : 0; }
            catch { return 0; }
        }

        public static int SystemDpi()
        {
            try { int dpi = GetDpiForSystem(); if (dpi > 0) return dpi; }
            catch { }
            try { using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) return (int)Math.Round(g.DpiX); }
            catch { return 96; }
        }

        // Window size for a client size, using the frame metrics of the given DPI.
        public static Size WindowSizeFor(IntPtr hwnd, Size client, int dpi)
        {
            RECT r = new RECT();
            r.Right = client.Width;
            r.Bottom = client.Height;
            int style = GetWindowLong32(hwnd, GWL_STYLE);
            int ex = GetWindowLong32(hwnd, GWL_EXSTYLE);
            bool ok = false;
            try { if (dpi > 0) ok = AdjustWindowRectExForDpi(ref r, style, false, ex, dpi); }
            catch { ok = false; }
            if (!ok)
            {
                r = new RECT();
                r.Right = client.Width;
                r.Bottom = client.Height;
                AdjustWindowRectEx(ref r, style, false, ex);
            }
            return new Size(r.Right - r.Left, r.Bottom - r.Top);
        }

        public static Rectangle WorkAreaFor(IntPtr hwnd, Rectangle bounds)
        {
            IntPtr prev = Enter(hwnd);
            try
            {
                RECT r = new RECT();
                r.Left = bounds.Left; r.Top = bounds.Top; r.Right = bounds.Right; r.Bottom = bounds.Bottom;
                IntPtr mon = MonitorFromRect(ref r, MONITOR_DEFAULTTONEAREST);
                MONITORINFO info = new MONITORINFO();
                info.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
                if (mon != IntPtr.Zero && GetMonitorInfo(mon, ref info))
                    return Rectangle.FromLTRB(info.rcWork.Left, info.rcWork.Top, info.rcWork.Right, info.rcWork.Bottom);
            }
            catch { }
            finally { Leave(prev); }
            return Screen.PrimaryScreen.WorkingArea;
        }

        public static Rectangle Bounds(IntPtr hwnd)
        {
            IntPtr prev = Enter(hwnd);
            try
            {
                RECT r;
                if (GetWindowRect(hwnd, out r)) return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
            }
            catch { }
            finally { Leave(prev); }
            return Rectangle.Empty;
        }

        // Client rectangle in screen pixels.
        public static Rectangle ClientBounds(IntPtr hwnd)
        {
            IntPtr prev = Enter(hwnd);
            try
            {
                RECT r;
                if (!GetClientRect(hwnd, out r)) return Rectangle.Empty;
                POINT p = new POINT();
                ClientToScreen(hwnd, ref p);
                return new Rectangle(p.X, p.Y, r.Right - r.Left, r.Bottom - r.Top);
            }
            catch { return Rectangle.Empty; }
            finally { Leave(prev); }
        }

        public static void SetBounds(IntPtr hwnd, Rectangle bounds)
        {
            IntPtr prev = Enter(hwnd);
            try { SetWindowPos(hwnd, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height, SWP_NOZORDER | SWP_NOACTIVATE); }
            catch { }
            finally { Leave(prev); }
        }

        // Keep the whole window, title bar first, inside one work area.
        public static Rectangle Clamp(Rectangle window, Rectangle work)
        {
            int x = window.X, y = window.Y;
            if (x + window.Width > work.Right) x = work.Right - window.Width;
            if (y + window.Height > work.Bottom) y = work.Bottom - window.Height;
            if (x < work.Left) x = work.Left;
            if (y < work.Top) y = work.Top;
            return new Rectangle(x, y, window.Width, window.Height);
        }

        // Use around paint, layout, and WndProc so a PMv2 dialog inside a
        // system-aware process is not coordinate-virtualized to the system DPI.
        public static IntPtr EnterContext(IntPtr hwnd)
        {
            return hwnd == IntPtr.Zero ? IntPtr.Zero : Enter(hwnd);
        }

        public static void LeaveContext(IntPtr previous)
        {
            Leave(previous);
        }

        public static Size ClientPixelSize(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return Size.Empty;
            IntPtr prev = Enter(hwnd);
            try
            {
                RECT r;
                if (GetClientRect(hwnd, out r)) return new Size(r.Right - r.Left, r.Bottom - r.Top);
            }
            catch { }
            finally { Leave(prev); }
            return Size.Empty;
        }
    }

    // Base for the About and setup-reminder dialogs. The handle is created Per-Monitor
    // V2 (IPbind itself stays system-DPI aware), the content is laid out in code at
    // scale sc, and the window is sized natively so that its client area is exactly
    // the laid-out content at the DPI the window really has. On WM_DPICHANGED the
    // content is laid out at the new scale first, then the window is moved to the
    // top-left of the suggested rectangle with a size computed for the new DPI, in a
    // single SetWindowPos (no intermediate resize at the old position, which could
    // flip the window back to the other monitor).
    abstract class PerMonitorDialog : Form
    {
        const int WM_DPICHANGED = 0x02E0;
        const int WM_ENTERSIZEMOVE = 0x0231;
        const int WM_EXITSIZEMOVE = 0x0232;
        const int WM_GETDPISCALEDSIZE = 0x02E4;

        protected float sc = 1f;
        bool followSystemScale;
        Size layoutClient;
        bool deferResize;
        bool dpiChanging;
        bool inSizeMove;
        Rectangle layoutWork = Rectangle.Empty;
        Rectangle layoutWorkUsed = Rectangle.Empty;
        int pendingDpi;
        Rectangle pendingRect;

        // Test and diagnostics hooks (read by the UI harness).
        public Size LayoutClientSize { get { return layoutClient; } }
        public float LayoutScale { get { return sc; } }
        public readonly List<string> DpiLog = new List<string>();
        // When set (Width and Height > 0), CurrentWorkArea uses this instead of
        // the real monitor, so a test can simulate a 4K screen vs a 1080p one.
        public Rectangle SimulatedWorkArea;

        public void RelayoutForTest()
        {
            LayoutContent();
            if (IsHandleCreated) EnsureClientMatchesLayout("test-relayout");
        }

        protected abstract void LayoutContent();

        // scale is MainForm's system-DPI scale in the app, or a test scale. Only a
        // real system scale follows the window's own DPI when it is first shown.
        protected void InitScale(float scale)
        {
            sc = scale > 0f ? scale : 1f;
            followSystemScale = Math.Abs(sc - DpiWindow.SystemDpi() / 96f) < 0.01f;
        }

        protected int U(int value) { return (int)Math.Round(value * sc); }

        static string regularFamily, semiboldFamily;

        // The mockups were drawn in Segoe UI Variable Text (Windows 11), which is
        // lighter and a little narrower than classic Segoe UI. Use it when it is
        // installed; Windows 10 falls back to Segoe UI. Weights follow the mockups:
        // 400 Regular, 600 the "... Semibold" family (Regular style), 700 Bold.
        // GDI's FontStyle.Bold is 700, which read much heavier than the 600 asked for.
        // px is already in device pixels (callers multiply by sc exactly once).
        protected static Font NewUiFont(float px, FontStyle style, bool semibold)
        {
            if (regularFamily == null)
            {
                bool variable = HasFamily("Segoe UI Variable Text") && HasFamily("Segoe UI Variable Text Semibold");
                regularFamily = variable ? "Segoe UI Variable Text" : "Segoe UI";
                semiboldFamily = variable ? "Segoe UI Variable Text Semibold"
                    : (HasFamily("Segoe UI Semibold") ? "Segoe UI Semibold" : null);
            }
            if (semibold && semiboldFamily != null)
                return new Font(semiboldFamily, px, style & ~FontStyle.Bold, GraphicsUnit.Pixel);
            if (semibold) style |= FontStyle.Bold;
            return new Font(regularFamily, px, style, GraphicsUnit.Pixel);
        }

        static bool HasFamily(string name)
        {
            try
            {
                using (Font f = new Font(name, 12f, FontStyle.Regular, GraphicsUnit.Pixel))
                    return string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        int CurrentDpi()
        {
            int dpi = IsHandleCreated ? DpiWindow.WindowDpi(Handle) : 0;
            return dpi > 0 ? dpi : DpiWindow.SystemDpi();
        }

        // Work area the layout must fit: the target monitor during a DPI change,
        // otherwise the monitor the window is on. A test can override the real
        // monitor with SimulatedWorkArea (for example a 4K screen on a 1080p runner).
        protected Rectangle CurrentWorkArea()
        {
            if (!layoutWork.IsEmpty) return layoutWork;
            return DestinationWorkArea(Rectangle.Empty);
        }

        // Prefer the test hook when it is set, so ApplyDpi / clamp / OnShown do
        // not fall back to the runner's real 1080p work area and wrongly widen
        // or clip a simulated 4K layout (CI dpirtrip on 2.3.140, SHA 73a4e91).
        Rectangle DestinationWorkArea(Rectangle suggested)
        {
            if (SimulatedWorkArea.Width > 0 && SimulatedWorkArea.Height > 0)
                return SimulatedWorkArea;
            if (IsHandleCreated)
            {
                Rectangle hint = suggested.IsEmpty ? DpiWindow.Bounds(Handle) : suggested;
                return DpiWindow.WorkAreaFor(Handle, hint);
            }
            return Screen.PrimaryScreen.WorkingArea;
        }

        // Frame size (window minus client) at the window's DPI.
        protected Size ChromeSize()
        {
            if (!IsHandleCreated)
                return new Size(SystemInformation.FixedFrameBorderSize.Width * 2,
                    SystemInformation.CaptionHeight + SystemInformation.FixedFrameBorderSize.Height * 2);
            Size client = new Size(200, 200);
            Size win = DpiWindow.WindowSizeFor(Handle, client, CurrentDpi());
            return new Size(Math.Max(0, win.Width - client.Width), Math.Max(0, win.Height - client.Height));
        }

        // Call at the end of LayoutContent instead of setting ClientSize.
        protected void SetLayoutClientSize(Size client)
        {
            layoutClient = client;
            layoutWorkUsed = CurrentWorkArea();
            if (!IsHandleCreated) { ClientSize = client; return; }
            if (deferResize) return;
            Size win = DpiWindow.WindowSizeFor(Handle, client, CurrentDpi());
            Rectangle b = DpiWindow.Bounds(Handle);
            DpiWindow.SetBounds(Handle, new Rectangle(b.X, b.Y, win.Width, win.Height));
        }

        protected void FitOnScreen()
        {
            if (!IsHandleCreated) return;
            Rectangle b = DpiWindow.Bounds(Handle);
            Rectangle work = DestinationWorkArea(b);
            Rectangle fit = DpiWindow.Clamp(b, work);
            if (fit != b) DpiWindow.SetBounds(Handle, fit);
        }

        protected override void CreateHandle()
        {
            IntPtr previous = IntPtr.Zero;
            bool changed = false;
            try
            {
                previous = SetThreadDpiAwarenessContext(DpiWindow.PerMonitorV2);
                changed = previous != IntPtr.Zero && previous != DpiWindow.PerMonitorV2;
            }
            catch { }
            try { base.CreateHandle(); }
            finally
            {
                if (changed)
                {
                    try { SetThreadDpiAwarenessContext(previous); } catch { }
                }
            }
        }

        [DllImport("user32.dll")]
        static extern IntPtr SetThreadDpiAwarenessContext(IntPtr value);

        protected override void OnShown(EventArgs e)
        {
            // Opened on a monitor whose scale is not the system scale (for example
            // IPbind sits on a 100% secondary while the main screen is 150%): no
            // WM_DPICHANGED arrives, so adopt the window's real DPI here.
            if (followSystemScale && IsHandleCreated)
            {
                int dpi = DpiWindow.WindowDpi(Handle);
                if (dpi > 0 && Math.Abs(dpi / 96f - sc) > 0.001f)
                {
                    Rectangle b = DpiWindow.Bounds(Handle);
                    Log("shown: window dpi " + dpi + " differs from scale " + sc);
                    ApplyDpi(dpi, b, false);
                }
            }
            if (IsHandleCreated && !dpiChanging)
            {
                // The first layout ran before the window existed, against the
                // primary screen's work area. If the dialog opened on a monitor
                // with a different work area, lay it out again for that one.
                Rectangle b = DpiWindow.Bounds(Handle);
                Rectangle work = DestinationWorkArea(b);
                if (!work.IsEmpty && work != layoutWorkUsed)
                {
                    Log("shown: work area " + work + " differs from layout work area " + layoutWorkUsed);
                    ApplyDpi((int)Math.Round(sc * 96f), b, true, true);
                }
            }
            base.OnShown(e);
            EnsureClientMatchesLayout("shown");
        }

        protected override void WndProc(ref Message m)
        {
            IntPtr prev = IsHandleCreated ? DpiWindow.EnterContext(Handle) : IntPtr.Zero;
            try
            {
                WndProcCore(ref m);
            }
            finally { DpiWindow.LeaveContext(prev); }
        }

        void WndProcCore(ref Message m)
        {
            if (m.Msg == WM_DPICHANGED)
            {
                int dpi = (int)(m.WParam.ToInt64() & 0xFFFF);
                Rectangle suggested = Rectangle.Empty;
                if (m.LParam != IntPtr.Zero)
                {
                    DpiWindow.RECT r = (DpiWindow.RECT)Marshal.PtrToStructure(m.LParam, typeof(DpiWindow.RECT));
                    suggested = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
                }
                if (suggested.IsEmpty && IsHandleCreated) suggested = DpiWindow.Bounds(Handle);
                Size oldSize = Size;
                int oldDpi = 0;
                try { oldDpi = DpiWindow.WindowDpi(Handle); } catch { }
                OnDpiMessage(dpi, suggested);
                DebugLog.Info("WM_DPICHANGED " + GetType().Name + " oldDpi=" + oldDpi + " newDpi=" + dpi
                    + " oldSize=" + oldSize + " newSize=" + Size + " suggested=" + suggested);
                m.Result = IntPtr.Zero;
                return;
            }
            if (m.Msg == WM_GETDPISCALEDSIZE && m.LParam != IntPtr.Zero && !dpiChanging)
            {
                // Sent just before WM_DPICHANGED. Lay out at the new scale now and
                // report the exact window size, so the rectangle Windows suggests
                // (and the one a drag in progress keeps using) already fits the
                // content instead of a linear guess from the old size.
                int dpi = (int)(m.WParam.ToInt64() & 0xFFFF);
                if (dpi > 0)
                {
                    SuspendLayout();
                    deferResize = true;
                    // This message arrives before the window moves, so the
                    // current work area is still the old monitor. Do not widen
                    // or tighten against that; ApplyDpi re-lays out against the
                    // destination work area once WM_DPICHANGED supplies it.
                    layoutWork = new Rectangle(0, 0, 16384, 16384);
                    try
                    {
                        sc = dpi / 96f;
                        LayoutContent();
                    }
                    finally
                    {
                        layoutWork = Rectangle.Empty;
                        deferResize = false;
                        ResumeLayout(false);
                    }
                    Size win = DpiWindow.WindowSizeFor(Handle, layoutClient, dpi);
                    Marshal.WriteInt32(m.LParam, 0, win.Width);
                    Marshal.WriteInt32(m.LParam, 4, win.Height);
                    Log("scaled-size dpi " + dpi + " -> " + win);
                    m.Result = (IntPtr)1;
                    return;
                }
            }
            if (m.Msg == WM_ENTERSIZEMOVE) inSizeMove = true;
            if (m.Msg == WM_EXITSIZEMOVE)
            {
                inSizeMove = false;
                base.WndProc(ref m);
                // After a drag, make sure the content scale matches the monitor
                // and the whole dialog, title bar included, is on that monitor.
                int dpi = DpiWindow.WindowDpi(Handle);
                if (dpi > 0 && Math.Abs(dpi / 96f - sc) > 0.001f)
                    ApplyDpi(dpi, DpiWindow.Bounds(Handle), true);
                EnsureClientMatchesLayout("exit-size-move");
                FitOnScreen();
                return;
            }
            base.WndProc(ref m);
        }

        void OnDpiMessage(int dpi, Rectangle suggested)
        {
            if (dpi <= 0) return;
            if (dpiChanging)
            {
                // A nested change (the window crossed back while we resized it):
                // remember the latest one and apply it after the current pass.
                pendingDpi = dpi;
                pendingRect = suggested;
                return;
            }
            ApplyDpi(dpi, suggested, !inSizeMove);
        }

        void ApplyDpi(int dpi, Rectangle suggested, bool clamp)
        {
            ApplyDpi(dpi, suggested, clamp, false);
        }

        void ApplyDpi(int dpi, Rectangle suggested, bool clamp, bool relayout)
        {
            dpiChanging = true;
            try
            {
                for (int pass = 0; pass < 4 && dpi > 0; pass++)
                {
                    pendingDpi = 0;
                    Log("dpi " + dpi + " suggested " + suggested + " clamp=" + clamp);
                    Rectangle work = DestinationWorkArea(suggested);
                    float newSc = dpi / 96f;
                    SuspendLayout();
                    deferResize = true;
                    layoutWork = work;
                    try
                    {
                        // Always re-lay out. WM_GETDPISCALEDSIZE may already have
                        // set sc and laid out against the old monitor's work area;
                        // skipping here left the popup far too wide after a
                        // 100% -> high-scale return trip (Andy's 2.3.139 catch).
                        sc = newSc;
                        LayoutContent();
                        relayout = false;
                    }
                    finally
                    {
                        deferResize = false;
                        layoutWork = Rectangle.Empty;
                        ResumeLayout(false);
                    }
                    int frameDpi = DpiWindow.WindowDpi(Handle);
                    if (frameDpi <= 0) frameDpi = dpi;
                    Size win = DpiWindow.WindowSizeFor(Handle, layoutClient, frameDpi);
                    Rectangle target = new Rectangle(suggested.X, suggested.Y, win.Width, win.Height);
                    if (clamp) target = DpiWindow.Clamp(target, work);
                    DpiWindow.SetBounds(Handle, target);
                    Log("placed " + DpiWindow.Bounds(Handle) + " client " + DpiWindow.ClientBounds(Handle).Size
                        + " layout " + layoutClient + " frameDpi " + frameDpi);
                    PerformLayout();
                    if (pendingDpi <= 0) break;
                    dpi = pendingDpi;
                    suggested = pendingRect;
                }
            }
            finally { dpiChanging = false; pendingDpi = 0; }
            Invalidate(true);
            if (IsHandleCreated)
                BeginInvoke((MethodInvoker)delegate { EnsureClientMatchesLayout("after-dpi"); });
        }

        // Safety net: if anything left the client area different from the laid-out
        // content (for example a frame size from the wrong DPI), resize to match.
        void EnsureClientMatchesLayout(string why)
        {
            if (!IsHandleCreated || IsDisposed || layoutClient.IsEmpty) return;
            Size client = DpiWindow.ClientBounds(Handle).Size;
            if (client == layoutClient) return;
            Rectangle b = DpiWindow.Bounds(Handle);
            Size win = new Size(b.Width + layoutClient.Width - client.Width, b.Height + layoutClient.Height - client.Height);
            Rectangle target = new Rectangle(b.X, b.Y, win.Width, win.Height);
            if (!inSizeMove) target = DpiWindow.Clamp(target, DestinationWorkArea(b));
            DpiWindow.SetBounds(Handle, target);
            Log(why + ": client was " + client + ", fixed to " + DpiWindow.ClientBounds(Handle).Size);
        }

        void Log(string line)
        {
            if (DpiLog.Count < 200) DpiLog.Add(line);
        }
    }

    // 20 CSS-px checkbox for Per-Monitor V2 dialogs (About and the DHCP reminder).
    // The themed WinForms glyph is sized at the process (system) DPI, so on a PMv2
    // dialog it looks right on the system-DPI monitor and blows out or shrinks after
    // a drag to a monitor at a different scale (Andy, 2.3.135, About on a 100%
    // secondary). This control paints the box and check from the HWND's current
    // pixel size so a stale scale cannot overflow the square.
    // Shared dark-mode checkbox chrome. Unchecked boxes use a dark gray fill
    // and a slightly lighter border; hover is a touch lighter; disabled is
    // dimmer. Checked stays the caller's blue with a white (or given) check.
    // Painted once onto the WM_PAINT DC; callers must never Invalidate from paint.
    static class CheckBoxChrome
    {
        public static readonly Color DarkFill = Color.FromArgb(0x3A, 0x3A, 0x3C);
        public static readonly Color DarkBorder = Color.FromArgb(0x6E, 0x6E, 0x73);
        public static readonly Color DarkHoverFill = Color.FromArgb(0x48, 0x48, 0x4A);
        public static readonly Color DarkHoverBorder = Color.FromArgb(0x8E, 0x8E, 0x93);
        public static readonly Color DarkDisabledFill = Color.FromArgb(0x2C, 0x2C, 0x2E);
        public static readonly Color DarkDisabledBorder = Color.FromArgb(0x55, 0x55, 0x58);
        public static readonly Color DarkDisabledCheck = Color.FromArgb(0x40, 0x7A, 0x9A);
        public static readonly Color LightFill = Color.White;
        public static readonly Color LightBorder = Color.FromArgb(0x5A, 0x5A, 0x5A);

        public static void DrawBox(Graphics g, Rectangle box, int radius, float penWidth,
            bool isChecked, bool hot, bool enabled, bool dark, Color checkedFill, Color checkMark)
        {
            Color fill, border;
            if (isChecked)
            {
                fill = enabled ? checkedFill : (dark ? DarkDisabledCheck : Color.FromArgb(0xA0, 0xA0, 0xA0));
                border = fill;
            }
            else if (!enabled)
            {
                fill = dark ? DarkDisabledFill : Color.FromArgb(0xF0, 0xF0, 0xF0);
                border = dark ? DarkDisabledBorder : Color.FromArgb(0xB0, 0xB0, 0xB0);
            }
            else if (hot)
            {
                fill = dark ? DarkHoverFill : Color.FromArgb(0xF3, 0xF3, 0xF3);
                border = dark ? DarkHoverBorder : LightBorder;
            }
            else
            {
                fill = dark ? DarkFill : LightFill;
                border = dark ? DarkBorder : LightBorder;
            }
            using (GraphicsPath path = Rounded(box, radius))
            {
                using (SolidBrush brush = new SolidBrush(fill)) g.FillPath(brush, path);
                using (Pen pen = new Pen(border, Math.Max(1f, penWidth)))
                    g.DrawPath(pen, path);
            }
            if (isChecked) DrawCheck(g, box, enabled ? checkMark : Color.FromArgb(0xE0, 0xE0, 0xE0));
        }

        public static void DrawCheck(Graphics g, Rectangle box, Color color)
        {
            float w = box.Width, h = box.Height;
            PointF[] mark = new PointF[]
            {
                new PointF(box.X + w * 0.22f, box.Y + h * 0.52f),
                new PointF(box.X + w * 0.42f, box.Y + h * 0.72f),
                new PointF(box.X + w * 0.78f, box.Y + h * 0.30f)
            };
            using (Pen pen = new Pen(color, Math.Max(1.6f, box.Width * 2f / 20f)))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                g.DrawLines(pen, mark);
            }
        }

        public static GraphicsPath Rounded(Rectangle r, int radius)
        {
            int d = radius * 2;
            GraphicsPath path = new GraphicsPath();
            if (d <= 0 || d > r.Width || d > r.Height)
            {
                path.AddRectangle(r);
                return path;
            }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    sealed class RoundCheckBox : CheckBox
    {
        public const int DesignBox = 20;
        public const int DesignRing = 3;
        public const int DesignSide = DesignBox + 2 * DesignRing;
        const int WM_PAINT = 0x000F;
        const int WM_ERASEBKGND = 0x0014;
        const int WM_PRINTCLIENT = 0x0318;

        public Color Surface = Color.Black, BoxFill = Color.White, BoxBorder = Color.Gray;
        public Color CheckedFill = Color.DodgerBlue, CheckMark = Color.Black, FocusColor = Color.White;
        public Color HoverFill, HoverBorder, DisabledFill, DisabledBorder;
        public bool DarkChrome;
        bool hot;

        public static int RingFor(float scale) { return Math.Max(2, (int)Math.Round(DesignRing * scale)); }

        public static int SideFor(float scale)
        {
            return Math.Max(1, (int)Math.Round(DesignBox * scale)) + 2 * RingFor(scale);
        }

        public RoundCheckBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            AutoSize = false;
            UseMnemonic = false;
            UseCompatibleTextRendering = false;
            Text = "";
            Cursor = Cursors.Hand;
        }

        public void ApplyDialogColors(Color surface, Color fore, Color checkedFill, Color checkMark, bool dark)
        {
            Surface = surface;
            DarkChrome = dark;
            if (dark)
            {
                BoxFill = CheckBoxChrome.DarkFill;
                BoxBorder = CheckBoxChrome.DarkBorder;
                HoverFill = CheckBoxChrome.DarkHoverFill;
                HoverBorder = CheckBoxChrome.DarkHoverBorder;
                DisabledFill = CheckBoxChrome.DarkDisabledFill;
                DisabledBorder = CheckBoxChrome.DarkDisabledBorder;
            }
            else
            {
                BoxFill = CheckBoxChrome.LightFill;
                BoxBorder = CheckBoxChrome.LightBorder;
                HoverFill = Color.FromArgb(0xF3, 0xF3, 0xF3);
                HoverBorder = CheckBoxChrome.LightBorder;
                DisabledFill = Color.FromArgb(0xF0, 0xF0, 0xF0);
                DisabledBorder = Color.FromArgb(0xB0, 0xB0, 0xB0);
            }
            CheckedFill = checkedFill;
            CheckMark = checkMark;
            FocusColor = fore;
            Invalidate();
        }

        protected override void OnCheckedChanged(EventArgs e)
        {
            base.OnCheckedChanged(e);
            Invalidate();
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); if (!hot) { hot = true; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (hot) { hot = false; Invalidate(); } }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

        // Paint once on the WM_PAINT DC. Do not call base (which would let the
        // system paint a bright-white box) and never Invalidate from paint.
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_ERASEBKGND)
            {
                m.Result = (IntPtr)1;
                return;
            }
            if (m.Msg == WM_PAINT)
            {
                ThemedComboBoxPaint(Handle);
                m.Result = IntPtr.Zero;
                return;
            }
            if (m.Msg == WM_PRINTCLIENT && m.WParam != IntPtr.Zero)
            {
                using (Graphics g = Graphics.FromHdc(m.WParam))
                    PaintBoxOn(g);
                return;
            }
            base.WndProc(ref m);
        }

        // BeginPaint/EndPaint live on ThemedComboBox; use the same pattern locally.
        [StructLayout(LayoutKind.Sequential)]
        struct PAINTSTRUCT
        {
            public IntPtr hdc;
            public int fErase;
            public int left, top, right, bottom;
            public int fRestore;
            public int fIncUpdate;
            public int r0, r1, r2, r3, r4, r5, r6, r7;
        }
        [DllImport("user32.dll")]
        static extern IntPtr BeginPaint(IntPtr hWnd, ref PAINTSTRUCT lpPaint);
        [DllImport("user32.dll")]
        static extern bool EndPaint(IntPtr hWnd, ref PAINTSTRUCT lpPaint);

        void ThemedComboBoxPaint(IntPtr hwnd)
        {
            PAINTSTRUCT ps = new PAINTSTRUCT();
            IntPtr hdc = BeginPaint(hwnd, ref ps);
            try
            {
                if (hdc != IntPtr.Zero)
                {
                    using (Graphics g = Graphics.FromHdc(hdc))
                        PaintBoxOn(g);
                }
            }
            finally { EndPaint(hwnd, ref ps); }
        }

        void PaintBoxOn(Graphics dest)
        {
            int width = Width, height = Height;
            IntPtr prev = IntPtr.Zero;
            if (IsHandleCreated)
            {
                prev = DpiWindow.EnterContext(Handle);
                Size px = DpiWindow.ClientPixelSize(Handle);
                if (px.Width > 0) width = px.Width;
                if (px.Height > 0) height = px.Height;
            }
            try
            {
                if (width <= 0 || height <= 0) return;
                using (Bitmap bmp = new Bitmap(width, height))
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    PaintBox(g, width, height);
                    dest.DrawImageUnscaled(bmp, 0, 0);
                }
            }
            finally { DpiWindow.LeaveContext(prev); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            // WM_PAINT is handled in WndProc so the system never paints a white box.
        }

        void PaintBox(Graphics g, int width, int height)
        {
            g.ResetTransform();
            g.PageUnit = GraphicsUnit.Pixel;
            g.Clear(Surface);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            int side = Math.Min(width, height);
            if (side < 8) return;
            float paintScale = side / (float)DesignSide;
            int ring = Math.Max(2, (int)Math.Round(DesignRing * paintScale));
            int boxSide = Math.Max(4, side - 2 * ring - 1);
            Rectangle box = new Rectangle((width - boxSide) / 2, (height - boxSide) / 2, boxSide, boxSide);
            int rad = Math.Max(2, (int)Math.Round(3 * paintScale));
            CheckBoxChrome.DrawBox(g, box, rad, paintScale, Checked, hot, Enabled, DarkChrome, CheckedFill, CheckMark);
            if (Focused && ShowFocusCues)
            {
                Rectangle outer = new Rectangle(0, 0, width - 1, height - 1);
                using (GraphicsPath focus = CheckBoxChrome.Rounded(outer, rad + ring))
                using (Pen pen = new Pen(FocusColor, Math.Max(1f, paintScale)))
                    g.DrawPath(pen, focus);
            }
        }

        static GraphicsPath RoundedBox(Rectangle r, int radius)
        {
            int d = radius * 2;
            GraphicsPath path = new GraphicsPath();
            if (d <= 0 || d > r.Width || d > r.Height)
            {
                path.AddRectangle(r);
                return path;
            }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    // Main-window checkbox (Keep DHCP, Gateway support, Show all adapters).
    // In dark mode the box is owner-drawn with CheckBoxChrome; in light mode
    // the system checkbox is left alone so layout and TextInkRight stay the same.
    // Paint once on the WM_PAINT DC; never Invalidate from paint.
    sealed class ThemedCheckBox : CheckBox
    {
        const int WM_PAINT = 0x000F;
        const int WM_ERASEBKGND = 0x0014;
        const int WM_PRINTCLIENT = 0x0318;

        [StructLayout(LayoutKind.Sequential)]
        struct PAINTSTRUCT
        {
            public IntPtr hdc;
            public int fErase;
            public int left, top, right, bottom;
            public int fRestore;
            public int fIncUpdate;
            public int r0, r1, r2, r3, r4, r5, r6, r7;
        }
        [DllImport("user32.dll")]
        static extern IntPtr BeginPaint(IntPtr hWnd, ref PAINTSTRUCT lpPaint);
        [DllImport("user32.dll")]
        static extern bool EndPaint(IntPtr hWnd, ref PAINTSTRUCT lpPaint);

        public bool UseDarkChrome;
        bool hot;
        int cachedTextLeft = -1;
        int cachedBearing = 0;
        int cacheW, cacheH;
        string cacheText;
        Font cacheFont;

        public void ApplyDark(bool dark)
        {
            UseDarkChrome = dark;
            Invalidate();
        }

        protected override void OnCheckedChanged(EventArgs e) { base.OnCheckedChanged(e); Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); if (UseDarkChrome) Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); if (UseDarkChrome) Invalidate(); }
        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            if (UseDarkChrome && !hot) { hot = true; Invalidate(); }
        }
        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (UseDarkChrome && hot) { hot = false; Invalidate(); }
        }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); if (UseDarkChrome) Invalidate(); }
        protected override void OnSizeChanged(EventArgs e) { cachedTextLeft = -1; base.OnSizeChanged(e); }
        protected override void OnFontChanged(EventArgs e) { cachedTextLeft = -1; base.OnFontChanged(e); }
        protected override void OnTextChanged(EventArgs e) { cachedTextLeft = -1; base.OnTextChanged(e); }

        protected override void WndProc(ref Message m)
        {
            if (!UseDarkChrome)
            {
                base.WndProc(ref m);
                return;
            }
            if (m.Msg == WM_ERASEBKGND)
            {
                m.Result = (IntPtr)1;
                return;
            }
            if (m.Msg == WM_PAINT)
            {
                PAINTSTRUCT ps = new PAINTSTRUCT();
                IntPtr hdc = BeginPaint(Handle, ref ps);
                try
                {
                    if (hdc != IntPtr.Zero)
                    {
                        using (Graphics g = Graphics.FromHdc(hdc))
                            PaintChrome(g);
                    }
                }
                finally { EndPaint(Handle, ref ps); }
                m.Result = IntPtr.Zero;
                return;
            }
            if (m.Msg == WM_PRINTCLIENT && m.WParam != IntPtr.Zero)
            {
                using (Graphics g = Graphics.FromHdc(m.WParam))
                    PaintChrome(g);
                return;
            }
            base.WndProc(ref m);
        }

        void PaintChrome(Graphics dest)
        {
            Rectangle client = ClientRectangle;
            if (client.Width <= 0 || client.Height <= 0) return;
            try
            {
                using (Bitmap bmp = new Bitmap(Math.Max(1, client.Width), Math.Max(1, client.Height)))
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(BackColor);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    int glyph = Math.Max(13, (int)Math.Round(13f * (g.DpiX / 96f)));
                    if (glyph > client.Height - 2) glyph = Math.Max(12, client.Height - 2);
                    int boxY = client.Top + (client.Height - glyph) / 2;
                    Rectangle box = new Rectangle(client.Left + 1, boxY, glyph, glyph);
                    int rad = Math.Max(2, (int)Math.Round(2f * g.DpiX / 96f));
                    Color checkFill = Color.FromArgb(0x00, 0x63, 0xB1);
                    CheckBoxChrome.DrawBox(g, box, rad, 1f, Checked, hot, Enabled, true, checkFill, Color.White);
                    int gap = Math.Max(8, (int)Math.Round(8f * (g.DpiX / 96f)));
                    int textX = Math.Max(SystemTextOrigin(), box.Right + gap);
                    Rectangle textBounds = new Rectangle(textX, client.Top, Math.Max(0, client.Right - textX), client.Height);
                    Color fore = Enabled ? ForeColor : Color.FromArgb(150, 150, 150);
                    if (!string.IsNullOrEmpty(Text) && textBounds.Width > 0)
                    {
                        TextRenderer.DrawText(g, Text, Font, textBounds, fore,
                            TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                            TextFormatFlags.NoPadding);
                    }
                    if (Focused && ShowFocusCues && textBounds.Width > 4)
                    {
                        Size ts = TextRenderer.MeasureText(g, Text ?? "", Font,
                            textBounds.Size, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                        Rectangle focus = new Rectangle(textBounds.X, textBounds.Y + Math.Max(0, (textBounds.Height - ts.Height) / 2),
                            Math.Min(ts.Width + 2, textBounds.Width), ts.Height);
                        ControlPaint.DrawFocusRectangle(g, focus, fore, BackColor);
                    }
                    dest.DrawImageUnscaled(bmp, 0, 0);
                }
            }
            catch { }
        }

        // Match the system checkbox caption origin so "Gateway support" still
        // lines up with Refresh. Measured off a stock CheckBox of the same size.
        int SystemTextOrigin()
        {
            if (cachedTextLeft >= 0 && cacheW == Width && cacheH == Height
                && cacheText == Text && object.ReferenceEquals(cacheFont, Font))
                return cachedTextLeft - cachedBearing;
            cachedTextLeft = MeasureStockTextLeft();
            cachedBearing = MeasureDrawTextBearing();
            cacheW = Width;
            cacheH = Height;
            cacheText = Text;
            cacheFont = Font;
            if (cachedTextLeft < 0)
                cachedTextLeft = 16;
            return cachedTextLeft - cachedBearing;
        }

        int MeasureStockTextLeft()
        {
            try
            {
                int w = Math.Max(1, Width);
                int h = Math.Max(1, Height);
                using (CheckBox probe = new CheckBox())
                using (Bitmap withText = new Bitmap(w, h))
                using (Bitmap noText = new Bitmap(w, h))
                {
                    probe.Text = Text;
                    probe.Font = Font;
                    probe.Size = new Size(w, h);
                    probe.CheckAlign = CheckAlign;
                    probe.TextAlign = TextAlign;
                    probe.FlatStyle = FlatStyle;
                    probe.BackColor = Color.White;
                    probe.ForeColor = Color.Black;
                    probe.DrawToBitmap(withText, new Rectangle(0, 0, w, h));
                    probe.Text = "";
                    probe.DrawToBitmap(noText, new Rectangle(0, 0, w, h));
                    for (int x = 0; x < w; x++)
                    {
                        for (int y = 0; y < h; y++)
                        {
                            Color a = withText.GetPixel(x, y);
                            Color b = noText.GetPixel(x, y);
                            if ((a.R + a.G + a.B) + 40 < (b.R + b.G + b.B))
                                return x;
                        }
                    }
                }
            }
            catch { }
            return -1;
        }

        int MeasureDrawTextBearing()
        {
            if (string.IsNullOrEmpty(Text) || Width <= 0 || Height <= 0) return 0;
            try
            {
                int w = Math.Max(1, Width);
                int h = Math.Max(1, Height);
                using (Bitmap bmp = new Bitmap(w, h))
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.White);
                    TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, w, h), Color.Black,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                        TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                    for (int x = 0; x < w; x++)
                    {
                        for (int y = 0; y < h; y++)
                        {
                            Color c = bmp.GetPixel(x, y);
                            if (c.R + c.G + c.B < 765 - 300)
                                return x;
                        }
                    }
                }
            }
            catch { }
            return 0;
        }
    }

    // 2.3.153: every warning popup the user can switch off for good, and the
    // flag file that does it (in the settings folder):
    //  - "Before you start" (Return to DHCP reminder), "Don't show this again"
    //    -> dhcp-reminder-dismissed.txt
    //  - missing remembered adapter popup, "Don't remind me again"
    //    -> adapter-popup-off.txt
    // The update banner's Later lasts only for the session (nothing on disk), and
    // update-check.txt is a setting, not a popup, so neither is reset here.
    internal static class DismissedPopups
    {
        public static readonly string[] FileNames = { "dhcp-reminder-dismissed.txt", "adapter-popup-off.txt" };

        public static string[] FilesIn(string appDir)
        {
            string[] files = new string[FileNames.Length];
            for (int i = 0; i < FileNames.Length; i++) files[i] = Path.Combine(appDir, FileNames[i]);
            return files;
        }

        public static bool AnyDismissed(string[] files)
        {
            if (files == null) return false;
            foreach (string f in files)
            {
                try { if (!string.IsNullOrEmpty(f) && SettingsStore.Exists(f)) return true; }
                catch { }
            }
            return false;
        }

        // Returns how many flag files were deleted.
        public static int Reset(string[] files)
        {
            int n = 0;
            if (files == null) return 0;
            foreach (string f in files)
            {
                if (!string.IsNullOrEmpty(f) && SettingsStore.Exists(f)) { SettingsStore.Delete(f); n++; }
            }
            return n;
        }
    }

    sealed class AboutForm : PerMonitorDialog
    {
        readonly bool dark;
        readonly string updateCheckFile;
        readonly bool checkMatchOnShow;
        readonly Color bodyBack, footerBack, footerRule, fore, muted, quiet, linkColor, linkActive;
        readonly Color secondaryBack, secondaryBorder, secondaryFore, primaryBack, primaryFore;

        readonly PictureBox iconBox;
        readonly Label nameLabel;
        readonly Label versionLabel;
        readonly LinkLabel website;
        readonly Label siteSeparator;
        readonly Label matchLabel;
        readonly Label tagline;
        readonly LinkLabel creditLink;
        readonly LinkLabel sourceLink;
        readonly LinkLabel licenseLink;
        readonly RoundCheckBox launchCheckBox;
        readonly Label launchCheckLabel;
        // 2.3.153: one button clears every "don't show again" choice (the flag
        // files in DismissedPopups.FileNames). Disabled when nothing is dismissed.
        readonly string[] dismissedPopupFiles;
        readonly Button resetPopupsButton;
        readonly Label statusLabel;
        readonly Label privacyLabel;
        readonly Panel footer;
        readonly Button checkButton;
        readonly Button closeButton;
        Bitmap iconBitmap;
        readonly List<Font> fonts = new List<Font>();
        readonly List<Font> retiredFonts = new List<Font>();
        Font fontName, fontVersion, fontBody, fontPrivacy, fontStatus, fontButton, fontButtonBold;
        bool layingOut;
        bool settingLaunchCheck;
        UpdateInfo availableUpdate;

        // PROD WORDING IS BASELINE-LOCKED: PrivacyLine1 + "\r\n" + PrivacyLine2 must
        // stay exactly as in the locked baseline (.github/test/prod-privacy-baseline/
        // about.txt). build.yml's "Prod privacy guard" fails a prod build that
        // differs. Since prod 2.3.166 the prod Worker counts country and
        // region, so PrivacyLine2 names both, the same as PrivacyLine2Beta.
        const string PrivacyLine1 = "Each update check sends one anonymous request to the IPbind update server.";
        const string PrivacyLine2 = "It counts only the country and region the request came from, for a rough guesstimate of the app\u2019s popularity (or lack thereof) for my own curiosity. Your IP address is never stored, and no identifiers, cookies, or telemetry are used.";
        // 2.3.156 Beta: one paragraph that names country and region
        // from the start (the Beta Worker keeps both). Prod uses the same words since 2.3.166. Replaces 2.3.153's
        // separate "The Beta also counts..." sentence.
        public const string PrivacyLine2Beta = "It counts only the country and region the request came from, for a rough guesstimate of the app\u2019s popularity (or lack thereof) for my own curiosity. Your IP address is never stored, and no identifiers, cookies, or telemetry are used.";
        public const string ResetPopupsCaption = "Reset dismissed warning popups";
        public const string ResetPopupsDone = "Warning popups will show again.";

        public static string PrivacyText(bool isBeta)
        {
            return PrivacyLine1 + "\r\n" + (isBeta ? PrivacyLine2Beta : PrivacyLine2);
        }

        // Fixed design-pixel gaps (Andy, 2.3.136). If the privacy note needs
        // more room, only the window height grows. These are never reduced.
        const int GapAfterTagline = 18;
        const int GapCreditToLicense = 8;
        const int GapLicenseToCheckbox = 16;
        const int GapCheckboxToStatus = 16;
        const int GapCheckboxToReset = 12;
        const int GapAbovePrivacy = 18;
        const int GapPrivacyToFooter = 20;
        const int FooterPadX = 28, FooterPadTop = 16, FooterPadBot = 18, FooterBtnH = 32;

        public AboutForm(Form owner, bool dark, float scale, string updateCheckFile)
            : this(owner, dark, scale, updateCheckFile, null) { }

        public AboutForm(Form owner, bool dark, float scale, string updateCheckFile, string[] dismissedPopupFiles)
        {
            DebugLog.WatchForm(this);
            this.updateCheckFile = updateCheckFile;
            this.dismissedPopupFiles = dismissedPopupFiles;
            this.dark = dark;
            InitScale(scale);
            Text = "About " + BuildInfo.AppName;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            try { Icon = owner.Icon; } catch { }

            bool launchEnabled = ReadLaunchCheckEnabled();
            checkMatchOnShow = BuildInfo.IsBeta && launchEnabled;

            if (dark)
            {
                bodyBack = Color.FromArgb(0x2B, 0x2B, 0x2B);
                footerBack = Color.FromArgb(0x20, 0x20, 0x20);
                footerRule = Color.FromArgb(0x1A, 0x1A, 0x1A);
                fore = Color.White;
                muted = Color.FromArgb(0xC8, 0xC8, 0xC8);
                quiet = Color.FromArgb(0x9A, 0x9A, 0x9A);
                linkColor = Color.FromArgb(0x60, 0xCD, 0xFF);
                linkActive = Color.FromArgb(0x82, 0xD8, 0xFF);
                secondaryBack = Color.FromArgb(0x33, 0x33, 0x33);
                secondaryBorder = Color.FromArgb(0x4A, 0x4A, 0x4A);
                secondaryFore = Color.White;
                primaryBack = Color.FromArgb(0x60, 0xCD, 0xFF);
                primaryFore = Color.FromArgb(0x10, 0x10, 0x10);
            }
            else
            {
                bodyBack = Color.White;
                footerBack = Color.FromArgb(0xF3, 0xF3, 0xF3);
                footerRule = Color.FromArgb(0xE5, 0xE5, 0xE5);
                fore = Color.FromArgb(0x1A, 0x1A, 0x1A);
                muted = Color.FromArgb(0x3B, 0x3B, 0x3B);
                quiet = Color.FromArgb(0x6B, 0x6B, 0x6B);
                linkColor = Color.FromArgb(0x00, 0x5F, 0xB8);
                linkActive = Color.FromArgb(0x00, 0x47, 0x8A);
                secondaryBack = Color.White;
                secondaryBorder = Color.FromArgb(0xD0, 0xD0, 0xD0);
                secondaryFore = Color.FromArgb(0x1A, 0x1A, 0x1A);
                primaryBack = Color.FromArgb(0x00, 0x5F, 0xB8);
                primaryFore = Color.White;
            }

            BackColor = bodyBack;
            ForeColor = fore;

            iconBox = new PictureBox();
            iconBox.BackColor = Color.Transparent;
            iconBox.SizeMode = PictureBoxSizeMode.Normal;
            iconBox.TabStop = false;
            nameLabel = MakeLabel();
            nameLabel.Text = BuildInfo.AppName;
            versionLabel = MakeLabel();
            versionLabel.Text = "Version " + BuildInfo.DisplayVersion;
            website = MakeLink("ipbind.com", "ipbind.com", "https://ipbind.com/");
            matchLabel = MakeLabel();
            matchLabel.Text = "Matches the current release";
            matchLabel.Visible = false;
            tagline = MakeLabel();
            tagline.Text = "One-click Static IP Binder for easily accessing air-gapped equipment spread across multiple IP ranges";
            creditLink = MakeLink("App created by Andy Rostad", "Andy Rostad", "https://github.com/arostad");
            sourceLink = MakeLink("GitHub project page", "GitHub project page", "https://github.com/arostad/IPbind");
            siteSeparator = MakeLabel();
            siteSeparator.Text = "\u00B7";
            siteSeparator.AccessibleRole = AccessibleRole.Separator;
            licenseLink = MakeLink("Released under the MIT License", "MIT License",
                "https://github.com/arostad/IPbind/blob/main/LICENSE");

            launchCheckBox = new RoundCheckBox();
            launchCheckBox.UseMnemonic = false;
            launchCheckBox.AutoSize = false;
            launchCheckBox.Checked = launchEnabled;
            // Shown in installed and portable copies alike, whatever was picked at install.
            launchCheckBox.Visible = true;
            launchCheckBox.CheckedChanged += LaunchCheckChanged;
            launchCheckLabel = MakeLabel();
            launchCheckLabel.Text = "Check for updates at launch (recommended)";
            launchCheckLabel.UseMnemonic = false;
            launchCheckLabel.Cursor = Cursors.Hand;
            launchCheckLabel.Click += delegate { launchCheckBox.Checked = !launchCheckBox.Checked; };
            launchCheckBox.AccessibleName = launchCheckLabel.Text;

            resetPopupsButton = new Button();
            resetPopupsButton.Text = ResetPopupsCaption;
            resetPopupsButton.UseMnemonic = false;
            resetPopupsButton.FlatStyle = FlatStyle.Flat;
            resetPopupsButton.FlatAppearance.BorderSize = 1;
            resetPopupsButton.Cursor = Cursors.Hand;
            resetPopupsButton.AccessibleName = ResetPopupsCaption;
            resetPopupsButton.Visible = dismissedPopupFiles != null;
            resetPopupsButton.Enabled = DismissedPopups.AnyDismissed(dismissedPopupFiles);
            resetPopupsButton.Click += ResetPopupsClicked;

            statusLabel = MakeLabel();
            statusLabel.Text = "";
            privacyLabel = MakeLabel();
            privacyLabel.Text = PrivacyText(BuildInfo.IsBeta);

            footer = new Panel();
            footer.BackColor = footerBack;
            footer.Paint += delegate(object sender, PaintEventArgs e)
            {
                using (Pen pen = new Pen(footerRule))
                    e.Graphics.DrawLine(pen, 0, 0, footer.Width, 0);
            };
            checkButton = new Button();
            checkButton.Text = "Check for updates";
            checkButton.FlatStyle = FlatStyle.Flat;
            checkButton.FlatAppearance.BorderSize = 1;
            checkButton.Cursor = Cursors.Hand;
            checkButton.Click += CheckUpdates;
            closeButton = new Button();
            closeButton.Text = "Close";
            closeButton.FlatStyle = FlatStyle.Flat;
            closeButton.FlatAppearance.BorderSize = 1;
            closeButton.Cursor = Cursors.Hand;
            closeButton.DialogResult = DialogResult.OK;
            footer.Controls.Add(checkButton);
            footer.Controls.Add(closeButton);
            AcceptButton = closeButton;
            CancelButton = closeButton;

            Controls.Add(iconBox);
            Controls.Add(nameLabel);
            Controls.Add(versionLabel);
            Controls.Add(website);
            Controls.Add(siteSeparator);
            Controls.Add(sourceLink);
            Controls.Add(matchLabel);
            Controls.Add(tagline);
            Controls.Add(creditLink);
            Controls.Add(licenseLink);
            Controls.Add(launchCheckBox);
            Controls.Add(launchCheckLabel);
            Controls.Add(resetPopupsButton);
            Controls.Add(statusLabel);
            Controls.Add(privacyLabel);
            Controls.Add(footer);

            LayoutContent();
            Shown += delegate
            {
                FitOnScreen();
                if (checkMatchOnShow) StartReleaseMatchCheck();
            };
        }

        Label MakeLabel()
        {
            Label label = new Label();
            label.AutoSize = false;
            label.UseMnemonic = false;
            label.BackColor = Color.Transparent;
            return label;
        }

        LinkLabel MakeLink(string text, string linkedText, string url)
        {
            LinkLabel label = new LinkLabel();
            label.AutoSize = false;
            label.UseMnemonic = false;
            label.BackColor = Color.Transparent;
            label.Text = text;
            label.LinkBehavior = LinkBehavior.AlwaysUnderline;
            int start = text.IndexOf(linkedText, StringComparison.Ordinal);
            if (start < 0) start = 0;
            label.LinkArea = new LinkArea(start, linkedText.Length);
            Uri safeUrl;
            label.Links[0].LinkData = TryGetHttpsUrl(url, out safeUrl) ? safeUrl.AbsoluteUri : url;
            if (url != null && url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                label.LinkClicked += delegate(object sender, LinkLabelLinkClickedEventArgs e)
                {
                    try
                    {
                        Uri destination;
                        if (!TryGetHttpsUrl(e.Link.LinkData as string, out destination))
                            return;
                        ProcessStartInfo info = new ProcessStartInfo(destination.AbsoluteUri);
                        info.UseShellExecute = true;
                        Process.Start(info);
                    }
                    catch { }
                };
            }
            return label;
        }

        Font MakeFont(float px, FontStyle style)
        {
            Font font = NewUiFont(px * sc, style, false);
            fonts.Add(font);
            return font;
        }

        Font MakeSemibold(float px)
        {
            Font font = NewUiFont(px * sc, FontStyle.Regular, true);
            fonts.Add(font);
            return font;
        }

        const TextFormatFlags WrapFlags = TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl |
            TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        const TextFormatFlags LineFlags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding |
            TextFormatFlags.SingleLine;

        Size MeasureWrap(string text, Font font, int maxWidth)
        {
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
            {
                Size size = TextRenderer.MeasureText(g, text, font, new Size(maxWidth, int.MaxValue), WrapFlags);
                if (size.Height < font.Height) size.Height = font.Height;
                return size;
            }
        }

        Size MeasureLine(string text, Font font)
        {
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
            {
                Size size = TextRenderer.MeasureText(g, text, font, new Size(int.MaxValue, int.MaxValue), LineFlags);
                if (size.Height < font.Height) size.Height = font.Height;
                return size;
            }
        }


        int LinkWidth(string text, Font font)
        {
            // NoPadding is tight; LinkLabel wraps (and our single-line height
            // then clips the second line) if the width is even 1 CSS px short.
            return MeasureLine(text, font).Width + U(16);
        }

        // Glyph centered on the first line of the label, same pattern as the
        // DHCP reminder. The caption lives on a Label so it uses the same GDI
        // TextRenderer as the rest of About (and stays clickable).
        int LayoutLaunchCheck(int x, int y, int textW, int chkBox, Size textNeed)
        {
            return LayoutCheckRow(launchCheckBox, launchCheckLabel, x, y, textW, chkBox, textNeed);
        }

        // One check box row: same glyph size, gap and caption font for every row.
        int LayoutCheckRow(RoundCheckBox box, Label caption, int x, int y, int textW, int chkBox, Size textNeed)
        {
            int firstH = MeasureLine(caption.Text ?? "Ag", caption.Font).Height;
            int rowH = Math.Max(chkBox, textNeed.Height + U(6));
            caption.Location = new Point(x + chkBox + U(12), y);
            caption.Size = new Size(textW, rowH);
            int boxY = y + (firstH - chkBox) / 2;
            int ring = RoundCheckBox.RingFor(sc);
            box.Size = new Size(chkBox + 2 * ring, chkBox + 2 * ring);
            box.Location = new Point(x - ring, boxY - ring);
            box.Visible = true;
            caption.Visible = true;
            return rowH;
        }

        protected override void LayoutContent()
        {
            if (layingOut) return;
            layingOut = true;
            try
            {
                List<Font> previous = new List<Font>(fonts);
                fonts.Clear();
                fontName = MakeSemibold(22f);
                fontVersion = MakeFont(14f, FontStyle.Bold);
                fontBody = MakeFont(14f, FontStyle.Regular);
                fontPrivacy = MakeFont(12f, FontStyle.Regular);
                fontStatus = MakeFont(13f, FontStyle.Regular);
                fontButton = MakeFont(14f, FontStyle.Regular);
                fontButtonBold = MakeSemibold(14f);
                Font = MakeFont(9f, FontStyle.Regular);

                nameLabel.Font = fontName; nameLabel.ForeColor = fore;
                versionLabel.Font = fontVersion; versionLabel.ForeColor = fore;
                website.Font = fontBody;
                StyleLink(website);
                matchLabel.Font = MakeFont(12f, FontStyle.Regular);
                matchLabel.ForeColor = quiet;
                tagline.Font = fontBody; tagline.ForeColor = muted;
                StyleLink(creditLink); creditLink.Font = fontBody; creditLink.ForeColor = fore;
                StyleLink(sourceLink); sourceLink.Font = fontBody;
                siteSeparator.Font = fontBody; siteSeparator.ForeColor = quiet;
                StyleLink(licenseLink); licenseLink.Font = fontBody; licenseLink.ForeColor = fore;
                launchCheckBox.Font = fontBody;
                launchCheckBox.ForeColor = fore;
                launchCheckBox.BackColor = bodyBack;
                launchCheckBox.Text = "";
                launchCheckBox.ApplyDialogColors(bodyBack, fore, primaryBack, primaryFore, dark);
                launchCheckLabel.Font = fontBody;
                launchCheckLabel.ForeColor = fore;
                launchCheckLabel.BackColor = Color.Transparent;
                launchCheckBox.AccessibleName = launchCheckLabel.Text;
                // Same font and secondary colors as "Check for updates".
                resetPopupsButton.Font = fontButton;
                resetPopupsButton.BackColor = secondaryBack;
                resetPopupsButton.ForeColor = secondaryFore;
                resetPopupsButton.FlatAppearance.BorderColor = secondaryBorder;
                statusLabel.Font = fontStatus; statusLabel.ForeColor = quiet;
                privacyLabel.Font = fontPrivacy; privacyLabel.ForeColor = quiet;
                checkButton.Font = fontButton;
                checkButton.BackColor = secondaryBack;
                checkButton.ForeColor = secondaryFore;
                checkButton.FlatAppearance.BorderColor = secondaryBorder;
                closeButton.Font = fontButtonBold;
                closeButton.BackColor = primaryBack;
                closeButton.ForeColor = primaryFore;
                closeButton.FlatAppearance.BorderColor = primaryBack;

                int iconPx = Math.Max(1, U(64));
                Bitmap newIcon = LoadAppIcon(iconPx);
                Image oldImage = iconBox.Image;
                iconBox.Image = newIcon;
                if (oldImage != null && oldImage != newIcon) oldImage.Dispose();
                iconBitmap = newIcon;

                int width = U(500);
                int padX = U(28);
                int padTop = U(22);
                // The privacy note wraps inside the 500px mockup width. Extra
                // lines make the dialog taller; gaps below stay as named above.
                int inner = width - 2 * padX;
                int y = padTop;

                iconBox.Location = new Point(padX, y);
                iconBox.Size = new Size(iconPx, iconPx);
                int stackX = padX + iconPx + U(16);
                int stackW = width - padX - stackX;
                Size nameSize = MeasureLine(nameLabel.Text, fontName);
                Size verSize = MeasureLine(versionLabel.Text, fontVersion);
                Size siteSize = MeasureLine(website.Text, fontBody);
                int stackH = nameSize.Height + U(2) + verSize.Height + U(2) + siteSize.Height;
                {
                    int lineW = siteSize.Width + 2 * U(8) + MeasureLine(siteSeparator.Text, fontBody).Width
                        + MeasureLine(sourceLink.Text, fontBody).Width;
                    if (lineW + U(4) > stackW)
                        stackH += U(2) + MeasureLine(sourceLink.Text, fontBody).Height;
                }
                if (matchLabel.Visible)
                    stackH += U(2) + MeasureLine(matchLabel.Text, matchLabel.Font).Height;
                int heroH = Math.Max(iconPx, stackH);
                iconBox.Top = y + (heroH - iconPx) / 2;
                int stackY = y + (heroH - stackH) / 2;
                nameLabel.Location = new Point(stackX, stackY);
                nameLabel.Size = new Size(stackW, nameSize.Height);
                versionLabel.Location = new Point(stackX, nameLabel.Bottom + U(2));
                versionLabel.Size = new Size(stackW, verSize.Height);
                // "ipbind.com  ·  GitHub project page" on one line; the GitHub link
                // drops under the website only if the line would not fit.
                Size srcSize = MeasureLine(sourceLink.Text, fontBody);
                Size sepSize = MeasureLine(siteSeparator.Text, fontBody);
                int sepGap = U(8);
                int oneLineW = siteSize.Width + sepGap + sepSize.Width + sepGap + srcSize.Width;
                bool siteOneLine = oneLineW + U(4) <= stackW;
                website.Location = new Point(stackX, versionLabel.Bottom + U(2));
                // LinkLabel needs slack or it wraps; the slack sits under the separator.
                website.Size = new Size(Math.Min(stackW, siteSize.Width + U(16)), siteSize.Height);
                int siteBottom = website.Bottom;
                if (siteOneLine)
                {
                    siteSeparator.Visible = true;
                    siteSeparator.Location = new Point(stackX + siteSize.Width + sepGap, website.Top);
                    siteSeparator.Size = new Size(sepSize.Width + U(16), siteSize.Height);
                    int srcX = siteSeparator.Left + sepSize.Width + sepGap;
                    sourceLink.Location = new Point(srcX, website.Top);
                    sourceLink.Size = new Size(Math.Max(1, Math.Min(stackX + stackW - srcX, LinkWidth(sourceLink.Text, fontBody))), srcSize.Height);
                    siteSeparator.BringToFront();
                    sourceLink.BringToFront();
                }
                else
                {
                    siteSeparator.Visible = false;
                    sourceLink.Location = new Point(stackX, website.Bottom + U(2));
                    sourceLink.Size = new Size(Math.Min(stackW, LinkWidth(sourceLink.Text, fontBody)), srcSize.Height);
                    siteBottom = sourceLink.Bottom;
                }
                int afterHero = Math.Max(iconBox.Bottom, siteBottom);
                if (matchLabel.Visible)
                {
                    Size matchSize = MeasureLine(matchLabel.Text, matchLabel.Font);
                    matchLabel.Location = new Point(stackX, siteBottom + U(2));
                    matchLabel.Size = new Size(stackW, matchSize.Height);
                    afterHero = Math.Max(iconBox.Bottom, matchLabel.Bottom);
                }
                y = afterHero + U(16);

                Size tagSize = MeasureWrap(tagline.Text, fontBody, inner);
                tagline.Location = new Point(padX, y);
                tagline.Size = new Size(inner, tagSize.Height);
                y = tagline.Bottom + U(GapAfterTagline);

                // Credit and license stacked, left-aligned, nothing to their right.
                Size creditNeed = MeasureLine(creditLink.Text, fontBody);
                creditLink.Location = new Point(padX, y);
                creditLink.Size = new Size(Math.Min(inner, LinkWidth(creditLink.Text, fontBody)), creditNeed.Height);
                y = creditLink.Bottom + U(GapCreditToLicense);
                Size licNeed = MeasureLine(licenseLink.Text, fontBody);
                licenseLink.Location = new Point(padX, y);
                licenseLink.Size = new Size(Math.Min(inner, LinkWidth(licenseLink.Text, fontBody)), licNeed.Height);
                y = licenseLink.Bottom;

                y += U(GapLicenseToCheckbox);
                int chkBox = U(20);
                Size boxNeed = MeasureWrap(launchCheckLabel.Text, fontBody, inner - chkBox - U(12));
                y += LayoutLaunchCheck(padX, y, inner - chkBox - U(12), chkBox, boxNeed);
                if (dismissedPopupFiles != null)
                {
                    y += U(GapCheckboxToReset);
                    Size resetNeed = MeasureLine(resetPopupsButton.Text, fontButton);
                    int resetW = Math.Min(inner, Math.Max(U(96), resetNeed.Width + U(32)));
                    resetPopupsButton.Location = new Point(padX, y);
                    resetPopupsButton.Size = new Size(resetW, U(FooterBtnH));
                    resetPopupsButton.Visible = true;
                    y = resetPopupsButton.Bottom;
                }
                else
                {
                    resetPopupsButton.Visible = false;
                }
                if (!string.IsNullOrEmpty(statusLabel.Text))
                {
                    y += U(GapCheckboxToStatus);
                    Size st = MeasureWrap(statusLabel.Text, fontStatus, inner);
                    statusLabel.Location = new Point(padX, y);
                    statusLabel.Size = new Size(inner, st.Height);
                    statusLabel.Visible = true;
                    y = statusLabel.Bottom;
                }
                else
                {
                    statusLabel.Visible = false;
                    statusLabel.Size = new Size(inner, 0);
                }

                y += U(GapAbovePrivacy);
                Size priv = MeasureWrap(privacyLabel.Text, fontPrivacy, inner);
                privacyLabel.Location = new Point(padX, y);
                privacyLabel.Size = new Size(inner, priv.Height);
                y = privacyLabel.Bottom + U(GapPrivacyToFooter);

                int footerPadX = U(FooterPadX);
                int footerPadTop = U(FooterPadTop);
                int footerPadBot = U(FooterPadBot);
                int btnH = U(FooterBtnH);
                Size checkNeed = MeasureLine(checkButton.Text, fontButton);
                Size closeNeed = MeasureLine(closeButton.Text, fontButtonBold);
                int checkW = Math.Max(U(96), checkNeed.Width + U(32));
                int closeW = Math.Max(U(96), closeNeed.Width + U(32));
                int footerH = footerPadTop + btnH + footerPadBot;
                footer.Location = new Point(0, y);
                footer.Size = new Size(width, footerH);
                checkButton.Size = new Size(checkW, btnH);
                closeButton.Size = new Size(closeW, btnH);
                checkButton.Location = new Point(footerPadX, footerPadTop);
                closeButton.Location = new Point(width - footerPadX - closeW, footerPadTop);

                SetLayoutClientSize(new Size(width, y + footerH));

                // Keep the previous fonts alive until the form is disposed.
                // Disposing here can paint a button with a freed Font
                // (GDI+ "Parameter is not valid") after a DPI change.
                retiredFonts.AddRange(previous);
            }
            finally { layingOut = false; }
        }

        void StyleLink(LinkLabel label)
        {
            label.LinkColor = linkColor;
            label.ActiveLinkColor = linkActive;
            label.VisitedLinkColor = linkColor;
            label.DisabledLinkColor = quiet;
        }

        void SetStatus(string text)
        {
            statusLabel.Text = text ?? "";
            LayoutContent();
        }

        Bitmap LoadAppIcon(int px)
        {
            try
            {
                Stream stream = typeof(AboutForm).Assembly.GetManifestResourceStream("IPbind.app.ico");
                if (stream != null)
                {
                    using (stream)
                    {
                        Bitmap frame = LoadBestIconFrame(stream, px);
                        if (frame != null)
                            return ScaleIconFrame(frame, px);
                    }
                }
            }
            catch { }
            try
            {
                Icon src = Icon ?? Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (src != null)
                {
                    using (Icon sized = new Icon(src, px, px))
                    using (Bitmap raw = sized.ToBitmap())
                        return ScaleIconFrame(new Bitmap(raw), px);
                }
            }
            catch { }
            return new Bitmap(px, px);
        }

        Bitmap ScaleIconFrame(Bitmap frame, int px)
        {
            if (frame.Width == px && frame.Height == px)
                return frame;
            Bitmap dest = new Bitmap(px, px);
            dest.SetResolution(96f * sc, 96f * sc);
            using (Graphics g = Graphics.FromImage(dest))
            {
                g.Clear(Color.Transparent);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.DrawImage(frame, 0, 0, px, px);
            }
            frame.Dispose();
            return dest;
        }

        // IPbind's .ico frames are PNG-compressed; System.Drawing Icon often
        // fails to decode those and returns a generic bitmap instead.
        static Bitmap LoadBestIconFrame(Stream stream, int px)
        {
            byte[] data;
            using (MemoryStream copy = new MemoryStream())
            {
                stream.CopyTo(copy);
                data = copy.ToArray();
            }
            if (data.Length < 6) return null;
            if (BitConverter.ToUInt16(data, 2) != 1) return null;
            int count = BitConverter.ToUInt16(data, 4);
            if (count <= 0) return null;

            int bestOff = 0, bestSize = 0, bestW = -1, bestScore = int.MaxValue;
            for (int i = 0; i < count; i++)
            {
                int dir = 6 + i * 16;
                if (dir + 16 > data.Length) break;
                int w = data[dir];
                if (w == 0) w = 256;
                int size = BitConverter.ToInt32(data, dir + 8);
                int off = BitConverter.ToInt32(data, dir + 12);
                int score = (w >= px) ? (w - px) : (10000 + (px - w));
                if (score < bestScore || (score == bestScore && w > bestW))
                {
                    bestScore = score;
                    bestW = w;
                    bestOff = off;
                    bestSize = size;
                }
            }
            if (bestSize <= 0 || bestOff < 0 || bestOff + bestSize > data.Length)
                return null;

            byte[] blob = new byte[bestSize];
            Buffer.BlockCopy(data, bestOff, blob, 0, bestSize);
            if (blob.Length >= 8 && blob[0] == 0x89 && blob[1] == 0x50
                && blob[2] == 0x4E && blob[3] == 0x47)
            {
                using (MemoryStream png = new MemoryStream(blob))
                using (Image img = Image.FromStream(png))
                    return new Bitmap(img);
            }
            return null;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            WindowTheme.ApplyTitleBar(this, dark);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                foreach (Font font in fonts) font.Dispose();
                fonts.Clear();
                foreach (Font font in retiredFonts) font.Dispose();
                retiredFonts.Clear();
                if (iconBitmap != null)
                {
                    if (iconBox != null) iconBox.Image = null;
                    iconBitmap.Dispose();
                    iconBitmap = null;
                }
            }
            base.Dispose(disposing);
        }

        void StartReleaseMatchCheck()
        {
            if (!BuildInfo.IsBeta) return;
            Thread thread = new Thread(delegate()
            {
                bool match;
                try { match = UpdateChecker.BetaMatchesProdLatest(); }
                catch { match = false; }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (IsDisposed) return;
                        if (matchLabel.Visible == match) return;
                        matchLabel.Visible = match;
                        LayoutContent();
                    });
                }
                catch { }
            });
            thread.IsBackground = true;
            thread.Start();
        }

        // Deletes every dismissed-popup flag file. The button stays disabled
        // until something is dismissed again (in a later session).
        void ResetPopupsClicked(object sender, EventArgs e)
        {
            try
            {
                DismissedPopups.Reset(dismissedPopupFiles);
                foreach (string f in dismissedPopupFiles ?? new string[0])
                    DebugLog.LogSettingsFile(f, "about-reset-dismissed-popups");
                resetPopupsButton.Enabled = DismissedPopups.AnyDismissed(dismissedPopupFiles);
                SetStatus(ResetPopupsDone);
            }
            catch (Exception ex)
            {
                resetPopupsButton.Enabled = DismissedPopups.AnyDismissed(dismissedPopupFiles);
                SetStatus("Could not reset the popups: " + ex.Message);
            }
        }

        bool ReadLaunchCheckEnabled()
        {
            try
            {
                if (!SettingsStore.Exists(updateCheckFile)) return true;
                return !string.Equals(
                    SettingsStore.ReadAllText(updateCheckFile).Trim(), "manual", StringComparison.OrdinalIgnoreCase);
            }
            catch { return true; }
        }

        bool WriteLaunchCheckMode(string mode)
        {
            try
            {
                string dir = Path.GetDirectoryName(updateCheckFile);
                if (!string.IsNullOrEmpty(dir)) SettingsStore.EnsureDirectory(dir);
                SettingsStore.WriteAllText(updateCheckFile, mode);
                return true;
            }
            catch (Exception ex)
            {
                SetStatus("Could not save the update setting: " + ex.Message);
                return false;
            }
        }

        void SetLaunchCheckSilently(bool value)
        {
            settingLaunchCheck = true;
            try { launchCheckBox.Checked = value; }
            finally { settingLaunchCheck = false; }
        }

        // Update checkbox (installed and portable): turning checks ON needs consent to the installer's
        // privacy text (Cancel reverts); turning them OFF saves "manual" at once.
        void LaunchCheckChanged(object sender, EventArgs e)
        {
            if (settingLaunchCheck) return;
            if (launchCheckBox.Checked)
            {
                bool agreed;
                using (PrivacyConsentForm consent = new PrivacyConsentForm(dark, sc))
                    agreed = consent.ShowDialog(this) == DialogResult.OK;
                if (!agreed || !WriteLaunchCheckMode("auto"))
                {
                    SetLaunchCheckSilently(false);
                    return;
                }
                SetStatus("Updates will now be checked at launch.");
            }
            else
            {
                if (!WriteLaunchCheckMode("manual"))
                {
                    SetLaunchCheckSilently(true);
                    return;
                }
                SetStatus("Automatic update checks are off. Use Check for updates any time.");
            }
        }

        static bool TryGetHttpsUrl(string value, out Uri uri)
        {
            uri = null;
            Uri parsed;
            if (string.IsNullOrWhiteSpace(value)
                || !Uri.TryCreate(value, UriKind.Absolute, out parsed)
                || !string.Equals(
                    parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrEmpty(parsed.Host))
                return false;

            uri = parsed;
            return true;
        }

        void CheckUpdates(object sender, EventArgs e)
        {
            StartReleaseMatchCheck();
            checkButton.Enabled = false;
            SetStatus("Checking...");
            Thread thread = new Thread(delegate()
            {
                UpdateInfo info;
                try { info = UpdateChecker.Check(); }
                catch (Exception ex)
                {
                    info = new UpdateInfo
                    {
                        Error = UpdateChecker.DescribeError(ex),
                        IsNewer = false
                    };
                }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (IsDisposed) return;
                        checkButton.Enabled = true;
                        if (!info.IsNewer)
                        {
                            SetStatus(string.IsNullOrEmpty(info.Error)
                                ? "You're on the latest version (" + BuildInfo.DisplayVersion + ")."
                                : info.Error);
                            return;
                        }

                        availableUpdate = info;
                        SetStatus("Version " + VersionText.ForDisplay(info.RemoteVersion) + " is available.");
                        checkButton.Text = "Update now";
                        checkButton.Click -= CheckUpdates;
                        checkButton.Click += UpdateNow;
                        LayoutContent();
                    });
                }
                catch { }
            });
            thread.IsBackground = true;
            thread.Start();
        }

        void UpdateNow(object sender, EventArgs e)
        {
            if (availableUpdate == null) return;
            checkButton.Enabled = false;
            SetStatus("Downloading. The app will restart when it is ready.");
            Thread thread = new Thread(delegate()
            {
                try
                {
                    UpdateChecker.DownloadAndRestart();
                    try { BeginInvoke((MethodInvoker)delegate { Application.Exit(); }); }
                    catch { }
                }
                catch (Exception ex)
                {
                    try
                    {
                        BeginInvoke((MethodInvoker)delegate
                        {
                            if (IsDisposed) return;
                            SetStatus(UpdateChecker.DescribeError(ex));
                            checkButton.Enabled = true;
                        });
                    }
                    catch { }
                }
            });
            thread.IsBackground = true;
            thread.Start();
        }
    }

    // Shows the installer's privacy text (installer/privacy.txt, embedded at build
    // time as IPbind.privacy.txt so both are identical). "I Agree" returns OK.
    sealed class PrivacyConsentForm : Form
    {
        readonly float sc;
        readonly bool dark;

        public PrivacyConsentForm(bool dark, float scale)
        {
            DebugLog.WatchForm(this);
            this.dark = dark;
            sc = scale > 0f ? scale : 1f;
            Text = BuildInfo.AppName + " privacy";
            Font = new Font("Segoe UI", 9F);
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = Z(520, 400);

            Label intro = new Label();
            intro.Text = "Please read how " + BuildInfo.AppName + " uses the network before turning on update checks at launch.";
            intro.Location = P(16, 12);
            intro.Size = Z(488, 40);
            intro.TextAlign = ContentAlignment.MiddleLeft;

            TextBox text = new TextBox();
            text.Multiline = true;
            text.ReadOnly = true;
            text.WordWrap = true;
            text.ScrollBars = ScrollBars.Vertical;
            text.Location = P(16, 58);
            text.Size = Z(488, 282);
            text.Text = ReadPrivacyText();
            text.TabStop = false;

            Button agree = new Button();
            agree.Text = "I Agree";
            agree.DialogResult = DialogResult.OK;
            agree.Location = P(300, 354);
            agree.Size = Z(100, 32);

            Button cancel = new Button();
            cancel.Text = "Cancel";
            cancel.DialogResult = DialogResult.Cancel;
            cancel.Location = P(406, 354);
            cancel.Size = Z(98, 32);
            CancelButton = cancel;

            Controls.Add(intro);
            Controls.Add(text);
            Controls.Add(agree);
            Controls.Add(cancel);

            if (dark)
            {
                BackColor = Color.FromArgb(32, 32, 32);
                ForeColor = Color.FromArgb(230, 230, 230);
                intro.ForeColor = ForeColor;
                text.BackColor = Color.FromArgb(24, 24, 24);
                text.ForeColor = ForeColor;
                text.BorderStyle = BorderStyle.FixedSingle;
                foreach (Button b in new Button[] { agree, cancel })
                {
                    b.FlatStyle = FlatStyle.Flat;
                    b.BackColor = Color.FromArgb(50, 50, 50);
                    b.ForeColor = ForeColor;
                    b.FlatAppearance.BorderColor = Color.FromArgb(80, 80, 80);
                }
            }
            Shown += delegate { cancel.Focus(); text.Select(0, 0); };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            WindowTheme.ApplyTitleBar(this, dark);
        }

        int U(int value) { return (int)Math.Round(value * sc); }
        Point P(int x, int y) { return new Point(U(x), U(y)); }
        Size Z(int width, int height) { return new Size(U(width), U(height)); }

        static string ReadPrivacyText()
        {
            try
            {
                using (Stream s = typeof(PrivacyConsentForm).Assembly
                    .GetManifestResourceStream("IPbind.privacy.txt"))
                {
                    if (s != null)
                        using (StreamReader r = new StreamReader(s, Encoding.UTF8, true))
                            return r.ReadToEnd().Replace("\r\n", "\n").Replace("\n", "\r\n").Trim();
                }
            }
            catch { }
            return "The privacy notice could not be loaded. See the Privacy section at https://ipbind.com/#privacy";
        }
    }

    // 2.3.165 (RC pass list item 3): reads the helper's update-error.txt once.
    // Returns the failure details (without the helper's "Update failed: " prefix),
    // or null when there is no file. The file is deleted before anything is shown;
    // a file that cannot be deleted is still reported, with a debug-log WARN.
    static class UpdateErrorNotice
    {
        public const string FileName = "update-error.txt";
        public const string Heading = "Update failed";
        const int MaxChars = 2000;

        public static string Take(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return null;
            string path = Path.Combine(dir, FileName);
            string text;
            try
            {
                if (!File.Exists(path)) return null;
                text = File.ReadAllText(path);
            }
            catch (Exception ex)
            {
                DebugLog.Warn("could not read " + path + ": " + ex.Message);
                return null;
            }
            try { File.Delete(path); }
            catch (Exception ex) { DebugLog.Warn("could not delete " + path + ": " + ex.Message); }
            text = (text ?? "").Trim();
            const string prefix = "Update failed:";
            if (text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                text = text.Substring(prefix.Length).Trim();
            if (text.Length > MaxChars) text = text.Substring(0, MaxChars);
            if (text.Length == 0) text = "No details were recorded.";
            return text;
        }

        public static string Message(string details)
        {
            return "IPbind couldn\u2019t install the update, so your current version was kept.\r\n\r\nDetails: " + details;
        }
    }

    // Launch popup for a remembered adapter that is not connected. Same dark/light
    // palette, font family, sizes, weights, check box and primary button as the
    // Return-to-DHCP reminder (DhcpReminderForm); standard title bar via
    // WindowTheme.ApplyTitleBar. The caption of "Don't remind me again" uses the
    // same font, size and color as the message above it. Enter, Esc and the X all
    // just close it; the check box is honored however the dialog closes. MainForm
    // owns the once-per-launch rule and the adapter-popup-off.txt setting; the
    // console WARN line is logged by MainForm either way.
    sealed class AdapterMissingForm : PerMonitorDialog
    {
        readonly bool dark;
        readonly Color bodyBack, footerBack, fore, messageColor, primaryBack, primaryFore;
        readonly Label title;
        readonly Label message;
        readonly Panel footer;
        readonly CheckBox dontRemindBox;
        readonly Label dontRemindLabel;
        readonly Button okButton;
        readonly List<Font> fonts = new List<Font>();
        readonly List<Font> retiredFonts = new List<Font>();
        // 2.3.165: false for the one-time "Update failed" notice, which reuses this
        // dialog (same palette, fonts, sizes, weights and OK button) without the
        // "Don't remind me again" row (HideDontRemindRow). Not a constructor
        // argument: a sixth bool parameter made AdapterMemoryTest's reflection
        // CreateInstance(owner, dark, scale, name, null, null) ambiguous.
        bool showDontRemind = true;
        bool layingOut;

        public bool DontRemindAgain { get { return showDontRemind && dontRemindBox.Checked; } }

        public static string MessageFor(string name, string desc, string mac)
        {
            return AdapterMemory.MissingMessage(name, desc, mac);
        }

        public AdapterMissingForm(Form owner, bool dark, float scale, string name, string desc, string mac)
            : this(owner, dark, scale, MessageFor(name, desc, mac)) { }

        // `text` is the already-built MissingMessage (or any body string). The
        // four-argument form is also what TitleBarTest constructs.
        public AdapterMissingForm(Form owner, bool dark, float scale, string text)
            : this(owner, dark, scale, AdapterMemory.Heading("missing"), text) { }

        // 2.3.152: the heading follows the reason (not connected, MAC shared,
        // hidden, changed); the window title is "<app> - <heading>".
        public AdapterMissingForm(Form owner, bool dark, float scale, string heading, string text)
        {
            DebugLog.WatchForm(this);
            this.dark = dark;
            InitScale(scale);
            Text = BuildInfo.AppName + " - " + heading;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            try { Icon = owner.Icon; } catch { }

            if (dark)
            {
                bodyBack = Color.FromArgb(0x2B, 0x2B, 0x2B);
                footerBack = Color.FromArgb(0x20, 0x20, 0x20);
                fore = Color.White;
                messageColor = Color.FromArgb(0xE4, 0xE4, 0xE4);
                primaryBack = Color.FromArgb(0x60, 0xCD, 0xFF);
                primaryFore = Color.FromArgb(0x10, 0x10, 0x10);
            }
            else
            {
                bodyBack = Color.FromArgb(0xF5, 0xF5, 0xF5);
                footerBack = Color.FromArgb(0xEB, 0xEB, 0xEB);
                fore = Color.FromArgb(0x1A, 0x1A, 0x1A);
                messageColor = Color.FromArgb(0x2A, 0x2A, 0x2A);
                primaryBack = Color.FromArgb(25, 90, 160);
                primaryFore = Color.White;
            }
            BackColor = bodyBack;
            ForeColor = fore;
            Font = MakeFont(9f, FontStyle.Regular, false);

            title = MakeLabel();
            title.Text = heading;
            message = MakeLabel();
            message.Text = KeepMacsTogether(text);
            Controls.Add(title);
            Controls.Add(message);

            footer = new Panel();
            footer.BackColor = footerBack;
            footer.Paint += delegate(object sender, PaintEventArgs e)
            {
                using (Pen pen = new Pen(dark ? Color.FromArgb(0x1A, 0x1A, 0x1A) : Color.FromArgb(0xD0, 0xD0, 0xD0)))
                    e.Graphics.DrawLine(pen, 0, 0, footer.Width, 0);
            };
            dontRemindBox = new RoundCheckBox();
            dontRemindBox.UseMnemonic = false;
            dontRemindBox.AutoSize = false;
            dontRemindBox.UseCompatibleTextRendering = false;
            dontRemindLabel = MakeLabel();
            dontRemindLabel.Text = "Don\u2019t remind me again";
            dontRemindLabel.Click += delegate { dontRemindBox.Checked = !dontRemindBox.Checked; };
            okButton = new Button();
            okButton.Text = "OK";
            okButton.DialogResult = DialogResult.OK;
            okButton.FlatStyle = FlatStyle.Flat;
            okButton.FlatAppearance.BorderSize = 1;
            okButton.Cursor = Cursors.Hand;
            footer.Controls.Add(dontRemindBox);
            footer.Controls.Add(dontRemindLabel);
            footer.Controls.Add(okButton);
            Controls.Add(footer);
            AcceptButton = okButton;
            CancelButton = okButton;

            LayoutContent();
            Shown += delegate { FitOnScreen(); okButton.Focus(); };
        }

        // 2.3.165: the "Update failed" notice has no "Don't remind me again" row;
        // the OK button moves up to where that row was.
        public void HideDontRemindRow()
        {
            showDontRemind = false;
            dontRemindBox.Checked = false;
            dontRemindBox.Visible = false;
            dontRemindLabel.Visible = false;
            LayoutContent();
        }

        // Display only (2.3.152): "MAC" never ends a line apart from its address
        // (no-break space). Non-breaking hyphens and word joiners inside the
        // address were tried and dropped: Segoe UI Variable has no glyph for
        // them, so the fallback font drew gaps. The console WARN keeps plain text.
        public static string KeepMacsTogether(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            return Regex.Replace(text, @"MAC ((?:[0-9A-F]{2}-){5}[0-9A-F]{2})", m => "MAC\u00A0" + m.Groups[1].Value);
        }

        Label MakeLabel()
        {
            Label label = new Label();
            label.AutoSize = false;
            label.UseMnemonic = false;
            label.BackColor = Color.Transparent;
            return label;
        }

        Font MakeFont(float px, FontStyle style, bool semibold)
        {
            Font font = NewUiFont(px * sc, style, semibold);
            fonts.Add(font);
            return font;
        }

        // A Label draws with its own padding and wrapping rules, so ask the Label
        // itself how tall it needs to be at this width (font already set).
        static int LabelHeight(Label label, int width)
        {
            return Math.Max(label.GetPreferredSize(new Size(width, 0)).Height, label.Font.Height);
        }

        protected override void LayoutContent()
        {
            if (layingOut) return;
            layingOut = true;
            try
            {
                List<Font> previousFonts = new List<Font>(fonts);
                fonts.Clear();
                Font fontTitle = MakeFont(22f, FontStyle.Regular, true);
                Font fontText = MakeFont(15f, FontStyle.Regular, false);
                Font fontButton = MakeFont(14f, FontStyle.Regular, true);
                Font = MakeFont(9f, FontStyle.Regular, false);

                title.Font = fontTitle;
                title.ForeColor = fore;
                message.Font = fontText;
                message.ForeColor = messageColor;
                dontRemindBox.Font = fontText;
                dontRemindBox.ForeColor = messageColor;
                dontRemindBox.BackColor = footerBack;
                dontRemindBox.Text = "";
                RoundCheckBox round = dontRemindBox as RoundCheckBox;
                if (round != null) round.ApplyDialogColors(footerBack, fore, primaryBack, primaryFore, dark);
                dontRemindLabel.Font = fontText;
                dontRemindLabel.ForeColor = messageColor;
                dontRemindBox.AccessibleName = dontRemindLabel.Text;
                okButton.Font = fontButton;
                okButton.BackColor = primaryBack;
                okButton.ForeColor = primaryFore;
                okButton.FlatAppearance.BorderColor = primaryBack;

                int padX = U(32), padY = U(28), gap = U(14);
                int footerPadX = U(32), footerPadTop = U(18), footerPadBot = U(22), footerGap = U(16);
                int width = U(520);
                Rectangle work = CurrentWorkArea();
                width = Math.Min(width, Math.Max(U(360), work.Width - ChromeSize().Width - 4));
                int inner = width - 2 * padX;

                int y = padY;
                int titleH = LabelHeight(title, inner);
                title.Location = new Point(padX, y);
                title.Size = new Size(inner, titleH);
                y += titleH + gap;
                int msgH = LabelHeight(message, inner);
                message.Location = new Point(padX, y);
                message.Size = new Size(inner, msgH);
                y += msgH + padY;
                int bodyBottom = y;

                int chkBox = U(20);
                int ring = RoundCheckBox.RingFor(sc);
                int textX = footerPadX + chkBox + U(12);
                int textW = width - footerPadX - textX;
                int capH = LabelHeight(dontRemindLabel, textW);
                int firstH = capH;
                int rowH = Math.Max(chkBox, capH + U(6));
                dontRemindLabel.Location = new Point(textX, footerPadTop);
                dontRemindLabel.Size = new Size(textW, rowH);
                dontRemindBox.Size = new Size(chkBox + 2 * ring, chkBox + 2 * ring);
                dontRemindBox.Location = new Point(footerPadX - ring, footerPadTop + (firstH - chkBox) / 2 - ring);
                dontRemindBox.CheckAlign = ContentAlignment.MiddleLeft;
                dontRemindBox.TextAlign = ContentAlignment.MiddleLeft;

                int btnW = U(150), btnH = U(40);
                int btnY = showDontRemind ? footerPadTop + rowH + footerGap : footerPadTop;
                int footerH = btnY + btnH + footerPadBot;
                footer.Location = new Point(0, bodyBottom);
                footer.Size = new Size(width, footerH);
                okButton.Size = new Size(btnW, btnH);
                okButton.Location = new Point(width - footerPadX - btnW, btnY);

                SetLayoutClientSize(new Size(width, bodyBottom + footerH));
                retiredFonts.AddRange(previousFonts);
            }
            finally { layingOut = false; }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            WindowTheme.ApplyTitleBar(this, dark);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                foreach (Font font in fonts) font.Dispose();
                fonts.Clear();
                foreach (Font font in retiredFonts) font.Dispose();
                retiredFonts.Clear();
            }
            base.Dispose(disposing);
        }
    }

    // Shared main-window button captions. The DHCP reminder popup reads these
    // so the intro, replica and acknowledgement always match the real buttons.
    static class UiCopy
    {
        public const string ApplyButton = "Apply Static IPs";
        public const string DhcpButton = "Return to DHCP";
        public static readonly Color ApplyButtonBack = Color.FromArgb(46, 125, 50);
        public static readonly Color DhcpButtonBack = Color.FromArgb(25, 90, 160);
    }

    // Startup reminder: static addresses stay on the adapter until Return to DHCP.
    // Shown at launch until the user clicks Continue with "Don't show this again"
    // ticked (MainForm then writes dhcp-reminder-dismissed.txt in the settings folder).
    // Continue (and Enter) stay inactive until the acknowledgement is ticked. Exit is
    // always available: Exit IPbind, Esc, the title-bar X and Alt+F4 all return Cancel,
    // and MainForm then closes IPbind without touching any adapter or saving the
    // opt-out. Laid out in code from the real DPI scale; fonts, icons and the replica
    // are drawn in pixels at that scale. WM_DPICHANGED / DpiChanged re-lays out the
    // dialog if it moves to a monitor at a different scale. Standard title bar (no
    // WM_NCCALCSIZE). FixedDialog, so DWMWA_BORDER_COLOR-while-maximized does not apply.
    sealed class DhcpReminderForm : PerMonitorDialog
    {
        readonly bool dark;
        readonly Color bodyBack, footerBack, panelBack, panelBorder, fore, muted, introColor, amber, amberInk;
        readonly Color primaryBack, primaryFore, primaryDisabledBack, primaryDisabledBorder, primaryDisabledFore;
        readonly Color secondaryBack, secondaryBorder, secondaryFore;

        readonly VectorIcon warningIcon;
        readonly Label eyebrow;
        readonly Label title;
        readonly RunsLabel intro;
        readonly Panel card;
        readonly ButtonReplica replica;
        readonly Label cardHead;
        readonly Label cardDesc;
        readonly Label lead;
        readonly VectorIcon[] rowIcons;
        readonly Label[] rowHeads;
        readonly Label[] rowDescs;
        readonly Panel footer;
        readonly CheckBox understandBox;
        readonly CheckBox dontShowBox;
        readonly Label understandLabel;
        readonly Label dontShowLabel;
        readonly Button continueButton;
        readonly Button exitButton;

        readonly List<Font> fonts = new List<Font>();
        readonly List<Font> retiredFonts = new List<Font>();
        Font fontEyebrow, fontTitle, fontIntro, fontIntroBold, fontBody, fontBodyBold, fontSmall, fontButton, fontButtonRegular, fontReplica;
        bool layingOut;

        public bool DontShowAgain { get { return dontShowBox.Checked; } }

        public DhcpReminderForm(Form owner, bool dark, float scale)
        {
            DebugLog.WatchForm(this);
            this.dark = dark;
            InitScale(scale);
            Text = BuildInfo.AppName + " - Before you start";
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            KeyPreview = true;
            try { Icon = owner.Icon; } catch { }

            if (dark)
            {
                // Spec dark palette; replica uses the real main-window button color.
                bodyBack = Color.FromArgb(0x2B, 0x2B, 0x2B);
                footerBack = Color.FromArgb(0x20, 0x20, 0x20);
                panelBack = Color.FromArgb(0x1F, 0x1F, 0x1F);
                panelBorder = Color.FromArgb(0x3A, 0x3A, 0x3A);
                fore = Color.White;
                introColor = Color.FromArgb(0xE4, 0xE4, 0xE4);
                muted = Color.FromArgb(0xC8, 0xC8, 0xC8);
                amber = Color.FromArgb(0xFF, 0xC8, 0x3D);
                amberInk = Color.FromArgb(0x1F, 0x1F, 0x1F);
                primaryBack = Color.FromArgb(0x60, 0xCD, 0xFF);
                primaryFore = Color.FromArgb(0x10, 0x10, 0x10);
                primaryDisabledBack = Color.FromArgb(0x2A, 0x2A, 0x2A);
                primaryDisabledBorder = Color.FromArgb(0x38, 0x38, 0x38);
                primaryDisabledFore = Color.FromArgb(0x8C, 0x8C, 0x8C);
                secondaryBack = Color.FromArgb(0x33, 0x33, 0x33);
                secondaryBorder = Color.FromArgb(0x4A, 0x4A, 0x4A);
                secondaryFore = Color.White;
            }
            else
            {
                // Light variant: app-like light surfaces, darker amber for contrast.
                bodyBack = Color.FromArgb(0xF5, 0xF5, 0xF5);
                footerBack = Color.FromArgb(0xEB, 0xEB, 0xEB);
                panelBack = Color.White;
                panelBorder = Color.FromArgb(0xC8, 0xC8, 0xC8);
                fore = Color.FromArgb(0x1A, 0x1A, 0x1A);
                introColor = Color.FromArgb(0x2A, 0x2A, 0x2A);
                muted = Color.FromArgb(0x5A, 0x5A, 0x5A);
                amber = Color.FromArgb(156, 92, 0);
                amberInk = Color.White;
                primaryBack = Color.FromArgb(25, 90, 160);
                primaryFore = Color.White;
                primaryDisabledBack = Color.FromArgb(0xE0, 0xE0, 0xE0);
                primaryDisabledBorder = Color.FromArgb(0xC0, 0xC0, 0xC0);
                primaryDisabledFore = Color.FromArgb(0x8A, 0x8A, 0x8A);
                secondaryBack = Color.FromArgb(0xF7, 0xF7, 0xF7);
                secondaryBorder = Color.FromArgb(0xB0, 0xB0, 0xB0);
                secondaryFore = fore;
            }

            BackColor = bodyBack;
            ForeColor = fore;
            Font = MakeFont(9f, FontStyle.Regular);

            warningIcon = new VectorIcon(VectorIcon.Kind.Warning, amber, amberInk, bodyBack);
            eyebrow = MakeLabel();
            eyebrow.Text = "BEFORE YOU START";
            title = MakeLabel();
            title.Text = "Return to DHCP before joining a live network";
            intro = new RunsLabel();
            Controls.Add(warningIcon);
            Controls.Add(eyebrow);
            Controls.Add(title);
            Controls.Add(intro);

            card = new Panel();
            card.BackColor = panelBack;
            card.Paint += PaintCardBorder;
            replica = new ButtonReplica();
            cardHead = MakeLabel();
            cardHead.Text = "Look for this button in the main window";
            cardDesc = MakeLabel();
            cardDesc.Text = "Clicking it removes the addresses you bound and returns your selected interface to DHCP, ready for a live network.";
            card.Controls.Add(replica);
            card.Controls.Add(cardHead);
            card.Controls.Add(cardDesc);
            Controls.Add(card);

            lead = MakeLabel();
            lead.Text = "If you skip it and plug into a live network (office, home, or public):";
            Controls.Add(lead);

            string[] heads = new string[]
            {
                "Your laptop may not have internet",
                "You could knock an existing device offline",
                "You could set off security alerts"
            };
            string[] descs = new string[]
            {
                "No web, email, or network drives until the addresses are removed.",
                "One of your addresses may already belong to something on that network.",
                "Network admins may block your laptop until it\u2019s sorted out."
            };
            VectorIcon.Kind[] kinds = new VectorIcon.Kind[]
            {
                VectorIcon.Kind.NoInternet,
                VectorIcon.Kind.Devices,
                VectorIcon.Kind.Shield
            };
            rowIcons = new VectorIcon[3];
            rowHeads = new Label[3];
            rowDescs = new Label[3];
            for (int i = 0; i < 3; i++)
            {
                rowIcons[i] = new VectorIcon(kinds[i], amber, amberInk, bodyBack);
                rowHeads[i] = MakeLabel();
                rowHeads[i].Text = heads[i];
                rowDescs[i] = MakeLabel();
                rowDescs[i].Text = descs[i];
                Controls.Add(rowIcons[i]);
                Controls.Add(rowHeads[i]);
                Controls.Add(rowDescs[i]);
            }

            footer = new Panel();
            footer.BackColor = footerBack;
            footer.Paint += delegate(object sender, PaintEventArgs e)
            {
                int y = 0;
                using (Pen pen = new Pen(dark ? Color.FromArgb(0x1A, 0x1A, 0x1A) : Color.FromArgb(0xD0, 0xD0, 0xD0)))
                    e.Graphics.DrawLine(pen, 0, y, footer.Width, y);
            };
            understandBox = new RoundCheckBox();
            understandBox.UseMnemonic = false;
            understandBox.AutoSize = false;
            understandBox.UseCompatibleTextRendering = false;
            understandBox.CheckedChanged += delegate { ApplyContinueState(); };
            understandLabel = MakeLabel();
            understandLabel.Click += delegate { understandBox.Checked = !understandBox.Checked; };
            dontShowBox = new RoundCheckBox();
            dontShowBox.UseMnemonic = false;
            dontShowBox.AutoSize = false;
            dontShowBox.UseCompatibleTextRendering = false;
            dontShowLabel = MakeLabel();
            dontShowLabel.Text = "Don\u2019t show this again";
            dontShowLabel.Click += delegate { dontShowBox.Checked = !dontShowBox.Checked; };
            continueButton = new Button();
            continueButton.Text = "Continue";
            continueButton.Enabled = false;
            continueButton.DialogResult = DialogResult.OK;
            continueButton.FlatStyle = FlatStyle.Flat;
            continueButton.FlatAppearance.BorderSize = 1;
            continueButton.Cursor = Cursors.Hand;
            exitButton = new Button();
            exitButton.Text = "Exit IPbind";
            exitButton.DialogResult = DialogResult.Cancel;
            exitButton.FlatStyle = FlatStyle.Flat;
            exitButton.FlatAppearance.BorderSize = 1;
            exitButton.Cursor = Cursors.Hand;
            footer.Controls.Add(understandBox);
            footer.Controls.Add(understandLabel);
            footer.Controls.Add(dontShowBox);
            footer.Controls.Add(dontShowLabel);
            footer.Controls.Add(continueButton);
            footer.Controls.Add(exitButton);
            Controls.Add(footer);
            AcceptButton = continueButton;
            CancelButton = exitButton;

            LayoutContent();
            Shown += delegate
            {
                FitOnScreen();
                understandBox.Focus();
            };
        }

        Label MakeLabel()
        {
            Label label = new Label();
            label.AutoSize = false;
            label.UseMnemonic = false;
            label.BackColor = Color.Transparent;
            return label;
        }

        Font MakeFont(float px, FontStyle style)
        {
            // Spec typography is in CSS pixels at 96 DPI. Multiply by sc so a
            // test scale on a 96-DPI machine and a real system-DPI scale both
            // render at the intended size (not points, which would be 33% larger).
            Font font = NewUiFont(px * sc, style, false);
            fonts.Add(font);
            return font;
        }

        Font MakeSemibold(float px)
        {
            Font font = NewUiFont(px * sc, FontStyle.Regular, true);
            fonts.Add(font);
            return font;
        }

        void DisposeFonts()
        {
            foreach (Font font in fonts) font.Dispose();
            fonts.Clear();
            foreach (Font font in retiredFonts) font.Dispose();
            retiredFonts.Clear();
        }

        const TextFormatFlags WrapFlags = TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl |
            TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

        Size MeasureWrap(string text, Font font, int maxWidth)
        {
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
            {
                Size size = TextRenderer.MeasureText(g, text, font, new Size(maxWidth, int.MaxValue), WrapFlags);
                if (size.Width < 1) size.Width = maxWidth;
                if (size.Height < font.Height) size.Height = font.Height;
                return size;
            }
        }

        Size MeasureLine(string text, Font font)
        {
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
            {
                Size size = TextRenderer.MeasureText(g, text, font, new Size(int.MaxValue, int.MaxValue),
                    TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
                if (size.Height < font.Height) size.Height = font.Height;
                return size;
            }
        }

        int MaxClientHeight()
        {
            // The real work area of the dialog's monitor, in device pixels. No fixed
            // pixel cap: a 1040 px cap here made a 4K screen at 175% or 200% look
            // like a full 1080p one, so the dialog widened when it already fit.
            Rectangle work = CurrentWorkArea();
            int chromeH = ChromeSize().Height;
            return Math.Max(U(360), work.Height - chromeH - 16);
        }


        protected override void LayoutContent()
        {
            if (layingOut) return;
            layingOut = true;
            try
            {
                List<Font> previousFonts = new List<Font>(fonts);
                fonts.Clear();
                fontEyebrow = MakeSemibold(12f);
                fontTitle = MakeSemibold(22f);
                fontIntro = MakeFont(15f, FontStyle.Regular);
                fontIntroBold = MakeSemibold(15f);
                fontBody = MakeSemibold(15f);
                fontBodyBold = MakeSemibold(15f);
                fontSmall = MakeFont(13f, FontStyle.Regular);
                fontButton = MakeSemibold(14f);
                fontButtonRegular = MakeFont(14f, FontStyle.Regular);
                fontReplica = MakeFont(15f, FontStyle.Bold);
                Font = MakeFont(9f, FontStyle.Regular);

                eyebrow.Font = fontEyebrow;
                eyebrow.ForeColor = amber;
                title.Font = fontTitle;
                title.ForeColor = fore;
                cardHead.Font = fontBody;
                cardHead.ForeColor = fore;
                cardDesc.Font = fontSmall;
                cardDesc.ForeColor = muted;
                lead.Font = MakeFont(14f, FontStyle.Regular);
                lead.ForeColor = muted;
                for (int i = 0; i < 3; i++)
                {
                    rowHeads[i].Font = fontBody;
                    rowHeads[i].ForeColor = fore;
                    rowDescs[i].Font = fontSmall;
                    rowDescs[i].ForeColor = muted;
                }
                Font fontCheck = MakeFont(14f, FontStyle.Regular);
                understandBox.Font = fontCheck;
                understandBox.ForeColor = fore;
                understandBox.BackColor = footerBack;
                understandBox.Text = "";
                StyleCheck(understandBox);
                understandLabel.Font = fontCheck;
                understandLabel.ForeColor = fore;
                understandLabel.BackColor = Color.Transparent;
                understandLabel.Text = "I\u2019ll click " + UiCopy.DhcpButton + " before I plug into a live network";
                understandBox.AccessibleName = understandLabel.Text;
                dontShowBox.Font = fontCheck;
                dontShowBox.ForeColor = muted;
                dontShowBox.BackColor = footerBack;
                dontShowBox.Text = "";
                StyleCheck(dontShowBox);
                dontShowLabel.Font = fontCheck;
                dontShowLabel.ForeColor = muted;
                dontShowLabel.BackColor = Color.Transparent;
                dontShowLabel.Text = "Don\u2019t show this again";
                dontShowBox.AccessibleName = dontShowLabel.Text;
                continueButton.Font = fontButton;
                exitButton.Font = fontButtonRegular;
                exitButton.BackColor = secondaryBack;
                exitButton.ForeColor = secondaryFore;
                exitButton.FlatAppearance.BorderColor = secondaryBorder;
                ApplyContinueState();

                intro.Clear();
                intro.AddRun("The addresses you bind using this app stay on your selected interface until you click the ", fontIntro, introColor);
                intro.AddRun(UiCopy.DhcpButton, fontIntroBold, fore);
                intro.AddRun(" button.", fontIntro, introColor);

                replica.SetCaption(UiCopy.DhcpButton, fontReplica, UiCopy.DhcpButtonBack, Color.White, sc);

                // Tighten the spacing first; if it still does not fit the work area
                // (200% on a 1080p screen), widen the dialog so text wraps less.
                float tighten = 1f;
                int extraW = 0;
                const int maxAttempts = 40;
                for (int attempt = 0; attempt < maxAttempts; attempt++)
                {
                    int padX = LerpPad(32, 20, tighten);
                    int padY = LerpPad(28, 14, tighten);
                    int gap = LerpPad(20, 10, tighten);
                    int listGap = LerpPad(14, 8, tighten);
                    int footerPadX = LerpPad(32, 20, tighten);
                    int footerPadTop = LerpPad(18, 10, tighten);
                    int footerPadBot = LerpPad(22, 12, tighten);
                    int footerGap = LerpPad(16, 8, tighten);
                    int cardPadX = LerpPad(18, 12, tighten);
                    int cardPadY = LerpPad(16, 10, tighten);
                    int cardGap = LerpPad(18, 12, tighten);
                    int width = U(640) + extraW;
                    int maxW = width;
                    {
                        Rectangle work = CurrentWorkArea();
                        int chromeW = ChromeSize().Width;
                        maxW = Math.Max(U(420), work.Width - chromeW - 4);
                    }
                    if (width > maxW) width = maxW;
                    int inner = width - 2 * padX;

                    int y = padY;
                    int iconSize = U(36);
                    warningIcon.SetScale(iconSize, iconSize);
                    Size eyeSize = MeasureLine(eyebrow.Text, fontEyebrow);
                    Size titleSize = MeasureWrap(title.Text, fontTitle, inner - iconSize - U(14));
                    int headTextH = eyeSize.Height + U(2) + titleSize.Height;
                    int headH = Math.Max(iconSize, headTextH);
                    warningIcon.Location = new Point(padX, y + (headH - iconSize) / 2);
                    int textLeft = padX + iconSize + U(14);
                    int textW = inner - iconSize - U(14);
                    eyebrow.Location = new Point(textLeft, y + (headH - headTextH) / 2);
                    eyebrow.Size = new Size(textW, eyeSize.Height);
                    title.Location = new Point(textLeft, eyebrow.Bottom + U(2));
                    title.Size = new Size(textW, titleSize.Height);
                    y += headH + gap;

                    intro.Location = new Point(padX, y);
                    intro.FitWidth(inner);
                    y += intro.Height + gap;

                    replica.Recalculate();
                    Size headNeed = MeasureWrap(cardHead.Text, fontBody, Math.Max(U(80), inner - 2 * cardPadX - replica.Width - cardGap));
                    Size descNeed = MeasureWrap(cardDesc.Text, fontSmall, Math.Max(U(80), inner - 2 * cardPadX - replica.Width - cardGap));
                    int cardTextH = headNeed.Height + U(1) + descNeed.Height;
                    int cardH = Math.Max(replica.Height, cardTextH) + 2 * cardPadY;
                    card.Location = new Point(padX, y);
                    card.Size = new Size(inner, cardH);
                    replica.Location = new Point(cardPadX, cardPadY + (cardH - 2 * cardPadY - replica.Height) / 2);
                    int cardTextX = cardPadX + replica.Width + cardGap;
                    int cardTextW = inner - cardTextX - cardPadX;
                    if (cardTextW < U(80)) cardTextW = U(80);
                    headNeed = MeasureWrap(cardHead.Text, fontBody, cardTextW);
                    descNeed = MeasureWrap(cardDesc.Text, fontSmall, cardTextW);
                    cardTextH = headNeed.Height + U(1) + descNeed.Height;
                    int cardTextY = cardPadY + Math.Max(0, (cardH - 2 * cardPadY - cardTextH) / 2);
                    cardHead.Location = new Point(cardTextX, cardTextY);
                    cardHead.Size = new Size(cardTextW, headNeed.Height);
                    cardDesc.Location = new Point(cardTextX, cardHead.Bottom + U(1));
                    cardDesc.Size = new Size(cardTextW, descNeed.Height);
                    y += cardH + gap;

                    Size leadNeed = MeasureWrap(lead.Text, lead.Font, inner);
                    lead.Location = new Point(padX, y);
                    lead.Size = new Size(inner, leadNeed.Height);
                    y += lead.Height + listGap;

                    int rowIcon = U(22);
                    int rowTextX = padX + rowIcon + U(14);
                    int rowTextW = width - padX - rowTextX;
                    for (int i = 0; i < 3; i++)
                    {
                        rowIcons[i].SetScale(rowIcon, rowIcon);
                        Size rh = MeasureWrap(rowHeads[i].Text, fontBody, rowTextW);
                        Size rd = MeasureWrap(rowDescs[i].Text, fontSmall, rowTextW);
                        int rowH = Math.Max(rowIcon, rh.Height + U(1) + rd.Height);
                        rowIcons[i].Location = new Point(padX, y + U(1));
                        rowHeads[i].Location = new Point(rowTextX, y);
                        rowHeads[i].Size = new Size(rowTextW, rh.Height);
                        rowDescs[i].Location = new Point(rowTextX, rowHeads[i].Bottom + U(1));
                        rowDescs[i].Size = new Size(rowTextW, rd.Height);
                        y += rowH + (i == 2 ? padY : listGap);
                    }

                    int bodyBottom = y;
                    int chkBox = U(20);
                    int btnW = U(150);
                    int btnH = U(40);
                    int ackTextW = width - 2 * footerPadX - chkBox - U(12);
                    int ackH = LayoutCheckRow(understandBox, understandLabel, footerPadX, footerPadTop, ackTextW, chkBox);
                    int againTop = footerPadTop + ackH + U(8);
                    int againH = LayoutCheckRow(dontShowBox, dontShowLabel, footerPadX, againTop, ackTextW, chkBox);
                    int footerH = againTop + againH + footerGap + btnH + footerPadBot;
                    footer.Location = new Point(0, bodyBottom);
                    footer.Size = new Size(width, footerH);
                    int btnY = againTop + againH + footerGap;
                    exitButton.Size = new Size(btnW, btnH);
                    continueButton.Size = new Size(btnW, btnH);
                    exitButton.Location = new Point(width - footerPadX - btnW, btnY);
                    continueButton.Location = new Point(exitButton.Left - U(10) - btnW, btnY);

                    int clientH = bodyBottom + footerH;
                    int maxH = MaxClientHeight();
                    // Widen by at most 240 design px (1520 px at 200%).
                    bool widest = width >= maxW || extraW >= U(240);
                    if (clientH <= maxH || (tighten <= 0.01f && widest) || attempt == maxAttempts - 1)
                    {
                        SetLayoutClientSize(new Size(width, clientH));
                        break;
                    }
                    if (tighten > 0.01f) tighten = Math.Max(0f, tighten - 0.2f);
                    else extraW += U(40);
                }
                // Hold old fonts until Dispose. Freeing them here, while a
                // button paint is still queued, throws GDI+ "Parameter is not valid".
                retiredFonts.AddRange(previousFonts);
            }
            finally { layingOut = false; }
        }

        // Glyph centered on the first line of the label (MiddleLeft when the
        // text is one line; first-line center when it wraps). The caption lives
        // on a Label so it uses the same GDI TextRenderer and weight as body text.
        // The box control is the 20px square plus a focus-ring margin on each side.
        int LayoutCheckRow(CheckBox box, Label caption, int x, int y, int textW, int chkBox)
        {
            Size need = MeasureWrap(caption.Text ?? "", caption.Font, textW);
            int firstH = MeasureLine(caption.Text ?? "Ag", caption.Font).Height;
            int rowH = Math.Max(chkBox, need.Height + U(6));
            caption.Location = new Point(x + chkBox + U(12), y);
            caption.Size = new Size(textW, rowH);
            int boxY = y + (firstH - chkBox) / 2;
            int ring = RoundCheckBox.RingFor(sc);
            box.Size = new Size(chkBox + 2 * ring, chkBox + 2 * ring);
            box.Location = new Point(x - ring, boxY - ring);
            box.CheckAlign = ContentAlignment.MiddleLeft;
            box.TextAlign = ContentAlignment.MiddleLeft;
            return rowH;
        }

        int LerpPad(int full, int min, float tighten)
        {
            return U((int)Math.Round(min + (full - min) * tighten));
        }

        void ApplyContinueState()
        {
            bool on = understandBox.Checked;
            continueButton.Enabled = on;
            if (on)
            {
                continueButton.BackColor = primaryBack;
                continueButton.ForeColor = primaryFore;
                continueButton.FlatAppearance.BorderColor = primaryBack;
                continueButton.Cursor = Cursors.Hand;
            }
            else
            {
                continueButton.BackColor = primaryDisabledBack;
                continueButton.ForeColor = primaryDisabledFore;
                continueButton.FlatAppearance.BorderColor = primaryDisabledBorder;
                continueButton.Cursor = Cursors.Default;
            }
        }

        void PaintCardBorder(object sender, PaintEventArgs e)
        {
            Rectangle r = new Rectangle(0, 0, card.Width - 1, card.Height - 1);
            int rad = Math.Max(1, U(6));
            using (GraphicsPath path = RoundedRect(r, rad))
            using (Pen pen = new Pen(panelBorder))
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.DrawPath(pen, path);
            }
        }

        static GraphicsPath RoundedRect(Rectangle r, int radius)
        {
            int d = radius * 2;
            GraphicsPath path = new GraphicsPath();
            if (d <= 0 || d > r.Width || d > r.Height)
            {
                path.AddRectangle(r);
                return path;
            }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            WindowTheme.ApplyTitleBar(this, dark);
            // Scale stays at the value from the constructor (MainForm's system
            // DPI, or a test scale). A later move to another monitor is handled
            // by WM_DPICHANGED; do not overwrite a simulated scale here.
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) DisposeFonts();
            base.Dispose(disposing);
        }

        void StyleCheck(CheckBox box)
        {
            RoundCheckBox round = box as RoundCheckBox;
            if (round == null) return;
            round.ApplyDialogColors(footerBack, fore, primaryBack, primaryFore, dark);
        }

        // Non-interactive picture of the real Return to DHCP button: same caption,
        // color and typeface, sized to the text, no focus, hover or click.
        sealed class ButtonReplica : Control
        {
            string caption = "";
            Font font;
            Color fill, text;
            float sc = 1f;

            public ButtonReplica()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                    ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                SetStyle(ControlStyles.Selectable, false);
                TabStop = false;
                Cursor = Cursors.Default;
            }

            public void SetCaption(string caption, Font font, Color fill, Color text, float sc)
            {
                this.caption = caption;
                this.font = font;
                this.fill = fill;
                this.text = text;
                this.sc = sc;
                Recalculate();
            }

            public void Recalculate()
            {
                if (font == null)
                {
                    Size = new Size((int)Math.Round(80 * sc), (int)Math.Round(32 * sc));
                    return;
                }
                Size need;
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                    need = TextRenderer.MeasureText(g, caption, font, new Size(int.MaxValue, int.MaxValue),
                        TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
                // Mockup: a 176x60 button with 15px bold text, centered.
                int padX = (int)Math.Round(18 * sc);
                int padY = (int)Math.Round(10 * sc);
                Size = new Size(Math.Max(need.Width + 2 * padX, (int)Math.Round(176 * sc)),
                    Math.Max(need.Height + 2 * padY, (int)Math.Round(60 * sc)));
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                int rad = Math.Max(1, (int)Math.Round(3 * sc));
                Rectangle r = new Rectangle(0, 0, Width, Height);
                using (GraphicsPath path = RoundedRect(new Rectangle(r.X, r.Y, r.Width - 1, r.Height - 1), rad))
                using (SolidBrush brush = new SolidBrush(fill))
                    e.Graphics.FillPath(brush, path);
                if (font != null)
                    TextRenderer.DrawText(e.Graphics, caption, font, ClientRectangle, text,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                        TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            }

            protected override void WndProc(ref Message m)
            {
                const int WM_SETCURSOR = 0x0020, WM_MOUSEMOVE = 0x0200, WM_LBUTTONDOWN = 0x0201,
                    WM_LBUTTONUP = 0x0202, WM_LBUTTONDBLCLK = 0x0203;
                if (m.Msg == WM_SETCURSOR || m.Msg == WM_MOUSEMOVE || m.Msg == WM_LBUTTONDOWN ||
                    m.Msg == WM_LBUTTONUP || m.Msg == WM_LBUTTONDBLCLK)
                {
                    if (m.Msg == WM_SETCURSOR) { m.Result = (IntPtr)1; return; }
                    return;
                }
                base.WndProc(ref m);
            }
        }

        sealed class VectorIcon : Control
        {
            public enum Kind { Warning, NoInternet, Devices, Shield }

            readonly Kind kind;
            readonly Color accent, ink, backdrop;

            public VectorIcon(Kind kind, Color accent, Color ink, Color backdrop)
            {
                this.kind = kind;
                this.accent = accent;
                this.ink = ink;
                this.backdrop = backdrop;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                    ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw, true);
                SetStyle(ControlStyles.Selectable, false);
                TabStop = false;
                BackColor = Color.Transparent;
            }

            public void SetScale(int width, int height)
            {
                Size = new Size(width, height);
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                if (Width < 2 || Height < 2) return;
                float vb = kind == Kind.Warning ? 36f : 22f;
                g.ScaleTransform(Width / vb, Height / vb);
                switch (kind)
                {
                    case Kind.Warning:
                        using (GraphicsPath tri = ParseSvgPath("M18 4.5L33 31H3L18 4.5z"))
                        using (SolidBrush fill = new SolidBrush(accent))
                        using (Pen stroke = new Pen(accent, 3f) { LineJoin = LineJoin.Round })
                        {
                            g.FillPath(fill, tri);
                            g.DrawPath(stroke, tri);
                        }
                        using (Pen stem = new Pen(ink, 3f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                            g.DrawLine(stem, 18f, 14f, 18f, 22f);
                        using (SolidBrush dot = new SolidBrush(ink))
                            g.FillEllipse(dot, 18f - 1.8f, 26.5f - 1.8f, 3.6f, 3.6f);
                        break;
                    case Kind.NoInternet:
                        using (Pen pen = new Pen(accent, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                        {
                            g.DrawEllipse(pen, 11f - 8f, 11f - 8f, 16f, 16f);
                            using (GraphicsPath meridians = ParseSvgPath("M3 11h16M11 3c2.6 2.4 2.6 13.6 0 16M11 3c-2.6 2.4-2.6 13.6 0 16"))
                                g.DrawPath(pen, meridians);
                            using (Pen knock = new Pen(backdrop, 4f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                                g.DrawLine(knock, 4f, 4f, 18f, 18f);
                            g.DrawLine(pen, 4f, 4f, 18f, 18f);
                        }
                        break;
                    case Kind.Devices:
                        using (Pen pen = new Pen(accent, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                        {
                            DrawRoundRect(g, pen, 2.5f, 4f, 7f, 6f, 1f);
                            DrawRoundRect(g, pen, 12.5f, 4f, 7f, 6f, 1f);
                            using (GraphicsPath stand = ParseSvgPath("M6 10v4h10v-4M11 14v4M8 18h6"))
                                g.DrawPath(pen, stand);
                        }
                        break;
                    case Kind.Shield:
                        using (Pen pen = new Pen(accent, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                        {
                            using (GraphicsPath shield = ParseSvgPath("M11 2.5l7 2.5v5.500c0 4.200-2.900 7.400-7 9-4.100-1.600-7-4.800-7-9V5l7-2.500z"))
                                g.DrawPath(pen, shield);
                            using (GraphicsPath bang = ParseSvgPath("M11 7.5v4.500M11 15v.2"))
                                g.DrawPath(pen, bang);
                        }
                        break;
                }
            }

            static void DrawRoundRect(Graphics g, Pen pen, float x, float y, float w, float h, float r)
            {
                using (GraphicsPath path = new GraphicsPath())
                {
                    float d = r * 2f;
                    path.AddArc(x, y, d, d, 180, 90);
                    path.AddArc(x + w - d, y, d, d, 270, 90);
                    path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
                    path.AddArc(x, y + h - d, d, d, 90, 90);
                    path.CloseFigure();
                    g.DrawPath(pen, path);
                }
            }
        }

        static GraphicsPath ParseSvgPath(string d)
        {
            GraphicsPath path = new GraphicsPath();
            path.FillMode = FillMode.Winding;
            List<object> tokens = new List<object>();
            int i = 0;
            while (i < d.Length)
            {
                char c = d[i];
                if (char.IsWhiteSpace(c) || c == ',') { i++; continue; }
                if (char.IsLetter(c)) { tokens.Add(c); i++; continue; }
                int start = i;
                if (c == '+' || c == '-') i++;
                bool dot = false;
                while (i < d.Length)
                {
                    char n = d[i];
                    if (char.IsDigit(n)) { i++; continue; }
                    if (n == '.' && !dot) { dot = true; i++; continue; }
                    break;
                }
                if (i == start || (i == start + 1 && (d[start] == '+' || d[start] == '-')))
                { i++; continue; }
                float value;
                if (float.TryParse(d.Substring(start, i - start), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out value))
                    tokens.Add(value);
            }

            float x = 0, y = 0, sx = 0, sy = 0;
            char cmd = 'M';
            int t = 0;
            while (t < tokens.Count)
            {
                if (tokens[t] is char)
                {
                    cmd = (char)tokens[t];
                    t++;
                    if (cmd == 'z' || cmd == 'Z')
                    {
                        path.CloseFigure();
                        x = sx; y = sy;
                        continue;
                    }
                }
                bool rel = char.IsLower(cmd);
                char op = char.ToUpperInvariant(cmd);
                if (op == 'M' || op == 'L')
                {
                    if (t + 1 >= tokens.Count || !(tokens[t] is float)) break;
                    float nx = (float)tokens[t], ny = (float)tokens[t + 1]; t += 2;
                    if (rel) { nx += x; ny += y; }
                    if (op == 'M') { path.StartFigure(); sx = nx; sy = ny; cmd = rel ? 'l' : 'L'; }
                    else path.AddLine(x, y, nx, ny);
                    x = nx; y = ny;
                }
                else if (op == 'H')
                {
                    if (t >= tokens.Count || !(tokens[t] is float)) break;
                    float nx = (float)tokens[t]; t++;
                    if (rel) nx += x;
                    path.AddLine(x, y, nx, y);
                    x = nx;
                }
                else if (op == 'V')
                {
                    if (t >= tokens.Count || !(tokens[t] is float)) break;
                    float ny = (float)tokens[t]; t++;
                    if (rel) ny += y;
                    path.AddLine(x, y, x, ny);
                    y = ny;
                }
                else if (op == 'C')
                {
                    if (t + 5 >= tokens.Count) break;
                    float x1 = (float)tokens[t], y1 = (float)tokens[t + 1];
                    float x2 = (float)tokens[t + 2], y2 = (float)tokens[t + 3];
                    float x3 = (float)tokens[t + 4], y3 = (float)tokens[t + 5];
                    t += 6;
                    if (rel) { x1 += x; y1 += y; x2 += x; y2 += y; x3 += x; y3 += y; }
                    path.AddBezier(x, y, x1, y1, x2, y2, x3, y3);
                    x = x3; y = y3;
                }
                else break;
            }
            return path;
        }

        // A wrapped line made of differently styled runs (e.g. a bold phrase inside
        // a sentence). Words are measured and drawn with GDI TextRenderer, the same
        // renderer Labels use, so sizes follow the current scale.
        // Measuring MUST use the IDeviceContext overload: on .NET Framework the
        // MeasureText(string, Font, Size, flags) overload drops NoPadding and adds
        // glyph-overhang padding to every word, while DrawText(Graphics, ...) honors
        // NoPadding, so each word was placed several pixels too far right (2.3.125's
        // wide gaps between words).
        sealed class RunsLabel : Control
        {
            sealed class Word
            {
                public string Text;
                public Font Font;
                public Color Color;
                public Point Location;
            }

            readonly List<Word> words = new List<Word>();
            bool pendingSpace;

            const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
                TextFormatFlags.SingleLine;

            public RunsLabel()
            {
                SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.OptimizedDoubleBuffer |
                    ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
                SetStyle(ControlStyles.Selectable, false);
                BackColor = Color.Transparent;
                TabStop = false;
            }

            public void Clear()
            {
                words.Clear();
                pendingSpace = false;
            }

            public void AddRun(string text, Font font, Color color)
            {
                int i = 0;
                while (i < text.Length)
                {
                    if (text[i] == ' ') { pendingSpace = true; i++; continue; }
                    int start = i;
                    while (i < text.Length && text[i] != ' ') i++;
                    Word word = new Word();
                    word.Text = (pendingSpace && words.Count > 0 ? " " : "") + text.Substring(start, i - start);
                    word.Font = font;
                    word.Color = color;
                    words.Add(word);
                    pendingSpace = false;
                }
            }

            // Lays the words out within maxWidth and sizes the control to fit.
            // Never mutate word.Text: a later FitWidth (the tighten loop) may
            // put a word back on the previous line, and a trimmed leading
            // space would be gone ("clickthe Return to DHCP").
            public void FitWidth(int maxWidth)
            {
                int x = 0, y = 0, lineHeight = 0, widest = 0;
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                {
                    foreach (Word word in words)
                    {
                        int fullWidth = Measure(g, word.Text, word.Font);
                        if (x > 0 && x + fullWidth > maxWidth)
                        {
                            y += lineHeight;
                            x = 0;
                            lineHeight = 0;
                            fullWidth = Measure(g, DisplayText(word, true), word.Font);
                        }
                        word.Location = new Point(x, y);
                        x += fullWidth;
                        widest = Math.Max(widest, x);
                        lineHeight = Math.Max(lineHeight, word.Font.Height);
                    }
                }
                Size = new Size(Math.Min(maxWidth, Math.Max(widest + 2, 1)), y + lineHeight + 2);
            }

            static string DisplayText(Word word, bool lineStart)
            {
                if (lineStart && word.Text != null && word.Text.Length > 0 && word.Text[0] == ' ')
                    return word.Text.TrimStart(' ');
                return word.Text;
            }

            static int Measure(Graphics g, string text, Font font)
            {
                return TextRenderer.MeasureText(g, text, font, new Size(int.MaxValue, int.MaxValue), Flags).Width;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                foreach (Word word in words)
                    TextRenderer.DrawText(e.Graphics, DisplayText(word, word.Location.X == 0),
                        word.Font, word.Location, word.Color, Flags);
            }
        }
    }

    // Per-area auto-hide for the console and IP-list vertical bars (2.3.138).
    // Pattern from IXSmon ScrollBarIdleState, implemented as a reserved-gutter
    // overlay so WinForms never toggles ScrollBars / ShowScrollBar (that would
    // change the client width and wrap-shift the text).
    sealed class ScrollBarIdleState
    {
        public static readonly TimeSpan HideAfter = TimeSpan.FromSeconds(5);
        readonly TimeSpan hideAfter;

        public ScrollBarIdleState() : this(DateTime.Now, null) { }

        public ScrollBarIdleState(DateTime now, TimeSpan? hideAfter)
        {
            this.hideAfter = hideAfter.HasValue ? hideAfter.Value : HideAfter;
            Visible = true;
            HideDueAt = now + this.hideAfter;
        }

        public bool Visible { get; private set; }
        public bool PointerOver { get; private set; }
        // Null-equivalent: DateTime.MinValue means no deadline (hovered or already hidden).
        public DateTime HideDueAt { get; private set; }

        public void PointerEntered()
        {
            PointerOver = true;
            Visible = true;
            HideDueAt = DateTime.MinValue;
        }

        public void PointerMoved()
        {
            PointerEntered();
        }

        public void PointerExited(DateTime now)
        {
            PointerOver = false;
            Visible = true;
            HideDueAt = now + hideAfter;
        }

        // Wheel, thumb drag, or keyboard scroll. Does not run for AppendText / auto-scroll.
        public void Scrolled(DateTime now)
        {
            Visible = true;
            HideDueAt = PointerOver ? DateTime.MinValue : now + hideAfter;
        }

        public void Deactivated()
        {
            PointerOver = false;
            Visible = false;
            HideDueAt = DateTime.MinValue;
        }

        // True when Visible flipped. Callers apply only then, never on every tick.
        public bool Tick(DateTime now)
        {
            if (Visible && !PointerOver && HideDueAt != DateTime.MinValue && now >= HideDueAt)
            {
                Visible = false;
                HideDueAt = DateTime.MinValue;
                return true;
            }
            return false;
        }
    }

    static class AutoHideScrollBars
    {
        // Test seam (UiShot scrollhide): when set, the hover checks read this screen
        // point instead of the real cursor, so tests never move the mouse.
        internal static Point? TestCursorOverride = null;

        internal static Point CursorScreenPoint()
        {
            Point? t = TestCursorOverride;
            if (t.HasValue) return t.Value;
            return Cursor.Position;
        }

        public static readonly TimeSpan CheckEvery = TimeSpan.FromMilliseconds(250);
        static readonly List<IAutoHideArea> areas = new List<IAutoHideArea>();
        static System.Windows.Forms.Timer timer;
        static bool filterAdded;

        public static void Register(IAutoHideArea box)
        {
            if (box == null || areas.Contains(box)) return;
            areas.Add(box);
            if (timer == null)
            {
                timer = new System.Windows.Forms.Timer();
                timer.Interval = (int)CheckEvery.TotalMilliseconds;
                timer.Tick += OnTick;
                timer.Start();
            }
            if (!filterAdded)
            {
                Application.AddMessageFilter(new WheelFilter());
                filterAdded = true;
            }
            Form form = box.FindForm();
            if (form != null)
            {
                form.Deactivate -= OnDeactivate;
                form.Deactivate += OnDeactivate;
                form.FormClosed -= OnFormClosed;
                form.FormClosed += OnFormClosed;
            }
        }

        public static void Unregister(IAutoHideArea box)
        {
            areas.Remove(box);
        }

        static void OnTick(object sender, EventArgs e)
        {
            DateTime now = DateTime.Now;
            Point cursor;
            try { cursor = CursorScreenPoint(); }
            catch { return; }
            for (int i = 0; i < areas.Count; i++)
            {
                IAutoHideArea box = areas[i];
                if (box.IsDisposed || !box.IsHandleCreated) continue;
                bool over = box.IsDragging || box.AreaContains(cursor);
                bool changed = false;
                if (over && !box.State.PointerOver)
                {
                    box.State.PointerEntered();
                    changed = true;
                }
                else if (!over && box.State.PointerOver)
                {
                    box.State.PointerExited(now);
                    changed = true;
                }
                if (box.State.Tick(now)) changed = true;
                if (changed) box.ApplyVisibility();
            }
        }

        static void OnDeactivate(object sender, EventArgs e)
        {
            for (int i = 0; i < areas.Count; i++)
            {
                IAutoHideArea box = areas[i];
                if (box.IsDisposed) continue;
                box.State.Deactivated();
                box.ApplyVisibility();
            }
        }

        static void OnFormClosed(object sender, EventArgs e)
        {
            Form form = sender as Form;
            if (form == null) return;
            form.Deactivate -= OnDeactivate;
            form.FormClosed -= OnFormClosed;
            for (int i = areas.Count - 1; i >= 0; i--)
            {
                if (areas[i].FindForm() == form) areas.RemoveAt(i);
            }
        }

        sealed class WheelFilter : IMessageFilter
        {
            const int WM_MOUSEWHEEL = 0x020A;

            public bool PreFilterMessage(ref Message m)
            {
                if (m.Msg != WM_MOUSEWHEEL) return false;
                Point cursor;
                try { cursor = CursorScreenPoint(); }
                catch { return false; }
                for (int i = 0; i < areas.Count; i++)
                {
                    IAutoHideArea box = areas[i];
                    if (box.IsDisposed || !box.IsHandleCreated) continue;
                    if (!box.AreaContains(cursor)) continue;
                    box.HandleWheel(unchecked((int)(m.WParam.ToInt64() & 0xFFFFFFFF)));
                    return true;
                }
                return false;
            }
        }
    }

    // What the auto-hide overlay, the registry, and the UI harness need from a
    // scroll area. The IP list is a TextBox (AutoHideScrollBox) and the console
    // is a RichTextBox (ConsoleBox, 2.3.143) so it can color WARN / ERR / OK.
    // Both share AutoHideCore; the Control members below come from the base class.
    interface IAutoHideArea
    {
        ScrollBarIdleState State { get; }
        bool BarShown { get; }
        int GutterWidth { get; }
        Rectangle OverlayScreenRect { get; }
        Rectangle ThumbScreenRect { get; }
        bool IsDragging { get; set; }
        int DebugPaintCount { get; set; }
        bool AreaContains(Point screen);
        bool CanScroll();
        int FirstVisibleLine();
        int LineCount();
        int VisibleLineCount();
        int MaxFirstLine();
        void LineScroll(int lines);
        void ScrollToFirst(int first);
        void SyncThumbOnly();
        void HandleWheel(int wParam);
        void ApplyVisibility();

        IntPtr Handle { get; }
        bool IsHandleCreated { get; }
        bool IsDisposed { get; }
        bool Visible { get; }
        Size ClientSize { get; }
        Rectangle ClientRectangle { get; }
        Rectangle Bounds { get; }
        Color BackColor { get; }
        Rectangle RectangleToScreen(Rectangle r);
        bool Focus();
        Form FindForm();
    }

    // Shared logic for both scroll areas: native vertical bar off and a thin
    // overlay in a permanently reserved right margin. Hover / wheel / keyboard /
    // thumb-drag are the only inputs that reset the hide deadline.
    sealed class AutoHideCore
    {
        const int WM_SETREDRAW = 0x000B;
        const int EM_SETMARGINS = 0x00D3;
        const int EM_GETRECT = 0x00B2;
        const int EM_LINESCROLL = 0x00B6;
        const int EM_GETLINECOUNT = 0x00BA;
        const int EM_GETFIRSTVISIBLELINE = 0x00CE;
        const int EC_RIGHTMARGIN = 0x0002;
        const int GWL_STYLE = -16;
        const int ES_AUTOVSCROLL = 0x0040;
        const int WS_VSCROLL = 0x00200000;

        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", EntryPoint = "SendMessage", CharSet = CharSet.Auto)]
        static extern IntPtr SendMessageRect(IntPtr hWnd, int msg, IntPtr wParam, ref RECT lParam);
        [DllImport("user32.dll")]
        static extern int GetDpiForWindow(IntPtr hwnd);
        [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
        static extern int GetWindowLong32(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
        static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
        static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
        static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        readonly TextBoxBase host;
        readonly IAutoHideArea area;
        public readonly ScrollBarIdleState State = new ScrollBarIdleState();
        readonly OverlayBar overlay;
        int gutter = 10;
        int lastPaintedVisible = -1;
        int lastFirstLine = -1;
        string areaName = "";
        public int DebugPaintCount;
        public bool IsDragging;

        public AutoHideCore(TextBoxBase host, IAutoHideArea area)
        {
            this.host = host;
            this.area = area;
            overlay = new OverlayBar(area);
        }

        public void SetAreaName(string name) { areaName = name ?? ""; }

        public bool BarShown
        {
            get { return State.Visible && CanScroll(); }
        }

        public int GutterWidth { get { return gutter; } }

        public Rectangle OverlayScreenRect
        {
            get
            {
                if (overlay == null || !overlay.IsHandleCreated)
                    return Rectangle.Empty;
                return overlay.RectangleToScreen(overlay.ClientRectangle);
            }
        }

        public Rectangle ThumbScreenRect
        {
            get
            {
                Rectangle local = overlay.ThumbRect();
                if (local.IsEmpty || !overlay.IsHandleCreated) return Rectangle.Empty;
                return overlay.RectangleToScreen(local);
            }
        }

        public bool AreaContains(Point screen)
        {
            if (!host.IsHandleCreated) return false;
            if (host.RectangleToScreen(host.ClientRectangle).Contains(screen)) return true;
            if (overlay != null && overlay.IsHandleCreated
                && overlay.RectangleToScreen(overlay.ClientRectangle).Contains(screen))
                return true;
            return false;
        }

        public bool CanScroll()
        {
            return MaxFirstLine() > 0;
        }

        public int FirstVisibleLine()
        {
            if (!host.IsHandleCreated) return 0;
            return (int)SendMessage(host.Handle, EM_GETFIRSTVISIBLELINE, IntPtr.Zero, IntPtr.Zero);
        }

        public int LineCount()
        {
            if (!host.IsHandleCreated) return 0;
            return (int)SendMessage(host.Handle, EM_GETLINECOUNT, IntPtr.Zero, IntPtr.Zero);
        }

        public int VisibleLineCount()
        {
            if (!host.IsHandleCreated) return 1;
            RECT r = new RECT();
            SendMessageRect(host.Handle, EM_GETRECT, IntPtr.Zero, ref r);
            int h = r.Bottom - r.Top;
            int lh = host.Font != null ? host.Font.Height : 16;
            if (lh < 1) lh = 16;
            return Math.Max(1, h / lh);
        }

        public int MaxFirstLine()
        {
            return Math.Max(0, LineCount() - VisibleLineCount());
        }

        public void LineScroll(int lines)
        {
            if (!host.IsHandleCreated || lines == 0) return;
            SendMessage(host.Handle, EM_LINESCROLL, IntPtr.Zero, (IntPtr)lines);
            lastFirstLine = FirstVisibleLine();
        }

        public void ScrollToFirst(int first)
        {
            int max = MaxFirstLine();
            if (first < 0) first = 0;
            if (first > max) first = max;
            LineScroll(first - FirstVisibleLine());
        }

        // Update the thumb after AppendText / auto-scroll / a layout change.
        // Must not reset the hide deadline.
        public void SyncThumbOnly()
        {
            lastFirstLine = FirstVisibleLine();
            // Content may flip CanScroll (so the thumb should appear or
            // disappear) without counting as input. ApplyVisibility paints
            // that change; it must not be skipped or the bar can get stuck.
            ApplyVisibility();
            if (overlay != null)
            {
                overlay.BringToFront();
                if (State.Visible) overlay.Invalidate();
            }
        }

        public void HandleWheel(int wParam)
        {
            int delta = (short)((wParam >> 16) & 0xFFFF);
            int notches = delta / 120;
            if (notches == 0) return;
            int per = SystemInformation.MouseWheelScrollLines;
            int lines;
            if (per <= 0) lines = -notches * VisibleLineCount();
            else lines = -notches * per;
            LineScroll(lines);
            State.Scrolled(DateTime.Now);
            ApplyVisibility();
            SyncThumbOnly();
        }

        public void ApplyVisibility()
        {
            bool shown = BarShown;
            int flag = shown ? 1 : 0;
            if (flag != lastPaintedVisible)
            {
                lastPaintedVisible = flag;
                if (areaName.Length > 0)
                    DebugLog.Debug("scrollbar " + areaName + (shown ? " shown" : " hidden"));
                if (overlay != null)
                {
                    overlay.BringToFront();
                    overlay.Invalidate();
                }
            }
        }

        // Called from the host's OnHandleCreated (after it turns its own bars off).
        public void HandleCreated()
        {
            EnsureAutoVScroll();
            ApplyMargin();
            AutoHideScrollBars.Register(area);
            AttachOverlay();
            ApplyVisibility();
        }

        public void HandleDestroyed()
        {
            AutoHideScrollBars.Unregister(area);
        }

        public void ParentChanged() { AttachOverlay(); }

        public void LocationChanged() { PositionOverlay(); }

        public void SizeOrFontChanged()
        {
            ApplyMargin();
            PositionOverlay();
            SyncThumbOnly();
        }

        public void BackColorChanged()
        {
            if (overlay != null) overlay.Invalidate();
        }

        // Read-only boxes (the console) often swallow PageUp/PageDown/Home/End
        // without scrolling once the native bar is gone. Do it ourselves when
        // the base handler left the first visible line unchanged.
        public void AfterKeyDown(int key, int before)
        {
            int after = FirstVisibleLine();
            if (after == before)
                after = KeyboardScroll(key, before);
            if (after != before)
            {
                lastFirstLine = after;
                State.Scrolled(DateTime.Now);
                ApplyVisibility();
                SyncThumbOnly();
            }
        }

        int KeyboardScroll(int key, int before)
        {
            const int VK_PRIOR = 0x21, VK_NEXT = 0x22, VK_END = 0x23, VK_HOME = 0x24;
            const int VK_UP = 0x26, VK_DOWN = 0x28;
            if (key == VK_PRIOR) ScrollToFirst(before - VisibleLineCount());
            else if (key == VK_NEXT) ScrollToFirst(before + VisibleLineCount());
            else if (key == VK_HOME) ScrollToFirst(0);
            else if (key == VK_END) ScrollToFirst(MaxFirstLine());
            else if (key == VK_UP) LineScroll(-1);
            else if (key == VK_DOWN) LineScroll(1);
            else return before;
            return FirstVisibleLine();
        }

        void AttachOverlay()
        {
            Control parent = host.Parent;
            if (overlay == null || parent == null) return;
            if (overlay.Parent != parent) parent.Controls.Add(overlay);
            PositionOverlay();
            overlay.BringToFront();
            if (host.IsHandleCreated) AutoHideScrollBars.Register(area);
        }

        void PositionOverlay()
        {
            if (overlay == null || host.Parent == null) return;
            int frameX = Math.Max(0, (host.Width - host.ClientSize.Width) / 2);
            int frameY = Math.Max(0, (host.Height - host.ClientSize.Height) / 2);
            int w = Math.Max(1, gutter);
            overlay.SetBounds(
                host.Left + frameX + Math.Max(0, host.ClientSize.Width - w),
                host.Top + frameY,
                w,
                Math.Max(1, host.ClientSize.Height));
            overlay.BringToFront();
        }

        void ApplyMargin()
        {
            int dpi = 96;
            try
            {
                if (host.IsHandleCreated) dpi = GetDpiForWindow(host.Handle);
            }
            catch
            {
                try { using (Graphics g = host.CreateGraphics()) dpi = (int)Math.Round(g.DpiX); }
                catch { dpi = 96; }
            }
            if (dpi < 96) dpi = 96;
            int want = Math.Max(8, (int)Math.Round(10.0 * dpi / 96.0));
            gutter = want;
            if (!host.IsHandleCreated) return;
            int first = FirstVisibleLine();
            int sel = host.SelectionStart;
            int len = host.SelectionLength;
            SendMessage(host.Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
            SendMessage(host.Handle, EM_SETMARGINS, (IntPtr)EC_RIGHTMARGIN, (IntPtr)(gutter << 16));
            int now = FirstVisibleLine();
            if (now != first) LineScroll(first - now);
            SendMessage(host.Handle, WM_SETREDRAW, (IntPtr)1, IntPtr.Zero);
            try
            {
                host.SelectionStart = sel;
                host.SelectionLength = len;
            }
            catch { }
            host.Invalidate();
        }

        void EnsureAutoVScroll()
        {
            if (!host.IsHandleCreated) return;
            try
            {
                long style = GetStyle(host.Handle);
                long next = (style | ES_AUTOVSCROLL) & ~WS_VSCROLL;
                if (next != style) SetStyle(host.Handle, next);
            }
            catch { }
        }

        static long GetStyle(IntPtr hwnd)
        {
            if (IntPtr.Size == 8) return GetWindowLongPtr64(hwnd, GWL_STYLE).ToInt64();
            return GetWindowLong32(hwnd, GWL_STYLE);
        }

        static void SetStyle(IntPtr hwnd, long style)
        {
            if (IntPtr.Size == 8) SetWindowLongPtr64(hwnd, GWL_STYLE, new IntPtr(style));
            else SetWindowLong32(hwnd, GWL_STYLE, (int)style);
        }

        sealed class OverlayBar : Control
        {
            readonly IAutoHideArea box;
            bool dragging;
            int dragStartY;
            int dragStartFirst;

            public OverlayBar(IAutoHideArea box)
            {
                this.box = box;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint
                    | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
                TabStop = false;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                box.DebugPaintCount++;
                Graphics g = e.Graphics;
                g.Clear(box.BackColor);
                if (!box.State.Visible || !box.CanScroll()) return;
                Rectangle thumb = ThumbRect();
                if (thumb.IsEmpty) return;
                Color fill = ThumbColor(false);
                if (dragging || (box.State.PointerOver && thumb.Contains(PointToClient(AutoHideScrollBars.CursorScreenPoint()))))
                    fill = ThumbColor(true);
                using (SolidBrush br = new SolidBrush(fill))
                using (GraphicsPath path = Rounded(thumb, Math.Max(2, thumb.Width / 2)))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.FillPath(br, path);
                }
            }

            public Rectangle ThumbRect()
            {
                int max = box.MaxFirstLine();
                if (max <= 0 || Height <= 0) return Rectangle.Empty;
                int pad = Math.Max(2, box.GutterWidth / 5);
                int track = Height - 2 * pad;
                if (track <= 0) return Rectangle.Empty;
                int total = box.LineCount();
                int vis = box.VisibleLineCount();
                int thumbH = Math.Max(Math.Max(12, box.GutterWidth), (int)((long)track * vis / Math.Max(1, total)));
                if (thumbH > track) thumbH = track;
                int first = box.FirstVisibleLine();
                int y = pad + (int)((long)(track - thumbH) * first / max);
                int x = Math.Max(1, (Width - Math.Max(4, Width - 2 * pad)) / 2);
                int w = Math.Max(4, Width - 2 * pad);
                return new Rectangle(x, y, w, thumbH);
            }

            Color ThumbColor(bool hot)
            {
                bool dark = box.BackColor.R < 80 && box.BackColor.G < 80 && box.BackColor.B < 80;
                if (dark) return hot ? Color.FromArgb(0x8E, 0x8E, 0x93) : Color.FromArgb(0x6E, 0x6E, 0x73);
                return hot ? Color.FromArgb(0x8E, 0x8E, 0x93) : Color.FromArgb(0xC6, 0xC6, 0xC8);
            }

            static GraphicsPath Rounded(Rectangle r, int radius)
            {
                GraphicsPath path = new GraphicsPath();
                int d = radius * 2;
                if (d <= 0 || d > r.Width || d > r.Height)
                {
                    path.AddRectangle(r);
                    return path;
                }
                path.AddArc(r.X, r.Y, d, d, 180, 90);
                path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
                path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
                path.CloseFigure();
                return path;
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left) return;
                if (!box.CanScroll()) return;
                box.State.PointerEntered();
                box.ApplyVisibility();
                Rectangle thumb = ThumbRect();
                if (thumb.Contains(e.Location))
                {
                    dragging = true;
                    box.IsDragging = true;
                    dragStartY = e.Y;
                    dragStartFirst = box.FirstVisibleLine();
                    Capture = true;
                }
                else
                {
                    // Click in the track pages by one viewport.
                    int page = box.VisibleLineCount();
                    if (e.Y < thumb.Top) box.ScrollToFirst(box.FirstVisibleLine() - page);
                    else box.ScrollToFirst(box.FirstVisibleLine() + page);
                    box.State.Scrolled(DateTime.Now);
                    box.ApplyVisibility();
                    box.SyncThumbOnly();
                }
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (!dragging) { Invalidate(); return; }
                int max = box.MaxFirstLine();
                if (max <= 0) return;
                int pad = Math.Max(2, box.GutterWidth / 5);
                int track = Height - 2 * pad - ThumbRect().Height;
                if (track < 1) track = 1;
                int delta = e.Y - dragStartY;
                int first = dragStartFirst + (int)Math.Round((double)delta * max / track);
                box.ScrollToFirst(first);
                box.State.Scrolled(DateTime.Now);
                box.ApplyVisibility();
                Invalidate();
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                if (!dragging) return;
                dragging = false;
                box.IsDragging = false;
                Capture = false;
                box.State.Scrolled(DateTime.Now);
                box.ApplyVisibility();
                Invalidate();
            }

            protected override void OnMouseWheel(MouseEventArgs e)
            {
                box.HandleWheel(e.Delta << 16);
            }
        }
    }

    // The IP list. Plain EDIT control, unchanged look and behavior.
    sealed class AutoHideScrollBox : TextBox, IAutoHideArea
    {
        const int WM_KEYDOWN = 0x0100;
        readonly AutoHideCore core;

        public AutoHideScrollBox()
        {
            Multiline = true;
            ScrollBars = ScrollBars.None;
            core = new AutoHideCore(this, this);
        }

        public void SetAreaName(string name) { core.SetAreaName(name); }
        public ScrollBarIdleState State { get { return core.State; } }
        public bool BarShown { get { return core.BarShown; } }
        public int GutterWidth { get { return core.GutterWidth; } }
        public Rectangle OverlayScreenRect { get { return core.OverlayScreenRect; } }
        public Rectangle ThumbScreenRect { get { return core.ThumbScreenRect; } }
        public bool IsDragging { get { return core.IsDragging; } set { core.IsDragging = value; } }
        public int DebugPaintCount { get { return core.DebugPaintCount; } set { core.DebugPaintCount = value; } }
        public bool AreaContains(Point screen) { return core.AreaContains(screen); }
        public bool CanScroll() { return core.CanScroll(); }
        public int FirstVisibleLine() { return core.FirstVisibleLine(); }
        public int LineCount() { return core.LineCount(); }
        public int VisibleLineCount() { return core.VisibleLineCount(); }
        public int MaxFirstLine() { return core.MaxFirstLine(); }
        public void LineScroll(int lines) { core.LineScroll(lines); }
        public void ScrollToFirst(int first) { core.ScrollToFirst(first); }
        public void SyncThumbOnly() { core.SyncThumbOnly(); }
        public void HandleWheel(int wParam) { core.HandleWheel(wParam); }
        public void ApplyVisibility() { core.ApplyVisibility(); }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ScrollBars = ScrollBars.None;
            core.HandleCreated();
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            core.HandleDestroyed();
            base.OnHandleDestroyed(e);
        }

        protected override void OnParentChanged(EventArgs e)
        {
            base.OnParentChanged(e);
            if (core != null) core.ParentChanged();
        }

        protected override void OnLocationChanged(EventArgs e)
        {
            base.OnLocationChanged(e);
            if (core != null) core.LocationChanged();
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (core != null) core.SizeOrFontChanged();
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            if (core != null) core.SizeOrFontChanged();
        }

        protected override void OnBackColorChanged(EventArgs e)
        {
            base.OnBackColorChanged(e);
            if (core != null) core.BackColorChanged();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_KEYDOWN && core != null)
            {
                int before = core.FirstVisibleLine();
                base.WndProc(ref m);
                core.AfterKeyDown((int)m.WParam.ToInt64(), before);
                return;
            }
            base.WndProc(ref m);
        }
    }

    // The console (2.3.143). RichTextBox so WARN, ERR and OK lines can be colored.
    sealed class ConsoleBox : RichTextBox, IAutoHideArea
    {
        const int WM_KEYDOWN = 0x0100;
        readonly AutoHideCore core;

        public ConsoleBox()
        {
            Multiline = true;
            ScrollBars = RichTextBoxScrollBars.None;
            DetectUrls = false;
            ContextMenu = new ContextMenu(new MenuItem[] {
                new MenuItem("Copy", delegate { Copy(); }),
                new MenuItem("Select All", delegate { SelectAll(); }) });
            core = new AutoHideCore(this, this);
        }

        public void SetAreaName(string name) { core.SetAreaName(name); }
        public ScrollBarIdleState State { get { return core.State; } }
        public bool BarShown { get { return core.BarShown; } }
        public int GutterWidth { get { return core.GutterWidth; } }
        public Rectangle OverlayScreenRect { get { return core.OverlayScreenRect; } }
        public Rectangle ThumbScreenRect { get { return core.ThumbScreenRect; } }
        public bool IsDragging { get { return core.IsDragging; } set { core.IsDragging = value; } }
        public int DebugPaintCount { get { return core.DebugPaintCount; } set { core.DebugPaintCount = value; } }
        public bool AreaContains(Point screen) { return core.AreaContains(screen); }
        public bool CanScroll() { return core.CanScroll(); }
        public int FirstVisibleLine() { return core.FirstVisibleLine(); }
        public int LineCount() { return core.LineCount(); }
        public int VisibleLineCount() { return core.VisibleLineCount(); }
        public int MaxFirstLine() { return core.MaxFirstLine(); }
        public void LineScroll(int lines) { core.LineScroll(lines); }
        public void ScrollToFirst(int first) { core.ScrollToFirst(first); }
        public void SyncThumbOnly() { core.SyncThumbOnly(); }
        public void HandleWheel(int wParam) { core.HandleWheel(wParam); }
        public void ApplyVisibility() { core.ApplyVisibility(); }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ScrollBars = RichTextBoxScrollBars.None;
            core.HandleCreated();
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            core.HandleDestroyed();
            base.OnHandleDestroyed(e);
        }

        protected override void OnParentChanged(EventArgs e)
        {
            base.OnParentChanged(e);
            if (core != null) core.ParentChanged();
        }

        protected override void OnLocationChanged(EventArgs e)
        {
            base.OnLocationChanged(e);
            if (core != null) core.LocationChanged();
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (core != null) core.SizeOrFontChanged();
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            if (core != null) core.SizeOrFontChanged();
        }

        protected override void OnBackColorChanged(EventArgs e)
        {
            base.OnBackColorChanged(e);
            if (core != null) core.BackColorChanged();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_KEYDOWN && core != null)
            {
                // Read-only, but RichEdit still takes some Ctrl formatting keys
                // (alignment, line spacing). Keep copy, select-all and navigation only.
                if (DropFormattingKey((int)m.WParam.ToInt64())) return;
                int before = core.FirstVisibleLine();
                base.WndProc(ref m);
                core.AfterKeyDown((int)m.WParam.ToInt64(), before);
                return;
            }
            base.WndProc(ref m);
        }

        static bool DropFormattingKey(int key)
        {
            if ((Control.ModifierKeys & Keys.Control) == 0) return false;
            Keys k = (Keys)key;
            if (k == Keys.C || k == Keys.A || k == Keys.Insert || k == Keys.ControlKey || k == Keys.ShiftKey) return false;
            if (k >= Keys.PageUp && k <= Keys.Down) return false;   // PageUp, PageDown, End, Home, arrows
            return true;
        }

        // Log levels on the console's dark background (the console stays dark
        // in light mode too). Same green and red as the dark status label.
        public static readonly Color OkColor = Color.FromArgb(90, 200, 110);
        public static readonly Color WarnColor = Color.FromArgb(232, 180, 70);
        public static readonly Color ErrColor = Color.FromArgb(240, 100, 100);
        public static readonly Color InfoColor = Color.FromArgb(64, 150, 230);

        public static Color LevelColor(string level, Color fallback)
        {
            if (level == "OK") return OkColor;
            if (level == "WARN") return WarnColor;
            if (level == "ERR" || level == "ERROR") return ErrColor;
            if (level == "INFO") return InfoColor;
            return fallback;
        }

        // "[hh:mm:ss] " and the message stay the normal console color; only
        // the level tag (OK, WARN, ERR, INFO) is colored.
        public void AppendLogLine(string stamp, string level, string msg)
        {
            Select(TextLength, 0);
            SelectionColor = ForeColor;
            AppendText(stamp);
            Select(TextLength, 0);
            SelectionColor = LevelColor(level, ForeColor);
            AppendText(level);
            Select(TextLength, 0);
            SelectionColor = ForeColor;
            AppendText("  " + msg + "\r\n");
            Select(TextLength, 0);
            SelectionColor = ForeColor;
            ScrollToCaret();
            SyncThumbOnly();
        }
    }


    // Section title (bold) plus a muted note on the same line. Used so
    // "IP addresses to bind" can be white/bold while the CIDR hint stays gray,
    // without moving or resizing the heading's bounds.
    sealed class TitleNoteLabel : Label
    {
        public string TitleText;
        public string NoteText;
        public Color NoteColor = Color.FromArgb(90, 90, 90);

        public TitleNoteLabel()
        {
            AutoSize = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using (SolidBrush fill = new SolidBrush(BackColor))
                e.Graphics.FillRectangle(fill, ClientRectangle);
            string title = TitleText ?? "";
            string note = NoteText ?? "";
            TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;
            Size titleSize = TextRenderer.MeasureText(e.Graphics, title, Font,
                new Size(int.MaxValue, Height), flags & ~TextFormatFlags.EndEllipsis);
            int titleW = Math.Min(Math.Max(0, titleSize.Width), Width);
            Rectangle titleBounds = new Rectangle(0, 0, titleW, Height);
            if (title.Length > 0)
                TextRenderer.DrawText(e.Graphics, title, Font, titleBounds, ForeColor, flags);
            if (note.Length > 0)
            {
                int gap = Math.Max(8, (int)Math.Round(8f * (e.Graphics.DpiX / 96f)));
                int nx = titleBounds.Right + gap;
                Rectangle noteBounds = new Rectangle(nx, 0, Math.Max(0, Width - nx), Height);
                using (Font regular = new Font(Font, FontStyle.Regular))
                    TextRenderer.DrawText(e.Graphics, note, regular, noteBounds, NoteColor, flags);
            }
        }
    }

    partial class MainForm : Form
    {
        static readonly string[] DefaultIPs = new string[] {
            "10.10.10.98/24",   "10.255.128.98/24", "10.255.255.98/24",
            "192.168.0.98/24",  "192.168.1.98/24",  "192.168.2.98/24",
            "192.168.4.98/24",  "192.168.255.98/24"
        };

        // Every default list IPbind has shipped before the current DefaultIPs (from
        // git history). A saved list that still equals one of these exactly was never
        // edited, so it is upgraded to the current defaults on launch. ADD the old
        // DefaultIPs here whenever the defaults change.
        static readonly string[][] PreviousDefaultSets = new string[][] {
            // 2.3.117 and earlier (all prod releases before 2.3.119)
            new string[] {
                "10.255.255.98/24", "10.255.128.98/24", "192.168.0.98/24",
                "192.168.1.98/24",  "192.168.4.98/24",  "192.168.255.98/24" },
            // briefly on the 2.3.118 development branch (never in a release)
            new string[] {
                "10.10.10.98/24",   "10.255.255.98/24", "10.255.128.98/24",
                "192.168.0.98/24",  "192.168.1.98/24",  "192.168.4.98/24",
                "192.168.255.98/24" }
        };

        static readonly Regex CidrRe =
            new Regex(@"^\s*(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})\s*(/\s*(\d{1,2}))?\s*$");
        static readonly Regex VirtualRe =
            new Regex(@"virtual|hyper-?v|vmware|vbox|virtualbox|tap-|tunnel|vpn|loopback|wan miniport|bluetooth|pseudo|wi-?fi|wireless|cellular|wwan",
                      RegexOptions.IgnoreCase);

        readonly string AppDir =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), BuildInfo.AppName);
        readonly string StoreFile;
        readonly string AdapterFile;
        readonly string UpdateCheckFile;
        readonly string GatewayFile;
        readonly string DhcpReminderFile;   // exists once "Don't show this again" was confirmed
        readonly string AdapterPopupOffFile; // exists once "Don't remind me again" was ticked on the adapter-missing popup
        readonly string KeepDhcpFile;       // "1"/"0": Keep DHCP preference (missing = on)

        // Optional Gateway support: one listed address may carry a gateway and DNS.
        // The high metric keeps this route from beating Wi-Fi/corporate default routes.
        const int GatewayMetric = 9999;
        const string IpLabelTitle = "\u2461 IP addresses to bind";
        const string IpLabelNote = "One per line, CIDR (e.g. 192.168.1.98/24)";

        float sc = 1f;  // DPI scale factor (deviceDpi / 96), applied to all pixel coordinates

        ComboBox combo;
        CheckBox chkAll;
        TextBox txtIPs;
        TitleNoteLabel lblIPs;
        CheckBox chkGateway;
        ToolTip gatewayTip;   // field so the tooltip lives as long as the form
        Label lblGwOn, lblGateway, lblDns1, lblDns2;
        ComboBox cboGwIp;
        TextBox txtGateway, txtDns1, txtDns2;
        string gwChoice = "";     // remembered "ip/prefix" that uses the gateway
        bool loadingGateway;
        ConsoleBox console;
        Label lblStatus;
        Button btnBind, btnDhcp;
        Panel updateBanner;
        Label lblUpdateBanner;
        Button btnUpdateNow, btnUpdateLater;
        Button btnClear;
        Button btnAbout;
        CheckBox chkKeepDhcp;
        ToolTip keepDhcpTip;
        bool keepDhcpPref = true;     // what the user chose; the box is forced off where unsupported
        bool settingKeepDhcp;
        string coexistNoteFor;        // adapter whose "not available" note was already logged
        const string KeepDhcpTipOn =
            "On: DHCP stays on and these addresses are added alongside it.\r\n" +
            "Off: static addresses only, no DHCP.";
        const string KeepDhcpTipOff =
            "Needs Windows 10 version 1703 or later.\r\n" +
            "Apply uses static addresses only.";
        bool dark;
        bool launchUpdateCheckStarted;
        bool updateDismissed;
        bool shown;
        bool fittingWorkingArea;
        Rectangle fittedWorkingArea = Rectangle.Empty;
        Color BgCol, PanelCol, FgCol, SubCol, BorderCol, InputCol;
        readonly List<Adapter> adapters = new List<Adapter>();
        // Adapters the wired-only / virtual filter left out of the list (2.3.152).
        readonly List<Adapter> hiddenAdapters = new List<Adapter>();

        public MainForm()
        {
            StoreFile = Path.Combine(AppDir, "ip-list.txt");
            AdapterFile = Path.Combine(AppDir, "adapter.txt");
            UpdateCheckFile = Path.Combine(AppDir, "update-check.txt");
            GatewayFile = Path.Combine(AppDir, "gateway.txt");
            DhcpReminderFile = Path.Combine(AppDir, "dhcp-reminder-dismissed.txt");
            AdapterPopupOffFile = Path.Combine(AppDir, "adapter-popup-off.txt");
            KeepDhcpFile = Path.Combine(AppDir, "keep-dhcp.txt");
            BuildUi();
            LoadKeepDhcpPref();
            LoadAdapters();
            LoadList();
            LoadGatewaySettings();
            Log(BuildInfo.AppName + " v" + BuildInfo.DisplayVersion + " started. Select an interface, edit the list if needed, then Apply or revert.");
            if (defaultsUpgraded)
                Log("Default address list updated to the latest defaults.", "INFO");
            if (BuildInfo.IsBeta)
                Log("Beta build: separate settings (%APPDATA%\\" + BuildInfo.AppName + "), updates only from the beta pre-release.");
            DebugLog.WatchForm(this);
            LogAdaptersRaw();
        }

        // scale helper: design pixels -> device pixels
        int U(int v) { return (int)Math.Round(v * sc); }
        Point P(int x, int y) { return new Point(U(x), U(y)); }
        Size Z(int w, int h) { return new Size(U(w), U(h)); }

        // ---------------- helpers ----------------
        void EnsureAppDir()
        {
            if (!Directory.Exists(AppDir)) SettingsStore.EnsureDirectory(AppDir);
        }

        void Log(string msg) { Log(msg, "INFO"); }
        void Log(string msg, string level)
        {
            string fileLevel = level == "ERR" ? "ERROR" : (string.IsNullOrEmpty(level) ? "INFO" : level);
            DebugLog.Write(fileLevel, msg);
#if IPBIND_WPF
            if (WpfLogSink != null) { WpfLogSink(msg, level); return; }
#endif
            if (console.InvokeRequired)
            {
                console.BeginInvoke((Action<string, string>)LogConsole, msg, level);
                return;
            }
            LogConsole(msg, level);
        }

        void LogConsole(string msg, string level)
        {
            console.AppendLogLine("[" + DateTime.Now.ToString("HH:mm:ss") + "] ", level, msg);
        }

        bool TryCidr(string s, out string ip, out int prefix)
        {
            ip = null; prefix = 0;
            Match m = CidrRe.Match(s ?? "");
            if (!m.Success) return false;
            int[] o = new int[4];
            for (int i = 0; i < 4; i++)
            {
                o[i] = int.Parse(m.Groups[i + 1].Value);
                if (o[i] > 255) return false;
            }
            prefix = m.Groups[6].Success ? int.Parse(m.Groups[6].Value) : 24;
            if (prefix < 0 || prefix > 32) return false;
            ip = o[0] + "." + o[1] + "." + o[2] + "." + o[3];
            return true;
        }

        string MaskFromPrefix(int p)
        {
            uint m = p == 0 ? 0u : (0xFFFFFFFFu << (32 - p));
            return ((m >> 24) & 0xFF) + "." + ((m >> 16) & 0xFF) + "." + ((m >> 8) & 0xFF) + "." + (m & 0xFF);
        }

        string[] CanonicalList()
        {
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> outl = new List<string>();
            foreach (string l in txtIPs.Lines)
            {
                string t = (l ?? "").Trim();
                if (t.Length == 0) continue;
                string ip; int pfx;
                if (TryCidr(t, out ip, out pfx))
                {
                    string key = ip + "/" + pfx;
                    if (seen.Add(key)) outl.Add(key);
                }
                else if (seen.Add("raw:" + t)) outl.Add(t);
            }
            return outl.ToArray();
        }

        // Numerical IPv4 order (octet by octet, then prefix). Invalid lines keep
        // their relative order at the end. Duplicates are kept; nothing is dropped.
        // Save List always runs this; LoadList does not (hand-edited files stay as saved).
        internal static string[] SortIpList(string[] lines)
        {
            if (lines == null || lines.Length == 0)
                return lines ?? new string[0];
            List<int> order = new List<int>(lines.Length);
            int[] o0 = new int[lines.Length];
            int[] o1 = new int[lines.Length];
            int[] o2 = new int[lines.Length];
            int[] o3 = new int[lines.Length];
            int[] pfx = new int[lines.Length];
            bool[] valid = new bool[lines.Length];
            for (int i = 0; i < lines.Length; i++)
            {
                order.Add(i);
                int a, b, c, d, p;
                valid[i] = TryParseIpv4Line(lines[i], out a, out b, out c, out d, out p);
                o0[i] = a; o1[i] = b; o2[i] = c; o3[i] = d; pfx[i] = p;
            }
            order.Sort(delegate (int i, int j)
            {
                if (valid[i] != valid[j]) return valid[i] ? -1 : 1;
                if (valid[i])
                {
                    if (o0[i] != o0[j]) return o0[i].CompareTo(o0[j]);
                    if (o1[i] != o1[j]) return o1[i].CompareTo(o1[j]);
                    if (o2[i] != o2[j]) return o2[i].CompareTo(o2[j]);
                    if (o3[i] != o3[j]) return o3[i].CompareTo(o3[j]);
                    if (pfx[i] != pfx[j]) return pfx[i].CompareTo(pfx[j]);
                }
                return i.CompareTo(j);
            });
            string[] result = new string[lines.Length];
            for (int k = 0; k < order.Count; k++) result[k] = lines[order[k]] ?? "";
            return result;
        }

        static bool TryParseIpv4Line(string line, out int a, out int b, out int c, out int d, out int prefix)
        {
            a = b = c = d = prefix = 0;
            Match m = CidrRe.Match(line ?? "");
            if (!m.Success) return false;
            a = int.Parse(m.Groups[1].Value);
            b = int.Parse(m.Groups[2].Value);
            c = int.Parse(m.Groups[3].Value);
            d = int.Parse(m.Groups[4].Value);
            if (a > 255 || b > 255 || c > 255 || d > 255) return false;
            prefix = m.Groups[6].Success ? int.Parse(m.Groups[6].Value) : 24;
            if (prefix < 0 || prefix > 32) return false;
            return true;
        }

        void SaveList(bool quiet)
        {
            EnsureAppDir();
            string[] lines = SortIpList(CanonicalList());
            SettingsStore.WriteAllLines(StoreFile, lines); DebugLog.LogSettingsFile(StoreFile, "save-iplist");
            txtIPs.Lines = lines;
            if (!quiet) Log("Saved " + lines.Length + " address(es) to disk.", "OK");
        }

        // BEGIN DefaultsUpgrade (self-contained; exercised by a host-side test)
        // Order-, case- and whitespace-insensitive key for one saved line; CIDR entries
        // are canonicalised exactly like TryCidr (missing prefix = /24).
        static string DefaultsKey(string line)
        {
            string t = (line ?? "").Trim();
            if (t.Length == 0) return null;
            Match m = CidrRe.Match(t);
            if (m.Success)
            {
                int[] o = new int[4];
                bool ok = true;
                for (int i = 0; i < 4; i++)
                {
                    o[i] = int.Parse(m.Groups[i + 1].Value);
                    if (o[i] > 255) ok = false;
                }
                int prefix = m.Groups[6].Success ? int.Parse(m.Groups[6].Value) : 24;
                if (ok && prefix >= 0 && prefix <= 32)
                    return o[0] + "." + o[1] + "." + o[2] + "." + o[3] + "/" + prefix;
            }
            return Regex.Replace(t, @"\s+", "").ToLowerInvariant();
        }

        static HashSet<string> DefaultsKeySet(IEnumerable<string> lines)
        {
            HashSet<string> set = new HashSet<string>(StringComparer.Ordinal);
            foreach (string l in lines)
            {
                string k = DefaultsKey(l);
                if (k != null) set.Add(k);
            }
            return set;
        }

        // True only when the saved list is exactly an earlier shipped default list
        // (never edited) and differs from the current defaults.
        static bool IsUneditedOldDefaults(IEnumerable<string> saved, string[] current, string[][] previous)
        {
            HashSet<string> have = DefaultsKeySet(saved);
            if (have.Count == 0 || have.SetEquals(DefaultsKeySet(current))) return false;
            foreach (string[] old in previous)
                if (have.SetEquals(DefaultsKeySet(old))) return true;
            return false;
        }
        // END DefaultsUpgrade

        bool defaultsUpgraded;

        void LoadList()
        {
            if (SettingsStore.Exists(StoreFile))
            {
                List<string> lines = new List<string>();
                DebugLog.LogSettingsFile(StoreFile, "load-iplist");
                foreach (string l in SettingsStore.ReadAllLines(StoreFile))
                {
                    string t = (l ?? "").Trim();
                    if (t.Length > 0) lines.Add(t);
                }
                if (lines.Count > 0)
                {
                    if (IsUneditedOldDefaults(lines, DefaultIPs, PreviousDefaultSets))
                    {
                        txtIPs.Lines = DefaultIPs;
                        SaveList(true);
                        defaultsUpgraded = true;   // logged after the startup line
                        return;
                    }
                    txtIPs.Lines = lines.ToArray();
                    return;
                }
            }
            txtIPs.Lines = DefaultIPs;
            SaveList(true);
        }

        void RestoreDefaults()
        {
            SaveList(true);
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> merged = new List<string>();
            foreach (string l in txtIPs.Lines)
            {
                string t = (l ?? "").Trim();
                if (t.Length == 0) continue;
                string ip; int pfx;
                if (TryCidr(t, out ip, out pfx)) { string k = ip + "/" + pfx; if (seen.Add(k)) merged.Add(k); }
                else if (seen.Add("raw:" + t)) merged.Add(t);
            }
            int added = 0;
            foreach (string d in DefaultIPs)
            {
                string ip; int pfx; TryCidr(d, out ip, out pfx);
                string k = ip + "/" + pfx;
                if (seen.Add(k)) { merged.Add(k); added++; }
            }
            txtIPs.Lines = merged.ToArray();
            SaveList(true);
            Log("Restored defaults (added " + added + " missing; kept custom entries).", "OK");
        }

        void SaveAdapter(string name, string mac, string desc) { EnsureAppDir(); SettingsStore.WriteAllText(AdapterFile, AdapterMemory.Format(name, mac, desc)); DebugLog.LogSettingsFile(AdapterFile, "save-adapter"); }
        string GetSavedAdapterText() { return SettingsStore.Exists(AdapterFile) ? SettingsStore.ReadAllText(AdapterFile) : null; }

        static string SafeMac(NetworkInterface ni)
        {
            try { return AdapterMemory.NormalizeMac(ni.GetPhysicalAddress().ToString()); }
            catch { return null; }
        }

        // update-check.txt is written by the installer: "auto" (default) or "manual".
        // Only an explicit "manual" turns off the launch check; a missing or unreadable
        // file keeps automatic checks, so portable copies behave as before. Manual
        // checks from About always work.
        bool LaunchUpdateCheckEnabled()
        {
            return UpdateChecker.LaunchCheckEnabled(UpdateCheckFile);
        }

        // ---------------- gateway support ----------------
        // gateway.txt holds key=value lines: enabled, ip, gateway, dns1, dns2. A missing
        // or unreadable file means Gateway support is off.
        void LoadGatewaySettings()
        {
            loadingGateway = true;
            try
            {
                bool enabled = false;
                string gw = "", d1 = "", d2 = "";
                gwChoice = "";
                try
                {
                    if (SettingsStore.Exists(GatewayFile))
                    {
                        DebugLog.LogSettingsFile(GatewayFile, "load-gateway");
                        foreach (string raw in SettingsStore.ReadAllLines(GatewayFile))
                        {
                            string l = (raw ?? "").Trim();
                            int eq = l.IndexOf('=');
                            if (eq <= 0) continue;
                            string k = l.Substring(0, eq).Trim().ToLowerInvariant();
                            string v = l.Substring(eq + 1).Trim();
                            if (v.Length > 40) v = v.Substring(0, 40);
                            if (k == "enabled") enabled = v == "1" || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase);
                            else if (k == "ip")
                            {
                                string ip; int pfx;
                                if (TryCidr(v, out ip, out pfx)) gwChoice = ip + "/" + pfx;
                            }
                            else if (k == "gateway") gw = v;
                            else if (k == "dns1") d1 = v;
                            else if (k == "dns2") d2 = v;
                        }
                    }
                }
                catch { enabled = false; gw = ""; d1 = ""; d2 = ""; gwChoice = ""; }
                txtGateway.Text = gw;
                txtDns1.Text = d1;
                txtDns2.Text = d2;
                RefreshGatewayChoices();
                chkGateway.Checked = enabled;
                ApplyGatewayLayout();
            }
            finally { loadingGateway = false; }
        }

        void SaveGatewaySettings()
        {
            if (loadingGateway) return;
            try
            {
                EnsureAppDir();
                SettingsStore.WriteAllLines(GatewayFile, new string[] {
                    "enabled=" + (chkGateway.Checked ? "1" : "0"),
                    "ip=" + gwChoice,
                    "gateway=" + txtGateway.Text.Trim(),
                    "dns1=" + txtDns1.Text.Trim(),
                    "dns2=" + txtDns2.Text.Trim()
                }); DebugLog.LogSettingsFile(GatewayFile, "save-gateway");
            }
            catch { }
        }

        // Fill "Use gateway on" from the valid entries currently in the list, keeping
        // the remembered choice selected whenever it is still present.
        void RefreshGatewayChoices()
        {
            if (cboGwIp == null) return;
            List<string> keys = new List<string>();
            foreach (string l in txtIPs.Lines)
            {
                string ip; int pfx;
                if (TryCidr(l, out ip, out pfx))
                {
                    string k = ip + "/" + pfx;
                    if (!keys.Contains(k)) keys.Add(k);
                }
            }
            bool same = keys.Count == cboGwIp.Items.Count;
            for (int i = 0; same && i < keys.Count; i++)
                if ((string)cboGwIp.Items[i] != keys[i]) same = false;
            if (!same)
            {
                cboGwIp.BeginUpdate();
                cboGwIp.Items.Clear();
                foreach (string k in keys) cboGwIp.Items.Add(k);
                cboGwIp.EndUpdate();
            }
            int idx = gwChoice.Length > 0 ? keys.IndexOf(gwChoice) : -1;
            if (cboGwIp.SelectedIndex != idx) cboGwIp.SelectedIndex = idx;
        }

        // Shows or hides the gateway rows. The IP list gives up exactly the height the
        // two rows need, so nothing below the list moves.
        void ApplyGatewayLayout()
        {
            bool on = chkGateway.Checked;
            txtIPs.Height = U(on ? 134 : 196);
            foreach (Control c in new Control[] {
                lblGwOn, cboGwIp, lblGateway, txtGateway, lblDns1, txtDns1, lblDns2, txtDns2 })
                c.Visible = on;
        }

        static bool TryIPv4(string s, out uint value)
        {
            value = 0;
            Match m = Regex.Match(s ?? "", @"^\s*(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})\s*$");
            if (!m.Success) return false;
            for (int i = 1; i <= 4; i++)
            {
                int o = int.Parse(m.Groups[i].Value);
                if (o > 255) return false;
                value = (value << 8) | (uint)o;
            }
            return true;
        }

        static string IPv4Text(uint v)
        {
            return ((v >> 24) & 0xFF) + "." + ((v >> 16) & 0xFF) + "." + ((v >> 8) & 0xFF) + "." + (v & 0xFF);
        }

        // Usable as a gateway or DNS server: not 0.x, loopback, multicast/reserved, or broadcast.
        static bool IsUsableHost(uint v)
        {
            uint first = v >> 24;
            return first != 0 && first != 127 && first < 224;
        }

        sealed class GatewayPlan
        {
            public string Ip;       // chosen address (dotted)
            public int Prefix;
            public string Gateway;
            public string Dns1;     // may be null
            public string Dns2;     // may be null
        }

        // Returns true when Gateway support is off (plan = null) or every field is valid.
        // Logs the reason and returns false otherwise; nothing is applied in that case.
        bool TryBuildGatewayPlan(out GatewayPlan plan)
        {
            plan = null;
            if (!chkGateway.Checked) return true;

            string choice = cboGwIp.SelectedIndex >= 0 ? (string)cboGwIp.SelectedItem : null;
            if (choice == null)
            {
                Log("Gateway support is on, but no address is chosen in 'Use gateway on'. Pick one or turn Gateway support off.", "ERR");
                return false;
            }
            bool listed = false;
            foreach (string k in CanonicalList()) if (k == choice) listed = true;
            string ip; int pfx;
            if (!listed || !TryCidr(choice, out ip, out pfx))
            {
                Log("Gateway address '" + choice + "' is no longer in the IP list.", "ERR");
                return false;
            }
            if (pfx >= 32)
            {
                Log("A /32 address has no subnet, so it cannot use a gateway. Use a shorter prefix such as /24.", "ERR");
                return false;
            }

            string gwText = txtGateway.Text.Trim();
            uint gw, ipv;
            TryIPv4(ip, out ipv);
            if (gwText.Length == 0)
            {
                Log("Gateway support is on, but no gateway is entered. Enter one or turn Gateway support off.", "ERR");
                return false;
            }
            if (!TryIPv4(gwText, out gw) || !IsUsableHost(gw))
            {
                Log("Gateway '" + gwText + "' is not a valid IPv4 address.", "ERR");
                return false;
            }
            uint mask = pfx == 0 ? 0u : (0xFFFFFFFFu << (32 - pfx));
            uint net = ipv & mask;
            uint bcast = net | ~mask;
            if ((gw & mask) != net)
            {
                Log("Gateway " + IPv4Text(gw) + " is not in the same subnet as " + choice +
                    " (" + IPv4Text(net) + "/" + pfx + ").", "ERR");
                return false;
            }
            if (gw == ipv)
            {
                Log("Gateway " + IPv4Text(gw) + " is the same as the address it is for. Use the router's address.", "ERR");
                return false;
            }
            if (pfx <= 30 && (gw == net || gw == bcast))
            {
                Log("Gateway " + IPv4Text(gw) + " is the " + (gw == net ? "network" : "broadcast") +
                    " address of " + IPv4Text(net) + "/" + pfx + ", not a usable host.", "ERR");
                return false;
            }

            string d1Text = txtDns1.Text.Trim(), d2Text = txtDns2.Text.Trim();
            uint d1 = 0, d2 = 0;
            if (d2Text.Length > 0 && d1Text.Length == 0)
            {
                Log("DNS 2 is filled in but DNS 1 is empty. Put the first DNS server in DNS 1.", "ERR");
                return false;
            }
            if (d1Text.Length > 0 && (!TryIPv4(d1Text, out d1) || !IsUsableHost(d1)))
            {
                Log("DNS 1 '" + d1Text + "' is not a valid IPv4 address.", "ERR");
                return false;
            }
            if (d2Text.Length > 0 && (!TryIPv4(d2Text, out d2) || !IsUsableHost(d2)))
            {
                Log("DNS 2 '" + d2Text + "' is not a valid IPv4 address.", "ERR");
                return false;
            }
            if (d2Text.Length > 0 && d1 == d2)
            {
                Log("DNS 2 is the same as DNS 1. Clear DNS 2 or enter a different server.", "ERR");
                return false;
            }

            plan = new GatewayPlan();
            plan.Ip = ip;
            plan.Prefix = pfx;
            plan.Gateway = IPv4Text(gw);
            plan.Dns1 = d1Text.Length > 0 ? IPv4Text(d1) : null;
            plan.Dns2 = d2Text.Length > 0 ? IPv4Text(d2) : null;
            return true;
        }

        void LoadAdapters()
        {
            combo.Items.Clear();
            adapters.Clear();
            hiddenAdapters.Clear();
            NetworkInterface[] nics;
            try { nics = NetworkInterface.GetAllNetworkInterfaces(); }
            catch (Exception ex) { Log("Could not list adapters: " + ex.Message, "ERR"); return; }

            foreach (NetworkInterface ni in nics)
            {
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                bool isEthernet =
                    ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet ||
                    ni.NetworkInterfaceType == NetworkInterfaceType.GigabitEthernet ||
                    ni.NetworkInterfaceType == NetworkInterfaceType.FastEthernetT ||
                    ni.NetworkInterfaceType == NetworkInterfaceType.FastEthernetFx;
                Adapter entry = new Adapter
                {
                    Name = ni.Name,
                    Description = ni.Description,
                    Status = ni.OperationalStatus.ToString(),
                    Mac = SafeMac(ni)
                };
                if (!chkAll.Checked && (!isEthernet || VirtualRe.IsMatch(ni.Description ?? "")))
                {
                    // Kept aside only so a remembered adapter that the filter hides
                    // gets the "hidden" wording instead of "isn't connected".
                    hiddenAdapters.Add(entry);
                    continue;
                }
                adapters.Add(entry);
            }
            adapters.Sort(delegate (Adapter a, Adapter b)
            {
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
            foreach (Adapter a in adapters)
                combo.Items.Add(AdapterDisplay.Format(a.Name, a.Description, a.Status));

            // Keep long "Name | Description [Status]" entries readable when the list
            // opens. TextRenderer measures in device pixels; design padding and the
            // generous minimum are explicitly scaled through U().
            int dropDownWidth = Math.Max(combo.Width + U(40), U(800));
            foreach (object item in combo.Items)
            {
                int itemWidth =
                    TextRenderer.MeasureText(item.ToString(), combo.Font).Width + U(32);
                dropDownWidth = Math.Max(dropDownWidth, itemWidth);
            }
            combo.DropDownWidth = dropDownWidth;
            FinishAdapterList();
        }

        // 2.3.152 (gilfoyle audit M1): an empty list still runs the remembered-
        // adapter resolution, so a missing adapter gets its WARN and launch popup
        // even when no wired adapter is listed at all.
        void FinishAdapterList()
        {
            if (combo.Items.Count == 0)
                Log("No wired LAN interfaces found. Tick 'Show all' to list every adapter.", "WARN");
            SelectRemembered();
            if (combo.Items.Count > 0)
                Log("Listed " + adapters.Count + " interface(s)" + (chkAll != null && chkAll.Checked ? " (all)" : " (wired only)") + ".");
        }

        // Picks the remembered adapter after the list is (re)built, without
        // saving anything unless a MAC re-match finds it under a new name, or
        // the stored description is missing or has changed (then the file is
        // rewritten with the same name, MAC and current description). A
        // remembered adapter that is not here selects nothing (Apply refuses)
        // and adapter.txt stays as it was, so plugging it in and clicking
        // Refresh still finds it. Only a first run guesses.
        bool selectingRemembered;
        void SelectRemembered()
        {
            string savedName, savedMac, savedDesc, reason;
            AdapterMemory.Parse(GetSavedAdapterText(), out savedName, out savedMac, out savedDesc);
            List<Adapter> hidden = hiddenAdapters;
            int idx = AdapterMemory.Resolve(savedName, savedMac, adapters, hidden, out reason);
            if (idx >= combo.Items.Count) idx = -1;
            selectingRemembered = true;
            try { combo.SelectedIndex = idx; }
            finally { selectingRemembered = false; }
            if (idx < 0)
            {
                RefreshKeepDhcp(null);
                if (reason == "first-run") return;
                string warn;
                if (reason == "duplicate")
                    warn = AdapterMemory.DuplicateMacMessage(savedName, savedDesc, savedMac);
                else if (reason == "hidden")
                    warn = AdapterMemory.HiddenMessage(savedName, savedDesc, savedMac);
                else if (reason == "conflict")
                {
                    Adapter now = null;
                    foreach (Adapter a in adapters) if (a.Name == savedName) { now = a; break; }
                    warn = AdapterMemory.ConflictMessage(savedName, savedDesc, savedMac,
                        now == null ? null : now.Description, now == null ? null : now.Mac);
                }
                else
                {
                    reason = "missing";
                    warn = AdapterMemory.MissingMessage(savedName, savedDesc, savedMac);
                }
                // Always logged; the popup is once per launch and can be turned off.
                Log(warn, "WARN");
                if (!launchAdapterPopupHandled)
                {
                    pendingMissingAdapter = warn;
                    pendingMissingHeading = AdapterMemory.Heading(reason);
                }
                return;
            }
            Adapter chosen = adapters[idx];
            if (reason == "mac")
            {
                SaveAdapter(chosen.Name, chosen.Mac, chosen.Description);
                bool nameTaken = false;
                foreach (Adapter a in adapters) if (a != chosen && a.Name == savedName) { nameTaken = true; break; }
                if (nameTaken)
                    Log("Found your remembered adapter by its MAC under the name '" + chosen.Name + "'. The name '" + savedName
                        + "' now belongs to a different adapter. Selected '" + chosen.Name + "'.", "OK");
                else
                    Log("Found your remembered adapter under its new name '" + chosen.Name + "' (was '" + savedName + "'). Selected it.", "OK");
            }
            else
            {
                if (reason == "name")
                {
                    Log("Interface set to '" + chosen.Name + "' (remembered).");
                    // Backfill only. The MACs agree here, or one side has none; a
                    // saved MAC is never replaced by a different adapter's MAC.
                    string keepMac = AdapterMemory.NormalizeMac(savedMac) ?? chosen.Mac;
                    if (AdapterMemory.SanitizeDesc(savedDesc) != AdapterMemory.SanitizeDesc(chosen.Description)
                        || AdapterMemory.NormalizeMac(savedMac) == null && AdapterMemory.NormalizeMac(chosen.Mac) != null)
                        SaveAdapter(chosen.Name, keepMac, chosen.Description);
                }
                else Log("Interface set to '" + chosen.Name + "'.");
            }
        }

        // Launch popup for a missing remembered adapter. SelectRemembered logs
        // the WARN and records the same message; the popup is shown at most once
        // per launch, from OnShown after the Return-to-DHCP reminder, so Refresh
        // and Show all never re-pop it. A user who ticked "Don't remind me again"
        // has adapter-popup-off.txt, which suppresses the popup but never the
        // WARN line. Tests replace the real dialog through AdapterMissingPrompt
        // (message -> "don't remind me again" ticked).
        string pendingMissingAdapter;
        string pendingMissingHeading;
        bool launchAdapterPopupHandled;
        internal Func<string, bool> AdapterMissingPrompt = null;

        void ShowAdapterMissingPopupIfNeeded()
        {
            launchAdapterPopupHandled = true;
            string message = pendingMissingAdapter;
            string heading = pendingMissingHeading ?? AdapterMemory.Heading("missing");
            pendingMissingAdapter = null;
            pendingMissingHeading = null;
            if (message == null) return;
            try { if (SettingsStore.Exists(AdapterPopupOffFile)) return; } catch { }
            bool dontRemind;
            if (AdapterMissingPrompt != null) dontRemind = AdapterMissingPrompt(message);
            else
                using (AdapterMissingForm popup = new AdapterMissingForm(this, dark, sc, heading, message))
                {
                    popup.ShowDialog(this);
                    dontRemind = popup.DontRemindAgain;
                }
            if (!dontRemind) return;
            try
            {
                EnsureAppDir();
                SettingsStore.WriteAllText(AdapterPopupOffFile, "Adapter-missing popup turned off in v" + BuildInfo.DisplayVersion + "\r\n");
                DebugLog.LogSettingsFile(AdapterPopupOffFile, "save-adapter-popup-off");
            }
            catch (Exception ex)
            {
                Log("Could not save the popup setting: " + ex.Message, "WARN");
            }
        }

        void OnAdapterChanged(object sender, EventArgs e)
        {
            string a = GetSelectedAlias();
            if (a != null && !selectingRemembered)
            {
                SaveAdapter(a, adapters[combo.SelectedIndex].Mac, adapters[combo.SelectedIndex].Description);
                Log("Interface set to '" + a + "' (remembered).");
            }
            RefreshKeepDhcp(a);
        }

        // The real Windows connection name. Never parse the dropdown's display
        // string (that is tidied for reading only and is not an interface ID).
        string GetSelectedAlias()
        {
            if (TestHost != null) return TestHost.SelectedAlias();
            if (combo.SelectedIndex < 0 || combo.SelectedIndex >= adapters.Count) return null;
            return adapters[combo.SelectedIndex].Name;
        }

        string AdapterStatus(string name)
        {
            if (TestHost != null) return TestHost.Status(name);
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                    if (ni.Name == name) return ni.OperationalStatus.ToString();
            }
            catch { }
            return "Unknown";
        }

        int RunProc(string file, string args, out string output)
        {
            ProcessStartInfo psi = new ProcessStartInfo(file, args);
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.CreateNoWindow = true;
            Stopwatch sw = Stopwatch.StartNew();
            try
            {
                using (Process p = Process.Start(psi))
                {
                    string o = p.StandardOutput.ReadToEnd();
                    string e = p.StandardError.ReadToEnd();
                    p.WaitForExit();
                    sw.Stop();
                    output = (o + e).Trim();
                    DebugLog.LogProc(file, args, p.ExitCode, o, e, sw.ElapsedMilliseconds);
                    return p.ExitCode;
                }
            }
            catch (Exception ex)
            {
                sw.Stop();
                output = ex.Message;
                DebugLog.LogProc(file, args, -1, "", ex.Message, sw.ElapsedMilliseconds);
                return -1;
            }
        }

        // 2.3.163 (security review item 8): start Windows tools by their full System32
        // path, never by bare name, so a netsh.exe or ipconfig.exe planted in the
        // working folder or on PATH is never run elevated.
        internal static string SysExe(string name)
        {
            return Path.Combine(Environment.SystemDirectory, name + ".exe");
        }

        int Netsh(string args, out string output)
        {
            if (TestHost != null) { output = TestHost.Netsh(args); return 0; }
            return RunProc(SysExe("netsh"), args, out output);
        }

        bool ValidateAdapterAlias(string alias)
        {
            if (string.IsNullOrEmpty(alias))
            {
                Log("Adapter validation failed: the interface name is empty.", "ERR");
                return false;
            }
            if (alias.IndexOfAny(new char[] { '"', '\r', '\n', '\0' }) >= 0)
            {
                Log("Adapter validation failed: the interface name contains unsafe characters.", "ERR");
                return false;
            }

            try
            {
                if (TestHost != null) { if (TestHost.Exists(alias)) return true; }
                else
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                    if (string.Equals(ni.Name, alias, StringComparison.Ordinal))
                        return true;
                Log("Adapter validation failed: '" + alias +
                    "' is not a currently listed interface.", "ERR");
            }
            catch (Exception ex)
            {
                Log("Adapter validation failed: " + ex.Message, "ERR");
            }
            return false;
        }

        void ShowCurrentConfig(string alias)
        {
            if (!ValidateAdapterAlias(alias)) return;
            Log("Current IPv4 config for '" + alias + "':");
            string outp;
            Netsh("interface ipv4 show addresses name=\"" + alias + "\"", out outp);
            foreach (string raw in outp.Replace("\r", "").Split('\n'))
            {
                string t = raw.Trim();
                if (t.Length > 0) Log("  " + t);
            }
            // netsh lists DHCP and static addresses alike; say which is which.
            AdapterInfo info = GetAdapterInfo(alias);
            if (info == null || !info.Dhcp) return;
            List<string> dhcp = new List<string>(), stat = new List<string>();
            foreach (UnicastIPAddressInformation ua in info.V4)
            {
                if (ua.PrefixOrigin == PrefixOrigin.Dhcp) dhcp.Add(ua.Address.ToString());
                else if (ua.PrefixOrigin == PrefixOrigin.Manual) stat.Add(ua.Address + "/" + ua.PrefixLength);
            }
            if (stat.Count > 0)
                Log("  DHCP on" + (dhcp.Count > 0 ? " (" + string.Join(", ", dhcp.ToArray()) + ")" : "") +
                    ", plus static: " + string.Join(", ", stat.ToArray()));
        }

        // ---------------- Keep DHCP (DHCP/static coexistence) ----------------
        // Windows 10 1703+ can keep DHCP on while static addresses sit alongside it
        // (netsh "dhcpstaticipcoexistence"). Without it, adding an address silently turns
        // DHCP off. Support shows up as a line in "netsh interface ipv4 show interface".
        // IPbind records exactly what it added, so Return to DHCP removes only that:
        // "set address source=dhcp" does NOT remove statics while coexistence is on, and
        // "delete address ... gateway=all" would also delete the DHCP default route.

        // BEGIN CoexistParse (self-contained; exercised by a unit test)
        internal enum CoexistState { Unsupported, Disabled, Enabled }

        internal static CoexistState ParseCoexistence(string showInterfaceOutput)
        {
            foreach (string raw in (showInterfaceOutput ?? "").Replace("\r", "").Split('\n'))
            {
                string t = raw.Trim();
                if (!t.StartsWith("DHCP/Static IP coexistence", StringComparison.OrdinalIgnoreCase)) continue;
                int colon = t.IndexOf(':');
                string v = colon < 0 ? "" : t.Substring(colon + 1).Trim();
                return string.Equals(v, "enabled", StringComparison.OrdinalIgnoreCase)
                    ? CoexistState.Enabled : CoexistState.Disabled;
            }
            return CoexistState.Unsupported;
        }
        // END CoexistParse

        // CI seam (2.3.161): always null in the app. Tests drive Apply and Return to
        // DHCP against an in-process fake adapter (fake netsh, lease and ARP probe).
        internal interface IAdapterHost
        {
            string SelectedAlias();
            bool Exists(string alias);
            string Status(string alias);
            AdapterInfo Info(string alias);
            string Netsh(string args);
            string NetshBatch(List<string> cmds);
            List<ArpHit> Probe(List<string> ips, Dictionary<string, uint> srcByIp);
            string DnsRegister(string guid);
        }
        internal IAdapterHost TestHost = null;

        internal sealed class AdapterInfo
        {
            public string Guid;
            public int Index;
            public bool Dhcp;
            public readonly List<UnicastIPAddressInformation> V4 = new List<UnicastIPAddressInformation>();
            public readonly List<string> Gateways = new List<string>();
        }

        void LogAdaptersRaw()
        {
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                    DebugLog.Debug("adapter raw name='" + ni.Name + "' desc='" + ni.Description
                        + "' id=" + ni.Id + " type=" + ni.NetworkInterfaceType
                        + " status=" + ni.OperationalStatus);
            }
            catch (Exception ex)
            {
                DebugLog.Debug("adapter enumeration failed: " + ex.Message);
            }
        }

        string CaptureAdapterState(string alias)
        {
            if (string.IsNullOrEmpty(alias)) return "(no adapter)";
            try
            {
                AdapterInfo info = GetAdapterInfo(alias);
                if (info == null) return alias + ": (not found)";
                StringBuilder sb = new StringBuilder();
                sb.Append(alias).Append(" dhcp=").Append(info.Dhcp);
                sb.Append(" ips=");
                for (int i = 0; i < info.V4.Count; i++)
                {
                    if (i > 0) sb.Append(",");
                    UnicastIPAddressInformation ua = info.V4[i];
                    sb.Append(ua.Address).Append("/").Append(ua.PrefixLength).Append("(").Append(ua.PrefixOrigin).Append(")");
                }
                sb.Append(" gateway=").Append(info.Gateways.Count == 0 ? "-" : string.Join(",", info.Gateways.ToArray()));
                string dns = "-";
                try
                {
                    foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                    {
                        if (ni.Name != alias) continue;
                        System.Collections.Generic.List<string> d = new System.Collections.Generic.List<string>();
                        foreach (System.Net.IPAddress a in ni.GetIPProperties().DnsAddresses)
                            if (a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                                d.Add(a.ToString());
                        if (d.Count > 0) dns = string.Join(",", d.ToArray());
                        break;
                    }
                }
                catch { }
                string metric = "?";
                if (info.Index > 0)
                {
                    string outp;
                    Netsh("interface ipv4 show interface " + info.Index, out outp);
                    foreach (string raw in (outp ?? "").Split(new char[] { '\n', '\r' }))
                    {
                        string line = raw.Trim();
                        int idx = line.LastIndexOf("Metric", StringComparison.OrdinalIgnoreCase);
                        if (idx < 0) continue;
                        string rest = line.Substring(idx + 6).Trim().TrimStart(':').Trim();
                        int m;
                        if (int.TryParse(rest.Split(' ')[0], out m)) { metric = m.ToString(); break; }
                    }
                }
                sb.Append(" dns=").Append(dns).Append(" metric=").Append(metric);
                return sb.ToString();
            }
            catch (Exception ex)
            {
                return alias + ": (" + ex.Message + ")";
            }
        }

        void LogAdapterDiff(string when, string before, string after)
        {
            DebugLog.Info("adapter state " + when + " before: " + before);
            DebugLog.Info("adapter state " + when + " after:  " + after);
            if (before == after) DebugLog.Info("adapter state " + when + " diff: (unchanged)");
            else DebugLog.Info("adapter state " + when + " diff: changed");
        }

        AdapterInfo GetAdapterInfo(string alias)
        {
            if (TestHost != null) return TestHost.Info(alias);
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.Name != alias) continue;
                    AdapterInfo a = new AdapterInfo();
                    a.Guid = ni.Id;
                    IPInterfaceProperties props = ni.GetIPProperties();
                    try
                    {
                        IPv4InterfaceProperties p4 = props.GetIPv4Properties();
                        if (p4 != null) { a.Index = p4.Index; a.Dhcp = p4.IsDhcpEnabled; }
                    }
                    catch { }
                    foreach (UnicastIPAddressInformation ua in props.UnicastAddresses)
                        if (ua.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                            a.V4.Add(ua);
                    foreach (GatewayIPAddressInformation ga in props.GatewayAddresses)
                        a.Gateways.Add(ga.Address.ToString());
                    return a;
                }
            }
            catch { }
            return null;
        }

        CoexistState DetectCoexist(AdapterInfo info)
        {
            if (info == null || info.Index <= 0) return CoexistState.Unsupported;
            string outp;
            Netsh("interface ipv4 show interface " + info.Index, out outp);
            return ParseCoexistence(outp);
        }

        void LoadKeepDhcpPref()
        {
            try
            {
                if (SettingsStore.Exists(KeepDhcpFile))
                {
                    DebugLog.LogSettingsFile(KeepDhcpFile, "load-keepdhcp");
                    keepDhcpPref = SettingsStore.ReadAllText(KeepDhcpFile).Trim() != "0";
                }
            }
            catch { keepDhcpPref = true; }
            settingKeepDhcp = true;
            try { chkKeepDhcp.Checked = keepDhcpPref; }
            finally { settingKeepDhcp = false; }
        }

        void SaveKeepDhcpPref()
        {
            try { EnsureAppDir(); SettingsStore.WriteAllText(KeepDhcpFile, keepDhcpPref ? "1" : "0"); DebugLog.LogSettingsFile(KeepDhcpFile, "save-keepdhcp"); }
            catch { }
        }

        // Enables the box only where Windows supports coexistence for this adapter.
        void RefreshKeepDhcp(string alias)
        {
            if (chkKeepDhcp == null) return;
            CoexistState st = alias == null ? CoexistState.Unsupported : DetectCoexist(GetAdapterInfo(alias));
            bool supported = st != CoexistState.Unsupported;
            settingKeepDhcp = true;
            try
            {
                chkKeepDhcp.Enabled = supported;
                chkKeepDhcp.Checked = supported && keepDhcpPref;
            }
            finally { settingKeepDhcp = false; }
            if (keepDhcpTip != null) keepDhcpTip.SetToolTip(chkKeepDhcp, supported ? KeepDhcpTipOn : KeepDhcpTipOff);
            if (!supported && alias != null && coexistNoteFor != alias)
            {
                coexistNoteFor = alias;
                Log("Keep DHCP isn't available on '" + alias +
                    "' (needs Windows 10 version 1703 or later). Apply uses static addresses only.");
            }
        }

        // What a Keep DHCP Apply added to one adapter, stored per adapter GUID in the
        // app's settings folder so Return to DHCP works after a restart.
        internal sealed class KeepRecord
        {
            public string Adapter;
            public readonly List<string[]> Addresses = new List<string[]>();   // { ip, prefix }
            public string Gateway;     // null = none
            public bool DnsChanged;
        }

        string RecordPath(string guid)
        {
            string safe = Regex.Replace(guid ?? "", "[^0-9A-Fa-f-]", "");
            if (safe.Length == 0) return null;
            return Path.Combine(AppDir, "keep-dhcp-" + safe.ToLowerInvariant() + ".txt");
        }

        // Every value is re-validated, since it ends up in netsh commands.
        KeepRecord LoadRecord(string guid)
        {
            string path = RecordPath(guid);
            if (path == null || !SettingsStore.Exists(path)) return null;
            try
            {
                KeepRecord r = new KeepRecord();
                bool sawMode = false, sawDns = false;
                foreach (string raw in SettingsStore.ReadAllLines(path))
                {
                    string l = (raw ?? "").Trim();
                    int eq = l.IndexOf('=');
                    if (eq <= 0 || l.StartsWith("#")) continue;
                    string k = l.Substring(0, eq).Trim().ToLowerInvariant();
                    string v = l.Substring(eq + 1).Trim();
                    if (k == "address")
                    {
                        string ip; int pfx;
                        if (TryCidr(v, out ip, out pfx)) r.Addresses.Add(new string[] { ip, pfx.ToString() });
                    }
                    else if (k == "gateway")
                    {
                        uint g;
                        if (TryIPv4(v, out g) && IsUsableHost(g)) r.Gateway = IPv4Text(g);
                    }
                    else if (k == "dns") { r.DnsChanged = v == "1"; sawDns = true; }
                    else if (k == "adapter") r.Adapter = v;
                    else if (k == "mode" && v == "keepdhcp") sawMode = true;
                }
                // 2.3.162 (X5): a record cut off mid-write has no closing dns= line; do not trust it.
                return (sawMode && sawDns) ? r : null;
            }
            catch (Exception ex)
            {
                Log("Could not read the Keep DHCP record: " + ex.Message, "WARN");
                return null;
            }
        }

        bool SaveRecord(string guid, KeepRecord r)
        {
            string path = RecordPath(guid);
            if (path == null) return false;
            try
            {
                EnsureAppDir();
                List<string> lines = new List<string>();
                lines.Add("# What IPbind added with Keep DHCP. Return to DHCP removes exactly these.");
                lines.Add("mode=keepdhcp");
                lines.Add("adapter=" + (r.Adapter ?? ""));
                foreach (string[] e in r.Addresses) lines.Add("address=" + e[0] + "/" + e[1]);
                if (r.Gateway != null) lines.Add("gateway=" + r.Gateway);
                lines.Add("dns=" + (r.DnsChanged ? "1" : "0"));
                // 2.3.162 (X5): write a temp file, then move it into place, so a crash or power
                // loss never leaves a half-written record.
                SettingsStore.WriteAllLines(path + ".tmp", lines.ToArray());
                if (SettingsStore.Exists(path)) SettingsStore.Replace(path + ".tmp", path, null);
                else SettingsStore.Move(path + ".tmp", path);
                return true;
            }
            catch (Exception ex)
            {
                Log("Could not save the Keep DHCP record: " + ex.Message, "WARN");
                return false;
            }
        }

        void DeleteRecord(string guid)
        {
            string path = RecordPath(guid);
            if (path == null) return;
            try { if (SettingsStore.Exists(path)) SettingsStore.Delete(path); } catch { }
        }

        // Targeted undo. Route first, by next hop only: never "gateway=all".
        List<string> RevertCommands(string alias, KeepRecord r, string register)
        {
            List<string> c = new List<string>();
            if (r.Gateway != null)
                c.Add("interface ipv4 delete route prefix=0.0.0.0/0 interface=\"" + alias + "\" nexthop=" + r.Gateway);
            foreach (string[] e in r.Addresses)
                c.Add("interface ipv4 delete address name=\"" + alias + "\" address=" + e[0]);
            if (r.DnsChanged)
                c.Add(DnsToDhcp(alias, register));
            return c;
        }

        // 2.3.161: only the recorded items still on the adapter. Deleting an address
        // or route that is already gone makes netsh print "Element not found.".
        static KeepRecord StillPresent(KeepRecord r, AdapterInfo info)
        {
            if (r == null || info == null) return r;
            KeepRecord p = new KeepRecord();
            p.Adapter = r.Adapter;
            p.DnsChanged = r.DnsChanged;
            HashSet<string> on = new HashSet<string>(StringComparer.Ordinal);
            foreach (UnicastIPAddressInformation ua in info.V4) on.Add(ua.Address.ToString());
            foreach (string[] e in r.Addresses) if (on.Contains(e[0])) p.Addresses.Add(e);
            if (r.Gateway != null && info.Gateways.Contains(r.Gateway)) p.Gateway = r.Gateway;
            return p;
        }

        static bool AllOn(AdapterInfo a, List<string[]> list)
        {
            HashSet<string> on = new HashSet<string>(StringComparer.Ordinal);
            foreach (UnicastIPAddressInformation ua in a.V4) on.Add(ua.Address.ToString());
            foreach (string[] e in list) if (!on.Contains(e[0])) return false;
            return true;
        }

        static List<string[]> ManualOn(AdapterInfo info)
        {
            List<string[]> manual = new List<string[]>();
            if (info != null)
                foreach (UnicastIPAddressInformation ua in info.V4)
                    if (ua.PrefixOrigin == PrefixOrigin.Manual)
                        manual.Add(new string[] { ua.Address.ToString(), ua.PrefixLength.ToString() });
            return manual;
        }

        // 2.3.162 (X2): the old record's items still on the adapter go into the new record
        // before the batch runs. Returns what was carried over from the old record.
        static KeepRecord AddOldLive(KeepRecord rec, KeepRecord old, AdapterInfo info)
        {
            KeepRecord carried = new KeepRecord();
            KeepRecord live = StillPresent(old, info);
            if (live == null) return carried;
            foreach (string[] e in live.Addresses)
            {
                bool have = false;
                foreach (string[] x in rec.Addresses) if (x[0] == e[0]) have = true;
                if (!have) { rec.Addresses.Add(e); carried.Addresses.Add(e); }
            }
            if (rec.Gateway == null && live.Gateway != null) { rec.Gateway = live.Gateway; carried.Gateway = live.Gateway; }
            if (!rec.DnsChanged && live.DnsChanged) { rec.DnsChanged = true; carried.DnsChanged = true; }
            return carried;
        }

        // After the batch: the carried-over items that are gone were reverted by the batch, so
        // they leave the record; the ones still there stay (the batch did not revert them).
        // New entries are never pruned. Saves again.
        void PruneCarried(KeepRecord rec, KeepRecord carried, AdapterInfo after, string guid)
        {
            if (carried == null) return;
            HashSet<string> on = new HashSet<string>(StringComparer.Ordinal);
            foreach (UnicastIPAddressInformation ua in after.V4) on.Add(ua.Address.ToString());
            bool survived = false;
            foreach (string[] e in carried.Addresses)
            {
                if (on.Contains(e[0])) { survived = true; continue; }
                rec.Addresses.RemoveAll(delegate (string[] x) { return x[0] == e[0]; });
            }
            if (carried.Gateway != null)
            {
                if (after.Gateways.Contains(carried.Gateway)) survived = true;
                else rec.Gateway = null;
            }
            if (carried.DnsChanged && !survived) rec.DnsChanged = false;
            SaveRecord(guid, rec);
        }

        // 2.3.161: DNS registration ("Register with which suffix") as it was before
        // IPbind's first DNS change, kept per adapter until Return to DHCP puts it back.
        // A gateway + DNS Apply sets register=none, and "set dnsservers source=dhcp"
        // alone leaves it at none.
        static string DnsToDhcp(string alias, string register)
        {
            return "interface ipv4 set dnsservers name=\"" + alias + "\" source=dhcp" +
                (register != null ? " register=" + register : "");
        }

        string DnsRegisterPath(string guid)
        {
            string safe = Regex.Replace(guid ?? "", "[^0-9A-Fa-f-]", "");
            if (safe.Length == 0) return null;
            return Path.Combine(AppDir, "dns-register-" + safe.ToLowerInvariant() + ".txt");
        }

        // Tcpip interface values: RegistrationEnabled 0 = none; otherwise
        // RegisterAdapterName 1 = both (primary and connection suffix), else primary.
        internal static string DnsRegisterMode(object registrationEnabled, object registerAdapterName)
        {
            int en = registrationEnabled is int ? (int)registrationEnabled : 1;
            int an = registerAdapterName is int ? (int)registerAdapterName : 0;
            if (en == 0) return "none";
            return an != 0 ? "both" : "primary";
        }

        string ReadDnsRegister(string guid)
        {
            if (TestHost != null) return TestHost.DnsRegister(guid);
            string safe = Regex.Replace(guid ?? "", "[^0-9A-Fa-f-]", "");
            if (safe.Length == 0) return null;
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(
                    @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\{" + safe + "}"))
                    return k == null ? null : DnsRegisterMode(k.GetValue("RegistrationEnabled"), k.GetValue("RegisterAdapterName"));
            }
            catch { return null; }
        }

        // Before an Apply that sets DNS. Keeps the first original only.
        void RememberDnsRegister(string guid)
        {
            string path = DnsRegisterPath(guid);
            if (path == null || SettingsStore.Exists(path)) return;
            string mode = ReadDnsRegister(guid);
            if (mode == null) return;
            try
            {
                EnsureAppDir();
                SettingsStore.WriteAllText(path + ".tmp", mode);   // 2.3.162 (X5): temp file, then move
                if (SettingsStore.Exists(path)) SettingsStore.Replace(path + ".tmp", path, null);
                else SettingsStore.Move(path + ".tmp", path);
            }
            catch { }
        }

        string SavedDnsRegister(string guid)
        {
            string path = DnsRegisterPath(guid);
            try
            {
                if (path != null && SettingsStore.Exists(path))
                {
                    string v = SettingsStore.ReadAllText(path).Trim().ToLowerInvariant();
                    if (v == "none" || v == "primary" || v == "both") return v;
                }
            }
            catch { }
            return null;
        }

        void ForgetDnsRegister(string guid)
        {
            string path = DnsRegisterPath(guid);
            try { if (path != null && SettingsStore.Exists(path)) SettingsStore.Delete(path); } catch { }
        }

        static bool InSubnet(uint addr, uint ip, int prefix)
        {
            uint mask = prefix <= 0 ? 0u : (0xFFFFFFFFu << (32 - Math.Min(prefix, 32)));
            return (addr & mask) == (ip & mask);
        }

        // BEGIN ApplySafety (self-contained; exercised by a unit test)
        internal enum DhcpOverlapKind { None, SameAsLease, InsideSubnet }

        internal static int ClampPrefix(int prefix)
        {
            if (prefix < 0) return 0;
            if (prefix > 32) return 32;
            return prefix;
        }

        internal static DhcpOverlapKind ClassifyDhcpOverlap(uint bindAddr, uint leaseAddr, int leasePrefix)
        {
            leasePrefix = ClampPrefix(leasePrefix);
            if (bindAddr == leaseAddr) return DhcpOverlapKind.SameAsLease;
            if (InSubnet(bindAddr, leaseAddr, leasePrefix)) return DhcpOverlapKind.InsideSubnet;
            return DhcpOverlapKind.None;
        }

        internal static string DhcpNetworkText(uint leaseAddr, int leasePrefix)
        {
            leasePrefix = ClampPrefix(leasePrefix);
            uint mask = leasePrefix == 0 ? 0u : (0xFFFFFFFFu << (32 - leasePrefix));
            return IPv4Text(leaseAddr & mask) + "/" + leasePrefix;
        }

        internal static string EqualDhcpAddressLog(string ip)
        {
            return ip + " is this adapter's DHCP address. Nothing was applied.";
        }

        internal static string InsideDhcpNetworkLog(string ip, string network)
        {
            return ip + " is inside the DHCP network " + network + ". Another device could be given this address.";
        }

        internal static string AddressInUseLog(string ip, string mac)
        {
            return ip + " is already in use on this network (MAC " + mac + "), skipped.";
        }

        internal static string AllAddressesInUseLog()
        {
            return "Every address was already in use on this network. Nothing was applied.";
        }

        internal static string FormatMac(byte[] mac, int length)
        {
            int n = length < 0 ? 0 : Math.Min(mac == null ? 0 : mac.Length, length);
            if (n < 1) return "";
            string[] parts = new string[n];
            for (int i = 0; i < n; i++) parts[i] = mac[i].ToString("x2");
            return string.Join("-", parts);
        }
        // END ApplySafety

        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        static extern int SendARP(uint destIP, uint srcIP, byte[] pMacAddr, ref int phyAddrLen);

        static uint ToIpAddr(uint hostOrder)
        {
            byte[] b = new byte[]
            {
                (byte)((hostOrder >> 24) & 0xFF),
                (byte)((hostOrder >> 16) & 0xFF),
                (byte)((hostOrder >> 8) & 0xFF),
                (byte)(hostOrder & 0xFF)
            };
            return BitConverter.ToUInt32(b, 0);
        }

        internal sealed class ArpHit
        {
            public string Ip;
            public string Mac;
        }

        // Probes only the given addresses, in parallel. SendARP is bounded by a
        // 1s per-address join and a 1.5s overall deadline so Apply stays responsive.
        // A timeout or error is treated as "not in use" (the address is not skipped).
        List<ArpHit> ProbeInUse(List<string> ips, Dictionary<string, uint> srcByIp)
        {
            if (TestHost != null) return TestHost.Probe(ips, srcByIp);
            List<ArpHit> hits = new List<ArpHit>();
            if (ips == null || ips.Count == 0) return hits;
            ArpHit[] found = new ArpHit[ips.Count];
            Thread[] threads = new Thread[ips.Count];
            for (int i = 0; i < ips.Count; i++)
            {
                int idx = i;
                string ip = ips[i];
                uint dest, src = 0;
                if (!TryIPv4(ip, out dest)) continue;
                if (srcByIp != null) srcByIp.TryGetValue(ip, out src);
                threads[idx] = new Thread(delegate()
                {
                    try
                    {
                        byte[] mac = new byte[8];
                        int len = 6;
                        int r = SendARP(ToIpAddr(dest), src == 0 ? 0u : ToIpAddr(src), mac, ref len);
                        if (r == 0 && len >= 6)
                        {
                            ArpHit hit = new ArpHit();
                            hit.Ip = ip;
                            hit.Mac = FormatMac(mac, 6);
                            found[idx] = hit;
                        }
                    }
                    catch { }
                });
                threads[idx].IsBackground = true;
                threads[idx].Start();
            }
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(1500);
            for (int i = 0; i < threads.Length; i++)
            {
                if (threads[i] == null) continue;
                int remain = (int)(deadline - DateTime.UtcNow).TotalMilliseconds;
                if (remain < 1) remain = 1;
                if (remain > 1000) remain = 1000;
                threads[i].Join(remain);
            }
            for (int i = 0; i < found.Length; i++)
                if (found[i] != null) hits.Add(found[i]);
            return hits;
        }

        // All netsh commands run in ONE netsh process via a script file. Spawning a
        // separate netsh.exe per address is what made this slow: on a managed machine,
        // endpoint security inspects every child process as it launches.
        string RunNetshBatch(List<string> cmds)
        {
            if (TestHost != null) return TestHost.NetshBatch(cmds);
            string outp = "";
            string script = Path.Combine(Path.GetTempPath(), "ipbind-" + Guid.NewGuid().ToString("N") + ".netsh");
            try
            {
                PrivateFile.WriteAllText(
                    script, string.Join("\r\n", cmds.ToArray()) + "\r\n");
                RunProc(SysExe("netsh"), "-f \"" + script + "\"", out outp);
            }
            catch (Exception ex) { outp = ex.Message; }
            finally { try { File.Delete(script); } catch { } }
            return outp;
        }

        // netsh prints harmless notes (e.g. "DHCP is already enabled") that are not
        // failures, so don't judge success by its output. Log real-looking errors as
        // warnings, everything else as info, then verify against the actual interface.
        void LogNetshOutput(string outp)
        {
            foreach (string raw in (outp ?? "").Replace("\r", "").Split('\n'))
            {
                string t = raw.Trim();
                if (t.Length == 0) continue;
                string low = t.ToLowerInvariant();
                bool looksBad = low.Contains("error") || low.Contains("failed")
                    || low.Contains("cannot") || low.Contains("incorrect") || low.Contains("not found");
                Log("  netsh: " + t, looksBad ? "WARN" : "INFO");
            }
        }

        // Return to DHCP while Keep DHCP is in effect: DHCP is already on, so remove just
        // what IPbind added (from the record, or, without one, the listed addresses that
        // are on the interface as manual addresses).
        bool RevertKeepDhcp(string alias, AdapterInfo info, KeepRecord rec)
        {
            KeepRecord undo = StillPresent(rec, info);
            if (undo != null)
            {
                Log("Removing the addresses IPbind added to '" + alias + "'. DHCP stays on...");
            }
            else
            {
                Log("No record of what IPbind added to '" + alias +
                    "'. Removing listed addresses found on it.", "WARN");
                undo = new KeepRecord();
                HashSet<string> listed = new HashSet<string>();
                foreach (string k in CanonicalList())
                {
                    string ip; int pfx;
                    if (TryCidr(k, out ip, out pfx)) listed.Add(ip);
                }
                foreach (UnicastIPAddressInformation ua in info.V4)
                {
                    string ip = ua.Address.ToString();
                    if (ua.PrefixOrigin == PrefixOrigin.Manual && listed.Contains(ip))
                        undo.Addresses.Add(new string[] { ip, ua.PrefixLength.ToString() });
                }
                // The saved Gateway support gateway, only if it serves one of those
                // addresses and is not on the DHCP address's subnet.
                uint gw;
                if (TryIPv4(txtGateway.Text.Trim(), out gw) && IsUsableHost(gw) &&
                    info.Gateways.Contains(IPv4Text(gw)))
                {
                    bool mine = false, dhcpSide = false;
                    foreach (string[] e in undo.Addresses)
                    {
                        uint v; if (TryIPv4(e[0], out v) && InSubnet(gw, v, int.Parse(e[1]))) mine = true;
                    }
                    foreach (UnicastIPAddressInformation ua in info.V4)
                    {
                        uint v;
                        if (ua.PrefixOrigin == PrefixOrigin.Dhcp && TryIPv4(ua.Address.ToString(), out v) &&
                            InSubnet(gw, v, ua.PrefixLength)) dhcpSide = true;
                    }
                    if (mine && !dhcpSide) undo.Gateway = IPv4Text(gw);
                }
                // 2.3.162 (X4): the saved DNS registration shows IPbind changed DNS on this
                // adapter, so the lost record's DNS goes back to automatic too.
                undo.DnsChanged = SavedDnsRegister(info.Guid) != null;
                if (undo.Addresses.Count == 0) Log("  None of the listed addresses are on the interface.");
            }

            HashSet<string> removing = new HashSet<string>();
            foreach (string[] e in undo.Addresses) removing.Add(e[0]);
            int others = 0;
            List<string> otherNames = new List<string>();
            foreach (UnicastIPAddressInformation ua in info.V4)
                if (ua.PrefixOrigin == PrefixOrigin.Manual && !removing.Contains(ua.Address.ToString()))
                {
                    others++;
                    otherNames.Add(ua.Address + "/" + ua.PrefixLength);
                }

            List<string> cmds = RevertCommands(alias, undo, SavedDnsRegister(info.Guid));
            if (others == 0)
                cmds.Add("interface ipv4 set interface \"" + alias + "\" dhcpstaticipcoexistence=disabled");
            else
                Log("  Left " + others + " other static address(es) on '" + alias +
                    "' alone, so Keep DHCP stays on for it: " + string.Join(", ", otherNames.ToArray()) + ".", "WARN");

            LogNetshOutput(RunNetshBatch(cmds));
            foreach (string[] e in undo.Addresses) Log("  - " + e[0] + "/" + e[1], "OK");
            if (undo.Gateway != null) Log("  - gateway " + undo.Gateway, "OK");
            if (undo.DnsChanged) Log("  DNS back to automatic (DHCP).", "OK");
            Log("Back to DHCP - verifying:", "OK");
            ShowCurrentConfig(alias);

            AdapterInfo after = GetAdapterInfo(alias);
            bool ok = after != null && after.Dhcp;
            if (after != null && !after.Dhcp) Log("DHCP does not appear to be enabled on the interface.", "WARN");
            if (after != null)
                foreach (UnicastIPAddressInformation ua in after.V4)
                    if (removing.Contains(ua.Address.ToString()))
                    {
                        ok = false;
                        Log("  " + ua.Address + " is still on the interface.", "WARN");
                    }
            if (ok)
            {
                // 2.3.163 (P4): a Return that leaves other addresses keeps an empty record, so a
                // second Return does nothing and a later Apply knows those addresses are not IPbind's.
                if (others == 0) DeleteRecord(info.Guid);
                else SaveRecord(info.Guid, new KeepRecord { Adapter = alias });
                // 2.3.162 (N11): always drop the saved DNS registration here, not only when this
                // undo changed DNS, so an older saved value can never be put back later.
                ForgetDnsRegister(info.Guid);
                Log("  DHCP stayed on the whole time.", "OK");
            }
            return ok;
        }

        // The only source for Apply: exactly the lines the textbox shows right now,
        // saved or not. Invalid lines go to skipped for the caller to log.
        internal List<string[]> ApplyEntries(List<string> skipped)
        {
            List<string[]> entries = new List<string[]>();
            foreach (string line in txtIPs.Lines)
            {
                if (string.IsNullOrEmpty((line ?? "").Trim())) continue;
                string ip; int pfx;
                if (TryCidr(line, out ip, out pfx)) entries.Add(new string[] { ip, pfx.ToString() });
                else if (skipped != null) skipped.Add(line.Trim());
            }
            return entries;
        }

        // Manual addresses on the adapter that are on a list IPbind has shipped as
        // its defaults (same address and prefix) and that the Keep DHCP record does
        // not already undo. A Keep DHCP Apply removes them, so an earlier Apply with
        // no record (made by IPbind Beta, whose settings folder is separate, or before
        // the settings folder was removed) never lingers next to the new list.
        // Addresses IPbind never shipped are left alone.
        internal static List<string[]> StaleDefaultAddresses(IEnumerable<string[]> manualOnAdapter, IEnumerable<string[]> recorded)
        {
            HashSet<string> shipped = DefaultsKeySet(DefaultIPs);
            foreach (string[] set in PreviousDefaultSets) shipped.UnionWith(DefaultsKeySet(set));
            HashSet<string> undone = new HashSet<string>(StringComparer.Ordinal);
            if (recorded != null)
                foreach (string[] e in recorded) undone.Add(e[0]);
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            List<string[]> stale = new List<string[]>();
            foreach (string[] e in manualOnAdapter)
            {
                if (shipped.Contains(e[0] + "/" + e[1]) && !undone.Contains(e[0]) && seen.Add(e[0]))
                    stale.Add(new string[] { e[0], e[1] });
            }
            return stale;
        }

        // ---------------- actions ----------------
        bool InvokeBind()
        {
            string alias = GetSelectedAlias();
            if (alias == null) { Log("No interface selected.", "WARN"); return false; }
            if (!ValidateAdapterAlias(alias)) return false;

            string status = AdapterStatus(alias);
            if (status != "Up")
            {
                Log("Interface '" + alias + "' is '" + status + "', not connected (Up).", "WARN");
#if IPBIND_WPF
                // The WPF Beta has no native message boxes. With no handler, cancel.
                DialogResult ans = WpfDisconnectedPrompt != null && WpfDisconnectedPrompt(
                    "Interface not connected",
                    "The interface '" + alias + "' is currently '" + status + "', not connected.\r\n\r\n" +
                    "Windows will not bind static addresses to a disconnected interface, so this likely " +
                    "won't take effect until it is connected.\r\n\r\nApply anyway?")
                    ? DialogResult.Yes : DialogResult.No;
#else
                DialogResult ans = MessageBox.Show(
                    "The interface '" + alias + "' is currently '" + status + "', not connected.\r\n\r\n" +
                    "Windows will not bind static addresses to a disconnected interface, so this likely " +
                    "won't take effect until it is connected.\r\n\r\nApply anyway?",
                    "Interface not connected", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
#endif
                if (ans != DialogResult.Yes) { Log("Apply cancelled - interface not connected.", "WARN"); return false; }
                Log("Proceeding on a disconnected interface at user request.", "WARN");
            }

            SaveList(true);

            GatewayPlan gwPlan;
            if (!TryBuildGatewayPlan(out gwPlan))
            {
                Log("Nothing was applied. Fix the gateway settings and try again.", "ERR");
                return false;
            }

            List<string> skipped = new List<string>();
            List<string[]> entries = ApplyEntries(skipped);
            foreach (string bad in skipped) Log("Skipping invalid entry: '" + bad + "'", "WARN");
            if (entries.Count == 0) { Log("No valid addresses to apply.", "WARN"); return false; }

            // With a gateway, the chosen address goes first: it becomes the primary
            // ("set address") entry, which is where netsh attaches the gateway.
            if (gwPlan != null)
            {
                int gi = entries.FindIndex(delegate (string[] e)
                {
                    return e[0] == gwPlan.Ip && e[1] == gwPlan.Prefix.ToString();
                });
                if (gi > 0) { string[] g = entries[gi]; entries.RemoveAt(gi); entries.Insert(0, g); }
            }

            AdapterInfo info = GetAdapterInfo(alias);
            CoexistState coexist = DetectCoexist(info);
            bool keep = chkKeepDhcp.Checked;
            if (keep && coexist == CoexistState.Unsupported)
            {
                Log("Keep DHCP isn't available on '" + alias +
                    "' (needs Windows 10 version 1703 or later). Applying static addresses only.", "WARN");
                keep = false;
            }
            KeepRecord old = info != null ? LoadRecord(info.Guid) : null;

            // Apply-time safety: never bind the adapter's own DHCP address, warn
            // when a bind address sits in a DHCP lease subnet, and skip addresses
            // that already answer ARP on that subnet. Isolated (non-DHCP-subnet)
            // entries are not probed, so air-gapped use stays fast. Lease info is
            // read here, before Keep DHCP or static mode changes the adapter.
            List<string[]> leases = new List<string[]>();
            if (info != null)
            {
                foreach (UnicastIPAddressInformation ua in info.V4)
                {
                    if (ua.PrefixOrigin != PrefixOrigin.Dhcp) continue;
                    uint leaseAddr;
                    if (!TryIPv4(ua.Address.ToString(), out leaseAddr)) continue;
                    leases.Add(new string[] { ua.Address.ToString(), ua.PrefixLength.ToString(), DhcpNetworkText(leaseAddr, ua.PrefixLength) });
                }
            }
            foreach (string[] e in entries)
            {
                uint bindAddr;
                if (!TryIPv4(e[0], out bindAddr)) continue;
                foreach (string[] lease in leases)
                {
                    uint leaseAddr;
                    if (!TryIPv4(lease[0], out leaseAddr)) continue;
                    if (ClassifyDhcpOverlap(bindAddr, leaseAddr, int.Parse(lease[1])) == DhcpOverlapKind.SameAsLease)
                    {
                        Log(EqualDhcpAddressLog(e[0]), "ERR");
                        return false;
                    }
                }
            }
            Dictionary<string, uint> probeSrc = new Dictionary<string, uint>();
            List<string> inside = new List<string>();
            foreach (string[] e in entries)
            {
                uint bindAddr;
                if (!TryIPv4(e[0], out bindAddr)) continue;
                foreach (string[] lease in leases)
                {
                    uint leaseAddr;
                    if (!TryIPv4(lease[0], out leaseAddr)) continue;
                    if (ClassifyDhcpOverlap(bindAddr, leaseAddr, int.Parse(lease[1])) != DhcpOverlapKind.InsideSubnet)
                        continue;
                    Log(InsideDhcpNetworkLog(e[0], lease[2]), "WARN");
                    if (!probeSrc.ContainsKey(e[0]))
                    {
                        probeSrc[e[0]] = leaseAddr;
                        inside.Add(e[0]);
                    }
                    break;
                }
            }
            HashSet<string> alreadyHeld = new HashSet<string>(StringComparer.Ordinal);
            if (info != null)
                foreach (UnicastIPAddressInformation ua in info.V4)
                    alreadyHeld.Add(ua.Address.ToString());
            if (old != null)
                foreach (string[] e in old.Addresses)
                    alreadyHeld.Add(e[0]);
            List<string> toProbe = new List<string>();
            foreach (string ip in inside)
                if (!alreadyHeld.Contains(ip)) toProbe.Add(ip);
            if (toProbe.Count > 0)
            {
                List<ArpHit> hits = ProbeInUse(toProbe, probeSrc);
                if (hits.Count > 0)
                {
                    HashSet<string> used = new HashSet<string>(StringComparer.Ordinal);
                    foreach (ArpHit hit in hits)
                    {
                        used.Add(hit.Ip);
                        Log(AddressInUseLog(hit.Ip, hit.Mac), "WARN");
                    }
                    List<string[]> kept = new List<string[]>();
                    foreach (string[] e in entries)
                        if (!used.Contains(e[0])) kept.Add(e);
                    if (kept.Count == 0)
                    {
                        Log(AllAddressesInUseLog(), "ERR");
                        return false;
                    }
                    if (gwPlan != null)
                    {
                        bool gwKept = false;
                        foreach (string[] e in kept)
                            if (e[0] == gwPlan.Ip && e[1] == gwPlan.Prefix.ToString()) gwKept = true;
                        if (!gwKept)
                        {
                            Log(gwPlan.Ip + " was the Gateway support address, so the gateway was not applied.", "WARN");
                            gwPlan = null;
                        }
                    }
                    entries = kept;
                }
            }

            List<string> cmds = new List<string>();
            cmds.Add("interface ipv4 set interface \"" + alias + "\" dadtransmits=0");
            // Undo an earlier Keep DHCP Apply first, so its items never linger.
            if (old != null) cmds.AddRange(RevertCommands(alias, StillPresent(old, info), SavedDnsRegister(info.Guid)));
            if (keep && info != null)
            {
                List<string[]> manual = new List<string[]>();
                foreach (UnicastIPAddressInformation ua in info.V4)
                    if (ua.PrefixOrigin == PrefixOrigin.Manual)
                        manual.Add(new string[] { ua.Address.ToString(), ua.PrefixLength.ToString() });
                List<string[]> stale = StaleDefaultAddresses(manual, old != null ? old.Addresses : null);
                if (stale.Count > 0)
                {
                    List<string> names = new List<string>();
                    foreach (string[] e in stale) names.Add(e[0] + "/" + e[1]);
                    Log((old == null ? "No record of what IPbind added to '" + alias + "'. " : "") +
                        "Removing " + stale.Count + " leftover IPbind default address(es) from an earlier Apply: " +
                        string.Join(", ", names.ToArray()), "WARN");
                    foreach (string[] e in stale)
                        cmds.Add("interface ipv4 delete address name=\"" + alias + "\" address=" + e[0]);
                }
            }
            KeepRecord rec = null;
            HashSet<string> preHeld = new HashSet<string>(StringComparer.Ordinal);
            List<string[]> recEntries = new List<string[]>();
            bool gwHeld = false, gwAsRoute = false;   // 2.3.163 (P3)
            if (keep)
            {
                Log("Applying " + entries.Count + " static IP(s) to '" + alias + "' alongside DHCP (single batch)...");
                if (!info.Dhcp)
                {
                    // Left static (e.g. by Static only): back to DHCP before adding.
                    Log("  The interface is static; switching it to DHCP first.");
                    cmds.Add("interface ipv4 set address name=\"" + alias + "\" source=dhcp");
                    cmds.Add(DnsToDhcp(alias, SavedDnsRegister(info.Guid)));
                }
                cmds.Add("interface ipv4 set interface \"" + alias + "\" dhcpstaticipcoexistence=enabled");
                // 2.3.162 (X3): a manual address that was already on the adapter before this
                // Apply, and that neither the old record nor the leftover-default cleanup covers,
                // is the user's: leave it, and do not record it (Return would delete it).
                HashSet<string> oldIps = new HashSet<string>(StringComparer.Ordinal);
                KeepRecord oldLiveForHeld = StillPresent(old, info);
                if (oldLiveForHeld != null) foreach (string[] e in oldLiveForHeld.Addresses) oldIps.Add(e[0]);
                HashSet<string> cleanedIps = new HashSet<string>(StringComparer.Ordinal);
                foreach (string[] e in StaleDefaultAddresses(ManualOn(info), old != null ? old.Addresses : null)) cleanedIps.Add(e[0]);
                // (Not when the adapter is static: the switch to DHCP above clears every manual address.)
                if (info.Dhcp)
                    foreach (UnicastIPAddressInformation ua in info.V4)
                    {
                        string held = ua.Address.ToString();
                        if (ua.PrefixOrigin == PrefixOrigin.Manual && !oldIps.Contains(held) && !cleanedIps.Contains(held))
                            preHeld.Add(held);
                    }
                // 2.3.163 (P3): a gateway already on the adapter that the old record does not own
                // (the user's route, or DHCP's own router) is left alone and not recorded.
                string oldGw = oldLiveForHeld != null ? oldLiveForHeld.Gateway : null;
                gwHeld = gwPlan != null && info.Dhcp && info.Gateways.Contains(gwPlan.Gateway) && oldGw != gwPlan.Gateway;
                foreach (string[] e in entries)
                {
                    string ip = e[0];
                    bool isGwEntry = gwPlan != null && ip == gwPlan.Ip && e[1] == gwPlan.Prefix.ToString();
                    if (preHeld.Contains(ip))
                    {
                        // 2.3.163 (P2): name the adapter's own prefix; with no record, ownership is unknown, so warn.
                        string heldPfx = e[1];
                        foreach (UnicastIPAddressInformation ua in info.V4)
                            if (ua.PrefixOrigin == PrefixOrigin.Manual && ua.Address.ToString() == ip) heldPfx = ua.PrefixLength.ToString();
                        if (old != null)
                            Log("  " + ip + "/" + heldPfx + " was already on the adapter; left as is and not recorded.", "INFO");
                        else
                            Log("  " + ip + "/" + heldPfx + " was already on the adapter; left as is and not recorded. IPbind has no record of an earlier Apply here, so if IPbind added it, Return to DHCP will not remove it (remove it in Windows network settings).", "WARN");
                        // 2.3.163 (P3): the gateway's address is the user's: add only the gateway route.
                        if (isGwEntry && !gwHeld)
                        {
                            cmds.Add("interface ipv4 add route prefix=0.0.0.0/0 interface=\"" + alias + "\" nexthop=" + gwPlan.Gateway + " metric=" + GatewayMetric);
                            gwAsRoute = true;
                        }
                        continue;
                    }
                    recEntries.Add(e);
                    string mask = MaskFromPrefix(int.Parse(e[1]));
                    string c = "interface ipv4 add address name=\"" + alias + "\" address=" + ip + " mask=" + mask;
                    if (isGwEntry && !gwHeld)
                        c += " gateway=" + gwPlan.Gateway + " gwmetric=" + GatewayMetric;
                    cmds.Add(c);
                }
                rec = new KeepRecord();
                rec.Adapter = alias;
                rec.Addresses.AddRange(recEntries);
                rec.Gateway = (gwPlan != null && !gwHeld) ? gwPlan.Gateway : null;
                rec.DnsChanged = gwPlan != null && gwPlan.Dns1 != null;
            }
            else
            {
                Log("Applying " + entries.Count + " static IP(s) to '" + alias + "' (single batch)...");
                if (coexist == CoexistState.Enabled)
                    cmds.Add("interface ipv4 set interface \"" + alias + "\" dhcpstaticipcoexistence=disabled");
                cmds.Add("interface ipv4 set address name=\"" + alias + "\" source=dhcp");
                bool first = true;
                foreach (string[] e in entries)
                {
                    string ip = e[0];
                    string mask = MaskFromPrefix(int.Parse(e[1]));
                    if (first && gwPlan != null)
                        cmds.Add("interface ipv4 set address name=\"" + alias + "\" source=static address=" + ip +
                                 " mask=" + mask + " gateway=" + gwPlan.Gateway + " gwmetric=" + GatewayMetric);
                    else
                        cmds.Add(first
                            ? "interface ipv4 set address name=\"" + alias + "\" static " + ip + " " + mask
                            : "interface ipv4 add address name=\"" + alias + "\" " + ip + " " + mask);
                    first = false;
                }
            }
            if (gwPlan != null && gwPlan.Dns1 != null)
            {
                // register=none: never publish these bench addresses to corporate DNS.
                cmds.Add("interface ipv4 set dnsservers name=\"" + alias + "\" source=static address=" +
                         gwPlan.Dns1 + " register=none validate=no");
                if (gwPlan.Dns2 != null)
                    cmds.Add("interface ipv4 add dnsservers name=\"" + alias + "\" address=" +
                             gwPlan.Dns2 + " index=2 validate=no");
            }

            // Record before running, so a crash mid-batch still leaves a way back.
            // Without a record, Return to DHCP could not undo this Apply: stop instead.
            // 2.3.161: a saved record is never deleted again here (2.3.160 deleted the
            // record it had just saved whenever an older one existed).
            // 2.3.162 (X2): the batch also reverts the old record. If it fails before that, the old
            // addresses stay on the adapter, so the record keeps them until the batch has run.
            KeepRecord carried = rec != null ? AddOldLive(rec, old, info) : null;
            if (rec != null)
            {
                if (!SaveRecord(info.Guid, rec))
                {
                    Log("Nothing was applied. IPbind could not save its Keep DHCP record, so Return to DHCP could not undo this Apply.", "ERR");
                    return false;
                }
            }
            // 2.3.163 (P1b): an old record is deleted only after the batch is proven (below).
            if (gwPlan != null && gwPlan.Dns1 != null && info != null) RememberDnsRegister(info.Guid);

            string outp = RunNetshBatch(cmds);

            foreach (string[] e in (keep ? recEntries : entries))
                Log("  + " + e[0] + "/" + e[1], "OK");
            if (gwPlan != null)
            {
                if (gwHeld)
                    Log("  gateway " + gwPlan.Gateway + " was already on the adapter; left as is and not recorded.", "INFO");
                else
                    Log("  gateway " + gwPlan.Gateway + " (metric " + GatewayMetric + ") on " +
                        gwPlan.Ip + "/" + gwPlan.Prefix + (gwAsRoute ? " (as a route)" : ""), "OK");
                if (gwPlan.Dns1 != null)
                    Log("  DNS " + gwPlan.Dns1 + (gwPlan.Dns2 != null ? ", " + gwPlan.Dns2 : ""), "OK");
                else if (!keep)
                    Log("No DNS set. Website names may not work through this adapter. " +
                        "Try your router's address (often the same as the gateway).", "WARN");
            }
            LogNetshOutput(outp);

            Log("Bind complete - verifying:", "OK");
            ShowCurrentConfig(alias);

            // Success = every intended address is actually present on the interface
            // (and, with Keep DHCP, DHCP is still on).
            List<string> want = new List<string>();
            foreach (string[] e in entries) want.Add(e[0]);
            int found = 0;
            bool gwFound = false;
            AdapterInfo after = GetAdapterInfo(alias);
            if (after != null)
            {
                foreach (UnicastIPAddressInformation ua in after.V4)
                    if (want.Contains(ua.Address.ToString())) found++;
                if (gwPlan != null && after.Gateways.Contains(gwPlan.Gateway)) gwFound = true;
            }
            if (rec != null && after != null) PruneCarried(rec, carried, after, info.Guid);
            if (gwPlan != null && !gwFound)
                Log("Gateway " + gwPlan.Gateway + " is not showing on the interface yet.", "WARN");
            bool ok = found >= want.Count;
            if (!ok) Log("Only " + found + " of " + want.Count + " addresses are present on the interface.", "WARN");
            if (keep && after != null && !after.Dhcp)
            {
                ok = false;
                Log("DHCP turned off on the interface; Keep DHCP did not take effect.", "WARN");
            }
            else if (keep && ok)
                Log("  DHCP is still on.", "OK");
            // 2.3.163 (P1, P1b): undo information is dropped only once the adapter shows the batch
            // ran: every address this batch adds (pre-held ones excluded) is present.
            List<string[]> added = keep ? recEntries : entries;
            bool proven = after != null && info != null && (!keep || after.Dhcp) && added.Count > 0 && AllOn(after, added);
            if (proven && rec == null && old != null) DeleteRecord(info.Guid);
            // 2.3.162 (N11), moved after the proof: this Apply sets no DNS and the DNS registration
            // saved by an earlier Apply was used (the undo, or the switch back to DHCP). Drop it,
            // unless the record still carries an old DNS change that the batch did not undo.
            if (proven && !(gwPlan != null && gwPlan.Dns1 != null) && ((old != null && old.DnsChanged) || (keep && !info.Dhcp)) && !(rec != null && rec.DnsChanged)) ForgetDnsRegister(info.Guid);
            if (status != "Up") Log("Interface is not connected - addresses will activate once it comes up.", "WARN");
            return ok;
        }

        bool InvokeDhcp()
        {
            string alias = GetSelectedAlias();
            if (alias == null) { Log("No interface selected.", "WARN"); return false; }
            if (!ValidateAdapterAlias(alias)) return false;
            Log("Returning '" + alias + "' to DHCP...");

            AdapterInfo info = GetAdapterInfo(alias);
            KeepRecord rec = info != null ? LoadRecord(info.Guid) : null;
            CoexistState coexist = DetectCoexist(info);
            if (info != null && info.Dhcp && (rec != null || coexist == CoexistState.Enabled))
                return RevertKeepDhcp(alias, info, rec);

            // Same one-process batching as the bind path.
            List<string> cmds = new List<string>();
            string register = info != null ? SavedDnsRegister(info.Guid) : null;
            if (rec != null) cmds.AddRange(RevertCommands(alias, StillPresent(rec, info), register));
            cmds.Add("interface ipv4 set address name=\"" + alias + "\" source=dhcp");
            cmds.Add(DnsToDhcp(alias, register));
            if (coexist == CoexistState.Enabled)
                cmds.Add("interface ipv4 set interface \"" + alias + "\" dhcpstaticipcoexistence=disabled");
            string outp = RunNetshBatch(cmds);
            // 2.3.162 (X1): the record and the saved DNS value are deleted only once DHCP is confirmed (below).

            // Kick off a lease renewal but DON'T wait for it. The interface is already
            // configured for DHCP at this point; blocking on ipconfig /renew waits for the
            // full discover/request handshake (often many seconds). Windows acquires the
            // lease on its own - we just nudge it in the background.
            if (TestHost == null)
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(SysExe("ipconfig"), "/renew \"" + alias + "\"");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                Process.Start(psi);
            }
            catch { }

            // Success = the interface is configured for DHCP. This is a config flag, set the
            // instant source=dhcp ran - it does not wait for a lease to be acquired.
            // 2.3.162 (X1): read through GetAdapterInfo (the test seam) before the verifying line.
            AdapterInfo afterReturn = GetAdapterInfo(alias);
            bool dhcpOk = afterReturn != null && afterReturn.Dhcp;
            if (dhcpOk)
            {
                Log("  DHCP re-enabled, DNS reset. Lease will refresh in the background.");
                Log("Back to DHCP - verifying:", "OK");
            }
            else Log("Return to DHCP did not finish. Checking the interface:", "WARN");
            ShowCurrentConfig(alias);
            if (dhcpOk && info != null)
            {
                if (rec != null) DeleteRecord(info.Guid);
                ForgetDnsRegister(info.Guid);
            }
            if (!dhcpOk) Log("DHCP does not appear to be enabled on the interface.", "WARN");
            else if (TestHost == null) StartLeaseWatch(alias);
            return dhcpOk;
        }

        // Watches in the background for the DHCP server to actually hand the interface an
        // address, then logs it. Runs off the UI thread so it never holds up the button.
        void StartLeaseWatch(string alias)
        {
            System.Threading.Thread t = new System.Threading.Thread(delegate()
            {
                for (int i = 0; i < 30; i++)
                {
                    System.Threading.Thread.Sleep(1000);
                    try
                    {
                        foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                        {
                            if (ni.Name != alias) continue;
                            foreach (UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                            {
                                string ip = ua.Address.ToString();
                                if (ip.Contains(":")) continue;            // skip IPv6
                                if (ua.PrefixOrigin != PrefixOrigin.Dhcp) continue;  // only a real DHCP lease
                                Log("DHCP lease acquired: " + ip + " on '" + alias + "'.", "OK");
                                return;
                            }
                        }
                    }
                    catch { }
                }
                Log("No DHCP address seen yet on '" + alias + "' (lease may still be pending).", "INFO");
            });
            t.IsBackground = true;
            t.Start();
        }

        // ---------------- UI ----------------
        void SetBusy(string text)
        {
            btnBind.Enabled = false; btnDhcp.Enabled = false;
            lblStatus.ForeColor = dark ? Color.FromArgb(200, 200, 200) : Color.FromArgb(60, 60, 60);
            lblStatus.Text = text;
            lblStatus.Update();
        }
        void SetStatusLine(string text, string level)
        {
            if (level == "OK")
                lblStatus.ForeColor = dark ? ConsoleBox.OkColor : Color.FromArgb(30, 120, 40);
            else if (level == "WARN")
                lblStatus.ForeColor = dark ? ConsoleBox.WarnColor : Color.FromArgb(160, 100, 10);
            else if (level == "ERR")
                lblStatus.ForeColor = dark ? ConsoleBox.ErrColor : Color.FromArgb(180, 40, 40);
            else
                lblStatus.ForeColor = dark ? Color.FromArgb(200, 200, 200) : Color.FromArgb(60, 60, 60);
            lblStatus.Text = text;
        }
        void EndBusy(bool ok, string okMsg, string failMsg)
        {
            btnBind.Enabled = true; btnDhcp.Enabled = true;
            if (ok) SetStatusLine("OK - " + okMsg, "OK");
            else SetStatusLine(failMsg, "ERR");
        }

        // Same wording for Apply and Return to DHCP. A missing selection is not
        // a failed netsh run, so the status stays amber, not red.
        const string PickInterfaceFirst = "Pick an interface first";
        bool RequireInterface()
        {
            if (GetSelectedAlias() != null) return true;
            Log("No interface selected.", "WARN");
            SetStatusLine(PickInterfaceFirst, "WARN");
            return false;
        }
        void OnApply()
        {
            using (DebugLog.Time("Apply"))
            {
                if (!RequireInterface()) return;
                string alias = GetSelectedAlias();
                string before = CaptureAdapterState(alias);
                SetBusy("Applying static IPs...");
                bool ok = InvokeBind();
                EndBusy(ok, "Static IPs applied",
                            "Failed to apply static IPs");
                LogAdapterDiff("Apply", before, CaptureAdapterState(alias));
            }
        }
        void OnReturnToDhcp()
        {
            using (DebugLog.Time("Return to DHCP"))
            {
                if (!RequireInterface()) return;
                string alias = GetSelectedAlias();
                string before = CaptureAdapterState(alias);
                SetBusy("Returning to DHCP...");
                bool ok = InvokeDhcp();
                EndBusy(ok, "Returned to DHCP",
                            "Failed to return to DHCP");
                LogAdapterDiff("Return", before, CaptureAdapterState(alias));
            }
        }

        void CheckForUpdatesOnLaunch()
        {
            if (launchUpdateCheckStarted) return;
            launchUpdateCheckStarted = true;
            if (!LaunchUpdateCheckEnabled()) return;   // user chose manual-only updates
            Thread thread = new Thread(delegate()
            {
                UpdateInfo info;
                try { info = UpdateChecker.Check(); }
                catch { return; }
                if (!info.IsNewer) return;

                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (IsDisposed || updateDismissed) return;
                        lblUpdateBanner.Text =
                            "Version " + VersionText.ForDisplay(info.RemoteVersion) + " is available.";
                        updateBanner.Visible = true;
                        ApplyLeftColumnStatusLayout();
                        updateBanner.BringToFront();
                    });
                }
                catch { }
            });
            thread.IsBackground = true;
            thread.Start();
        }

        void InstallUpdateFromBanner(object sender, EventArgs e)
        {
            btnUpdateNow.Enabled = false;
            btnUpdateLater.Enabled = false;
            btnUpdateNow.Text = "Updating...";
            lblUpdateBanner.Text = "Downloading update; IPbind will restart.";
            Thread thread = new Thread(delegate()
            {
                try
                {
                    UpdateChecker.DownloadAndRestart();
                    try { BeginInvoke((MethodInvoker)delegate { Application.Exit(); }); }
                    catch { }
                }
                catch (Exception ex)
                {
                    try
                    {
                        BeginInvoke((MethodInvoker)delegate
                        {
                            if (IsDisposed) return;
                            lblUpdateBanner.Text = UpdateChecker.DescribeError(ex);
                            btnUpdateNow.Text = "Update";
                            btnUpdateNow.Enabled = true;
                            btnUpdateLater.Enabled = true;
                        });
                    }
                    catch { }
                }
            });
            thread.IsBackground = true;
            thread.Start();
        }

        void DismissUpdateBanner(object sender, EventArgs e)
        {
            updateDismissed = true;
            updateBanner.Visible = false;
            ApplyLeftColumnStatusLayout();
        }

        Button MakeButton(string text, int x, int y, int w, int h)
        {
            Button b = new Button();
            b.Text = text;
            b.Location = P(x, y);
            b.Size = Z(w, h);
            b.FlatStyle = FlatStyle.Standard;
            return b;
        }

        Font UiFont(float pt, FontStyle style) { return new Font("Segoe UI", pt, style); }

        // Width of a left-box option checkbox: glyph, gap and caption at this scale.
        int OptionWidth(CheckBox box)
        {
            Size text = TextRenderer.MeasureText(box.Text, box.Font);
            return text.Width + U(24);
        }

        // Distance from a check box's left edge to the right edge of its drawn text
        // (glyph, gap and text as Windows actually renders them at this DPI). Drawn
        // on a stand-alone copy so MainForm's handle is not created early.
        int TextInkRight(CheckBox box)
        {
            try
            {
                using (CheckBox probe = new CheckBox())
                {
                    probe.Text = box.Text;
                    probe.Font = box.Font;
                    probe.Size = box.Size;
                    probe.CheckAlign = box.CheckAlign;
                    probe.TextAlign = box.TextAlign;
                    probe.FlatStyle = box.FlatStyle;
                    probe.BackColor = Color.White;
                    probe.ForeColor = Color.Black;
                    using (Bitmap bmp = new Bitmap(probe.Width, probe.Height))
                    {
                        probe.DrawToBitmap(bmp, new Rectangle(Point.Empty, probe.Size));
                        for (int x = bmp.Width - 1; x >= 0; x--)
                            for (int y = 0; y < bmp.Height; y++)
                            {
                                Color c = bmp.GetPixel(x, y);
                                // Any pixel clearly darker than the white background
                                // counts, so the anti-aliased edge of the last letter is
                                // included, as it is on screen.
                                if (c.R + c.G + c.B < 765 - 300) return x + 1;
                            }
                    }
                }
            }
            catch { }
            return box.Width - U(6);
        }

        // Same measurement as the UI-suite ALIGN check: the right edge of the
        // caption ink as this checkbox will actually paint it (native in light
        // mode, Beta 8-DIP gap in dark chrome). Stand-alone probe so MainForm's
        // handle is not created early.
        int CaptionInkRight(CheckBox box)
        {
            try
            {
                ThemedCheckBox srcBox = box as ThemedCheckBox;
                using (ThemedCheckBox probe = new ThemedCheckBox())
                {
                    probe.Text = box.Text;
                    probe.Font = box.Font;
                    probe.Size = box.Size;
                    probe.CheckAlign = box.CheckAlign;
                    probe.TextAlign = box.TextAlign;
                    probe.FlatStyle = box.FlatStyle;
                    Color bg = box.BackColor.IsEmpty ? Color.White : box.BackColor;
                    probe.BackColor = bg;
                    probe.ForeColor = box.ForeColor.IsEmpty ? Color.Black : box.ForeColor;
                    if (srcBox != null && srcBox.UseDarkChrome) probe.ApplyDark(true);
                    int w = Math.Max(1, probe.Width);
                    int h = Math.Max(1, probe.Height);
                    using (Bitmap bmp = new Bitmap(w, h))
                    {
                        probe.DrawToBitmap(bmp, new Rectangle(0, 0, w, h));
                        Color sample = bmp.GetPixel(Math.Max(0, w - 1), Math.Min(1, h - 1));
                        for (int x = w - 1; x >= 0; x--)
                            for (int y = 0; y < h; y++)
                            {
                                Color c = bmp.GetPixel(x, y);
                                if (Math.Abs(c.R - sample.R) + Math.Abs(c.G - sample.G) + Math.Abs(c.B - sample.B) > 300)
                                    return x + 1;
                            }
                    }
                }
            }
            catch { }
            return TextInkRight(box);
        }

        // Slide only the Keep DHCP / Gateway support pair horizontally so the
        // "Gateway support" caption ink lines up with Refresh's right edge.
        // Y and every other control stay put. Call after ApplyTheme so dark
        // chrome (and the Beta gap) is already in effect; light mode keeps the
        // native ink and typically does not move.
        void AlignGatewayPair(Button refresh)
        {
            if (refresh == null || chkGateway == null || chkKeepDhcp == null) return;
            int ink = CaptionInkRight(chkGateway);
            if (ink <= 0) return;
            chkGateway.Location = new Point(refresh.Right - ink, U(72));
            chkKeepDhcp.Location = new Point(chkGateway.Left - U(28) - chkKeepDhcp.Width, U(72));
        }

        Label MakeRowLabel(string text, int x, int y)
        {
            Label l = new Label();
            l.Text = text;
            l.Font = UiFont(8F, FontStyle.Regular);
            l.Location = P(x, y);
            l.Size = Z(x == 20 ? 98 : 64, 23);
            l.TextAlign = ContentAlignment.MiddleLeft;
            l.Visible = false;
            Controls.Add(l);
            return l;
        }

        TextBox MakeIpBox(int x, int y)
        {
            TextBox t = new TextBox();
            t.Location = P(x, y);
            t.Width = U(188);
            t.MaxLength = 15;
            t.Visible = false;
            t.TextChanged += delegate { SaveGatewaySettings(); };
            Controls.Add(t);
            return t;
        }

        // ---------------- dark mode ----------------
        static bool IsDarkMode()
        {
            return WindowTheme.IsAppDark();
        }

        const int WM_DPICHANGED = 0x02E0;

        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int Left, Top, Right, Bottom; }

        bool dpiChanging;

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            WindowTheme.ApplyTitleBar(this, dark);
        }

        const int WM_DISPLAYCHANGE = 0x007E;

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_DPICHANGED)
            {
                int oldDpi = DpiWindow.WindowDpi(Handle);
                Size oldSize = Size;
                if (!dpiChanging)
                {
                    dpiChanging = true;
                    try
                    {
                        // The process is system-DPI aware, so this message is
                        // unusual (tests post it; a future per-monitor switch
                        // would too). Do not dispose fonts or relayout here.
                        SuspendLayout();
                        if (m.LParam != IntPtr.Zero)
                        {
                            RECT suggested = (RECT)Marshal.PtrToStructure(m.LParam, typeof(RECT));
                            Bounds = new Rectangle(suggested.Left, suggested.Top, Width, Height);
                        }
                        ResumeLayout(true);
                    }
                    finally { dpiChanging = false; }
                }
                int newDpi = (int)(m.WParam.ToInt64() & 0xFFFF);
                DebugLog.Info("WM_DPICHANGED main oldDpi=" + oldDpi + " newDpi=" + newDpi
                    + " oldSize=" + oldSize + " newSize=" + Size + " bounds=" + Bounds);
                return;
            }
            if (m.Msg == WM_DISPLAYCHANGE)
                DebugLog.Info("WM_DISPLAYCHANGE wParam=" + m.WParam.ToInt64());
            base.WndProc(ref m);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            shown = true;
            FitToWorkingArea(true);
            if (dark)
            {
                WindowTheme.ApplyPreferredAppMode();
                DarkenScrollbars(this.Controls);
            }
            CheckForUpdatesOnLaunch();
            // After the main window has painted: the Return-to-DHCP reminder.
            BeginInvoke((MethodInvoker)ShowStartupDialogs);
        }

        // Launch dialogs, one after the other: the Return-to-DHCP reminder (Exit
        // there closes IPbind), then the missing-adapter popup if it applies.
        void ShowStartupDialogs()
        {
            if (IsDisposed) return;
            if (!ShowDhcpReminderIfNeeded()) return;
            if (IsDisposed) return;
            ShowUpdateFailedNoticeIfNeeded();
            if (IsDisposed) return;
            ShowAdapterMissingPopupIfNeeded();
        }

        // 2.3.165 (RC pass list item 3): the update helper writes update-error.txt
        // next to the exe when an update fails and then relaunches this exe. Show
        // that once, after the Return-to-DHCP reminder, in the same dialog style as
        // the missing-adapter popup. UpdateErrorNotice.Take deletes the file before
        // the dialog opens, so the notice can never repeat on the next launch.
        void ShowUpdateFailedNoticeIfNeeded()
        {
            string details = UpdateErrorNotice.Take(Path.GetDirectoryName(Path.GetFullPath(Application.ExecutablePath)));
            if (details == null) return;
            Log("The last update failed and the current version was kept: " + details, "WARN");
            using (AdapterMissingForm notice = new AdapterMissingForm(
                this, dark, sc, UpdateErrorNotice.Heading, UpdateErrorNotice.Message(details)))
            {
                notice.HideDontRemindRow();
                notice.ShowDialog(this);
            }
        }

        // Shown at every launch until the user clicks Continue with "Don’t show this
        // again" ticked. Anything other than Continue closes IPbind. The flag file is new in 2.3.125, so fresh installs and the first
        // launch after updating from an older version both see it.
        bool ShowDhcpReminderIfNeeded()
        {
            if (IsDisposed) return false;
            try { if (SettingsStore.Exists(DhcpReminderFile)) return true; } catch { }
            bool proceed, remember;
            using (DhcpReminderForm reminder = new DhcpReminderForm(this, dark, sc))
            {
                proceed = reminder.ShowDialog(this) == DialogResult.OK;
                remember = proceed && reminder.DontShowAgain;
            }
            if (!proceed)
            {
                // Exit, Esc, X or Alt+F4 on the reminder: quit without touching any
                // adapter and without saving the opt-out.
                Close();
                return false;
            }
            if (!remember) return true;
            try
            {
                EnsureAppDir();
                SettingsStore.WriteAllText(DhcpReminderFile, "Return to DHCP reminder dismissed in v" + BuildInfo.DisplayVersion + "\r\n"); DebugLog.LogSettingsFile(DhcpReminderFile, "save-reminder");
            }
            catch (Exception ex)
            {
                Log("Could not save the reminder setting: " + ex.Message, "WARN");
            }
            return true;
        }

        protected override void OnLocationChanged(EventArgs e)
        {
            base.OnLocationChanged(e);
            if (!shown || fittingWorkingArea) return;

            Rectangle workingArea = Screen.FromControl(this).WorkingArea;
            if (workingArea != fittedWorkingArea)
                FitToWorkingArea(true);
        }

        // The optional update banner shares reserved space with the left-column status.
        // No captioned controls are resized, so text retains its designed DPI-scaled bounds.
        void ApplyLeftColumnStatusLayout()
        {
            lblStatus.Location = P(20, updateBanner.Visible ? 512 : 472);
        }

        // If an unusually large DPI makes the full design wider or taller than the
        // working area, give up console viewport space first. The console has its own
        // scrollbars; action buttons and their captions always retain their design size.
        void ApplyRightColumnLayout(int availableWidth, int availableHeight)
        {
            int consoleWidth = Math.Min(U(520), Math.Max(U(270), availableWidth - U(580)));
            int consoleHeight = Math.Min(U(466), Math.Max(U(140), availableHeight - U(94)));
            console.Size = new Size(consoleWidth, consoleHeight);
            btnClear.Location = new Point(console.Right - U(80), U(14));
            btnAbout.Location = new Point(console.Right - btnAbout.Width, console.Bottom + U(10));
        }

        void FitToWorkingArea(bool center)
        {
            if (fittingWorkingArea || !IsHandleCreated) return;
            fittingWorkingArea = true;
            try
            {
                Rectangle workingArea = Screen.FromControl(this).WorkingArea;
                fittedWorkingArea = workingArea;

                // WorkingArea excludes the taskbar. Leave a small physical-pixel margin
                // on every side so borders and taskbar auto-hide affordances remain clear.
                int margin = Math.Max(8, U(8));
                int maxOuterWidth = Math.Max(1, workingArea.Width - margin * 2);
                int maxOuterHeight = Math.Max(1, workingArea.Height - margin * 2);
                int chromeWidth = Math.Max(0, Width - ClientSize.Width);
                int chromeHeight = Math.Max(0, Height - ClientSize.Height);
                int maxClientWidth = Math.Max(1, maxOuterWidth - chromeWidth);
                int maxClientHeight = Math.Max(1, maxOuterHeight - chromeHeight);

                int designedWidth = U(1100);
                int designedHeight = U(560);
                int protectedWidth = U(850);
                int protectedHeight = U(540);
                bool needsWholeFormScrolling =
                    maxClientWidth < protectedWidth || maxClientHeight < protectedHeight;
                AutoScroll = needsWholeFormScrolling;
                AutoScrollMinSize = needsWholeFormScrolling
                    ? new Size(designedWidth, designedHeight)
                    : Size.Empty;

                MaximumSize = new Size(maxOuterWidth, maxOuterHeight);
                ClientSize = new Size(
                    Math.Min(designedWidth, maxClientWidth),
                    Math.Min(designedHeight, maxClientHeight));
                ApplyLeftColumnStatusLayout();
                ApplyRightColumnLayout(
                    needsWholeFormScrolling ? designedWidth : ClientSize.Width,
                    needsWholeFormScrolling ? designedHeight : ClientSize.Height);

                if (center)
                {
                    int x = workingArea.Left + (workingArea.Width - Width) / 2;
                    int y = workingArea.Top + (workingArea.Height - Height) / 2;
                    Location = new Point(
                        Math.Max(workingArea.Left + margin, x),
                        Math.Max(workingArea.Top + margin, y));
                }
            }
            finally
            {
                fittingWorkingArea = false;
            }
        }

        // Give scrollable controls dark scrollbars. WinForms paints scrollbars with the OS
        // theme and ignores BackColor, so this is the only way to darken them.
        // ComboBoxes use DarkMode_CFD (and ThemedComboBox chrome); Explorer does not
        // style combo fields, arrows, or the open list.
        void DarkenScrollbars(Control.ControlCollection cc)
        {
            foreach (Control c in cc)
            {
                if (c is ComboBox)
                {
                    ThemedComboBox themed = c as ThemedComboBox;
                    if (themed != null) themed.ApplyDark(true);
                    else WindowTheme.ApplyCombo((ComboBox)c, true);
                }
                else if (c is TextBoxBase || c is ListBox)
                {
                    try { WindowTheme.SetWindowTheme(c.Handle, "DarkMode_Explorer", null); } catch { }
                }
                if (c.Controls.Count > 0) DarkenScrollbars(c.Controls);
            }
        }

        // Draw the closed field ourselves so Windows does not paint the selected
        // adapter with the system highlight merely because the ComboBox has focus.
        // The open list still highlights its active row so keyboard/mouse selection
        // remains obvious.
        void DrawAdapterItem(object sender, DrawItemEventArgs e)
        {
            if (e.Bounds.Width <= 0 || e.Bounds.Height <= 0) return;
            ComboBox combo = (ComboBox)sender;

            bool editField = (e.State & DrawItemState.ComboBoxEdit) != 0;
            bool selectedListItem =
                combo.DroppedDown && !editField && (e.State & DrawItemState.Selected) != 0;

            Color back = combo.BackColor;
            Color fore = combo.ForeColor;
            if (selectedListItem)
            {
                back = dark ? Color.FromArgb(70, 70, 70) : SystemColors.Highlight;
                fore = dark ? FgCol : SystemColors.HighlightText;
            }
            else if (!combo.Enabled || (e.State & DrawItemState.Disabled) != 0)
            {
                fore = dark ? SubCol : SystemColors.GrayText;
            }

            using (SolidBrush brush = new SolidBrush(back))
                e.Graphics.FillRectangle(brush, e.Bounds);

            string text =
                e.Index >= 0 && e.Index < combo.Items.Count
                    ? combo.Items[e.Index].ToString()
                    : combo.Text;
            Rectangle textBounds = new Rectangle(
                e.Bounds.X + U(3), e.Bounds.Y,
                Math.Max(0, e.Bounds.Width - U(6)), e.Bounds.Height);
            TextRenderer.DrawText(
                e.Graphics, text, combo.Font, textBounds, fore,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                TextFormatFlags.NoPadding);
        }

        // Detect the OS theme and, if dark, recolor the controls. Light mode is left
        // exactly as designed. Called at the end of BuildUi.
        void ApplyTheme()
        {
            dark = IsDarkMode();
            if (!dark) return;

            BgCol     = Color.FromArgb(32, 32, 32);
            PanelCol  = Color.FromArgb(50, 50, 50);
            InputCol  = Color.FromArgb(24, 24, 24);
            FgCol     = Color.FromArgb(230, 230, 230);
            SubCol    = Color.FromArgb(150, 150, 150);
            BorderCol = Color.FromArgb(80, 80, 80);

            this.BackColor = BgCol;
            StyleTree(this.Controls);
        }

        void StyleTree(Control.ControlCollection cc)
        {
            foreach (Control c in cc)
            {
                if (c == console) { /* already dark and readable - leave it */ }
                else if (c == btnBind || c == btnDhcp) { /* accent buttons keep their color */ }
                else if (c == lblStatus) { c.ForeColor = FgCol; } // live color set in SetBusy/EndBusy
                else if (c is Panel)
                {
                    c.BackColor = PanelCol;
                    c.ForeColor = FgCol;
                }
                else if (c is Button)
                {
                    Button b = (Button)c;
                    b.FlatStyle = FlatStyle.Flat;
                    b.BackColor = PanelCol;
                    b.ForeColor = FgCol;
                    b.FlatAppearance.BorderColor = BorderCol;
                }
                else if (c is TextBox)
                {
                    c.BackColor = InputCol;
                    c.ForeColor = FgCol;
                    ((TextBox)c).BorderStyle = BorderStyle.FixedSingle;
                }
                else if (c is ComboBox)
                {
                    c.BackColor = InputCol;
                    c.ForeColor = FgCol;
                    ThemedComboBox themed = c as ThemedComboBox;
                    if (themed != null) themed.ApplyDark(true);
                    else ((ComboBox)c).FlatStyle = FlatStyle.Standard;
                }
                else if (c is LinkLabel)
                {
                    LinkLabel ll = (LinkLabel)c;
                    ll.ForeColor = SubCol;
                    ll.LinkColor = Color.FromArgb(90, 160, 240);
                }
                else if (c is CheckBox)
                {
                    c.ForeColor = FgCol;
                    ThemedCheckBox themedBox = c as ThemedCheckBox;
                    if (themedBox != null) themedBox.ApplyDark(true);
                }
                else if (c is Label)
                {
                    // italic = the subtitle; keep it dimmer for hierarchy. Others full strength.
                    c.ForeColor = (c.Font != null && c.Font.Italic) ? SubCol : FgCol;
                }

                if (c.Controls.Count > 0) StyleTree(c.Controls);
            }
        }

        void BuildUi()
        {
            this.Text = BuildInfo.AppName + " v" + BuildInfo.DisplayVersion;
            this.Font = new Font("Segoe UI", 9F);
            this.AutoScaleMode = AutoScaleMode.None;
            this.FormBorderStyle = FormBorderStyle.FixedSingle;
            this.MaximizeBox = false;
            this.StartPosition = FormStartPosition.CenterScreen;
            this.BackColor = Color.White;
            try
            {
                System.IO.Stream ico = typeof(MainForm).Assembly.GetManifestResourceStream("IPbind.app.ico");
                if (ico != null) this.Icon = new Icon(ico);
                else this.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch { try { this.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { } }

            // read the real device DPI WITHOUT creating this form's handle early
            // (creating it early breaks CenterScreen - the window centers at its default
            //  size, then grows, ending up too low). The desktop DC gives system DPI.
            try { using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) { sc = g.DpiX / 96f; } }
            catch { sc = 1f; }

            this.ClientSize = Z(1100, 560);
            this.SuspendLayout();

            Label lblTitle = new Label();
            lblTitle.Text = BuildInfo.AppName;
            lblTitle.Font = UiFont(16F, FontStyle.Bold);
            // 8 to 38, ending exactly where the subtitle starts, so the 16 pt title
            // is not clipped at 150% and never overlaps the subtitle after rounding.
            lblTitle.Location = P(20, 8);
            lblTitle.Size = new Size(U(520), U(38) - U(8));
            lblTitle.TextAlign = ContentAlignment.MiddleCenter;
            Controls.Add(lblTitle);

            Label lblSub = new Label();
            lblSub.Text = "Static IP Binder for easily accessing air-gapped equipment spread across multiple IP ranges";
            lblSub.Font = UiFont(9F, FontStyle.Italic);
            lblSub.Location = P(20, 38);
            lblSub.Size = Z(520, 34);
            lblSub.TextAlign = ContentAlignment.MiddleCenter;
            lblSub.ForeColor = Color.FromArgb(90, 90, 90);
            Controls.Add(lblSub);

            Label lblAdapter = new Label();
            lblAdapter.Text = "\u2460 Select your LAN interface";
            lblAdapter.Font = UiFont(9F, FontStyle.Bold);
            lblAdapter.Location = P(20, 74);
            lblAdapter.AutoSize = true;
            Controls.Add(lblAdapter);

            combo = new ThemedComboBox();
            combo.Location = P(20, 94);
            combo.Size = Z(420, 24);
            combo.DropDownStyle = ComboBoxStyle.DropDownList;
            combo.DrawMode = DrawMode.OwnerDrawFixed;
            combo.DrawItem += DrawAdapterItem;
            combo.DropDown += delegate { combo.Invalidate(); };
            combo.DropDownClosed += delegate { combo.Invalidate(); };
            combo.SelectedIndexChanged += OnAdapterChanged;
            Controls.Add(combo);

            // Keep DHCP and Gateway support share one row above Refresh, 28 px apart
            // as before. The pair is placed below, once Refresh exists, so the last
            // letter of "Gateway support" ends at Refresh's right edge.
            chkKeepDhcp = new ThemedCheckBox();
            chkKeepDhcp.Text = "Keep DHCP";
            chkKeepDhcp.Font = UiFont(8F, FontStyle.Regular);
            chkKeepDhcp.Size = new Size(OptionWidth(chkKeepDhcp), U(20));
            chkKeepDhcp.CheckAlign = ContentAlignment.MiddleLeft;
            chkKeepDhcp.TextAlign = ContentAlignment.MiddleLeft;
            chkKeepDhcp.Checked = true;
            chkKeepDhcp.CheckedChanged += delegate
            {
                if (settingKeepDhcp) return;
                keepDhcpPref = chkKeepDhcp.Checked;
                SaveKeepDhcpPref();
                Log(keepDhcpPref
                    ? "Keep DHCP on (remembered). Apply adds the addresses alongside DHCP."
                    : "Keep DHCP off (remembered). Apply sets static addresses only.");
            };
            Controls.Add(chkKeepDhcp);
            keepDhcpTip = new ToolTip();
            keepDhcpTip.AutoPopDelay = 10000;
            keepDhcpTip.InitialDelay = 400;
            keepDhcpTip.ReshowDelay = 200;
            keepDhcpTip.ShowAlways = true;
            keepDhcpTip.SetToolTip(chkKeepDhcp, KeepDhcpTipOn);

            Button btnRefresh = MakeButton("Refresh", 448, 93, 92, 26);
            btnRefresh.Click += delegate { using (DebugLog.Time("Refresh")) LoadAdapters(); };
            Controls.Add(btnRefresh);

            chkAll = new ThemedCheckBox();
            chkAll.Text = "Show all adapters (include virtual / cellular / VPN)";
            chkAll.Font = UiFont(8F, FontStyle.Regular);
            chkAll.Location = P(20, 122);
            chkAll.Size = Z(370, 20);
            chkAll.CheckedChanged += delegate { LoadAdapters(); };
            Controls.Add(chkAll);

            chkGateway = new ThemedCheckBox();
            chkGateway.Text = "Gateway support";
            chkGateway.Font = UiFont(8F, FontStyle.Regular);
            chkGateway.Size = new Size(OptionWidth(chkGateway), U(20));
            chkGateway.CheckAlign = ContentAlignment.MiddleLeft;
            chkGateway.TextAlign = ContentAlignment.MiddleLeft;
            chkGateway.CheckedChanged += delegate
            {
                ApplyGatewayLayout();
                SaveGatewaySettings();
                if (!loadingGateway)
                    Log(chkGateway.Checked
                        ? "Gateway support on (remembered). Choose one address and enter its gateway and optional DNS."
                        : "Gateway support off (remembered). Static IPs only, no gateway or DNS.");
            };
            Controls.Add(chkGateway);
            // Row y 72-92: under the subtitle (which ends at 72), above Refresh (93),
            // level with "Select your LAN interface".
            chkGateway.Location = new Point(btnRefresh.Right - TextInkRight(chkGateway), U(72));
            chkKeepDhcp.Location = new Point(chkGateway.Left - U(28) - chkKeepDhcp.Width, U(72));

            // Gateway support is off by default; warn before someone turns it on.
            gatewayTip = new ToolTip();
            gatewayTip.AutoPopDelay = 10000;
            gatewayTip.InitialDelay = 400;
            gatewayTip.ReshowDelay = 200;
            gatewayTip.ShowAlways = true;
            gatewayTip.SetToolTip(chkGateway, "Only enable if you know what you're doing!");

            lblIPs = new TitleNoteLabel();
            lblIPs.TitleText = IpLabelTitle;
            lblIPs.NoteText = IpLabelNote;
            lblIPs.Font = UiFont(9F, FontStyle.Bold);
            lblIPs.Location = P(20, 146);
            lblIPs.Size = Z(530, 22);
            lblIPs.TextAlign = ContentAlignment.MiddleLeft;
            Controls.Add(lblIPs);

            txtIPs = new AutoHideScrollBox();
            txtIPs.Multiline = true;
            txtIPs.ScrollBars = ScrollBars.None;
            txtIPs.Location = P(20, 170);
            txtIPs.Size = Z(520, 196);
            txtIPs.Font = new Font("Consolas", 10F);
            ((AutoHideScrollBox)txtIPs).SetAreaName("ips");
            txtIPs.TextChanged += delegate
            {
                RefreshGatewayChoices();
                AutoHideScrollBox ips = txtIPs as AutoHideScrollBox;
                if (ips != null) ips.SyncThumbOnly();
            };
            Controls.Add(txtIPs);

            // Gateway rows (hidden until Gateway support is on). They sit in the bottom
            // 62px of the IP list's normal area, which the list gives up when shown.
            lblGwOn = MakeRowLabel("Use gateway on:", 20, 310);
            cboGwIp = new ThemedComboBox();
            cboGwIp.Location = P(122, 310);
            cboGwIp.Size = Z(150, 24);
            cboGwIp.DropDownStyle = ComboBoxStyle.DropDownList;
            cboGwIp.DrawMode = DrawMode.OwnerDrawFixed;
            cboGwIp.DrawItem += DrawAdapterItem;
            cboGwIp.DropDown += delegate { cboGwIp.Invalidate(); };
            cboGwIp.DropDownClosed += delegate { cboGwIp.Invalidate(); };
            cboGwIp.SelectionChangeCommitted += delegate
            {
                gwChoice = cboGwIp.SelectedIndex >= 0 ? (string)cboGwIp.SelectedItem : "";
                SaveGatewaySettings();
            };
            Controls.Add(cboGwIp);
            lblGateway = MakeRowLabel("Gateway:", 284, 310);
            txtGateway = MakeIpBox(352, 310);
            lblDns1 = MakeRowLabel("DNS 1:", 20, 339);
            txtDns1 = MakeIpBox(122, 339);
            txtDns1.Width = U(150);
            lblDns2 = MakeRowLabel("DNS 2:", 284, 339);
            txtDns2 = MakeIpBox(352, 339);

            Button btnSaveList = MakeButton("Save List", 20, 372, 166, 28);
            btnSaveList.Click += delegate { SaveList(false); };
            Controls.Add(btnSaveList);

            Button btnRestore = MakeButton("Restore Defaults", 197, 372, 166, 28);
            btnRestore.Click += delegate { RestoreDefaults(); };
            Controls.Add(btnRestore);

            Button btnShow = MakeButton("Show Current", 374, 372, 166, 28);
            btnShow.Click += delegate
            {
                using (DebugLog.Time("Show Current"))
                {
                    string a = GetSelectedAlias();
                    if (a == null) { Log("No interface selected.", "WARN"); return; }
                    ShowCurrentConfig(a);
                }
            };
            Controls.Add(btnShow);

            btnBind = MakeButton(UiCopy.ApplyButton, 20, 406, 255, 60);
            btnBind.Font = UiFont(12F, FontStyle.Bold);
            btnBind.BackColor = UiCopy.ApplyButtonBack;
            btnBind.ForeColor = Color.White;
            btnBind.FlatStyle = FlatStyle.Flat;
            btnBind.FlatAppearance.BorderSize = 0;
            btnBind.Click += delegate { OnApply(); };
            Controls.Add(btnBind);

            btnDhcp = MakeButton(UiCopy.DhcpButton, 285, 406, 255, 60);
            btnDhcp.Font = UiFont(12F, FontStyle.Bold);
            btnDhcp.BackColor = UiCopy.DhcpButtonBack;
            btnDhcp.ForeColor = Color.White;
            btnDhcp.FlatStyle = FlatStyle.Flat;
            btnDhcp.FlatAppearance.BorderSize = 0;
            btnDhcp.Click += delegate { OnReturnToDhcp(); };
            Controls.Add(btnDhcp);

            lblStatus = new Label();
            lblStatus.Text = "Ready.";
            lblStatus.Font = UiFont(10F, FontStyle.Bold);
            lblStatus.Location = P(20, 472);
            lblStatus.Size = Z(520, 38);
            lblStatus.TextAlign = ContentAlignment.MiddleCenter;
            lblStatus.ForeColor = Color.FromArgb(60, 60, 60);
            Controls.Add(lblStatus);

            Label lblConsole = new Label();
            lblConsole.Text = "Console output";
            lblConsole.Font = UiFont(9F, FontStyle.Bold);
            lblConsole.Location = P(560, 18);
            lblConsole.AutoSize = true;
            Controls.Add(lblConsole);

            btnClear = MakeButton("Clear", 1000, 14, 80, 24);
            btnClear.Click += delegate
            {
                console.Clear();
                console.SyncThumbOnly();
            };
            Controls.Add(btnClear);

            console = new ConsoleBox();
            console.Multiline = true;
            console.ScrollBars = RichTextBoxScrollBars.None;
            console.ReadOnly = true;
            console.Location = P(560, 44);
            console.Size = Z(520, 466);
            console.Font = new Font("Consolas", 9F);
            console.BackColor = Color.FromArgb(18, 18, 18);
            console.ForeColor = Color.FromArgb(210, 210, 210);
            console.SetAreaName("console");
            Controls.Add(console);

            updateBanner = new Panel();
            updateBanner.Location = P(20, 472);
            updateBanner.Size = Z(520, 38);
            updateBanner.BorderStyle = BorderStyle.FixedSingle;
            updateBanner.BackColor = Color.FromArgb(245, 247, 250);
            updateBanner.Visible = false;

            lblUpdateBanner = new Label();
            lblUpdateBanner.Location = P(8, 5);
            lblUpdateBanner.Size = Z(294, 26);
            lblUpdateBanner.TextAlign = ContentAlignment.MiddleLeft;
            lblUpdateBanner.AutoEllipsis = true;
            updateBanner.Controls.Add(lblUpdateBanner);

            btnUpdateNow = MakeButton("Update", 308, 5, 96, 26);
            btnUpdateNow.Click += InstallUpdateFromBanner;
            updateBanner.Controls.Add(btnUpdateNow);

            btnUpdateLater = MakeButton("Later", 410, 5, 96, 26);
            btnUpdateLater.Click += DismissUpdateBanner;
            updateBanner.Controls.Add(btnUpdateLater);
            Controls.Add(updateBanner);

            // 984 = console left (560) + console width (520) - About width (96),
            // so the button is right-aligned with the console from the first paint.
            btnAbout = MakeButton("About", 984, 520, 96, 26);
            btnAbout.Font = UiFont(8F, FontStyle.Regular);
            btnAbout.Click += delegate
            {
                using (DebugLog.Time("About"))
                using (AboutForm about = new AboutForm(this, dark, sc, UpdateCheckFile, new string[] { DhcpReminderFile, AdapterPopupOffFile }))
                    about.ShowDialog(this);
            };
            Controls.Add(btnAbout);

            ApplyTheme();
            if (lblIPs != null)
                lblIPs.NoteColor = dark ? SubCol : Color.FromArgb(90, 90, 90);
            AlignGatewayPair(btnRefresh);
            this.ResumeLayout(true);
        }
    }
    internal static class SettingsStore
    {
        public const string Header = "; IPbind portable settings (2.3.167). Keep this file next to the exe.";

        // Test seams.
        internal static string ExePathOverride { get; set; }
        internal static string AppDataDirOverride { get; set; }
        internal static bool? InstalledOverride { get; set; }

        static readonly object gate = new object();
        static bool decided;
        static bool portable;
        static bool iniActive;
        static bool fellBack;
        static string iniPath;

        public static string ExePath
        {
            get
            {
                if (!string.IsNullOrEmpty(ExePathOverride)) return ExePathOverride;
                return System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName;
            }
        }

        public static string AppDataDir
        {
            get
            {
                if (!string.IsNullOrEmpty(AppDataDirOverride)) return AppDataDirOverride;
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    BuildInfo.AppName);
            }
        }

        // The installed copy: unins000.exe next to the exe, and this channel's
        // HKCU uninstall entry points at that folder. Anything else is portable.
        public static bool IsInstalledCopy(string exePath)
        {
            try
            {
                if (string.IsNullOrEmpty(exePath)) return false;
                string dir = Path.GetDirectoryName(Path.GetFullPath(exePath));
                if (string.IsNullOrEmpty(dir) || !File.Exists(Path.Combine(dir, "unins000.exe")))
                    return false;
                string uninstall;
                return InstalledVersionSync.TryReadUninstallString(dir, out uninstall);
            }
            catch { return false; }
        }

        public static string IniPathFor(string exePath)
        {
            string full = Path.GetFullPath(exePath);
            string dir = Path.GetDirectoryName(full);
            string name = Path.GetFileNameWithoutExtension(full);
            return Path.Combine(dir, name + ".settings.ini");
        }

        static void Decide()
        {
            lock (gate)
            {
                if (decided) return;
                decided = true;
                bool installed = InstalledOverride.HasValue
                    ? InstalledOverride.Value
                    : IsInstalledCopy(ExePath);
                portable = !installed;
                iniActive = false;
                fellBack = false;
                iniPath = null;
                if (!portable) return;
                try { iniPath = IniPathFor(ExePath); }
                catch { fellBack = true; return; }
                if (FolderWritable(Path.GetDirectoryName(iniPath))) iniActive = true;
                else fellBack = true;
            }
        }

        // Forget the decision (tests change the seams between cases).
        internal static void ResetDecision()
        {
            lock (gate) { decided = false; }
        }

        public static bool IsPortable { get { Decide(); return portable; } }
        // Portable and the ini next to the exe is in use.
        public static bool IniActive { get { Decide(); return iniActive; } }
        // Portable but the exe folder is not writable: settings go to the
        // isolated fallback folder inside AppData, never the installed copy's files.
        public static bool FellBackToAppData { get { Decide(); return fellBack; } }
        public static string IniPath { get { Decide(); return iniPath; } }

        public static bool FolderWritable(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
            string probe = Path.Combine(dir, ".ipbind-write-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
                return true;
            }
            catch { return false; }
            finally { try { if (File.Exists(probe)) File.Delete(probe); } catch { } }
        }

        static string NormDir(string dir)
        {
            return Path.GetFullPath(dir).TrimEnd('\\', '/');
        }

        // The ini key for a path, or null when the path is not a settings file
        // directly inside %APPDATA%\<AppName>.
        static string KeyFor(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            Decide();
            if (!iniActive) return null;
            try
            {
                string full = Path.GetFullPath(path);
                string dir = Path.GetDirectoryName(full);
                if (dir == null) return null;
                if (!string.Equals(NormDir(dir), NormDir(AppDataDir), StringComparison.OrdinalIgnoreCase))
                    return null;
                return Path.GetFileName(full).ToLowerInvariant();
            }
            catch { return null; }
        }

        // ---- ini reading and writing ----

        static Dictionary<string, string> ReadIni(string path)
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(path)) return map;
            string text = File.ReadAllText(path, Encoding.UTF8);
            string current = null;
            StringBuilder body = null;
            bool first = true;
            string[] rawLines = text.Replace("\r\n", "\n").Split('\n');
            // A file that ends with a newline splits into a trailing empty piece
            // that is not a line; without this the last section gained a blank line.
            int rawCount = rawLines.Length;
            if (rawCount > 0 && rawLines[rawCount - 1].Length == 0) rawCount--;
            for (int ri = 0; ri < rawCount; ri++)
            {
                string line = rawLines[ri];
                if (first)
                {
                    first = false;
                    if (line.Length > 0 && line[0] == '\uFEFF') line = line.Substring(1);
                }
                if (line.Length >= 2 && line[0] == '[' && line[line.Length - 1] == ']')
                {
                    if (current != null) map[current] = body.ToString();
                    current = line.Substring(1, line.Length - 2).Trim().ToLowerInvariant();
                    body = new StringBuilder();
                    continue;
                }
                if (current == null) continue; // header or stray line
                if (line.StartsWith(" ", StringComparison.Ordinal)) line = line.Substring(1);
                else if (line.Length == 0) { /* tolerate a bare empty line */ }
                body.Append(line).Append("\r\n");
            }
            if (current != null) map[current] = body.ToString();
            return map;
        }

        static string Serialize(Dictionary<string, string> map)
        {
            List<string> keys = new List<string>(map.Keys);
            keys.Sort(StringComparer.OrdinalIgnoreCase);
            StringBuilder sb = new StringBuilder();
            sb.Append(Header).Append("\r\n");
            foreach (string k in keys)
            {
                sb.Append('[').Append(k).Append("]\r\n");
                string body = map[k] ?? "";
                string norm = body.Replace("\r\n", "\n").Replace('\r', '\n');
                if (norm.Length == 0) continue;
                string[] lines = norm.Split('\n');
                int count = lines.Length;
                if (count > 0 && lines[count - 1].Length == 0) count--; // trailing newline
                for (int i = 0; i < count; i++)
                    sb.Append(' ').Append(lines[i]).Append("\r\n");
            }
            return sb.ToString();
        }

        // Atomic: write a temp file beside the ini, then replace/move it into place.
        static void WriteIni(string path, Dictionary<string, string> map)
        {
            string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(tmp, Serialize(map), new UTF8Encoding(false));
                if (File.Exists(path))
                {
                    try { File.Replace(tmp, path, null); }
                    catch (IOException)
                    {
                        File.Copy(tmp, path, true);
                        File.Delete(tmp);
                    }
                }
                else File.Move(tmp, path);
            }
            finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
        }

        static void Put(string key, string contents)
        {
            lock (gate)
            {
                Dictionary<string, string> map = ReadIni(iniPath);
                map[key] = contents ?? "";
                WriteIni(iniPath, map);
            }
        }

        static void Remove(string key)
        {
            lock (gate)
            {
                if (!File.Exists(iniPath)) return;
                Dictionary<string, string> map = ReadIni(iniPath);
                if (!map.ContainsKey(key)) return;
                map.Remove(key);
                WriteIni(iniPath, map);
            }
        }

        static string Lines(string[] lines)
        {
            if (lines == null || lines.Length == 0) return "";
            return string.Join("\r\n", lines) + "\r\n";
        }

        static string[] SplitLines(string text)
        {
            List<string> result = new List<string>();
            if (string.IsNullOrEmpty(text)) return result.ToArray();
            string norm = text.Replace("\r\n", "\n").Replace('\r', '\n');
            string[] parts = norm.Split('\n');
            int count = parts.Length;
            if (count > 0 && parts[count - 1].Length == 0) count--;
            for (int i = 0; i < count; i++) result.Add(parts[i]);
            return result.ToArray();
        }

        // ---- portable fallback isolation (2.3.167b) ----

        // Folder name under %APPDATA%\<AppName> that holds the portable copy's
        // settings when it cannot write next to its exe.
        public const string FallbackFolderName = "portable-fallback";

        public static string FallbackDir
        {
            get { return Path.Combine(AppDataDir, FallbackFolderName); }
        }

        // Where this copy keeps its settings, for the Settings window to show:
        // the ini next to the exe, the isolated fallback folder, or AppData.
        public static string StorageLocation
        {
            get
            {
                Decide();
                if (iniActive) return iniPath;
                if (fellBack) return FallbackDir;
                return AppDataDir;
            }
        }

        // In fallback mode a settings path directly inside %APPDATA%\<AppName>
        // is redirected to the same file name in the isolated fallback folder.
        // Every other path, and every path of the installed copy or the ini
        // mode, is returned unchanged.
        static string MapPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            Decide();
            if (!fellBack) return path;
            try
            {
                string full = Path.GetFullPath(path);
                string dir = Path.GetDirectoryName(full);
                if (dir == null) return path;
                if (!string.Equals(NormDir(dir), NormDir(AppDataDir), StringComparison.OrdinalIgnoreCase))
                    return path;
                return Path.Combine(FallbackDir, Path.GetFileName(full));
            }
            catch { return path; }
        }

        // ---- the File-shaped helpers the app calls ----

        public static bool Exists(string path)
        {
            string key = KeyFor(path);
            if (key == null) return File.Exists(MapPath(path));
            lock (gate) { return ReadIni(iniPath).ContainsKey(key); }
        }

        public static string ReadAllText(string path)
        {
            string key = KeyFor(path);
            if (key == null) return File.ReadAllText(MapPath(path));
            lock (gate)
            {
                Dictionary<string, string> map = ReadIni(iniPath);
                string v;
                if (!map.TryGetValue(key, out v)) throw new FileNotFoundException("Setting not found", path);
                return v;
            }
        }

        public static string[] ReadAllLines(string path)
        {
            return SplitLines(ReadAllText(path));
        }

        public static void WriteAllText(string path, string contents)
        {
            string key = KeyFor(path);
            if (key == null) { WriteFile(MapPath(path), contents, null); return; }
            Put(key, contents);
        }

        public static void WriteAllLines(string path, string[] lines)
        {
            string key = KeyFor(path);
            if (key == null) { WriteFile(MapPath(path), null, lines); return; }
            Put(key, Lines(lines));
        }

        public static void Delete(string path)
        {
            string key = KeyFor(path);
            if (key == null) { File.Delete(MapPath(path)); return; }
            Remove(key);
        }

        // Writes a real settings file. In fallback mode the isolated folder is
        // created on demand; other modes write exactly as before.
        static void WriteFile(string real, string text, string[] lines)
        {
            Decide();
            if (fellBack)
            {
                string dir = Path.GetDirectoryName(real);
                if (dir != null && string.Equals(NormDir(dir), NormDir(FallbackDir), StringComparison.OrdinalIgnoreCase))
                    Directory.CreateDirectory(dir);
            }
            if (lines != null) File.WriteAllLines(real, lines);
            else File.WriteAllText(real, text);
        }

        static void Rename(string src, string dst, bool replace)
        {
            string ks = KeyFor(src);
            string kd = KeyFor(dst);
            if (ks == null && kd == null)
            {
                string rs = MapPath(src);
                string rd = MapPath(dst);
                Decide();
                if (fellBack) Directory.CreateDirectory(FallbackDir);
                if (replace) File.Replace(rs, rd, null);
                else File.Move(rs, rd);
                return;
            }
            if (ks == null || kd == null)
                throw new IOException("Cannot move a setting between the ini and a file.");
            lock (gate)
            {
                Dictionary<string, string> map = ReadIni(iniPath);
                string v;
                if (!map.TryGetValue(ks, out v)) throw new FileNotFoundException("Setting not found", src);
                map.Remove(ks);
                map[kd] = v;
                WriteIni(iniPath, map);
            }
        }

        public static void Move(string src, string dst) { Rename(src, dst, false); }
        public static void Replace(string src, string dst, string backup) { Rename(src, dst, true); }

        // The folder a settings file lives in. With the ini in use nothing is
        // created under %APPDATA%.
        public static void EnsureDirectory(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return;
            Decide();
            if (iniActive)
            {
                try
                {
                    if (string.Equals(NormDir(dir), NormDir(AppDataDir), StringComparison.OrdinalIgnoreCase))
                        return;
                }
                catch { }
            }
            if (fellBack)
            {
                try
                {
                    if (string.Equals(NormDir(dir), NormDir(AppDataDir), StringComparison.OrdinalIgnoreCase))
                    {
                        Directory.CreateDirectory(FallbackDir);
                        return;
                    }
                }
                catch { }
            }
            Directory.CreateDirectory(dir);
        }

        // ---- Settings window helpers (portable copy) ----

        public static bool IniExists()
        {
            Decide();
            return iniPath != null && File.Exists(iniPath);
        }

        // Names of the installed copy's settings files in %APPDATA%\<AppName>.
        public static string[] InstalledSettingsFiles()
        {
            string dir = AppDataDir;
            if (!Directory.Exists(dir)) return new string[0];
            List<string> found = new List<string>();
            foreach (string f in Directory.GetFiles(dir, "*.txt"))
                found.Add(Path.GetFileName(f));
            found.Sort(StringComparer.OrdinalIgnoreCase);
            return found.ToArray();
        }

        public static bool CanImport()
        {
            Decide();
            return iniActive && !File.Exists(iniPath) && InstalledSettingsFiles().Length > 0;
        }

        // Copies the installed copy's settings files into the ini. Returns the count.
        public static int ImportInstalled()
        {
            Decide();
            if (!iniActive) return 0;
            int n = 0;
            lock (gate)
            {
                Dictionary<string, string> map = ReadIni(iniPath);
                foreach (string name in InstalledSettingsFiles())
                {
                    string src = Path.Combine(AppDataDir, name);
                    map[name.ToLowerInvariant()] = File.ReadAllText(src);
                    n++;
                }
                WriteIni(iniPath, map);
            }
            return n;
        }

        // Result the Settings window shows after Reset.
        public sealed class ResetResult
        {
            public readonly bool Success;
            public readonly string Message;
            internal ResetResult(bool success, string message)
            {
                Success = success;
                Message = message;
            }
        }

        // Reset settings: removes only the portable ini. In fallback mode it
        // clears only the isolated fallback folder, never the installed copy's
        // files in %APPDATA%\<AppName>.
        public static ResetResult ResetPortableSettings()
        {
            Decide();
            lock (gate)
            {
                if (iniActive)
                {
                    if (File.Exists(iniPath)) File.Delete(iniPath);
                    return new ResetResult(true, "Portable settings were reset.");
                }
                if (fellBack)
                {
                    string dir = FallbackDir;
                    try
                    {
                        if (Directory.Exists(dir)) Directory.Delete(dir, true);
                    }
                    catch (Exception ex)
                    {
                        return new ResetResult(false,
                            "Settings were not reset. The portable fallback folder " + dir +
                            " could not be cleared: " + ex.Message);
                    }
                    return new ResetResult(true,
                        "Portable settings were reset. Only the portable fallback folder " + dir +
                        " was cleared. The installed app's settings were not changed.");
                }
                return new ResetResult(false,
                    "Settings were not reset. This reset is only for the portable copy of IPbind.");
            }
        }

        // One-time notice when the portable copy had to fall back. The flag
        // lives in the isolated fallback folder, because the exe folder is not
        // writable and the AppData folder itself belongs to the installed copy.
        public const string FallbackNoticeFile = "portable-fallback-notice.txt";

        public static bool TakeFallbackNotice()
        {
            Decide();
            if (!fellBack) return false;
            try
            {
                string flag = Path.Combine(FallbackDir, FallbackNoticeFile);
                if (File.Exists(flag)) return false;
                Directory.CreateDirectory(FallbackDir);
                File.WriteAllText(flag, "Shown in v" + BuildInfo.DisplayVersion + "\r\n");
                return true;
            }
            catch { return true; }
        }
    }
}
