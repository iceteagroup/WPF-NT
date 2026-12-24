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
    [Test] public void A_Fresh() => Run(false, "#LID 1033\r\nwpfntqzx\r\n", false);
    [Test] public void B_AfterAnotherBox() => Run(true, "#LID 1033\r\nwpfntqzx\r\n", false);
    [Test] public void C_TextAgain() => Run(false, "#LID 1033\r\nwpfntqzx\r\n", true);
    [Test] public void D_NoLanguage() => Run(false, "wpfntqzx\r\n", true);
    [Test] public void E_AddedLater() => Run(true, "#LID 1033\r\nwpfntqzx\r\n", true, true);

    private void Run(bool probe, string content, bool again, bool late = false)
    {
        var lang = XmlLanguage.GetLanguage("en-US");
        if (probe)
        {
            var p = new TextBox { Text = "wpfntqzx ", Language = lang };
            SpellCheck.SetIsEnabled(p, true);
            Host(p, 200, 40);
            Report("probe box", p);
        }

        string file = Path.Combine(Path.GetTempPath(), "probe-" + Path.GetRandomFileName() + ".lex");
        File.WriteAllText(file, content);
        var box = new TextBox { Text = "wpfntqzx wpfntqzy ", Language = lang };
        SpellCheck.SetIsEnabled(box, true);
        if (!late) { SpellCheck.GetCustomDictionaries(box).Add(new Uri(file)); }
        Host(box, 300, 100);
        if (late) { Report("before adding", box); SpellCheck.GetCustomDictionaries(box).Add(new Uri(file)); }
        Report("dictionary box", box);
        using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Spelling\Dictionaries"))
        {
            if (key is null) { Console.WriteLine("  no registry key"); }
            else foreach (string n in key.GetValueNames())
            {
                Console.WriteLine($"  registry {n} = {(key.GetValue(n) is string[] a ? string.Join(" | ", a) : key.GetValue(n))}");
            }
        }

        foreach (string f in Directory.GetFiles(Path.Combine(Path.GetTempPath(), "WPF"), "*.dic"))
        {
            Console.WriteLine($"  file {f} {Convert.ToHexString(File.ReadAllBytes(f))}");
        }

        if (again)
        {
            box.Text = "";
            DoEvents(500);
            box.Text = "wpfntqzx wpfntqzy ";
            Report("text again", box);
            var second = new TextBox { Text = "wpfntqzx wpfntqzy ", Language = lang };
            SpellCheck.SetIsEnabled(second, true);
            Host(second, 300, 100);
            Report("second box", second);
        }
    }

    private static void Report(string what, TextBox box)
    {
        var time = Stopwatch.StartNew();
        string last = null;
        while (time.ElapsedMilliseconds < 12000)
        {
            string now = $"{(box.GetSpellingError(0) is null ? "ok" : "ERROR")} {(box.GetSpellingError(9) is null ? "ok" : "ERROR")}";
            if (now != last) { Console.WriteLine($"  {what} {time.ElapsedMilliseconds} ms: {now}"); last = now; }
            DoEvents(50);
        }
    }
}
