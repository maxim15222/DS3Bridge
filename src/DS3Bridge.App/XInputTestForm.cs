using System.Drawing;

namespace DS3Bridge.App;

internal sealed class XInputTestForm : Form
{
    private static readonly Color Ink = Color.FromArgb(17, 24, 39);
    private static readonly Color Muted = Color.FromArgb(100, 116, 139);
    private static readonly Color FormBack = Color.FromArgb(245, 247, 251);

    private readonly Label _statusLabel;
    private readonly GamepadPreview _preview;
    private readonly System.Windows.Forms.Timer _timer;
    private readonly Font _titleFont = new("Segoe UI", 18f, FontStyle.Bold);
    private readonly Font _subtitleFont = new("Segoe UI", 9.5f);
    private readonly Font _statusFont = new("Segoe UI", 9.5f, FontStyle.Bold);
    private readonly Font _hintFont = new("Segoe UI", 8.5f);

    private bool _connected;
    private uint _slot;

    public XInputTestForm()
    {
        Text = "DS3Bridge — проверка XInput";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        ClientSize = new Size(820, 620);
        BackColor = FormBack;
        DoubleBuffered = true;
        try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!); } catch { }

        var title = new Label
        {
            Text = "Проверка XInput",
            Font = _titleFont,
            ForeColor = Ink,
            AutoSize = true,
            Location = new Point(24, 18),
            BackColor = Color.Transparent,
        };

        var subtitle = new Label
        {
            Text = "Виртуальный Xbox 360 · нажимайте кнопки и двигайте стики",
            Font = _subtitleFont,
            ForeColor = Muted,
            AutoSize = true,
            Location = new Point(26, 52),
            BackColor = Color.Transparent,
        };

        _statusLabel = new Label
        {
            Text = "● Поиск...",
            Font = _statusFont,
            ForeColor = Muted,
            AutoSize = false,
            Size = new Size(280, 30),
            TextAlign = ContentAlignment.MiddleRight,
            Location = new Point(ClientSize.Width - 304, 28),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            BackColor = Color.Transparent,
        };

        _preview = new GamepadPreview
        {
            Location = new Point(16, 92),
            Size = new Size(ClientSize.Width - 32, 468),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
        };

        var hint = new Label
        {
            Text = "Яркие элементы — нажаты. LT/RT показывают глубину нажатия, стики — положение.",
            Font = _hintFont,
            ForeColor = Muted,
            AutoSize = true,
            Location = new Point(26, 574),
            Anchor = AnchorStyles.Left | AnchorStyles.Bottom,
            BackColor = Color.Transparent,
        };

        Controls.Add(title);
        Controls.Add(subtitle);
        Controls.Add(_statusLabel);
        Controls.Add(_preview);
        Controls.Add(hint);

        _timer = new System.Windows.Forms.Timer { Interval = 33 };
        _timer.Tick += (_, _) => Poll();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (_timer is null) return;
        if (Visible)
        {
            _timer.Start();
            Poll();
        }
        else
        {
            _timer.Stop();
        }
    }

    private void Poll()
    {
        for (uint slot = 0; slot < 4; slot++)
        {
            if (!XInputApi.TryGetState(slot, out XInputApi.State state))
                continue;

            _preview.UpdateState(true, slot, state.Gamepad, state.PacketNumber);
            if (!_connected || _slot != slot)
            {
                _connected = true;
                _slot = slot;
                _statusLabel.Text = $"● Подключён · слот {slot}";
                _statusLabel.ForeColor = Color.FromArgb(21, 128, 61);
            }
            return;
        }

        _preview.UpdateState(false, 0, default, 0);
        if (_connected || _statusLabel.Text != "● Не найден")
        {
            _connected = false;
            _slot = 0;
            _statusLabel.Text = "● Не найден";
            _statusLabel.ForeColor = Color.FromArgb(185, 28, 28);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer?.Dispose();
            _titleFont.Dispose();
            _subtitleFont.Dispose();
            _statusFont.Dispose();
            _hintFont.Dispose();
        }
        base.Dispose(disposing);
    }
}
