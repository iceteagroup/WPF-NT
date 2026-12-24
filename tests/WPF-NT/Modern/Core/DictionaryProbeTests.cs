using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace WpfNt.Modern.Tests;

[OnlyOn("Windows")]
public sealed class DictionaryProbeTests : ModernTest
{
    private static readonly string Word = "wq" + Guid.NewGuid().ToString("N")[..9].Replace('0','a').Replace('1','b').Replace('2','c').Replace('3','d').Replace('4','e').Replace('5','f').Replace('6','g').Replace('7','h').Replace('8','i').Replace('9','j');

    [Test] public void F_Shutdown() { Show("#LID 1033\r\n" + Word + "\r\n"); System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown(); State("after the shutdown"); }
    [Test] public void G_ExitCode() { Show(Word + "\r\n"); Environment.Exit(0); }
    [Test] public void H_State() => State("in the next process");
    [Test] public void I_ReturnFromMain() => Show(Word + "\r\n");
    [Test] public void J_State() => State("in the next process");

    [Test]
    public void K_RawWithoutHeader() => Raw("", "en-US");
    [Test]
    public void L_RawWithHeader() => Raw("#LID 1033\r\n", "en-US");
    [Test]
    public void M_RawWithHeaderForAll() => Raw("#LID 1033\r\n", "");

    private void Raw(string header, string tag)
    {
        string file = Path.Combine(Path.GetTempPath(), "raw-" + Word + ".dic");
        File.WriteAllText(file, header + Word + "\r\n", System.Text.Encoding.Unicode);
        var factory = typeof(TextBox).Assembly.GetType("System.Windows.Documents.MsSpellCheckLib.SpellCheckerFactory");
        const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        void Call(string name) { foreach (var m in factory.GetMethods(any)) if (m.Name == name) { var p = m.GetParameters(); m.Invoke(null, p.Length == 2 ? [file, tag] : [file, tag, false]); return; } }
        Call("RegisterUserDictionary");
        var box = new TextBox { Text = Word + " wpfntqzy ", Language = XmlLanguage.GetLanguage("en-US") };
        SpellCheck.SetIsEnabled(box, true);
        Host(box, 300, 100);
        DoEvents(4000);
        Console.WriteLine($"  RAW header '{header.Trim()}' tag '{tag}': word {(box.GetSpellingError(0) is null ? "ok" : "ERROR")}, other {(box.GetSpellingError(Word.Length + 1) is null ? "ok" : "ERROR")}");
        Call("UnregisterUserDictionary");
    }

    private void Show(string content)
    {
        string file = Path.Combine(Path.GetTempPath(), "probe-" + Word + ".lex");
        File.WriteAllText(file, content);
        var box = new TextBox { Text = Word + " wpfntqzy ", Language = XmlLanguage.GetLanguage("en-US") };
        SpellCheck.SetIsEnabled(box, true);
        SpellCheck.GetCustomDictionaries(box).Add(new Uri(file));
        Host(box, 300, 100);
        DoEvents(1000);
        State("while running");
    }

    private static void State(string when)
    {
        string folder = Path.Combine(Path.GetTempPath(), "WPF");
        Console.WriteLine($"  STATE {when}: {(Directory.Exists(folder) ? Directory.GetFiles(folder, "*.dic").Length : 0)} files");
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Spelling\Dictionaries");
        if (key is null) { return; }
        foreach (string n in key.GetValueNames()) { Console.WriteLine($"  STATE   {n} = {(key.GetValue(n) is string[] a ? string.Join(" | ", a) : key.GetValue(n))}"); }
    }
}
