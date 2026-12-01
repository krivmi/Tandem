using System.Collections.Concurrent;
using Tandem.Core.Diagnostics;

namespace Tandem.Shell;

/// <summary>
/// A single background thread in a COM single-threaded apartment. Shell APIs (icons, type names,
/// later context menus) expect STA, and running them here keeps them off the UI thread.
/// Work runs in order; a failing job never kills the thread.
/// </summary>
public static class ShellThread
{
    private static readonly BlockingCollection<Action> Queue = new();

    static ShellThread()
    {
        var thread = new Thread(Run) { IsBackground = true, Name = "Tandem shell (STA)" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    public static Task<T> InvokeAsync<T>(Func<T> work)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Queue.Add(() =>
        {
            try { tcs.SetResult(work()); }
            catch (Exception ex) { tcs.SetException(ex); }
        });
        return tcs.Task;
    }

    private static void Run()
    {
        foreach (var work in Queue.GetConsumingEnumerable())
        {
            try { work(); }
            catch (Exception ex) { Log.Error("Shell thread job failed", ex); }
        }
    }
}
