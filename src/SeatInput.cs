using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

class Field { public int Id, Bit, Size, Count, Min; public uint Page; public bool Array; public List<uint> Usages = new List<uint>(); public uint First, Last;
    public uint Usage(int i) { return Usages.Count > 0 ? Usages[Math.Min(i, Usages.Count - 1)] : First + (uint)i; } }

class Layout
{
    public readonly List<Field> Fields = new List<Field>(); public bool HasIds;

    struct UsageRange { public uint First, Last; }

    // A single variable Input can combine ranges, e.g. E0..E7 then 00..67 on the Alloy FPS.
    // Expand only the controls consumed by this Input, after its Report Count is known.
    static void AddVariableUsages(Field field, List<UsageRange> ranges)
    {
        foreach (var range in ranges)
        {
            if (range.First > range.Last || (range.First >> 16) != (range.Last >> 16)) continue;
            for (uint offset = 0; offset <= range.Last - range.First; offset++)
            {
                if (field.Usages.Count >= field.Count) return;
                field.Usages.Add(range.First + offset);
            }
        }
        // Some mice declare buttons 1..3 but send five. Windows counts on past the end of the range.
        if (field.Usages.Count > 0 && field.Usages.Last() == field.Last) while (field.Usages.Count < field.Count) field.Usages.Add(field.Usages.Last() + 1);
    }

    public Layout(byte[] d)
    {
        uint page = 0, first = 0, last = 0; int size = 0, count = 0, id = 0, min = 0; var ranges = new List<UsageRange>(); var bits = new Dictionary<int, int>(); var saved = new Stack<int[]>();
        for (int i = 0; i < d.Length;)
        {
            int head = d[i], n = head & 3; if (n == 3) n = 4; if (head == 0xfe) { i += 3 + d[i + 1]; continue; }
            uint v = 0; for (int k = 0; k < n && i + 1 + k < d.Length; k++) v |= (uint)d[i + 1 + k] << 8 * k;
            int signed = n == 1 ? (sbyte)v : n == 2 ? (short)v : (int)v; i += 1 + n;
            switch (head & 0xfc)
            {
                case 0x04: page = v; break;
                case 0x14: min = signed; break;
                case 0x74: size = (int)v; break;
                case 0x84: id = (int)v; HasIds = true; break;
                case 0x94: count = (int)v; break;
                case 0xa4: saved.Push(new[] { (int)page, min, size, id, count }); break;
                case 0xb4: { var s = saved.Pop(); page = (uint)s[0]; min = s[1]; size = s[2]; id = s[3]; count = s[4]; break; }
                case 0x08:
                    uint usage = n == 4 ? v : page << 16 | v;
                    ranges.Add(new UsageRange { First = usage, Last = usage }); break;
                case 0x18: first = n == 4 ? v : page << 16 | v; break;
                case 0x28:
                    last = n == 4 ? v : page << 16 | v;
                    ranges.Add(new UsageRange { First = first, Last = last }); break;
                case 0x80:
                    int at; bits.TryGetValue(id, out at);
                    if ((v & 1) == 0)
                    {
                        var field = new Field { Id = id, Bit = at, Size = size, Count = count, Min = min, Page = page, Array = (v & 2) == 0, First = first, Last = last };
                        if (!field.Array) AddVariableUsages(field, ranges);
                        Fields.Add(field);
                    }
                    bits[id] = at + size * count; ranges.Clear(); first = last = 0; break;
                case 0x90: case 0xb0: case 0xa0: case 0xc0: ranges.Clear(); first = last = 0; break;
            }
        }
    }

    static int Read(byte[] r, int bit, int size, bool signed)
    {
        long v = 0; for (int i = 0; i < size; i++) { int b = bit + i; if (b >> 3 < r.Length && (r[b >> 3] >> (b & 7) & 1) != 0) v |= 1L << i; }
        if (signed && size < 32 && (v >> size - 1 & 1) != 0) v -= 1L << size;
        return (int)v;
    }

