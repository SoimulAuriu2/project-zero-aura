using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;
using Microsoft.Win32;

namespace ZeroAura.UI.Shared.Helpers;

/// <summary>
/// Lightweight low-level keyboard hook (WH_KEYBOARD_LL) that intercepts ONLY a bare Windows-key
/// tap (press and release with no other key pressed in between) to open the ZERO AURA Custom Start Menu.
/// Swallows the hardware Win key-up and atomically injects [0xE8 down, 0xE8 up, Win up] so Explorer
/// never opens the native Start Menu alongside ZERO AURA and never leaves the Win key stuck.
/// All injected keys (LLKHF_INJECTED) and every Win+&lt;combo&gt; shortcut pass straight through untouched.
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
    // Only a worn key switch repeats this fast; people tapping quickly manage about 80 ms.
    private const long TriggerDebounceTicks = 40 * TimeSpan.TicksPerMillisecond;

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
    private readonly Action? _onWinKeyDown;
    private readonly LowLevelKeyboardProc _proc;
    private IntPtr _hookId;
    private bool _winDown;
    private bool _comboUsed;
    private long _lastTriggerTicks;
    private bool _disposed;
    private Dispatcher? _hookDispatcher;

    public WindowsKeyHook(Action onWinKeyTap, Func<bool>? shouldSkip = null, Action? onWinKeyDown = null)
    {
        _onWinKeyTap = onWinKeyTap ?? throw new ArgumentNullException(nameof(onWinKeyTap));
        _shouldSkip = shouldSkip;
        _onWinKeyDown = onWinKeyDown;
        _proc = HookCallback;

        // Windows silently removes a low-level hook whose thread answers too slowly, so it must not share the UI thread.
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            InstallHook();
            if (IsInstalled) _hookDispatcher = Dispatcher.CurrentDispatcher;
            ready.Set();
            if (_hookDispatcher == null) return;
            Dispatcher.Run();
            try { UnhookWindowsHookEx(_hookId); } catch { }
            _hookId = IntPtr.Zero;
        })
        {
            IsBackground = true,
            Name = "ZeroAura Win-key hook",
            Priority = ThreadPriority.AboveNormal
        };
        thread.Start();
        ready.Wait();
        SystemEvents.SessionSwitch += OnSessionSwitch;
    }

    /// <summary>Key releases on the lock screen never reach the hook, so a Win key tracked as held is stale.</summary>
    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        _hookDispatcher?.BeginInvoke(new Action(() =>
        {
            _winDown = false;
            _comboUsed = false;
        }));
    }

    private void InstallHook()
    {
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

                // Ignore ALL injected keys so SendInput(Win+B), Win+A, Win+N, and our own mask sequence pass straight through.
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
                            if (!_comboUsed) _onWinKeyDown?.Invoke();
                        }
                    }
                    else if (isKeyUp)
                    {
                        bool trigger = _winDown && !_comboUsed && (_shouldSkip?.Invoke() != true);
                        _winDown = false;
                        _comboUsed = false;

                        if (trigger)
                        {
                            long now = DateTime.UtcNow.Ticks;
                            // Atomically inject [0xE8 down, 0xE8 up, Win up] and swallow the raw hardware WM_KEYUP
                            // so Windows never opens its native Start Menu alongside ZERO AURA.
                            SendMaskAndWinUp((ushort)kb.vkCode);
                            if (now - _lastTriggerTicks >= TriggerDebounceTicks)
                            {
                                _lastTriggerTicks = now;
                                _onWinKeyTap();
                            }
                            return new IntPtr(1);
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

    private static void SendMaskAndWinUp(ushort winVk)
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
                },
                new Input
                {
                    type = InputKeyboard,
                    U = new InputUnion { ki = new KeybdInput { wVk = winVk, dwFlags = KeyEventFKeyUp } }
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
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        _hookDispatcher?.BeginInvokeShutdown(DispatcherPriority.Send);
        GC.SuppressFinalize(this);
    }

    ~WindowsKeyHook() => Dispose();
}
