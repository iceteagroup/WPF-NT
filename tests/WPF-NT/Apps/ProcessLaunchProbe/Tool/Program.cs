// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.IO;

namespace ProcessLaunchTool;

/// <summary>
/// The Windows .NET executable ProcessLaunchProbe starts: reports its arguments, working directory, an environment
/// variable and a line read from stdin, writes to stderr, and exits with the code given as <c>--exit n</c>.
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        int exitCode = 0;
        for (int i = 0; i < args.Length; i++)
        {
            Console.WriteLine($"arg[{i}]={args[i]}");
            if (args[i] == "--exit" && i + 1 < args.Length)
            {
                exitCode = int.Parse(args[i + 1]);
            }
        }

        Console.WriteLine($"cwd={Directory.GetCurrentDirectory()}");
        Console.WriteLine($"host={Environment.ProcessPath}");
        Console.WriteLine($"env={Environment.GetEnvironmentVariable("PROCESS_LAUNCH_PROBE")}");
        if (Console.IsInputRedirected)
        {
            Console.WriteLine($"stdin={Console.In.ReadLine()}");
        }

        Console.Error.WriteLine("stderr=ok");
        return exitCode;
    }
}
