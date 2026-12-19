// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Text;
using System.Text.Json;

namespace WpfNt.Fidelity;

/// <summary>
/// Renders the fidelity corpus with WPF NT (headless) and compares it with Microsoft's WPF:
///
///   WpfNt.Fidelity [--dpi 96] [--out dir] [--check] [--update-baseline] [--ink] [scene name filter...]
///
/// Writes &lt;out&gt;/report.md, compare/&lt;scene&gt;.png (WPF | WPF NT | diff), wpfnt/ and diff/ images and results.json.
/// --check fails (exit code 1) when a scene or text probe is worse than its threshold in baseline.json;
/// --update-baseline rewrites baseline.json from this run; --ink prints, per scene, the ink ratio of every band of rows
/// with ink (a line of text). See docs/FIDELITY.md.
/// </summary>
public static class Program
{
    // Slack on top of the baseline before a scene counts as a regression.
    private const double DiffSlack = 0.5, SsimSlack = 0.005, TextSlack = 0.25;

    [STAThread]
    public static int Main(string[] args)
    {
        string root = FindRepoRoot();
        string corpus = Path.Combine(root, "tests", "WPF-NT", "Fidelity");
        string scenesRoot = Path.Combine(corpus, "Scenes");
        double dpi = 96;
        string output = Path.Combine(root, "artifacts", "fidelity");
        bool check = false, update = false, ink = false;
        var filters = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--dpi": dpi = double.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--out": output = Path.GetFullPath(args[++i]); break;
                case "--check": check = true; break;
                case "--update-baseline": update = true; break;
                case "--ink": ink = true; break;
                default: filters.Add(args[i]); break;
            }
        }

        string dpiName = dpi.ToString(CultureInfo.InvariantCulture);
        string references = Path.Combine(corpus, "References", dpiName);
        string baselinePath = Path.Combine(corpus, dpi == 96 ? "baseline.json" : $"baseline-{dpiName}.json");
        Baseline baseline = Baseline.Load(baselinePath);
        Directory.CreateDirectory(output);
        foreach (string sub in new[] { "compare", "wpfnt", "diff" })
        {
            Directory.CreateDirectory(Path.Combine(output, sub));
        }

        WpfNt.Platform.PlatformServices.Use(new WpfNt.Platform.Headless.HeadlessPlatform());
        SceneHost.Initialize();

        var results = new List<SceneResult>();
        foreach (Scene scene in Scene.Discover(scenesRoot))
        {
            if (filters.Count > 0 && !filters.Any(f => scene.Name.Contains(f, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var result = new SceneResult { Name = scene.Name, Theme = scene.Theme };
            results.Add(result);
            string referencePath = Path.Combine(references, scene.Name + ".png");
            (byte[] Bgra, int Width, int Height) actual;
            try
            {
                actual = SceneHost.Render(scene, scenesRoot, dpi);
                Png.Write(Path.Combine(output, "wpfnt", scene.Name + ".png"), actual.Bgra, actual.Width, actual.Height);
            }
            catch (Exception e)
            {
                result.Error = e.GetType().Name + ": " + e.Message;
                Console.WriteLine($"{scene.Name}: FAILED {e}");
                continue;
            }

            if (!File.Exists(referencePath))
            {
                result.Error = "no reference";
                Console.WriteLine($"{scene.Name}: no reference ({referencePath})");
                continue;
            }

            (byte[] Bgra, int Width, int Height) expected = Png.Read(referencePath);
            ImageMetrics metrics = ImageCompare.Compare(expected.Bgra, expected.Width, expected.Height, actual.Bgra, actual.Width, actual.Height,
                baseline.Tolerance, out byte[] diff);
            int dw = Math.Min(expected.Width, actual.Width), dh = Math.Min(expected.Height, actual.Height);
            Png.Write(Path.Combine(output, "diff", scene.Name + ".png"), diff, dw, dh);
            var composite = ImageCompare.SideBySide(expected, actual, (diff, dw, dh));
            Png.Write(Path.Combine(output, "compare", scene.Name + ".png"), composite.Bgra, composite.Width, composite.Height);
            result.Metrics = metrics;
            Console.WriteLine(FormattableString.Invariant($"{scene.Name}: diff {metrics.DiffPercent:F2}% mean {metrics.MeanDelta:F2} max {metrics.MaxDelta} ssim {metrics.Ssim:F4} ink {metrics.InkRatio:F3}"));
            if (ink)
            {
                // Per band of rows with ink (a line of text): its rows and WPF NT's ink relative to WPF's.
                foreach ((int top, int bottom, double ratio) in ImageCompare.InkBands(expected.Bgra, expected.Width, expected.Height, actual.Bgra, actual.Width, actual.Height))
                {
                    Console.WriteLine(FormattableString.Invariant($"  rows {top}-{bottom - 1}: ink {ratio:F3}"));
                }
            }
        }

        List<TextResult> text = filters.Count == 0 ? CompareText(scenesRoot, Path.Combine(references, "text-metrics.json")) : [];

        // Regressions against the baseline.
        var regressions = new List<string>();
        foreach (SceneResult r in results)
        {
            if (!baseline.Scenes.TryGetValue(r.Name, out SceneThreshold? limit))
            {
                r.Status = r.Metrics == null ? "error" : "new";
                continue;
            }

            if (r.Metrics == null)
            {
                r.Status = r.Error == "no reference" ? "no reference" : "REGRESSION";
                if (r.Status == "REGRESSION")
                {
                    regressions.Add($"{r.Name}: {r.Error}");
                }

                continue;
            }

            bool worse = r.Metrics.DiffPercent > limit.DiffPercent + DiffSlack || r.Metrics.Ssim < limit.Ssim - SsimSlack;
            bool better = r.Metrics.DiffPercent < limit.DiffPercent - DiffSlack || r.Metrics.Ssim > limit.Ssim + SsimSlack;
            r.Status = worse ? "REGRESSION" : better ? "improved" : "ok";
            if (worse)
            {
                regressions.Add(FormattableString.Invariant(
                    $"{r.Name}: diff {r.Metrics.DiffPercent:F2}% (baseline {limit.DiffPercent:F2}%), ssim {r.Metrics.Ssim:F4} (baseline {limit.Ssim:F4})"));
            }
        }

        foreach (TextResult t in text)
        {
            if (baseline.Text.TryGetValue(t.Id, out double limit) && t.Error > limit + TextSlack)
            {
                t.Status = "REGRESSION";
                regressions.Add(FormattableString.Invariant($"text {t.Id}: error {t.Error:F2} (baseline {limit:F2})"));
            }
            else
            {
                t.Status = baseline.Text.ContainsKey(t.Id) ? "ok" : "new";
            }
        }

        WriteReport(Path.Combine(output, "report.md"), results, text, regressions, dpi, baseline.Tolerance);
        File.WriteAllText(Path.Combine(output, "results.json"), JsonSerializer.Serialize(new { scenes = results, text }, TextProbes.Json));

        if (update)
        {
            baseline.Update(results, text, filters.Count == 0);
            baseline.Save(baselinePath);
            Console.WriteLine($"Baseline updated: {baselinePath}");
        }

        double score = Score(results);
        Console.WriteLine(FormattableString.Invariant($"Overall fidelity score: {score:F2} ({results.Count(r => r.Metrics != null)} scenes compared)"));
        Console.WriteLine($"Report: {Path.Combine(output, "report.md")}");
        if (check && regressions.Count > 0 && !update)
        {
            Console.WriteLine("Regressions against the baseline:");
            regressions.ForEach(r => Console.WriteLine("  " + r));
            return 1;
        }

        return 0;
    }

    /// <summary>The overall score: mean SSIM of the compared scenes, times 100 (100 = identical to WPF).</summary>
    private static double Score(List<SceneResult> results)
    {
        var compared = results.Where(r => r.Metrics != null).ToList();
        return compared.Count == 0 ? 0 : 100 * compared.Average(r => r.Metrics!.Ssim);
    }

    private static List<TextResult> CompareText(string scenesRoot, string referencePath)
    {
        if (!File.Exists(referencePath))
        {
            Console.WriteLine($"text: no reference ({referencePath})");
            return [];
        }

        var expected = (JsonSerializer.Deserialize<List<TextMeasurement>>(File.ReadAllText(referencePath), TextProbes.Json) ?? []).ToDictionary(m => m.Id);
        var results = new List<TextResult>();
        foreach (TextProbe probe in TextProbes.Load(scenesRoot))
        {
            if (!expected.TryGetValue(probe.Id, out TextMeasurement? e))
            {
                continue;
            }

            TextMeasurement a = TextProbes.Measure(scenesRoot, probe);
            var r = new TextResult
            {
                Id = probe.Id,
                Width = a.Width - e.Width,
                Height = a.Height - e.Height,
                Baseline = a.Baseline - e.Baseline,
                Extent = a.Extent - e.Extent,
                ExpectedLines = Lines(e),
                ActualLines = Lines(a),
            };
            for (int i = 0; i < Math.Min(e.Characters.Length, a.Characters.Length); i++)
            {
                double[] ec = e.Characters[i], ac = a.Characters[i];
                if (ec.Length == 4 && ac.Length == 4)
                {
                    r.CharacterX = Math.Max(r.CharacterX, Math.Max(Math.Abs(ac[0] - ec[0]), Math.Abs(ac[0] + ac[2] - ec[0] - ec[2])));
                    r.CharacterY = Math.Max(r.CharacterY, Math.Max(Math.Abs(ac[1] - ec[1]), Math.Abs(ac[1] + ac[3] - ec[1] - ec[3])));
                }
                else if (ec.Length != ac.Length)
                {
                    r.MissingBoxes++;
                }
            }

            for (int i = 0; i < Math.Min(e.Advances.Length, a.Advances.Length); i++)
            {
                r.Advance = Math.Max(r.Advance, Math.Abs(a.Advances[i] - e.Advances[i]));
            }

            r.Error = Math.Round(new[] { Math.Abs(r.Width), Math.Abs(r.Height), Math.Abs(r.Baseline), r.CharacterX, r.CharacterY, r.Advance }.Max(), 2);
            results.Add(r);
            Console.WriteLine(FormattableString.Invariant($"text {probe.Id}: width {r.Width:+0.00;-0.00} height {r.Height:+0.00;-0.00} chars x {r.CharacterX:F2} y {r.CharacterY:F2} lines {r.ActualLines}/{r.ExpectedLines}"));
        }

        return results;
    }

    private static int Lines(TextMeasurement m) => m.Characters.Where(c => c.Length == 4).Select(c => Math.Round(c[1], 1)).Distinct().Count();

    private static void WriteReport(string path, List<SceneResult> results, List<TextResult> text, List<string> regressions, double dpi, int tolerance)
    {
        var compared = results.Where(r => r.Metrics != null).OrderBy(r => r.Metrics!.Ssim).ToList();
        var s = new StringBuilder();
        s.AppendLine("# WPF NT fidelity report");
        s.AppendLine();
        s.AppendLine(FormattableString.Invariant($"WPF NT (headless, managed renderer) against Microsoft's WPF (`RenderTargetBitmap` on Windows), {dpi} DPI. Generated {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC."));
        s.AppendLine();
        s.AppendLine(FormattableString.Invariant($"- **Overall score: {Score(results):F2}** (mean SSIM x 100 over {compared.Count} scenes; 100 = identical)"));
        if (compared.Count > 0)
        {
            s.AppendLine(FormattableString.Invariant($"- Mean differing pixels: {compared.Average(r => r.Metrics!.DiffPercent):F2}% (channel delta > {tolerance}); scenes within 1%: {compared.Count(r => r.Metrics!.DiffPercent <= 1)} of {compared.Count}"));
        }

        int errors = results.Count(r => r.Metrics == null);
        if (errors > 0)
        {
            s.AppendLine($"- Not compared: {errors} ({string.Join(", ", results.Where(r => r.Metrics == null).Select(r => $"{r.Name}: {r.Error}"))})");
        }

        if (text.Count > 0)
        {
            s.AppendLine(FormattableString.Invariant($"- Text probes: {text.Count}, mean error {text.Average(t => t.Error):F2} DIP, max {text.Max(t => t.Error):F2} DIP, line count differs in {text.Count(t => t.ActualLines != t.ExpectedLines)}"));
        }

        s.AppendLine(regressions.Count == 0 ? "- Regressions against the baseline: none" : $"- **Regressions against the baseline: {regressions.Count}**");
        foreach (string r in regressions)
        {
            s.AppendLine($"  - {r}");
        }

        s.AppendLine();
        s.AppendLine("Images: `compare/<scene>.png` shows WPF | WPF NT | diff (red: beyond tolerance, tinted: smaller differences).");
        s.AppendLine();
        s.AppendLine("## Scenes (worst first)");
        s.AppendLine();
        s.AppendLine("| Scene | Theme | Differing px | Mean delta | Max delta | SSIM | Status |");
        s.AppendLine("|---|---|---:|---:|---:|---:|---|");
        foreach (SceneResult r in compared)
        {
            ImageMetrics m = r.Metrics!;
            s.AppendLine(FormattableString.Invariant($"| [{r.Name}](compare/{r.Name}.png) | {r.Theme} | {m.DiffPercent:F2}%{(m.SizeMismatch ? " (size)" : "")} | {m.MeanDelta:F2} | {m.MaxDelta} | {m.Ssim:F4} | {r.Status} |"));
        }

        s.AppendLine();
        s.AppendLine("## Worst scenes");
        s.AppendLine();
        foreach (SceneResult r in compared.Take(15))
        {
            s.AppendLine(FormattableString.Invariant($"### {r.Name} (SSIM {r.Metrics!.Ssim:F4}, {r.Metrics.DiffPercent:F2}% differing)"));
            s.AppendLine();
            s.AppendLine($"![{r.Name}](compare/{r.Name}.png)");
            s.AppendLine();
        }

        if (text.Count > 0)
        {
            s.AppendLine("## Text conformance (FormattedText)");
            s.AppendLine();
            s.AppendLine("Differences WPF NT minus WPF, in DIPs. Character columns: largest difference of a character's highlight box edges.");
            s.AppendLine();
            s.AppendLine("| Probe | Width | Height | Baseline | Extent | Char x | Char y | Advance | Lines (NT/WPF) | Error | Status |");
            s.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---|");
            foreach (TextResult t in text.OrderByDescending(t => t.Error))
            {
                s.AppendLine(FormattableString.Invariant(
                    $"| {t.Id} | {t.Width:F2} | {t.Height:F2} | {t.Baseline:F2} | {t.Extent:F2} | {t.CharacterX:F2} | {t.CharacterY:F2} | {t.Advance:F2} | {t.ActualLines}/{t.ExpectedLines} | {t.Error:F2} | {t.Status} |"));
            }
        }

        File.WriteAllText(path, s.ToString());
    }

    private static string FindRepoRoot()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (string? dir = start; dir != null; dir = Path.GetDirectoryName(dir))
            {
                if (File.Exists(Path.Combine(dir, "WPF-NT.slnx")))
                {
                    return dir;
                }
            }
        }

        throw new InvalidOperationException("WPF-NT.slnx not found above the current or the program's directory.");
    }
}

