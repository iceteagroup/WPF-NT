// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using WpfNt.Platform.Browser;

namespace WpfNt.Modern.Tests;

/// <summary>
/// Runs the modern test suite in a web page (docs/WASM.md): the same <see cref="TestRunner"/> on the headless platform,
/// inside the page's dispatcher loop, where the tests' nested frames wait through JavaScript Promise Integration. The
/// page's query gives the filters (<c>?filter=AsyncModal&amp;filter=ChipLabel</c>); results are console lines
/// ("PASS name", "FAIL name: ..."), then "WPFNT-TESTS-DONE failures".
/// </summary>
public static class BrowserTestHost
{
    public static async Task Main(string[] args)
    {
        // The fonts tests find as the system's (their own are resources of this assembly).
        await BrowserApplication.LoadFontsAsync("fonts/LiberationSans-Regular.ttf", "fonts/DejaVuSans.ttf");

        var filters = new List<string>();
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--filter")
            {
                filters.Add(args[i + 1]);
            }
        }

        if (!BrowserApplication.BlockingCallsSupported)
        {
            Console.WriteLine("WPFNT-TESTS-DONE -1 (the tests pump nested dispatcher frames: a browser with JavaScript Promise Integration is needed)");
            return;
        }

        BrowserApplication.Run(() =>
        {
            int failed;
            try
            {
                ModernTest.DispatcherLoopFactory = BrowserApplication.CreateWaitLoop;
                failed = TestRunner.Main(filters.ToArray());
            }
            catch (Exception e)
            {
                Console.WriteLine("The test run stopped: " + e);
                failed = -1;
            }

            Console.WriteLine("WPFNT-TESTS-DONE " + failed);
        });
    }
}
