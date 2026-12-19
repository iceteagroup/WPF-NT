// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;

namespace ProcessLaunchProbe;

/// <summary>
/// A Windows WPF application that starts a Windows .NET executable (tool/ProcessLaunchTool.exe, a win-x64 apphost) with
/// <see cref="Process.Start(ProcessStartInfo)"/> as Windows applications do, and checks its output, exit code, working
/// directory, environment and redirected streams. Exit code: the number of failed checks.
/// </summary>
public static class Program
{
    private static int s_checks;
    private static int s_failures;

    [STAThread]
    public static int Main(string[] args)
    {
        // A WPF application: the desktop runtime (and on Linux and macOS its compatibility layer) is loaded.
        _ = typeof(Application);
        string tool = args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "tool", "ProcessLaunchTool.exe");
        try
        {
            Run(tool);
        }
        catch (Exception e)
        {
            Fail($"unexpected {e.GetType().Name}: {e.Message}");
        }

        // What WPF NT's compatibility layer did with Windows .NET executables in this process, and on which .NET: when
        // the tool did not start ("Exec format error"), this is why.
        if (!OperatingSystem.IsWindows())
        {
            object? status = AppContext.GetData("WpfNt.Win32Compat.WindowsExecutables");
            Console.WriteLine($"info .NET {Environment.Version}; Windows .NET executables are {status ?? "not handled (no compatibility layer in this process, or WPFNT_WIN32COMPAT_APPHOST=0)"}");
        }

        Console.WriteLine($"ProcessLaunchProbe: {s_checks} checks, {s_failures} failed");
        return s_failures;
    }

    private static void Run(string tool)
    {
        Check(File.Exists(tool), $"{tool} exists");

        // Redirected stdin, stdout and stderr, arguments with spaces, a working directory and an environment variable.
        string cwd = Path.GetTempPath();
        var start = new ProcessStartInfo(tool)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = cwd,
        };
        start.ArgumentList.Add("first");
        start.ArgumentList.Add("two words");
        start.ArgumentList.Add("--exit");
        start.ArgumentList.Add("7");
        start.Environment["PROCESS_LAUNCH_PROBE"] = "value 1";
        using (Process process = Process.Start(start)!)
        {
            process.StandardInput.WriteLine("ping");
            process.StandardInput.Close();
            string output = process.StandardOutput.ReadToEnd();
            string error = process.StandardError.ReadToEnd();
            process.WaitForExit();
            Console.Write(output);
            Check(output.Contains("arg[0]=first\n", StringComparison.Ordinal), "the first argument");
            Check(output.Contains("arg[1]=two words\n", StringComparison.Ordinal), "an argument with a space");
            Check(output.Contains("arg[3]=7\n", StringComparison.Ordinal) && !output.Contains("arg[4]", StringComparison.Ordinal), "no other arguments");
            string expected = PhysicalDirectory(cwd);
            Check(output.Contains($"cwd={expected}\n", StringComparison.Ordinal), $"the working directory ({expected})");
            Check(output.Contains("env=value 1\n", StringComparison.Ordinal), "the environment");
            Check(output.Contains("stdin=ping\n", StringComparison.Ordinal), "standard input");
            Check(error.Contains("stderr=ok", StringComparison.Ordinal), "standard error");
            Check(process.ExitCode == 7, $"exit code 7 (got {process.ExitCode})");
            if (!OperatingSystem.IsWindows() && Path.GetFileName(Environment.ProcessPath) == "dotnet")
            {
                // The tool runs on the probe's own .NET (with wpf-nt: its private root, which has the desktop runtime).
                Check(output.Contains($"host={Environment.ProcessPath}\n", StringComparison.Ordinal), "the same dotnet host");
            }
        }

        // Not redirected, arguments as one string.
        using (Process process = Process.Start(new ProcessStartInfo(tool, "--exit 3") { UseShellExecute = false })!)
        {
            process.WaitForExit();
            Check(process.ExitCode == 3, $"exit code 3 without redirection (got {process.ExitCode})");
        }

        // Programs of the operating system still start as they are.
        if (!OperatingSystem.IsWindows())
        {
            var shell = new ProcessStartInfo("/bin/sh") { UseShellExecute = false, RedirectStandardOutput = true };
            shell.ArgumentList.Add("-c");
            shell.ArgumentList.Add("echo native");
            using Process process = Process.Start(shell)!;
            string output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            Check(output == "native\n" && process.ExitCode == 0, "/bin/sh starts as before");

            // A file that is no program still fails as before.
            string text = Path.Combine(Path.GetTempPath(), $"process-launch-probe-{Environment.ProcessId}.exe");
            File.WriteAllText(text, "MZ not a program");
            try
            {
                Process.Start(new ProcessStartInfo(text) { UseShellExecute = false })?.WaitForExit();
                Fail("a file that is no program starts");
            }
            catch (Win32Exception)
            {
                Check(true, "a file that is no program fails with Win32Exception");
            }
            finally
            {
                File.Delete(text);
            }
        }
    }

    /// <summary>
    /// What a process whose working directory is <paramref name="directory"/> gets from
    /// <see cref="Directory.GetCurrentDirectory"/>: outside Windows the physical path, without symbolic links (macOS'
    /// temporary folder is under /var, a link to /private/var). Found by going there.
    /// </summary>
    private static string PhysicalDirectory(string directory)
    {
        string before = Directory.GetCurrentDirectory();
        try
        {
            Directory.SetCurrentDirectory(directory);
            return Directory.GetCurrentDirectory();
        }
        finally
        {
            Directory.SetCurrentDirectory(before);
        }
    }

    private static void Check(bool condition, string what)
    {
        if (condition)
        {
            s_checks++;
            Console.WriteLine($"ok   {what}");
        }
        else
        {
            Fail(what);
        }
    }

    private static void Fail(string what)
    {
        s_checks++;
        s_failures++;
        Console.WriteLine($"FAIL {what}");
    }
}
