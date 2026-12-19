using System.Configuration;
using System.Data;
using System.Windows;

namespace GitHubSyncMonitor;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        AppDomain.CurrentDomain.UnhandledException += (s, args) =>
        {
            if (args.ExceptionObject is Exception ex)
            {
                MessageBox.Show($"Unhandled Exception:\n\n{ex.Message}\n\n{ex.StackTrace}",
                    "GitHub Sync Monitor Crash Prevention", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        };

        DispatcherUnhandledException += (s, args) =>
        {
            MessageBox.Show($"UI Thread Exception:\n\n{args.Exception.Message}\n\n{args.Exception.StackTrace}",
                "GitHub Sync Monitor UI Exception", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
    }
}

