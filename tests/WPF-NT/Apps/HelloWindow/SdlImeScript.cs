// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace WpfNt.Apps.HelloWindow;

/// <summary>
/// A scripted input method session on SDL (<c>HELLO_IME=1</c>): pushes SDL_EVENT_TEXT_EDITING events (a composition
/// with a selected clause, then an update) and the result (an empty edit and SDL_EVENT_TEXT_INPUT) into SDL's queue, as
/// an input method does through SDL, and prints the text box's text and WPF's composition events at each step.
/// </summary>
internal static unsafe partial class SdlImeScript
{
    private const uint EventTextEditing = 0x302;
    private const uint EventTextInput = 0x303;

    internal static void Run(Window window, TextBox input)
    {
        TextCompositionManager.AddTextInputStartHandler(input, (_, e) => Console.WriteLine($"IME TextInputStart '{e.TextComposition.CompositionText}'"));
        TextCompositionManager.AddTextInputUpdateHandler(input, (_, e) => Console.WriteLine($"IME TextInputUpdate '{e.TextComposition.CompositionText}'"));
        input.AddHandler(UIElement.TextInputEvent, new TextCompositionEventHandler((_, e) => Console.WriteLine($"IME TextInput '{e.Text}'")), true);
        var steps = new Action[]
        {
            () =>
            {
                input.Focus();
                input.CaretIndex = input.Text.Length;
            },
            () => Push(EventTextEditing, " kana", 1, 4),
            () => Push(EventTextEditing, " かな", 1, 2),
            () => Push(EventTextEditing, " 仮名", 1, 2),
            () =>
            {
                Push(EventTextEditing, string.Empty, -1, -1);
                Push(EventTextInput, " 仮名", 0, 0);
            },
        };
        int step = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
        timer.Tick += (_, _) =>
        {
            Console.WriteLine($"IME text '{input.Text}' caret {input.CaretIndex}");
            if (step < steps.Length)
            {
                steps[step++]();
            }
            else
            {
                timer.Stop();
            }
        };
        timer.Start();
    }

    private static void Push(uint type, string text, int start, int length)
    {
        var e = new byte[128];
        fixed (byte* p = e)
        {
            *(uint*)p = type;
            *(uint*)(p + 16) = GetWindowID(GetKeyboardFocus());
            *(IntPtr*)(p + 24) = Marshal.StringToCoTaskMemUTF8(text);
            *(int*)(p + 32) = start;
            *(int*)(p + 36) = length;
            PushEvent(p);
        }
    }

    [LibraryImport("libSDL3.so.0", EntryPoint = "SDL_PushEvent")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static partial bool PushEvent(byte* e);

    [LibraryImport("libSDL3.so.0", EntryPoint = "SDL_GetKeyboardFocus")]
    private static partial IntPtr GetKeyboardFocus();

    [LibraryImport("libSDL3.so.0", EntryPoint = "SDL_GetWindowID")]
    private static partial uint GetWindowID(IntPtr window);
}
