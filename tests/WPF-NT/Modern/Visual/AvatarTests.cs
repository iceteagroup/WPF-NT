// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace WpfNt.Modern.Tests;

public sealed class AvatarTests : VisualTest
{
    private static readonly (string Name, string Role, AvatarPresence Presence)[] s_crew =
    [
        ("Freya Lindqvist", "Shift lead", AvatarPresence.Online),
        ("Casimir Al-Rashid", "Production", AvatarPresence.Online),
        ("Teodor Costa", "Quality control", AvatarPresence.Busy),
        ("Amara Visser", "Engineering", AvatarPresence.Online),
        ("Jonas Berg", "Maintenance", AvatarPresence.Away),
        ("Mila Novak", "Logistics", AvatarPresence.Online),
    ];

    [Test]
    public void InitialsColorAndValidation()
    {
        Equal("SK", Avatar.GetInitials("Saoirse Kovač"));
        Equal("AN", Avatar.GetInitials("anna"));
        Equal("JD", Avatar.GetInitials(" John  Middle Doe "));
        Equal("•", Avatar.GetInitials("  "));
        int index = Avatar.GetColorIndex("Saoirse Kovač");
        True(index is >= 0 and <= 5);
        Equal(index, Avatar.GetColorIndex(" saoirse kovač "));

        var avatar = new Avatar();
        Equal(40, avatar.AvatarSize);
        Equal(AvatarShape.Circle, avatar.Shape);
        True(avatar.AutoColor);
        Throws<ArgumentException>(() => avatar.AvatarSize = 8);
        Throws<ArgumentException>(() => avatar.Presence = (AvatarPresence)9);
        avatar.Text = "Nadia Duarte";
        avatar.Presence = AvatarPresence.Busy;
        Equal("Nadia Duarte (busy)", AutomationProperties.GetName(avatar));
        avatar.BusyText = "occupée";
        Equal("Nadia Duarte (occupée)", AutomationProperties.GetName(avatar));
    }

    [Test]
    public void SizeAndClick()
    {
        var avatar = new Avatar { Text = "Nadia Duarte" };
        var labelled = new Avatar { Text = "Nadia Duarte", Label = "Nadia Duarte", SubLabel = "Finance", AvatarSize = 50 };
        var window = Host(new StackPanel { Children = { avatar, labelled } }, 300, 140);
        Equal(40.0, avatar.ActualWidth);
        Equal(40.0, avatar.ActualHeight);
        True(labelled.ActualWidth > 100, $"labelled width {labelled.ActualWidth}");
        Equal(50.0, labelled.ActualHeight);

        int clicks = 0;
        avatar.Click += (_, _) => clicks++;
        ClickAt(window, avatar, new Point(20, 20));
        Equal(1, clicks);
        True(avatar.IsKeyboardFocused);
        Press(window, Key.Enter);
        Equal(2, clicks);
        Press(window, Key.Space);
        Equal(3, clicks);
    }

    [Test]
    public void Snapshot()
    {
        Snap("Avatar", 560, 300, () =>
        {
            var grid = new UniformGrid { Columns = 2 };
            foreach ((string name, string role, AvatarPresence presence) in s_crew)
            {
                grid.Children.Add(new Avatar { Text = name, Label = name, SubLabel = role, Presence = presence, AvatarSize = 50, Margin = new Thickness(0, 0, 0, 20) });
            }

            var sizes = Row(14,
                new Avatar { Text = "Saoirse Kovač", AvatarSize = 24, Presence = AvatarPresence.Online },
                new Avatar { Text = "Nadia Duarte", AvatarSize = 32, Presence = AvatarPresence.Away },
                new Avatar { Text = "Francesca Longo", AvatarSize = 40, Shape = AvatarShape.Rounded, Presence = AvatarPresence.Busy },
                new Avatar { Text = "Kenji Watanabe", AvatarSize = 56, Presence = AvatarPresence.Offline },
                new Avatar { Text = "Omar Haddad", AvatarSize = 72, Shape = AvatarShape.Square },
                new Avatar { Text = "", Label = "Unknown user", SubLabel = "No name", AutoColor = false });
            return new StackPanel { Children = { grid, sizes } };
        });
    }
}
