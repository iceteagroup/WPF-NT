// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Diagnostics;
using System.Windows.Markup;
using System.Windows.Media;

namespace WpfNt.Modern.Tests;

/// <summary><see cref="VisualDiagnostics.GetXamlSourceInfo"/> for a template inside another template.</summary>
public sealed class NestedTemplateSourceInfoTests : ModernTest
{
    private const string Xaml = """
        <Button xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
          <Button.Template>
            <ControlTemplate TargetType="Button">
              <ContentPresenter Content="text">
                <ContentPresenter.ContentTemplate>
                  <DataTemplate>
                    <TextBlock Text="{Binding}"/>
                  </DataTemplate>
                </ContentPresenter.ContentTemplate>
              </ContentPresenter>
            </ControlTemplate>
          </Button.Template>
        </Button>
        """;

    [Test]
    public void InnerTemplate_HasSourceInfo()
    {
        MethodInfo enable = typeof(Visual).Assembly.GetType("System.Windows.Diagnostics.XamlSourceInfoHelper").GetMethod("InitializeEnableXamlSourceInfo", BindingFlags.NonPublic | BindingFlags.Static);
        enable.Invoke(null, new object[] { "1" });
        try
        {
            var button = (Button)XamlReader.Parse(Xaml);
            Host(button, 100, 50);
            var presenter = (ContentPresenter)VisualTreeHelper.GetChild(button, 0);
            Equal(4, VisualDiagnostics.GetXamlSourceInfo(presenter)?.LineNumber);
            Equal(6, VisualDiagnostics.GetXamlSourceInfo(presenter.ContentTemplate)?.LineNumber);
            Equal(7, VisualDiagnostics.GetXamlSourceInfo((DependencyObject)VisualTreeHelper.GetChild(presenter, 0))?.LineNumber);
        }
        finally
        {
            enable.Invoke(null, new object[] { null });
        }
    }
}
