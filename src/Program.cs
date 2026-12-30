using System;
using System.IO;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TypingSpeedTracker
{
    internal static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("shcore.dll")]
        private static extern int SetProcessDpiAwareness(int awareness);

        private const int ProcessPerMonitorDpiAware = 2;

        [STAThread]
        private static void Main(string[] args)
        {
            bool startSilent = false;
            bool showOnStart = false;
            string dataDirOverride = null;
            string mutexName = "Local\\TypingSpeedTracker_SingleInstance_v1";

            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i];
                    if (string.Equals(a, "--silent", StringComparison.OrdinalIgnoreCase))
                    {
                        startSilent = true;
                    }
                    else if (string.Equals(a, "--show", StringComparison.OrdinalIgnoreCase))
                    {
                        showOnStart = true;
                    }
                    else if (string.Equals(a, "--data-dir", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    {
                        dataDirOverride = args[++i];
                        mutexName = "Local\\TypingSpeedTracker_CustomInstance_" + Math.Abs(dataDirOverride.ToLowerInvariant().GetHashCode());
                    }
                }
            }

            using (SingleInstanceGuard guard = new SingleInstanceGuard(mutexName))
            {
                if (!guard.IsPrimaryInstance)
                {
                    // 已经在后台静默运行，直接唤起统计看板窗口
                    SingleInstanceGuard.NotifyPrimaryToShowDashboard();
                    return;
                }

                string dataDir = StatsStorage.ResolveDataDirectory(dataDirOverride);

                // 开启 .NET 多核后台 JIT 缓存：记录首次启动热点，后续开机多线程并行预编译以大幅缩短冷启动耗时
                try
                {
                    ProfileOptimization.SetProfileRoot(dataDir);
                    ProfileOptimization.StartProfile("startup.profile");
                }
                catch
                {
                }

                EnableHighDpi();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                string exePath = Application.ExecutablePath;

                Application.ThreadException += delegate (object s, System.Threading.ThreadExceptionEventArgs e)
                {
                    LogCrash(dataDir, e.Exception);
                };
                AppDomain.CurrentDomain.UnhandledException += delegate (object s, UnhandledExceptionEventArgs e)
                {
                    LogCrash(dataDir, e.ExceptionObject as Exception);
                };

                TrayAppContext context = new TrayAppContext(dataDir, exePath, startSilent, showOnStart);
                Application.Run(context);
            }
        }

        private static void LogCrash(string dataDir, Exception ex)
        {
            if (ex == null) return;
            try
            {
                string logPath = Path.Combine(dataDir, "error.log");
                string line = string.Format("[{0:yyyy-MM-dd HH:mm:ss}] {1}\r\n\r\n", DateTime.Now, ex);
                File.AppendAllText(logPath, line);
            }
            catch
            {
            }
        }

        private static void EnableHighDpi()
        {
            try
            {
                SetProcessDpiAwareness(ProcessPerMonitorDpiAware);
            }
            catch
            {
                try
                {
                    SetProcessDPIAware();
                }
                catch
                {
                }
            }
        }
    }
}
