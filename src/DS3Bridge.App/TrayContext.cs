using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DS3Bridge.App;

internal sealed class TrayContext : ApplicationContext
{
    private readonly AppLog _log;
    private readonly BridgeEngine _engine;
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly EventWaitHandle _showEvent;
    private readonly System.Windows.Forms.Timer _timer;
    private readonly Icon _icon;
    private readonly BluetoothNameHelper _nameHelper;

    private readonly ToolStripMenuItem _connectionItem;
    private readonly ToolStripMenuItem _batteryItem;
    private readonly ToolStripMenuItem _xinputItem;
    private readonly ToolStripMenuItem _disconnectItem;
    private readonly ToolStripMenuItem _performanceItem;
    private readonly ToolStripMenuItem _errorItem;
    private readonly ToolStripMenuItem _autostartItem;
    private readonly ToolStripMenuItem _ledMenu;
    private readonly ToolStripMenuItem _ledPlayerItem;
    private readonly ToolStripMenuItem _ledBatteryItem;
    private readonly ToolStripMenuItem _ledWaveItem;
    private readonly ToolStripMenuItem _ledBounceItem;
    private readonly ToolStripMenuItem _ledPulseItem;
    private readonly ToolStripMenuItem _ledOffItem;

    private StatusForm? _statusForm;
    private XInputTestForm? _testForm;
    private System.Windows.Forms.Timer? _firstRunTimer;
    private bool _baselineSet;
    private bool _wasConnected;
    private bool _exiting;
    private string? _controllerAddress;
    private string _lastTooltip = "DS3Bridge";

