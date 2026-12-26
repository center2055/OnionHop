// Small test program for the experiment. Copies of it under different names stand for a Tor program,
// a direct program, a blocked program and a bridge program. C# 5, built with the csc of Windows itself.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

static class Probe
{
    static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    static double Now() { return (DateTime.UtcNow - Epoch).TotalSeconds; }
    static string T(double t) { return t.ToString("F3", CultureInfo.InvariantCulture); }

    static string Q(string s)
    {
        if (s == null) return "null";
        var b = new StringBuilder("\"");
        foreach (var c in s)
        {
            if (c == '"' || c == '\\') b.Append('\\').Append(c);
            else if (c < 32 || c > 126) b.Append("\\u").Append(((int)c).ToString("x4"));
            else b.Append(c);
        }
        return b.Append('"').ToString();
    }

    sealed class Json
    {
        readonly StringBuilder _b = new StringBuilder("{");
        public Json S(string k, string v) { return Raw(k, Q(v)); }
        public Json N(string k, double v) { return Raw(k, v.ToString("0.###", CultureInfo.InvariantCulture)); }
        public Json B(string k, bool v) { return Raw(k, v ? "true" : "false"); }
        public Json L(string k, IEnumerable<string> v)
        {
            var parts = new List<string>();
            foreach (var x in v) parts.Add(Q(x));
            return Raw(k, "[" + string.Join(",", parts.ToArray()) + "]");
        }
        public Json Raw(string k, string v)
        {
            if (_b.Length > 1) _b.Append(',');
            _b.Append(Q(k)).Append(':').Append(v);
            return this;
        }
        public override string ToString() { return _b + "}"; }
    }

    static int Main(string[] a)
    {
        try
        {
            switch (a[0])
            {
                case "batch": return Batch(a[1], a[2]);
                case "faketor": return FakeTor.Run(int.Parse(a[1]), a[2]);
                case "dnsserver": return LocalDns.Run(a[1], int.Parse(a[2]), a[3], a[4]);
                case "watch": return Watch(a[1], int.Parse(a[2]), double.Parse(a[3], CultureInfo.InvariantCulture), a[4]);
                case "watchdog": return Watchdog(int.Parse(a[1]), int.Parse(a[2]), a[3]);
                case "ctrlc": return CtrlC(int.Parse(a[1]));
                case "flush": Console.WriteLine(DnsFlushResolverCache()); return 0;
                case "pac": return Pac(int.Parse(a[1]), a[2]);
                case "mdns": return Mdns(a[1], a[2]);
                case "loopadapter": Console.WriteLine(LoopAdapter.Add()); return 0;
                default: Console.WriteLine(One(a)); return 0;
            }
        }
        catch (Exception e) { Console.WriteLine("{\"fatal\":" + Q(e.ToString()) + "}"); return 1; }
    }

    // One line per question: id|command|argument|key=value|...   All at the same time.
    static int Batch(string input, string output)
    {
        var lines = File.ReadAllLines(input);
        var results = new List<string>();
        var threads = new List<Thread>();
        foreach (var raw in lines)
        {
            var line = raw;
            if (line.Trim().Length == 0) continue;
            var t = new Thread(delegate()
            {
                var p = line.Split('|');
                var rest = new string[p.Length - 1];
                Array.Copy(p, 1, rest, 0, rest.Length);
                string r;
                try { r = One(rest); } catch (Exception e) { r = "{\"err\":" + Q(e.GetType().Name + ": " + e.Message) + "}"; }
                lock (results) results.Add("{\"id\":" + Q(p[0]) + ",\"r\":" + r + "}");
            });
            t.IsBackground = true;
            threads.Add(t);
            t.Start();
        }
        var end = Now() + 40;
        foreach (var t in threads) { var left = end - Now(); if (left > 0) t.Join((int)(left * 1000)); }
        lock (results) File.WriteAllLines(output, results.ToArray());
        return 0;
    }

    static string Opt(string[] a, string key, string fallback)
    {
        foreach (var x in a) if (x.StartsWith(key + "=", StringComparison.Ordinal)) return x.Substring(key.Length + 1);
        return fallback;
    }

