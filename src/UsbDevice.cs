using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

// The name of a device in the settings: "vid:pid" on USB, "vid:pid@instance" when several of that model are plugged in,
// and the whole instance id, "HID\\...", for a Bluetooth mouse.
static class UsbDevice
{
    static readonly Guid Door = new Guid("5EA70001-2212-4A1E-9C35-0D15EA5E5EA7"), HidDoor = new Guid("4D1E55B2-F16F-11CF-88CB-001111000030"), UsbClass = new Guid("88BAE032-5A81-49F0-BC3D-A4FF138216D6"), HidClass = new Guid("745A17A0-74D3-11D0-B6FE-00A0C90F57DA");

    [StructLayout(LayoutKind.Sequential)] struct Node { public int Size; public Guid Class; public uint Inst; public IntPtr Reserved; }
    [StructLayout(LayoutKind.Sequential)] struct Opening { public int Size; public Guid Class; public int Flags; public IntPtr Reserved; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Install { public int Size, Flags, FlagsEx; public IntPtr Parent, Handler, Context, Queue, ClassReserved; public int Reserved; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DriverPath; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Driver { public int Size, Type; public IntPtr Reserved; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Text; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Maker; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Provider; public long Date, Version; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] public struct FaceInfo { public byte Length, Type, Number, Alternate, Endpoints, Class, SubClass, Protocol, Name; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] public struct Setup { public byte Type, Request; public ushort Value, Index, Length; }

    [DllImport("setupapi", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr SetupDiGetClassDevsW(IntPtr cls, string enumerator, IntPtr parent, int flags);
    [DllImport("setupapi", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr SetupDiGetClassDevsW(ref Guid cls, string enumerator, IntPtr parent, int flags);
    [DllImport("setupapi", SetLastError = true)] static extern bool SetupDiEnumDeviceInfo(IntPtr set, int index, ref Node node);
    [DllImport("setupapi", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiGetDeviceInstanceIdW(IntPtr set, ref Node node, char[] id, int size, out int needed);
    [DllImport("setupapi", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiGetDeviceInstallParamsW(IntPtr set, ref Node node, ref Install p);
    [DllImport("setupapi", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiSetDeviceInstallParamsW(IntPtr set, ref Node node, ref Install p);
    [DllImport("setupapi", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiSetDeviceRegistryPropertyW(IntPtr set, ref Node node, int property, string value, int size);
    [DllImport("setupapi", SetLastError = true)] static extern bool SetupDiBuildDriverInfoList(IntPtr set, ref Node node, int type);
    [DllImport("setupapi", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiEnumDriverInfoW(IntPtr set, ref Node node, int type, int index, ref Driver driver);
    [DllImport("setupapi", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiGetDriverInfoDetailW(IntPtr set, ref Node node, ref Driver driver, IntPtr detail, int size, out int needed);
    [DllImport("setupapi", SetLastError = true)] static extern IntPtr SetupDiOpenDevRegKey(IntPtr set, ref Node node, int scope, int profile, int type, int access);
    [DllImport("setupapi", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr SetupDiCreateDevRegKeyW(IntPtr set, ref Node node, int scope, int profile, int type, IntPtr inf, string section);
    [DllImport("setupapi", SetLastError = true)] static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr node, ref Guid cls, int index, ref Opening opening);
    [DllImport("setupapi", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr set, ref Opening opening, IntPtr detail, int size, out int needed, IntPtr node);
    [DllImport("setupapi")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out uint node, string id, int flags);
    [DllImport("cfgmgr32")] static extern int CM_Get_Parent(out uint parent, uint node, int flags);
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_IDW(uint node, StringBuilder id, int size, int flags);
    [DllImport("newdev", SetLastError = true)] static extern bool DiInstallDevice(IntPtr parent, IntPtr set, ref Node node, ref Driver driver, int flags, out bool reboot);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFileW(string path, uint access, int share, IntPtr security, int how, uint flags, IntPtr template);

    [DllImport("winusb", SetLastError = true)] public static extern bool WinUsb_Initialize(SafeFileHandle file, out IntPtr face);
    [DllImport("winusb", SetLastError = true)] public static extern bool WinUsb_Free(IntPtr face);
    [DllImport("winusb", SetLastError = true)] public static extern bool WinUsb_GetAssociatedInterface(IntPtr face, byte index, out IntPtr other);
    [DllImport("winusb", SetLastError = true)] public static extern bool WinUsb_QueryInterfaceSettings(IntPtr face, byte alternate, out FaceInfo info);
    [DllImport("winusb", SetLastError = true)] public static extern bool WinUsb_GetDescriptor(IntPtr face, byte type, byte index, ushort language, byte[] buffer, int size, out int read);
    [DllImport("winusb", SetLastError = true)] public static extern bool WinUsb_ReadPipe(IntPtr face, byte pipe, byte[] buffer, int size, out int read, IntPtr overlapped);
    [DllImport("winusb", SetLastError = true)] public static extern bool WinUsb_AbortPipe(IntPtr face, byte pipe);
    [DllImport("winusb", SetLastError = true)] static extern bool WinUsb_ControlTransfer(IntPtr face, Setup setup, byte[] buffer, int size, out int read, IntPtr overlapped);

    public static void Check(bool ok, string what) { if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error(), what + ": " + new Win32Exception(Marshal.GetLastWin32Error()).Message); }

    public static byte[] Ask(IntPtr face, byte type, byte request, int value, int index, int length)
    {
        var b = new byte[length]; int n; var s = new Setup { Type = type, Request = request, Value = (ushort)value, Index = (ushort)index, Length = (ushort)length };
        return WinUsb_ControlTransfer(face, s, b, length, out n, IntPtr.Zero) ? b.Take(n).ToArray() : null;
    }

    public static bool Tell(IntPtr face, byte type, byte request, int value, int index, byte[] data)
    {
        int n; return WinUsb_ControlTransfer(face, new Setup { Type = type, Request = request, Value = (ushort)value, Index = (ushort)index, Length = (ushort)data.Length }, data, data.Length, out n, IntPtr.Zero);
    }

    public static bool IsBluetooth(string id) { return id.StartsWith("HID\\", StringComparison.OrdinalIgnoreCase); }

    // \\?\HID#{service}_VID...#instance#{interface} is HID\{service}_VID...\instance. null: not a Bluetooth device
    public static string BluetoothId(string path)
    {
        const string OverLowEnergy = "{00001812-0000-1000-8000-00805F9B34FB}", Classic = "{00001124-0000-1000-8000-00805F9B34FB}";
        var id = InstanceOf(path); return id != null && new[] { OverLowEnergy, Classic }.Any(s => id.StartsWith("HID\\" + s, StringComparison.OrdinalIgnoreCase)) ? id : null;
    }

    static string InstanceOf(string path) { var p = path.Split('#'); return p.Length > 3 && p[0].StartsWith(@"\\?\") ? p[0].Substring(4) + "\\" + p[1] + "\\" + p[2] : null; }

    // Two receivers of one model differ only in the instance, which comes from the serial number or the port.
    public static string Exact(string id, string path)
    {
        uint node; var name = new StringBuilder(400); var start = "USB\\" + Prefix(id) + "\\"; if (CM_Locate_DevNodeW(out node, InstanceOf(path), 0) != 0) return id;
        do { if (CM_Get_Device_IDW(node, name, name.Capacity, 0) == 0 && name.ToString().StartsWith(start, StringComparison.OrdinalIgnoreCase)) return id + "@" + name.ToString().Substring(start.Length); }
        while (CM_Get_Parent(out node, node, 0) == 0);
        return id;
    }

    public static bool Is(string id, string instance)
    {
        if (IsBluetooth(id)) return instance.Equals(id, StringComparison.OrdinalIgnoreCase);
        var start = "USB\\" + Prefix(id) + "\\"; var at = id.IndexOf('@');
        return at < 0 ? instance.StartsWith(start, StringComparison.OrdinalIgnoreCase) : instance.Equals(start + id.Substring(at + 1), StringComparison.OrdinalIgnoreCase);
    }

    static string Prefix(string id) { var p = id.Split('@')[0].ToUpperInvariant().Split(':'); return "VID_" + p[0] + "&PID_" + p[1]; }

    static List<KeyValuePair<Node, string>> Find(IntPtr set, string id)
    {
        var found = new List<KeyValuePair<Node, string>>(); var node = new Node { Size = Marshal.SizeOf(typeof(Node)) }; var name = new char[400]; int n;
        for (int i = 0; SetupDiEnumDeviceInfo(set, i, ref node); i++)
            if (SetupDiGetDeviceInstanceIdW(set, ref node, name, name.Length, out n)) { var full = new string(name, 0, n - 1); if (Is(id, full)) found.Add(new KeyValuePair<Node, string>(node, full)); }
        return found;
    }

    static IntPtr Devices(string id, bool unplugged) { const int Present = 2, AllClasses = 4; return SetupDiGetClassDevsW(IntPtr.Zero, IsBluetooth(id) ? "HID" : "USB", IntPtr.Zero, unplugged ? AllClasses : AllClasses | Present); }

    static List<string> Names(string id, bool unplugged) { var set = Devices(id, unplugged); try { return Find(set, id).Select(f => f.Value).ToList(); } finally { SetupDiDestroyDeviceInfoList(set); } }

    public static int Count(string id) { return Names(id, false).Count; }

    static void With(string id, Action<IntPtr, Node, string> work)
    {
        var set = Devices(id, false);
        try
        {
            var found = Find(set, id); if (found.Count == 0) throw new Exception("Windows does not see " + id + ". Check the cable"); if (found.Count != 1) throw new Exception("found " + found.Count + " devices, need exactly one");
            work(set, found[0].Key, found[0].Value);
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
    }

    static string Section(IntPtr set, ref Node node, ref Driver driver)
    {
        var b = Marshal.AllocHGlobal(8192); int n;
        try { Marshal.WriteInt32(b, 1584); SetupDiGetDriverInfoDetailW(set, ref node, ref driver, b, 8192, out n); return Marshal.PtrToStringUni(b + 32); } finally { Marshal.FreeHGlobal(b); }
    }

    static string Service(string instance) { using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + instance)) return k == null ? "" : (string)k.GetValue("Service", ""); }

    // A Bluetooth mouse is taken by leaving it without a driver, see Take.
    static bool Taken(string instance) { return IsBluetooth(instance) ? Service(instance) == "" : Service(instance).Equals("WINUSB", StringComparison.OrdinalIgnoreCase); }

    static void SetClass(IntPtr set, ref Node node, Guid cls) { var g = cls.ToString("B"); Check(SetupDiSetDeviceRegistryPropertyW(set, ref node, 8, g, (g.Length + 1) * 2), "device class"); }

    static void Choose(IntPtr set, ref Node node, string inf, string section, out Driver driver)
    {
        var p = new Install { Size = Marshal.SizeOf(typeof(Install)) }; Check(SetupDiGetDeviceInstallParamsW(set, ref node, ref p), "install params");
        p.Flags |= 0x10000; p.FlagsEx |= 0x800; p.DriverPath = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + @"\INF\" + inf;
        Check(SetupDiSetDeviceInstallParamsW(set, ref node, ref p), "single inf"); Check(SetupDiBuildDriverInfoList(set, ref node, 1), "driver list");
        driver = new Driver { Size = Marshal.SizeOf(typeof(Driver)) };
        for (int i = 0; SetupDiEnumDriverInfoW(set, ref node, 1, i, ref driver); i++) if (Section(set, ref node, ref driver).Equals(section, StringComparison.OrdinalIgnoreCase)) return;
        throw new Exception(section + " is not in " + inf);
    }

    static void Pnp(string arguments)
    {
        using (var p = Process.Start(new ProcessStartInfo(Environment.SystemDirectory + @"\pnputil.exe", arguments) { UseShellExecute = false, CreateNoWindow = true })) if (!p.WaitForExit(20000)) throw new TimeoutException("pnputil " + arguments);
    }

    static bool Wait(Func<bool> ready, int seconds) { for (int i = 0; i < seconds * 10; i++) { if (ready()) return true; Thread.Sleep(100); } return false; }

    // WinUSB takes the whole USB device. There is nothing like it for Bluetooth, so there Windows gets the mouse as a "HID-compliant device",
    // the way it treats a gamepad: no cursor moves, and any program may read the reports.
    public static void Take(string id)
    {
        string instance = null; var bluetooth = IsBluetooth(id);
        With(id, (set, node, name) =>
        {
            instance = name; var was = node.Class; SetClass(set, ref node, bluetooth ? HidClass : UsbClass);
            try { Driver d; bool reboot; if (bluetooth) Choose(set, ref node, "input.inf", "HID_Raw_Inst", out d); else Choose(set, ref node, "winusb.inf", "WINUSB", out d); Check(DiInstallDevice(IntPtr.Zero, set, ref node, ref d, 0, out reboot), "DiInstallDevice"); if (reboot) throw new Exception("Windows wants a reboot"); }
            catch { SetClass(set, ref node, was); throw; }
            if (bluetooth) return;
            var key = SetupDiOpenDevRegKey(set, ref node, 1, 0, 1, 0x2001f); if (key == (IntPtr)(-1)) key = SetupDiCreateDevRegKeyW(set, ref node, 1, 0, 1, IntPtr.Zero, null);
            using (var k = RegistryKey.FromHandle(new SafeRegistryHandle(key, true))) k.SetValue("DeviceInterfaceGUIDs", new[] { Door.ToString("B") }, RegistryValueKind.MultiString);
        });
        if (!bluetooth) Pnp("/restart-device \"" + instance + "\"");
        if (!Wait(() => Taken(instance) && Path(id) != null, 8)) throw new Exception("device did not open its door, service " + Service(instance));
    }

    // Windows remembers the driver of an unplugged device, so a keyboard pulled out of an open seat would come back dead.
    public static void Give(string id)
    {
        var taken = Names(id, true).Where(Taken).ToList(); if (taken.Count == 0) return;
        foreach (var instance in taken) Pnp("/remove-device \"" + instance + "\""); Pnp("/scan-devices");
        if (!Wait(() => !Names(id, true).Any(Taken) && Names(id, false).All(i => Service(i) != ""), 10)) throw new Exception("Windows did not take the device back, services: " + string.Join(", ", Names(id, true).Select(Service)));
    }

    static string Path(string id)
    {
        var door = IsBluetooth(id) ? HidDoor : Door; var set = SetupDiGetClassDevsW(ref door, null, IntPtr.Zero, 0x12); var o = new Opening { Size = Marshal.SizeOf(typeof(Opening)) }; var b = Marshal.AllocHGlobal(2048);
        try
        {
            for (int i = 0, n; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref door, i, ref o); i++)
            {
                Marshal.WriteInt32(b, 8); if (!SetupDiGetDeviceInterfaceDetailW(set, ref o, b, 2048, out n, IntPtr.Zero)) continue;
                var path = Marshal.PtrToStringUni(b + 4); if (Is(id, InstanceOf(path) ?? "")) return path;
            }
            return null;
        }
        finally { Marshal.FreeHGlobal(b); SetupDiDestroyDeviceInfoList(set); }
    }

    public static SafeFileHandle Open(string id)
    {
        var path = Path(id); if (path == null) throw new IOException("device is not here");
        var f = CreateFileW(path, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero); Check(!f.IsInvalid, "open"); return f;
    }

    public static SafeFileHandle OpenBluetooth(string id)
    {
        var path = Path(id); if (path == null) throw new IOException("device is not here");
        var f = CreateFileW(path, 0x80000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero); Check(!f.IsInvalid, "open"); return f;
    }
}
