using System;
using System.Collections.Generic;
using System.Linq;

// Run tests\input.cmd without installing the service or connecting a keyboard.
static class InputTests
{
    static void Check(Layout layout, HashSet<uint> pressed, byte[] report, params uint[] expected)
    {
        if (!layout.Decode(report, pressed, new Dictionary<uint, int>()) || !pressed.SetEquals(expected))
            throw new Exception(string.Format("Report {0} expected [{1}], got [{2}]", BitConverter.ToString(report),
                string.Join(", ", expected.Select(u => u.ToString("X"))), string.Join(", ", pressed.Select(u => u.ToString("X")))));
    }

    static void AlloyFps()
    {
        // HyperX Alloy FPS (0951:16B7), report 9. Eight modifiers, 104 key bits and one padding byte.
        var layout = new Layout(new byte[] {
            0x05, 0x01, 0x09, 0x06, 0xa1, 0x01, 0x85, 0x09, 0x95, 0x70, 0x75, 0x01, 0x15, 0x00, 0x25, 0x01,
            0x05, 0x07, 0x19, 0xe0, 0x29, 0xe7, 0x19, 0x00, 0x29, 0x67, 0x81, 0x02, 0x95, 0x08, 0x75, 0x01, 0x81, 0x01, 0xc0
        });
        var pressed = new HashSet<uint>();
        var report = new byte[16]; report[0] = 9;
        report[5] = 0x04; // W
        Check(layout, pressed, report, 0x7001a);
        report[1] = 0x03; report[2] = 0x90; report[4] = 0x40; // Add left Ctrl, left Shift, A, D and S.
        Check(layout, pressed, report, 0x700e0, 0x700e1, 0x7001a, 0x70004, 0x70007, 0x70016);
        report[1] = report[2] = report[4] = 0;
        Check(layout, pressed, report, 0x7001a);
        report[5] = 0;
        Check(layout, pressed, report);

        for (int bit = 0; bit < 112; bit++)
        {
            int index = 1 + bit / 8;
            report[index] = (byte)(1 << (bit % 8));
            Check(layout, pressed, report, (uint)(bit < 8 ? 0x700e0 + bit : 0x70000 + bit - 8));
            report[index] = 0;
            Check(layout, pressed, report);
        }
    }

    static void OtherLayouts()
    {
        var pressed = new HashSet<uint>();
        // An explicit usage, a range, then another explicit usage in one input.
        var mixed = new Layout(new byte[] { 5, 7, 9, 0xe1, 0x19, 4, 0x29, 5, 9, 0x2c, 0x75, 1, 0x95, 4, 0x81, 2 });
        Check(mixed, pressed, new byte[] { 0x05 }, 0x700e1, 0x70005);
        Check(mixed, pressed, new byte[] { 0x0a }, 0x70004, 0x7002c);
        Check(mixed, pressed, new byte[] { 0 });

        // A conventional modifier bitmap, reserved byte and six-key array.
        var six = new Layout(new byte[] {
            5, 7, 0x19, 0xe0, 0x29, 0xe7, 0x75, 1, 0x95, 8, 0x81, 2, 0x75, 8, 0x95, 1, 0x81, 1,
            0x19, 0, 0x29, 0x67, 0x95, 6, 0x81, 0
        });
        Check(six, pressed, new byte[] { 2, 0, 0x1a, 4, 0, 0, 0, 0 }, 0x700e1, 0x7001a, 0x70004);
        Check(six, pressed, new byte[8]);

        // The mouse interface of a HyperX Alloy Core RGB (03F0:0391): three buttons declared, five sent.
        var side = new Layout(new byte[] { 5, 9, 0x19, 1, 0x29, 3, 0x15, 0, 0x25, 1, 0x95, 5, 0x75, 1, 0x81, 2 });
        Check(side, pressed, new byte[] { 0x1c }, 0x90003, 0x90004, 0x90005);
        Check(side, pressed, new byte[] { 0 });

        // Mouse button usages must not carry over to the next input (relative X and Y).
        var mouse = new Layout(new byte[] {
            5, 9, 0x19, 1, 0x29, 8, 0x75, 1, 0x95, 8, 0x81, 2,
            5, 1, 9, 0x30, 9, 0x31, 0x15, 0x81, 0x75, 8, 0x95, 2, 0x81, 6
        });
        var axes = new Dictionary<uint, int>();
        if (!mouse.Decode(new byte[] { 5, 12, 0xfe }, pressed, axes) ||
            !pressed.SetEquals(new uint[] { 0x90001, 0x90003 }) || axes[0x10030] != 12 || axes[0x10031] != -2)
            throw new Exception("Mouse buttons or axes decoded incorrectly.");
    }

