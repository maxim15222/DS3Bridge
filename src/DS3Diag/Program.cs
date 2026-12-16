using DS3Bridge;

internal static class Program
{
    private static int Main(string[] args)
    {
        string command = args.Length > 0 ? args[0].ToLowerInvariant() : "list";

        try
        {
            return command switch
            {
                "list" => List(),
                "usb" => Usb(args),
                "winusb" => WinUsb(args),
                "bt" => Bt(args),
                "watch" => Watch(args),
                "pair" => Pair(args),
                "adapter" => Adapter(),
                _ => Usage(),
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"ERROR: {ex.GetType().Name}: {ex.Message}");
            return 1;
        }
    }

    private static int Usage()
    {
        Console.WriteLine("DS3Diag commands:");
        Console.WriteLine("  list                 — show DS3 HID, BthPS3 interfaces, Bluetooth radio");
        Console.WriteLine("  usb [--seconds N]     — inspect the USB DS3 and read reports");
        Console.WriteLine("  winusb [--seconds N]  — inspect the WinUSB-bound DS3 and read reports");
        Console.WriteLine("  bt  [--seconds N]     — open a BthPS3 SIXAXIS PDO, enable and read reports");
        Console.WriteLine("  watch [--seconds N]   — log BthPS3 SIXAXIS interface availability");
        Console.WriteLine("  pair                  — write this PC's Bluetooth address into the DS3 over USB");
        Console.WriteLine("  adapter               — show the active Bluetooth radio address");
        return 0;
    }

    private static int List()
    {
        Console.WriteLine("=== HID interfaces (SetupAPI) ===");
        var hidInterfaces = SetupApiInterfaces.Enumerate(NativeMethods.GuidDeviceInterfaceHid);
        Console.WriteLine($"  count: {hidInterfaces.Count}");
        foreach (var iface in hidInterfaces)
            Console.WriteLine($"  {iface.Path}");

        Console.WriteLine("=== USB HID devices (VID 054C, PID 0268) ===");
        foreach (var d in HidDevice.Enumerate(0x054C, 0x0268))
        {
            Console.WriteLine($"path: {d.Path}");
            Console.WriteLine($"  product: '{d.ProductName}' manufacturer: '{d.Manufacturer}'");
            Console.WriteLine($"  input={d.Caps.InputReportLength} output={d.Caps.OutputReportLength} feature={d.Caps.FeatureReportLength} usagePage=0x{d.Caps.UsagePage:X4}");
        }

        Console.WriteLine("=== BthPS3 SIXAXIS interfaces ===");
        var paths = BthPs3Device.EnumeratePaths();
        if (paths.Count == 0) Console.WriteLine("  (none)");
        foreach (var path in paths) Console.WriteLine($"  {path}");

        Console.WriteLine("=== WinUSB DS3Bridge interfaces ===");
        var winusbPaths = WinUsbDevice.EnumeratePaths();
        if (winusbPaths.Count == 0) Console.WriteLine("  (none)");
        foreach (var path in winusbPaths) Console.WriteLine($"  {path}");

        Console.WriteLine("=== USB device interfaces (DS3) ===");
        foreach (var iface in SetupApiInterfaces.Enumerate(NativeMethods.GuidDeviceInterfaceUsbDevice)
                     .Where(x => x.Path.Contains("vid_054c&pid_0268", StringComparison.OrdinalIgnoreCase)))
            Console.WriteLine($"  {iface.Path}");

        var radio = BluetoothRadio.GetFirstRadio();
        Console.WriteLine("=== Bluetooth radio ===");
        Console.WriteLine(radio is null ? "  (none)" : $"  {radio.Name}  {radio.DisplayAddress}");
        return 0;
    }

    private static int Adapter()
    {
        var radio = BluetoothRadio.GetFirstRadio();
        if (radio is null)
        {
            Console.WriteLine("No active Bluetooth radio found.");
            return 1;
        }

        Console.WriteLine("name:    " + radio.Name);
        Console.WriteLine("address: " + radio.DisplayAddress);
        Console.WriteLine("bytes (display order): " + string.Join(' ', NativeMethods.GetDisplayOrderBytes(radio.Address).Select(b => $"{b:X2}")));
        return 0;
    }

