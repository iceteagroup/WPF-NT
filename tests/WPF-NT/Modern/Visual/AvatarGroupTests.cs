// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;

namespace WpfNt.Modern.Tests;

public sealed class AvatarGroupTests : VisualTest
{
    [Test]
    public void PortraitsOverflowAndClicks()
    {
        var group = new AvatarGroup { MaxVisible = 3, Overlap = 10 };
        foreach (string name in new[] { "Francesca Longo", "Nadia Duarte", "Kenji Watanabe", "Omar Haddad", "Lena Berg" })
        {
            group.Items.Add(new AvatarItem { Text = name, Tag = name });
        }

        var window = Host(new StackPanel { Children = { group } }, 300, 60);
        Equal(4, group.Portraits.Count);
        Equal(30, AvatarGroup.Stride(40, 10));
        Equal(130.0, group.ActualWidth);
        Equal(30.0, Canvas.GetLeft(group.Portraits[1]));
        Equal(60.0, Canvas.GetLeft(group.Portraits[2]));
        Equal("+2", group.Portraits[3].InitialsOverride);
        Equal("Nadia Duarte", group.Portraits[1].ToolTip as string);

        AvatarItemEventArgs clicked = null;
        int overflow = 0;
        group.ItemClick += (_, e) => clicked = e;
        group.OverflowClick += (_, _) => overflow++;
        ClickAt(window, group, new Point(45, 20)); // the second portrait, left of the third one that overlaps it
        True(clicked is not null);
        Equal(1, clicked.Index);
        Equal("Nadia Duarte", clicked.Item.Tag);

        ClickAt(window, group, new Point(120, 20));
        Equal(1, overflow);

        group.Items[1].Presence = AvatarPresence.Busy;
        Equal(AvatarPresence.Busy, group.Portraits[1].Presence);
        group.MaxVisible = 10;
        Equal(5, group.Portraits.Count);
        Throws<ArgumentException>(() => new AvatarGroup().Items.Add(group.Items[0]));
        Throws<ArgumentException>(() => group.Overlap = 300);
        Throws<ArgumentException>(() => group.MaxVisible = -1);
        group.Items.RemoveAt(0);
        DoEvents();
        Equal(4, group.Portraits.Count);
        Equal("Nadia Duarte", group.Portraits[0].Text);
    }

    [Test]
    public void Snapshot()
    {
        Snap("AvatarGroup", 440, 150, () =>
        {
            var group = new AvatarGroup { AvatarSize = 52, Overlap = 14 };
            foreach ((string name, AvatarPresence presence) in new[]
            {
                ("Freya Lindqvist", AvatarPresence.Online), ("Casimir Al-Rashid", AvatarPresence.Online), ("Teodor Costa", AvatarPresence.Busy),
                ("Amara Visser", AvatarPresence.Online), ("Jonas Berg", AvatarPresence.Away), ("Mila Novak", AvatarPresence.Online), ("Lena Berg", AvatarPresence.None),
            })
            {
                group.Items.Add(new AvatarItem { Text = name, Presence = presence });
            }

            var small = new AvatarGroup { MaxVisible = 6, AvatarSize = 28, Overlap = 8 };
            foreach (string name in new[] { "Alpha Beta", "Gamma Delta", "Epsilon", "Zeta Eta" })
            {
                small.Items.Add(new AvatarItem { Text = name, Shape = AvatarShape.Rounded });
            }

            return Column(20, group, small);
        });
    }
}