    public TrayContext(AppLog log, bool showOnStart = false)
    {
        _log = log;
        _engine = new BridgeEngine(message => _log.Info(message));
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\DS3Bridge_Show");
        _icon = LoadIcon();
        _controllerAddress = LoadPairedAddress();
        _nameHelper = new BluetoothNameHelper(message => _log.Info(message));
        _engine.SetKnownControllerAddress(_controllerAddress);
        if (_controllerAddress is not null)
            _log.Info($"Using stored controller address {_controllerAddress}");
        _nameHelper.SetTargetAddress(_controllerAddress);
        _nameHelper.Start();

        _connectionItem = new ToolStripMenuItem("Геймпад: не подключён") { Enabled = false };
        _batteryItem = new ToolStripMenuItem("Батарея: —") { Enabled = false };
        _xinputItem = new ToolStripMenuItem("Виртуальный Xbox 360: —") { Enabled = false };
        _performanceItem = new ToolStripMenuItem("Поток: —") { Enabled = false };
        _errorItem = new ToolStripMenuItem("") { Enabled = false, Visible = false };
        _autostartItem = new ToolStripMenuItem("Автозапуск") { CheckOnClick = true };
        _disconnectItem = new ToolStripMenuItem("Отключить геймпад") { Enabled = false };
        _disconnectItem.Click += (_, _) => DisconnectController();

        _ledPlayerItem = new ToolStripMenuItem("Игрок 1");
        _ledBatteryItem = new ToolStripMenuItem("Уровень заряда");
        _ledWaveItem = new ToolStripMenuItem("Волна");
        _ledBounceItem = new ToolStripMenuItem("Змейка");
        _ledPulseItem = new ToolStripMenuItem("Пульс");
        _ledOffItem = new ToolStripMenuItem("Выкл");
        _ledPlayerItem.Click += (_, _) => _engine.SetLedMode(Ds3LedMode.Player1);
        _ledBatteryItem.Click += (_, _) => _engine.SetLedMode(Ds3LedMode.Battery);
        _ledWaveItem.Click += (_, _) => _engine.SetLedMode(Ds3LedMode.Wave);
        _ledBounceItem.Click += (_, _) => _engine.SetLedMode(Ds3LedMode.Bounce);
        _ledPulseItem.Click += (_, _) => _engine.SetLedMode(Ds3LedMode.Pulse);
        _ledOffItem.Click += (_, _) => _engine.SetLedMode(Ds3LedMode.Off);
        _ledMenu = new ToolStripMenuItem("LED");
        _ledMenu.DropDownItems.AddRange(new ToolStripItem[]
        {
            _ledPlayerItem,
            _ledBatteryItem,
            _ledWaveItem,
            _ledBounceItem,
            _ledPulseItem,
            _ledOffItem,
        });

        _menu = new ContextMenuStrip();
        _menu.Items.AddRange(new ToolStripItem[]
        {
            _connectionItem,
            _batteryItem,
            _xinputItem,
            _performanceItem,
            _errorItem,
            new ToolStripSeparator(),
            MakeItem("Показать статус", (_, _) => ShowStatus()),
            MakeItem("Проверить XInput", (_, _) => ShowTest()),
            _disconnectItem,
            _ledMenu,
            MakeItem("Как подключить", (_, _) => Guide.ShowInstructions(_statusForm)),
            _autostartItem,
            MakeItem("Открыть папку с логами", (_, _) => OpenLogsFolder()),
            new ToolStripSeparator(),
            MakeItem("Выход", (_, _) => ExitApplication()),
        });

        _autostartItem.Click += (_, _) =>
        {
            try
            {
                Autostart.Set(_autostartItem.Checked);
                _log.Info($"Autostart {(_autostartItem.Checked ? "enabled" : "disabled")}");
            }
            catch (Exception ex)
            {
                _log.Error("Autostart change failed: " + ex.Message);
                MessageBox.Show(ex.Message, "DS3Bridge", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };
        _autostartItem.Checked = Autostart.IsEnabled();

        _notifyIcon = new NotifyIcon
        {
            Icon = _icon,
            Text = "DS3Bridge",
            Visible = true,
            ContextMenuStrip = _menu,
        };
        _notifyIcon.DoubleClick += (_, _) => ShowStatus();

        _timer = new System.Windows.Forms.Timer { Interval = 500 };
        _timer.Tick += (_, _) => OnTimer();
        _timer.Start();

        _engine.Start();

        if (!IsFirstRunDone())
        {
            _firstRunTimer = new System.Windows.Forms.Timer { Interval = 2500 };
            _firstRunTimer.Tick += (_, _) =>
            {
                _firstRunTimer?.Stop();
                _firstRunTimer?.Dispose();
                _firstRunTimer = null;
                if (IsFirstRunDone()) return;
                MarkFirstRunDone();
                if (!_engine.GetStatus().ControllerConnected)
                    Guide.ShowInstructions(_statusForm);
            };
            _firstRunTimer.Start();
        }

        if (showOnStart)
            ShowStatus();
    }

    private static ToolStripMenuItem MakeItem(string text, EventHandler onClick)
    {
        var item = new ToolStripMenuItem(text);
        item.Click += onClick;
        return item;
    }

    private static Icon LoadIcon()
    {
        try
        {
            return Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? SystemIcons.Application;
        }
        catch
        {
            return SystemIcons.Application;
        }
    }

    private void OnTimer()
    {
        if (_showEvent.WaitOne(0))
            ShowStatus();

        BridgeStatus status = _engine.GetStatus();
        bool connected = status.ControllerConnected;
        _nameHelper.SetConnected(connected);
        _disconnectItem.Enabled = connected;

        Ds3LedMode ledMode = _engine.GetLedMode();
        _ledPlayerItem.Checked = ledMode == Ds3LedMode.Player1;
        _ledBatteryItem.Checked = ledMode == Ds3LedMode.Battery;
        _ledWaveItem.Checked = ledMode == Ds3LedMode.Wave;
        _ledBounceItem.Checked = ledMode == Ds3LedMode.Bounce;
        _ledPulseItem.Checked = ledMode == Ds3LedMode.Pulse;
        _ledOffItem.Checked = ledMode == Ds3LedMode.Off;

        if (status.Transport == ControllerTransport.Usb)
        {
            string? address = BluetoothNameHelper.Normalize(status.DeviceAddress);
            if (address is not null &&
                !string.Equals(address, _controllerAddress, StringComparison.OrdinalIgnoreCase))
            {
                _controllerAddress = address;
                StorePairedAddress(address);
                _nameHelper.SetTargetAddress(address);
                _engine.SetKnownControllerAddress(address);
                _log.Info($"Paired controller address stored: {address}");
            }
        }

        if (_baselineSet && connected && !_wasConnected)
        {
            string via = status.Transport == ControllerTransport.Usb ? "USB" : "Bluetooth";
            string battery = status.BatteryPercent > 0 ? $" Батарея {status.BatteryPercent}%." : string.Empty;
            _notifyIcon.ShowBalloonTip(2500, "DS3Bridge", $"Геймпад подключён по {via}.{battery}", ToolTipIcon.Info);
        }
        _baselineSet = true;
        _wasConnected = connected;

        _connectionItem.Text = connected
            ? $"Геймпад: {(status.Transport == ControllerTransport.Usb ? "USB" : "Bluetooth")}"
            : "Геймпад: не подключён";
        _batteryItem.Text = connected
            ? $"Батарея: {status.BatteryPercent}%{(status.IsCharging ? " (зарядка)" : "")}"
            : "Батарея: —";
        _xinputItem.Text = status.VirtualPadConnected
            ? "Виртуальный Xbox 360: подключён"
            : "Виртуальный Xbox 360: не подключён";
        _performanceItem.Text = $"Поток: {status.ReportRateHz:F0} Гц, обработка {status.AverageProcessingMs:F2} мс";

        if (status.LastError is { Length: > 0 } error)
        {
            _errorItem.Text = "Ошибка: " + (error.Length > 60 ? error[..60] + "…" : error);
            _errorItem.Visible = true;
        }
        else
        {
            _errorItem.Visible = false;
        }

        string tooltip = connected
            ? $"DS3Bridge: {(status.Transport == ControllerTransport.Usb ? "USB" : "BT")} {status.BatteryPercent}%"
            : "DS3Bridge: геймпад не подключён";
        if (tooltip.Length > 63) tooltip = tooltip[..63];
        if (!string.Equals(_lastTooltip, tooltip, StringComparison.Ordinal))
        {
            _notifyIcon.Text = tooltip;
            _lastTooltip = tooltip;
        }
    }

    private void ShowStatus()
    {
        if (_statusForm is null || _statusForm.IsDisposed)
            _statusForm = new StatusForm(_engine, ShowTest, () => Guide.ShowInstructions(_statusForm), DisconnectController);
        _statusForm.Show();
        if (_statusForm.WindowState == FormWindowState.Minimized)
            _statusForm.WindowState = FormWindowState.Normal;
        _statusForm.Activate();
    }

    private void ShowTest()
    {
        if (_testForm is null || _testForm.IsDisposed)
            _testForm = new XInputTestForm();
        _testForm.Show();
        if (_testForm.WindowState == FormWindowState.Minimized)
            _testForm.WindowState = FormWindowState.Normal;
        _testForm.Activate();
    }

    private void DisconnectController()
    {
        BridgeStatus status = _engine.GetStatus();
        if (!status.ControllerConnected)
            return;
        if (!_engine.DisconnectController())
            return;

        string hint = status.Transport == ControllerTransport.Usb
            ? "Выдерни и вставь USB-кабель, чтобы подключить снова."
            : "Нажми PS, чтобы подключить снова.";
        _notifyIcon.ShowBalloonTip(2200, "DS3Bridge", "Геймпад отключён. " + hint, ToolTipIcon.Info);
    }

    private void OpenLogsFolder()
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", _log.LogDirectory) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _log.Error("Open logs folder failed: " + ex.Message);
        }
    }

