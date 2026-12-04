using Microsoft.Win32;

namespace Shiyi;

internal sealed class AutoStart(string executable, Func<string?> read, Action<string?> write)
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ValueName = "Shiyi";
    internal const string TrayArgument = "--tray";

    internal static string FormatCommand(string executable) => $"\"{executable}\" {TrayArgument}";

    public bool Enabled
    {
        get => string.Equals(read(), FormatCommand(executable), StringComparison.OrdinalIgnoreCase);
        set => write(value ? FormatCommand(executable) : null);
    }

    public static AutoStart ForCurrentUser() => new(Application.ExecutablePath, () =>
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(ValueName) as string;
    }, command =>
    {
        if (command == null)
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        else
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            key.SetValue(ValueName, command, RegistryValueKind.String);
        }
    });
}
