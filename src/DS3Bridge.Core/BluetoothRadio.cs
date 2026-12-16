using System.Runtime.InteropServices;

namespace DS3Bridge;

public sealed record BluetoothRadioSnapshot(string Name, NativeMethods.BluetoothAddress Address, string DisplayAddress);

public static class BluetoothRadio
{
    public static BluetoothRadioSnapshot? GetFirstRadio()
    {
        var findParams = new NativeMethods.BluetoothFindRadioParams
        {
            DwSize = (uint)Marshal.SizeOf<NativeMethods.BluetoothFindRadioParams>()
        };

        IntPtr find = NativeMethods.BluetoothFindFirstRadio(ref findParams, out IntPtr radio);
        if (find == IntPtr.Zero)
            return null;

        try
        {
            var info = new NativeMethods.BluetoothRadioInfo
            {
                DwSize = (uint)Marshal.SizeOf<NativeMethods.BluetoothRadioInfo>()
            };
            if (NativeMethods.BluetoothGetRadioInfo(radio, ref info) != 0)
                return null;

            return new BluetoothRadioSnapshot(
                info.Name ?? string.Empty,
                info.Address,
                NativeMethods.FormatBluetoothAddress(info.Address));
        }
        finally
        {
            if (radio != IntPtr.Zero) NativeMethods.CloseHandle(radio);
            NativeMethods.BluetoothFindRadioClose(find);
        }
    }
}
