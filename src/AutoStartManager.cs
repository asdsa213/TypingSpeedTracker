using System;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace TypingSpeedTracker
{
    public static class AutoStartManager
    {
        private const string RunRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AppValueName = "TypingSpeedTracker";

        public static bool IsEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, false))
                {
                    if (key == null) return false;
                    object val = key.GetValue(AppValueName);
                    return val != null && !string.IsNullOrWhiteSpace(val.ToString());
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool SetEnabled(bool enable, string executablePath)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, true))
                {
                    if (key == null) return false;
                    if (enable)
                    {
                        string command = string.Format("\"{0}\" --silent", executablePath);
                        key.SetValue(AppValueName, command, RegistryValueKind.String);
                    }
                    else
                    {
                        if (key.GetValue(AppValueName) != null)
                        {
                            key.DeleteValue(AppValueName, false);
                        }
                    }
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }
    }

    public sealed class SingleInstanceGuard : IDisposable
    {
        private const int HWND_BROADCAST = 0xffff;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int RegisterWindowMessage(string message);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr wparam, IntPtr lparam);

        public static readonly int ShowDashboardMessage = RegisterWindowMessage("WM_TYPING_SPEED_TRACKER_SHOW_DASHBOARD");

        private Mutex _mutex;
        public bool IsPrimaryInstance { get; private set; }

        public SingleInstanceGuard(string mutexName)
        {
            bool createdNew;
            _mutex = new Mutex(true, mutexName, out createdNew);
            IsPrimaryInstance = createdNew;
        }

        public static void NotifyPrimaryToShowDashboard()
        {
            PostMessage((IntPtr)HWND_BROADCAST, ShowDashboardMessage, IntPtr.Zero, IntPtr.Zero);
        }

        public void Dispose()
        {
            if (_mutex != null)
            {
                if (IsPrimaryInstance)
                {
                    try { _mutex.ReleaseMutex(); }
                    catch { }
                }
                _mutex.Dispose();
                _mutex = null;
            }
        }
    }
}
