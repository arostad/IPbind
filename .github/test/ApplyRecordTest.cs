// 2.3.161 (Andy, Dec 3 2026, real Test-LAN run on 2.3.160b): Apply and Return to
// DHCP driven end to end against an in-process fake adapter (fake netsh, DHCP
// lease and ARP probe), so no real adapter is needed.
//  B1: a second Keep DHCP Apply deleted the record it had just saved, so Return
//      to DHCP fell back to the textbox and left IPbind's addresses behind.
//  B2: Return to DHCP left "Register with which suffix" at None after a
//      gateway + DNS Apply (Apply sets register=none).
//  B3: a record naming addresses that are already gone made netsh print
//      "Element not found." once per address.
//  B4: the "inside the DHCP network" and "already in use" Apply paths.
// 2.3.162 (gilfoyle N11, 161b e8f8f41):
//  N11: the saved DNS registration (dns-register-<guid>.txt) outlived the Apply
//       that no longer set DNS, so a later Return to DHCP put the old value back
//       over what the user had set (for example "Both").
// 2.3.162, from gilfoyle's extra review of 161b (X1-X5, T1, T2):
//  X1: a static-path Return that failed still deleted the record and the saved DNS value.
//  X2: an Apply whose batch failed left the old addresses unrecorded.
//  X3: Return deleted an address the user had set by hand before Apply.
//  X4: Return with no record never restored DNS.   X5: a cut-off record was trusted.
//  T1: the keep-the-first-original DNS registration guard.   T2: Return's result is asserted.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Drawing;

namespace IPbindTest
{
    sealed class FakeAddr : UnicastIPAddressInformation
    {
        readonly IPAddress ip; readonly int pfx; readonly PrefixOrigin origin;
        public FakeAddr(string ip, int pfx, PrefixOrigin origin) { this.ip = IPAddress.Parse(ip); this.pfx = pfx; this.origin = origin; }
        public override IPAddress Address { get { return ip; } }
        public override int PrefixLength { get { return pfx; } }
        public override PrefixOrigin PrefixOrigin { get { return origin; } }
        public override SuffixOrigin SuffixOrigin { get { return origin == PrefixOrigin.Dhcp ? SuffixOrigin.OriginDhcp : SuffixOrigin.Manual; } }
        public override bool IsDnsEligible { get { return true; } }
        public override bool IsTransient { get { return false; } }
        public override long AddressPreferredLifetime { get { return 0; } }
        public override long AddressValidLifetime { get { return 0; } }
        public override long DhcpLeaseLifetime { get { return 0; } }
        public override DuplicateAddressDetectionState DuplicateAddressDetectionState { get { return DuplicateAddressDetectionState.Preferred; } }
        public override IPAddress IPv4Mask { get { return IPAddress.Any; } }
    }

    // A tiny model of one Windows adapter that understands the netsh commands
    // IPbind sends. Deleting something that is not there answers like Windows:
    // "Element not found."
    sealed class FakeAdapter : IPbind.MainForm.IAdapterHost
    {
        public const string Alias = "Fake-LAN";
        public const string Guid = "{11111111-2222-3333-4444-555555555555}";
        public bool Dhcp = true;
        public bool Coexist = false;
        public string Lease;            // "ip/prefix" DHCP lease, or null
        public readonly List<string> Manual = new List<string>();   // "ip/prefix"
        public readonly List<string> Gateways = new List<string>();
        public readonly List<string> Dns = new List<string>();
        public string Register = "primary";
        public bool FailBatch;          // the batch never runs (netsh blocked, temp script not writable)
        public int FailAfter = -1;      // 2.3.163: >= 0 runs only the first N commands, then stops (netsh killed mid-batch)
        public string StopBefore;       // 2.3.163: stop the batch before the first command starting with this text
        public readonly HashSet<string> InUse = new HashSet<string>();
        public readonly List<string> Probed = new List<string>();
        public readonly List<string> Ran = new List<string>();
        public readonly List<string> Outputs = new List<string>();

        public string SelectedAlias() { return Alias; }
        public bool Exists(string alias) { return alias == Alias; }
        public string Status(string alias) { return "Up"; }
        public string DnsRegister(string guid) { return guid == Guid ? Register : null; }

        public IPbind.MainForm.AdapterInfo Info(string alias)
        {
            if (alias != Alias) return null;
            IPbind.MainForm.AdapterInfo a = new IPbind.MainForm.AdapterInfo();
            a.Guid = Guid; a.Index = 14; a.Dhcp = Dhcp;
            if (Dhcp && Lease != null) { string[] p = Lease.Split('/'); a.V4.Add(new FakeAddr(p[0], int.Parse(p[1]), PrefixOrigin.Dhcp)); }
            foreach (string m in Manual) { string[] p = m.Split('/'); a.V4.Add(new FakeAddr(p[0], int.Parse(p[1]), PrefixOrigin.Manual)); }
            a.Gateways.AddRange(Gateways);
            return a;
        }

        public string Netsh(string args)
        {
            if (args.StartsWith("interface ipv4 show interface"))
                return "Interface Fake-LAN Parameters\r\n----\r\nDHCP/Static IP coexistence         : " + (Coexist ? "enabled" : "disabled");
            return "";
        }

        public List<IPbind.MainForm.ArpHit> Probe(List<string> ips, Dictionary<string, uint> src)
        {
            List<IPbind.MainForm.ArpHit> hits = new List<IPbind.MainForm.ArpHit>();
            foreach (string ip in ips)
            {
                Probed.Add(ip);
                if (InUse.Contains(ip)) { IPbind.MainForm.ArpHit h = new IPbind.MainForm.ArpHit(); h.Ip = ip; h.Mac = "aa-bb-cc-dd-ee-ff"; hits.Add(h); }
            }
            return hits;
        }

        static string Arg(string cmd, string key)
        {
            Match m = Regex.Match(cmd, "(?:^| )" + key + "=(\"[^\"]*\"|\\S+)");
            return m.Success ? m.Groups[1].Value.Trim('"') : null;
        }