    private static int Usb(string[] args)
    {
        int seconds = GetSeconds(args, 5);
        bool dumpAll = args.Contains("--all", StringComparer.OrdinalIgnoreCase);

        var devices = HidDevice.Enumerate(0x054C, 0x0268);
        if (devices.Count == 0)
        {
            Console.WriteLine("No USB HID device 054C:0268 found.");
            return 2;
        }

        foreach (var info in devices)
        {
            Console.WriteLine($"device: {info.ProductName} | {info.Manufacturer}");
            Console.WriteLine($"path: {info.Path}");
            Console.WriteLine($"caps: in={info.Caps.InputReportLength} out={info.Caps.OutputReportLength} feature={info.Caps.FeatureReportLength} usage=0x{info.Caps.Usage:X4}/0x{info.Caps.UsagePage:X4}");
        }

        using var dev = HidDevice.Open(devices[0].Path);
        dev.SetNumInputBuffers(64);

        try
        {
            var descriptor = dev.GetReportDescriptor();
            Console.WriteLine($"--- HID report descriptor ({descriptor.Length} bytes) ---");
            Console.WriteLine(Hex(descriptor));
        }
        catch (Exception ex)
        {
            Console.WriteLine($"report descriptor read failed: {ex.Message}");
        }

        foreach (var type in new[] { NativeMethods.HidpReportType.Feature, NativeMethods.HidpReportType.Output })
        {
            Console.WriteLine($"--- {type} value caps ---");
            foreach (var c in dev.GetValueCaps(type))
                Console.WriteLine($"  reportId=0x{c.ReportId:X2} usagePage=0x{c.UsagePage:X4} usage=0x{c.Usage:X4}..0x{c.UsageMax:X4} bitSize={c.BitSize} count={c.ReportCount}");
        }

        ReadFeatures(dev);

        Console.WriteLine("--- sending USB enable feature 0xF4 = 42 0C 00 00 ---");
        TrySetFeatureVariants(dev, 0xF4, new byte[] { 0x42, 0x0C, 0x00, 0x00 });

        Console.WriteLine($"--- reading input for {seconds}s (press buttons/sticks now) ---");
        ReadInputFor(dev, seconds, dumpAll);
        return 0;
    }

    private static int WinUsb(string[] args)
    {
        int seconds = GetSeconds(args, 5);
        bool dumpAll = args.Contains("--all", StringComparer.OrdinalIgnoreCase);

        var paths = WinUsbDevice.EnumeratePaths();
        if (paths.Count == 0)
        {
            Console.WriteLine("No WinUSB DS3Bridge interface found. Is the WinUSB package bound to the controller?");
            return 2;
        }

        foreach (var path in paths) Console.WriteLine($"path: {path}");

        using var dev = WinUsbDevice.Open(paths[0]);
        Console.WriteLine($"pipes: in=0x{dev.InPipeId:X2} ({dev.InPacketSize}) out=0x{dev.OutPipeId:X2} ({dev.OutPacketSize}) endpoints={dev.NumEndpoints}");
        dev.SetTransferTimeout(dev.InPipeId, 100);
        if (dev.OutPipeId != 0) dev.SetTransferTimeout(dev.OutPipeId, 1000);

        Console.WriteLine("--- feature reports (raw USB control) ---");
        foreach (byte id in new byte[] { 0xF2, 0xF5, 0x01, 0x02 })
        {
            try
            {
                var data = dev.GetFeature(id, 64);
                Console.WriteLine($"feature 0x{id:X2}: OK ({data.Length}) {Hex(data)}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"feature 0x{id:X2}: FAIL {ex.Message}");
            }
        }

        try
        {
            Console.WriteLine("--- SET_REPORT feature 0xF4 = 42 0C 00 00 ---");
            dev.SetFeature(0xF4, new byte[] { 0x42, 0x0C, 0x00, 0x00 });
            Console.WriteLine("  OK");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  FAIL {ex.Message}");
        }

        Console.WriteLine($"--- reading input for {seconds}s ---");
        var reader = new Thread(() =>
        {
            var buffer = new byte[64];
            int count = 0;
            while (true)
            {
                try
                {
                    if (!dev.TryReadInput(buffer, out int n))
                    {
                        int err = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
                        if (err == 121 || err == 1460) continue; // timeout, no data yet
                        Console.WriteLine($"WinUSB read failed: {err} ({NativeMethods.GetWin32ErrorMessage(err)})");
                        return;
                    }

                    count++;
                    var report = buffer[..n];
                    var input = Ds3Protocol.TryParseInput(report, isBluetooth: false);
                    if (count <= 5 || dumpAll)
                        Console.WriteLine($"WinUSB raw #{count} ({n}): {Hex(report)}");
                    if (input is not null)
                        Console.WriteLine($"WinUSB parsed #{count}: {input.Buttons} LX={input.LeftX} LY={input.LeftY} RX={input.RightX} RY={input.RightY} L2={input.LeftTrigger} R2={input.RightTrigger}");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"WinUSB reader stopped: {ex.Message}");
                    return;
                }
            }
        })
        { IsBackground = true, Name = "WinUSB reader", Priority = ThreadPriority.Highest };
        reader.Start();

        Thread.Sleep(seconds * 1000);
        Console.WriteLine("--- done ---");
        return 0;
    }

