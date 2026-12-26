using System.IO;
using System.IO.Pipes;
using System.Runtime;
using System.Text;
using AudioWavePlayer.Services;

namespace AudioWavePlayer;

public static class Program
{
    internal const string SingleInstanceMutexName = "Local\\AudioWavePlayer_SingleInstance_v1";
    internal const string IpcPipeName = "AudioWavePlayer_IPC_v1";

    [STAThread]
    public static int Main(string[] args)
    {
        // Fast CLI association registration/unregistration without loading WPF.
        if (args.Any(a => a.Equals("--register-associations", StringComparison.OrdinalIgnoreCase)))
        {
            FileAssociationService.RegisterAssociations(
                FileAssociationService.SupportedFormats.Select(f => f.Extension),
                includeFolderContextMenu: true);
            return 0;
        }

        if (args.Any(a => a.Equals("--unregister-associations", StringComparison.OrdinalIgnoreCase)))
        {
            FileAssociationService.UnregisterAssociations();
            return 0;
        }

        var forceNewWindow = args.Any(a => a.Equals("--new-window", StringComparison.OrdinalIgnoreCase));
        var startupFilePath = args.FirstOrDefault(path =>
            !path.StartsWith("--", StringComparison.Ordinal) && File.Exists(path) && FfmpegService.IsSupported(path));
        var startupFolderPath = startupFilePath is null
            ? args.FirstOrDefault(path => !path.StartsWith("--", StringComparison.Ordinal) && Directory.Exists(path))
            : null;

        Mutex? instanceMutex = null;
        if (!forceNewWindow)
        {
            instanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out var createdNew);
            if (!createdNew)
            {
                instanceMutex.Dispose();
                var target = startupFilePath ?? startupFolderPath ?? "__ACTIVATE__";
                if (TryForwardToPrimaryInstance(target))
                {
                    return 0;
                }

                instanceMutex = null;
            }
        }

        // Enable .NET Multicore JIT profile optimization to accelerate cold WPF startups.
        try
        {
            var profileDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AudioWavePlayer",
                "jit");
            Directory.CreateDirectory(profileDir);
            ProfileOptimization.SetProfileRoot(profileDir);
            ProfileOptimization.StartProfile("AudioWavePlayer.jit");
        }
        catch
        {
            // Non-fatal optimization.
        }

        try
        {
            var app = new App(startupFilePath, startupFolderPath, enableIpcServer: !forceNewWindow);
            app.InitializeComponent();
            return app.Run();
        }
        finally
        {
            if (instanceMutex is not null)
            {
                try { instanceMutex.ReleaseMutex(); } catch { }
                instanceMutex.Dispose();
            }
        }
    }

    private static bool TryForwardToPrimaryInstance(string message)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", IpcPipeName, PipeDirection.Out);
            client.Connect(350);
            var bytes = Encoding.UTF8.GetBytes(message);
            client.Write(bytes, 0, bytes.Length);
            client.Flush();
            return true;
        }
        catch
        {
            return false;
        }
    }
}
