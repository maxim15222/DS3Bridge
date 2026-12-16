using System.Runtime.InteropServices;

namespace DS3Bridge;

/// <summary>
/// BthPS3 identifies incoming SIXAXIS connections by the remote name stored in
/// the Windows Bluetooth device cache. On some clones Windows has not resolved
/// the name yet when BthPS3 receives the L2CAP connection, so the device is
/// dropped. This helper watches for the transient cache record and seeds it
/// with a supported name before BthPS3 performs its lookup.
/// </summary>
public sealed class BluetoothNameHelper : IDisposable
{
    private const string DesiredName = "PS3 GamePad";
    private static readonly int SearchParamsSize = Marshal.SizeOf<BluetoothDeviceSearchParams>();
    private static readonly int DeviceInfoSize = Marshal.SizeOf<BluetoothDeviceInfo>();

    private readonly Action<string>? _log;
    private readonly Thread _thread;
    private readonly AutoResetEvent _resumeEvent = new(false);
    private volatile string? _targetMac;
    private volatile bool _stopping;
    private volatile bool _connected;
    private DateTime _lastErrorLog = DateTime.MinValue;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct BluetoothDeviceInfo
    {
        public uint DwSize;
        public BluetoothAddress Address;
        public uint ClassOfDevice;
        [MarshalAs(UnmanagedType.Bool)] public bool Connected;
        [MarshalAs(UnmanagedType.Bool)] public bool Remembered;
        [MarshalAs(UnmanagedType.Bool)] public bool Authenticated;
        public SystemTime LastSeen;
        public SystemTime LastUsed;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)] public string Name;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BluetoothDeviceSearchParams
    {
        public uint DwSize;
        [MarshalAs(UnmanagedType.Bool)] public bool ReturnAuthenticated;
        [MarshalAs(UnmanagedType.Bool)] public bool ReturnRemembered;
        [MarshalAs(UnmanagedType.Bool)] public bool ReturnUnknown;
        [MarshalAs(UnmanagedType.Bool)] public bool ReturnConnected;
        [MarshalAs(UnmanagedType.Bool)] public bool IssueInquiry;
        public byte TimeoutMultiplier;
        public IntPtr Radio;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct BluetoothAddress
    {
        [FieldOffset(0)] public ulong Value;
        [FieldOffset(0)] public byte B0;
        [FieldOffset(1)] public byte B1;
        [FieldOffset(2)] public byte B2;
        [FieldOffset(3)] public byte B3;
        [FieldOffset(4)] public byte B4;
        [FieldOffset(5)] public byte B5;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemTime
    {
        public ushort Year;
        public ushort Month;
        public ushort DayOfWeek;
        public ushort Day;
        public ushort Hour;
        public ushort Minute;
        public ushort Second;
        public ushort Milliseconds;
    }

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern IntPtr BluetoothFindFirstDevice(
        ref BluetoothDeviceSearchParams searchParams, ref BluetoothDeviceInfo deviceInfo);

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern bool BluetoothFindNextDevice(
        IntPtr find, ref BluetoothDeviceInfo deviceInfo);

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern bool BluetoothFindDeviceClose(IntPtr find);

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern uint BluetoothUpdateDeviceRecord(ref BluetoothDeviceInfo deviceInfo);

    public BluetoothNameHelper(Action<string>? log = null)
    {
        _log = log;
        _thread = new Thread(Loop)
        {
            IsBackground = true,
            Name = "DS3Bridge BT name helper",
            Priority = ThreadPriority.Normal,
        };
    }

    public void Start()
    {
        if (!_thread.IsAlive)
        {
            _stopping = false;
            _thread.Start();
        }
    }

    public void SetTargetAddress(string? address)
    {
        string? normalized = Normalize(address);
        if (string.Equals(normalized, _targetMac, StringComparison.Ordinal))
            return;

        _targetMac = normalized;
        if (normalized is not null)
            _log?.Invoke($"Bluetooth name helper: watching {normalized}");
    }

    public void SetConnected(bool connected)
    {
        _connected = connected;
        if (!connected)
            _resumeEvent.Set();
    }

    public static string? Normalize(string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
            return null;

        string compact = address.Replace(":", "").Replace("-", "").Trim().ToUpperInvariant();
        if (compact.Length != 12 || !compact.All(Uri.IsHexDigit))
            return null;

        return string.Join(":", Enumerable.Range(0, 6).Select(i => compact.Substring(i * 2, 2)));
    }

    private void Loop()
    {
        while (!_stopping)
        {
            try
            {
                if (_connected)
                {
                    _resumeEvent.WaitOne();
                    continue;
                }

                string? target = _targetMac;
                if (target is not null)
                    Scan(target);
            }
            catch (Exception ex)
            {
                if ((DateTime.UtcNow - _lastErrorLog).TotalSeconds >= 5)
                {
                    _lastErrorLog = DateTime.UtcNow;
                    _log?.Invoke($"Bluetooth name helper: {ex.Message}");
                }
            }

            Thread.Sleep(20);
        }
    }

    private void Scan(string targetMac)
    {
        var search = new BluetoothDeviceSearchParams
        {
            DwSize = (uint)SearchParamsSize,
            ReturnAuthenticated = true,
            ReturnRemembered = true,
            ReturnUnknown = true,
            ReturnConnected = true,
            IssueInquiry = false,
            TimeoutMultiplier = 4,
        };
        var info = new BluetoothDeviceInfo { DwSize = (uint)DeviceInfoSize };
        IntPtr find = BluetoothFindFirstDevice(ref search, ref info);
        if (find == IntPtr.Zero)
            return;

        try
        {
            while (true)
            {
                if (FormatMac(info.Address).Equals(targetMac, StringComparison.OrdinalIgnoreCase))
                {
                    if (!string.Equals(info.Name, DesiredName, StringComparison.Ordinal))
                    {
                        string oldName = info.Name;
                        info.DwSize = (uint)DeviceInfoSize;
                        info.Name = DesiredName;
                        uint result = BluetoothUpdateDeviceRecord(ref info);
                        _log?.Invoke(
                            $"Bluetooth name helper: '{oldName}' -> '{DesiredName}' for {targetMac}" +
                            (result == 0 ? string.Empty : $" (result {result})"));
                    }
                    return;
                }

                info.DwSize = (uint)DeviceInfoSize;
                if (!BluetoothFindNextDevice(find, ref info))
                    return;
            }
        }
        finally
        {
            BluetoothFindDeviceClose(find);
        }
    }

    private static string FormatMac(BluetoothAddress address)
        => $"{address.B5:X2}:{address.B4:X2}:{address.B3:X2}:{address.B2:X2}:{address.B1:X2}:{address.B0:X2}";

    public void Dispose()
    {
        _stopping = true;
        _resumeEvent.Set();
        try { _thread.Join(1000); } catch { }
        _resumeEvent.Dispose();
    }
}
