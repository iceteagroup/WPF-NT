// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media.Animation;

namespace WpfNt.Modern.Tests;

/// <summary>
/// What applications can observe of the data binding engine, for the parts that WPF NT rewrote (docs/PERFORMANCE.md, "Data
/// binding"). Every test but the one about time passes on WPF's own engine too.
/// </summary>
public sealed class BindingEngineTests : ModernTest
{
    private static readonly string[] s_names = ["A", "a", "B", "C", "D", "E", "F", "G", "H", "I", "J", "K", ""];

    [Test]
    public void Listeners_AreDeliveredInOrder_WhateverIsAddedAndRemoved()
    {
        // Random changes to the listeners of one source, compared with a plain list. Few listeners and many, because the
        // engine keeps them differently.
        foreach (int limit in new[] { 6, 30, 400 })
        {
            var random = new Random(limit);
            var source = new Node();
            var model = new List<(Listener Listener, string Name)>();
            var received = new List<Listener>();
            var listeners = new Listener[limit];
            for (int i = 0; i < limit; i++)
            {
                listeners[i] = new Listener { Received = received };
            }

            for (int step = 0; step < limit * 20; step++)
            {
                Listener listener = listeners[random.Next(limit)];
                string name = s_names[random.Next(s_names.Length)];
                if (random.Next(limit * 2) >= model.Count)
                {
                    PropertyChangedEventManager.AddHandler(source, listener.Handle, name);
                    model.Add((listener, name));
                }
                else
                {
                    if (random.Next(3) != 0)
                    {
                        (listener, name) = model[random.Next(model.Count)];
                    }

                    PropertyChangedEventManager.RemoveHandler(source, listener.Handle, name);
                    int last = model.FindLastIndex(x => x.Listener == listener && Same(x.Name, name));
                    if (last >= 0)
                    {
                        model.RemoveAt(last);
                    }
                }

                if (step % 7 == 0)
                {
                    string raised = s_names[random.Next(s_names.Length - 1)];
                    received.Clear();
                    source.Raise(raised);

                    // Those of the property first, then those of any property.
                    IEnumerable<Listener> expected = model.Where(x => Same(x.Name, raised)).Concat(model.Where(x => x.Name == "")).Select(x => x.Listener);
                    True(expected.SequenceEqual(received), $"step {step} of {limit}: {raised}");

                    // (the order among properties is not defined)
                    received.Clear();
                    source.Raise("");
                    True(model.Select(x => x.Listener.Id).Order().SequenceEqual(received.Select(x => x.Id).Order()), $"step {step} of {limit}: all");
                }
            }
        }

        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    [Test]
    public void Listeners_MayChangeWhileTheyAreCalled()
    {
        foreach (int count in new[] { 3, 100 })
        {
            var source = new Node();
            var received = new List<Listener>();
            var listeners = new Listener[count];
            for (int i = 0; i < count; i++)
            {
                listeners[i] = new Listener { Received = received };
                PropertyChangedEventManager.AddHandler(source, listeners[i].Handle, "A");
            }

            var late = new Listener { Received = received };
            listeners[0].Then = () =>
            {
                listeners[0].Then = null;
                PropertyChangedEventManager.RemoveHandler(source, listeners[1].Handle, "A");
                PropertyChangedEventManager.AddHandler(source, late.Handle, "A");
                source.Raise("A");      // nested: sees the change
            };

            source.Raise("A");

            // The delivery that was under way still goes to those who listened when it began.
            Equal(1 + count + count - 1, received.Count);
            Equal(1, received.Count(x => x == listeners[1]));
            Equal(1, received.Count(x => x == late));
            received.Clear();
            source.Raise("A");
            True(listeners.Where((_, i) => i != 1).Append(late).SequenceEqual(received));
        }
    }

    [Test]
    public void Listeners_HearASourceThatRaisesInTheNameOfAnother()
    {
        // The sender says whose listeners are meant, not the object that raised the event.
        var received = new List<Listener>();
        var source = new Node { A = "1" };
        var other = new Node { A = "2" };
        var ofSource = new Listener { Received = received };
        var ofOther = new Listener { Received = received };
        PropertyChangedEventManager.AddHandler(source, ofSource.Handle, "A");
        PropertyChangedEventManager.AddHandler(other, ofOther.Handle, "A");
        source.Raise("A", sender: other);
        source.Raise("A", sender: new Node());
        True(received.SequenceEqual([ofOther]));
    }

    [Test]
    public void Bindings_TakeChangesFromOtherThreads()
    {
        if (OperatingSystem.IsBrowser())
        {
            throw new TestSkippedException("One thread in the browser");
        }

        var source = new Node { A = "1" };
        var block = new TextBlock();
        block.SetBinding(TextBlock.TextProperty, new Binding("A") { Source = source });
        Task.Run(() => source.A = "2").Wait();
        Equal("1", block.Text);
        DoEvents();
        Equal("2", block.Text);
    }

    [Test]
    public void Bindings_ThatShareASource_MayBeDetachedInAnyOrder()
    {
        var random = new Random(1);
        var source = new Node { A = "1" };
        var element = new TextBlock { Text = "1" };     // a DependencyObject as the source
        var blocks = new List<TextBlock>();
        for (int i = 0; i < 300; i++)
        {
            var block = new TextBlock();
            block.SetBinding(TextBlock.TextProperty, new Binding("A") { Source = source });
            block.SetBinding(FrameworkElement.TagProperty, new Binding("Text") { Source = element });
            blocks.Add(block);
        }

        var detached = new List<TextBlock>();
        for (int n = 2; blocks.Count > 0; n++)
        {
            for (int i = 0; i < 40 && blocks.Count > 0; i++)
            {
                TextBlock block = blocks[random.Next(blocks.Count)];
                BindingOperations.ClearBinding(block, TextBlock.TextProperty);
                BindingOperations.ClearBinding(block, FrameworkElement.TagProperty);
                blocks.Remove(block);
                detached.Add(block);
            }

            source.A = element.Text = n.ToString(CultureInfo.InvariantCulture);
            True(blocks.All(x => x.Text == source.A && (string)x.Tag == source.A));
            True(detached.All(x => x.Text == "" && x.Tag == null));
        }

        Equal(0, source.Handlers);
    }

    [Test]
    public void Bindings_ThatShareASource_AreDetachedInLinearTime()
    {
        // 20 times as many took 400 times as long (several seconds). Generous, for a busy machine.
        var source = new Node { A = "1" };
        var root = new StackPanel { DataContext = source };
        StackPanel group = null;
        for (int i = 0; i < 40_000; i++)
        {
            if (i % 200 == 0)
            {
                root.Children.Add(group = new StackPanel());
            }

            var block = new TextBlock();
            block.SetBinding(TextBlock.TextProperty, new Binding("A"));
            group.Children.Add(block);
        }

        DoEvents();     // bindings made before their element has a data context wait for the dispatcher
        Equal("1", ((TextBlock)group.Children[199]).Text);
        var time = System.Diagnostics.Stopwatch.StartNew();
        root.DataContext = new Node { A = "2" };
        True(time.ElapsedMilliseconds < Budget(2000), $"{time.ElapsedMilliseconds} ms");
        Equal("2", ((TextBlock)group.Children[199]).Text);
        Equal(0, source.Handlers);
    }

    [Test]
    public void Bindings_DoNotKeepTargetsOrSourcesAlive()
    {
        var source = new Node { A = "1" };
        var element = new TextBlock { Text = "1" };
        WeakReference[] targets = Bind(source, element, 100);
        WeakReference dropped = BindToNewSource(out TextBlock target);
        Collect();
        True(targets.All(x => !x.IsAlive), "a source keeps its targets");
        True(!dropped.IsAlive, "a binding keeps its source");

        // The idle clean-up stops listening; the source still works for a target that comes later.
        DoEvents();
        Collect();
        DoEvents();
        source.A = element.Text = "2";
        var late = new TextBlock();
        late.SetBinding(TextBlock.TextProperty, new Binding("A") { Source = source });
        source.A = "3";
        Equal("3", late.Text);
        BindingOperations.ClearBinding(late, TextBlock.TextProperty);
        Equal(0, source.Handlers);
        GC.KeepAlive(target);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference[] Bind(Node source, TextBlock element, int count)
        {
            var targets = new WeakReference[count];
            for (int i = 0; i < count; i++)
            {
                var block = new TextBlock();
                block.SetBinding(TextBlock.TextProperty, new Binding("A") { Source = source });
                block.SetBinding(FrameworkElement.TagProperty, new Binding("Text") { Source = element });
                targets[i] = new WeakReference(block);
            }

            return targets;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference BindToNewSource(out TextBlock target)
        {
            // By data context, which the next one replaces: a Binding with a Source refers to it strongly.
            var source = new Node { A = "1", Child = new Node { A = "2" } };
            target = new TextBlock { DataContext = source };
            target.SetBinding(TextBlock.TextProperty, new Binding("Child.A"));
            target.DataContext = new Node { A = "3" };
            return new WeakReference(source);
        }

        static void Collect()
        {
            for (int i = 0; i < 3; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
        }
    }

    /// <summary>One sequence of changes, every call an application sees of it, in order.</summary>
    [Test]
    public void Binding_CallsTheApplicationAsWpfDoes()
    {
        var log = new StringBuilder();
        void Log(string text) => log.Append(text).Append('\n');
        var converter = new LoggingConverter { Log = Log };
        var first = new Node { A = "1", Child = new Node { A = "c1" }, Log = Log, Id = "first" };
        first.Child.Log = Log;
        first.Child.Id = "child";
        var second = new Node { A = "x", Child = new Node { A = "cx" }, Id = "second", Log = Log };

        Log("# attach");
        var box = new TextBox { DataContext = first };
        box.TextChanged += (_, _) => Log($"text={box.Text}");
        Binding.AddTargetUpdatedHandler(box, (_, e) => Log($"target updated {e.Property.Name}"));
        Binding.AddSourceUpdatedHandler(box, (_, e) => Log($"source updated {e.Property.Name}"));
        box.SetBinding(TextBox.TextProperty, new Binding("A")
        {
            Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged, Converter = converter,
            NotifyOnTargetUpdated = true, NotifyOnSourceUpdated = true, ValidationRules = { new NotBad() },
        });
        box.SetBinding(FrameworkElement.TagProperty, new Binding("Child.A") { Converter = converter, FallbackValue = "fallback", TargetNullValue = "null" });

        Log("# source change");
        first.A = "2";
        first.Raise("a");               // another case: not this property, for the path
        first.Raise("");
        first.Raise("Other");
        Log("# nested");
        first.Child.A = "c2";
        Node child = first.Child;
        first.Child = new Node { A = "c3" };
        child.A = "unheard";
        Log($"tag={box.Tag}");
        first.Child = null;
        Log($"tag={box.Tag}");
        first.Child = new Node();
        Log($"tag={box.Tag}");
        Log("# target change");
        box.Text = "typed";
        box.Text = "bad";
        Log($"error={Validation.GetHasError(box)} source={first.A}");
        first.A = "good";
        Log($"error={Validation.GetHasError(box)} text={box.Text}");
        Log("# data context");
        box.DataContext = second;
        first.A = "unheard";
        box.DataContext = null;
        Log($"text={box.Text} tag={box.Tag} status={box.GetBindingExpression(TextBox.TextProperty).Status}");
        box.DataContext = new Other { A = "other type" };
        Log($"text={box.Text} tag={box.Tag} status={box.GetBindingExpression(FrameworkElement.TagProperty).Status}");
        Log("# multi");
        var multi = new MultiBinding { StringFormat = "{0}|{1}", Bindings = { new Binding("A") { Source = second }, new Binding("Child.A") { Source = second } } };
        var block = new TextBlock();
        block.SetBinding(TextBlock.TextProperty, multi);
        second.A = "m";
        Log($"multi={block.Text}");
        DoEvents();
        Log($"multi={block.Text}");
        Log("# currency");
        var items = new ObservableCollection<Node> { new() { A = "i0" }, new() { A = "i1" } };
        block.SetBinding(TextBlock.TextProperty, new Binding("/A") { Source = items });
        Log($"current={block.Text}");
        CollectionViewSource.GetDefaultView(items).MoveCurrentToNext();
        Log($"current={block.Text}");
        items[1].A = "i2";
        items[0].A = "unheard";
        Log($"current={block.Text}");
        CollectionViewSource.GetDefaultView(items).MoveCurrentToNext();
        Log($"current={block.Text}");
        Log("# detach");
        BindingOperations.ClearAllBindings(box);
        second.A = "unheard";
        Log($"handlers={first.Handlers} {second.Handlers} {items[1].Handlers}");

        if (Environment.GetEnvironmentVariable("WPFNT_BINDING_TRACE") is { } path)
        {
            File.WriteAllText(path, log.ToString());
        }

        Equal(ExpectedTrace, log.ToString().TrimEnd());
    }

    [Test]
    public void Change_LeavesWhatLiesOnTopOfTheBinding()
    {
        // A new value of a binding that nothing covers is stored directly. Anything on top of it must still have its say.
        var source = new Number { Value = 1 };
        var target = new Target();
        Host(target, 100, 100);

        foreach (DependencyProperty property in new[] { Target.PlainProperty, Target.CoercedProperty, Target.InheritedProperty })
        {
            target.Changes.Clear();
            source.Value = 1;
            BindingOperations.SetBinding(target, property, new Binding(nameof(Number.Value)) { Source = source });
            source.Value = 2;
            source.Value = 2;       // the same value again: no change
            Equal("0>1 1>2", string.Join(' ', target.Changes.Select(x => $"{x.OldValue}>{x.NewValue}")));
            target.Changes.Clear();

            source.Value = 200;
            double expected = property == Target.CoercedProperty ? 100 : 200;
            Equal(expected, (double)target.GetValue(property));
            Equal(expected == 100, DependencyPropertyHelper.GetValueSource(target, property).IsCoerced);
            source.Value = 3;
            True(!DependencyPropertyHelper.GetValueSource(target, property).IsCoerced);

            // The arguments of an earlier change keep their values.
            Equal($"2>{expected} {expected}>3", string.Join(' ', target.Changes.Select(x => $"{x.OldValue}>{x.NewValue}")));

            target.SetCurrentValue(property, 50.0);
            True(DependencyPropertyHelper.GetValueSource(target, property).IsCurrent);
            source.Value = 4;
            Equal(4.0, (double)target.GetValue(property));
            True(!DependencyPropertyHelper.GetValueSource(target, property).IsCurrent);

            target.BeginAnimation(property, new DoubleAnimation(70, 70, TimeSpan.FromMilliseconds(1)));
            for (int i = 0; i < 100 && (double)target.GetValue(property) != 70; i++)
            {
                DoEvents(20);
            }

            source.Value = 5;
            Equal(70.0, (double)target.GetValue(property));
            target.BeginAnimation(property, null);
            Equal(5.0, (double)target.GetValue(property));

            source.Value = 6;
            Equal(6.0, (double)target.GetValue(property));
            True(BindingOperations.GetBindingExpression(target, property) != null);
            BindingOperations.ClearBinding(target, property);
            source.Value = 7;
            Equal(0.0, (double)target.GetValue(property));
        }
    }

    [Test]
    public void Change_ReachesInheritingElements()
    {
        var source = new Number { Value = 1 };
        var child = new Target();
        var parent = new Target { Child = child };
        BindingOperations.SetBinding(parent, Target.InheritedProperty, new Binding(nameof(Number.Value)) { Source = source });
        source.Value = 2;
        source.Value = 3;
        Equal(3.0, (double)child.GetValue(Target.InheritedProperty));
        Equal("0>1 1>2 2>3", string.Join(' ', child.Changes.Select(x => $"{x.OldValue}>{x.NewValue}")));
        Equal(BaseValueSource.Inherited, DependencyPropertyHelper.GetValueSource(child, Target.InheritedProperty).BaseValueSource);
    }

    [Test]
    public void Change_MayReplaceTheBindingItCameFrom()
    {
        var source = new Number { Value = 1 };
        var target = new Target();
        BindingOperations.SetBinding(target, Target.PlainProperty, new Binding(nameof(Number.Value)) { Source = source });
        target.Then = () => target.SetValue(Target.PlainProperty, 9.0);
        source.Value = 2;
        Equal(9.0, (double)target.GetValue(Target.PlainProperty));
        True(BindingOperations.GetBindingExpression(target, Target.PlainProperty) == null);
        source.Value = 3;
        Equal(9.0, (double)target.GetValue(Target.PlainProperty));
    }

    [Test]
    public void DataErrors_AreFoundWhenTheSourceOrTheValueHasThem()
    {
        // Sources without INotifyDataErrorInfo skip the look for errors, until there is one.
        var plain = new Node { A = "a" };
        var faulty = new FaultyNode { A = "f" };
        var block = new TextBlock { DataContext = plain };
        block.SetBinding(TextBlock.TextProperty, new Binding("A"));
        plain.A = "b";
        True(!Validation.GetHasError(block));
        block.DataContext = faulty;
        True(Validation.GetHasError(block));
        faulty.A = "g";
        Equal("g", block.Text);
        Equal("wrong A", Validation.GetErrors(block)[0].ErrorContent);
        block.DataContext = plain;
        True(!Validation.GetHasError(block));
        plain.A = "c";
        Equal("c", block.Text);

        // the value itself
        var outer = new Holder { Value = "x" };
        block.SetBinding(FrameworkElement.TagProperty, new Binding(nameof(Holder.Value)) { Source = outer });
        True(!Validation.GetHasError(block));
        outer.Value = faulty;
        True(Validation.GetHasError(block));
        outer.Value = "y";
        True(!Validation.GetHasError(block));
    }

    // As WPF's engine has it: recorded with WPFNT_BINDING_TRACE before WPF NT changed the engine.
    private const string ExpectedTrace = """
# attach
get first.A
convert 1 to String en-US
text=1
get child.A
convert c1 to Object en-US
# source change
set first.A=2
get first.A
convert 2 to String en-US
text=2
target updated Text
get first.A
convert 2 to String en-US
target updated Text
get first.A
convert 2 to String en-US
target updated Text
get child.A
convert c1 to Object en-US
# nested
set child.A=c2
get child.A
convert c2 to Object en-US
convert c3 to Object en-US
set child.A=unheard
tag=c3
tag=fallback
convert null to Object en-US
tag=null
# target change
convert back typed to String
set first.A=typed
get first.A
convert typed to String en-US
source updated Text
text=typed
text=bad
get first.A
error=True source=typed
set first.A=good
get first.A
convert good to String en-US
text=good
target updated Text
error=False text=good
# data context
get second.A
convert x to String en-US
text=x
target updated Text
convert cx to Object en-US
set first.A=unheard
text=
target updated Text
text= tag=fallback status=PathError
convert other type to String en-US
text=other type
target updated Text
text=other type tag=fallback status=PathError
# multi
get second.A
set second.A=m
get second.A
multi=m|cx
multi=m|cx
# currency
current=i0
current=i1
current=i2
current=
# detach
text=
set second.A=unheard
handlers=0 0 0
""";

    public sealed class Number : INotifyPropertyChanged
    {
        private double _value;

        public double Value { get => _value; set { _value = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value))); } }

        public event PropertyChangedEventHandler PropertyChanged;
    }