    public bool Decode(byte[] r, HashSet<uint> pressed, Dictionary<uint, int> axes)
    {
        if (r.Length == 0) return false;
        int id = HasIds ? r[0] : 0, skip = HasIds ? 8 : 0; var mine = Fields.Where(f => f.Id == id).ToList(); if (mine.Count == 0) return false;
        foreach (var f in mine) pressed.RemoveWhere(u => f.Array ? u >> 16 == f.Page : Enumerable.Range(0, f.Count).Any(i => f.Usage(i) == u));
        foreach (var f in mine)
        {
            for (int i = 0; i < f.Count; i++)
            {
                int v = Read(r, skip + f.Bit + i * f.Size, f.Size, f.Min < 0);
                if (f.Array) { if (v - f.Min + f.First <= f.Last && v > 0) pressed.Add(f.First + (uint)(v - f.Min)); }
                else if (f.Size == 1) { if (v != 0) pressed.Add(f.Usage(i)); }
                else axes[f.Usage(i)] = v;
            }
        }
        return true;
    }
}

class Lamps
{
    const byte Page = 0x05, Leds = 0x08, Report = 0x85, Output = 0x91;
    readonly IntPtr face; readonly int number, report;
    Lamps(IntPtr face, int number, int report) { this.face = face; this.number = number; this.report = report; }

    public static Lamps Find(IntPtr face, int number, byte[] d)
    {
        int report = 0; bool leds = false;
        for (int i = 0; i < d.Length; i += 1 + ((d[i] & 3) == 3 ? 4 : d[i] & 3))
        {
            if (d[i] == Report) report = d[i + 1]; else if (d[i] == Page) leds = d[i + 1] == Leds; else if (d[i] == Output && leds) return new Lamps(face, number, report);
        }
        return null;
    }

    public bool Light(int flags)
    {
        var hid = (byte)((flags & 2) >> 1 | (flags & 4) >> 1 | (flags & 1) << 2);
        return UsbDevice.Tell(face, 0x21, 0x09, 0x200 | report, number, report == 0 ? new[] { hid } : new[] { (byte)report, hid });
    }
}

// Windows does not tell an RDP client what its own press of Num Lock has switched, so the count is kept here.
static class Locks
{
    const int Scroll = 1, Num = 2, Caps = 4; static readonly List<Action<int>> boards = new List<Action<int>>(); static readonly object count = new object(); static volatile int on; static SeatLink.Lights told;

    public static void Start() { on = Console.NumberLock ? Num : 0; SeatLink.LinkLocks(on); SeatLink.LinkLights(told = flags => { lock (count) on = flags; Show(); }); }
    public static void Join(Action<int> board) { lock (boards) boards.Add(board); Show(); }
    public static void Leave(Action<int> board) { lock (boards) boards.Remove(board); }

    public static void Press(uint usage)
    {
        var key = usage == 0x70053 ? Num : usage == 0x70039 ? Caps : usage == 0x70047 ? Scroll : 0; if (key == 0) return;
        lock (count) on ^= key; Show();
    }

    static void Show() { ThreadPool.QueueUserWorkItem(_ => { lock (boards) foreach (var b in boards) b(on); }); }
}

// Windows itself reads the report descriptor of a Bluetooth mouse and does not show it, so hid.dll takes the reports apart.
class HidMouse : IDisposable
{
    [StructLayout(LayoutKind.Explicit, Size = 64)] struct Caps { [FieldOffset(4)] public ushort Length; [FieldOffset(48)] public ushort Values; }
    [StructLayout(LayoutKind.Explicit, Size = 72)] struct Value { [FieldOffset(0)] public ushort Page; [FieldOffset(12)] public byte Range; [FieldOffset(18)] public ushort Size; [FieldOffset(40)] public int Min; [FieldOffset(56)] public ushort First; [FieldOffset(58)] public ushort Last; }

    [DllImport("hid", SetLastError = true)] [return: MarshalAs(UnmanagedType.U1)] static extern bool HidD_GetPreparsedData(SafeFileHandle file, out IntPtr about);
    [DllImport("hid")] [return: MarshalAs(UnmanagedType.U1)] static extern bool HidD_FreePreparsedData(IntPtr about);
    [DllImport("hid")] static extern int HidP_GetCaps(IntPtr about, out Caps caps);
    [DllImport("hid")] static extern int HidP_GetValueCaps(int type, [Out] Value[] values, ref ushort count, IntPtr about);
    [DllImport("hid")] static extern int HidP_GetUsages(int type, ushort page, ushort link, [Out] ushort[] usages, ref int count, IntPtr about, byte[] report, int length);
    [DllImport("hid")] static extern int HidP_GetUsageValue(int type, ushort page, ushort link, ushort usage, out uint value, IntPtr about, byte[] report, int length);
    [DllImport("kernel32", SetLastError = true)] static extern bool ReadFile(SafeFileHandle file, byte[] buffer, int size, out int read, IntPtr overlapped);

