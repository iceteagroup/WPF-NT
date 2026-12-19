// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace WpfNt.Fidelity;

/// <summary>
/// Renders every scene with Microsoft's WPF and writes the references:
///
///   WpfNt.Fidelity.Reference &lt;scenes dir&gt; &lt;output dir&gt; [dpi] [scene name filter...]
///
/// Output: &lt;name&gt;.png per scene and text-metrics.json (FormattedText measurements of text-probes.json).
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        string scenesRoot = Path.GetFullPath(args.Length > 0 ? args[0] : "Scenes");
        string output = Path.GetFullPath(args.Length > 1 ? args[1] : "References/96");
        double dpi = args.Length > 2 ? double.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture) : 96;
        string[] filters = args.Skip(3).ToArray();
        Directory.CreateDirectory(output);
        SceneHost.Initialize();
        Console.WriteLine($"WPF: {typeof(System.Windows.Window).Assembly.Location}");

        int failures = 0;
        foreach (Scene scene in Scene.Discover(scenesRoot))
        {
            if (filters.Length > 0 && !filters.Any(f => scene.Name.Contains(f, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            try
            {
                (byte[] pixels, int width, int height) = SceneHost.Render(scene, scenesRoot, dpi);
                Png.Write(Path.Combine(output, scene.Name + ".png"), pixels, width, height);
                Console.WriteLine($"{scene.Name}: {width}x{height}");
            }
            catch (Exception e)
            {
                failures++;
                Console.WriteLine($"{scene.Name}: FAILED {e}");
            }
        }

        if (filters.Length == 0)
        {
            List<TextMeasurement> metrics = TextProbes.Measure(scenesRoot);
            File.WriteAllText(Path.Combine(output, "text-metrics.json"), JsonSerializer.Serialize(metrics, TextProbes.Json));
            Console.WriteLine($"text-metrics.json: {metrics.Count} probes");
        }

        return failures;
    }
}
