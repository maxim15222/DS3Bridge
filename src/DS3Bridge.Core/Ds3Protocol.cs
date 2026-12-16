namespace DS3Bridge;

[Flags]
public enum Ds3Buttons
{
    None = 0,
    Select = 1 << 0,
    LeftStick = 1 << 1,
    RightStick = 1 << 2,
    Start = 1 << 3,
    Up = 1 << 4,
    Right = 1 << 5,
    Down = 1 << 6,
    Left = 1 << 7,
    L2 = 1 << 8,
    R2 = 1 << 9,
    L1 = 1 << 10,
    R1 = 1 << 11,
    Triangle = 1 << 12,
    Circle = 1 << 13,
    Cross = 1 << 14,
    Square = 1 << 15,
    Ps = 1 << 16,
}

public sealed record Ds3Input
{
    public byte ReportId { get; init; }
    public Ds3Buttons Buttons { get; init; }
    public byte LeftX { get; init; }
    public byte LeftY { get; init; }
    public byte RightX { get; init; }
    public byte RightY { get; init; }
    public byte LeftTrigger { get; init; }
    public byte RightTrigger { get; init; }
    public byte BatteryRaw { get; init; }
    public int BatteryPercent { get; init; }
    public bool IsCharging { get; init; }
    public byte[] Raw { get; init; } = Array.Empty<byte>();
    public DateTime TimestampUtc { get; init; } = DateTime.UtcNow;
    public bool IsBluetooth { get; init; }
}

public sealed record Ds3OutputState
{
    public byte LargeMotor { get; init; }
    public byte SmallMotor { get; init; }
    public byte LedMask { get; init; }
}

public static class Ds3Protocol
{
    // Payload after the 0xF4 feature report ID.
    public static readonly byte[] UsbEnablePayload = { 0x42, 0x0C, 0x00, 0x00 };
    public static readonly byte[] BtEnableCommand = { 0x53, 0xF4, 0x42, 0x03, 0x00, 0x00 };

    public const byte Led1 = 0x02;
    public const byte Led2 = 0x04;
    public const byte Led3 = 0x08;
    public const byte Led4 = 0x10;
    public const byte LedOff = 0x20;

    public static Ds3Input? TryParseInput(byte[] data, bool isBluetooth)
    {
        // Bluetooth raw PDO data is an HIDP DATA input transaction: [0xA1, reportId, ...].
        // USB input reports start directly with the report ID.
        byte[] report;
        if (isBluetooth)
        {
            if (data.Length < 2 || data[0] != 0xA1)
                return null;
            report = data[1..];
        }
        else
        {
            report = data;
        }

        if (report.Length < 10 || report[0] != 0x01)
            return null;

        // A known bogus BT report starts with 0xFF after the report ID.
        if (isBluetooth && report.Length > 1 && report[1] == 0xFF)
            return null;

        Ds3Buttons buttons = Ds3Buttons.None;
        byte b2 = report[2];
        if ((b2 & 0x01) != 0) buttons |= Ds3Buttons.Select;
        if ((b2 & 0x02) != 0) buttons |= Ds3Buttons.LeftStick;
        if ((b2 & 0x04) != 0) buttons |= Ds3Buttons.RightStick;
        if ((b2 & 0x08) != 0) buttons |= Ds3Buttons.Start;
        if ((b2 & 0x10) != 0) buttons |= Ds3Buttons.Up;
        if ((b2 & 0x20) != 0) buttons |= Ds3Buttons.Right;
        if ((b2 & 0x40) != 0) buttons |= Ds3Buttons.Down;
        if ((b2 & 0x80) != 0) buttons |= Ds3Buttons.Left;

        byte b3 = report[3];
        if ((b3 & 0x01) != 0) buttons |= Ds3Buttons.L2;
        if ((b3 & 0x02) != 0) buttons |= Ds3Buttons.R2;
        if ((b3 & 0x04) != 0) buttons |= Ds3Buttons.L1;
        if ((b3 & 0x08) != 0) buttons |= Ds3Buttons.R1;
        if ((b3 & 0x10) != 0) buttons |= Ds3Buttons.Triangle;
        if ((b3 & 0x20) != 0) buttons |= Ds3Buttons.Circle;
        if ((b3 & 0x40) != 0) buttons |= Ds3Buttons.Cross;
        if ((b3 & 0x80) != 0) buttons |= Ds3Buttons.Square;

        byte b4 = report[4];
        if ((b4 & 0x01) != 0) buttons |= Ds3Buttons.Ps;

        if (report.Length > 18)
        {
            if (report[18] > 0) buttons |= Ds3Buttons.L2;
            if (report[19] > 0) buttons |= Ds3Buttons.R2;
        }

        byte batteryRaw = report.Length > 30 ? report[30] : (byte)0;
        int batteryPercent;
        bool charging;
        if (batteryRaw >= 0xEE)
        {
            batteryPercent = 100;
            charging = (batteryRaw & 0x01) == 0;
        }
        else
        {
            // Same sixaxis_battery_capacity table as Linux hid-sony.
            int index = batteryRaw <= 5 ? batteryRaw : 5;
            batteryPercent = new[] { 0, 1, 25, 50, 75, 100 }[index];
            charging = false;
        }

        return new Ds3Input
        {
            ReportId = report[0],
            Buttons = buttons,
            LeftX = report[6],
            LeftY = report[7],
            RightX = report[8],
            RightY = report[9],
            LeftTrigger = report.Length > 18 ? report[18] : (byte)0,
            RightTrigger = report.Length > 19 ? report[19] : (byte)0,
            BatteryRaw = batteryRaw,
            BatteryPercent = batteryPercent,
            IsCharging = charging,
            Raw = report,
            IsBluetooth = isBluetooth,
        };
    }

    public static byte[] BuildUsbOutputReport(Ds3OutputState state)
    {
        var report = new byte[49];
        report[0] = 0x01;
        report[1] = 0x00;
        report[2] = 0x96; // small motor duration
        report[3] = (byte)(state.SmallMotor > 0 ? 0x01 : 0x00);
        report[4] = 0x96; // large motor duration
        report[5] = state.LargeMotor;
        report[10] = state.LedMask;
        WriteLedBlocks(report, 11);
        return report;
    }

    public static byte[] BuildBtOutputReport(Ds3OutputState state)
    {
        var report = new byte[50];
        report[0] = 0x52; // HIDP SET_REPORT | Output
        var usb = BuildUsbOutputReport(state);
        Array.Copy(usb, 0, report, 1, usb.Length);
        return report;
    }

    private static void WriteLedBlocks(byte[] report, int offset)
    {
        // Four identical static LED effect blocks: FF 00 01 00 01.
        for (int i = 0; i < 4; i++)
        {
            int p = offset + i * 5;
            report[p] = 0xFF;
            report[p + 1] = 0x00;
            report[p + 2] = 0x01;
            report[p + 3] = 0x00;
            report[p + 4] = 0x01;
        }
    }
}
