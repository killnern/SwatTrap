using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SwatTrap.Core;

/// <summary>
/// Макрос клавиш: пока в окне Roblox зажата клавиша-триггер (по умолчанию X), по кругу нажимает
/// заданные клавиши (по умолчанию «io» → i, o, i, o…). Работает только когда Roblox на переднем плане.
/// Перехват клавиатуры — низкоуровневый хук Windows (WH_KEYBOARD_LL) в потоке интерфейса SwatTrap,
/// нажатия — SendInput со скан-кодами (так их видит Roblox).
/// </summary>
public static class KeyMacro
{
    private static IntPtr _hook;
    private static HookProc? _proc; // держим ссылку, иначе сборщик мусора уберёт делегат
    private static volatile bool _held;
    private static volatile int _trigger;
    private static volatile ushort[] _keys = Array.Empty<ushort>();
    private static volatile int _delayMs = 5;
    private static readonly AutoResetEvent Wake = new(false);
    private static Thread? _worker;

    /// <summary>Включает, выключает или перенастраивает макрос по настройкам. Вызывать из потока интерфейса.</summary>
    public static void Configure(Settings s)
    {
        var keys = (s.MacroKeys ?? "").Select(ToVk).Where(v => v != 0).ToArray();
        bool on = s.MacroEnabled && s.MacroTriggerKey > 0 && keys.Length > 0;
        _trigger = s.MacroTriggerKey;
        _keys = keys;
        _delayMs = Math.Clamp(s.MacroDelayMs, 0, 1000);

        if (on && _hook == IntPtr.Zero)
        {
            _proc = HookCallback;
            _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
            if (_hook == IntPtr.Zero)
            {
                Log.Write($"Макрос: не удалось поставить хук клавиатуры (ошибка {Marshal.GetLastWin32Error()})");
                return;
            }
            _worker ??= new Thread(WorkerLoop) { IsBackground = true, Name = "SwatTrap macro", Priority = ThreadPriority.AboveNormal };
            if (!_worker.IsAlive) _worker.Start();
            Log.Write($"Макрос включён: клавиша 0x{_trigger:X2}, нажимает «{s.MacroKeys}», задержка {_delayMs} мс");
        }
        else if (!on && _hook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
            _held = false;
            Log.Write("Макрос выключен");
        }
    }

    public static bool Enabled => _hook != IntPtr.Zero;

    /// <summary>Символ → виртуальная клавиша (без модификаторов).</summary>
    private static ushort ToVk(char c)
    {
        short r = VkKeyScan(c);
        return r == -1 ? (ushort)0 : (ushort)(r & 0xFF);
    }

    private static IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            // Свои же нажатия (и любые программные) не считаем.
            if ((k.flags & LLKHF_INJECTED) == 0 && k.vkCode == _trigger)
            {
                int msg = (int)wParam;
                if (msg is WM_KEYDOWN or WM_SYSKEYDOWN)
                {
                    if (!_held && RobloxInFront())
                    {
                        _held = true;
                        Wake.Set();
                    }
                }
                else if (msg is WM_KEYUP or WM_SYSKEYUP)
                {
                    _held = false;
                }
            }
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private static void WorkerLoop()
    {
        while (true)
        {
            Wake.WaitOne();
            timeBeginPeriod(1);
            try
            {
                while (_held)
                {
                    foreach (var vk in _keys)
                    {
                        if (!_held) break;
                        Press(vk, down: true);
                        Pause();
                        Press(vk, down: false);
                        Pause();
                    }
                    // Ушёл из Roblox — не печатаем в другие окна.
                    if (!RobloxInFront()) _held = false;
                }
            }
            catch (Exception ex)
            {
                Log.Write($"Макрос: {ex.Message}");
                _held = false;
            }
            finally
            {
                timeEndPeriod(1);
            }
        }
    }

    private static void Pause()
    {
        if (_delayMs > 0) Thread.Sleep(_delayMs);
        else Thread.Yield();
    }

    private static IntPtr _lastFront;
    private static bool _lastFrontIsRoblox;

    private static bool RobloxInFront()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return false;
        if (hwnd == _lastFront) return _lastFrontIsRoblox;
        bool roblox = false;
        try
        {
            GetWindowThreadProcessId(hwnd, out uint pid);
            using var p = Process.GetProcessById((int)pid);
            roblox = p.ProcessName.Equals("RobloxPlayerBeta", StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException) { }
        catch (InvalidOperationException) { }
        _lastFront = hwnd;
        _lastFrontIsRoblox = roblox;
        return roblox;
    }

    private static void Press(ushort vk, bool down)
    {
        var input = new INPUT
        {
            type = INPUT_KEYBOARD,
            u = new InputUnion
            {
                ki = new KEYBDINPUT
                {
                    wVk = 0,
                    wScan = (ushort)MapVirtualKey(vk, 0),
                    dwFlags = KEYEVENTF_SCANCODE | (down ? 0u : KEYEVENTF_KEYUP),
                },
            },
        };
        SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());
    }

    // ───────────── WinAPI ─────────────

    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105;
    private const uint LLKHF_INJECTED = 0x10;
    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_KEYUP = 0x2, KEYEVENTF_SCANCODE = 0x8;

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT { public int vkCode; public int scanCode; public uint flags; public uint time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }

    // Объединение нужно, чтобы размер INPUT совпал с Windows (40 байт в x64).
    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT { public uint type; public InputUnion u; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint uCode, uint uMapType);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern short VkKeyScan(char ch);

    [DllImport("winmm.dll")]
    private static extern uint timeBeginPeriod(uint ms);

    [DllImport("winmm.dll")]
    private static extern uint timeEndPeriod(uint ms);
}
