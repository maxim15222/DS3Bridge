using System.Diagnostics;
using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.Xbox360;

namespace DS3Bridge;

public sealed record BridgeStatus(
    bool ControllerConnected,
    ControllerTransport? Transport,
    string? DeviceAddress,
    bool VirtualPadConnected,
    int BatteryPercent,
    bool IsCharging,
    double ReportRateHz,
    long ReportCount,
    double AverageProcessingMs,
    string? LastError,
    string? PairingMessage);

public enum Ds3LedMode
{
    Player1,
    Battery,
    Wave,
    Bounce,
    Pulse,
    Off,
}

public sealed class BridgeEngine : IDisposable
{
    private const double PadGraceSeconds = 5.0;
    private static readonly TimeSpan ProbeRetryDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan UsbProbeWhileBtDelay = TimeSpan.FromSeconds(5);

    private readonly Action<string>? _log;
    private readonly object _padLock = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly AutoResetEvent _stopEvent = new(false);
    private readonly List<IControllerSource> _pendingDispose = new();

    private IControllerSource? _current;
    private Thread? _worker;
    private volatile bool _stopping;

    private ViGEmClient? _client;
    private IXbox360Controller? _pad;
    private Xbox360Mapper? _mapper;
    private bool _padConnected;

    private Ds3OutputState _outputState = new() { LedMask = Ds3Protocol.Led1 };
    private DateTime _disconnectedAt = DateTime.MinValue;
    private DateTime _nextUsbProbe = DateTime.MinValue;
    private DateTime _nextBtProbe = DateTime.MinValue;
    private string? _knownControllerAddress;
    private volatile bool _manualDisconnectRequested;
    private ControllerTransport? _manualDisconnectTransport;

    private long _reportCount;
    private long _reportWindowStart;
    private long _reportWindowCount;
    private double _reportRateHz;
    private long _processingTicks;
    private long _processingSamples;
    private int _batteryPercent;
    private volatile bool _isCharging;
    private volatile string? _lastError;
    private string? _pairingMessage;
    private DateTime _lastStatusTick = DateTime.MinValue;
    private Ds3LedMode _ledMode = Ds3LedMode.Player1;
    private int _effectStep;
    private DateTime _nextEffectTick = DateTime.MinValue;
    private static readonly byte AllLeds =
        (byte)(Ds3Protocol.Led1 | Ds3Protocol.Led2 | Ds3Protocol.Led3 | Ds3Protocol.Led4);
    private static readonly byte[] WavePattern =
    {
        Ds3Protocol.Led1, Ds3Protocol.Led2, Ds3Protocol.Led3, Ds3Protocol.Led4,
    };
    private static readonly byte[] BouncePattern =
    {
        Ds3Protocol.Led1, Ds3Protocol.Led2, Ds3Protocol.Led3, Ds3Protocol.Led4,
        Ds3Protocol.Led3, Ds3Protocol.Led2,
    };
    private static readonly byte[] PulsePattern = { AllLeds, Ds3Protocol.LedOff };

    public BridgeEngine(Action<string>? log = null)
    {
        _log = log;
    }

    public void Start()
    {
        if (_worker is not null) return;
        _stopping = false;
        _reportWindowStart = Stopwatch.GetTimestamp();
        _worker = new Thread(WorkerLoop)
        {
            IsBackground = true,
            Name = "DS3Bridge engine",
        };
        _worker.Start();
    }

    public void SetKnownControllerAddress(string? address)
    {
        _knownControllerAddress = BluetoothNameHelper.Normalize(address);
    }

    public bool DisconnectController()
    {
        lock (_padLock)
        {
            if (_current is null)
                return false;

            _manualDisconnectTransport = _current.Transport;
            _manualDisconnectRequested = true;
        }

        _wake.Set();
        return true;
    }

    public Ds3LedMode GetLedMode()
    {
        lock (_padLock)
            return _ledMode;
    }

