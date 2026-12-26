using WarframeCompanion.Core.Config;

namespace WarframeCompanion.App.Ui;

internal sealed class SettingsDialog : Form
{
    private readonly TextBox _hotkeyBox;
    private readonly Label _hotkeyHintLabel;
    private readonly ComboBox _platformCombo;
    private readonly NumericUpDown _timeoutInput;
    private readonly CheckBox _crossplayCheckBox;
    private string _selectedHotkey;

    public SettingsDialog(AppConfig currentConfig)
    {
        _selectedHotkey = currentConfig.Hotkey;

        Text = "Warframe Relic Overlay — Settings";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(360, 255);

        var hotkeyLabel = new Label
        {
            Text = "Lookup Hotkey:",
            Location = new Point(20, 22),
            AutoSize = true
        };

        _hotkeyBox = new TextBox
        {
            Text = currentConfig.Hotkey,
            ReadOnly = true,
            Location = new Point(155, 18),
            Width = 180
        };
        _hotkeyBox.KeyDown += HandleHotkeyKeyDown;

        _hotkeyHintLabel = new Label
        {
            Text = "Press F1–F12/special key or Ctrl/Alt/Shift + key.",
            Location = new Point(20, 48),
            Width = 320,
            ForeColor = SystemColors.GrayText
        };

        var platformLabel = new Label
        {
            Text = "Platform:",
            Location = new Point(20, 86),
            AutoSize = true
        };

        _platformCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Location = new Point(155, 82),
            Width = 180
        };
        foreach (var platform in AppConfig.AllowedPlatforms)
        {
            _platformCombo.Items.Add(platform);
        }
        _platformCombo.SelectedItem = AppConfig.NormalizePlatform(currentConfig.Platform);

        var timeoutLabel = new Label
        {
            Text = "Auto-hide (seconds):",
            Location = new Point(20, 126),
            AutoSize = true
        };

        _timeoutInput = new NumericUpDown
        {
            Minimum = AppConfig.MinOverlayTimeoutSeconds,
            Maximum = AppConfig.MaxOverlayTimeoutSeconds,
            Value = Math.Clamp(
                currentConfig.OverlayTimeoutSeconds,
                AppConfig.MinOverlayTimeoutSeconds,
                AppConfig.MaxOverlayTimeoutSeconds),
            Location = new Point(155, 122),
            Width = 180
        };

        _crossplayCheckBox = new CheckBox
        {
            Text = "Include cross-platform sellers (Crossplay)",
            Checked = currentConfig.Crossplay,
            AutoSize = true,
            Location = new Point(20, 160)
        };

        var saveButton = new Button
        {
            Text = "Save",
            DialogResult = DialogResult.OK,
            Location = new Point(175, 205),
            Width = 75
        };

        var cancelButton = new Button
        {
            Text = "Cancel",
            DialogResult = DialogResult.Cancel,
            Location = new Point(260, 205),
            Width = 75
        };

        AcceptButton = saveButton;
        CancelButton = cancelButton;

        Controls.AddRange([
            hotkeyLabel,
            _hotkeyBox,
            _hotkeyHintLabel,
            platformLabel,
            _platformCombo,
            timeoutLabel,
            _timeoutInput,
            _crossplayCheckBox,
            saveButton,
            cancelButton
        ]);
    }

    public AppConfig UpdatedConfig => new AppConfig(
        _selectedHotkey,
        _platformCombo.SelectedItem?.ToString() ?? AppConfig.DefaultPlatform,
        (int)_timeoutInput.Value,
        _crossplayCheckBox.Checked).Normalize();

    private void HandleHotkeyKeyDown(object? sender, KeyEventArgs e)
    {
        e.SuppressKeyPress = true;
        e.Handled = true;

        var keyCode = (int)e.KeyCode;
        if (IsModifierOnlyKey(e.KeyCode))
        {
            return;
        }

        var modifiers = HotkeyModifiers.None;
        if (e.Control)
        {
            modifiers |= HotkeyModifiers.Control;
        }

        if (e.Alt)
        {
            modifiers |= HotkeyModifiers.Alt;
        }

        if (e.Shift)
        {
            modifiers |= HotkeyModifiers.Shift;
        }

        if (HotkeyParser.TryFormat(modifiers, keyCode, out var formatted))
        {
            _selectedHotkey = formatted;
            _hotkeyBox.Text = formatted;
            _hotkeyHintLabel.Text = "Hotkey captured.";
            _hotkeyHintLabel.ForeColor = SystemColors.GrayText;
        }
        else
        {
            _hotkeyHintLabel.Text = "Unsupported key. Use F1–F12 or modifier + key.";
            _hotkeyHintLabel.ForeColor = Color.Firebrick;
        }
    }

    private static bool IsModifierOnlyKey(Keys key) =>
        key is Keys.ControlKey or Keys.LControlKey or Keys.RControlKey
            or Keys.Menu or Keys.LMenu or Keys.RMenu
            or Keys.ShiftKey or Keys.LShiftKey or Keys.RShiftKey
            or Keys.LWin or Keys.RWin;
}
