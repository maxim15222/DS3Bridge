using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DS3Bridge;

public sealed record HidDeviceInfo(
    string Path,
    ushort VendorId,
    ushort ProductId,
    ushort VersionNumber,
    string ProductName,
    string Manufacturer,
    HidpInfo Caps);

public sealed record HidpInfo(
    ushort UsagePage,
    ushort Usage,
    ushort InputReportLength,
    ushort OutputReportLength,
    ushort FeatureReportLength);

public sealed class HidDevice : IDisposable
{
    private readonly SafeFileHandle _handle;
    private bool _disposed;

    public string Path { get; }
    public ushort VendorId { get; }
    public ushort ProductId { get; }
    public HidpInfo Caps { get; }

    private HidDevice(string path, SafeFileHandle handle, ushort vendorId, ushort productId, HidpInfo caps)
    {
        Path = path;
        _handle = handle;
        VendorId = vendorId;
        ProductId = productId;
        Caps = caps;
    }

    public static List<HidDeviceInfo> Enumerate(ushort? vendorId = null, ushort? productId = null)
    {
        var list = new List<HidDeviceInfo>();
        foreach (var iface in SetupApiInterfaces.Enumerate(NativeMethods.GuidDeviceInterfaceHid))
        {
            try
            {
                using var h = NativeMethods.CreateFileW(
                    iface.Path,
                    NativeMethods.GenericRead | NativeMethods.GenericWrite,
                    NativeMethods.FileShareRead | NativeMethods.FileShareWrite,
                    IntPtr.Zero, NativeMethods.OpenExisting, 0, IntPtr.Zero);

                if (h.IsInvalid)
                    continue;

                var attr = new NativeMethods.HiddAttributes { Size = (uint)Marshal.SizeOf<NativeMethods.HiddAttributes>() };
                if (!NativeMethods.HidD_GetAttributes(h, ref attr))
                    continue;

                if (vendorId is not null && attr.VendorId != vendorId) continue;
                if (productId is not null && attr.ProductId != productId) continue;

                var caps = ReadCaps(h);
                var product = ReadString(h, NativeMethods.HidD_GetProductString);
                var manufacturer = ReadString(h, NativeMethods.HidD_GetManufacturerString);

                list.Add(new HidDeviceInfo(
                    iface.Path,
                    attr.VendorId,
                    attr.ProductId,
                    attr.VersionNumber,
                    product,
                    manufacturer,
                    new HidpInfo(caps.UsagePage, caps.Usage, caps.InputReportByteLength, caps.OutputReportByteLength, caps.FeatureReportByteLength)));
            }
            catch
            {
                // Ignore individual inaccessible interfaces.
            }
        }

        return list;
    }

    public static HidDevice Open(string path)
    {
        var handle = NativeMethods.CreateFileW(
            path,
            NativeMethods.GenericRead | NativeMethods.GenericWrite,
            NativeMethods.FileShareRead | NativeMethods.FileShareWrite,
            IntPtr.Zero, NativeMethods.OpenExisting, NativeMethods.FileAttributeNormal, IntPtr.Zero);

        if (handle.IsInvalid)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Unable to open HID device");

        var attr = new NativeMethods.HiddAttributes { Size = (uint)Marshal.SizeOf<NativeMethods.HiddAttributes>() };
        if (!NativeMethods.HidD_GetAttributes(handle, ref attr))
        {
            int error = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw new Win32Exception(error, "HidD_GetAttributes failed");
        }

        var caps = ReadCaps(handle);
        return new HidDevice(path, handle, attr.VendorId, attr.ProductId,
            new HidpInfo(caps.UsagePage, caps.Usage,
                caps.InputReportByteLength, caps.OutputReportByteLength, caps.FeatureReportByteLength));
    }

