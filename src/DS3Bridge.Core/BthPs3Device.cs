using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DS3Bridge;

public sealed class BthPs3Device : IDisposable
{
    private readonly SafeFileHandle _handle;
    private bool _disposed;

    public string Path { get; }
    public string? ControllerAddress { get; }

    private BthPs3Device(string path, SafeFileHandle handle)
    {
        Path = path;
        _handle = handle;
        // BthPS3 interface paths conventionally end with the remote MAC.
        try
        {
            int amp = path.LastIndexOf('&');
            if (amp >= 0)
            {
                string candidate = path[(amp + 1)..];
                int brace = candidate.IndexOf('{');
                if (brace >= 0) candidate = candidate[..brace];
                if (candidate.Length == 12 && candidate.All(Uri.IsHexDigit))
                    ControllerAddress = candidate;
            }
        }
        catch { }
    }

    public static List<BthPs3Device> Enumerate()
    {
        var result = new List<BthPs3Device>();
        foreach (var iface in EnumerateInterfaces())
        {
            try
            {
                var h = NativeMethods.CreateFileW(
                    iface.Path,
                    NativeMethods.GenericRead | NativeMethods.GenericWrite,
                    NativeMethods.FileShareRead | NativeMethods.FileShareWrite,
                    IntPtr.Zero, NativeMethods.OpenExisting,
                    NativeMethods.FileFlagOverlapped | NativeMethods.FileAttributeNormal,
                    IntPtr.Zero);
                if (h.IsInvalid)
                    continue;
                result.Add(new BthPs3Device(iface.Path, h));
            }
            catch { }
        }
        return result;
    }

    public static List<string> EnumeratePaths()
        => EnumerateInterfaces().Select(x => x.Path).ToList();

    private static List<DeviceInterface> EnumerateInterfaces()
    {
        // BthPS3 3.2.x registers the raw PDO interface under the common BthPS3
        // interface GUID. Older builds used the SIXAXIS-specific GUID, so
        // accept both and keep only SIXAXIS child PDOs for the common GUID.
        var result = new List<DeviceInterface>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var iface in SetupApiInterfaces.Enumerate(NativeMethods.GuidDeviceInterfaceBthPs3))
        {
            if (IsSixaxisPath(iface.Path) && seen.Add(iface.Path))
                result.Add(iface);
        }

        foreach (var iface in SetupApiInterfaces.Enumerate(NativeMethods.GuidDeviceInterfaceBthPs3Sixaxis))
        {
            if (seen.Add(iface.Path))
                result.Add(iface);
        }

        return result;
    }

    private static bool IsSixaxisPath(string path)
        => path.Contains("BTHPS3BUS", StringComparison.OrdinalIgnoreCase)
           && path.Contains("VID_054C&PID_0268", StringComparison.OrdinalIgnoreCase);

    public byte[] Ioctl(byte[] input, int outputLength, uint code, int timeoutMs = 2000)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var output = new byte[Math.Max(outputLength, 1)];
        using var completed = new ManualResetEvent(false);
        unsafe
        {
            fixed (byte* inPtr = input)
            fixed (byte* outPtr = output)
            {
                var ov = new NativeOverlapped { EventHandle = completed.SafeWaitHandle.DangerousGetHandle() };
                bool ok = NativeMethods.DeviceIoControl(
                    _handle, code,
                    input.Length > 0 ? inPtr : null, input.Length,
                    outputLength > 0 ? outPtr : null, outputLength,
                    out _, &ov);
                if (!ok)
                {
                    int error = Marshal.GetLastWin32Error();
                    if (error != NativeMethods.ErrorIoPending)
                        throw new Win32Exception(error, $"DeviceIoControl(0x{code:X8}) failed");

                    if (!completed.WaitOne(timeoutMs))
                    {
                        NativeMethods.CancelIoEx(_handle, &ov);
                        NativeMethods.GetOverlappedResult(_handle, &ov, out _, true);
                        throw new TimeoutException($"DeviceIoControl(0x{code:X8}) timed out");
                    }
                }

                if (!NativeMethods.GetOverlappedResult(_handle, &ov, out uint transferred, false))
                {
                    int error = Marshal.GetLastWin32Error();
                    throw new Win32Exception(error, $"GetOverlappedResult(0x{code:X8}) failed");
                }

                return output[..(int)Math.Min(transferred, (uint)output.Length)];
            }
        }
    }

    public void SendControl(byte[] data) => Ioctl(data, 0, NativeMethods.IoctlBthps3HidControlWrite);
    public void SendInterrupt(byte[] data) => Ioctl(data, 0, NativeMethods.IoctlBthps3HidInterruptWrite);

    // BthPS3's PDO handler expects a BTH_ADDR (8 bytes) and ignores its value.
    public void DisconnectDevice()
        => Ioctl(new byte[8], 0, NativeMethods.IoctlBthDisconnectDevice);

    public byte[] ReadInterrupt(int timeoutMs = 2000)
        => Ioctl(Array.Empty<byte>(), 0x32, NativeMethods.IoctlBthps3HidInterruptRead, timeoutMs);

    public byte[] ReadControl(int timeoutMs = 200)
        => Ioctl(Array.Empty<byte>(), 64, NativeMethods.IoctlBthps3HidControlRead, timeoutMs);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _handle.Dispose();
    }
}
