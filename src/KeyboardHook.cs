using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TypingSpeedTracker
{
    /// <summary>
    /// 轻量级 Win32 低级键盘钩子封装。
    /// 回调内仅做极轻量的虚拟键码分类与时间戳转发，绝不读写磁盘，也不记录任何文本内容。
    /// </summary>
    public sealed class KeyboardHook : IDisposable
    {
        private const int WH_KEYBOARD_LL = 13;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_KEYUP = 0x0101;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int WM_SYSKEYUP = 0x0105;

        private const int VK_CONTROL = 0x11;
        private const int VK_MENU = 0x12; // Alt
        private const int VK_LWIN = 0x5B;
        private const int VK_RWIN = 0x5C;
        private const uint LLKHF_INJECTED = 0x00000010;

        private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct KBDLLHOOKSTRUCT
        {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public UIntPtr dwExtraInfo;
        }

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        private readonly SpeedEngine _engine;
        private readonly Stopwatch _clock;
        private readonly LowLevelKeyboardProc _procDelegate;
        private IntPtr _hookId = IntPtr.Zero;
        private bool _disposed;

        public KeyboardHook(SpeedEngine engine, Stopwatch clock)
        {
            _engine = engine;
            _clock = clock;
            _procDelegate = HookCallback;
        }

        public bool IsInstalled
        {
            get { return _hookId != IntPtr.Zero; }
        }

        public void Install()
        {
            if (_hookId != IntPtr.Zero)
            {
                return;
            }

            using (Process curProcess = Process.GetCurrentProcess())
            using (ProcessModule curModule = curProcess.MainModule)
            {
                IntPtr moduleHandle = curModule != null ? GetModuleHandle(curModule.ModuleName) : IntPtr.Zero;
                _hookId = SetWindowsHookEx(WH_KEYBOARD_LL, _procDelegate, moduleHandle, 0);
            }
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                int msg = wParam.ToInt32();
                if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN || msg == WM_KEYUP || msg == WM_SYSKEYUP)
                {
                    KBDLLHOOKSTRUCT kb = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));

                    // 忽略程序模拟注入的按键（如自动化脚本/按键精灵/剪贴板工具），只统计真实手动打字
                    if ((kb.flags & LLKHF_INJECTED) == 0)
                    {
                        int vk = (int)kb.vkCode;
                        if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN)
                        {
                            bool modifierHeld = IsKeyPressed(VK_CONTROL) ||
                                                IsKeyPressed(VK_MENU) ||
                                                IsKeyPressed(VK_LWIN) ||
                                                IsKeyPressed(VK_RWIN);
                            _engine.OnKeyDown(vk, modifierHeld, _clock.Elapsed.TotalSeconds, DateTime.Now);
                        }
                        else
                        {
                            _engine.OnKeyUp(vk);
                        }
                    }
                }
            }

            return CallNextHookEx(_hookId, nCode, wParam, lParam);
        }

        private static bool IsKeyPressed(int vk)
        {
            return (GetAsyncKeyState(vk) & 0x8000) != 0;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            if (_hookId != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_hookId);
                _hookId = IntPtr.Zero;
            }
        }
    }
}
