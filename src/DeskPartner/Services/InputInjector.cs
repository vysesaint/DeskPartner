using System.Runtime.InteropServices;

namespace DeskPartner.Services;

public static class InputInjector
{
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, int data, UIntPtr extra);
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern short VkKeyScanW(char ch);
    [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint code, uint mapType);

    private const uint LEFTDOWN = 0x0002, LEFTUP = 0x0004;
    private const uint RIGHTDOWN = 0x0008, RIGHTUP = 0x0010;
    private const uint MIDDLEDOWN = 0x0020, MIDDLEUP = 0x0040;
    private const uint WHEEL = 0x0800;
    private const uint HWHEEL = 0x1000;
    private const uint KEYUP = 0x0002;
    private const uint EXTENDED = 0x0001;

    public static void MoveTo(int x, int y)
    {
        try { SetCursorPos(x, y); } catch { }
    }

    public static void MouseButton(string button, bool down)
    {
        uint flag = button switch
        {
            "right" => down ? RIGHTDOWN : RIGHTUP,
            "middle" => down ? MIDDLEDOWN : MIDDLEUP,
            _ => down ? LEFTDOWN : LEFTUP
        };
        mouse_event(flag, 0, 0, 0, UIntPtr.Zero);
    }

    public static void Wheel(int delta, bool horizontal = false)
    {
        mouse_event(horizontal ? HWHEEL : WHEEL, 0, 0, delta, UIntPtr.Zero);
    }

    public static void Key(int vk, bool down)
    {
        if (vk <= 0 || vk > 255) return;
        uint flags = down ? 0u : KEYUP;
        if (IsExtended(vk)) flags |= EXTENDED;
        byte scan = (byte)MapVirtualKey((uint)vk, 0);
        keybd_event((byte)vk, scan, flags, UIntPtr.Zero);
    }

    public static void TypeChar(char ch)
    {
        short s = VkKeyScanW(ch);
        byte vk = (byte)(s & 0xFF);
        bool shift = (s & 0x0100) != 0;
        if (shift) Key(0x10, true);
        Key(vk, true);
        Key(vk, false);
        if (shift) Key(0x10, false);
    }

    private static bool IsExtended(int vk) => vk switch
    {
        0x21 or 0x22 or 0x23 or 0x24 or 0x25 or 0x26 or 0x27 or 0x28 => true, // pgup/pgdn/end/home/arrows
        0x2D or 0x2E => true, // insert/delete
        0x90 or 0x6F => true, // numlock / numpad divide
        0xA3 or 0xA5 => true, // rctrl, ralt
        0x5B or 0x5C or 0x5D => true, // win keys, apps
        _ => false
    };
}