    private static NativeMethods.HidpCaps ReadCaps(SafeFileHandle handle)
    {
        if (!NativeMethods.HidD_GetPreparsedData(handle, out IntPtr preparsed))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "HidD_GetPreparsedData failed");
        try
        {
            uint status = NativeMethods.HidP_GetCaps(preparsed, out var caps);
            // HIDP_STATUS_SUCCESS is 0x00110000 (an NTSTATUS severity/code pair),
            // not zero.
            if (status != 0x00110000)
                throw new Win32Exception((int)status, "HidP_GetCaps failed");
            return caps;
        }
        finally
        {
            NativeMethods.HidD_FreePreparsedData(preparsed);
        }
    }

    private static string ReadString(SafeFileHandle handle, Func<SafeFileHandle, char[], uint, bool> getter)
    {
        var buffer = new char[260];
        return getter(handle, buffer, (uint)(buffer.Length * sizeof(char)))
            ? new string(buffer, 0, Array.IndexOf(buffer, '\0') is int i and >= 0 ? i : buffer.Length).Trim()
            : string.Empty;
    }

    public bool TryGetFeature(byte reportId, int length, out byte[] report, out int error)
    {
        var buffer = new byte[length];
        buffer[0] = reportId;
        bool ok = NativeMethods.HidD_GetFeature(_handle, buffer, (uint)length);
        error = ok ? 0 : Marshal.GetLastWin32Error();
        report = buffer;
        return ok;
    }

    public byte[] GetFeature(byte reportId, int? length = null)
    {
        int len = length ?? Math.Max((int)Caps.FeatureReportLength, 1);
        if (!TryGetFeature(reportId, len, out var report, out int error))
            throw new Win32Exception(error, $"HidD_GetFeature(0x{reportId:X2}) failed");
        return report;
    }

    public bool TrySetFeature(byte reportId, byte[] payload, out int error, int? length = null)
    {
        int len = length ?? Math.Max(Caps.FeatureReportLength, payload.Length + 1);
        var buffer = new byte[len];
        buffer[0] = reportId;
        Array.Copy(payload, 0, buffer, 1, Math.Min(payload.Length, len - 1));
        bool ok = NativeMethods.HidD_SetFeature(_handle, buffer, (uint)len);
        error = ok ? 0 : Marshal.GetLastWin32Error();
        return ok;
    }

    public void SetFeature(byte reportId, byte[] payload, int? length = null)
    {
        if (!TrySetFeature(reportId, payload, out int error, length))
            throw new Win32Exception(error, $"HidD_SetFeature(0x{reportId:X2}) failed");
    }

    public bool TryWrite(byte[] report, out int error)
    {
        bool ok = NativeMethods.WriteFile(_handle, report, (uint)report.Length, out _, IntPtr.Zero);
        error = ok ? 0 : Marshal.GetLastWin32Error();
        if (ok) return true;

        // Some clones only have the control endpoint for output reports.
        ok = NativeMethods.HidD_SetOutputReport(_handle, report, (uint)report.Length);
        if (ok) { error = 0; return true; }
        return false;
    }

    public bool Write(byte[] report, out int error) => TryWrite(report, out error);

    public byte[] ReadInput(int timeoutMilliseconds = -1)
    {
        // A synchronous ReadFile cannot be canceled with a timeout, so callers that
        // need cancellation should close the handle (or run this on a worker thread).
        var buffer = new byte[Math.Max((int)Caps.InputReportLength, 64)];
        bool ok = NativeMethods.ReadFile(_handle, buffer, (uint)buffer.Length, out uint read, IntPtr.Zero);
        if (!ok)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "ReadFile(HID) failed");
        return read == buffer.Length ? buffer : buffer[..(int)read];
    }

    public bool TryReadInput(byte[] buffer, out int bytesRead)
    {
        bool ok = NativeMethods.ReadFile(_handle, buffer, (uint)buffer.Length, out uint read, IntPtr.Zero);
        bytesRead = (int)read;
        return ok;
    }

    public void SetNumInputBuffers(uint count) => NativeMethods.HidD_SetNumInputBuffers(_handle, count);

    public List<(ushort UsagePage, byte ReportId, ushort BitSize, ushort ReportCount, ushort Usage, ushort UsageMax)> GetValueCaps(NativeMethods.HidpReportType type)
    {
        if (!NativeMethods.HidD_GetPreparsedData(_handle, out IntPtr preparsed))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "HidD_GetPreparsedData failed");
        try
        {
            uint status = NativeMethods.HidP_GetCaps(preparsed, out var caps);
            if (status != 0x00110000)
                throw new Win32Exception((int)status, "HidP_GetCaps failed");

            ushort count = type switch
            {
                NativeMethods.HidpReportType.Input => caps.NumberInputValueCaps,
                NativeMethods.HidpReportType.Output => caps.NumberOutputValueCaps,
                _ => caps.NumberFeatureValueCaps,
            };

            var list = new List<(ushort, byte, ushort, ushort, ushort, ushort)>();
            if (count == 0) return list;
            var buffer = new NativeMethods.HidpValueCaps[count];
            ushort length = count;
            status = NativeMethods.HidP_GetValueCaps(type, buffer, ref length, preparsed);
            if (status != 0x00110000)
                throw new Win32Exception((int)status, "HidP_GetValueCaps failed");

            for (int i = 0; i < length; i++)
            {
                var c = buffer[i];
                ushort usage = c.IsRange != 0 ? c.UsageMin : c.UsageMin;
                ushort usageMax = c.IsRange != 0 ? c.UsageMax : c.UsageMin;
                list.Add((c.UsagePage, c.ReportId, c.BitSize, c.ReportCount, usage, usageMax));
            }
            return list;
        }
        finally
        {
            NativeMethods.HidD_FreePreparsedData(preparsed);
        }
    }

    public unsafe byte[] GetReportDescriptor()
    {
        var buffer = new byte[4096];
        fixed (byte* ptr = buffer)
        {
            // IOCTL_HID_GET_REPORT_DESCRIPTOR
            bool ok = NativeMethods.DeviceIoControl(
                _handle, 0x000B0000, null, 0, ptr, buffer.Length, out int transferred, null);
            if (!ok)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "IOCTL_HID_GET_REPORT_DESCRIPTOR failed");
            return buffer[..transferred];
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _handle.Dispose();
    }
}
