using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using MMTerminal.Core;

namespace MMTerminal;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Before any window or message box: every UI string goes through L.
        L.Init(AppSettings.Load().Language);
        DispatcherUnhandledException += OnUnhandledException;

        if (!IsWebView2Available())
        {
            MessageBox.Show(
                L.T("O Microsoft Edge WebView2 Runtime não foi encontrado.") + "\n\n" +
                L.T("Ele já vem no Windows 11; no Windows 10 instale-o pelo site da Microsoft (\"WebView2 Runtime\")."),
                "Mᴹ Terminal", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        Log.Info($"Iniciando MMTerminal (portable: {AppPaths.IsPortable}, dados: {AppPaths.DataDir})");
        MainWindow = new MainWindow(StartupOptions.Parse(e.Args));
        MainWindow.Show();
    }

    private static bool IsWebView2Available()
    {
        try { return !string.IsNullOrEmpty(CoreWebView2Environment.GetAvailableBrowserVersionString()); }
        catch (WebView2RuntimeNotFoundException) { return false; }
    }

    private static void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("Exceção não tratada", e.Exception);
        MessageBox.Show(e.Exception.Message, L.T("Mᴹ Terminal — erro"), MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