public sealed class SceneResult
{
    public string Name { get; set; } = "";
    public string Theme { get; set; } = "";
    public ImageMetrics? Metrics { get; set; }
    public string? Error { get; set; }
    public string Status { get; set; } = "";
}

public sealed class TextResult
{
    public string Id { get; set; } = "";
    public double Width { get; set; }
    public double Height { get; set; }
    public double Baseline { get; set; }
    public double Extent { get; set; }
    public double CharacterX { get; set; }
    public double CharacterY { get; set; }
    public double Advance { get; set; }
    public int MissingBoxes { get; set; }
    public int ExpectedLines { get; set; }
    public int ActualLines { get; set; }
    public double Error { get; set; }
    public string Status { get; set; } = "";
}

public sealed class SceneThreshold
{
    public double DiffPercent { get; set; }
    public double Ssim { get; set; }
}

/// <summary>
/// Per-scene and per-probe thresholds (baseline.json): a scene regresses when its differing pixels exceed the
/// baseline by more than 0.5 percentage points or its SSIM drops by more than 0.005; a text probe when its error grows
/// by more than 0.25 DIP. Updated deliberately with --update-baseline.
/// </summary>
public sealed class Baseline
{
    public int Tolerance { get; set; } = 16;
    public SortedDictionary<string, SceneThreshold> Scenes { get; set; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, double> Text { get; set; } = new(StringComparer.Ordinal);

    public static Baseline Load(string path)
    {
        if (!File.Exists(path))
        {
            return new Baseline();
        }

        Baseline? baseline = JsonSerializer.Deserialize<Baseline>(File.ReadAllText(path), TextProbes.Json);
        return baseline ?? new Baseline();
    }

    public void Update(List<SceneResult> results, List<TextResult> text, bool complete)
    {
        if (complete)
        {
            Scenes.Clear();
            Text.Clear();
        }

        foreach (SceneResult r in results.Where(r => r.Metrics != null))
        {
            Scenes[r.Name] = new SceneThreshold
            {
                DiffPercent = Math.Ceiling(r.Metrics!.DiffPercent * 100) / 100,
                Ssim = Math.Floor(r.Metrics.Ssim * 10000) / 10000,
            };
        }

        foreach (TextResult t in text)
        {
            Text[t.Id] = t.Error;
        }
    }

    public void Save(string path)
    {
        // Zeros are written too: a missing entry means "not in the baseline".
        var options = new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        File.WriteAllText(path, JsonSerializer.Serialize(this, options) + Environment.NewLine);
    }
}