    public sealed class Holder : INotifyPropertyChanged
    {
        private object _value;

        public object Value { get => _value; set { _value = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value))); } }

        public event PropertyChangedEventHandler PropertyChanged;
    }

    public sealed class FaultyNode : INotifyPropertyChanged, INotifyDataErrorInfo
    {
        private string _a;

        public string A { get => _a; set { _a = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(A))); } }

        public bool HasErrors => true;

        public System.Collections.IEnumerable GetErrors(string propertyName) => new[] { "wrong " + propertyName };

        public event PropertyChangedEventHandler PropertyChanged;

        public event EventHandler<DataErrorsChangedEventArgs> ErrorsChanged { add { } remove { } }
    }

    private sealed class Target : Border
    {
        public static readonly DependencyProperty PlainProperty = DependencyProperty.Register("Plain", typeof(double), typeof(Target), new PropertyMetadata(0.0, OnChanged));
        public static readonly DependencyProperty CoercedProperty = DependencyProperty.Register("Coerced", typeof(double), typeof(Target), new PropertyMetadata(0.0, OnChanged, (_, value) => Math.Min((double)value, 100.0)));
        public static readonly DependencyProperty InheritedProperty = DependencyProperty.Register("Inherited", typeof(double), typeof(Target), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.Inherits, OnChanged));

        public readonly List<DependencyPropertyChangedEventArgs> Changes = [];
        public Action Then;

        private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var target = (Target)d;
            target.Changes.Add(e);
            Action then = target.Then;
            target.Then = null;
            then?.Invoke();
        }
    }

    public sealed class Node : INotifyPropertyChanged
    {
        private string _a;
        private Node _child;
        private PropertyChangedEventHandler _changed;

        public Action<string> Log;
        public string Id;
        public int Handlers;

        public string A
        {
            get
            {
                Log?.Invoke($"get {Id}.A");
                return _a;
            }
            set
            {
                Log?.Invoke($"set {Id}.A={value}");
                _a = value;
                Raise(nameof(A));
            }
        }

        public Node Child { get => _child; set { _child = value; Raise(nameof(Child)); } }

        public event PropertyChangedEventHandler PropertyChanged
        {
            add { _changed += value; Handlers++; }
            remove { _changed -= value; Handlers--; }
        }

        public void Raise(string name, object sender = null) => _changed?.Invoke(sender ?? this, new PropertyChangedEventArgs(name));
    }

    public sealed class Other
    {
        public string A { get; set; }
    }

    private sealed class Listener
    {
        private static int s_last;
        public readonly int Id = ++s_last;
        public List<Listener> Received;
        public Action Then;

        public void Handle(object sender, PropertyChangedEventArgs e)
        {
            Received.Add(this);
            Then?.Invoke();
        }
    }

    private sealed class LoggingConverter : IValueConverter
    {
        public Action<string> Log;

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            Log($"convert {value ?? "null"} to {targetType.Name} {culture.Name}");
            return value;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            Log($"convert back {value} to {targetType.Name}");
            return value;
        }
    }

    private sealed class NotBad : ValidationRule
    {
        public override ValidationResult Validate(object value, CultureInfo cultureInfo) => new((string)value != "bad", "bad");
    }
}
