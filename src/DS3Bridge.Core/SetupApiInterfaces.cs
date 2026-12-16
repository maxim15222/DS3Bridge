using System.Runtime.InteropServices;
using System.Text;

namespace DS3Bridge;

public sealed record DeviceInterface(string Path, string InstanceId);

public static class SetupApiInterfaces
{
    public static List<DeviceInterface> Enumerate(Guid interfaceClassGuid)
    {
        var result = new List<DeviceInterface>();
        IntPtr set = NativeMethods.SetupDiGetClassDevsW(
            ref interfaceClassGuid, IntPtr.Zero, IntPtr.Zero,
            NativeMethods.DigcfPresent | NativeMethods.DigcfDeviceInterface);

        if (set == IntPtr.Zero || set == new IntPtr(-1))
            return result;

        try
        {
            var iface = new NativeMethods.SpDeviceInterfaceData { CbSize = (uint)Marshal.SizeOf<NativeMethods.SpDeviceInterfaceData>() };
            for (uint index = 0; ; index++)
            {
                iface.CbSize = (uint)Marshal.SizeOf<NativeMethods.SpDeviceInterfaceData>();
                if (!NativeMethods.SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref interfaceClassGuid, index, ref iface))
                {
                    if (Marshal.GetLastWin32Error() == NativeMethods.ErrorNoMoreItems)
                        break;
                    break;
                }

                NativeMethods.SetupDiGetDeviceInterfaceDetailW(set, ref iface, IntPtr.Zero, 0, out uint required, IntPtr.Zero);
                if (required == 0)
                    continue;

                IntPtr detail = Marshal.AllocHGlobal((int)required);
                try
                {
                    // cbSize is 8 on x64, 6 on x86 (sizeof(SP_DEVICE_INTERFACE_DETAIL_DATA_W) with padding)
                    Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                    if (!NativeMethods.SetupDiGetDeviceInterfaceDetailW(set, ref iface, detail, required, out _, IntPtr.Zero))
                        continue;

                    // Despite the documented cbSize (6 on x86, 8 on x64), the device
                    // path string itself starts immediately after the DWORD cbSize:
                    // the setupapi headers pack this variable-length struct at 4 bytes.
                    string path = Marshal.PtrToStringUni(detail + 4) ?? string.Empty;
                    string instanceId = string.Empty;
                    try
                    {
                        var devInfo = new NativeMethods.SpDevInfoData { CbSize = (uint)Marshal.SizeOf<NativeMethods.SpDevInfoData>() };
                        // SetupDiGetDeviceInterfaceDetail does not return DEVINFO_DATA when passed IntPtr.Zero;
                        // parse the instance ID from the interface path if possible.
                        int idx = path.IndexOf("#", StringComparison.Ordinal);
                        if (idx >= 0)
                        {
                            instanceId = path.Substring(idx + 1);
                            int brace = instanceId.IndexOf("{", StringComparison.Ordinal);
                            if (brace > 0) instanceId = instanceId[..brace];
                        }
                    }
                    catch { }

                    result.Add(new DeviceInterface(path, instanceId));
                }
                finally
                {
                    Marshal.FreeHGlobal(detail);
                }
            }
        }
        finally
        {
            NativeMethods.SetupDiDestroyDeviceInfoList(set);
        }

        return result;
    }
}
