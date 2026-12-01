using System.Text;

namespace Tandem.Core.Diagnostics;

/// <summary>
/// Minimal, dependency-free file logger. Writes to &lt;data folder&gt;\logs\tandem-YYYYMMDD.log
/// (see <see cref="AppPaths"/>). Logging must never crash the app, so all failures are swallowed.
/// </summary>
public static class Log
{
    private static readonly Lock Gate = new();

    public static string Directory => AppPaths.LogDirectory;

    /// <summary>True when TANDEM_DEBUG=1: <see cref="Debug"/> messages are written too.</summary>
    public static bool Verbose { get; } = Environment.GetEnvironmentVariable("TANDEM_DEBUG") == "1";

    public static void Debug(string message)
    {
        if (Verbose) Write("DEBUG", message);
    }

    public static void Info(string message) => Write("INFO", message);

    public static void Warn(string message) => Write("WARN", message);

    public static void Error(string message, Exception? ex = null) =>
        Write("ERROR", ex is null ? message : $"{message}{Environment.NewLine}{ex}");

    private static void Write(string level, string message)
    {
        try
        {
            var now = DateTime.Now;
            var line = $"{now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}";
            lock (Gate)
            {
                System.IO.Directory.CreateDirectory(Directory);
                File.AppendAllText(Path.Combine(Directory, $"tandem-{now:yyyyMMdd}.log"), line, Encoding.UTF8);
            }
        }
        catch
        {
            // Never let logging take the app down.
        }
    }
}