        static int Prefix(string mask)
        {
            int n = 0;
            foreach (string o in mask.Split('.')) { int v = int.Parse(o); while (v > 0) { n += v & 1; v >>= 1; } }
            return n;
        }

        int Find(string ip) { return Manual.FindIndex(delegate (string m) { return m.Split('/')[0] == ip; }); }

        public string NetshBatch(List<string> cmds)
        {
            if (FailBatch) { Outputs.Add("boom"); return "boom"; }
            List<string> outp = new List<string>();
            int n = 0;
            foreach (string c in cmds)
            {
                if (FailAfter >= 0 && n >= FailAfter) break;
                if (StopBefore != null && c.StartsWith(StopBefore)) break;
                n++;
                Ran.Add(c);
                if (Arg(c, "name") != null && Arg(c, "name") != Alias) { outp.Add("The filename, directory name, or volume label syntax is incorrect."); continue; }
                if (c.StartsWith("interface ipv4 set interface"))
                {
                    if (c.Contains("dhcpstaticipcoexistence=enabled")) Coexist = true;
                    if (c.Contains("dhcpstaticipcoexistence=disabled")) Coexist = false;
                }
                else if (c.StartsWith("interface ipv4 delete address"))
                {
                    int i = Find(Arg(c, "address"));
                    if (i < 0) outp.Add("Element not found."); else Manual.RemoveAt(i);
                }
                else if (c.StartsWith("interface ipv4 add address"))
                {
                    string ip = Arg(c, "address"), mask = Arg(c, "mask");
                    if (ip == null) { string[] w = c.Split(' '); ip = w[w.Length - 2]; mask = w[w.Length - 1]; }
                    // 2.3.163: like Windows, an add that fails with "already exists" adds no gateway either.
                    if (Find(ip) >= 0) { outp.Add("The object already exists."); continue; }
                    Manual.Add(ip + "/" + Prefix(mask));
                    string gw = Arg(c, "gateway"); if (gw != null && !Gateways.Contains(gw)) Gateways.Add(gw);
                    if (!Coexist) Dhcp = false;
                }
                else if (c.StartsWith("interface ipv4 set address"))
                {
                    if (Arg(c, "source") == "dhcp")
                    {
                        if (Dhcp && !Coexist && Manual.Count == 0) outp.Add("DHCP is already enabled on this interface.");
                        Dhcp = true;
                        if (!Coexist) { Manual.Clear(); Gateways.Clear(); }
                    }
                    else
                    {
                        string ip = Arg(c, "address"), mask = Arg(c, "mask");
                        if (ip == null) { string[] w = c.Split(' '); ip = w[w.Length - 2]; mask = w[w.Length - 1]; }
                        Dhcp = false; Manual.Clear(); Gateways.Clear();
                        Manual.Add(ip + "/" + Prefix(mask));
                        string gw = Arg(c, "gateway"); if (gw != null) Gateways.Add(gw);
                    }
                }
                else if (c.StartsWith("interface ipv4 set dnsservers"))
                {
                    Dns.Clear();
                    if (Arg(c, "source") == "static") Dns.Add(Arg(c, "address"));
                    string r = Arg(c, "register"); if (r != null) Register = r;   // omitted = left as is (seen on Windows)
                }
                else if (c.StartsWith("interface ipv4 add dnsservers")) Dns.Add(Arg(c, "address"));
                else if (c.StartsWith("interface ipv4 add route"))
                {
                    string nh = Arg(c, "nexthop");
                    if (Arg(c, "interface") != Alias) outp.Add("Element not found.");
                    else if (Gateways.Contains(nh)) outp.Add("The object already exists.");
                    else Gateways.Add(nh);
                }
                else if (c.StartsWith("interface ipv4 delete route"))
                {
                    string nh = Arg(c, "nexthop");
                    if (!Gateways.Remove(nh)) outp.Add("Element not found.");
                }
                else outp.Add("unknown command: " + c);
            }
            string all = string.Join("\r\n", outp.ToArray());
            Outputs.Add(all);
            return all;
        }
    }

    static class ApplyRecordTest
    {
        const BindingFlags F = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        static readonly Type T = typeof(IPbind.MainForm);
        static int fails;
        static string dir;

        static void Expect(bool cond, string name)
        {
            Console.WriteLine((cond ? "PASS " : "FAIL ") + name);
            if (!cond) fails++;
        }

        static object Field(object o, string n) { return T.GetField(n, F).GetValue(o); }

        sealed class Rig
        {
            public object Form;
            public FakeAdapter Nic = new FakeAdapter();
            public TextBox Box, Gw, Dns1, Dns2;
            public CheckBox Keep, Gateway;
            public ComboBox GwOn;
            public Control Console;
        }

        static Rig NewRig(string name)
        {
            Rig r = new Rig();
            string d = Path.Combine(dir, name);
            Directory.CreateDirectory(d);
            object main = FormatterServices.GetUninitializedObject(T);
            T.GetField("AppDir", F).SetValue(main, d);
            T.GetField("StoreFile", F).SetValue(main, Path.Combine(d, "ip-list.txt"));
            r.Box = new TextBox(); r.Box.Multiline = true;
            T.GetField("txtIPs", F).SetValue(main, r.Box);
            r.Keep = new CheckBox(); r.Keep.Checked = true; T.GetField("chkKeepDhcp", F).SetValue(main, r.Keep);
            r.Gateway = new CheckBox(); T.GetField("chkGateway", F).SetValue(main, r.Gateway);
            r.GwOn = new ComboBox(); r.GwOn.DropDownStyle = ComboBoxStyle.DropDownList; T.GetField("cboGwIp", F).SetValue(main, r.GwOn);
            r.Gw = new TextBox(); T.GetField("txtGateway", F).SetValue(main, r.Gw);
            r.Dns1 = new TextBox(); T.GetField("txtDns1", F).SetValue(main, r.Dns1);
            r.Dns2 = new TextBox(); T.GetField("txtDns2", F).SetValue(main, r.Dns2);
            FieldInfo cf = T.GetField("console", F);
            Control con = (Control)Activator.CreateInstance(cf.FieldType);
            TextBoxBase tb = con as TextBoxBase; if (tb != null) tb.Multiline = true;
            Form host = new Form(); host.Controls.Add(con); IntPtr h = host.Handle; h = con.Handle;
            cf.SetValue(main, con);
            r.Console = con;
            T.GetField("TestHost", F).SetValue(main, r.Nic);
            r.Form = main;
            return r;
        }

