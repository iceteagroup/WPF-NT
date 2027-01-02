// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;

namespace WpfNt.Perf;

/// <summary>
/// The data binding benchmark (docs/PERFORMANCE.md, "Data binding"): the same source on Microsoft's WPF and on WPF NT.
///
///   WpfNt.Perf --bindings [--counts 1000,10000,100000] [--repetitions N] [--out dir] [--label name] [filter...]
///
/// The engine scenarios bind elements that are in no window, to properties that invalidate no layout, so that they measure
/// bindings alone; the layout scenarios show TextBlocks in a window and report the update and the layout apart.
/// </summary>
public static class BindingBenchmark
{
    /// <summary>What one scenario measured, per run of all its operations (the median of the repetitions).</summary>
    public sealed record Row(string Name, int Count, double Milliseconds, double CpuMilliseconds, double AllocatedBytesPerOperation, double RetainedBytesPerOperation, int Gen0, int Gen1, int Gen2, string Note);

    private sealed record Scenario(string Name, int MaximumCount, Func<int, Run> Create);

    /// <summary>One prepared run: Body is measured; Keep holds what must live; Note is read after it.</summary>
    private sealed class Run
    {
        public required Action Body;
        public object? Keep;
        public Func<string>? Note;
        public Action? Cleanup;
        public bool Retained;
    }

