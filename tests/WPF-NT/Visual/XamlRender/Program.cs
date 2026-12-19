// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Renders each XAML scene (a UIElement, sized by its Width/Height) to a PNG file, headless.
//
//   XamlRender <output dir> [scene.xaml...]   (default: every Scenes/*.xaml next to the program)
string output = args.Length > 0 ? args[0] : ".";
Directory.CreateDirectory(output);
IEnumerable<string> scenes = args.Length > 1 ? args.Skip(1) : Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Scenes"), "*.xaml").Order();

int failures = 0;
foreach (string scene in scenes)
{
    string name = Path.GetFileNameWithoutExtension(scene);
    try
    {
        var element = (FrameworkElement)XamlReader.Parse(File.ReadAllText(scene));
        double width = double.IsNaN(element.Width) ? 400 : element.Width;
        double height = double.IsNaN(element.Height) ? 300 : element.Height;
        element.Measure(new Size(width, height));
        element.Arrange(new Rect(0, 0, width, height));
        element.UpdateLayout();

        const double Dpi = 96;
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(width * Dpi / 96), (int)Math.Ceiling(height * Dpi / 96), Dpi, Dpi, PixelFormats.Pbgra32);
        bitmap.Render(element);
        byte[] pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
        Png.Write(Path.Combine(output, name + ".png"), pixels, bitmap.PixelWidth, bitmap.PixelHeight);
        Console.WriteLine($"{name}: ok");
    }
    catch (Exception e)
    {
        failures++;
        Console.WriteLine($"{name}: {e}");
    }
}

return failures;
