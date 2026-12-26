// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace WpfNt.Import;

/// <summary>The command line: <c>wpf-nt-import &lt;project&gt; [--output &lt;folder&gt;] [--force] [--sdk-version &lt;v&gt;] [--no-analyzers]</c>.</summary>
internal static class Program
{
    private const string Usage = """
        wpf-nt-import: converts a WinUI 3, UWP, Uno Platform or Avalonia project (or one of another XAML dialect with
        selector styles) to a WPF NT project in a new folder, with a report (IMPORT-REPORT.md) of what was converted,
        approximated and left. The source project is not changed.

        usage: wpf-nt-import <project.csproj | folder> [options]
               wpf-nt-import install-skill [skills folder]     the skill that lets an AI agent import and finish an app
               wpf-nt-import uninstall-skill [skills folder]   (default: the folders of the agents found)

          -o, --output <folder>   the converted project's folder (default: <name>.WpfNt next to the source folder)
          --force                 write to a folder that is not empty
          --sdk-version <v>       the WPF-NT SDK version for global.json (default: the tool's)
          --no-analyzers          do not add the analyzers to the converted project
          --version               the tool's version

        Then: cd <output>; dotnet build. Left items in C# are listed as warnings (wpf-nt-import: RULE); those in XAML are
        comments in the files, and those of the project itself are only in IMPORT-REPORT.md, which lists them all.
        """;

    private static int Main(string[] args)
    {
        if (args.Length == 0 || args.Any(a => a is "-h" or "--help" or "-?"))
        {
            Console.WriteLine(Usage);
            return args.Length == 0 ? 1 : 0;
        }

        if (args.Contains("--version"))
        {
            Console.WriteLine(Importer.Version);
            return 0;
        }

        if (args[0] is "install-skill" or "uninstall-skill")
        {
            return AgentSkill.Run(args, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                OperatingSystem.IsWindows() ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) : null, AgentSkill.Download, Console.Out, Console.Error);
        }

        var options = new ImportOptions();
        string? source = null;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "-o" or "--output" when i + 1 < args.Length:
                    options.Output = args[++i];
                    break;
                case "--force":
                    options.Force = true;
                    break;
                case "--sdk-version" when i + 1 < args.Length:
                    options.SdkVersion = args[++i];
                    break;
                case "--no-analyzers":
                    options.Analyzers = false;
                    break;
                default:
                    if (args[i].StartsWith('-') || source is not null)
                    {
                        Console.Error.WriteLine($"wpf-nt-import: unknown argument {args[i]}");
                        return 1;
                    }

                    source = args[i];
                    break;
            }
        }

        if (source is null)
        {
            Console.Error.WriteLine("wpf-nt-import: name the project to import (a .csproj or its folder)");
            return 1;
        }

        try
        {
            ImportReport report = Importer.Run(source, options);
            Console.WriteLine($"Imported {ImportReport.SourceName(report.Source)}: {report.SourcePath}");
            Console.WriteLine($"  converted {report.Of(ImportOutcome.Converted).Count()}, approximated {report.Of(ImportOutcome.Approximated).Count()}, left {report.Of(ImportOutcome.Left).Count()}");
            Console.WriteLine($"  output: {report.OutputPath} (see IMPORT-REPORT.md)");
            return 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"wpf-nt-import: {e.Message}");
            return 2;
        }
    }
}