    public static int Main(string[] args, string implementation)
    {
        int[] counts = (Option(args, "--counts") ?? "1000,10000,100000").Split(',').Select(c => int.Parse(c, CultureInfo.InvariantCulture)).ToArray();
        int repetitions = int.Parse(Option(args, "--repetitions") ?? "5", CultureInfo.InvariantCulture);
        string output = Option(args, "--out") ?? Path.Combine("artifacts", "perf");
        string label = Option(args, "--label") ?? implementation;
        string[] filters = args.Where((a, i) => !a.StartsWith("--", StringComparison.Ordinal) && (i == 0 || !args[i - 1].StartsWith("--", StringComparison.Ordinal) || args[i - 1] == "--bindings")).ToArray();

        // Binding errors are not what is measured, and a debugger-less trace costs nothing either way.
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Off;

        var rows = new List<Row>();
        foreach (Scenario scenario in Scenarios())
        {
            if (filters.Length > 0 && !filters.Any(f => scenario.Name.Contains(f, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            // Compiled code, filled caches: what an application has after its first window.
            for (int i = 0; i < 3; i++)
            {
                Measure(scenario, 500);
            }

            Thread.Sleep(120);
            Measure(scenario, 500);
            foreach (int count in counts.Where(c => c <= scenario.MaximumCount))
            {
                // A large run repeats less: its noise is smaller.
                int n = count >= 100000 ? Math.Min(repetitions, 3) : count <= 1000 ? repetitions * 3 : repetitions;
                var runs = new List<Row>();
                for (int i = 0; i < n; i++)
                {
                    runs.Add(Measure(scenario, count));
                }

                runs.Sort((a, b) => a.Milliseconds.CompareTo(b.Milliseconds));
                Row median = runs[runs.Count / 2];
                rows.Add(median);
                Console.WriteLine(Format(median));
            }
        }

        Directory.CreateDirectory(output);
        var text = new StringBuilder();
        text.AppendLine("name\tcount\tms\tcpu_ms\talloc_bytes_per_op\tretained_bytes_per_op\tgen0\tgen1\tgen2\tnote");
        foreach (Row r in rows)
        {
            text.AppendLine(FormattableString.Invariant($"{r.Name}\t{r.Count}\t{r.Milliseconds:F3}\t{r.CpuMilliseconds:F3}\t{r.AllocatedBytesPerOperation:F0}\t{r.RetainedBytesPerOperation:F0}\t{r.Gen0}\t{r.Gen1}\t{r.Gen2}\t{r.Note}"));
        }

        File.WriteAllText(Path.Combine(output, "bindings-" + label + ".tsv"), text.ToString());
        return 0;
    }

    private static string Format(Row r) => FormattableString.Invariant(
        $"{r.Name,-34} {r.Count,7} {r.Milliseconds,10:F2} ms  {r.Milliseconds * 1000 / r.Count,8:F2} us/op  cpu {r.CpuMilliseconds,8:F1}  {r.AllocatedBytesPerOperation,7:F0} B/op  kept {r.RetainedBytesPerOperation,6:F0}  gc {r.Gen0}/{r.Gen1}/{r.Gen2}  {r.Note}");

    private static string? Option(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private static Row Measure(Scenario scenario, int count)
    {
        Run run = scenario.Create(count);
        Drain();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        long before = run.Retained ? GC.GetTotalMemory(true) : 0;
        int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2);
        using Process process = Process.GetCurrentProcess();
        TimeSpan cpu = process.TotalProcessorTime;
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        run.Body();
        double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        process.Refresh();
        double cpuMs = (process.TotalProcessorTime - cpu).TotalMilliseconds;
        gen0 = GC.CollectionCount(0) - gen0;
        gen1 = GC.CollectionCount(1) - gen1;
        gen2 = GC.CollectionCount(2) - gen2;
        string note = run.Note?.Invoke() ?? "";
        long retained = 0;
        if (run.Retained)
        {
            Drain();
            retained = GC.GetTotalMemory(true) - before;
        }

        GC.KeepAlive(run.Keep);
        run.Cleanup?.Invoke();
        Drain();
        return new Row(scenario.Name, count, ms, cpuMs, (double)allocated / count, (double)retained / count, gen0, gen1, gen2, note);
    }

    /// <summary>Runs everything the dispatcher has queued, down to the idle clean-up passes.</summary>
    private static void Drain() => Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.SystemIdle);

    private static Probe[] Probes(int count)
    {
        var probes = new Probe[count];
        for (int i = 0; i < count; i++)
        {
            probes[i] = new Probe();
        }

        return probes;
    }

    private static Person[] People(int count)
    {
        var people = new Person[count];
        for (int i = 0; i < count; i++)
        {
            people[i] = new Person { Name = "a" + i, Age = i, Weight = i, Address = new Address { City = new City { Name = "c" + i } } };
        }

        return people;
    }

    private static void Expect(bool condition, string what)
    {
        if (!condition)
        {
            throw new InvalidOperationException("The bindings did not do their work: " + what);
        }
    }

    private static Run Bind(int count, string path, DependencyProperty property, Func<int, object> source, Action? check = null)
    {
        Probe[] probes = Probes(count);
        object[] sources = Enumerable.Range(0, count).Select(source).ToArray();
        return new Run
        {
            Retained = true,
            Keep = (probes, sources),
            Body = () =>
            {
                for (int i = 0; i < probes.Length; i++)
                {
                    probes[i].SetBinding(property, new Binding(path) { Source = sources[i] });
                }

                Expect(probes[^1].GetValue(property) is not (null or 0.0 or ""), path);
            },
        };
    }

    private static (Probe[] Probes, Person[] People) Bound(int count, string path, DependencyProperty property, BindingMode mode = BindingMode.Default, IValueConverter? converter = null)
    {
        Probe[] probes = Probes(count);
        Person[] people = People(count);
        for (int i = 0; i < count; i++)
        {
            probes[i].SetBinding(property, new Binding(path) { Source = people[i], Mode = mode, Converter = converter });
        }

        return (probes, people);
    }

    private static IEnumerable<Scenario> Scenarios()
    {
        const int All = 100000;

        // ---- Creating bindings ----
        // Microsoft's article: 1000 TextBlocks bound to 1000 CLR objects of one property, and to one CLR object of 1000.
        yield return new("create-textblock-objects", All, count =>
        {
            Person[] people = People(count);
            TextBlock[] blocks = Enumerable.Range(0, count).Select(_ => new TextBlock()).ToArray();
            return new Run
            {
                Retained = true,
                Keep = (people, blocks),
                Body = () =>
                {
                    for (int i = 0; i < blocks.Length; i++)
                    {
                        blocks[i].SetBinding(TextBlock.TextProperty, new Binding("Name") { Source = people[i] });
                    }
                },
            };
        });
        yield return new("create-textblock-wide-object", All, count =>
        {
            WideObject wide = Wide.Create();
            TextBlock[] blocks = Enumerable.Range(0, count).Select(_ => new TextBlock()).ToArray();
            return new Run
            {
                Retained = true,
                Keep = (wide, blocks),
                Body = () =>
                {
                    for (int i = 0; i < blocks.Length; i++)
                    {
                        blocks[i].SetBinding(TextBlock.TextProperty, new Binding(Wide.Names[i % Wide.Count]) { Source = wide });
                    }
                },
            };
        });
        yield return new("create-notifying", All, count => Bind(count, "Name", Probe.TextProperty, i => new Person { Name = "a" }));
        yield return new("create-plain-clr", All, count => Bind(count, "Name", Probe.TextProperty, i => new PlainPerson { Name = "a" }));
        yield return new("create-nested", All, count => Bind(count, "Address.City.Name", Probe.TextProperty, i => new Person { Address = new Address { City = new City { Name = "x" } } }));
        yield return new("create-converted", All, count => Bind(count, "Age", Probe.TextProperty, i => new Person { Age = 5 }));
        yield return new("create-dependency-property", All, count => Bind(count, "Text", Probe.TextProperty, i => new Probe { Text = "x" }));
        yield return new("create-indexer", All, count => Bind(count, "[3]", Probe.TextProperty, i => new List<string> { "a", "b", "c", "d" }));
        yield return new("create-shared-binding", All, count =>
        {
            // What a data template does: one Binding, many targets, the data context inherited or local.
            Probe[] probes = Probes(count);
            Person[] people = People(count);
            for (int i = 0; i < count; i++)
            {
                probes[i].DataContext = people[i];
            }

            var binding = new Binding("Name");
            return new Run
            {
                Retained = true,
                Keep = (probes, people),
                Body = () =>
                {
                    foreach (Probe probe in probes)
                    {
                        probe.SetBinding(Probe.TextProperty, binding);
                    }
                },
            };
        });
        yield return new("detach", All, count =>
        {
            (Probe[] probes, Person[] people) = Bound(count, "Name", Probe.TextProperty);
            return new Run
            {
                Keep = (probes, people),
                Body = () =>
                {
                    foreach (Probe probe in probes)
                    {
                        BindingOperations.ClearBinding(probe, Probe.TextProperty);
                    }
                },
            };
        });

        // ---- Updates: source to target ----
        yield return new("update-notifying", All, count =>
        {
            (Probe[] probes, Person[] people) = Bound(count, "Name", Probe.TextProperty);
            return new Run
            {
                Keep = probes,
                Body = () =>
                {
                    for (int i = 0; i < people.Length; i++)
                    {
                        people[i].Name = "b";
                    }

                    Expect(probes[^1].Text == "b", "update");
                },
            };
        });
        yield return new("update-double", All, count =>
        {
            (Probe[] probes, Person[] people) = Bound(count, "Weight", Probe.NumberProperty);
            return new Run
            {
                Keep = probes,
                Body = () =>
                {
                    for (int i = 0; i < people.Length; i++)
                    {
                        people[i].Weight = i + 0.5;
                    }

                    Expect(probes[^1].Number == people.Length - 0.5, "update");
                },
            };
        });
        yield return new("update-converted", All, count =>
        {
            (Probe[] probes, Person[] people) = Bound(count, "Age", Probe.TextProperty);
            return new Run
            {
                Keep = probes,
                Body = () =>
                {
                    for (int i = 0; i < people.Length; i++)
                    {
                        people[i].Age = i + 1;
                    }

                    Expect(probes[^1].Text == people.Length.ToString(CultureInfo.InvariantCulture), "update");
                },
            };
        });
        yield return new("update-user-converter", All, count =>
        {
            (Probe[] probes, Person[] people) = Bound(count, "Weight", Probe.NumberProperty, converter: new Doubler());
            return new Run
            {
                Keep = probes,
                Body = () =>
                {
                    for (int i = 0; i < people.Length; i++)
                    {
                        people[i].Weight = i + 0.5;
                    }

                    Expect(probes[^1].Number == people.Length * 2 - 1, "update");
                },
            };
        });
        yield return new("update-nested-leaf", All, count =>
        {
            (Probe[] probes, Person[] people) = Bound(count, "Address.City.Name", Probe.TextProperty);
            return new Run
            {
                Keep = probes,
                Body = () =>
                {
                    for (int i = 0; i < people.Length; i++)
                    {
                        people[i].Address!.City!.Name = "b";
                    }

                    Expect(probes[^1].Text == "b", "update");
                },
            };
        });
        yield return new("update-nested-root", All, count =>
        {
            (Probe[] probes, Person[] people) = Bound(count, "Address.City.Name", Probe.TextProperty);
            Address[] addresses = people.Select(_ => new Address { City = new City { Name = "b" } }).ToArray();
            return new Run
            {
                Keep = probes,
                Body = () =>
                {
                    for (int i = 0; i < people.Length; i++)
                    {
                        people[i].Address = addresses[i];
                    }

                    Expect(probes[^1].Text == "b", "update");
                },
            };
        });
        yield return new("update-wide-object", All, count =>
        {
            WideObject wide = Wide.Create();
            Probe[] probes = Probes(count);
            for (int i = 0; i < count; i++)
            {
                probes[i].SetBinding(Probe.TextProperty, new Binding(Wide.Names[i % Wide.Count]) { Source = wide });
            }

            // One notification per property: each reaches count / 1000 bindings.
            return new Run
            {
                Keep = probes,
                Body = () =>
                {
                    for (int i = 0; i < Math.Min(Wide.Count, probes.Length); i++)
                    {
                        wide.Set(i, "b");
                    }

                    Expect(probes[^1].Text == "b", "update");
                },
            };
        });
        yield return new("update-all-properties", All, count =>
        {
            WideObject wide = Wide.Create();
            Probe[] probes = Probes(count);
            for (int i = 0; i < count; i++)
            {
                probes[i].SetBinding(Probe.TextProperty, new Binding(Wide.Names[i % Wide.Count]) { Source = wide });
            }

            return new Run
            {
                Keep = probes,
                Body = () =>
                {
                    wide.SetAll("b");
                    Expect(probes[^1].Text == "b", "update");
                },
            };
        });
        yield return new("update-fan-out", All, count =>
        {
            var person = new Person { Name = "a" };
            Probe[] probes = Probes(count);
            foreach (Probe probe in probes)
            {
                probe.SetBinding(Probe.TextProperty, new Binding("Name") { Source = person });
            }

            return new Run
            {
                Keep = probes,
                Body = () =>
                {
                    person.Name = "b";
                    Expect(probes[^1].Text == "b", "update");
                },
            };
        });
        yield return new("update-same-value", All, count =>
        {
            (Probe[] probes, Person[] people) = Bound(count, "Name", Probe.TextProperty);
            return new Run
            {
                Keep = probes,
                Body = () =>
                {
                    for (int i = 0; i < people.Length; i++)
                    {
                        people[i].Raise("Name");
                    }
                },
            };
        });
        yield return new("update-dependency-property", All, count =>
        {
            Probe[] sources = Probes(count), probes = Probes(count);
            for (int i = 0; i < count; i++)
            {
                probes[i].SetBinding(Probe.TextProperty, new Binding("Text") { Source = sources[i] });
            }

            return new Run
            {
                Keep = probes,
                Body = () =>
                {
                    for (int i = 0; i < sources.Length; i++)
                    {
                        sources[i].Text = "b";
                    }

                    Expect(probes[^1].Text == "b", "update");
                },
            };
        });
        yield return new("update-multibinding", All, count =>
        {
            Probe[] probes = Probes(count);
            Person[] people = People(count);
            for (int i = 0; i < count; i++)
            {
                var binding = new MultiBinding { StringFormat = "{0} {1}" };
                binding.Bindings.Add(new Binding("Name") { Source = people[i] });
                binding.Bindings.Add(new Binding("Age") { Source = people[i] });
                probes[i].SetBinding(Probe.TextProperty, binding);
            }

            return new Run
            {
                Keep = probes,
                Body = () =>
                {
                    for (int i = 0; i < people.Length; i++)
                    {
                        people[i].Name = "b";
                    }

                    Drain();
                    Expect(probes[^1].Text.StartsWith("b ", StringComparison.Ordinal), "update");
                },
            };
        });

        // ---- Updates: target to source ----
        yield return new("write-back", All, count =>
        {
            (Probe[] probes, Person[] people) = Bound(count, "Name", Probe.TextProperty, BindingMode.TwoWay);
            return new Run
            {
                Keep = people,
                Body = () =>
                {
                    for (int i = 0; i < probes.Length; i++)
                    {
                        probes[i].Text = "b";
                    }

                    Expect(people[^1].Name == "b", "write back");
                },
            };
        });

        // ---- The data context ----
        yield return new("datacontext-swap", All, count => DataContextSwap(count, new Person { Name = "a" }, new Person { Name = "b" }));
        yield return new("datacontext-swap-type", All, count => DataContextSwap(count, new Person { Name = "a" }, new Employee { Name = "b" }));

        // ---- Collections ----
        yield return new("view-sort", All, count =>
        {
            var view = new ListCollectionView(People(count));
            return new Run { Keep = view, Body = () => view.SortDescriptions.Add(new SortDescription("Name", ListSortDirection.Descending)) };
        });
        yield return new("view-filter", All, count =>
        {
            var view = new ListCollectionView(People(count));
            return new Run { Keep = view, Body = () => view.Filter = o => ((Person)o).Age % 2 == 0 };
        });
        yield return new("view-group", All, count =>
        {
            Person[] people = People(count);
            foreach (Person p in people)
            {
                p.Name = "g" + p.Age % 20;
            }

            var view = new ListCollectionView(people);
            return new Run { Keep = view, Body = () => view.GroupDescriptions.Add(new PropertyGroupDescription("Name")) };
        });
        yield return new("view-sorted-insert", 10000, count =>
        {
            var list = new ObservableCollection<Person>();
            var view = new ListCollectionView(list);
            view.SortDescriptions.Add(new SortDescription("Name", ListSortDirection.Ascending));
            Person[] people = People(count);
            return new Run
            {
                Keep = view,
                Body = () =>
                {
                    foreach (Person p in people)
                    {
                        list.Add(p);
                    }
                },
            };
        });
        yield return new("view-live-sort", 10000, count =>
        {
            Person[] people = People(count);
            var view = new ListCollectionView(new ObservableCollection<Person>(people)) { IsLiveSorting = true };
            view.SortDescriptions.Add(new SortDescription("Weight", ListSortDirection.Ascending));
            return new Run
            {
                Keep = view,
                Body = () =>
                {
                    for (int i = 0; i < people.Length; i++)
                    {
                        people[i].Weight = people.Length - i;
                    }

                    Drain();
                },
            };
        });

        // ---- With layout: TextBlocks in a shown window, the update and the layout it causes apart ----
        yield return new("window-update", 10000, count => WindowUpdate(count, notifications: 1));
        yield return new("window-update-5-times", 10000, count => WindowUpdate(count, notifications: 5));
    }

    private static Run DataContextSwap(int count, object first, object second)
    {
        // Panels of 100 elements: a tree, not one list of children.
        var root = new StackPanel { DataContext = first };
        Probe? last = null;
        StackPanel? group = null;
        for (int i = 0; i < count; i++)
        {
            if (i % 100 == 0)
            {
                root.Children.Add(group = new StackPanel());
            }

            last = new Probe();
            group!.Children.Add(last);
            last.SetBinding(Probe.TextProperty, new Binding("Name"));
        }

        return new Run
        {
            Keep = root,
            Body = () =>
            {
                root.DataContext = second;
                Expect(last!.Text == "b", "data context");
            },
        };
    }

    private static Run WindowUpdate(int count, int notifications)
    {
        Person[] people = People(count);
        var panel = new CountingPanel();
        foreach (Person person in people)
        {
            var block = new TextBlock { Width = 60, Height = 16 };
            block.SetBinding(TextBlock.TextProperty, new Binding("Name") { Source = person });
            panel.Children.Add(block);
        }

        var window = new Window { Width = 900, Height = 700, Content = new ScrollViewer { Content = panel }, ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        Drain();
        double update = 0, layout = 0;
        panel.Measures = panel.Arranges = 0;
        int layouts = 0;
        window.LayoutUpdated += (_, _) => layouts++;
        return new Run
        {
            Keep = window,
            Body = () =>
            {
                long start = Stopwatch.GetTimestamp();
                for (int n = 0; n < notifications; n++)
                {
                    foreach (Person person in people)
                    {
                        person.Name = n.ToString(CultureInfo.InvariantCulture);
                    }
                }

                update = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                start = Stopwatch.GetTimestamp();
                window.UpdateLayout();
                layout = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            },
            Note = () => FormattableString.Invariant($"update {update:F2} ms, layout {layout:F2} ms, {layouts} layout passes, {panel.Measures} panel measures"),
            Cleanup = window.Close,
        };
    }

    private sealed class CountingPanel : WrapPanel
    {
        public int Measures, Arranges;

        protected override Size MeasureOverride(Size constraint)
        {
            Measures++;
            return base.MeasureOverride(constraint);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            Arranges++;
            return base.ArrangeOverride(finalSize);
        }
    }

    private sealed class Doubler : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => (double)value * 2;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => (double)value / 2;
    }
}

/// <summary>A binding target whose properties invalidate neither layout nor rendering.</summary>
public sealed class Probe : FrameworkElement
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(Probe), new PropertyMetadata(""));
    public static readonly DependencyProperty NumberProperty = DependencyProperty.Register(nameof(Number), typeof(double), typeof(Probe), new PropertyMetadata(0.0));

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }

    public double Number { get => (double)GetValue(NumberProperty); set => SetValue(NumberProperty, value); }
}