    public void SetLedMode(Ds3LedMode mode)
    {
        IControllerSource? source;
        Ds3OutputState? state = null;
        lock (_padLock)
        {
            _ledMode = mode;
            if (mode is Ds3LedMode.Wave or Ds3LedMode.Bounce or Ds3LedMode.Pulse)
            {
                _effectStep = 0;
                _nextEffectTick = DateTime.UtcNow + EffectInterval(mode);
            }

            source = _current;
            if (source is not null)
            {
                _outputState = _outputState with { LedMask = ComputeLedMask() };
                state = _outputState;
            }
        }

        if (source is not null && state is not null)
            source.RequestOutput(state);
        _log?.Invoke($"LED mode: {mode}");
    }

    private byte ComputeLedMask()
    {
        return _ledMode switch
        {
            Ds3LedMode.Player1 => Ds3Protocol.Led1,
            Ds3LedMode.Battery => BatteryLedMask(),
            Ds3LedMode.Off => Ds3Protocol.LedOff,
            _ => EffectMask(),
        };
    }

    private byte EffectMask()
    {
        return _ledMode switch
        {
            Ds3LedMode.Wave => WavePattern[_effectStep % WavePattern.Length],
            Ds3LedMode.Bounce => BouncePattern[_effectStep % BouncePattern.Length],
            Ds3LedMode.Pulse => PulsePattern[_effectStep % PulsePattern.Length],
            _ => Ds3Protocol.Led1,
        };
    }

    private static TimeSpan EffectInterval(Ds3LedMode mode)
        => mode == Ds3LedMode.Pulse
            ? TimeSpan.FromMilliseconds(500)
            : TimeSpan.FromMilliseconds(300);

    private byte BatteryLedMask()
    {
        int percent = _batteryPercent;
        if (percent >= 100)
            return AllLeds;
        if (percent >= 75)
            return (byte)(Ds3Protocol.Led1 | Ds3Protocol.Led2 | Ds3Protocol.Led3);
        if (percent >= 50)
            return (byte)(Ds3Protocol.Led1 | Ds3Protocol.Led2);
        if (percent > 0)
            return Ds3Protocol.Led1;
        return Ds3Protocol.LedOff;
    }

    private void UpdateLeds(IControllerSource source)
    {
        Ds3OutputState? state = null;
        lock (_padLock)
        {
            if (!ReferenceEquals(_current, source))
                return;

            if (_ledMode is Ds3LedMode.Wave or Ds3LedMode.Bounce or Ds3LedMode.Pulse)
            {
                DateTime now = DateTime.UtcNow;
                if (now < _nextEffectTick)
                    return;
                _nextEffectTick = now + EffectInterval(_ledMode);
                _effectStep++;
                byte mask = ComputeLedMask();
                if (_outputState.LedMask != mask)
                {
                    _outputState = _outputState with { LedMask = mask };
                    state = _outputState;
                }
            }
            else if (_ledMode == Ds3LedMode.Battery)
            {
                byte mask = ComputeLedMask();
                if (_outputState.LedMask != mask)
                {
                    _outputState = _outputState with { LedMask = mask };
                    state = _outputState;
                }
            }
        }

        if (state is not null)
            source.RequestOutput(state);
    }

    public void Stop()
    {
        if (_worker is null) return;
        _stopping = true;
        _stopEvent.Set();
        _wake.Set();
        try { _worker.Join(3000); } catch { }
        _worker = null;

        IControllerSource? current;
        IControllerSource[] pending;
        lock (_padLock)
        {
            current = _current;
            _current = null;
            pending = _pendingDispose.ToArray();
            _pendingDispose.Clear();
        }

        try { current?.Dispose(); } catch { }
        foreach (var source in pending)
        {
            try { source.Dispose(); } catch { }
        }

        lock (_padLock)
        {
            if (_padConnected && _pad is not null)
            {
                try { _mapper?.Reset(_pad); _pad.Disconnect(); } catch { }
                _padConnected = false;
            }
            try { _client?.Dispose(); } catch { }
            _client = null;
            _pad = null;
            _mapper = null;
        }
    }

