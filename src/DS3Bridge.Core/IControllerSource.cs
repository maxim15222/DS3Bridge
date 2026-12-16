namespace DS3Bridge;

public enum ControllerTransport
{
    Usb,
    Bluetooth,
}

public interface IControllerSource : IDisposable
{
    ControllerTransport Transport { get; }
    string DeviceAddress { get; }
    bool IsAlive { get; }

    event Action<Ds3Input>? InputReceived;
    event Action<IControllerSource>? Disconnected;

    void Start();
    void RequestOutput(Ds3OutputState state);
}
