// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Data;

namespace WpfNt.Modern.Tests;

/// <summary>A data item whose errors change again while a binding shows the last change.</summary>
public sealed class NotifyDataErrorReentrancyTests : ModernTest
{
    [Test]
    public void ErrorsThatChangeInAnErrorHandler_AreShownCorrectly()
    {
        foreach (string[] last in new string[][] { [], ["d"], ["a", "c", "d"] })
        {
            var source = new Source();
            var box = new TextBox();
            box.SetBinding(TextBox.TextProperty, new Binding(nameof(Source.Name)) { Source = source, NotifyOnValidationError = true });
            Host(box, 100, 30);
            source.Set("a");
            Equal("a", Shown(box));
            bool changed = false;
            Validation.AddErrorHandler(box, (_, e) =>
            {
                if (e.Action == ValidationErrorEventAction.Added && !changed)
                {
                    changed = true;
                    source.Set(last);
                }
            });
            source.Set("b", "c");
            Equal(string.Join(",", last), Shown(box));
            Equal(last.Length > 0, Validation.GetHasError(box));
            CloseWindows();
        }
    }

    private static string Shown(TextBox box) => string.Join(",", Validation.GetErrors(box).Select(e => (string)e.ErrorContent).Order());

    public sealed class Source : INotifyDataErrorInfo
    {
        private string[] _errors = [];

        public event EventHandler<DataErrorsChangedEventArgs> ErrorsChanged;

        public string Name { get; set; }

        public bool HasErrors => _errors.Length > 0;

        public void Set(params string[] errors)
        {
            _errors = errors;
            ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(nameof(Name)));
        }

        public IEnumerable GetErrors(string propertyName) => propertyName == nameof(Name) ? _errors : Array.Empty<string>();
    }
}