    static string One(string[] a)
    {
        var timeout = int.Parse(Opt(a, "timeout", "6000"));
        switch (a[0])
        {
            case "tcp": return Tcp(a[1], int.Parse(a[2]), Opt(a, "fam", "any"), Opt(a, "bind", null), Opt(a, "host", "probe.invalid"), timeout).ToString();
            case "svc": return Service(a[1], a[2], Opt(a, "bypass", "0") == "1");
            case "gai": return Gai(a[1]);
            case "udpdns": return UdpDns(a[1], a[2], a[3], timeout);
            case "tcpdns": return TcpDns(a[1], a[2], a[3], timeout);
            case "ntp": return Ntp(a[1], Opt(a, "fam", "any"), timeout);
            case "stun": return Stun(a[1], int.Parse(a[2]), timeout);
            case "flood": return Flood(a[1], int.Parse(a[2]), int.Parse(a[3]), timeout);
            case "fire": return Fire(a[1], int.Parse(a[2]), int.Parse(a[3]), int.Parse(Opt(a, "hold", "0")));
            case "own": return Own(a[1], int.Parse(a[2]), Opt(a, "server", "8.8.8.8"), Opt(a, "type", "A"), timeout);
            case "series": return Series(a[1], int.Parse(a[2]), int.Parse(a[3]), int.Parse(a[4]), Opt(a, "fam", "any"), timeout);
            case "down": return Down(a[1], int.Parse(a[2]), timeout);
            case "wait": Thread.Sleep(int.Parse(a[1])); return One(Rest(a));
            case "image": return new Json().S("image", OwnImage()).ToString();
        }
        return "{\"err\":\"unknown command\"}";
    }

    static string[] Rest(string[] a) { var r = new string[a.Length - 2]; Array.Copy(a, 2, r, 0, r.Length); return r; }

    // Asks the DNS server itself, past the Windows DNS service, and then connects to the address it was given.
    static string Own(string name, int port, string server, string type, int timeout)
    {
        var j = new Json().N("t", Now());
        var whole = Stopwatch.StartNew();
        var ip = IPAddress.Parse(server);
        IPAddress to = null;
        using (var s = new Socket(ip.AddressFamily, SocketType.Dgram, ProtocolType.Udp))
        {
            s.ReceiveTimeout = timeout;
            try
            {
                s.Connect(ip, 53);
                s.Send(Question(name, type));
                var d = new byte[4096];
                var n = s.Receive(d);
                var i = SkipName(d, 12) + 4;
                if (((d[6] << 8) | d[7]) > 0)
                {
                    i = SkipName(d, i) + 8;
                    var l = (d[i] << 8) | d[i + 1];
                    if (l == 4 || l == 16) { var b = new byte[l]; Array.Copy(d, i + 2, b, 0, l); to = new IPAddress(b); }
                }
            }
            catch (SocketException e) { return j.S("err", "own question " + e.SocketErrorCode).ToString(); }
        }
        if (to == null) return j.S("err", "own question without an address").ToString();
        j.L("res", new[] { to.ToString() }).S("addr", to.ToString());
        return ToAddress(j, to, port, null, "probe.invalid", "/", timeout, whole.ElapsedMilliseconds).ToString();
    }