public abstract class Notifying : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public class Person : Notifying
{
    private string _name = "";
    private int _age;
    private double _weight;
    private Address? _address;

    public string Name { get => _name; set { _name = value; Raise(nameof(Name)); } }

    public int Age { get => _age; set { _age = value; Raise(nameof(Age)); } }

    public double Weight { get => _weight; set { _weight = value; Raise(nameof(Weight)); } }

    public Address? Address { get => _address; set { _address = value; Raise(nameof(Address)); } }
}

public sealed class Employee : Person
{
}

public sealed class Address : Notifying
{
    private City? _city;

    public City? City { get => _city; set { _city = value; Raise(nameof(City)); } }
}

public sealed class City : Notifying
{
    private string _name = "";

    public string Name { get => _name; set { _name = value; Raise(nameof(Name)); } }
}

public sealed class PlainPerson
{
    public string Name { get; set; } = "";
}

/// <summary>The base of the object of 1000 properties, P0 to P999.</summary>
public abstract class WideObject : Notifying
{
    private readonly string[] _values = Enumerable.Range(0, Wide.Count).Select(i => "a" + i).ToArray();

    public string Get(int index) => _values[index];

    public void Set(int index, string value)
    {
        _values[index] = value;
        Raise(Wide.Names[index]);
    }

