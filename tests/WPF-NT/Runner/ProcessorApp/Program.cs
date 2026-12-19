// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace ProcessorApp;

/// <summary>
/// The fixture of test-runner.sh for assemblies built for one processor and for ReadyToRun assemblies. It also takes
/// a named mutex, as an application's single-instance check does: .NET keeps those in files under the temporary
/// folder of the environment (docs/RUNNER.md, "Troubleshooting").
/// </summary>
public static class Program
{
    public static int Main()
    {
        using (var mutex = new Mutex(false, "WpfNt.ProcessorApp"))
        {
            Console.WriteLine($"ProcessorApp ran ({RuntimeInformation.ProcessArchitecture}); named mutex ok");
        }

        return 0;
    }
}
