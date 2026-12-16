namespace DS3Bridge;

public sealed class BtControllerSource : IControllerSource
{
    private readonly BthPs3Device _device;
    private readonly Action<string>? _log;
    private readonly Thread _readerThread;
    private readonly Thread _writerThread;
    private readonly Thread _controlDrainThread;
    private readonly AutoResetEvent _outputEvent = new(false);
    private readonly object _outputLock = new();
    private Ds3OutputState _pendingOutput = new() { LedMask = Ds3Protocol.Led1 };
    private volatile bool _stopping;
    private volatile bool _readyForOutput;
    private int _disconnectRaised;

    public ControllerTransport Transport => ControllerTransport.Bluetooth;
    public string DeviceAddress { get; }
    public bool IsAlive => !_stopping;

    public event Action<Ds3Input>? InputReceived;
    public event Action<IControllerSource>? Disconnected;

    private BtControllerSource(BthPs3Device device, string deviceAddress, Action<string>? log)
    {
        _device = device;
        DeviceAddress = deviceAddress;
        _log = log;

        _readerThread = new Thread(ReadLoop)
        {
            IsBackground = true,
            Name = "DS3 BT reader",
            Priority = ThreadPriority.Normal,
        };
        _writerThread = new Thread(WriteLoop)
        {
            IsBackground = true,
            Name = "DS3 BT writer",
            Priority = ThreadPriority.Normal,
        };
        _controlDrainThread = new Thread(ControlDrainLoop)
        {
            IsBackground = true,
            Name = "DS3 BT control drain",
            Priority = ThreadPriority.BelowNormal,
        };
    }

    public static BtControllerSource Open(Action<string>? log = null, string? knownAddress = null)
    {
        var devices = BthPs3Device.Enumerate();
        if (devices.Count == 0)
            throw new InvalidOperationException("BthPS3 SIXAXIS PDO not found");

        var device = devices[0];
        try
        {
            device.SendControl(Ds3Protocol.BtEnableCommand);
            string address = !string.IsNullOrEmpty(device.ControllerAddress)
                ? device.ControllerAddress!
                : BluetoothNameHelper.Normalize(knownAddress) ?? "unknown";
            log?.Invoke($"Bluetooth source opened: {address}");
            return new BtControllerSource(device, address, log);
        }
        catch
        {
            device.Dispose();
            throw;
        }
    }

    public void Start()
    {
        _controlDrainThread.Start();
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

    public void DisconnectDevice()
    {
        if (_stopping) return;
        _log?.Invoke("Bluetooth disconnect requested");
        _device.DisconnectDevice();
        _log?.Invoke("Bluetooth disconnect IOCTL sent");
    }

    private void ReadLoop()
    {
        try
        {
            while (!_stopping)
            {
                byte[] data;
                try
                {
                    data = _device.ReadInterrupt(1000);
                }
                catch (TimeoutException)
                {
                    continue;
                }
                catch (Exception ex)
                {
                    if (!_stopping) _log?.Invoke($"BT read failed: {ex.Message}");
                    break;
                }

                var input = Ds3Protocol.TryParseInput(data, isBluetooth: true);
                if (input is not null)
                {
                    if (!_readyForOutput)
                    {
                        _readyForOutput = true;
                        _outputEvent.Set();
                    }
                    InputReceived?.Invoke(input);
                }
            }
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
                    _device.SendControl(Ds3Protocol.BuildBtOutputReport(state));
                    lastSent = state;
                    hasSent = true;
                }
                catch (Exception ex)
                {
                    if (!_stopping) _log?.Invoke($"BT output write failed: {ex.Message}");
                    break;
                }
            }
        }
        finally
        {
            if (!_stopping) RaiseDisconnected();
        }
    }

    private void ControlDrainLoop()
    {
        while (!_stopping)
        {
            try
            {
                _device.ReadControl(500);
            }
            catch (TimeoutException)
            {
            }
            catch (Exception)
            {
                if (!_stopping) _log?.Invoke("BT control drain stopped");
                return;
            }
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
        try { _readerThread.Join(2000); } catch { }
        try { _writerThread.Join(2000); } catch { }
        try { _controlDrainThread.Join(1000); } catch { }
        _device.Dispose();
        _outputEvent.Dispose();
    }
}