    // How fast the tunnel is: reads a big answer to its end.
    static string Down(string name, int port, int timeout)
    {
        var ip = Dns.GetHostAddresses(name)[0];
        using (var s = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp))
        {
            Connect(s, new IPEndPoint(ip, port), timeout);
            s.ReceiveTimeout = timeout;
            s.Send(Encoding.ASCII.GetBytes("GET /big HTTP/1.0\r\n\r\n"));
            var d = new byte[1 << 18];
            long all = 0;
            var w = Stopwatch.StartNew();
            int n;
            while ((n = s.Receive(d)) > 0) all += n;
            return new Json().N("mbit", Math.Round(all * 8 / 1e6 / w.Elapsed.TotalSeconds)).N("mb", all / 1e6).N("ms", w.ElapsedMilliseconds).ToString();
        }
    }

    // One connection every few milliseconds: from which moment on does the tunnel carry them at once?
    static string Series(string name, int port, int count, int gap, string fam, int timeout)
    {
        var w = Stopwatch.StartNew();
        var lines = new string[count];
        var threads = new List<Thread>();
        for (var i = 0; i < count; i++)
        {
            var n = i;
            var at = w.ElapsedMilliseconds;
            var t = new Thread(delegate()
            {
                var r = Tcp(name == "127.0.0.1" ? name : "n" + n + "-" + name, port, fam, null, "probe.invalid", timeout).ToString();
                lines[n] = at + "ms:" + (w.ElapsedMilliseconds - at) + "ms:" + (r.Contains("\"way\":\"TOR\"") ? "TOR" : r.Contains("\"way\":\"NET\"") ? "NET" : "no");
            });
            t.IsBackground = true;
            threads.Add(t);
            t.Start();
            Thread.Sleep(gap);
        }
        foreach (var t in threads) t.Join(timeout + 2000);
        return new Json().L("series", lines).ToString();
    }

    // ---- names through the Windows DNS service -------------------------------------------------
    static string Gai(string name)
    {
        var w = Stopwatch.StartNew();
        var j = new Json();
        try { j.L("res", Texts(Dns.GetHostAddresses(name))); }
        catch (SocketException e) { j.S("err", "resolve " + e.SocketErrorCode); }
        return j.N("ms", w.ElapsedMilliseconds).N("t", Now()).ToString();
    }

    static List<string> Texts(IPAddress[] x)
    {
        var l = new List<string>();
        foreach (var i in x) l.Add(i.ToString());
        return l;
    }

    [DllImport("dnsapi.dll", CharSet = CharSet.Unicode, EntryPoint = "DnsQuery_W")]
    static extern int DnsQuery(string name, ushort type, uint options, IntPtr extra, out IntPtr results, IntPtr reserved);
    [DllImport("dnsapi.dll")] static extern void DnsRecordListFree(IntPtr list, int freeType);
    [DllImport("dnsapi.dll")] static extern bool DnsFlushResolverCache();

    static readonly Dictionary<string, ushort> Types = new Dictionary<string, ushort>
    {
        {"A",1},{"NS",2},{"CNAME",5},{"PTR",12},{"MX",15},{"TXT",16},{"AAAA",28},{"SRV",33},{"SVCB",64},{"HTTPS",65},{"ANY",255}
    };

    static string Service(string name, string type, bool bypassCache)
    {
        var w = Stopwatch.StartNew();
        IntPtr list;
        var status = DnsQuery(name, Types[type], bypassCache ? 8u : 0u, IntPtr.Zero, out list, IntPtr.Zero);
        var answers = new List<string>();
        var ttls = new List<string>();
        for (var p = list; p != IntPtr.Zero; p = Marshal.ReadIntPtr(p))
        {
            var t = (ushort)Marshal.ReadInt16(p, 16);
            var section = Marshal.ReadInt32(p, 20) & 3;
            if (section != 1) continue;
            ttls.Add(Marshal.ReadInt32(p, 24).ToString());
            var data = new IntPtr(p.ToInt64() + 32);
            if (t == 1) { var b = new byte[4]; Marshal.Copy(data, b, 0, 4); answers.Add("A " + new IPAddress(b)); }
            else if (t == 28) { var b = new byte[16]; Marshal.Copy(data, b, 0, 16); answers.Add("AAAA " + new IPAddress(b)); }
            else if (t == 16) answers.Add("TXT " + (Marshal.ReadInt32(data) > 0 ? Marshal.PtrToStringUni(Marshal.ReadIntPtr(data, 8)) : ""));
            else if (t == 33) answers.Add("SRV " + Marshal.PtrToStringUni(Marshal.ReadIntPtr(data)) + ":" + (ushort)Marshal.ReadInt16(data, 12));
            else if (t == 15) answers.Add("MX " + Marshal.PtrToStringUni(Marshal.ReadIntPtr(data)));
            else if (t == 5 || t == 12) answers.Add((t == 5 ? "CNAME " : "PTR ") + Marshal.PtrToStringUni(Marshal.ReadIntPtr(data)));
            else answers.Add("type" + t);
        }
        if (list != IntPtr.Zero) DnsRecordListFree(list, 1);
        // 9003 = the name does not exist, 9501 = no record of this type, 9002 = server failure, 1460 = timeout
        return new Json().N("status", status).L("ans", answers).L("ttl", ttls).N("ms", w.ElapsedMilliseconds).N("t", Now()).ToString();
    }

    // ---- own questions, past the Windows DNS service --------------------------------------------
    static int _id = 4711;
    static byte[] Question(string name, string type)
    {
        var id = Interlocked.Increment(ref _id);
        var m = new MemoryStream();
        m.Write(new byte[] { (byte)(id >> 8), (byte)id, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0 }, 0, 12);
        foreach (var label in name.TrimEnd('.').Split('.'))
        {
            var b = Encoding.ASCII.GetBytes(label);
            m.WriteByte((byte)b.Length);
            m.Write(b, 0, b.Length);
        }
        var t = Types[type];
        m.Write(new byte[] { 0, (byte)(t >> 8), (byte)t, 0, 1 }, 0, 5);
        return m.ToArray();
    }

    static int SkipName(byte[] d, int i)
    {
        while (true)
        {
            var l = d[i];
            if (l == 0) return i + 1;
            if ((l & 0xC0) == 0xC0) return i + 2;
            i += l + 1;
        }
    }

    static void Answer(Json j, byte[] d, int len)
    {
        var rcode = d[3] & 15;
        var count = (d[6] << 8) | d[7];
        var i = SkipName(d, 12) + 4;
        var answers = new List<string>();
        var ttls = new List<string>();
        for (var n = 0; n < count && i < len; n++)
        {
            i = SkipName(d, i);
            var t = (d[i] << 8) | d[i + 1];
            var ttl = (d[i + 4] << 24) | (d[i + 5] << 16) | (d[i + 6] << 8) | d[i + 7];
            var l = (d[i + 8] << 8) | d[i + 9];
            i += 10;
            ttls.Add(ttl.ToString());
            if ((t == 1 && l == 4) || (t == 28 && l == 16)) { var b = new byte[l]; Array.Copy(d, i, b, 0, l); answers.Add((t == 1 ? "A " : "AAAA ") + new IPAddress(b)); }
            else if (t == 16) answers.Add("TXT " + Encoding.ASCII.GetString(d, i + 1, d[i]));
            else answers.Add("type" + t);
            i += l;
        }
        j.N("rcode", rcode).L("ans", answers).L("ttl", ttls);
    }

    static string UdpDns(string server, string name, string type, int timeout)
    {
        var w = Stopwatch.StartNew();
        var j = new Json();
        var ip = IPAddress.Parse(server);
        using (var s = new Socket(ip.AddressFamily, SocketType.Dgram, ProtocolType.Udp))
        {
            s.ReceiveTimeout = timeout;
            try
            {
                s.Connect(ip, 53);
                s.Send(Question(name, type));
                var d = new byte[4096];
                var n = s.Receive(d);
                Answer(j, d, n);
            }
            catch (SocketException e) { j.S("err", e.SocketErrorCode.ToString()); }
        }
        return j.N("ms", w.ElapsedMilliseconds).ToString();
    }

    static string TcpDns(string server, string name, string type, int timeout)
    {
        var w = Stopwatch.StartNew();
        var j = new Json();
        var ip = IPAddress.Parse(server);
        using (var s = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp))
        {
            try
            {
                Connect(s, new IPEndPoint(ip, 53), timeout);
                s.ReceiveTimeout = timeout;
                var q = Question(name, type);
                s.Send(new byte[] { (byte)(q.Length >> 8), (byte)q.Length });
                s.Send(q);
                var h = Exactly(s, 2);
                var d = Exactly(s, (h[0] << 8) | h[1]);
                Answer(j, d, d.Length);
            }
            catch (SocketException e) { j.S("err", e.SocketErrorCode.ToString()); }
            catch (IOException e) { j.S("err", e.Message); }
        }
        return j.N("ms", w.ElapsedMilliseconds).ToString();
    }

    public static byte[] Exactly(Socket s, int n)
    {
        var d = new byte[n];
        var at = 0;
        while (at < n)
        {
            var r = s.Receive(d, at, n - at, SocketFlags.None);
            if (r == 0) throw new IOException("closed");
            at += r;
        }
        return d;
    }

    static void Connect(Socket s, EndPoint to, int timeout)
    {
        var a = s.BeginConnect(to, null, null);
        if (!a.AsyncWaitHandle.WaitOne(timeout)) { s.Close(); throw new SocketException((int)SocketError.TimedOut); }
        s.EndConnect(a);
    }

    // ---- connections ---------------------------------------------------------------------------
    static List<IPAddress> Pick(IPAddress[] all, string fam)
    {
        var l = new List<IPAddress>();
        foreach (var i in all)
            if (fam == "any" || (fam == "4") == (i.AddressFamily == AddressFamily.InterNetwork)) l.Add(i);
        return l;
    }

    static Json Tcp(string name, int port, string fam, string bind, string host, int timeout)
    {
        var j = new Json().S("ask", name).N("t", Now());
        var w = Stopwatch.StartNew();
        IPAddress[] all;
        try { all = Dns.GetHostAddresses(name); }
        catch (SocketException e) { return j.S("err", "resolve " + e.SocketErrorCode).N("ms", w.ElapsedMilliseconds); }
        j.L("res", Texts(all)).N("resMs", w.ElapsedMilliseconds);
        var picked = Pick(all, fam);
        if (picked.Count == 0) return j.S("err", "no address of this kind");
        var ip = picked[0];
        j.S("addr", ip.ToString());
        return ToAddress(j, ip, port, bind, host, "/", timeout, w.ElapsedMilliseconds);
    }

    // "ms" is the whole time the program waited, with the time for the name (before).
    static Json ToAddress(Json j, IPAddress ip, int port, string bind, string host, string path, int timeout, long before = 0)
    {
        var w = Stopwatch.StartNew();
        var connected = false;
        using (var s = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp))
        {
            try
            {
                if (bind != null) s.Bind(new IPEndPoint(IPAddress.Parse(bind), 0));
                Connect(s, new IPEndPoint(ip, port), timeout);
                connected = true;
                j.N("connectMs", w.ElapsedMilliseconds);
                s.ReceiveTimeout = timeout;
                s.Send(Encoding.ASCII.GetBytes("GET " + path + " HTTP/1.0\r\nHost: " + host + "\r\nConnection: close\r\n\r\n"));
                var d = new byte[4096];
                var n = s.Receive(d);
                var text = Encoding.ASCII.GetString(d, 0, n);
                if (n == 0) j.S("err", "closed without an answer");
                else
                {
                    j.S("status", text.Split('\r', '\n')[0]);
                    j.S("way", Header(text, "X-Way") == "TOR" ? "TOR" : "NET");
                    j.S("server", Header(text, "Server")).S("torName", Header(text, "X-Name")).S("login", Header(text, "X-Login"));
                }
            }
            catch (SocketException e) { j.S("err", (connected ? "after connect " : "connect ") + e.SocketErrorCode); }
            catch (ObjectDisposedException) { j.S("err", "connect TimedOut"); }
        }
        return j.N("ms", before + w.ElapsedMilliseconds);
    }

    static string Header(string text, string name)
    {
        foreach (var line in text.Split('\n'))
            if (line.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase)) return line.Substring(name.Length + 1).Trim();
        return null;
    }

    static string Ntp(string name, string fam, int timeout)
    {
        var w = Stopwatch.StartNew();
        var j = new Json().N("t", Now());
        IPAddress[] all;
        try { all = Dns.GetHostAddresses(name); } catch (SocketException e) { return j.S("err", "resolve " + e.SocketErrorCode).ToString(); }
        var picked = Pick(all, fam);
        if (picked.Count == 0) return j.S("err", "no address of this kind").ToString();
        j.L("res", Texts(all)).S("addr", picked[0].ToString());
        var q = new byte[48];
        q[0] = 0x1B;
        return UdpAsk(j, picked[0], 123, q, timeout, delegate(byte[] d, int n) { return n >= 48 && (d[0] & 7) == 4; }, w);
    }

    static string Stun(string name, int port, int timeout)
    {
        var w = Stopwatch.StartNew();
        var j = new Json().N("t", Now());
        IPAddress[] all;
        try { all = Dns.GetHostAddresses(name); } catch (SocketException e) { return j.S("err", "resolve " + e.SocketErrorCode).ToString(); }
        var picked = Pick(all, "4");
        if (picked.Count == 0) return j.S("err", "no address of this kind").ToString();
        j.L("res", Texts(all)).S("addr", picked[0].ToString());
        var q = new byte[20];
        q[1] = 1; q[4] = 0x21; q[5] = 0x12; q[6] = 0xA4; q[7] = 0x42;
        new Random().NextBytes(q);
        q[0] = 0; q[1] = 1; q[2] = 0; q[3] = 0; q[4] = 0x21; q[5] = 0x12; q[6] = 0xA4; q[7] = 0x42;
        return UdpAsk(j, picked[0], port, q, timeout, delegate(byte[] d, int n) { return n >= 20 && d[0] == 1 && d[1] == 1; }, w);
    }

    // The socket is connected, so Windows only hands over an answer that comes from the very address we asked.
    static string UdpAsk(Json j, IPAddress ip, int port, byte[] q, int timeout, Func<byte[], int, bool> good, Stopwatch w)
    {
        using (var s = new Socket(ip.AddressFamily, SocketType.Dgram, ProtocolType.Udp))
        {
            try
            {
                s.Connect(ip, port);
                var d = new byte[2048];
                for (var i = 0; i < 3; i++)
                {
                    s.ReceiveTimeout = timeout / 3;
                    s.Send(q);
                    try { var n = s.Receive(d); j.B("answer", good(d, n)); return j.N("tries", i + 1).N("ms", w.ElapsedMilliseconds).ToString(); }
                    catch (SocketException e) { if (e.SocketErrorCode != SocketError.TimedOut || i == 2) throw; }
                }
            }
            catch (SocketException e) { j.B("answer", false).S("err", e.SocketErrorCode.ToString()); }
        }
        return j.N("ms", w.ElapsedMilliseconds).ToString();
    }

    // Many short UDP tries one after the other: how many are refused at once, how many wait for nothing.
    // Sends single packets and closes the socket at once, as simple programs do. The tunnel may look for the owner too late.
    static string Fire(string ip, int port, int count, int hold)
    {
        for (var i = 0; i < count; i++)
        {
            using (var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
            {
                s.SendTo(new byte[] { (byte)'e', (byte)'1', (byte)i }, new IPEndPoint(IPAddress.Parse(ip), port));
                if (hold > 0) Thread.Sleep(hold);
            }
            Thread.Sleep(20);
        }
        return new Json().N("sent", count).ToString();
    }

    static string Flood(string name, int port, int count, int timeout)
    {
        var ip = Dns.GetHostAddresses(name)[0];
        int refused = 0, silent = 0, first = -1;
        var kind = "";
        var w = Stopwatch.StartNew();
        for (var i = 0; i < count; i++)
        {
            using (var s = new Socket(ip.AddressFamily, SocketType.Dgram, ProtocolType.Udp))
            {
                s.ReceiveTimeout = timeout;
                try { s.Connect(ip, port); s.Send(new byte[] { 0x40, 1, 2, 3 }); s.Receive(new byte[100]); }
                catch (SocketException e)
                {
                    if (e.SocketErrorCode == SocketError.TimedOut) { silent++; if (first < 0) first = i + 1; }
                    else { refused++; kind = e.SocketErrorCode.ToString(); }
                }
            }
        }
        return new Json().S("addr", ip.ToString()).S("kind", kind).N("refused", refused).N("silent", silent).N("firstSilent", first).N("ms", w.ElapsedMilliseconds).ToString();
    }

    // ---- before and after the stop: which address does a program get, and what answers there? ----
    static int Watch(string name, int port, double seconds, string output)
    {
        using (var f = new StreamWriter(output) { AutoFlush = true })
        {
            IPAddress old = null;
            var end = Now() + seconds;
            var round = 0;
            while (Now() < end)
            {
                var j = new Json().N("t", Now()).S("name", name);
                try
                {
                    var all = Dns.GetHostAddresses(name);
                    j.L("res", Texts(all));
                    var v4 = Pick(all, "4");
                    if (v4.Count > 0)
                    {
                        if (old == null) old = v4[0];
                        ToAddress(j, v4[0], port, null, "probe.invalid", "/", 900);
                    }
                }
                catch (SocketException e) { j.S("err", "resolve " + e.SocketErrorCode); }
                f.WriteLine("{\"new\":" + j + "}");
                if (old != null && round++ % 3 == 0)
                {
                    var k = ToAddress(new Json().N("t", Now()).S("addr", old.ToString()), old, port, null, "probe.invalid", "/", 700);
                    f.WriteLine("{\"old\":" + k + "}");
                }
                Thread.Sleep(200);
            }
        }
        return 0;
    }

    // Serves a proxy file that sends only .onion names to the proxy port.
    static int Pac(int port, string proxy)
    {
        var l = new TcpListener(IPAddress.Loopback, port);
        l.Start(50);
        var body = "function FindProxyForURL(url, host) { if (shExpMatch(host, \"*.onion\")) return \"PROXY " + proxy + "\"; return \"DIRECT\"; }";
        var answer = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/x-ns-proxy-autoconfig\r\nConnection: close\r\nContent-Length: " + body.Length + "\r\n\r\n" + body);
        while (true)
        {
            var s = l.AcceptSocket();
            try { s.ReceiveTimeout = 3000; s.Receive(new byte[4096]); s.Send(answer); s.Shutdown(SocketShutdown.Send); s.Receive(new byte[100]); } catch (SocketException) { }
            s.Close();
        }
    }

    // A printer at home that knows its own name: answers questions for .local by multicast on the real adapter.
    static int Mdns(string local, string log)
    {
        var f = new StreamWriter(log, true) { AutoFlush = true };
        var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        s.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        s.Bind(new IPEndPoint(IPAddress.Any, 5353));
        s.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership, new MulticastOption(IPAddress.Parse("224.0.0.251"), IPAddress.Parse(local)));
        var d = new byte[4096];
        while (true)
        {
            EndPoint from = new IPEndPoint(IPAddress.Any, 0);
            try
            {
                var n = s.ReceiveFrom(d, ref from);
                if (n < 13 || (d[2] & 0x80) != 0) continue;
                string name; int type;
                var a = LocalDns.Reply(d, n, "mdns", local, out name, out type);
                f.WriteLine(new Json().N("t", Now()).S("kind", "mdns").S("name", name).N("type", type));
                if (name.EndsWith(".local", StringComparison.OrdinalIgnoreCase) && type == 1) s.SendTo(a, from);
            }
            catch (Exception) { }
        }
    }

    // A second network adapter for the test: the loopback adapter that comes with Windows (netloop.inf).
    static class LoopAdapter
    {
        [StructLayout(LayoutKind.Sequential)] struct DevInfo { public int Size; public Guid Class; public uint Inst; public IntPtr Reserved; }
        [DllImport("setupapi.dll", SetLastError = true)] static extern IntPtr SetupDiCreateDeviceInfoList(ref Guid cls, IntPtr hwnd);
        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool SetupDiCreateDeviceInfoW(IntPtr set, string name, ref Guid cls, string text, IntPtr hwnd, uint flags, ref DevInfo d);
        [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiSetDeviceRegistryPropertyW(IntPtr set, ref DevInfo d, uint prop, byte[] value, uint size);
        [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiCallClassInstaller(uint what, IntPtr set, ref DevInfo d);
        [DllImport("newdev.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool UpdateDriverForPlugAndPlayDevicesW(IntPtr hwnd, string id, string inf, uint flags, out bool reboot);

        public static string Add()
        {
            var cls = new Guid("4d36e972-e325-11ce-bfc1-08002be10318");
            var set = SetupDiCreateDeviceInfoList(ref cls, IntPtr.Zero);
            var d = new DevInfo();
            d.Size = Marshal.SizeOf(typeof(DevInfo));
            if (!SetupDiCreateDeviceInfoW(set, "NET", ref cls, null, IntPtr.Zero, 1, ref d)) return "create " + Marshal.GetLastWin32Error();
            var id = Encoding.Unicode.GetBytes("*msloop\0\0");
            if (!SetupDiSetDeviceRegistryPropertyW(set, ref d, 1, id, (uint)id.Length)) return "id " + Marshal.GetLastWin32Error();
            if (!SetupDiCallClassInstaller(0x19, set, ref d)) return "register " + Marshal.GetLastWin32Error();
            bool reboot;
            if (!UpdateDriverForPlugAndPlayDevicesW(IntPtr.Zero, "*msloop", Environment.GetEnvironmentVariable("SystemRoot") + "\\INF\\netloop.inf", 0, out reboot)) return "driver " + Marshal.GetLastWin32Error();
            return "ok";
        }
    }

    static int Watchdog(int pid, int seconds, string log)
    {
        try
        {
            var p = Process.GetProcessById(pid);
            if (p.WaitForExit(seconds * 1000)) return 0;
            p.Kill();
            File.AppendAllText(log, T(Now()) + " watchdog ended process " + pid + " after " + seconds + " s\r\n");
        }
        catch (ArgumentException) { }
        return 0;
    }

    [DllImport("kernel32.dll")] static extern bool FreeConsole();
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool AttachConsole(int pid);
    [DllImport("kernel32.dll")] static extern bool SetConsoleCtrlHandler(IntPtr handler, bool add);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GenerateConsoleCtrlEvent(uint what, uint group);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(IntPtr p, int flags, StringBuilder b, ref int size);

    static string OwnImage() { var b = new StringBuilder(2048); var n = 2048; QueryFullProcessImageNameW(GetCurrentProcess(), 0, b, ref n); return b.ToString(); }

    static int CtrlC(int pid)
    {
        FreeConsole();
        if (!AttachConsole(pid)) return 10;
        SetConsoleCtrlHandler(IntPtr.Zero, true);
        return GenerateConsoleCtrlEvent(0, 0) ? 0 : 11;
    }

    // ---- stands for Tor --------------------------------------------------------------------------
    // Writes down every name, address and login it is asked for. It sends nothing out: it answers itself,
    // as a web server, or as the DNS server when it is asked for port 53.
    static class FakeTor
    {
        static StreamWriter _log;
        static string _hang;
        static void Log(Json j) { lock (_log) _log.WriteLine(j.ToString()); }

        public static int Run(int port, string log)
        {
            _log = new StreamWriter(log, true) { AutoFlush = true };
            _hang = log + ".hang";        // while this file exists every request stays open, as with a Tor that is not ready
            var l = new TcpListener(IPAddress.Loopback, port);
            l.Start(200);
            Log(new Json().N("t", Now()).S("kind", "start"));
            while (true)
            {
                var s = l.AcceptSocket();
                var t = new Thread(delegate() { try { Serve(s); } catch (Exception) { } finally { s.Close(); } });
                t.IsBackground = true;
                t.Start();
            }
        }

        static void Serve(Socket s)
        {
            s.ReceiveTimeout = 15000;
            s.NoDelay = true;
            var h = Exactly(s, 2);
            var methods = Exactly(s, h[1]);
            var login = "";
            if (Array.IndexOf(methods, (byte)2) >= 0)
            {
                s.Send(new byte[] { 5, 2 });
                var v = Exactly(s, 2);
                login = Encoding.UTF8.GetString(Exactly(s, v[1]));
                Exactly(s, Exactly(s, 1)[0]);
                s.Send(new byte[] { 1, 0 });
            }
            else s.Send(new byte[] { 5, 0 });
            var r = Exactly(s, 4);
            string host, kind;
            if (r[3] == 1) { host = new IPAddress(Exactly(s, 4)).ToString(); kind = "ipv4"; }
            else if (r[3] == 4) { host = new IPAddress(Exactly(s, 16)).ToString(); kind = "ipv6"; }
            else { host = Encoding.ASCII.GetString(Exactly(s, Exactly(s, 1)[0])); kind = "name"; }
            var p = Exactly(s, 2);
            var port = (p[0] << 8) | p[1];
            Log(new Json().N("t", Now()).S("kind", "connect").N("cmd", r[1]).S("atyp", kind).S("host", host).N("port", port).S("login", login));
            if (File.Exists(_hang)) { Thread.Sleep(60000); return; }
            if (r[1] != 1) { s.Send(new byte[] { 5, 7, 0, 1, 0, 0, 0, 0, 0, 0 }); return; }
            s.Send(new byte[] { 5, 0, 0, 1, 0, 0, 0, 0, 0, 0 });
            if (port == 53) { DnsLoop(s); return; }
            var text = "";
            var d = new byte[4096];
            while (text.IndexOf("\r\n\r\n", StringComparison.Ordinal) < 0)
            {
                var n = s.Receive(d);
                if (n == 0) return;
                text += Encoding.ASCII.GetString(d, 0, n);
                if (text.Length > 60000 || text[0] != 'G') return;
            }
            if (text.StartsWith("GET /big", StringComparison.Ordinal))
            {
                var chunk = new byte[1 << 16];
                for (var i = 0; i < 6400; i++) s.Send(chunk);
                s.Shutdown(SocketShutdown.Send);
                try { s.Receive(d); } catch (SocketException) { }
                return;
            }
            var body = "WAY=TOR";
            if (text.StartsWith("GET /hold", StringComparison.Ordinal))
                body = "<html><body>WAY=TOR<script>var i=0;setInterval(function(){i++;fetch('/ping-'+i,{cache:'no-store'}).catch(function(){});},700);</script></body></html>";
            s.Send(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nX-Way: TOR\r\nX-Name: " + host + "\r\nX-Login: " + login +
                "\r\nServer: faketor\r\nContent-Type: text/html\r\nCache-Control: no-store\r\nConnection: close\r\nContent-Length: " + body.Length + "\r\n\r\n" + body));
            s.Shutdown(SocketShutdown.Send);
            try { s.Receive(d); } catch (SocketException) { }
        }

        static void DnsLoop(Socket s)
        {
            while (true)
            {
                var h = Exactly(s, 2);
                var q = Exactly(s, (h[0] << 8) | h[1]);
                for (var i = 0; i < 600 && File.Exists(_hang); i++) Thread.Sleep(100);     // also on a connection that was open before
                string name; int type;
                var a = LocalDns.Reply(q, q.Length, "tor", null, out name, out type);
                Log(new Json().N("t", Now()).S("kind", "dns").S("name", name).N("type", type));
                s.Send(new byte[] { (byte)(a.Length >> 8), (byte)a.Length });
                s.Send(a);
            }
        }
    }

    // A name server with made-up answers. A label "ip-1-2-3-4" gives 1.2.3.4, "nx-..." does not exist,
    // names without such a label get 192.0.2.80 (an address for documentation).
    static class LocalDns
    {
        public static int Run(string address, int port, string home, string log)
        {
            var f = new StreamWriter(log, true) { AutoFlush = true };
            var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            s.Bind(new IPEndPoint(IPAddress.Parse(address), port));
            var d = new byte[4096];
            while (true)
            {
                EndPoint from = new IPEndPoint(IPAddress.Any, 0);
                try
                {
                    var n = s.ReceiveFrom(d, ref from);
                    string name; int type;
                    var a = Reply(d, n, "home", home, out name, out type);
                    f.WriteLine(new Json().N("t", Now()).S("kind", "dns").S("name", name).N("type", type).S("from", ((IPEndPoint)from).Address.ToString()));
                    s.SendTo(a, from);
                }
                catch (SocketException) { }
            }
        }

        public static byte[] Reply(byte[] q, int len, string who, string home, out string name, out int type)
        {
            var labels = new List<string>();
            var i = 12;
            while (q[i] != 0) { labels.Add(Encoding.ASCII.GetString(q, i + 1, q[i])); i += q[i] + 1; }
            i++;
            type = (q[i] << 8) | q[i + 1];
            i += 4;
            name = string.Join(".", labels.ToArray());
            var m = new MemoryStream();
            m.Write(q, 0, i);
            byte rcode = 0, answers = 0;
            byte[] data = null;
            var first = labels.Count > 0 ? labels[0].ToLowerInvariant() : "";
            if (name.EndsWith(".arpa", StringComparison.OrdinalIgnoreCase) || first.StartsWith("nx-", StringComparison.Ordinal)) rcode = 3;
            else if (type == 1)
            {
                var ip = home != null ? IPAddress.Parse(home) : IPAddress.Parse("192.0.2.80");
                foreach (var l in labels) if (l.StartsWith("ip-", StringComparison.Ordinal)) ip = IPAddress.Parse(l.Substring(3).Replace('-', '.'));
                data = ip.GetAddressBytes();
            }
            else if (type == 16) { var t = Encoding.ASCII.GetBytes("answered-by-" + who); data = new byte[t.Length + 1]; data[0] = (byte)t.Length; t.CopyTo(data, 1); }
            else if (type == 33) data = new byte[] { 0, 10, 0, 5, 0x14, 0x66, 3, (byte)'s', (byte)'r', (byte)'v', 7, (byte)'e', (byte)'x', (byte)'a', (byte)'m', (byte)'p', (byte)'l', (byte)'e', 0 };
            else if (type == 15) data = new byte[] { 0, 10, 2, (byte)'m', (byte)'x', 7, (byte)'e', (byte)'x', (byte)'a', (byte)'m', (byte)'p', (byte)'l', (byte)'e', 0 };
            else if (type == 64 || type == 65) data = new byte[] { 0, 1, 0, 0, 1, 0, 3, 2, (byte)'h', (byte)'3' };
            if (data != null)
            {
                answers = 1;
                m.Write(new byte[] { 0xC0, 12, (byte)(type >> 8), (byte)type, 0, 1, 0, 0, 0, 60, (byte)(data.Length >> 8), (byte)data.Length }, 0, 12);
                m.Write(data, 0, data.Length);
            }
            var a = m.ToArray();
            a[2] = 0x81; a[3] = (byte)(0x80 | rcode);
            a[4] = 0; a[5] = 1; a[6] = 0; a[7] = answers; a[8] = a[9] = a[10] = a[11] = 0;
            return a;
        }
    }
}