    public BridgeStatus GetStatus()
    {
        IControllerSource? current;
        bool padConnected;
        lock (_padLock)
        {
            current = _current;
            padConnected = _padConnected;
        }

        double avgMs = 0;
        long samples = Interlocked.Read(ref _processingSamples);
        if (samples > 0)
        {
            long ticks = Interlocked.Read(ref _processingTicks);
            avgMs = ticks * 1000.0 / samples / Stopwatch.Frequency;
        }

        return new BridgeStatus(
            ControllerConnected: current is not null,
            Transport: current?.Transport,
            DeviceAddress: current?.DeviceAddress,
            VirtualPadConnected: padConnected,
            BatteryPercent: _batteryPercent,
            IsCharging: _isCharging,
            ReportRateHz: _reportRateHz,
            ReportCount: Interlocked.Read(ref _reportCount),
            AverageProcessingMs: avgMs,
            LastError: _lastError,
            PairingMessage: _pairingMessage);
    }

    private void WorkerLoop()
    {
        while (!_stopping)
        {
            try
            {
                PumpPendingDispose();

                if (_manualDisconnectRequested)
                {
                    _manualDisconnectRequested = false;
                    HandleManualDisconnect();
                }

                IControllerSource? current;
                lock (_padLock) current = _current;

                if (current is null)
                {
                    var opened = TryOpenAnySource();
                    if (opened is not null)
                        AttachSource(opened);
                    else
                        DisconnectPadIfIdle();
                }
                else if (current.Transport == ControllerTransport.Bluetooth &&
                         DateTime.UtcNow >= _nextUsbProbe)
                {
                    _nextUsbProbe = DateTime.UtcNow + UsbProbeWhileBtDelay;
                    if (WinUsbDevice.EnumeratePaths().Count > 0)
                    {
                        try
                        {
                            var usb = UsbControllerSource.Open(_log);
                            AttachSource(usb);
                        }
                        catch (Exception ex)
                        {
                            _nextUsbProbe = DateTime.UtcNow + ProbeRetryDelay;
                            _log?.Invoke($"USB probe failed: {ex.Message}");
                        }
                    }
                }

                IControllerSource? ledSource;
                lock (_padLock) ledSource = _current;
                if (ledSource is not null)
                    UpdateLeds(ledSource);

                UpdateStatusWindow();
            }
            catch (Exception ex)
            {
                _lastError = ex.Message;
                _log?.Invoke($"Engine error: {ex}");
            }

            WaitAny(300);
        }
    }

    private void WaitAny(int milliseconds)
    {
        int index = WaitHandle.WaitAny(new WaitHandle[] { _wake, _stopEvent }, milliseconds);
        if (index != WaitHandle.WaitTimeout && _wake is not null)
            _wake.Reset();
    }

    private void HandleManualDisconnect()
    {
        IControllerSource? source;
        lock (_padLock)
        {
            source = _current;
            if (source is null)
            {
                _manualDisconnectTransport = null;
                return;
            }

            _manualDisconnectTransport = source.Transport;
            _current = null;
            _pendingDispose.Add(source);
            _disconnectedAt = DateTime.UtcNow;
            _nextUsbProbe = DateTime.MinValue;
            _nextBtProbe = DateTime.MinValue;
            if (_padConnected && _pad is not null)
            {
                try { _mapper?.Reset(_pad); } catch { }
            }
        }

        if (source is BtControllerSource bt)
        {
            try
            {
                bt.DisconnectDevice();
            }
            catch (Exception ex)
            {
                _log?.Invoke($"Bluetooth disconnect failed: {ex.Message}");
            }
        }

        _log?.Invoke($"Controller disconnected manually via {(source.Transport == ControllerTransport.Usb ? "USB" : "Bluetooth")}");
        _wake.Set();
    }

