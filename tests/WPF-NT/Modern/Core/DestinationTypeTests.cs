// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Xaml;

namespace WpfNt.Modern.Tests;

/// <summary>Asks for the destination type (<see cref="IDestinationTypeProvider"/>) while and after XAML is loaded.</summary>
public sealed class DestinationTypeExtension : MarkupExtension
{
    internal static readonly List<string> Seen = new();
    internal static IDestinationTypeProvider Provider;

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        Provider = (IDestinationTypeProvider)serviceProvider.GetService(typeof(IDestinationTypeProvider));
        Seen.Add(Provider.GetDestinationType()?.Name);
        return "value";
    }
}

/// <summary>A markup extension that takes a value as an argument.</summary>
public sealed class DestinationArgumentExtension(object argument) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) => argument;
}

/// <summary><see cref="IDestinationTypeProvider"/> on properties, in collections and where no property is being set.</summary>
public sealed class DestinationTypeTests : ModernTest
{
    private const string Namespaces = "xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' xmlns:t='clr-namespace:WpfNt.Modern.Tests;assembly=WpfNt.Modern.Tests'";

    [Test]
    public void OnAProperty_IsThePropertysType()
    {
        DestinationTypeExtension.Seen.Clear();
        var button = (Button)System.Windows.Markup.XamlReader.Parse($"<Button {Namespaces} Content='{{t:DestinationType}}' />");
        Equal("value", (string)button.Content);
        Equal("Object", string.Join(",", DestinationTypeExtension.Seen));
    }

    [Test]
    public void InACollection_IsTheItemType()
    {
        DestinationTypeExtension.Seen.Clear();
        System.Windows.Markup.XamlReader.Parse($"<x:Array Type='x:String' {Namespaces}><t:DestinationType /></x:Array>");
        System.Windows.Markup.XamlReader.Parse($"<ResourceDictionary {Namespaces}><t:DestinationType x:Key='key' /></ResourceDictionary>");
        System.Windows.Markup.XamlReader.Parse($"<ListBox {Namespaces}><t:DestinationType /></ListBox>");
        Equal("Object,Object,Object", string.Join(",", DestinationTypeExtension.Seen));
    }

    [Test]
    public void AsAnArgument_IsNull()
    {
        DestinationTypeExtension.Seen.Clear();
        var button = (Button)System.Windows.Markup.XamlReader.Parse($"<Button {Namespaces} Content='{{t:DestinationArgument {{t:DestinationType}}}}' />");
        Equal("value", (string)button.Content);
        Equal(1, DestinationTypeExtension.Seen.Count);
        Equal<string>(null, DestinationTypeExtension.Seen[0]);
    }

    [Test]
    public void InATemplate_IsThePropertysType()
    {
        DestinationTypeExtension.Seen.Clear();
        var template = (DataTemplate)System.Windows.Markup.XamlReader.Parse($"<DataTemplate {Namespaces}><TextBlock Text='{{t:DestinationType}}' /></DataTemplate>");
        Equal("value", ((TextBlock)template.LoadContent()).Text);
        True(DestinationTypeExtension.Seen.Count > 0 && DestinationTypeExtension.Seen.All(s => s == "String"), string.Join(",", DestinationTypeExtension.Seen));
    }

    [Test]
    public void OnTheRoot_IsNull()
    {
        DestinationTypeExtension.Seen.Clear();
        Equal("value", (string)System.Windows.Markup.XamlReader.Parse($"<t:DestinationType {Namespaces} />"));
        Equal(1, DestinationTypeExtension.Seen.Count);
        Equal<string>(null, DestinationTypeExtension.Seen[0]);
    }

    [Test]
    public void AfterLoading_IsNull()
    {
        System.Windows.Markup.XamlReader.Parse($"<Button {Namespaces} Content='{{t:DestinationType}}' />");
        True(DestinationTypeExtension.Provider.GetDestinationType() is null, "a destination type after loading");
    }
}
