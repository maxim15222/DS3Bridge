using System.ComponentModel;
using System.Runtime.InteropServices;

namespace DS3Bridge;

public sealed class WinUsbDevice : IDisposable
{
    private readonly Microsoft.Win32.SafeHandles.SafeFileHandle _file;
    private IntPtr _interface;
    private bool _disposed;

    public string Path { get; }
    public byte InPipeId { get; private set; }
    public byte OutPipeId { get; private set; }
    public ushort InPacketSize { get; private set; }
    public ushort OutPacketSize { get; private set; }
    public byte NumEndpoints { get; private set; }

    private WinUsbDevice(string path, Microsoft.Win32.SafeHandles.SafeFileHandle file, IntPtr iface)
    {
        Path = path;
        _file = file;
        _interface = iface;
    }

    public static List<string> EnumeratePaths()
        => SetupApiInterfaces.Enumerate(NativeMethods.GuidDeviceInterfaceDs3Bridge).Select(x => x.Path).ToList();

    public static WinUsbDevice Open(string path, uint openFlags = NativeMethods.FileFlagOverlapped | NativeMethods.FileAttributeNormal)
    {
        var file = NativeMethods.CreateFileW(
            path,
            NativeMethods.GenericRead | NativeMethods.GenericWrite,
            NativeMethods.FileShareRead | NativeMethods.FileShareWrite,
            IntPtr.Zero,
            NativeMethods.OpenExisting,
            openFlags,
            IntPtr.Zero);

        if (file.IsInvalid)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Unable to open WinUSB device");

        if (!NativeMethods.WinUsb_Initialize(file, out IntPtr iface))
        {
            int error = Marshal.GetLastWin32Error();
            file.Dispose();
            throw new Win32Exception(error, $"WinUsb_Initialize failed: {error} ({NativeMethods.GetWin32ErrorMessage(error)})");
        }

        var device = new WinUsbDevice(path, file, iface);
        try
        {
            device.QueryPipes();
            return device;
        }
        catch
        {
            device.Dispose();
            throw;
        }
    }

    private void QueryPipes()
    {
        if (!NativeMethods.WinUsb_QueryInterfaceSettings(_interface, 0, out var ifaceDesc))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "WinUsb_QueryInterfaceSettings failed");

        NumEndpoints = ifaceDesc.NumEndpoints;
        for (byte i = 0; i < ifaceDesc.NumEndpoints; i++)
        {
            if (!NativeMethods.WinUsb_QueryPipe(_interface, 0, i, out var pipe))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "WinUsb_QueryPipe failed");

            // USBD_PIPE_TYPE: 0 control, 1 isochronous, 2 bulk, 3 interrupt
            if (pipe.PipeType == 3)
            {
                if ((pipe.PipeId & 0x80) != 0)
                {
                    InPipeId = pipe.PipeId;
                    InPacketSize = pipe.MaximumPacketSize;
                }
                else
                {
                    OutPipeId = pipe.PipeId;
                    OutPacketSize = pipe.MaximumPacketSize;
                }
            }
        }

        if (InPipeId == 0)
            throw new InvalidOperationException("No interrupt IN pipe found on the WinUSB interface");
    }

    public void SetTransferTimeout(byte pipeId, uint milliseconds)
    {
        uint value = milliseconds;
        if (!NativeMethods.WinUsb_SetPipePolicy(
                _interface, pipeId, NativeMethods.PipeTransferTimeout, 4, ref value))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "WinUsb_SetPipePolicy failed");
    }

    public void SetAutoClearStall(byte pipeId)
    {
        uint value = 1;
        if (!NativeMethods.WinUsb_SetPipePolicy(
                _interface, pipeId, NativeMethods.AutoClearStall, 1, ref value))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "WinUsb_SetPipePolicy(AUTO_CLEAR_STALL) failed");
    }

    public byte[] ReadInput(int timeoutHitCount = 0)
    {
        var buffer = new byte[64];
        if (!NativeMethods.WinUsb_ReadPipe(
                _interface, InPipeId, buffer, (uint)buffer.Length, out uint read, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "WinUsb_ReadPipe failed");
        return buffer[..(int)read];
    }

    public bool TryReadInput(byte[] buffer, out int bytesRead)
    {
        bool ok = NativeMethods.WinUsb_ReadPipe(
            _interface, InPipeId, buffer, (uint)buffer.Length, out uint read, IntPtr.Zero);
        bytesRead = (int)read;
        return ok;
    }

    public void WriteOutput(byte[] report)
    {
        if (OutPipeId == 0)
            throw new InvalidOperationException("No interrupt OUT pipe available");

        if (!NativeMethods.WinUsb_WritePipe(
                _interface, OutPipeId, report, (uint)report.Length, out uint written, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "WinUsb_WritePipe failed");
    }

    public byte[] GetFeature(byte reportId, int length = 64)
    {
        var buffer = new byte[length];
        var setup = new NativeMethods.WinUsbSetupPacket
        {
            RequestType = 0xA1, // device-to-host, class, interface
            Request = 0x01,     // GET_REPORT
            Value = (ushort)(0x0300 | reportId),
            Index = 0,
            Length = (ushort)length,
        };

        if (!NativeMethods.WinUsb_ControlTransfer(
                _interface, setup, buffer, (uint)length, out uint transferred, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error(), $"WinUsb GET_REPORT 0x{reportId:X2} failed");

        return buffer[..(int)Math.Min(transferred, (uint)buffer.Length)];
    }

    public void SetFeature(byte reportId, byte[] payload)
    {
        var setup = new NativeMethods.WinUsbSetupPacket
        {
            RequestType = 0x21, // host-to-device, class, interface
            Request = 0x09,     // SET_REPORT
            Value = (ushort)(0x0300 | reportId),
            Index = 0,
            Length = (ushort)payload.Length,
        };

        if (!NativeMethods.WinUsb_ControlTransfer(
                _interface, setup, payload, (uint)payload.Length, out _, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error(), $"WinUsb SET_REPORT 0x{reportId:X2} failed");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_interface != IntPtr.Zero)
        {
            NativeMethods.WinUsb_Free(_interface);
            _interface = IntPtr.Zero;
        }
        _file.Dispose();
    }
}
