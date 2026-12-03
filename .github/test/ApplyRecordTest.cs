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
            List<string> outp = new List<string>();
            foreach (string c in cmds)
            {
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
                    if (Find(ip) >= 0) outp.Add("The object already exists.");
                    else Manual.Add(ip + "/" + Prefix(mask));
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
