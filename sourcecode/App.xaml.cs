using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Windows;

namespace AudioWavePlayer;

public partial class App : Application
{
    private readonly string? _startupFilePath;
    private readonly string? _startupFolderPath;
    private readonly bool _enableIpcServer;
    private CancellationTokenSource? _ipcCts;

    public App() : this(null, null, enableIpcServer: true)
    {
    }

    public App(string? startupFilePath, string? startupFolderPath, bool enableIpcServer)
    {
        _startupFilePath = startupFilePath;
        _startupFolderPath = startupFolderPath;
        _enableIpcServer = enableIpcServer;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var mainWindow = new MainWindow(_startupFilePath, _startupFolderPath);
        MainWindow = mainWindow;
        if (_enableIpcServer)
        {
            StartIpcServer(mainWindow);
        }

        mainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _ipcCts?.Cancel();
        _ipcCts?.Dispose();
        base.OnExit(e);
    }

    private void StartIpcServer(MainWindow mainWindow)
    {
        _ipcCts = new CancellationTokenSource();
        var token = _ipcCts.Token;

        _ = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(
                        Program.IpcPipeName,
                        PipeDirection.In,
                        NamedPipeServerStream.MaxAllowedServerInstances,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous);

                    await server.WaitForConnectionAsync(token);
                    using var reader = new StreamReader(server, Encoding.UTF8);
                    var payload = (await reader.ReadToEndAsync(token)).Trim();
                    if (!string.IsNullOrWhiteSpace(payload))
                    {
                        _ = mainWindow.Dispatcher.BeginInvoke(() => mainWindow.HandleExternalActivation(payload));
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    await Task.Delay(100, CancellationToken.None);
                }
            }
        }, CancellationToken.None);
    }
}
