using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ZeroAura.UI.Shared.Helpers;

/// <summary>
/// Lightweight low-level keyboard hook (WH_KEYBOARD_LL) that intercepts ONLY a bare Windows-key
/// tap (press and release with no other key pressed in between) to open the ZERO AURA Custom Start Menu.
/// All injected keys (LLKHF_INJECTED) and every Win+&lt;combo&gt; shortcut (Win+D, Win+E, Win+R, Win+L,
/// Win+V, Win+Tab, Win+Shift+S, Win+A, Win+N, Win+B, etc.) pass straight through untouched.
/// </summary>
public sealed class WindowsKeyHook : IDisposable
{
    private const int WhKeyboardLl = 13;
    private const int WmKeyDown = 0x0100;
    private const int WmKeyUp = 0x0101;
    private const int WmSysKeyDown = 0x0104;
    private const int WmSysKeyUp = 0x0105;
    private const uint VkLwin = 0x5B;
    private const uint VkRwin = 0x5C;
    private const ushort VkMaskUnassigned = 0xE8;
    private const uint LlkhfInjected = 0x10;
    private const uint InputKeyboard = 1;
    private const uint KeyEventFKeyUp = 0x0002;

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KbdLlHookStruct
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public KeybdInput ki;
        [FieldOffset(0)] public MouseInput mi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeybdInput
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookExW(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? lpModuleName);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, Input[] pInputs, int cbSize);

    private readonly Action _onWinKeyTap;
    private readonly Func<bool>? _shouldSkip;
    private readonly LowLevelKeyboardProc _proc;
    private IntPtr _hookId;
    private bool _winDown;
    private bool _comboUsed;
    private bool _disposed;

    public WindowsKeyHook(Action onWinKeyTap, Func<bool>? shouldSkip = null)
    {
        _onWinKeyTap = onWinKeyTap ?? throw new ArgumentNullException(nameof(onWinKeyTap));
        _shouldSkip = shouldSkip;
        _proc = HookCallback;

        try
        {
            using var proc = Process.GetCurrentProcess();
            using var mod = proc.MainModule;
            IntPtr hMod = mod != null ? GetModuleHandleW(mod.ModuleName) : IntPtr.Zero;
            _hookId = SetWindowsHookExW(WhKeyboardLl, _proc, hMod, 0);
        }
        catch
        {
            _hookId = IntPtr.Zero;
        }
    }

    public bool IsInstalled => _hookId != IntPtr.Zero;

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && lParam != IntPtr.Zero)
        {
            try
            {
                var kb = Marshal.PtrToStructure<KbdLlHookStruct>(lParam);

                // Ignore ALL injected keys so SendInput(Win+B), Win+A, Win+N, etc. never trigger this hook.
                if ((kb.flags & LlkhfInjected) != 0)
                {
                    return CallNextHookEx(_hookId, nCode, wParam, lParam);
                }

                int msg = wParam.ToInt32();
                bool isKeyDown = msg == WmKeyDown || msg == WmSysKeyDown;
                bool isKeyUp = msg == WmKeyUp || msg == WmSysKeyUp;
                bool isWinKey = kb.vkCode == VkLwin || kb.vkCode == VkRwin;

                if (isWinKey)
                {
                    if (isKeyDown)
                    {
                        if (!_winDown)
                        {
                            _winDown = true;
                            _comboUsed = _shouldSkip?.Invoke() == true;
                        }
                    }
                    else if (isKeyUp)
                    {
                        bool trigger = _winDown && !_comboUsed && (_shouldSkip?.Invoke() != true);
                        _winDown = false;
                        _comboUsed = false;

                        if (trigger)
                        {
                            // Tap an unassigned virtual key (0xE8) so Explorer suppresses the native Start Menu
                            // cleanly while letting the Win key-up pass through normally (never sticks Win down).
                            SendUnassignedMaskKey();
                            _onWinKeyTap();
                        }
                    }
                }
                else if (isKeyDown && _winDown)
                {
                    // Any non-Win key pressed while Win is held marks a native Win+combo shortcut.
                    _comboUsed = true;
                }
            }
            catch
            {
                // Never break keyboard input on an unexpected error.
            }
        }

        return CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    private static void SendUnassignedMaskKey()
    {
        try
        {
            var inputs = new[]
            {
                new Input
                {
                    type = InputKeyboard,
                    U = new InputUnion { ki = new KeybdInput { wVk = VkMaskUnassigned, dwFlags = 0 } }
                },
                new Input
                {
                    type = InputKeyboard,
                    U = new InputUnion { ki = new KeybdInput { wVk = VkMaskUnassigned, dwFlags = KeyEventFKeyUp } }
                }
            };
            SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
        }
        catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_hookId != IntPtr.Zero)
        {
            try { UnhookWindowsHookEx(_hookId); } catch { }
            _hookId = IntPtr.Zero;
        }
        GC.SuppressFinalize(this);
    }

    ~WindowsKeyHook() => Dispose();
}