    const int Input = 0, Ok = 0x110000; const ushort ButtonPage = 9;
    readonly SafeFileHandle file; readonly IntPtr about; readonly Value[] values; readonly byte[] report; readonly ushort[] buttons = new ushort[64];

    public HidMouse(SafeFileHandle file)
    {
        this.file = file; UsbDevice.Check(HidD_GetPreparsedData(file, out about), "HidD_GetPreparsedData"); Caps caps; if (HidP_GetCaps(about, out caps) != Ok) throw new IOException("HidP_GetCaps");
        report = new byte[caps.Length]; values = new Value[caps.Values]; var n = caps.Values; if (n > 0 && HidP_GetValueCaps(Input, values, ref n, about) != Ok) throw new IOException("HidP_GetValueCaps");
    }

    public string About { get { return report.Length + " bytes, " + string.Join(" ", values.Select(v => v.Page.ToString("x") + ":" + v.First.ToString("x") + "/" + v.Size)); } }

    public static int Signed(uint value, int size, int min) { return min < 0 && size < 32 && (value >> size - 1 & 1) != 0 ? (int)value - (1 << size) : (int)value; }

    public bool Read(HashSet<uint> pressed, Dictionary<uint, int> axes)
    {
        int n; if (!ReadFile(file, report, report.Length, out n, IntPtr.Zero)) return false;
        // A report without buttons gives an error, and then the old ones are still held.
        var count = buttons.Length; if (HidP_GetUsages(Input, ButtonPage, 0, buttons, ref count, about, report, n) == Ok) { pressed.Clear(); for (int i = 0; i < count; i++) pressed.Add((uint)ButtonPage << 16 | buttons[i]); }
        foreach (var v in values)
            for (int usage = v.First; usage <= (v.Range != 0 ? v.Last : v.First); usage++)
            {
                uint value; if (HidP_GetUsageValue(Input, v.Page, 0, (ushort)usage, out value, about, report, n) == Ok) axes[(uint)v.Page << 16 | (uint)usage] = Signed(value, v.Size, v.Min);
            }
        return true;
    }

    public void Dispose() { HidD_FreePreparsedData(about); }
}

class Pipe { public IntPtr Face; public byte Endpoint; public int Size; public Layout Layout; public HashSet<uint> Pressed = new HashSet<uint>(); }

class SeatInput
{
    const string Letters = "\x1e\x30\x2e\x20\x12\x21\x22\x23\x17\x24\x25\x26\x32\x31\x18\x19\x10\x13\x1f\x14\x16\x2f\x11\x2d\x15\x2c";
    const string Rest = "\x02\x03\x04\x05\x06\x07\x08\x09\x0a\x0b\x1c\x01\x0e\x0f\x39\x0c\x0d\x1a\x1b\x2b\x2b\x27\x28\x29\x33\x34\x35\x3a";
    static readonly int[] Upper = { 0x3b, 0x3c, 0x3d, 0x3e, 0x3f, 0x40, 0x41, 0x42, 0x43, 0x44, 0x57, 0x58, 0xe037, 0x46, 0, 0xe052, 0xe047, 0xe049, 0xe053, 0xe04f, 0xe051, 0xe04d, 0xe04b, 0xe050, 0xe048,
        0x45, 0xe035, 0x37, 0x4a, 0x4e, 0xe01c, 0x4f, 0x50, 0x51, 0x4b, 0x4c, 0x4d, 0x47, 0x48, 0x49, 0x52, 0x53, 0x56, 0xe05d };
    static readonly int[] Modifiers = { 0x1d, 0x2a, 0x38, 0xe05b, 0xe01d, 0x36, 0xe038, 0xe05c };
    const int Down = 0x8000, Move = 0x0800, Vertical = 0x0200, Horizontal = 0x0400, Extended = 0x100, RepeatAfter = 500, RepeatEvery = 33;
    static readonly int[] Buttons = { 0x1000, 0x2000, 0x4000, 0x0001, 0x0002 };
    const uint X = 0x10030, Y = 0x10031, Wheel = 0x10038, Pan = 0xc0238;

