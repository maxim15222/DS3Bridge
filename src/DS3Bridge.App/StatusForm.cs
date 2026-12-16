using System.Drawing;

namespace DS3Bridge.App;

internal sealed class StatusForm : Form
{
    private readonly BridgeEngine _engine;
    private readonly Action _showTest;
    private readonly Action _showGuide;
    private readonly Action _disconnect;
    private readonly Button _disconnectButton;
    private readonly System.Windows.Forms.Timer _timer;
    private readonly Label _connectionValue;
    private readonly Label _transportValue;
    private readonly Label _addressValue;
    private readonly Label _batteryValue;
    private readonly Label _xinputValue;
    private readonly Label _rateValue;
    private readonly Label _processingValue;
    private readonly Label _pairingValue;
    private readonly Label _errorValue;
    private bool _allowClose;

    public StatusForm(BridgeEngine engine, Action showTest, Action showGuide, Action disconnect)
    {
        _engine = engine;
        _showTest = showTest;
        _showGuide = showGuide;
        _disconnect = disconnect;

        Text = "DS3Bridge — статус";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(600, 430);
        try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!); } catch { }

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            Padding = new Padding(18, 14, 18, 8),
            AutoScroll = true,
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var title = new Label
        {
            Text = "DS3Bridge",
            AutoSize = true,
            Font = new Font(Font.FontFamily, 16, FontStyle.Bold),
            Margin = new Padding(0, 0, 0, 2),
        };
        layout.Controls.Add(title, 0, 0);
        layout.SetColumnSpan(title, 2);

        var subtitle = new Label
        {
            Text = "DualShock 3-совместимый геймпад → виртуальный Xbox 360",
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(0, 0, 0, 10),
        };
        layout.Controls.Add(subtitle, 0, 1);
        layout.SetColumnSpan(subtitle, 2);

        _connectionValue = AddRow(layout, 2, "Геймпад:");
        _transportValue = AddRow(layout, 3, "Транспорт:");
        _addressValue = AddRow(layout, 4, "Bluetooth-адрес геймпада:");
        _batteryValue = AddRow(layout, 5, "Батарея:");
        _xinputValue = AddRow(layout, 6, "Виртуальный Xbox 360:");
        _rateValue = AddRow(layout, 7, "Поток репортов:");
        _processingValue = AddRow(layout, 8, "Обработка входа:");
        _pairingValue = AddRow(layout, 9, "Сопряжение:");
        _errorValue = AddRow(layout, 10, "Ошибка:");
        _connectionValue.Font = new Font(Font, FontStyle.Bold);

        var note = new Label
        {
            Text = "* «Обработка входа» — время от получения USB/Bluetooth-репорта до отправки состояния в XInput. " +
                   "Полная задержка дополнительно включает время самого геймпада и радиоканала.",
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            MaximumSize = new Size(560, 0),
            Margin = new Padding(0, 10, 0, 8),
        };
        layout.Controls.Add(note, 0, 11);
        layout.SetColumnSpan(note, 2);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Padding = new Padding(12, 4, 12, 10),
        };
        var closeButton = new Button { Text = "Закрыть", AutoSize = true };
        closeButton.Click += (_, _) => Hide();
        var guideButton = new Button { Text = "Как подключить", AutoSize = true };
        guideButton.Click += (_, _) => _showGuide();
        var testButton = new Button { Text = "Проверить XInput", AutoSize = true };
        testButton.Click += (_, _) => _showTest();
        _disconnectButton = new Button { Text = "Отключить геймпад", AutoSize = true };
        _disconnectButton.Click += (_, _) => _disconnect();
        buttons.Controls.Add(closeButton);
        buttons.Controls.Add(guideButton);
        buttons.Controls.Add(testButton);
        buttons.Controls.Add(_disconnectButton);
        Controls.Add(buttons);
        Controls.Add(layout);

        _timer = new System.Windows.Forms.Timer { Interval = 1000 };
        _timer.Tick += (_, _) => RefreshStatus();
        RefreshStatus();
    }

    private static Label AddRow(TableLayoutPanel layout, int row, string caption)
    {
        var label = new Label
        {
            Text = caption,
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(0, 4, 12, 4),
        };
        var value = new Label
        {
            Text = "—",
            AutoSize = true,
            MaximumSize = new Size(440, 0),
            Margin = new Padding(0, 4, 0, 4),
        };
        layout.Controls.Add(label, 0, row);
        layout.Controls.Add(value, 1, row);
        return value;
    }

    private void RefreshStatus()
    {
        var status = _engine.GetStatus();
        _disconnectButton.Enabled = status.ControllerConnected;
        SetText(_connectionValue, status.ControllerConnected
            ? (status.Transport == ControllerTransport.Usb ? "подключён по USB" : "подключён по Bluetooth")
            : "не подключён");
        SetText(_transportValue, status.Transport switch
        {
            ControllerTransport.Usb => "USB",
            ControllerTransport.Bluetooth => "Bluetooth",
            _ => "—",
        });
        SetText(_addressValue, status.DeviceAddress ?? "—");
        SetText(_batteryValue, status.ControllerConnected
            ? $"{status.BatteryPercent}% {BatteryBar(status.BatteryPercent)}{(status.IsCharging ? " (зарядка)" : "")}"
            : "—");
        Color batteryColor = status.ControllerConnected
            ? (status.IsCharging
                ? Color.DodgerBlue
                : status.BatteryPercent >= 50
                    ? Color.ForestGreen
                    : status.BatteryPercent >= 20
                        ? Color.DarkOrange
                        : Color.Firebrick)
            : SystemColors.ControlText;
        if (_batteryValue.ForeColor != batteryColor)
            _batteryValue.ForeColor = batteryColor;
        SetText(_xinputValue, status.VirtualPadConnected ? "подключён" : "не подключён");
        SetText(_rateValue, $"{status.ReportRateHz:F1} Гц");
        SetText(_processingValue, $"{status.AverageProcessingMs:F2} мс");
        SetText(_pairingValue, status.PairingMessage ?? "—");
        SetText(_errorValue, status.LastError ?? "нет");
        Color errorColor = status.LastError is null ? SystemColors.ControlText : Color.Firebrick;
        if (_errorValue.ForeColor != errorColor)
            _errorValue.ForeColor = errorColor;
    }

    private static void SetText(Label label, string text)
    {
        if (!string.Equals(label.Text, text, StringComparison.Ordinal))
            label.Text = text;
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (_timer is null) return;
        if (Visible)
        {
            RefreshStatus();
            _timer.Start();
        }
        else
        {
            _timer.Stop();
        }
    }

    private static string BatteryBar(int percent)
    {
        int filled = percent >= 100 ? 4 : percent >= 75 ? 3 : percent >= 50 ? 2 : percent > 0 ? 1 : 0;
        return new string('█', filled) + new string('░', 4 - filled);
    }

    public void AllowCloseAndClose()
    {
        _allowClose = true;
        Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_allowClose && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _timer?.Dispose();
        base.Dispose(disposing);
    }
}
