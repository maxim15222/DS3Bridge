using System.Diagnostics;
using System.Runtime.InteropServices;
using DS3Bridge;
using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets;

internal static class Program
{
    private static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        string command = args.Length > 0 ? args[0].ToLowerInvariant() : "run";
        try
        {
            return command switch
            {
                "run" => Run(args),
                "pair" => Pair(),
                "list" => List(),
                "xinput" => XInputCommand(args),
                "mapping-test" => MappingTest(),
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
        Console.WriteLine("DS3Bridge CLI commands:");
        Console.WriteLine("  run [--seconds N]      — run bridge (USB/BT -> virtual Xbox 360)");
        Console.WriteLine("  pair                   — pair the USB-connected controller to this PC");
        Console.WriteLine("  xinput [--seconds N]   — show XInput slots and their state");
        Console.WriteLine("  mapping-test           — synthetic DS3 input -> ViGEm -> XInput verification");
        Console.WriteLine("  list                   — show available USB/BT transports");
        return 0;
    }

    private static int Pair()
    {
        var paths = WinUsbDevice.EnumeratePaths();
        if (paths.Count == 0)
        {
            Console.WriteLine("No WinUSB DS3 interface found.");
            return 2;
        }

        using var device = WinUsbDevice.Open(paths[0]);
        string mac = Ds3Pairing.ReadDeviceAddress(device);
        var result = Ds3Pairing.EnsurePairedToLocalRadio(device);
        Console.WriteLine($"device: {mac}");
        Console.WriteLine($"result: success={result.Success} changed={result.Changed}");
        Console.WriteLine(result.Message);
        return result.Success ? 0 : 1;
    }

    private static int List()
    {
        Console.WriteLine("WinUSB interfaces:");
        foreach (var path in WinUsbDevice.EnumeratePaths()) Console.WriteLine("  " + path);
        Console.WriteLine("BthPS3 interfaces:");
        foreach (var path in BthPs3Device.EnumeratePaths()) Console.WriteLine("  " + path);
        Console.WriteLine("Bluetooth radio:");
        var radio = BluetoothRadio.GetFirstRadio();
        Console.WriteLine(radio is null ? "  (none)" : $"  {radio.Name} {radio.DisplayAddress}");
        return 0;
    }

    private static int Run(string[] args)
    {
        int seconds = GetSeconds(args, 30);
        using var stop = new ManualResetEvent(false);
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Set(); };

        using var engine = new BridgeEngine(Log);
        engine.Start();
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed.TotalSeconds < seconds && !stop.WaitOne(250))
        {
            var status = engine.GetStatus();
            Console.WriteLine(
                $"[status] connected={status.ControllerConnected} via={status.Transport?.ToString() ?? "-"} " +
                $"pad={status.VirtualPadConnected} rate={status.ReportRateHz:F1}Hz reports={status.ReportCount} " +
                $"battery={status.BatteryPercent}%{(status.IsCharging ? "+" : "")} proc={status.AverageProcessingMs:F2}ms " +
                $"err={status.LastError ?? "-"}");
        }
        Console.WriteLine("[status] stopping...");
        return 0;
    }

    private static int XInputCommand(string[] args)
    {
        int seconds = GetSeconds(args, 10);
        var sw = Stopwatch.StartNew();
        var last = new string?[4];
        while (sw.Elapsed.TotalSeconds < seconds)
        {
            for (uint i = 0; i < 4; i++)
            {
                if (TryGetXInputState(i, out var state))
                {
                    string text = $"slot={i} packet={state.PacketNumber} buttons=0x{state.Gamepad.Buttons:X4} " +
                                  $"LT={state.Gamepad.LeftTrigger} RT={state.Gamepad.RightTrigger} " +
                                  $"LX={state.Gamepad.LeftX} LY={state.Gamepad.LeftY} RX={state.Gamepad.RightX} RY={state.Gamepad.RightY}";
                    if (last[i] is null)
                        Console.WriteLine($"CONNECTED {text}");
                    if (last[i] != text)
                    {
                        Console.WriteLine(text);
                        last[i] = text;
                    }
                }
                else if (last[i] is not null)
                {
                    Console.WriteLine($"DISCONNECTED slot={i}");
                    last[i] = null;
                }
            }
            Thread.Sleep(20);
        }
        return 0;
    }

    private static int MappingTest()
    {
        using var client = new ViGEmClient();
        var pad = client.CreateXbox360Controller();
        pad.AutoSubmitReport = false;
        pad.Connect();
        Console.WriteLine("virtual pad connected");

        int slot = WaitForXInputSlot(TimeSpan.FromSeconds(5));
        if (slot < 0)
        {
            Console.Error.WriteLine("XInput did not report a connected controller.");
            return 2;
        }
        Console.WriteLine($"XInput slot {slot} online");

        var mapper = new Xbox360Mapper();
        mapper.Reset(pad);

        var pressed = new Ds3Input
        {
            ReportId = 1,
            Buttons = Ds3Buttons.Cross | Ds3Buttons.Up,
            LeftX = 0,
            LeftY = 128,
            RightX = 255,
            RightY = 127,
            LeftTrigger = 200,
            RightTrigger = 100,
        };
        bool changed = mapper.Apply(pad, pressed);
        Console.WriteLine($"pressed applied, changed={changed}");
        Thread.Sleep(80);
        if (!TryGetXInputState((uint)slot, out var state))
        {
            Console.Error.WriteLine("XInput slot disappeared.");
            return 3;
        }
        Console.WriteLine($"after press: buttons=0x{state.Gamepad.Buttons:X4} LT={state.Gamepad.LeftTrigger} RT={state.Gamepad.RightTrigger} " +
                          $"LX={state.Gamepad.LeftX} LY={state.Gamepad.LeftY} RX={state.Gamepad.RightX} RY={state.Gamepad.RightY}");

        bool ok =
            (state.Gamepad.Buttons & 0x1000) != 0 && // A / Cross
            (state.Gamepad.Buttons & 0x0001) != 0 && // Up
            state.Gamepad.LeftTrigger == 200 &&
            state.Gamepad.RightTrigger == 100 &&
            state.Gamepad.LeftX < -30000 &&
            state.Gamepad.RightX > 30000 &&
            Math.Abs(state.Gamepad.LeftY) < 1000 &&
            Math.Abs(state.Gamepad.RightY) < 1000;
        Console.WriteLine($"mapping assertions: {(ok ? "PASS" : "FAIL")}");

        mapper.Reset(pad);
        Thread.Sleep(80);
        if (TryGetXInputState((uint)slot, out state))
        {
            Console.WriteLine($"after reset: buttons=0x{state.Gamepad.Buttons:X4} LT={state.Gamepad.LeftTrigger} RT={state.Gamepad.RightTrigger} " +
                              $"LX={state.Gamepad.LeftX} RX={state.Gamepad.RightX}");
            ok &= state.Gamepad.Buttons == 0 && state.Gamepad.LeftTrigger == 0 && state.Gamepad.RightTrigger == 0 &&
                  state.Gamepad.LeftX == 0 && state.Gamepad.RightX == 0;
        }
        else ok = false;

        // Verify that a disconnected virtual pad can be reconnected (the engine
        // relies on that to keep a single ViGEm controller object).
        pad.Disconnect();
        Thread.Sleep(200);
        bool gone = !TryGetXInputState((uint)slot, out _);
        Console.WriteLine($"disconnect observed: {(gone ? "yes" : "no")}");
        pad.Connect();
        mapper = new Xbox360Mapper();
        mapper.Reset(pad);
        mapper.Apply(pad, pressed);
        Thread.Sleep(150);
        int slot2 = WaitForXInputSlot(TimeSpan.FromSeconds(3));
        bool reconnectOk = slot2 >= 0 && TryGetXInputState((uint)slot2, out var state2) &&
                           (state2.Gamepad.Buttons & 0x1000) != 0;
        Console.WriteLine($"reconnect observed: slot={slot2} buttons=0x{(slot2 >= 0 && TryGetXInputState((uint)slot2, out var ss) ? ss.Gamepad.Buttons : 0):X4}");
        ok &= reconnectOk;
        Console.WriteLine($"TOTAL: {(ok ? "PASS" : "FAIL")}");
        pad.Disconnect();
        return ok ? 0 : 1;
    }

    private static void Log(string message)
    {
        Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] {message}");
    }

    private static int GetSeconds(string[] args, int fallback)
    {
        int idx = Array.FindIndex(args, a => a.Equals("--seconds", StringComparison.OrdinalIgnoreCase));
        if (idx >= 0 && idx + 1 < args.Length && int.TryParse(args[idx + 1], out int value) && value > 0)
            return value;
        return fallback;
    }

    private static int WaitForXInputSlot(TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            for (uint i = 0; i < 4; i++)
                if (TryGetXInputState(i, out _)) return (int)i;
            Thread.Sleep(50);
        }
        return -1;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputGamepad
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
    private struct XInputState
    {
        public uint PacketNumber;
        public XInputGamepad Gamepad;
    }

    [DllImport("xinput1_4.dll")]
    private static extern uint XInputGetState(uint dwUserIndex, out XInputState pState);

    private static bool TryGetXInputState(uint index, out XInputState state)
    {
        uint result;
        try
        {
            result = XInputGetState(index, out state);
        }
        catch (DllNotFoundException)
        {
            // Fall back to the older XInput DLL on unusual systems.
            result = XInputGetStateLegacy(index, out state);
        }
        return result == 0;
    }

    [DllImport("xinput1_3.dll")]
    private static extern uint XInputGetStateLegacy(uint dwUserIndex, out XInputState pState);
}
