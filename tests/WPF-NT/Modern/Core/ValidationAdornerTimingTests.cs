// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;

namespace WpfNt.Modern.Tests;

/// <summary>The error border of a control whose error goes away before the border was shown.</summary>
public sealed class ValidationAdornerTimingTests : ModernTest
{
    [Test]
    public void ErrorClearedBeforeTheBorderIsShown_LeavesNoBorder()
    {
        var host = new ContentControl();
        Host(host, 200, 100);
        var source = new Source();
        var box = new TextBox { DataContext = source, Width = 80 };
        box.SetBinding(TextBox.TextProperty, new Binding(nameof(Source.Text)));
        True(Validation.GetHasError(box)); // the box has no adorner layer yet: the border is shown later
        host.Content = box;
        host.UpdateLayout();
        source.Clear();
        DoEvents();
        True(!Validation.GetHasError(box));
        Equal(0, Borders(box));

        source.Fail();
        DoEvents();
        Equal(1, Borders(box));
    }

    private static int Borders(TextBox box) => AdornerLayer.GetAdornerLayer(box).GetAdorners(box)?.Length ?? 0;

    private sealed class Source : INotifyDataErrorInfo
    {
        public event EventHandler<DataErrorsChangedEventArgs> ErrorsChanged;

        public string Text { get; set; } = "text";

        public bool HasErrors { get; private set; } = true;

        public IEnumerable GetErrors(string propertyName) => HasErrors && propertyName == nameof(Text) ? new[] { "wrong" } : Array.Empty<string>();

        public void Clear() => Set(false);

        public void Fail() => Set(true);

        private void Set(bool errors)
        {
            HasErrors = errors;
            ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(nameof(Text)));
        }
    }
}
