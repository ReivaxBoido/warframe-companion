using System.Runtime.InteropServices;
using WarframeCompanion.Core.Config;

namespace WarframeCompanion.App.Hotkey;

internal sealed class GlobalHotkeyManager : NativeWindow, IDisposable
{
    private const int WmHotkey = 0x0312;
    private const int LookupHotkeyId = 1;
    private const int DismissHotkeyId = 2;
    private const uint ModNoRepeat = 0x4000;
    private const uint VirtualKeyEscape = 0x1B;

    private bool _lookupRegistered;
    private bool _dismissRegistered;
    private bool _disposed;

    public GlobalHotkeyManager()
    {
        CreateHandle(new CreateParams());
    }

    public event EventHandler? LookupHotkeyPressed;
    public event EventHandler? DismissHotkeyPressed;

    public bool TryRegisterLookupHotkey(HotkeySpec spec)
    {
        UnregisterLookupHotkey();
        var modifiers = (uint)spec.Modifiers | ModNoRepeat;
        _lookupRegistered = RegisterHotKey(Handle, LookupHotkeyId, modifiers, (uint)spec.VirtualKeyCode);
        return _lookupRegistered;
    }

    public void SetDismissHotkeyEnabled(bool enabled)
    {
        if (enabled && !_dismissRegistered)
        {
            _dismissRegistered = RegisterHotKey(Handle, DismissHotkeyId, ModNoRepeat, VirtualKeyEscape);
        }
        else if (!enabled && _dismissRegistered)
        {
            UnregisterHotKey(Handle, DismissHotkeyId);
            _dismissRegistered = false;
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmHotkey)
        {
            var id = m.WParam.ToInt32();
            if (id == LookupHotkeyId)
            {
                LookupHotkeyPressed?.Invoke(this, EventArgs.Empty);
            }
            else if (id == DismissHotkeyId)
            {
                DismissHotkeyPressed?.Invoke(this, EventArgs.Empty);
            }
        }

        base.WndProc(ref m);
    }

    private void UnregisterLookupHotkey()
    {
        if (_lookupRegistered)
        {
            UnregisterHotKey(Handle, LookupHotkeyId);
            _lookupRegistered = false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        UnregisterLookupHotkey();
        SetDismissHotkeyEnabled(false);
        DestroyHandle();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