    readonly string id, log; long sent, refused, seen; readonly object sending = new object(); readonly Timer repeat; int held; Lamps lamps;

    public SeatInput(string id, string log)
    {
        this.id = id; this.log = log; repeat = new Timer(_ => { lock (sending) if (held != 0) Count(SeatLink.LinkKey(held, 1, 1)); }); new Thread(Run) { IsBackground = true, Priority = ThreadPriority.Highest }.Start();
    }

    void Note(string s) { File.AppendAllText(log, DateTime.Now.ToString("HH:mm:ss.fff ") + s + "\r\n"); }
    void Shine(int flags) { Note("lights " + flags + (lamps.Light(flags) ? "" : " refused " + Marshal.GetLastWin32Error())); }
    void Count(int ok) { if (ok != 0) sent++; else refused++; }

    static int Scan(uint usage)
    {
        int u = (int)(usage & 0xffff); if (usage >> 16 != 7) return 0;
        return u >= 4 && u < 30 ? Letters[u - 4] : u >= 30 && u < 0x3a ? Rest[u - 30] : u >= 0x3a && u < 0x3a + Upper.Length ? Upper[u - 0x3a] : u >= 0xe0 && u <= 0xe7 ? Modifiers[u - 0xe0] : 0;
    }

    void Change(uint usage, bool down)
    {
        if (usage >> 16 == 9)
        {
            int b = (int)(usage & 0xffff) - 1; if (b >= 0 && b < Buttons.Length) Count(SeatLink.LinkMouse(Buttons[b] | (down ? Down : 0), 0, 0));
            return;
        }
        int scan = Scan(usage); if (scan == 0) return; if (down) Locks.Press(usage);
        var key = scan & 0xff | (scan > 0xff ? Extended : 0); Count(SeatLink.LinkKey(key, down ? 1 : 0, 0)); if ((usage & 0xffff) >= 0xe0) return;
        if (down) { held = key; repeat.Change(RepeatAfter, RepeatEvery); } else if (held == key) { held = 0; repeat.Change(-1, -1); }
    }

    static int Turn(int steps) { var v = Math.Max(-255, Math.Min(255, steps * 120)); return v >= 0 ? v : Extended | v & 0xff; }

    static int Take(Dictionary<uint, int> axes, uint usage) { int v; axes.TryGetValue(usage, out v); return v; }

    void Apply(Pipe p, byte[] report)
    {
        var now = new HashSet<uint>(p.Pressed); var axes = new Dictionary<uint, int>(); if (!p.Layout.Decode(report, now, axes)) return;
        Act(p.Pressed, now, axes); p.Pressed = now;
    }

    void Act(HashSet<uint> before, HashSet<uint> now, Dictionary<uint, int> axes)
    {
        int x = Take(axes, X), y = Take(axes, Y), wheel = Take(axes, Wheel), pan = Take(axes, Pan);
        if (x != 0 || y != 0) Count(SeatLink.LinkMouse(Move, x, y));
        foreach (var u in before.Except(now).ToList()) Change(u, false);
        foreach (var u in now.Except(before).OrderByDescending(u => (u & 0xffff) >= 0xe0)) Change(u, true);
        if (wheel != 0) Count(SeatLink.LinkWheel(Vertical | Turn(wheel)));
        if (pan != 0) Count(SeatLink.LinkWheel(Horizontal | Turn(pan)));
        Presence.Seen();
    }

