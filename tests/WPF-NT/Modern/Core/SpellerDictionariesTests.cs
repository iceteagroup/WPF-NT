// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Controls;
using System.Windows.Threading;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The custom dictionaries of <see cref="SpellCheck"/>: one registered copy for all text boxes, removed at the end. The
/// class behind it is tested without a spell checker.
/// </summary>
public sealed class SpellerDictionariesTests : ModernTest
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    private static readonly Type Speller = typeof(TextBox).Assembly.GetType("System.Windows.Documents.SpellerDictionaries", true);

    [Test]
    public void SameContent_IsRegisteredOnce_AndRemovedWithTheLastUser()
    {
        using var calls = new Calls();
        string file = Dictionary("one"), same = Dictionary("one"), other = Dictionary("two");
        object a = New(Dispatcher.CurrentDispatcher), b = New(Dispatcher.CurrentDispatcher);
        object first = Load(a, file);
        object second = Load(b, same);
        Equal(first, second);
        Equal(1, calls.Registered.Count);
        Load(a, other);
        Equal(2, calls.Registered.Count);

        Unload(a, first);
        Unload(a, first);
        Equal(0, calls.Unregistered.Count);
        True(File.Exists(calls.Registered[0]), "the other speller uses the copy");
        Unload(b, second);
        Equal(calls.Registered[0], calls.Unregistered.Single());
        True(!File.Exists(calls.Registered[0]), "the copy is deleted");

        Clear(a);
        Equal(2, calls.Unregistered.Count);
        True(!File.Exists(calls.Registered[1]), "the second copy is deleted");
    }

    [Test]
    public void ChangedFile_IsAnotherDictionary()
    {
        using var calls = new Calls();
        string file = Dictionary("one");
        object a = New(Dispatcher.CurrentDispatcher), b = New(Dispatcher.CurrentDispatcher);
        Load(a, file);
        File.WriteAllText(file, "changed");
        Load(b, file);
        Equal(2, calls.Registered.Count);
        Equal("changed", File.ReadAllText(calls.Registered[1]));
        Clear(a);
        Clear(b);
    }

    [Test]
    public void DispatcherThatShutsDown_RemovesItsCopies()
    {
        using var calls = new Calls();
        string file = Dictionary("one");
        object own = New(Dispatcher.CurrentDispatcher);
        Load(own, file);
        Load(own, Dictionary("own"));
        var thread = new Thread(() =>
        {
            object speller = New(Dispatcher.CurrentDispatcher);
            Load(speller, file);
            Load(speller, Dictionary("thread"));
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        });
        thread.Start();
        thread.Join();
        Equal(3, calls.Registered.Count);
        True(!File.Exists(calls.Registered[2]), "the copy of the thread is deleted");
        Equal(calls.Registered[2], calls.Unregistered.Single());
        Clear(own);
        Equal(3, calls.Unregistered.Count);
    }

    [Test]
    public void FailedRegistration_LeavesNothing()
    {
        using var calls = new Calls { Fail = true };
        object a = New(Dispatcher.CurrentDispatcher);
        string file = Dictionary("one");
        try
        {
            Load(a, file);
            True(false, "the exception is not swallowed");
        }
        catch (TargetInvocationException e) when (e.InnerException is ArgumentException)
        {
        }

        True(!File.Exists(calls.Registered.Single()), "the copy is deleted");
        calls.Fail = false;
        Load(a, file);
        Equal(2, calls.Registered.Count);
        Clear(a);
    }

    internal static string Dictionary(string content)
    {
        string path = Path.Combine(Path.GetTempPath(), "wpfnt-" + Path.GetRandomFileName() + ".lex");
        File.WriteAllText(path, content);
        return path;
    }

    private static object New(Dispatcher dispatcher) => Activator.CreateInstance(Speller, Any, null, [dispatcher], null);

    private static object Load(object speller, string path) => Speller.GetMethod("Load", Any).Invoke(speller,
        [path, "en-US", (Action<string, FileStream>)((source, target) => target.Write(File.ReadAllBytes(source)))]);

    private static void Unload(object speller, object copy) => Speller.GetMethod("Unload", Any).Invoke(speller, [copy]);

    private static void Clear(object speller) => Speller.GetMethod("Clear", Any).Invoke(speller, null);

    /// <summary>Stands in for the spell checker of Windows.</summary>
    private sealed class Calls : IDisposable
    {
        private readonly object _register = Field("s_register").GetValue(null);
        private readonly object _unregister = Field("s_unregister").GetValue(null);

        public Calls()
        {
            Field("s_register").SetValue(null, (Action<string, string>)((path, _) =>
            {
                Registered.Add(path);
                if (Fail)
                {
                    throw new ArgumentException("fail");
                }
            }));
            Field("s_unregister").SetValue(null, (Action<string, string>)((path, _) => Unregistered.Add(path)));
        }

        public List<string> Registered { get; } = [];

        public List<string> Unregistered { get; } = [];

        public bool Fail { get; set; }

        public void Dispose()
        {
            Field("s_register").SetValue(null, _register);
            Field("s_unregister").SetValue(null, _unregister);
        }

        private static FieldInfo Field(string name) => Speller.GetField(name, Any);
    }
}

/// <summary>Custom dictionaries of <see cref="SpellCheck"/> with the spell checker of Windows.</summary>
[OnlyOn("Windows")]
public sealed class WindowsCustomDictionaryTests : ModernTest
{
    private static string CopyFolder => Path.Combine(Path.GetTempPath(), "WPF");

    [Test]
    public void TextBoxesShareTheCopy_AndTheWordIsAccepted()
    {
        var probe = new TextBox { Text = "wpfntqzx " };
        SpellCheck.SetIsEnabled(probe, true);
        probe.Language = System.Windows.Markup.XmlLanguage.GetLanguage("en-US");
        Host(probe, 200, 40);
        if (!WaitFor(() => probe.GetSpellingError(0) is not null))
        {
            Console.WriteLine("  not tested: no spell checker for English");
            return;
        }

        string[] before = Copies();

        // For every language: Windows Server 2025 registers a dictionary that starts with "#LID 1033", but doesn't use it.
        string file = SpellerDictionariesTests.Dictionary("wpfntqzx\r\n");
        var boxes = Enumerable.Range(0, 5).Select(_ => new TextBox { Text = "wpfntqzx wpfntqzy ", Language = probe.Language }).ToArray();
        var panel = new StackPanel();
        foreach (TextBox box in boxes)
        {
            SpellCheck.SetIsEnabled(box, true);
            SpellCheck.GetCustomDictionaries(box).Add(new Uri(file));
            panel.Children.Add(box);
        }

        Host(panel, 300, 300);
        Equal(1, Copies().Except(before).Count());
        foreach (TextBox box in boxes)
        {
            True(WaitFor(() => box.GetSpellingError(9) is not null), "another unknown word is an error");
            True(WaitFor(() => box.GetSpellingError(0) is null), "the word of the dictionary is accepted");
        }

        foreach (TextBox box in boxes.Skip(1))
        {
            SpellCheck.GetCustomDictionaries(box).Clear();
        }

        Equal(1, Copies().Except(before).Count());
        SpellCheck.SetIsEnabled(boxes[0], false);
        Equal(0, Copies().Except(before).Count());
    }

    private static string[] Copies() => Directory.Exists(CopyFolder) ? Directory.GetFiles(CopyFolder, "*.dic") : [];

    private static bool WaitFor(Func<bool> condition)
    {
        for (int i = 0; i < 100 && !condition(); i++)
        {
            DoEvents(50);
        }

        return condition();
    }
}
