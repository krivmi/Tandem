using Microsoft.UI.Xaml;
using Tandem.Core.Diagnostics;

namespace Tandem;

public partial class App : Application
{
    private MainWindow? _window;

    public App()
    {
        InitializeComponent();
        Shell.ProcessSetup.Initialize();

        // Robustness: log everything, and keep the app alive after UI-thread exceptions.
        UnhandledException += (_, e) =>
        {
            Log.Error("Unhandled UI exception", e.Exception);
            e.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Log.Error("Unhandled exception (terminating)", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error("Unobserved task exception", e.Exception);
            e.SetObserved();
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new MainWindow();
        _window.Activate();

        // "Tandem.exe C:\some\folder" opens that folder instead of Home.
        var startPath = Environment.GetCommandLineArgs().Skip(1).FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(startPath))
            _window.OpenLocation(startPath);
    }
}