    private static int Bt(string[] args)
    {
        int seconds = GetSeconds(args, 5);
        bool dumpAll = args.Contains("--all", StringComparer.OrdinalIgnoreCase);

        var devices = BthPs3Device.Enumerate();
        if (devices.Count == 0)
        {
            Console.WriteLine("No BthPS3 SIXAXIS interface found. Is the controller connected over Bluetooth and BthPS3 installed?");
            return 2;
        }

        using var dev = devices[0];
        Console.WriteLine($"BthPS3 device: {dev.Path}");
        Console.WriteLine($"controller address: {dev.ControllerAddress ?? "(unknown)"}");

        Console.WriteLine("--- sending BT enable command 53 F4 42 03 00 00 ---");
        dev.SendControl(Ds3Protocol.BtEnableCommand);
        Console.WriteLine("  control write OK");

        var reader = new Thread(() => BtReadLoop(dev, dumpAll))
        {
            IsBackground = true,
            Name = "BthPS3 interrupt reader",
            Priority = ThreadPriority.Highest,
        };
        reader.Start();

        var controlDrain = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    var data = dev.ReadControl(500);
                    if (data.Length > 0)
                        Console.WriteLine($"BT control response ({data.Length}): {Hex(data)}");
                }
                catch (TimeoutException) { }
                catch (Exception ex)
                {
                    Console.WriteLine($"BT control reader stopped: {ex.Message}");
                    return;
                }
            }
        })
        { IsBackground = true, Name = "BthPS3 control drain" };
        controlDrain.Start();

        Thread.Sleep(seconds * 1000);
        Console.WriteLine("--- done ---");
        return 0;
    }

    private static void BtReadLoop(BthPs3Device dev, bool dumpAll)
    {
        int count = 0;
        try
        {
            while (true)
            {
                var data = dev.ReadInterrupt(3000);
                count++;
                var input = Ds3Protocol.TryParseInput(data, isBluetooth: true);
                if (count <= 5 || dumpAll)
                    Console.WriteLine($"BT raw #{count} ({data.Length}): {Hex(data)}");
                if (input is not null)
                    Console.WriteLine($"BT parsed #{count}: {input.Buttons} LX={input.LeftX} LY={input.LeftY} RX={input.RightX} RY={input.RightY} L2={input.LeftTrigger} R2={input.RightTrigger}");
                else
                    Console.WriteLine($"BT unparsed #{count}: {Hex(data)}");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"BT interrupt reader stopped after {count} reports: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static int Watch(string[] args)
    {
        int seconds = GetSeconds(args, 120);
        int intervalMs = 250;
        int intervalIndex = Array.FindIndex(
            args, a => a.Equals("--interval-ms", StringComparison.OrdinalIgnoreCase));
        if (intervalIndex >= 0 && intervalIndex + 1 < args.Length &&
            int.TryParse(args[intervalIndex + 1], out int interval) && interval > 0)
            intervalMs = interval;

        DateTime end = DateTime.UtcNow.AddSeconds(seconds);
        DateTime nextHeartbeat = DateTime.MinValue;
        int lastCount = -1;
        string lastSignature = string.Empty;

        Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} watching BthPS3 SIXAXIS interfaces for {seconds}s");
        while (DateTime.UtcNow < end)
        {
            var paths = BthPs3Device.EnumeratePaths();
            string signature = string.Join('|', paths);
            if (paths.Count != lastCount || signature != lastSignature)
            {
                Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} interfaces={paths.Count}");
                foreach (string path in paths)
                    Console.WriteLine($"  {path}");
                Console.Out.Flush();
                lastCount = paths.Count;
                lastSignature = signature;
            }

            if (DateTime.UtcNow >= nextHeartbeat)
            {
                Console.WriteLine($"{DateTime.Now:HH:mm:ss} heartbeat interfaces={paths.Count}");
                Console.Out.Flush();
                nextHeartbeat = DateTime.UtcNow.AddSeconds(5);
            }

            Thread.Sleep(intervalMs);
        }

        Console.WriteLine("watch done");
        return 0;
    }

    private static int Pair(string[] args)
    {
        var radio = BluetoothRadio.GetFirstRadio();
        if (radio is null)
        {
            Console.WriteLine("No active Bluetooth radio found.");
            return 2;
        }

        var winusbPaths = WinUsbDevice.EnumeratePaths();
        if (winusbPaths.Count == 0)
        {
            Console.WriteLine("No WinUSB DS3Bridge interface found. Run the WinUSB driver installation first.");
            return 2;
        }

        using var dev = WinUsbDevice.Open(winusbPaths[0]);
        Console.WriteLine($"radio: {radio.Name} {radio.DisplayAddress}");
        Console.WriteLine($"device MAC (0xF2): {Hex(dev.GetFeature(0xF2, 64))}");
        Console.WriteLine($"current host (0xF5): {Hex(dev.GetFeature(0xF5, 64))}");

        byte[] host = NativeMethods.GetDisplayOrderBytes(radio.Address);
        byte[] payload = new byte[8];
        payload[0] = 0x01;
        payload[1] = 0x00;
        Array.Copy(host, 0, payload, 2, 6);
        Console.WriteLine($"--- writing host address {radio.DisplayAddress} (payload {Hex(payload)}) ---");
        dev.SetFeature(0xF5, payload);

        Thread.Sleep(200);
        Console.WriteLine($"--- verifying feature 0xF5: {Hex(dev.GetFeature(0xF5, 64))} ---");
        return 0;
    }

    private static void ReadFeatures(HidDevice dev)
    {
        Console.WriteLine("--- feature reports ---");
        foreach (byte id in new byte[] { 0x01, 0xF2, 0xF5 })
        {
            ReadFeatureVariants(dev, id, dev.Caps.FeatureReportLength);
        }
    }

    private static void ReadFeatureVariants(HidDevice dev, byte id, int capsFeatureLength)
    {
        var lengths = new List<int>();
        if (capsFeatureLength > 0) lengths.Add(capsFeatureLength);
        foreach (int l in new[] { 64, 49, 18, 17, 16, 9, 8, 5 })
            if (!lengths.Contains(l)) lengths.Add(l);

        foreach (int len in lengths)
        {
            if (dev.TryGetFeature(id, len, out var report, out int err))
            {
                Console.WriteLine($"feature 0x{id:X2} len={len}: OK {Hex(report)}");
            }
            else
            {
                Console.WriteLine($"feature 0x{id:X2} len={len}: FAIL {err} ({NativeMethods.GetWin32ErrorMessage(err)})");
            }
        }
    }

    private static void TrySetFeatureVariants(HidDevice dev, byte id, byte[] payload)
    {
        var lengths = new List<int>();
        lengths.Add(payload.Length + 1);
        if (dev.Caps.FeatureReportLength > 0) lengths.Add(dev.Caps.FeatureReportLength);
        foreach (int l in new[] { 64, 8, 5 })
            if (!lengths.Contains(l)) lengths.Add(l);

        bool any = false;
        foreach (int len in lengths)
        {
            if (len < payload.Length + 1) continue;
            if (dev.TrySetFeature(id, payload, out int err, len))
            {
                Console.WriteLine($"set feature 0x{id:X2} len={len}: OK");
                any = true;
            }
            else
            {
                Console.WriteLine($"set feature 0x{id:X2} len={len}: FAIL {err} ({NativeMethods.GetWin32ErrorMessage(err)})");
            }
        }

        if (!any) Console.WriteLine($"set feature 0x{id:X2}: all attempts failed");
    }

    private static void ReadInputFor(HidDevice dev, int seconds, bool dumpAll)
    {
        var thread = new Thread(() =>
        {
            int count = 0;
            var buffer = new byte[64];
            while (true)
            {
                try
                {
                    if (!dev.TryReadInput(buffer, out int n))
                    {
                        int err = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
                        Console.WriteLine($"USB read failed: {err} ({NativeMethods.GetWin32ErrorMessage(err)})");
                        return;
                    }

                    count++;
                    var input = Ds3Protocol.TryParseInput(buffer[..n], isBluetooth: false);
                    if (count <= 5 || dumpAll)
                        Console.WriteLine($"USB raw #{count} ({n}): {Hex(buffer[..n])}");
                    if (input is not null && (count <= 5 || dumpAll))
                        Console.WriteLine($"USB parsed #{count}: {input.Buttons} LX={input.LeftX} LY={input.LeftY} RX={input.RightX} RY={input.RightY} L2={input.LeftTrigger} R2={input.RightTrigger}");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"USB reader stopped: {ex.Message}");
                    return;
                }
            }
        })
        { IsBackground = true, Name = "USB HID reader", Priority = ThreadPriority.Highest };

        thread.Start();
        Thread.Sleep(seconds * 1000);
        Console.WriteLine("--- done ---");
    }

    private static int GetSeconds(string[] args, int fallback)
    {
        int idx = Array.FindIndex(args, a => a.Equals("--seconds", StringComparison.OrdinalIgnoreCase));
        if (idx >= 0 && idx + 1 < args.Length && int.TryParse(args[idx + 1], out int value) && value > 0)
            return value;
        return fallback;
    }

    private static string Hex(byte[] data) => string.Join(' ', data.Select(b => b.ToString("X2")));
}
