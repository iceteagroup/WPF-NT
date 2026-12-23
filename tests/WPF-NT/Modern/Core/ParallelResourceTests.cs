// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Resources;

namespace WpfNt.Modern.Tests;

/// <summary>Several threads that read the same resource at the same time.</summary>
public sealed class ParallelResourceTests : ModernTest
{
    [Test]
    public void TheSameResource_CanBeReadOnSeveralThreads()
    {
        var uri = new Uri("/PresentationFramework.Aero2;component/themes/aero2.normalcolor.xaml", UriKind.Relative);
        var errors = new ConcurrentQueue<Exception>();
        using var start = new Barrier(8);
        var threads = Enumerable.Range(0, 8).Select(_ => new Thread(() =>
        {
            start.SignalAndWait();
            try
            {
                for (int i = 0; i < 3000; i++)
                {
                    StreamResourceInfo info = Application.GetResourceStream(uri);
                    info.Stream.Dispose();
                }
            }
            catch (Exception e)
            {
                errors.Enqueue(e);
            }
        })).ToList();
        threads.ForEach(t => t.Start());
        threads.ForEach(t => t.Join());
        Equal("", string.Join(Environment.NewLine, errors));
    }
}