    static void LogitechReceiver()
    {
        // The mouse behind a Logitech USB receiver, report 2, as in Linux hid-logitech-dj.c. X and Y take 12 bits each.
        var mouse = new Layout(new byte[] {
            0x05, 0x01, 0x09, 0x02, 0xa1, 0x01, 0x85, 0x02, 0x09, 0x01, 0xa1, 0x00, 0x05, 0x09, 0x19, 0x01, 0x29, 0x10, 0x15, 0x00, 0x25, 0x01, 0x95, 0x10, 0x75, 0x01, 0x81, 0x02,
            0x05, 0x01, 0x16, 0x01, 0xf8, 0x26, 0xff, 0x07, 0x75, 0x0c, 0x95, 0x02, 0x09, 0x30, 0x09, 0x31, 0x81, 0x06, 0x15, 0x81, 0x25, 0x7f, 0x75, 0x08, 0x95, 0x01, 0x09, 0x38, 0x81, 0x06,
            0x05, 0x0c, 0x0a, 0x38, 0x02, 0x95, 0x01, 0x81, 0x06, 0xc0, 0xc0
        });
        var pressed = new HashSet<uint>(); var axes = new Dictionary<uint, int>();
        // Left and middle button, X +300, Y -2, one step of the wheel down.
        if (!mouse.Decode(new byte[] { 2, 5, 0, 0x2c, 0xe1, 0xff, 0xff, 0 }, pressed, axes) ||
            !pressed.SetEquals(new uint[] { 0x90001, 0x90003 }) || axes[0x10030] != 300 || axes[0x10031] != -2 || axes[0x10038] != -1 || axes[0xc0238] != 0)
            throw new Exception("Logitech receiver: " + string.Join(", ", pressed.Select(u => u.ToString("X"))) + "; " + string.Join(", ", axes.Select(a => a.Key.ToString("X") + "=" + a.Value)));
        if (mouse.Decode(new byte[] { 0x10, 1, 0x41, 4, 0, 0, 0 }, pressed, axes)) throw new Exception("A Logitech service message was taken for the mouse.");
        Check(mouse, pressed, new byte[] { 2, 0, 0, 0, 0, 0, 0, 0 });
    }

    static void Same(object expected, object got) { if (!Equals(expected, got)) throw new Exception("Expected " + (expected ?? "null") + ", got " + (got ?? "null")); }

    static void Names()
    {
        const string Pebble = @"HID\{00001812-0000-1000-8000-00805F9B34FB}_DEV_VID&02046D_PID&B021_REV&0007_AABBCCDDEEFF&COL01\9&1A2B3C4D&0&0000";
        const string Mouse = "#{378de44c-56ef-11d1-bc8c-00a0c91405dd}";
        Same(Pebble, UsbDevice.BluetoothId(@"\\?\" + Pebble.Replace('\\', '#') + Mouse));
        Same(null, UsbDevice.BluetoothId(@"\\?\HID#VID_046D&PID_C534&MI_01&Col01#8&1&0&0000" + Mouse)); Same(null, UsbDevice.BluetoothId(@"\\?\ACPI#PNP0F13#4&1&0" + Mouse)); Same(null, UsbDevice.BluetoothId(""));
        Same(true, UsbDevice.IsBluetooth(Pebble)); Same(false, UsbDevice.IsBluetooth("046D:C534"));
        Same(true, UsbDevice.Is(Pebble, Pebble.ToLowerInvariant())); Same(false, UsbDevice.Is(Pebble, Pebble.Replace("COL01", "COL02")));

        const string First = @"USB\VID_046D&PID_C534\5&1&0&3", Second = @"USB\VID_046D&PID_C534\5&1&0&4", Face = @"USB\VID_046D&PID_C534&MI_01\6&1&0&0001";
        Same(true, UsbDevice.Is("046d:c534", First)); Same(true, UsbDevice.Is("046D:C534", Second)); Same(false, UsbDevice.Is("046D:C534", Face));
        Same(true, UsbDevice.Is("046D:C534@5&1&0&3", First)); Same(false, UsbDevice.Is("046D:C534@5&1&0&3", Second)); Same(false, UsbDevice.Is("046D:C52F", First));
    }

    static void Signs()
    {
        Same(-1, HidMouse.Signed(0xfff, 12, -2047)); Same(5, HidMouse.Signed(5, 12, -2047)); Same(-32768, HidMouse.Signed(0x8000, 16, -32768)); Same(255, HidMouse.Signed(255, 8, 0)); Same(-1, HidMouse.Signed(0xffffffff, 32, -5));
    }

    static int Main()
    {
        try { AlloyFps(); OtherLayouts(); LogitechReceiver(); Names(); Signs(); Console.WriteLine("HID input tests passed."); return 0; }
        catch (Exception e) { Console.Error.WriteLine(e.Message); return 1; }
    }
}