    private static bool IsFirstRunDone()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\DS3Bridge", writable: false);
        return key?.GetValue("FirstRunDone") is int value && value != 0;
    }

    private static void MarkFirstRunDone()
    {
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\DS3Bridge");
        key.SetValue("FirstRunDone", 1, RegistryValueKind.DWord);
    }

    private static string? LoadPairedAddress()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\DS3Bridge", writable: false);
        return BluetoothNameHelper.Normalize(key?.GetValue("PairedAddress") as string);
    }

    private static void StorePairedAddress(string address)
    {
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\DS3Bridge");
        key.SetValue("PairedAddress", address, RegistryValueKind.String);
    }

    private void ExitApplication()
    {
        if (_exiting) return;
        _exiting = true;
        _timer.Stop();
        _notifyIcon.Visible = false;
        _nameHelper.Dispose();
        _engine.Stop();
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Stop();
            _timer.Dispose();
            _firstRunTimer?.Stop();
            _firstRunTimer?.Dispose();
            _statusForm?.AllowCloseAndClose();
            _statusForm?.Dispose();
            _testForm?.Dispose();
            _nameHelper.Dispose();
            _engine.Dispose();
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _menu.Dispose();
            _showEvent.Dispose();
            _icon.Dispose();
        }
        base.Dispose(disposing);
    }
}
