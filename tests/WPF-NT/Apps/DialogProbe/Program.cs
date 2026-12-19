// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace DialogProbe;

/// <summary>
/// Shows a window, then one dialog owned by it, and prints the answer (RESULT=, FILES=, FILTER=), the platform
/// (PLATFORM=) and how often a timer ticked while the dialog was open (TICKS=): <c>messagebox</c> (Yes/No/Cancel),
/// <c>open [folder]</c> (several text files), <c>save [folder] [name]</c>, <c>folder [folder]</c>.
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        string mode = args.Length > 0 ? args[0] : "messagebox";
        string folder = args.Length > 1 ? args[1] : Environment.CurrentDirectory;
        string name = args.Length > 2 ? args[2] : "notes";
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        var counter = new TextBlock { FontSize = 28, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var window = new Window
        {
            Width = 560,
            Height = 360,
            Left = 40,
            Top = 40,
            Title = "DialogProbe " + mode,
            Background = new LinearGradientBrush(Color.FromRgb(0xE8, 0xF0, 0xFB), Color.FromRgb(0xC5, 0xD6, 0xEE), 90),
            Content = counter,
        };

        int ticks = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) => counter.Text = "Ticks: " + (++ticks).ToString(CultureInfo.InvariantCulture);
        window.Loaded += (s, e) => window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            Console.WriteLine("PLATFORM=" + WpfNt.Platform.PlatformServices.Current.Name);
            Console.WriteLine("SHOWING " + mode);
            timer.Start();
            int before = ticks;
            try
            {
                Show(window, mode, folder, name);
            }
            catch (Exception error)
            {
                Console.WriteLine("ERROR=" + error);
            }

            Console.WriteLine("TICKS=" + (ticks - before).ToString(CultureInfo.InvariantCulture));
            Console.Out.Flush();
            window.Close();
        });
        app.Run(window);
        return 0;
    }

    private static void Show(Window owner, string mode, string folder, string name)
    {
        switch (mode)
        {
            case "messagebox":
                Console.WriteLine("RESULT=" + MessageBox.Show(owner, "Save the changes to 'notes.txt' before closing?", "DialogProbe", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Yes));
                break;
            case "open":
            {
                var dialog = new OpenFileDialog
                {
                    Title = "Open notes",
                    Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*",
                    Multiselect = true,
                    InitialDirectory = folder,
                };
                Console.WriteLine("RESULT=" + dialog.ShowDialog(owner));
                Console.WriteLine("FILES=" + string.Join("|", dialog.FileNames));
                Console.WriteLine("FILTER=" + dialog.FilterIndex.ToString(CultureInfo.InvariantCulture));
                break;
            }

            case "save":
            {
                var dialog = new SaveFileDialog
                {
                    Title = "Save notes",
                    Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*",
                    DefaultExt = ".txt",
                    InitialDirectory = folder,
                    FileName = name,
                };
                bool? result = dialog.ShowDialog(owner);
                Console.WriteLine("RESULT=" + result);
                Console.WriteLine("FILES=" + dialog.FileName);
                if (result == true)
                {
                    using var writer = new StreamWriter(dialog.OpenFile());
                    writer.Write("saved by DialogProbe");
                }

                break;
            }

            case "folder":
            {
                var dialog = new OpenFolderDialog { Title = "Pick a folder", InitialDirectory = folder };
                Console.WriteLine("RESULT=" + dialog.ShowDialog(owner));
                Console.WriteLine("FILES=" + dialog.FolderName);
                break;
            }

            default:
                Console.WriteLine("ERROR=unknown mode " + mode);
                break;
        }
    }
}
