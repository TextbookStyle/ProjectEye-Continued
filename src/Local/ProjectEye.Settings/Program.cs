using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace ProjectEye.Settings;

public sealed partial class SettingsApplication : Application
{
    private readonly string pipeName;
    private readonly bool smokeTest;
    private SettingsWindow? window;

    public SettingsApplication(string pipeName, bool smokeTest)
    {
        this.pipeName = pipeName;
        this.smokeTest = smokeTest;
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Resources.MergedDictionaries.Add(new Microsoft.UI.Xaml.Controls.XamlControlsResources());
        window = new SettingsWindow(pipeName, smokeTest);
        window.Activate();
    }
}

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length == 0 || args.Length > 2 || !args[0].StartsWith("ProjectEye.Settings.", StringComparison.Ordinal))
        {
            return;
        }
        WinRT.ComWrappersSupport.InitializeComWrappers();
        try
        {
            Application.Start(callback =>
        {
                var queue = DispatcherQueue.GetForCurrentThread();
                SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(queue));
                var app = new SettingsApplication(args[0], args.Length == 2 && args[1] == "--smoke");
                app.UnhandledException += (_, error) => Console.Error.WriteLine(error.Exception);
            });
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            Environment.ExitCode = 1;
        }
    }
}
