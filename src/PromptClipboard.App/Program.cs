using PromptClipboard.Infrastructure.Platform;
using Velopack;

namespace PromptClipboard.App;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        VelopackApp.Build()
            .OnBeforeUninstallFastCallback(_ => new RegistryAutoStartService(Environment.ProcessPath!).SetEnabled(false))
            .Run();
        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
