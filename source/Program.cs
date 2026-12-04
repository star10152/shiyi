namespace Shiyi;

internal static class Program
{
    internal static bool StartsInTray(IEnumerable<string> args) => args.Contains(AutoStart.TrayArgument, StringComparer.OrdinalIgnoreCase);

    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        if (args.Length > 0 && args[0] == "--clipboard-test")
        {
            Environment.ExitCode = ClipboardTests.Run(args.Length > 1 ? args[1] : "clipboard-test.txt");
            return;
        }
        if (args.Length > 1 && args[0] == "--diagnostics")
        {
            var settings = AppSettings.Load();
            var options = TranslationOptions.FromSettings(settings);
            options.Validate();
            File.WriteAllText(args[1], System.Text.Json.JsonSerializer.Serialize(new
            {
                Portable = AppSettings.IsPortable,
                SettingsFolder = AppSettings.Folder,
                ProcessPath = Environment.ProcessPath,
                RuntimeDirectory = System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(),
                RuntimeVersion = Environment.Version.ToString(),
                Provider = options.DisplayName,
                HasApiKey = options.Key.Length > 0,
                ScreenshotStorage = "Local"
            }, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }), new System.Text.UTF8Encoding(false));
            return;
        }
        if (args.Length > 0 && args[0] == "--window-test")
        {
            Environment.ExitCode = WindowTests.Run(args.Length > 1 ? args[1] : "window-test.txt");
            return;
        }
        if (args.Length > 0 && args[0] == "--self-test")
        {
            Environment.ExitCode = SelfTests.Run(args.Length > 1 ? args[1] : "self-test.txt", !args.Contains("--offline"));
            return;
        }
        bool trayOnly = StartsInTray(args);
        using var mutex = new Mutex(true, @"Local\Shiyi.Desktop.1", out bool first);
        if (!first)
        {
            if (!trayOnly) Native.PostMessage(Native.HWND_BROADCAST, Native.ShowMessage, IntPtr.Zero, IntPtr.Zero);
            return;
        }
        Application.ThreadException += (_, e) => MessageBox.Show("操作未完成：" + e.Exception.Message, "拾译");
        using var main = new MainForm();
        // A portable update can hand the two unsaved editors to the new process
        // over its private stdin. Ordinary startups always open an empty workspace.
        if (args.SequenceEqual(new[] { "--resume-workspace" }) && Console.IsInputRedirected)
        {
            using var stream = Console.OpenStandardInput();
            try
            {
                var draft = System.Text.Json.JsonSerializer.Deserialize<string[]>(stream);
                if (draft is [string source, string result])
                {
                    main.View.Input.Text = source;
                    main.View.Output.Text = result;
                }
            }
            catch (Exception e) when (e is IOException or System.Text.Json.JsonException) { }
        }
        if (trayOnly) RunInTray(main);
        else Application.Run(main);
    }

    internal static void RunInTray(MainForm main)
    {
        using var context = new ApplicationContext();
        main.FormClosed += (_, _) => context.ExitThread();
        main.StartInTray();
        Application.Run(context);
    }
}
