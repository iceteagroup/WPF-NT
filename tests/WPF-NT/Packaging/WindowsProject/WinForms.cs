// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#if TEST_WINFORMS
using System;
using System.Drawing;

namespace WindowsProject;

/// <summary>Windows Forms (UseWindowsForms) from the package's winforms-nt: the types and System.Drawing on SDM.</summary>
internal static class WinForms
{
    public static void Check(Action<string, bool, string?> check, bool windows)
    {
        Type form = typeof(System.Windows.Forms.Form);
        // The package's own identity: version 1.0.0.0 (signed with Microsoft's Windows Forms key since WinForms-NT
        // 1.0.0-preview.8, so the token does not tell them apart); Microsoft's System.Windows.Forms is 4.0-10.0, and references
        // to those are bound to it by the Win32Compat startup hook (docs/COMPATIBILITY.md).
        System.Reflection.AssemblyName name = form.Assembly.GetName();
        check("Windows Forms is winforms-nt", name.Name == "System.Windows.Forms" && name.Version == new Version(1, 0, 0, 0), form.Assembly.FullName);
        check("WindowsFormsIntegration", typeof(System.Windows.Forms.Integration.WindowsFormsHost).Assembly.GetName().Name == "WindowsFormsIntegration", null);
        using var bitmap = new Bitmap(4, 4);
        bitmap.SetPixel(1, 2, Color.FromArgb(255, 10, 20, 30));
        check("System.Drawing draws (System.Drawing.Managed)", bitmap.GetPixel(1, 2).G == 20, typeof(Bitmap).Assembly.GetName().Name);
    }
}
#endif
