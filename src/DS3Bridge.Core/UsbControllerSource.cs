using System.Runtime.InteropServices;

namespace DS3Bridge;

public sealed class UsbControllerSource : IControllerSource
{
    private readonly WinUsbDevice _device;
    private readonly Action<string>? _log;
    private readonly Thread _readerThread;
    private readonly Thread _writerThread;
    private readonly AutoResetEvent _outputEvent = new(false);
    private readonly object _outputLock = new();
    private Ds3OutputState _pendingOutput = new() { LedMask = Ds3Protocol.Led1 };
    private volatile bool _stopping;
    private volatile bool _readyForOutput;
    private int _disconnectRaised;

    public ControllerTransport Transport => ControllerTransport.Usb;
    public string DeviceAddress { get; }
    public string PairingMessage { get; }
    public bool IsAlive => !_stopping;

    public event Action<Ds3Input>? InputReceived;
    public event Action<IControllerSource>? Disconnected;

    private UsbControllerSource(WinUsbDevice device, string deviceAddress, string pairingMessage, Action<string>? log)
    {
        _device = device;
        DeviceAddress = deviceAddress;
        PairingMessage = pairingMessage;
        _log = log;

        _readerThread = new Thread(ReadLoop)
        {
            IsBackground = true,
            Name = "DS3 USB reader",
            Priority = ThreadPriority.Normal,
        };
        _writerThread = new Thread(WriteLoop)
        {
            IsBackground = true,
            Name = "DS3 USB writer",
            Priority = ThreadPriority.Normal,
        };
    }

    public static UsbControllerSource Open(Action<string>? log = null)
    {
        var paths = WinUsbDevice.EnumeratePaths();
        if (paths.Count == 0)
            throw new InvalidOperationException("WinUSB DS3 device interface not found");

        var device = WinUsbDevice.Open(paths[0]);
        try
        {
            device.SetTransferTimeout(device.InPipeId, 100);
            device.SetAutoClearStall(device.InPipeId);
            if (device.OutPipeId != 0)
            {
                device.SetTransferTimeout(device.OutPipeId, 1000);
                device.SetAutoClearStall(device.OutPipeId);
            }

            string deviceAddress = "unknown";
            try
            {
                deviceAddress = Ds3Pairing.ReadDeviceAddress(device);
            }
            catch (Exception ex)
            {
                log?.Invoke($"0xF2 device address read failed: {ex.Message}");
            }

            string pairingMessage = "Pairing skipped.";
            try
            {
                var pairing = Ds3Pairing.EnsurePairedToLocalRadio(device);
                pairingMessage = pairing.Message;
                log?.Invoke(pairing.Message);
            }
            catch (Exception ex)
            {
                pairingMessage = $"Pairing check failed: {ex.Message}";
                log?.Invoke(pairingMessage);
            }

            // Enable streaming. Some clones start streaming on their own; this is
            // harmless for them and required for genuine DS3 hardware.
            try
            {
                device.SetFeature(0xF4, Ds3Protocol.UsbEnablePayload);
            }
            catch (Exception ex)
            {
                log?.Invoke($"0xF4 enable failed: {ex.Message}");
            }

            log?.Invoke($"USB source opened: device {deviceAddress}, pipes in=0x{device.InPipeId:X2} out=0x{device.OutPipeId:X2}");
            return new UsbControllerSource(device, deviceAddress, pairingMessage, log);
        }
        catch
        {
            device.Dispose();
            throw;
        }
    }

    public void Start()
    {
        _writerThread.Start();
        _readerThread.Start();
    }

    public void RequestOutput(Ds3OutputState state)
    {
        lock (_outputLock)
        {
            _pendingOutput = state;
        }
        _outputEvent.Set();
    }

    private void ReadLoop()
    {
        var buffer = new byte[64];
        try
        {
            while (!_stopping)
            {
                if (_device.TryReadInput(buffer, out int bytesRead))
                {
                    var report = buffer.AsSpan(0, bytesRead).ToArray();
                    var input = Ds3Protocol.TryParseInput(report, isBluetooth: false);
                    if (input is not null)
                    {
                        if (!_readyForOutput)
                        {
                            _readyForOutput = true;
                            _outputEvent.Set();
                        }
                        InputReceived?.Invoke(input);
                    }
                    continue;
                }

                int error = Marshal.GetLastWin32Error();
                if (error == 121 || error == 1460) // timeout, no report yet
                    continue;
                if (_stopping || error == 995 || error == 6)
                    break;

                _log?.Invoke($"USB read failed: {error} ({NativeMethods.GetWin32ErrorMessage(error)})");
                break;
            }
        }
        catch (Exception ex)
        {
            if (!_stopping) _log?.Invoke($"USB reader stopped: {ex.Message}");
        }
        finally
        {
            RaiseDisconnected();
        }
    }

    private void WriteLoop()
    {
        Ds3OutputState lastSent = new();
        bool hasSent = false;

        try
        {
            while (!_stopping)
            {
                _outputEvent.WaitOne(200);
                if (_stopping) break;
                if (!_readyForOutput) continue;

                Ds3OutputState state;
                lock (_outputLock)
                {
                    state = _pendingOutput;
                }

                bool motorsActive = state.LargeMotor > 0 || state.SmallMotor > 0;
                bool changed = !hasSent || !state.Equals(lastSent);
                if (!changed && !motorsActive) continue;

                try
                {
                    _device.WriteOutput(Ds3Protocol.BuildUsbOutputReport(state));
                    lastSent = state;
                    hasSent = true;
                }
                catch (Exception ex)
                {
                    if (!_stopping) _log?.Invoke($"USB output write failed: {ex.Message}");
                    break;
                }
            }
        }
        finally
        {
            if (!_stopping) RaiseDisconnected();
        }
    }

    private void RaiseDisconnected()
    {
        if (Interlocked.Exchange(ref _disconnectRaised, 1) == 0)
            Disconnected?.Invoke(this);
    }

    public void Dispose()
    {
        if (_stopping) return;
        _stopping = true;
        _outputEvent.Set();
        try { _readerThread.Join(1500); } catch { }
        try { _writerThread.Join(1500); } catch { }
        _device.Dispose();
        _outputEvent.Dispose();
    }
}
