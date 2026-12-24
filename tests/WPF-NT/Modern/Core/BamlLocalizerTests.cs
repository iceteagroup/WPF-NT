// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup.Localizer;

[assembly: System.Windows.Markup.XmlnsDefinition("http://wpfnt.example/localization", "WpfNt.Modern.Tests.Localization")]

namespace WpfNt.Modern.Tests
{
    /// <summary>Translating a compiled page with <see cref="BamlLocalizer"/>.</summary>
    public sealed class BamlLocalizerTests : ModernTest
    {
        // The page below, compiled with xmlns:t="http://wpfnt.example/localization":
        //
        //   <StackPanel x:Uid="p">
        //     <StackPanel.Resources>
        //       <Style x:Uid="s" TargetType="{x:Type t:Spinner}"><Setter x:Uid="t" Property="Step" Value="True"/></Style>
        //     </StackPanel.Resources>
        //     <Button x:Uid="b" Content="Hello"/>
        //   </StackPanel>
        private const string Page = """
        DAAAAE0AUwBCAEEATQBMAAAAYAAAAGAAAABgAAEA/////wEDp/0ANQEAAAANAAAAHFgAAFRQcmVzZW50YXRpb25Db3JlLCBWZXJzaW9uPTEwLjAuMC4wLCBDdWx0dXJlPW5ldXRyYWws
        IFB1YmxpY0tleVRva2VuPTMxYmYzODU2YWQzNjRlMzUcXQEAWVByZXNlbnRhdGlvbkZyYW1ld29yaywgVmVyc2lvbj0xMC4wLjAuMCwgQ3VsdHVyZT1uZXV0cmFsLCBQdWJsaWNLZXlU
        b2tlbj0zMWJmMzg1NmFkMzY0ZTM1HGYCAGJTeXN0ZW0uV2luZG93cy5Db250cm9scy5SaWJib24sIFZlcnNpb249MTAuMC4wLjAsIEN1bHR1cmU9bmV1dHJhbCwgUHVibGljS2V5VG9r
        ZW49Yjc3YTVjNTYxOTM0ZTA4ORxTAwBPV2luZG93c0Jhc2UsIFZlcnNpb249MTAuMC4wLjAsIEN1bHR1cmU9bmV1dHJhbCwgUHVibGljS2V5VG9rZW49MzFiZjM4NTZhZDM2NGUzNRRG
        ADlodHRwOi8vc2NoZW1hcy5taWNyb3NvZnQuY29tL3dpbmZ4LzIwMDYveGFtbC9wcmVzZW50YXRpb24EAAAAAQACAAMANhcAAAAcUwQAT1N5c3RlbS5YYW1sLCBWZXJzaW9uPTEwLjAu
        MC4wLCBDdWx0dXJlPW5ldXRyYWwsIFB1YmxpY0tleVRva2VuPWI3N2E1YzU2MTkzNGUwODkUOgF4LGh0dHA6Ly9zY2hlbWFzLm1pY3Jvc29mdC5jb20vd2luZngvMjAwNi94YW1sBAAA
        AAEABAADADZZAAAAHFkFAFVXcGZOdC5Nb2Rlcm4uVGVzdHMsIFZlcnNpb249MS4wLjAuMCwgQ3VsdHVyZT1uZXV0cmFsLCBQdWJsaWNLZXlUb2tlbj0zMWJmMzg1NmFkMzY0ZTM1FCkB
        dCFodHRwOi8vd3BmbnQuZXhhbXBsZS9sb2NhbGl6YXRpb24BAAUANpAAAAAZBQFw/v8fEAAAHv8ACVJlc291cmNlcw0AADa9AAAAHS0AAAUAJ1dwZk50Lk1vZGVybi5UZXN0cy5Mb2Nh
        bGl6YXRpb24uU3Bpbm5lch8RAQCU/QAKVGFyZ2V0VHlwZR8PAgDU/QAIUHJvcGVydHkfDAMA1P0ABVZhbHVlA/T9AiVZAAAAJwAAAAAAAAAAAAOU/QA20wAAABkFAXP+/yIBAAAANuMA
        AAAuEv82BAEAAAPU/QAZBQF0/v8GDAIAiUAAAARTdGVwJAoDAARUcnVl0v82JQEAAAQENjUBAAAENj0BAAAOLiv/NlMBAAADyf8AGQUBYv7/JAvy/wVIZWxsb5n9NmQBAAAEBDZ3AQAA
        Ag==
        """;

        [Test]
        public void UpdateBaml_StyleForATypeWithAnXmlnsDefinition()
        {
            var localizer = new BamlLocalizer(new MemoryStream(Convert.FromBase64String(Page)));
            var updates = new BamlLocalizationDictionary();
            foreach (DictionaryEntry entry in localizer.ExtractResources())
            {
                var key = (BamlLocalizableResourceKey)entry.Key;
                var resource = (BamlLocalizableResource)entry.Value;
                if (resource.Content == "Hello")
                {
                    resource.Content = "Hallo";
                    updates.Add(key, resource);
                }
            }

            Equal(1, updates.Count);
            using var target = new MemoryStream();
            localizer.UpdateBaml(target, updates);

            var translated = new BamlLocalizer(new MemoryStream(target.ToArray())).ExtractResources();
            var contents = translated.Cast<DictionaryEntry>().Select(e => ((BamlLocalizableResource)e.Value).Content).ToArray();
            True(contents.Contains("Hallo"));
            True(contents.Contains("t:Spinner.Step"));
        }
    }
}

namespace WpfNt.Modern.Tests.Localization
{
    /// <summary>A control that XAML finds by an XmlnsDefinition.</summary>
    public class Spinner : Control
    {
        public static readonly DependencyProperty StepProperty = DependencyProperty.Register(nameof(Step), typeof(bool), typeof(Spinner));

        public bool Step
        {
            get => (bool)GetValue(StepProperty);
            set => SetValue(StepProperty, value);
        }
    }
}
