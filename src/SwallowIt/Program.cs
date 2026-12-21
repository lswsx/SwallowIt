using System.Diagnostics;

namespace SwallowIt;

internal static class Program
{
    private const string SingleInstanceName = @"Local\SwallowIt.SingleInstance";
    private const string ElevatedArg = "--elevated";
    private const string RetryHandlePrefix = "--retry-hwnd=";

    private static bool _showingError;
    private static Mutex? _instanceMutex;

    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += OnThreadException;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        var elevatedRestart = args.Any(arg =>
            string.Equals(arg, ElevatedArg, StringComparison.OrdinalIgnoreCase));

        _instanceMutex = new Mutex(initiallyOwned: true, SingleInstanceName, out var isFirstInstance);

        // 提权重启时旧实例正在退出，给它一点时间释放单实例锁，避免误判"已在运行"而自杀。
        if (!isFirstInstance && elevatedRestart)
        {
            for (var attempt = 0; attempt < 50 && !isFirstInstance; attempt++)
            {
                _instanceMutex.Dispose();
                Thread.Sleep(100);
                _instanceMutex = new Mutex(initiallyOwned: true, SingleInstanceName, out isFirstInstance);
            }
        }

        if (!isFirstInstance)
        {
            ActivateExistingInstance();
            _instanceMutex.Dispose();
            _instanceMutex = null;
            return;
        }

        var startHidden = args.Any(arg =>
            string.Equals(arg, "--autostart", StringComparison.OrdinalIgnoreCase));

        var retryHandle = IntPtr.Zero;
        foreach (var arg in args)
        {
            if (arg.StartsWith(RetryHandlePrefix, StringComparison.OrdinalIgnoreCase)
                && long.TryParse(arg[RetryHandlePrefix.Length..], out var handleValue))
            {
                retryHandle = new IntPtr(handleValue);
                break;
            }
        }

        Application.Run(new TrayApp(startHidden, elevatedRestart, retryHandle));
    }

    // 提权重启：必须先释放单实例锁再启动新进程，否则管理员实例会误判"已在运行"而退出。
    // 任何启动失败都要重新拿回锁，保证旧实例继续正常工作。
    public static bool ReleaseAndStartElevated(string arguments)
    {
        try
        {
            var executable = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(executable) || !File.Exists(executable))
            {
                return false;
            }

            var startInfo = new ProcessStartInfo(executable)
            {
                Arguments = arguments,
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = Path.GetDirectoryName(executable) ?? string.Empty
            };

            _instanceMutex?.ReleaseMutex();

            var process = Process.Start(startInfo);
            if (process is null)
            {
                ReacquireInstanceMutex();
                return false;
            }

            return true;
        }
        catch (System.ComponentModel.Win32Exception exception) when (exception.NativeErrorCode == 1223)
        {
            ReacquireInstanceMutex();
            return false;
        }
        catch (Exception exception)
        {
            AppLog.Write("提权重启失败", exception);
            ReacquireInstanceMutex();
            return false;
        }
    }

    private static void ReacquireInstanceMutex()
    {
        _instanceMutex?.Dispose();
        _instanceMutex = new Mutex(initiallyOwned: true, SingleInstanceName, out var acquired);
        if (!acquired)
        {
            _instanceMutex.Dispose();
            _instanceMutex = null;
        }
    }

    private static void ActivateExistingInstance()
    {
        var window = NativeMethods.FindWindow(null, MainForm.WindowTitle);
        if (window == IntPtr.Zero)
        {
            using var process = Process.GetProcessesByName("SwallowIt")
                .FirstOrDefault(p => p.Id != Environment.ProcessId);
            window = process?.MainWindowHandle ?? IntPtr.Zero;
        }

        if (window == IntPtr.Zero)
        {
            AppDialog.ShowInfo(null, "SwallowIt 已在运行，请查看系统托盘。");
            return;
        }

        NativeMethods.AllowSetForegroundWindow(-1);
        NativeMethods.ShowWindow(window, NativeMethods.SW_RESTORE);
        NativeMethods.ShowWindow(window, NativeMethods.SW_SHOW);
        NativeMethods.SetForegroundWindow(window);
    }

    private static void OnThreadException(object sender, ThreadExceptionEventArgs e)
    {
        AppLog.Write("界面线程未处理异常", e.Exception);

        if (_showingError)
        {
            return;
        }

        _showingError = true;
        try
        {
            AppDialog.ShowError(null,
                "程序遇到一个问题，当前操作未能完成。\n\n" +
                "你可以继续使用其他功能；如果问题反复出现，请关闭程序后重新打开。\n\n" +
                "详细信息已记录到日志文件。");
        }
        finally
        {
            _showingError = false;
        }
    }

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        var exception = e.ExceptionObject as Exception
            ?? new InvalidOperationException(e.ExceptionObject?.ToString() ?? "未知错误。");
        AppLog.Write("后台线程未处理异常", exception);

        try
        {
            AppDialog.ShowError(null,
                "程序遇到无法恢复的问题，即将退出。\n\n" +
                "详细信息已记录到日志文件。");
        }
        catch
        {
            // 进程正在退出，提示失败时不再做额外处理。
        }
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        AppLog.Write("后台任务未处理异常", e.Exception);
        e.SetObserved();
    }
}
