// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Navigation;

[assembly: System.Windows.Resources.AssemblyAssociatedContentFile("contentfilelocationtests.txt")]

namespace WpfNt.Modern.Tests;

/// <summary>Content files of an application whose assembly has no file, as in a single-file app.</summary>
public sealed class ContentFileLocationTests : ModernTest
{
    [Test]
    public void GetContentStream_FindsTheFileNextToTheApp()
    {
        Assembly assembly = Assembly.Load(File.ReadAllBytes(typeof(ContentFileLocationTests).Assembly.Location));
        Equal(string.Empty, assembly.Location);
        string file = Path.Combine(AppContext.BaseDirectory, "contentfilelocationtests.txt");
        FieldInfo[] fields = new[] { typeof(Application), typeof(BaseUriHelper) }.Select(t => t.GetField("_resourceAssembly", BindingFlags.Static | BindingFlags.NonPublic)).ToArray();
        object[] previous = fields.Select(f => f.GetValue(null)).ToArray();
        File.WriteAllText(file, "content");
        try
        {
            Array.ForEach(fields, f => f.SetValue(null, assembly));
            using var reader = new StreamReader(Application.GetContentStream(new Uri("contentfilelocationtests.txt", UriKind.Relative)).Stream);
            Equal("content", reader.ReadToEnd());
        }
        finally
        {
            for (int i = 0; i < fields.Length; i++)
            {
                fields[i].SetValue(null, previous[i]);
            }

            File.Delete(file);
        }
    }
}