        static void SetList(Rig r, params string[] lines) { r.Box.Lines = lines; }

        static void SetGateway(Rig r, string on, string gw, string dns1)
        {
            r.Gateway.Checked = true;
            r.GwOn.Items.Clear(); r.GwOn.Items.Add(on); r.GwOn.SelectedIndex = 0;
            r.Gw.Text = gw; r.Dns1.Text = dns1 ?? ""; r.Dns2.Text = "";
        }

        static string ConsoleText(Rig r) { return r.Console.Text; }
        // True when some console line has the given level tag (INFO/WARN/ERR) and contains text.
        // AppendLogLine writes "[HH:mm:ss] " + level + "  " + msg, so the tag is the first word after "] ".
        static bool LineAt(Rig r, string level, string text)
        {
            foreach (string ln in ConsoleText(r).Split('\n'))
            {
                int i = ln.IndexOf("] ");
                if (i < 0) continue;
                string rest = ln.Substring(i + 2);
                if (rest.StartsWith(level + " ") && rest.Contains(text)) return true;
            }
            return false;
        }

        static bool Apply(Rig r) { return (bool)T.GetMethod("InvokeBind", F).Invoke(r.Form, null); }
        static bool Return(Rig r) { return (bool)T.GetMethod("InvokeDhcp", F).Invoke(r.Form, null); }

        static string RecordFile(Rig r)
        {
            return (string)T.GetMethod("RecordPath", F).Invoke(r.Form, new object[] { FakeAdapter.Guid });
        }

        static string Recorded(Rig r)
        {
            string p = RecordFile(r);
            if (!File.Exists(p)) return "(no record)";
            List<string> a = new List<string>();
            foreach (string l in File.ReadAllLines(p)) if (l.StartsWith("address=")) a.Add(l.Substring(8));
            a.Sort(StringComparer.Ordinal);
            return string.Join(",", a.ToArray());
        }

        static string RecordedGateway(Rig r)
        {
            string p = RecordFile(r);
            if (!File.Exists(p)) return "(no record)";
            foreach (string l in File.ReadAllLines(p)) if (l.StartsWith("gateway=")) return l.Substring(8);
            return "";
        }

        static bool RanAny(Rig r, string a, string b)
        {
            foreach (string c in r.Nic.Ran) if (c.Contains(a) && (b == null || c.Contains(b))) return true;
            return false;
        }

        static string Set(IEnumerable<string> s) { List<string> l = new List<string>(s); l.Sort(StringComparer.Ordinal); return string.Join(",", l.ToArray()); }
        static string Set(params string[] s) { return Set((IEnumerable<string>)s); }

        static bool NoElementNotFound(Rig r)
        {
            foreach (string o in r.Nic.Outputs) if (o.Contains("Element not found")) return false;
            return !ConsoleText(r).Contains("Element not found");
        }

        // After a Keep DHCP Apply, the record must equal what IPbind added and the adapter still holds.
        static void ExpectRecordMatches(Rig r, string[] list, string what)
        {
            Expect(Set(r.Nic.Manual) == Set(list), what + ": adapter holds exactly the list (" + Set(r.Nic.Manual) + ")");
            Expect(Recorded(r) == Set(list), what + ": record == what IPbind added (" + Recorded(r) + ")");
        }

        static void ExpectBackToDhcp(Rig r, string what)
        {
            Expect(r.Nic.Manual.Count == 0, what + ": nothing IPbind added remains (" + Set(r.Nic.Manual) + ")");
            Expect(r.Nic.Dhcp && !r.Nic.Coexist, what + ": DHCP on, coexistence off (dhcp=" + r.Nic.Dhcp + " coexist=" + r.Nic.Coexist + ")");
            Expect(r.Nic.Gateways.Count == 0 && r.Nic.Dns.Count == 0, what + ": no gateway or DNS left");
            Expect(!File.Exists(RecordFile(r)), what + ": no record left behind");
        }