    List<Pipe> Describe(IntPtr first)
    {
        var faces = new Dictionary<int, IntPtr>(); var face = first; UsbDevice.FaceInfo about;
        for (byte i = 0; ; i++) { if (UsbDevice.WinUsb_QueryInterfaceSettings(face, 0, out about)) faces[about.Number] = face; if (!UsbDevice.WinUsb_GetAssociatedInterface(first, i, out face)) break; }
        var c = new byte[4096]; int length; UsbDevice.Check(UsbDevice.WinUsb_GetDescriptor(first, 2, 0, 0, c, c.Length, out length), "configuration"); var pipes = new List<Pipe>(); int number = 0, hid = 0; bool isHid = false;
        for (int i = 0; i + 1 < length && c[i] > 0; i += c[i])
        {
            if (c[i + 1] == 4) { number = c[i + 2]; isHid = c[i + 5] == 3 && faces.ContainsKey(number); hid = 0; }
            else if (c[i + 1] == 0x21 && isHid) hid = c[i + 7] | c[i + 8] << 8;
            else if (c[i + 1] == 5 && isHid && (c[i + 2] & 0x80) != 0 && (c[i + 3] & 3) == 3)
            {
                var f = faces[number]; UsbDevice.Ask(f, 0x21, 0x0a, 0, number, 0); UsbDevice.Ask(f, 0x21, 0x0b, 1, number, 0);
                var d = UsbDevice.Ask(f, 0x81, 6, 0x2200, number, hid); if (d == null) { Note("interface " + number + " gave no report descriptor"); continue; }
                lamps = lamps ?? Lamps.Find(f, number, d); Note("interface " + number + " endpoint " + (c[i + 2] & 15) + " report " + BitConverter.ToString(d).Replace("-", ""));
                pipes.Add(new Pipe { Face = f, Endpoint = c[i + 2], Size = (c[i + 4] | c[i + 5] << 8) & 0x7ff, Layout = new Layout(d) });
            }
        }
        return pipes;
    }

    void Tally() { if (++seen % 500 == 1) Note("reports " + seen + " sent " + sent + " refused " + refused); }

    string Read(Pipe p)
    {
        var b = new byte[p.Size]; int n;
        while (UsbDevice.WinUsb_ReadPipe(p.Face, p.Endpoint, b, b.Length, out n, IntPtr.Zero))
        {
            var report = new byte[n]; Array.Copy(b, report, n);
            lock (sending) { Apply(p, report); Tally(); }
        }
        return "endpoint " + (p.Endpoint & 15) + " error " + Marshal.GetLastWin32Error();
    }

    void Hold()
    {
        using (var file = UsbDevice.Open(id))
        {
            IntPtr first; UsbDevice.Check(UsbDevice.WinUsb_Initialize(file, out first), "WinUsb_Initialize"); lamps = null; var pipes = Describe(first);
            Note("holding " + id + ", " + pipes.Count + " interfaces");
            string why = null; var over = new ManualResetEvent(pipes.Count == 0);
            var readers = pipes.Select(p => new Thread(() => { var e = Read(p); Interlocked.CompareExchange(ref why, e, null); over.Set(); }) { IsBackground = true, Priority = ThreadPriority.Highest }).ToList();
            readers.ForEach(t => t.Start()); if (lamps != null) Locks.Join(Shine); over.WaitOne(); Locks.Leave(Shine);
            foreach (var p in pipes) UsbDevice.WinUsb_AbortPipe(p.Face, p.Endpoint);
            readers.ForEach(t => t.Join(1000)); lock (sending) foreach (var p in pipes) foreach (var u in p.Pressed) Change(u, false);
            UsbDevice.WinUsb_Free(first); throw new IOException(why ?? "no keyboard or mouse inside");
        }
    }

    void HoldBluetooth()
    {
        using (var file = UsbDevice.OpenBluetooth(id)) using (var mouse = new HidMouse(file))
        {
            Note("holding " + id + ", " + mouse.About); var pressed = new HashSet<uint>();
            while (true)
            {
                var now = new HashSet<uint>(pressed); var axes = new Dictionary<uint, int>(); if (!mouse.Read(now, axes)) break;
                lock (sending) { Act(pressed, now, axes); Tally(); } pressed = now;
            }
            var why = "Bluetooth error " + Marshal.GetLastWin32Error(); lock (sending) foreach (var u in pressed) Change(u, false); throw new IOException(why);
        }
    }

    void Run()
    {
        while (true)
        {
            try { if (UsbDevice.IsBluetooth(id)) HoldBluetooth(); else Hold(); }
            catch (Exception e) { Note(e.Message + "; sent " + sent + " refused " + refused); }
            Thread.Sleep(1000);
        }
    }
}
