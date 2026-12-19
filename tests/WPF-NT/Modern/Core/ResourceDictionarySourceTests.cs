// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.IO;
using System.Windows;

namespace WpfNt.Modern.Tests;

/// <summary>
/// <c>ResourceDictionary.Source</c> closes the dictionary's file on every path: a file that fails to load must not stay
/// open (locked on Windows) until the stream is finalized, so no garbage collection is needed to save or delete it.
/// </summary>
public sealed class ResourceDictionarySourceTests : ModernTest
{
    [Test]
    public void FailedLoad_ClosesTheFile()
    {
        string path = Path.Combine(Path.GetTempPath(), $"wpfnt-rd-{Guid.NewGuid():N}.xaml");
        File.WriteAllText(path, "<ResourceDictionary xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><Unknown.Element /></ResourceDictionary>");
        try
        {
            ResourceDictionary dictionary = new();
            True(CatchesAny(() => dictionary.Source = new Uri(path)), "the broken dictionary does not load");

            // Exclusive access: refused while any stream of this process still has the file open.
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public void SuccessfulLoad_ClosesTheFile()
    {
        string path = Path.Combine(Path.GetTempPath(), $"wpfnt-rd-{Guid.NewGuid():N}.xaml");
        File.WriteAllText(path, "<ResourceDictionary xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"><SolidColorBrush x:Key=\"B\" Color=\"Red\" /></ResourceDictionary>");
        try
        {
            ResourceDictionary dictionary = new() { Source = new Uri(path) };
            True(dictionary.Contains("B"));
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static bool CatchesAny(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (Exception)
        {
            return true;
        }
    }
}
