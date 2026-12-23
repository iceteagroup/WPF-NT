// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Threading;

namespace WpfNt.Modern.Tests;

/// <summary>What the hooks of a <see cref="Dispatcher"/> see.</summary>
public sealed class DispatcherHookTests : ModernTest
{
    [Test]
    public void OperationPriorityChanged_SeesTheNewPriority()
    {
        Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        var seen = new List<DispatcherPriority>();
        bool ran = false;
        DispatcherOperation operation = dispatcher.BeginInvoke(DispatcherPriority.Inactive, () => { ran = true; });
        void Changed(object sender, DispatcherHookEventArgs e)
        {
            if (e.Operation == operation)
            {
                seen.Add(e.Operation.Priority);
            }
        }

        dispatcher.Hooks.OperationPriorityChanged += Changed;
        try
        {
            operation.Priority = DispatcherPriority.Background;
            operation.Priority = DispatcherPriority.Background;
            operation.Priority = DispatcherPriority.Send;
        }
        finally
        {
            dispatcher.Hooks.OperationPriorityChanged -= Changed;
        }

        Equal(2, seen.Count);
        Equal(DispatcherPriority.Background, seen[0]);
        Equal(DispatcherPriority.Send, seen[1]);
        DoEvents();
        True(ran, "the operation didn't run");

        // The priority of a finished operation stays as it is.
        operation.Priority = DispatcherPriority.Normal;
        Equal(DispatcherPriority.Send, operation.Priority);
    }
}
