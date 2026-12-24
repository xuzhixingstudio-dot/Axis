using System.Runtime.InteropServices;

namespace UniHub.SessionAgent;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        bool console = args.Contains("--console");
        if (console && !AttachConsole(uint.MaxValue) && !AllocConsole()) return 1;
        if (!MacroDeck.IsInteractiveStandardUser())
        {
            if (console) Console.Error.WriteLine("SessionAgent requires a non-elevated interactive session.");
            return 1;
        }
        using var instance = new Mutex(true, @"Local\UniHub.SessionAgent.v1", out bool created);
        if (!created) return 0;
        const string option = "--competitive=";
        var games = args.FirstOrDefault(a => a.StartsWith(option, StringComparison.OrdinalIgnoreCase))
            ?[option.Length..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        using var context = new WindowsFormsSynchronizationContext();
        SynchronizationContext.SetSynchronizationContext(context);
        using var display = new DisplayHost(new Adapter.WindowsDisplay.DisplayPreview(), LocalSession.Unlocked);
        using var stopDisplay = new CancellationTokenSource();
        var listener = Task.Run(() => display.Listen(stopDisplay.Token));
        using var monitor = new ForegroundMonitor();
        using var agent = new AgentWindow(monitor, new(games, store: new SceneRuleStore()), console ? Console.WriteLine : null);
        void Stop(object? sender, ConsoleCancelEventArgs e)
        {
            e.Cancel = true;
            context.Post(_ => Application.ExitThread(), null);
        }
        if (console) Console.CancelKeyPress += Stop;
        try
        {
            if (console) Console.WriteLine("Axis SessionAgent running. Ctrl+C to exit.");
            Application.Run();
        }
        finally
        {
            stopDisplay.Cancel();
            listener.GetAwaiter().GetResult();
            if (console) Console.CancelKeyPress -= Stop;
        }
        return 0;
    }

    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(uint processId);

    [DllImport("kernel32.dll")]
    private static extern bool AllocConsole();
}
