using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using Microsoft.Win32;

namespace TypingSpeedTracker
{
    /// <summary>
    /// 开机静默自启管理器：
    /// 优先通过 Windows 任务计划程序创建当前用户“登录时零延迟(PT0S)、正常优先级(4)”的免管理员任务，
    /// 彻底绕开 Windows 10/11 对 HKCU\...\Run 注册表启动项的延迟节流与排队；
    /// 若系统禁用了计划任务服务，则自动回退到 HKCU\...\Run。
    /// </summary>
    public static class AutoStartManager
    {
        private const string RunRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AppValueName = "TypingSpeedTracker";
        private const string TaskName = "TypingSpeedTracker";

        public static bool IsEnabled()
        {
            if (IsScheduledTaskEnabled())
            {
                return true;
            }
            return IsLegacyRunKeyEnabled();
        }

        public static bool SetEnabled(bool enable, string executablePath)
        {
            if (enable)
            {
                bool taskOk = TrySetScheduledTask(true, executablePath);
                if (taskOk)
                {
                    // 清理旧版 Run 注册表项，避免开机重复启动或被拖慢
                    TrySetLegacyRunKey(false, executablePath);
                    return true;
                }
                // 计划任务服务不可用时平滑回退到注册表 Run
                return TrySetLegacyRunKey(true, executablePath);
            }
            else
            {
                bool taskOk = TrySetScheduledTask(false, executablePath);
                bool runOk = TrySetLegacyRunKey(false, executablePath);
                return taskOk || runOk;
            }
        }

        /// <summary>
        /// 若检测到旧版本遗留的 HKCU\...\Run 启动项，自动无缝升级为零延迟登录计划任务。
        /// </summary>
        public static void MigrateLegacyRunKeyIfNeeded(string executablePath)
        {
            if (!IsLegacyRunKeyEnabled())
            {
                return;
            }
            if (TrySetScheduledTask(true, executablePath))
            {
                TrySetLegacyRunKey(false, executablePath);
            }
        }

        private static bool IsScheduledTaskEnabled()
        {
            try
            {
                Type schedType = Type.GetTypeFromProgID("Schedule.Service");
                if (schedType == null) return false;

                dynamic service = Activator.CreateInstance(schedType);
                try
                {
                    service.Connect();
                    dynamic rootFolder = service.GetFolder(@"\");
                    dynamic task = rootFolder.GetTask(TaskName);
                    if (task == null) return false;
                    bool enabled = (bool)task.Enabled;
                    Marshal.FinalReleaseComObject(task);
                    Marshal.FinalReleaseComObject(rootFolder);
                    return enabled;
                }
                finally
                {
                    Marshal.FinalReleaseComObject(service);
                }
            }
            catch
            {
                return false;
            }
        }

        private static bool TrySetScheduledTask(bool enable, string executablePath)
        {
            try
            {
                Type schedType = Type.GetTypeFromProgID("Schedule.Service");
                if (schedType == null) return false;

                dynamic service = Activator.CreateInstance(schedType);
                try
                {
                    service.Connect();
                    dynamic rootFolder = service.GetFolder(@"\");
                    try
                    {
                        if (!enable)
                        {
                            try
                            {
                                rootFolder.DeleteTask(TaskName, 0);
                            }
                            catch (FileNotFoundException)
                            {
                            }
                            catch (COMException)
                            {
                            }
                            return true;
                        }

                        string currentUser = WindowsIdentity.GetCurrent().Name;
                        dynamic td = service.NewTask(0);
                        td.RegistrationInfo.Description = "打字速度记录器 - 登录后零延迟静默后台启动";

                        // TASK_LOGON_INTERACTIVE_TOKEN = 3, TASK_RUNLEVEL_LUA = 0 (免管理员)
                        td.Principal.UserId = currentUser;
                        td.Principal.LogonType = 3;
                        td.Principal.RunLevel = 0;

                        td.Settings.Enabled = true;
                        td.Settings.DisallowStartIfOnBatteries = false;
                        td.Settings.StopIfGoingOnBatteries = false;
                        td.Settings.ExecutionTimeLimit = "PT0S";      // 永不因超时被强停
                        td.Settings.Priority = 4;                     // Normal 优先级（默认 7 偏低）
                        td.Settings.MultipleInstances = 2;            // TASK_INSTANCES_IGNORE_NEW
                        td.Settings.StartWhenAvailable = true;

                        // TASK_TRIGGER_LOGON = 9
                        dynamic trigger = td.Triggers.Create(9);
                        trigger.Id = "LogonTrigger";
                        trigger.UserId = currentUser;
                        trigger.Delay = "PT0S";                       // 零延迟立即启动
                        trigger.Enabled = true;

                        // TASK_ACTION_EXEC = 0
                        dynamic action = td.Actions.Create(0);
                        action.Path = executablePath;
                        action.Arguments = "--silent";
                        string workDir = Path.GetDirectoryName(executablePath);
                        if (!string.IsNullOrEmpty(workDir))
                        {
                            action.WorkingDirectory = workDir;
                        }

                        // TASK_CREATE_OR_UPDATE = 6, TASK_LOGON_INTERACTIVE_TOKEN = 3
                        rootFolder.RegisterTaskDefinition(TaskName, td, 6, null, null, 3, null);
                        return true;
                    }
                    finally
                    {
                        Marshal.FinalReleaseComObject(rootFolder);
                    }
                }
                finally
                {
                    Marshal.FinalReleaseComObject(service);
                }
            }
            catch
            {
                return false;
            }
        }

        private static bool IsLegacyRunKeyEnabled()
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

        private static bool TrySetLegacyRunKey(bool enable, string executablePath)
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
        public static readonly int TaskbarCreatedMessage = RegisterWindowMessage("TaskbarCreated");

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