    private void UpdateManualDisconnectHold()
    {
        ControllerTransport? hold;
        lock (_padLock) hold = _manualDisconnectTransport;
        if (hold is null)
            return;

        bool stillPresent = hold == ControllerTransport.Usb
            ? WinUsbDevice.EnumeratePaths().Count > 0
            : BthPs3Device.EnumeratePaths().Count > 0;
        if (stillPresent)
            return;

        lock (_padLock)
        {
            if (_manualDisconnectTransport == hold)
                _manualDisconnectTransport = null;
        }
    }

    private IControllerSource? TryOpenAnySource()
    {
        var now = DateTime.UtcNow;
        UpdateManualDisconnectHold();
        ControllerTransport? hold;
        lock (_padLock) hold = _manualDisconnectTransport;

        // Keep the manually disconnected transport off until the physical
        // connection has gone away, so the engine does not immediately re-open it.
        if (hold == ControllerTransport.Usb)
            return null;

        if (now >= _nextUsbProbe && WinUsbDevice.EnumeratePaths().Count > 0)
        {
            try
            {
                var usb = UsbControllerSource.Open(_log);
                _nextUsbProbe = DateTime.MinValue;
                return usb;
            }
            catch (Exception ex)
            {
                _nextUsbProbe = now + ProbeRetryDelay;
                _lastError = ex.Message;
                _log?.Invoke($"USB open failed: {ex.Message}");
            }
        }

        if (hold != ControllerTransport.Bluetooth &&
            now >= _nextBtProbe && BthPs3Device.EnumeratePaths().Count > 0)
        {
            try
            {
                var bt = BtControllerSource.Open(_log, _knownControllerAddress);
                _nextBtProbe = DateTime.MinValue;
                return bt;
            }
            catch (Exception ex)
            {
                _nextBtProbe = now + ProbeRetryDelay;
                _lastError = ex.Message;
                _log?.Invoke($"BT open failed: {ex.Message}");
            }
        }

        return null;
    }

    private void AttachSource(IControllerSource source)
    {
        IControllerSource? old;
        lock (_padLock)
        {
            old = _current;
            _current = source;
            if (old is not null)
                _pendingDispose.Add(old);
        }

        source.InputReceived += input => OnInput(source, input);
        source.Disconnected += _ => OnSourceDisconnected(source);

        if (!EnsurePadConnected())
        {
            _log?.Invoke("Virtual Xbox 360 pad could not be connected");
        }

        Ds3OutputState state;
        lock (_padLock)
        {
            _ledMode = Ds3LedMode.Battery;
            _outputState = new Ds3OutputState { LedMask = ComputeLedMask() };
            state = _outputState;
        }
        _pairingMessage = source is UsbControllerSource usb ? usb.PairingMessage : "Bluetooth";
        source.RequestOutput(state);
        _disconnectedAt = DateTime.MinValue;
        source.Start();
        _log?.Invoke($"Controller attached via {(source.Transport == ControllerTransport.Usb ? "USB" : "Bluetooth")}");
        _wake.Set();
    }

    private void PumpPendingDispose()
    {
        IControllerSource[] pending;
        lock (_padLock)
        {
            if (_pendingDispose.Count == 0) return;
            pending = _pendingDispose.ToArray();
            _pendingDispose.Clear();
        }

        foreach (var source in pending)
        {
            try { source.Dispose(); } catch (Exception ex) { _log?.Invoke($"Dispose failed: {ex.Message}"); }
        }
    }

    private bool EnsurePadConnected()
    {
        lock (_padLock)
        {
            if (_padConnected && _pad is not null) return true;

            try
            {
                _client ??= new ViGEmClient();
                if (_pad is null)
                {
                    _pad = _client.CreateXbox360Controller();
                    _pad.FeedbackReceived += OnPadFeedback;
                }
                _pad.AutoSubmitReport = false;
                _pad.Connect();
                _mapper = new Xbox360Mapper();
                _mapper.Reset(_pad);
                _padConnected = true;
                _log?.Invoke("Virtual Xbox 360 pad connected");
                return true;
            }
            catch (Exception ex)
            {
                _padConnected = false;
                _lastError = ex.Message;
                _log?.Invoke($"ViGEm pad error: {ex.Message}");
                return false;
            }
        }
    }

