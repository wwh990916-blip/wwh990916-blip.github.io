namespace WinMigrate.App;

internal static class Program
{
    [STAThread]
    private static async Task<int> Main(string[] args)
    {
        if (Cli.IsCli(args))
        {
            // WinExe has no console by default; attach to parent console for CLI output
            AttachConsole(-1);
            return await Cli.RunAsync(args);
        }
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
        return 0;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int processId);
}
