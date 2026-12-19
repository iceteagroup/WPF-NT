// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Linq;
using System.Windows.Controls;
using System.Windows.Media;
namespace ModernWpfSample.Pages
{
    public partial class CollectionsPage : Page
    {
        public class Person { public string Name { get; set; } public string Role { get; set; } public string Initials => string.Concat(Name.Split(' ').Select(p => p[0])); }
        public class Tile { public string Name { get; set; } public Brush Brush { get; set; } }
        public CollectionsPage()
        {
            InitializeComponent();
            People.ItemsSource = new[]
            {
                new Person { Name = "Ada Lovelace", Role = "Mathematician" },
                new Person { Name = "Alan Turing", Role = "Computer scientist" },
                new Person { Name = "Grace Hopper", Role = "Rear admiral" },
                new Person { Name = "Edsger Dijkstra", Role = "Computer scientist" },
                new Person { Name = "Barbara Liskov", Role = "Professor" },
                new Person { Name = "Donald Knuth", Role = "Author" },
            };
            var colors = new[] { "#0078D4", "#E74856", "#00CC6A", "#FF8C00", "#8764B8", "#038387", "#CA5010", "#498205", "#C239B3", "#5D5A58" };
            Tiles.ItemsSource = colors.Select((c, i) => new Tile { Name = "Tile " + (i + 1), Brush = (Brush)new BrushConverter().ConvertFromString(c) }).ToList();
        }
    }
}
