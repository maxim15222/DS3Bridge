using System.Runtime.InteropServices;

namespace DS3Bridge.App;

internal static class XInputApi
{
    public const ushort DPadUp = 0x0001;
    public const ushort DPadDown = 0x0002;
    public const ushort DPadLeft = 0x0004;
    public const ushort DPadRight = 0x0008;
    public const ushort Start = 0x0010;
    public const ushort Back = 0x0020;
    public const ushort LeftThumb = 0x0040;
    public const ushort RightThumb = 0x0080;
    public const ushort LeftShoulder = 0x0100;
    public const ushort RightShoulder = 0x0200;
    public const ushort A = 0x1000;
    public const ushort B = 0x2000;
    public const ushort X = 0x4000;
    public const ushort Y = 0x8000;

    [StructLayout(LayoutKind.Sequential)]
    public struct Gamepad
    {
        public ushort Buttons;
        public byte LeftTrigger;
        public byte RightTrigger;
        public short LeftX;
        public short LeftY;
        public short RightX;
        public short RightY;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct State
    {
        public uint PacketNumber;
        public Gamepad Gamepad;
    }

    private static int _useLegacy;

    public static bool TryGetState(uint index, out State state)
    {
        if (Volatile.Read(ref _useLegacy) == 0)
        {
            try
            {
                return XInputGetState(index, out state) == 0;
            }
            catch (DllNotFoundException)
            {
                Interlocked.Exchange(ref _useLegacy, 1);
            }
        }

        return XInputGetStateLegacy(index, out state) == 0;
    }

    [DllImport("xinput1_4.dll")]
    private static extern uint XInputGetState(uint dwUserIndex, out State pState);

    [DllImport("xinput1_3.dll")]
    private static extern uint XInputGetStateLegacy(uint dwUserIndex, out State pState);
}