    public void SetAll(string value)
    {
        Array.Fill(_values, value);
        Raise("");
    }
}

public static class Wide
{
    public const int Count = 1000;

    public static readonly string[] Names = Enumerable.Range(0, Count).Select(i => "P" + i).ToArray();

    private static readonly Type s_type = Build();

    public static WideObject Create() => (WideObject)Activator.CreateInstance(s_type)!;

    private static Type Build()
    {
        ModuleBuilder module = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("Wide"), AssemblyBuilderAccess.Run).DefineDynamicModule("Wide");
        TypeBuilder type = module.DefineType("WideObject1000", TypeAttributes.Public | TypeAttributes.Class, typeof(WideObject));
        for (int i = 0; i < Count; i++)
        {
            PropertyBuilder property = type.DefineProperty(Names[i], PropertyAttributes.None, typeof(string), null);
            MethodBuilder get = type.DefineMethod("get_" + Names[i], MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.HideBySig, typeof(string), Type.EmptyTypes);
            ILGenerator il = get.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldc_I4, i);
            il.Emit(OpCodes.Call, typeof(WideObject).GetMethod(nameof(WideObject.Get))!);
            il.Emit(OpCodes.Ret);
            property.SetGetMethod(get);
        }

        return type.CreateType();
    }
}
