using System.Diagnostics;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Xml.Linq;
using Microsoft.Win32;

namespace Hatchet.Tray;

/// <summary>
/// Starting the tray when you sign in to Windows, through a Task Scheduler task with a logon trigger for you alone,
/// which needs no administrator rights. An earlier version used your Run key instead, which Windows sometimes skipped
/// at sign-in without saying why, so enabling or disabling also removes that old Run value.
/// </summary>
internal sealed class StartAtLogin(
    string taskName = StartAtLogin.DefaultTaskName,
    string legacyRunKey = StartAtLogin.RunKey,
    string legacyValueName = StartAtLogin.DefaultTaskName)
{
    public const string DefaultTaskName = "Hatchet";
    public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    /// <summary>The command line the task runs, or null when there's no task.</summary>
    public string? Command
    {
        get
        {
            var (exitCode, output, _) = Schtasks("/Query", "/TN", taskName, "/XML");
            if (exitCode != 0) return null;

            var exec = XDocument.Parse(output).Descendants(Ns + "Exec").FirstOrDefault();
            if (exec is null) return null;
            var command = Quote(exec.Element(Ns + "Command")?.Value ?? "");
            var arguments = exec.Element(Ns + "Arguments")?.Value;
            return string.IsNullOrEmpty(arguments) ? command : $"{command} {arguments}";
        }
    }

    public bool IsEnabled => Schtasks("/Query", "/TN", taskName).ExitCode == 0;

    public void Enable(string exe, IEnumerable<string> arguments)
    {
        var file = Path.Combine(Path.GetTempPath(), $"hatchet-task-{Guid.NewGuid():N}.xml");
        try
        {
            // schtasks reads the definition as UTF-16, the encoding the XML declares.
            File.WriteAllText(file, TaskXml(CurrentUser, exe, arguments), Encoding.Unicode);
            Run("/Create", "/TN", taskName, "/XML", file, "/F");
        }
        finally
        {
            File.Delete(file);
        }

        RemoveLegacyRunValue();
    }

    public void Disable()
    {
        if (IsEnabled) Run("/Delete", "/TN", taskName, "/F");
        RemoveLegacyRunValue();
    }

    private static string CurrentUser => WindowsIdentity.GetCurrent().Name;

    /// <summary>
    /// A task that starts the tray when this user signs in, as that user and without elevation. It may run on battery
    /// and is never stopped for running too long, which Task Scheduler otherwise does after three days.
    /// </summary>
    public static string TaskXml(string user, string exe, IEnumerable<string> arguments)
    {
        var argumentLine = string.Join(' ', arguments.Select(Quote));
        var task = new XElement(Ns + "Task", new XAttribute("version", "1.2"),
            new XElement(Ns + "RegistrationInfo",
                new XElement(Ns + "Description", "Starts the Hatchet tray, which runs Hatchet, when you sign in.")),
            new XElement(Ns + "Triggers",
                new XElement(Ns + "LogonTrigger",
                    new XElement(Ns + "Enabled", "true"),
                    new XElement(Ns + "UserId", user))),
            new XElement(Ns + "Principals",
                new XElement(Ns + "Principal", new XAttribute("id", "Author"),
                    new XElement(Ns + "UserId", user),
                    new XElement(Ns + "LogonType", "InteractiveToken"),
                    new XElement(Ns + "RunLevel", "LeastPrivilege"))),
            new XElement(Ns + "Settings",
                new XElement(Ns + "MultipleInstancesPolicy", "IgnoreNew"),
                new XElement(Ns + "DisallowStartIfOnBatteries", "false"),
                new XElement(Ns + "StopIfGoingOnBatteries", "false"),
                new XElement(Ns + "ExecutionTimeLimit", "PT0S"),
                new XElement(Ns + "Priority", "5")),
            new XElement(Ns + "Actions", new XAttribute("Context", "Author"),
                new XElement(Ns + "Exec",
                    new XElement(Ns + "Command", exe),
                    argumentLine.Length > 0 ? new XElement(Ns + "Arguments", argumentLine) : null)));

        return new XDeclaration("1.0", "UTF-16", null) + Environment.NewLine + task;
    }

    private void RemoveLegacyRunValue()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(legacyRunKey, writable: true);
            key?.DeleteValue(legacyValueName, throwOnMissingValue: false);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
        {
            // Only a leftover; the task is what starts the tray now.
        }
    }

    private static void Run(params string[] arguments)
    {
        var (exitCode, output, error) = Schtasks(arguments);
        if (exitCode != 0)
            throw new InvalidOperationException(
                $"Task Scheduler refused ({exitCode}): {(string.IsNullOrWhiteSpace(error) ? output : error).Trim()}");
    }

    private static (int ExitCode, string Output, string Error) Schtasks(params string[] arguments)
    {
        var info = new ProcessStartInfo("schtasks.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);

        using var process = Process.Start(info)!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output, error.Result);
    }

    /// <summary>A command line that Windows splits back into exactly these arguments.</summary>
    public static string CommandLine(string exe, IEnumerable<string> arguments) =>
        string.Join(' ', new[] { Quote(exe) }.Concat(arguments.Select(Quote)));

    /// <summary>
    /// Quotes one argument by the rules Windows programs use to split a command line: backslashes are only special
    /// before a quote, so the ones before an inner or closing quote are doubled.
    /// </summary>
    public static string Quote(string argument)
    {
        if (argument.Length > 0 && !argument.Any(c => c is ' ' or '\t' or '\n' or '\v' or '"')) return argument;

        var quoted = new StringBuilder("\"");
        var backslashes = 0;
        foreach (var c in argument)
        {
            if (c == '\\')
            {
                backslashes++;
                continue;
            }

            quoted.Append('\\', c == '"' ? backslashes * 2 + 1 : backslashes);
            backslashes = 0;
            quoted.Append(c);
        }

        quoted.Append('\\', backslashes * 2).Append('"');
        return quoted.ToString();
    }
}
