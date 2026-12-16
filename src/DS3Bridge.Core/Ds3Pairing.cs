namespace DS3Bridge;

public static class Ds3Pairing
{
    public sealed record PairingResult(bool Success, bool Changed, string Message);

    public static string ReadDeviceAddress(WinUsbDevice device)
    {
        var report = device.GetFeature(0xF2, 64);
        if (report.Length >= 10)
        {
            // Raw USB response: [0]=0xF2, [1]=0xFF, [2]=0xFF, [3]=0x00, [4..9]=device MAC
            return FormatMac(report.AsSpan(4, 6));
        }
        return "unknown";
    }

    public static PairingResult EnsurePairedToLocalRadio(WinUsbDevice device)
    {
        var radio = BluetoothRadio.GetFirstRadio();
        if (radio is null)
            return new PairingResult(false, false, "No active Bluetooth radio found; pairing skipped.");

        var hostBytes = NativeMethods.GetDisplayOrderBytes(radio.Address);
        var current = device.GetFeature(0xF5, 64);
        if (current.Length >= 8 && current.AsSpan(2, 6).SequenceEqual(hostBytes))
            return new PairingResult(true, false, $"Already paired to {radio.DisplayAddress} ({radio.Name}).");

        var payload = new byte[8];
        payload[0] = 0x01;
        payload[1] = 0x00;
        hostBytes.CopyTo(payload, 2);

        device.SetFeature(0xF5, payload);

        for (int attempt = 0; attempt < 10; attempt++)
        {
            Thread.Sleep(50);
            var verify = device.GetFeature(0xF5, 64);
            if (verify.Length >= 8 && verify.AsSpan(2, 6).SequenceEqual(hostBytes))
            {
                return new PairingResult(true, true,
                    $"Paired controller to {radio.DisplayAddress} ({radio.Name}).");
            }
        }

        var final = device.GetFeature(0xF5, 64);
        string actual = final.Length >= 8 ? FormatMac(final.AsSpan(2, 6)) : "?";
        return new PairingResult(false, false,
            $"Pairing verification failed. Controller still points to {actual}, expected {radio.DisplayAddress}.");
    }

    private static string FormatMac(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 6) return "unknown";
        return $"{bytes[0]:X2}:{bytes[1]:X2}:{bytes[2]:X2}:{bytes[3]:X2}:{bytes[4]:X2}:{bytes[5]:X2}";
    }
}
