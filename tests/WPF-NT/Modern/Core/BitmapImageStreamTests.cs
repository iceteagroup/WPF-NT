// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WpfNt.Modern.Tests;

/// <summary>Gives a PNG of 3 x 2 pixels as a stream (<see cref="BitmapImageStreamTests"/>).</summary>
public sealed class PngStreamExtension : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(3, 2, 96, 96, PixelFormats.Bgr32, null, new byte[24], 12)));
        var stream = new MemoryStream();
        encoder.Save(stream);
        stream.Position = 0;
        return stream;
    }
}

/// <summary><see cref="BitmapImage.StreamSource"/> set in XAML, which also has a base URI.</summary>
public sealed class BitmapImageStreamTests : ModernTest
{
    [Test]
    public void StreamSourceInXamlWithABaseUri_Loads()
    {
        foreach (string options in new[] { "", "CacheOption='OnLoad'", "CreateOptions='IgnoreImageCache'" })
        {
            string xaml = "<Image xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                $"xmlns:t='clr-namespace:WpfNt.Modern.Tests;assembly={typeof(PngStreamExtension).Assembly.GetName().Name}'>" +
                $"<Image.Source><BitmapImage {options} StreamSource='{{t:PngStream}}'/></Image.Source></Image>";
            var image = (Image)XamlReader.Parse(xaml, new ParserContext { BaseUri = new Uri(Path.Combine(AppContext.BaseDirectory, "page.xaml")) });
            var bitmap = (BitmapImage)image.Source;
            Equal(3, bitmap.PixelWidth);
            Equal(2, bitmap.PixelHeight);
        }
    }
}
