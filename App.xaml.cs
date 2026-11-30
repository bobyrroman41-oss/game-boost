using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace GameBoost;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            WriteCrash(args.ExceptionObject as Exception);
        };
        base.OnStartup(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        WriteCrash(e.Exception);
        MessageBox.Show(e.Exception.Message, "GameBoost");
        e.Handled = true;
    }

    private static void WriteCrash(Exception? exception)
    {
        if (exception is null)
        {
            return;
        }

        try
        {
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "gameboost-error.txt"), exception.ToString());
        }
        catch
        {
            // Журнал сбоя вторичен относительно самого сообщения.
        }
    }
}
