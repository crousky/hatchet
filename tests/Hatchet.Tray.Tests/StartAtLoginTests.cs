using System.Runtime.InteropServices;
using System.Xml.Linq;
using Microsoft.Win32;

namespace Hatchet.Tray.Tests;

public sealed class StartAtLoginTests : IDisposable
{
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    // A task and key of the tests' own, so the real task and Run key are never touched.
    private readonly string _task = $"Hatchet.Tests.{Guid.NewGuid():N}";
    private readonly string _key = $@"Software\Hatchet.Tests\{Guid.NewGuid():N}";

    public void Dispose()
    {
        new StartAtLogin(_task, _key, "Hatchet").Disable();
        Registry.CurrentUser.DeleteSubKeyTree(_key, throwOnMissingSubKey: false);
    }

    [Fact]
    public void Enable_and_disable_create_and_delete_the_task()
    {
        var login = new StartAtLogin(_task, _key, "Hatchet");
        Assert.False(login.IsEnabled);

        login.Enable(@"C:\Hatchet Tray\Hatchet.Tray.exe", ["--repo", @"C:\src\hatchet"]);
        Assert.True(login.IsEnabled);
        Assert.Equal(@"""C:\Hatchet Tray\Hatchet.Tray.exe"" --repo C:\src\hatchet", login.Command);

        login.Disable();
        Assert.False(login.IsEnabled);
        Assert.Null(login.Command);
        login.Disable(); // already gone
    }

    [Fact]
    public void Enabling_removes_the_old_run_value()
    {
        using (var key = Registry.CurrentUser.CreateSubKey(_key))
            key.SetValue("Hatchet", @"C:\old\Hatchet.Tray.exe");

        new StartAtLogin(_task, _key, "Hatchet").Enable(@"C:\new\Hatchet.Tray.exe", []);

        using var after = Registry.CurrentUser.OpenSubKey(_key);
        Assert.Null(after!.GetValue("Hatchet"));
    }

    [Fact]
    public void The_task_runs_at_this_users_logon_for_as_long_as_it_likes()
    {
        var task = XDocument.Parse(StartAtLogin.TaskXml(@"PC\someone", @"C:\Hatchet\Hatchet.Tray.exe", ["--repo", @"C:\with space"]));
        string Value(string name) => task.Descendants(Ns + name).Single().Value;

        Assert.Equal(@"PC\someone", task.Descendants(Ns + "LogonTrigger").Single().Element(Ns + "UserId")!.Value);
        Assert.Equal("PT0S", Value("ExecutionTimeLimit"));
        Assert.Equal("false", Value("DisallowStartIfOnBatteries"));
        Assert.Equal("LeastPrivilege", Value("RunLevel"));
        Assert.Equal(@"C:\Hatchet\Hatchet.Tray.exe", Value("Command"));
        Assert.Equal(@"--repo ""C:\with space""", Value("Arguments"));
    }

    [Theory]
    [InlineData(@"C:\plain", @"C:\plain")]
    [InlineData(@"C:\with space", @"""C:\with space""")]
    [InlineData("", @"""""")]
    [InlineData(@"C:\with space\", @"""C:\with space\\""")]
    [InlineData(@"say ""hi""", @"""say \""hi\""""")]
    public void Quote_follows_the_windows_rules(string argument, string expected)
    {
        Assert.Equal(expected, StartAtLogin.Quote(argument));
    }

    [Fact]
    public void Windows_splits_the_command_line_back_into_the_same_arguments()
    {
        string[] arguments = ["--repo", @"C:\Users\Some One\hatchet\", "--data-dir", "", @"odd\\""name", @"C:\plain"];

        var line = StartAtLogin.CommandLine(@"C:\Program Files\Hatchet\Hatchet.Tray.exe", arguments);

        Assert.Equal([@"C:\Program Files\Hatchet\Hatchet.Tray.exe", .. arguments], Split(line));
    }

    private static string[] Split(string commandLine)
    {
        var argv = CommandLineToArgvW(commandLine, out var count);
        try
        {
            return Enumerable.Range(0, count).Select(i => Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size))!).ToArray();
        }
        finally
        {
            LocalFree(argv);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CommandLineToArgvW(string commandLine, out int count);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}
