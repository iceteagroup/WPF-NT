// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;

namespace WpfNt.Modern.Tests;

/// <summary>Resource dictionaries of elements, created while the system's resources are loaded.</summary>
public sealed class ResourceDictionaryOwnerTests : ModernTest
{
    private static bool IsThemeDictionary(ResourceDictionary dictionary) =>
        (bool)typeof(ResourceDictionary).GetProperty("IsThemeDictionary", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(dictionary);

    [Test]
    public void CreatedWhileThemesLoad_IsNotAThemeDictionary()
    {
        var element = new Button();
        var content = new System.Windows.Documents.Paragraph();
        ResourceDictionary theme;
        SystemResources.IsSystemResourcesParsing = true;
        try
        {
            _ = element.Resources;
            _ = content.Resources;
            theme = new ResourceDictionary();
        }
        finally
        {
            SystemResources.IsSystemResourcesParsing = false;
        }

        var merged = new ResourceDictionary();
        element.Resources.MergedDictionaries.Add(merged);
        True(!IsThemeDictionary(element.Resources), "the element's dictionary is a theme dictionary");
        True(!IsThemeDictionary(content.Resources), "the content element's dictionary is a theme dictionary");
        True(!IsThemeDictionary(merged), "the merged dictionary is a theme dictionary");
        True(IsThemeDictionary(theme), "a theme's dictionary is not a theme dictionary");
    }
}