        [STAThread]
        static int Main()
        {
            dir = TestScratch.Create("applyrecord");
            try
            {
                string[] A = { "172.16.77.5/24", "172.16.78.5/24" };
                string[] B = { "10.99.1.2/24", "10.99.2.2/24" };
                string[] C = { "10.99.3.2/24" };

                // ---- B1: Keep DHCP on, apply A, apply B, edit to C, Return.
                // ---- 2.3.163 (security item 8): netsh and ipconfig by full System32 path.
                MethodInfo sysExe = T.GetMethod("SysExe", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                string sysNetsh = sysExe == null ? null : (string)sysExe.Invoke(null, new object[] { "netsh" });
                string sysIpc = sysExe == null ? null : (string)sysExe.Invoke(null, new object[] { "ipconfig" });
                Expect(sysNetsh != null && string.Equals(sysNetsh, Path.Combine(Environment.SystemDirectory, "netsh.exe"), StringComparison.OrdinalIgnoreCase) && Path.IsPathRooted(sysNetsh),
                    "SysExe(netsh) is the full System32 path (" + sysNetsh + ")");
                Expect(sysIpc != null && string.Equals(sysIpc, Path.Combine(Environment.SystemDirectory, "ipconfig.exe"), StringComparison.OrdinalIgnoreCase),
                    "SysExe(ipconfig) is the full System32 path (" + sysIpc + ")");

                Rig r = NewRig("b1-ab");
                SetList(r, A); Expect(Apply(r), "B1 keep on: apply A succeeds"); ExpectRecordMatches(r, A, "B1 keep on after A");
                SetList(r, B); Expect(Apply(r), "B1 keep on: apply B succeeds"); ExpectRecordMatches(r, B, "B1 keep on after B");
                SetList(r, C);
                Return(r);
                ExpectBackToDhcp(r, "B1 keep on: A, B, edit to C, Return");
                Expect(!ConsoleText(r).Contains("No record of what IPbind added"), "B1 keep on: Return used the record (no 'No record' warning)");

                // ---- B1: Keep DHCP on, apply A then A again.
                r = NewRig("b1-aa");
                SetList(r, A); Apply(r); SetList(r, A); Expect(Apply(r), "B1 keep on: apply A twice succeeds");
                ExpectRecordMatches(r, A, "B1 keep on after A, A");
                Return(r);
                ExpectBackToDhcp(r, "B1 keep on: A, A, Return");

                // ---- B1: Keep DHCP off, apply A, apply B, edit to C, Return.
                r = NewRig("b1-off");
                r.Keep.Checked = false;
                SetList(r, A); Apply(r);
                Expect(Set(r.Nic.Manual) == Set(A) && !r.Nic.Dhcp, "B1 keep off after A: static, exactly A (" + Set(r.Nic.Manual) + ")");
                SetList(r, B); Apply(r);
                Expect(Set(r.Nic.Manual) == Set(B), "B1 keep off after B: exactly B (" + Set(r.Nic.Manual) + ")");
                Expect(!File.Exists(RecordFile(r)), "B1 keep off: no Keep DHCP record");
                SetList(r, C); Return(r);
                ExpectBackToDhcp(r, "B1 keep off: A, B, edit to C, Return");

                // ---- B1: Keep DHCP on for A, then off for B, then Return.
                r = NewRig("b1-on-off");
                SetList(r, A); Apply(r);
                r.Keep.Checked = false; SetList(r, B); Apply(r);
                Expect(Set(r.Nic.Manual) == Set(B) && !File.Exists(RecordFile(r)), "B1 keep on then off: exactly B, record cleared (" + Set(r.Nic.Manual) + ")");
                Return(r);
                ExpectBackToDhcp(r, "B1 keep on then off: Return");

                // ---- B2: gateway + DNS, Keep DHCP off: Return restores DNS registration.
                r = NewRig("b2-off");
                r.Keep.Checked = false;
                SetList(r, "10.10.10.98/24", "172.16.77.5/24");
                SetGateway(r, "10.10.10.98/24", "10.10.10.1", "10.10.10.1");
                Expect(Apply(r), "B2 keep off: gateway + DNS Apply succeeds");
                Expect(r.Nic.Register == "none" && r.Nic.Dns.Count == 1 && r.Nic.Gateways.Contains("10.10.10.1"),
                    "B2 keep off: Apply set DNS with register=none and the gateway (register=" + r.Nic.Register + ")");
                Return(r);
                Expect(r.Nic.Register == "primary", "B2 keep off: Return restores DNS registration to what it was (primary), got " + r.Nic.Register);
                ExpectBackToDhcp(r, "B2 keep off: Return");

                // ---- B2: same with Keep DHCP on, and a non-default original ("both").
                r = NewRig("b2-on");
                r.Nic.Register = "both";
                SetList(r, "10.10.10.98/24", "172.16.77.5/24");
                SetGateway(r, "10.10.10.98/24", "10.10.10.1", "10.10.10.1");
                Apply(r);
                Expect(r.Nic.Register == "none", "B2 keep on: Apply set register=none");
                Return(r);
                Expect(r.Nic.Register == "both", "B2 keep on: Return restores DNS registration (both), got " + r.Nic.Register);
                ExpectBackToDhcp(r, "B2 keep on: Return");

                // ---- B2: an Apply without DNS never touches DNS registration.
                r = NewRig("b2-nodns");
                r.Keep.Checked = false;
                SetList(r, "10.10.10.98/24");
                SetGateway(r, "10.10.10.98/24", "10.10.10.1", null);
                Apply(r); Return(r);
                Expect(r.Nic.Register == "primary", "B2 no DNS: registration unchanged (" + r.Nic.Register + ")");

                // ---- N11 (2.3.162): a saved DNS registration must not outlive the DNS it belonged to.
                // 1) Keep on, gateway + DNS Apply (file written). 2) Keep on, Apply again without DNS.
                // 3) Windows set to Both. 4) Keep off, Apply. 5) Return: Both must stay.
                r = NewRig("n11-a");
                SetList(r, "10.10.10.98/24", "172.16.77.5/24");
                SetGateway(r, "10.10.10.98/24", "10.10.10.1", "10.10.10.1");
                Expect(Apply(r) && r.Nic.Register == "none", "N11 step 1: gateway + DNS Apply set register=none (" + r.Nic.Register + ")");
                SetGateway(r, "10.10.10.98/24", "10.10.10.1", null);
                Expect(Apply(r), "N11 step 2: Apply again without DNS succeeds");
                Expect(r.Nic.Register == "primary", "N11 step 2: the earlier Apply's DNS change was undone (primary), got " + r.Nic.Register);
                r.Nic.Register = "both";
                r.Keep.Checked = false;
                SetList(r, A); r.Gateway.Checked = false;
                Expect(Apply(r), "N11 step 4: Keep off Apply succeeds");
                Expect(Return(r), "N11 step 5: Return succeeds");
                Expect(r.Nic.Register == "both", "N11 step 5: Return keeps the user's Both (no stale saved value put back), got " + r.Nic.Register);
                ExpectBackToDhcp(r, "N11 steps 1-5: Return");
                Expect(!File.Exists(Path.Combine(Path.GetDirectoryName(RecordFile(r)), "dns-register-11111111-2222-3333-4444-555555555555.txt")),
                    "N11 steps 1-5: no saved DNS registration left behind");

                // N11: the saved value is also dropped when a Keep DHCP Return finishes, even
                // if that Apply set no DNS. Keep off + DNS Apply, DHCP restored outside IPbind
                // and Windows set to Both, then Keep on Apply and Return, then Keep off Apply and Return.
                r = NewRig("n11-b");
                r.Keep.Checked = false;
                SetList(r, "10.10.10.98/24", "172.16.77.5/24");
                SetGateway(r, "10.10.10.98/24", "10.10.10.1", "10.10.10.1");
                Apply(r);
                Expect(r.Nic.Register == "none", "N11 b step 1: Apply set register=none");
                r.Nic.Dhcp = true; r.Nic.Manual.Clear(); r.Nic.Gateways.Clear(); r.Nic.Dns.Clear();
                r.Nic.Register = "both";
                r.Gateway.Checked = false; r.Keep.Checked = true;
                SetList(r, A); Apply(r); Expect(Return(r), "N11 b: Keep DHCP Return succeeds");
                Expect(r.Nic.Register == "both", "N11 b: the Keep DHCP Return left Both alone, got " + r.Nic.Register);
                r.Keep.Checked = false;
                SetList(r, B); Apply(r); Expect(Return(r), "N11 b: the later Keep off Return succeeds");
                Expect(r.Nic.Register == "both", "N11 b: a later Keep off Return still keeps Both (saved value was dropped), got " + r.Nic.Register);
                ExpectBackToDhcp(r, "N11 b: Return");

                // ---- T1: the first saved DNS registration is kept across two Applies with DNS.
                r = NewRig("t1");
                r.Nic.Register = "both";
                SetList(r, "10.10.10.98/24", "172.16.77.5/24");
                SetGateway(r, "10.10.10.98/24", "10.10.10.1", "10.10.10.1");
                Apply(r);
                Expect(r.Nic.Register == "none", "T1: first Apply with DNS set register=none");
                Apply(r);
                Expect(Return(r), "T1: Return succeeds");
                Expect(r.Nic.Register == "both", "T1: Return restores the original (both), not the none the second Apply saw, got " + r.Nic.Register);

                // ---- X1: a static-path Return whose batch fails keeps the saved DNS value and the record.
                r = NewRig("x1-static");
                r.Keep.Checked = false; r.Nic.Register = "both";
                SetList(r, "10.10.10.98/24", "172.16.77.5/24");
                SetGateway(r, "10.10.10.98/24", "10.10.10.1", "10.10.10.1");
                Expect(Apply(r) && !r.Nic.Dhcp && r.Nic.Register == "none", "X1 static Apply with gateway + DNS (register=" + r.Nic.Register + ")");
                string dnsFile = (string)T.GetMethod("DnsRegisterPath", F).Invoke(r.Form, new object[] { FakeAdapter.Guid });
                Expect(File.Exists(dnsFile), "X1 the original DNS registration is saved after Apply");
                r.Nic.FailBatch = true;
                Expect(!Return(r), "X1 Return whose batch fails reports failure");
                Expect(File.Exists(dnsFile), "X1 a failed Return keeps the saved DNS registration");
                Expect(!ConsoleText(r).Contains("Back to DHCP - verifying:"), "X1 a failed Return does not print 'Back to DHCP - verifying:'");
                Expect(!r.Nic.Dhcp && r.Nic.Register == "none", "X1 a failed Return changed nothing");
                r.Nic.FailBatch = false;
                Expect(Return(r), "X1 the next Return succeeds");
                Expect(r.Nic.Register == "both" && r.Nic.Dns.Count == 0, "X1 the next Return restores registration (both), got " + r.Nic.Register);
                Expect(!File.Exists(dnsFile), "X1 the saved DNS registration is removed after the successful Return");
                r = NewRig("x1-record");
                SetList(r, A); Apply(r); r.Nic.Dhcp = false;
                r.Nic.FailBatch = true;
                Expect(!Return(r), "X1 record: a failed static-path Return reports failure");
                Expect(File.Exists(RecordFile(r)), "X1 record: a failed Return keeps the Keep DHCP record");
                r.Nic.FailBatch = false;
                Expect(Return(r), "X1 record: the next Return succeeds");
                ExpectBackToDhcp(r, "X1 record: next Return");

                // ---- X2: an Apply whose batch fails must not lose track of the old addresses.
                r = NewRig("x2");
                SetList(r, A); Expect(Apply(r), "X2 apply A");
                r.Nic.FailBatch = true;
                SetList(r, B); Expect(!Apply(r), "X2 apply B with a failing batch reports failure");
                r.Nic.FailBatch = false;
                Expect(Set(r.Nic.Manual) == Set(A), "X2 the failed Apply left A on the adapter (" + Set(r.Nic.Manual) + ")");
                Expect(Return(r), "X2 Return succeeds");
                ExpectBackToDhcp(r, "X2 A, failed B, Return");

                // ---- X3: an address the user set by hand before Apply is not IPbind's to delete.
                r = NewRig("x3");
                r.Nic.Coexist = true; r.Nic.Manual.Add("10.99.9.9/24");
                SetList(r, "10.99.9.9/24", "10.10.10.98/24");
                Expect(Apply(r), "X3 Apply with a pre-set address in the list");
                Expect(Recorded(r) == Set("10.10.10.98/24"), "X3 the record holds only what IPbind added (" + Recorded(r) + ")");
                Expect(ConsoleText(r).Contains("10.99.9.9/24 was already on the adapter"), "X3 an INFO line says the pre-set address is left as is");
                Expect(Return(r), "X3 Return succeeds");
                Expect(Set(r.Nic.Manual) == Set("10.99.9.9/24"), "X3 the pre-set address is still there after Return (" + Set(r.Nic.Manual) + ")");

                // ---- X4: Return with no record still restores DNS when IPbind saved the original.
                r = NewRig("x4");
                r.Nic.Register = "both";
                SetList(r, "10.10.10.98/24", "172.16.77.5/24");
                SetGateway(r, "10.10.10.98/24", "10.10.10.1", "10.10.10.1");
                Apply(r);
                File.Delete(RecordFile(r));
                Expect(Return(r), "X4 Return without a record succeeds");
                Expect(r.Nic.Dns.Count == 0 && r.Nic.Register == "both", "X4 DNS back to automatic and registration both (dns=" + r.Nic.Dns.Count + ", register=" + r.Nic.Register + ")");
                Expect(r.Nic.Manual.Count == 0, "X4 the listed addresses are gone (" + Set(r.Nic.Manual) + ")");

                // ---- X5: a cut-off record (no closing dns= line) is not trusted.
                r = NewRig("x5");
                File.WriteAllLines(RecordFile(r), new string[] { "mode=keepdhcp", "address=10.10.10.98/24" });
                r.Nic.Coexist = true; r.Nic.Manual.Add("10.10.10.98/24");
                SetList(r, "10.10.10.98/24");
                Expect(Return(r), "X5 Return with a cut-off record succeeds");
                Expect(ConsoleText(r).Contains("No record of what IPbind added"), "X5 a cut-off record is treated as no record (WARN)");
                Expect(r.Nic.Manual.Count == 0, "X5 the listed address is removed through the fallback (" + Set(r.Nic.Manual) + ")");

                // ==== 2.3.163 (P1-P4, gilfoyle's design). Undo info is dropped only after the adapter
                // shows the change went through; only what this batch added (or the old record owned)
                // is recorded; unknown ownership is warned about, not recorded.
                string regFile;

                // ---- P1: an Apply whose batch fails keeps the saved DNS registration.
                r = NewRig("p1-failbatch");
                r.Nic.Register = "both";
                SetList(r, "10.10.10.98/24", "172.16.77.5/24");
                SetGateway(r, "10.10.10.98/24", "10.10.10.1", "10.10.10.1");
                Expect(Apply(r) && r.Nic.Register == "none", "P1 failbatch: gateway + DNS Apply set register=none (" + r.Nic.Register + ")");
                regFile = (string)T.GetMethod("DnsRegisterPath", F).Invoke(r.Form, new object[] { FakeAdapter.Guid });
                r.Gateway.Checked = false; r.Dns1.Text = "";
                r.Nic.FailBatch = true;
                Apply(r);   // the old addresses are still on, so the Apply itself may report success
                Expect(File.Exists(regFile), "P1 failbatch: the saved DNS registration is kept (nothing proved the batch ran)");
                Expect(r.Nic.Register == "none", "P1 failbatch: registration still none (" + r.Nic.Register + ")");
                r.Nic.FailBatch = false;
                Expect(Return(r), "P1 failbatch: Return succeeds");
                Expect(r.Nic.Register == "both", "P1 failbatch: Return restores the original registration (both), got " + r.Nic.Register);
                Expect(!File.Exists(regFile), "P1 failbatch: the saved DNS registration is gone after Return");
                ExpectBackToDhcp(r, "P1 failbatch: Return");

                // ---- P1: a batch that stops before its adds (old revert and DNS reset ran) proves nothing.
                r = NewRig("p1-failafter");
                r.Nic.Register = "both";
                SetList(r, "10.10.10.98/24", "172.16.77.5/24");
                SetGateway(r, "10.10.10.98/24", "10.10.10.1", "10.10.10.1");
                Apply(r);
                r.Gateway.Checked = false; r.Dns1.Text = "";
                r.Nic.StopBefore = "interface ipv4 add address";
                Apply(r);
                r.Nic.StopBefore = null;
                regFile = (string)T.GetMethod("DnsRegisterPath", F).Invoke(r.Form, new object[] { FakeAdapter.Guid });
                Expect(File.Exists(regFile), "P1 failafter: the saved DNS registration is kept (the adds never ran)");
                Expect(Return(r), "P1 failafter: Return succeeds");
                Expect(r.Nic.Register == "both", "P1 failafter: Return leaves registration at the original (both), got " + r.Nic.Register);
                ExpectBackToDhcp(r, "P1 failafter: Return");

                // ---- P1b: a Static only Apply over a Keep DHCP record keeps the record until proven.
                r = NewRig("p1b-static-failbatch");
                SetList(r, A); Expect(Apply(r), "P1b Keep DHCP Apply A");
                r.Keep.Checked = false; SetList(r, B);
                r.Nic.FailBatch = true;
                Expect(!Apply(r), "P1b Static only Apply B with a failing batch reports failure");
                Expect(File.Exists(RecordFile(r)) && Recorded(r) == Set(A), "P1b the Keep DHCP record of A is kept (" + Recorded(r) + ")");
                r.Nic.FailBatch = false;
                Expect(Return(r), "P1b Return succeeds");
                ExpectBackToDhcp(r, "P1b A, failed Static only B, Return");

                // ---- P3: the gateway is on an address the user set by hand: add only a route, record only it.
                r = NewRig("p3-held-addr-gw");
                r.Nic.Coexist = true; r.Nic.Manual.Add("10.99.9.9/24");
                SetList(r, "10.99.9.9/24", "10.10.10.98/24");
                SetGateway(r, "10.99.9.9/24", "10.99.9.1", null);
                Apply(r);
                Expect(RanAny(r, "interface ipv4 add route prefix=0.0.0.0/0", "nexthop=10.99.9.1 metric="), "P3 held addr: a gateway route was added (add route ... metric=)");
                Expect(!RanAny(r, "add address", "address=10.99.9.9 "), "P3 held addr: the user's address was not added again");
                Expect(r.Nic.Gateways.Contains("10.99.9.1"), "P3 held addr: the gateway is on the adapter (" + string.Join(",", r.Nic.Gateways.ToArray()) + ")");
                Expect(Recorded(r) == Set("10.10.10.98/24") && RecordedGateway(r) == "10.99.9.1", "P3 held addr: record = 10.10.10.98/24 + gateway 10.99.9.1 (" + Recorded(r) + " gw=" + RecordedGateway(r) + ")");
                Expect(Return(r), "P3 held addr: Return succeeds");
                Expect(Set(r.Nic.Manual) == Set("10.99.9.9/24") && r.Nic.Gateways.Count == 0, "P3 held addr: after Return only the user's address is left, no gateway (" + Set(r.Nic.Manual) + " gw=" + string.Join(",", r.Nic.Gateways.ToArray()) + ")");

                // ---- P3: a gateway that is already on the adapter (not IPbind's) is left alone.
                r = NewRig("p3-held-gw");
                r.Nic.Coexist = true; r.Nic.Manual.Add("10.99.9.9/24"); r.Nic.Gateways.Add("10.99.9.1");
                SetList(r, "10.99.9.9/24", "10.10.10.98/24");
                SetGateway(r, "10.99.9.9/24", "10.99.9.1", null);
                Apply(r);
                Expect(!RanAny(r, "add route", null), "P3 held gw: no route added");
                Expect(RecordedGateway(r) == "", "P3 held gw: the record has no gateway (" + RecordedGateway(r) + ")");
                Expect(ConsoleText(r).Contains("gateway 10.99.9.1 was already on the adapter"), "P3 held gw: an INFO line says the gateway was already there");
                Expect(Return(r), "P3 held gw: Return succeeds");
                Expect(r.Nic.Gateways.Contains("10.99.9.1"), "P3 held gw: the user's gateway is still there after Return");

                // ---- P3: the held-address gateway case twice, then Return.
                r = NewRig("p3-twice");
                r.Nic.Coexist = true; r.Nic.Manual.Add("10.99.9.9/24");
                SetList(r, "10.99.9.9/24", "10.10.10.98/24");
                SetGateway(r, "10.99.9.9/24", "10.99.9.1", null);
                Apply(r); Apply(r);
                Expect(r.Nic.Gateways.Contains("10.99.9.1") && Recorded(r) == Set("10.10.10.98/24") && RecordedGateway(r) == "10.99.9.1", "P3 twice: after two Applies gateway on, record = 10.10.10.98/24 + gw (" + Recorded(r) + " gw=" + RecordedGateway(r) + ")");
                Expect(Return(r), "P3 twice: Return succeeds");
                Expect(Set(r.Nic.Manual) == Set("10.99.9.9/24") && r.Nic.Gateways.Count == 0, "P3 twice: same end state (" + Set(r.Nic.Manual) + ")");
                Expect(NoElementNotFound(r), "P3 twice: zero 'Element not found'");

                // ---- P2: no record, listed addresses already on the adapter: WARN naming them.
                r = NewRig("p2-warn");
                r.Nic.Coexist = true; r.Nic.Manual.AddRange(A);
                SetList(r, A);
                Apply(r);
                string p2 = ConsoleText(r);
                Expect(p2.Contains("172.16.77.5/24 was already on the adapter") && p2.Contains("172.16.78.5/24 was already on the adapter") && p2.Contains("will not remove it"),
                    "P2 Apply without a record warns, naming each address, that Return will not remove it");
                Expect(LineAt(r, "WARN", "172.16.77.5/24 was already on the adapter") && LineAt(r, "WARN", "172.16.78.5/24 was already on the adapter"),
                    "P2 the unknown-ownership lines are WARN, not INFO");
                Expect(Return(r), "P2 Return succeeds");
                Expect(Set(r.Nic.Manual) == Set(A), "P2 Return left the addresses (" + Set(r.Nic.Manual) + ")");
                Expect(Regex.IsMatch(ConsoleText(r), "Left 2 other static address\\(es\\) on '" + FakeAdapter.Alias + "' alone[^\\n]*: 172\\.16\\.77\\.5/24, 172\\.16\\.78\\.5/24"),
                    "P2 Return's 'Left 2 other static address(es)' WARN names them");

                // ---- P4: Return twice after a Return that left the user's address.
                r = NewRig("p4-return-twice");
                r.Nic.Coexist = true; r.Nic.Manual.Add("10.99.9.9/24");
                SetList(r, "10.99.9.9/24", "10.10.10.98/24");
                Apply(r);
                Expect(Return(r), "P4 first Return succeeds");
                Expect(Set(r.Nic.Manual) == Set("10.99.9.9/24"), "P4 first Return left only the user's address (" + Set(r.Nic.Manual) + ")");
                Expect(File.Exists(RecordFile(r)) && Recorded(r) == "", "P4 an empty record is kept (" + Recorded(r) + ")");
                Expect(Return(r), "P4 second Return succeeds");
                Expect(Set(r.Nic.Manual) == Set("10.99.9.9/24"), "P4 second Return did not delete the user's address (" + Set(r.Nic.Manual) + ")");
                Expect(File.Exists(RecordFile(r)) && Recorded(r) == "", "P4 the empty record is still there (" + Recorded(r) + ")");

                // ---- compat: an empty record (2.3.163 P4) read by Apply and Return.
                r = NewRig("compat-162-empty");
                File.WriteAllLines(RecordFile(r), new string[] { "mode=keepdhcp", "adapter=" + FakeAdapter.Alias, "dns=0" });
                r.Nic.Coexist = true; r.Nic.Manual.Add("10.99.9.9/24");
                SetList(r, "10.99.9.9/24", "10.10.10.98/24");
                Apply(r);
                Expect(ConsoleText(r).Contains("10.99.9.9/24 was already on the adapter") && !ConsoleText(r).Contains("will not remove it"), "compat empty: the pre-set address gets the INFO line, not the WARN");
                Expect(LineAt(r, "INFO", "10.99.9.9/24 was already on the adapter") && !LineAt(r, "WARN", "10.99.9.9/24 was already on the adapter"), "compat empty: the pre-set address line is tagged INFO");
                Expect(Return(r), "compat empty: Return succeeds");
                Expect(Set(r.Nic.Manual) == Set("10.99.9.9/24"), "compat empty: Return removed only what was added (" + Set(r.Nic.Manual) + ")");
                Expect(File.Exists(RecordFile(r)) && Recorded(r) == "", "compat empty: the empty record is kept after Return (" + Recorded(r) + ")");

                // ---- compat: a record written by prod 2.3.148.
                r = NewRig("compat-148");
                File.WriteAllLines(RecordFile(r), new string[] {
                    "# What IPbind added with Keep DHCP on. Return to DHCP removes exactly these.",
                    "mode=keepdhcp", "adapter=" + FakeAdapter.Alias, "address=172.16.77.5/24", "address=172.16.78.5/24", "gateway=172.16.77.1", "dns=1" });
                r.Nic.Coexist = true; r.Nic.Manual.AddRange(A); r.Nic.Gateways.Add("172.16.77.1"); r.Nic.Dns.Add("172.16.77.1"); r.Nic.Register = "none";
                Expect(Return(r), "compat 148: Return succeeds");
                ExpectBackToDhcp(r, "compat 148: Return");
                Expect(r.Nic.Register == "none", "compat 148: registration left as is (nothing saved), got " + r.Nic.Register);
                Expect(!ConsoleText(r).Contains("No record of what IPbind added"), "compat 148: the 148 record was read (no 'No record' warning)");

                // ---- B3: a stale record (addresses already gone) gives zero "Element not found".
                r = NewRig("b3");
                File.WriteAllLines(RecordFile(r), new string[] {
                    "mode=keepdhcp", "adapter=" + FakeAdapter.Alias,
                    "address=10.10.10.98/24", "address=10.255.128.98/24", "address=192.168.0.98/24",
                    "gateway=10.10.10.1", "dns=0" });
                SetList(r, A);
                Expect(Apply(r), "B3 apply over a stale record succeeds");
                Expect(NoElementNotFound(r), "B3 apply over a stale record: zero 'Element not found' warnings");
                ExpectRecordMatches(r, A, "B3 after apply");
                r = NewRig("b3-return");
                File.WriteAllLines(RecordFile(r), new string[] { "mode=keepdhcp", "adapter=" + FakeAdapter.Alias, "address=10.10.10.98/24", "dns=0" });
                r.Nic.Coexist = true;
                SetList(r, A);
                Return(r);
                Expect(NoElementNotFound(r), "B3 Return with a stale record: zero 'Element not found' warnings");
                ExpectBackToDhcp(r, "B3 Return with a stale record");
                r = NewRig("b3-return-static");
                File.WriteAllLines(RecordFile(r), new string[] { "mode=keepdhcp", "adapter=" + FakeAdapter.Alias, "address=10.10.10.98/24", "dns=0" });
                r.Nic.Dhcp = false; r.Nic.Manual.Add("172.16.77.5/24");
                Return(r);
                Expect(NoElementNotFound(r), "B3 Return (static adapter) with a stale record: zero 'Element not found' warnings");

                // ---- B4: inside the DHCP network, and already in use (simulated lease + fake ARP).
                r = NewRig("b4");
                r.Nic.Lease = "192.168.50.10/24";
                r.Nic.InUse.Add("192.168.50.99");
                SetList(r, "192.168.50.98/24", "192.168.50.99/24", "10.10.10.98/24");
                Expect(Apply(r), "B4 apply with one in-use address still applies the rest");
                string con = ConsoleText(r);
                Expect(con.Contains("192.168.50.98 is inside the DHCP network 192.168.50.0/24."), "B4 inside-DHCP-network WARN for 192.168.50.98");
                Expect(con.Contains("192.168.50.99 is inside the DHCP network 192.168.50.0/24."), "B4 inside-DHCP-network WARN for 192.168.50.99");
                Expect(!con.Contains("10.10.10.98 is inside the DHCP network"), "B4 no inside warning for an isolated address");
                Expect(con.Contains("192.168.50.99 is already in use on this network (MAC aa-bb-cc-dd-ee-ff), skipped."), "B4 in-use WARN with MAC");
                Expect(Set(r.Nic.Probed) == Set("192.168.50.98", "192.168.50.99"), "B4 only inside-lease addresses are ARP-probed (" + Set(r.Nic.Probed) + ")");
                Expect(Set(r.Nic.Manual) == Set("192.168.50.98/24", "10.10.10.98/24"), "B4 in-use address skipped, others bound (" + Set(r.Nic.Manual) + ")");
                Expect(Recorded(r) == Set("192.168.50.98/24", "10.10.10.98/24"), "B4 record holds only what was added (" + Recorded(r) + ")");
                r = NewRig("b4-all");
                r.Nic.Lease = "192.168.50.10/24"; r.Nic.InUse.Add("192.168.50.99");
                SetList(r, "192.168.50.99/24");
                Expect(!Apply(r) && r.Nic.Manual.Count == 0 && ConsoleText(r).Contains("Every address was already in use on this network. Nothing was applied."),
                    "B4 every address in use: ERR, nothing applied");
                r = NewRig("b4-equal");
                r.Nic.Lease = "192.168.50.10/24";
                SetList(r, "192.168.50.10/24", "10.10.10.98/24");
                Expect(!Apply(r) && r.Nic.Manual.Count == 0 && r.Nic.Ran.Count == 0 && ConsoleText(r).Contains("192.168.50.10 is this adapter's DHCP address. Nothing was applied."),
                    "B4 the lease address itself: ERR, nothing applied, no netsh run");

                // B2: registry values -> netsh register mode.
                MethodInfo mode = T.GetMethod("DnsRegisterMode", F);
                Expect(mode != null, "B2 MainForm.DnsRegisterMode exists");
                if (mode != null)
                {
                    Expect((string)mode.Invoke(null, new object[] { 0, 1 }) == "none", "B2 RegistrationEnabled=0 -> none");
                    Expect((string)mode.Invoke(null, new object[] { 1, 0 }) == "primary", "B2 RegistrationEnabled=1, RegisterAdapterName=0 -> primary");
                    Expect((string)mode.Invoke(null, new object[] { 1, 1 }) == "both", "B2 RegisterAdapterName=1 -> both");
                    Expect((string)mode.Invoke(null, new object[] { null, null }) == "primary", "B2 values absent -> primary (Windows default)");
                }
            }
            catch (Exception ex)
            {
                Exception e = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                Console.WriteLine("FAIL exception: " + e);
                fails++;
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
