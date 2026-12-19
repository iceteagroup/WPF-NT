// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace WpfNt.Fidelity;

/// <summary>A scene of the fidelity corpus: a XAML file under Scenes/ and the directives in its "fidelity:" comment.</summary>
public sealed record Scene(string Name, string Path, string Theme)
{
    /// <summary>The scenes in a folder (recursively), named by their path relative to it without extension, '/' replaced by '-'.</summary>
    public static IReadOnlyList<Scene> Discover(string scenesRoot)
    {
        var scenes = new List<Scene>();
        foreach (string path in Directory.GetFiles(scenesRoot, "*.xaml", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            scenes.Add(Load(scenesRoot, path));
        }

        return scenes;
    }

    public static Scene Load(string scenesRoot, string path)
    {
        string relative = System.IO.Path.GetRelativePath(scenesRoot, path).Replace('\\', '/');
        string name = relative[..^".xaml".Length].Replace('/', '-');
        string theme = "Aero2";
        // Directives: a comment "<!-- fidelity: key=value; key=value -->".
        string text = File.ReadAllText(path);
        int start = text.IndexOf("<!-- fidelity:", StringComparison.Ordinal);
        int end = start < 0 ? -1 : text.IndexOf("-->", start, StringComparison.Ordinal);
        if (end > 0)
        {
            string body = text[(start + "<!-- fidelity:".Length)..end];
            foreach (string part in body.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                string[] kv = part.Split('=', 2, StringSplitOptions.TrimEntries);
                if (kv.Length == 2 && kv[0] == "theme")
                {
                    theme = kv[1];
                }
            }
        }

        return new Scene(name, path, theme);
    }
}

/// <summary>
/// Loads and renders scenes the same way on both sides (Microsoft's WPF for the references, WPF NT for the
/// comparison): the scene is parsed with its folder as base URI, placed in a white <see cref="Border"/> that carries
/// the corpus fonts and the theme dictionary, laid out at its Width/Height, the dispatcher is drained, and the result is
/// drawn with <see cref="RenderTargetBitmap"/>.
/// </summary>
public static class SceneHost
{
    public const string SansKey = "FidelitySans";
    public const string SerifKey = "FidelitySerif";
    public const string MonoKey = "FidelityMono";

    /// <summary>Creates the <see cref="Application"/> pack URIs need (pack://application:,,,/Assembly;component/...).</summary>
    public static void Initialize()
    {
        if (Application.Current == null)
        {
            _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        }
    }

    public static FontFamily Font(string scenesRoot, string family) =>
        new(new Uri(System.IO.Path.GetFullPath(System.IO.Path.Combine(scenesRoot, "Fonts")) + System.IO.Path.DirectorySeparatorChar), "./#" + family);

    public static Uri? ThemeUri(string theme) => theme switch
    {
        "Aero2" => new Uri("pack://application:,,,/PresentationFramework.Aero2;component/themes/Aero2.NormalColor.xaml"),
        "Fluent.Light" => new Uri("pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.Light.xaml"),
        "Fluent.Dark" => new Uri("pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.Dark.xaml"),
        "None" => null,
        _ => throw new ArgumentException($"Unknown theme '{theme}'."),
    };

    /// <summary>Renders a scene; returns straight BGRA pixels (opaque: the scene sits on white).</summary>
    public static (byte[] Bgra, int Width, int Height) Render(Scene scene, string scenesRoot, double dpi)
    {
        var context = new ParserContext { BaseUri = new Uri(System.IO.Path.GetFullPath(scene.Path)) };
        var host = new Border { Background = Brushes.White, SnapsToDevicePixels = false };
        host.SetValue(TextElement.FontFamilyProperty, Font(scenesRoot, "Liberation Sans"));
        host.SetValue(TextElement.FontSizeProperty, 12.0);
        host.Resources[SansKey] = Font(scenesRoot, "Liberation Sans");
        host.Resources[SerifKey] = Font(scenesRoot, "Liberation Serif");
        host.Resources[MonoKey] = Font(scenesRoot, "Liberation Mono");
        Uri? theme = ThemeUri(scene.Theme);
        if (theme != null)
        {
            host.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = theme });
        }

        // Scenes name this assembly (FidelityShader) "WpfNt.Fidelity"; the reference renderer's assembly has another name.
        FidelityShader.ShadersRoot = System.IO.Path.Combine(System.IO.Path.GetFullPath(scenesRoot), "Shaders");
        string xaml = File.ReadAllText(scene.Path).Replace(
            "assembly=WpfNt.Fidelity\"", "assembly=" + typeof(SceneHost).Assembly.GetName().Name + "\"", StringComparison.Ordinal);
        using (var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(xaml)))
        {
            host.Child = (UIElement)XamlReader.Load(stream, context);
        }

        var root = (FrameworkElement)host.Child;
        double width = double.IsNaN(root.Width) ? 200 : root.Width;
        double height = double.IsNaN(root.Height) ? 150 : root.Height;
        for (int pass = 0; pass < 3; pass++)
        {
            host.Measure(new Size(width, height));
            host.Arrange(new Rect(0, 0, width, height));
            host.UpdateLayout();
            Drain();
        }

        int pixelWidth = (int)Math.Ceiling(width * dpi / 96);
        int pixelHeight = (int)Math.Ceiling(height * dpi / 96);
        var bitmap = new RenderTargetBitmap(pixelWidth, pixelHeight, dpi, dpi, PixelFormats.Pbgra32);
        bitmap.Render(host);
        var pixels = new byte[pixelWidth * pixelHeight * 4];
        bitmap.CopyPixels(pixels, pixelWidth * 4, 0);
        return (Png.Unpremultiply(pixels), pixelWidth, pixelHeight);
    }

    /// <summary>Runs the dispatcher until it is idle (bindings, deferred template work, Loaded events).</summary>
    public static void Drain()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }
}
