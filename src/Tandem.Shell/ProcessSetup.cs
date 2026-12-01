using Windows.Win32;
using Windows.Win32.System.Diagnostics.Debug;

namespace Tandem.Shell;

public static class ProcessSetup
{
    /// <summary>
    /// Stops Windows from showing "There is no disk in the drive" message boxes when Tandem
    /// touches an empty card reader or DVD drive. Such drives simply show as "not ready".
    /// </summary>
    public static void Initialize() =>
        PInvoke.SetErrorMode(THREAD_ERROR_MODE.SEM_FAILCRITICALERRORS | THREAD_ERROR_MODE.SEM_NOOPENFILEERRORBOX);
}