    private void OnInput(IControllerSource source, Ds3Input input)
    {
        bool changed;
        long start = Stopwatch.GetTimestamp();
        lock (_padLock)
        {
            if (!ReferenceEquals(_current, source) || !_padConnected || _pad is null || _mapper is null)
                return;

            try
            {
                changed = _mapper.Apply(_pad, input);
            }
            catch (Exception ex)
            {
                _lastError = ex.Message;
                return;
            }
        }
        long elapsed = Stopwatch.GetTimestamp() - start;

        Interlocked.Increment(ref _reportCount);
        Interlocked.Increment(ref _reportWindowCount);
        Interlocked.Add(ref _processingTicks, elapsed);
        Interlocked.Increment(ref _processingSamples);
        _batteryPercent = input.BatteryPercent;
        _isCharging = input.IsCharging;

        if (!changed) { /* still submitted? mapper returns false when identical */ }
    }

    private void OnPadFeedback(object? sender, Xbox360FeedbackReceivedEventArgs e)
    {
        IControllerSource? source = Volatile.Read(ref _current);
        if (source is null) return;

        Ds3OutputState state;
        lock (_padLock)
        {
            if (!ReferenceEquals(_current, source))
                return;
            state = new Ds3OutputState
            {
                LargeMotor = e.LargeMotor,
                SmallMotor = (byte)(e.SmallMotor > 0 ? 1 : 0),
                LedMask = _outputState.LedMask,
            };
            _outputState = state;
        }
        source.RequestOutput(state);
    }

    private void OnSourceDisconnected(IControllerSource source)
    {
        bool becameDisconnected = false;
        lock (_padLock)
        {
            if (!ReferenceEquals(_current, source)) return;
            _current = null;
            _pendingDispose.Add(source);
            _disconnectedAt = DateTime.UtcNow;
            becameDisconnected = true;
            if (_padConnected && _pad is not null)
            {
                try { _mapper?.Reset(_pad); } catch { }
            }
        }

        if (becameDisconnected)
        {
            _log?.Invoke($"Controller disconnected via {(source.Transport == ControllerTransport.Usb ? "USB" : "Bluetooth")}");
            _wake.Set();
        }
    }

    private void DisconnectPadIfIdle()
    {
        lock (_padLock)
        {
            if (_current is not null || !_padConnected || _pad is null) return;
            if (_disconnectedAt == DateTime.MinValue) return;
            if ((DateTime.UtcNow - _disconnectedAt).TotalSeconds < PadGraceSeconds) return;

            try
            {
                _mapper?.Reset(_pad);
                _pad.Disconnect();
            }
            catch (Exception ex)
            {
                _log?.Invoke($"Virtual pad disconnect failed: {ex.Message}");
            }
            _padConnected = false;
        }
    }

    private void UpdateStatusWindow()
    {
        var now = DateTime.UtcNow;
        if ((now - _lastStatusTick).TotalMilliseconds < 500) return;
        if (_lastStatusTick != DateTime.MinValue)
        {
            long elapsedTicks = Stopwatch.GetTimestamp() - _reportWindowStart;
            if (elapsedTicks > 0)
            {
                long count = Interlocked.Read(ref _reportWindowCount);
                _reportRateHz = count * (double)Stopwatch.Frequency / elapsedTicks;
            }
            _reportWindowStart = Stopwatch.GetTimestamp();
            Interlocked.Exchange(ref _reportWindowCount, 0);
        }
        else
        {
            _reportWindowStart = Stopwatch.GetTimestamp();
        }
        _lastStatusTick = now;
    }

    public void Dispose()
    {
        Stop();
        _wake.Dispose();
        _stopEvent.Dispose();
    }
}
