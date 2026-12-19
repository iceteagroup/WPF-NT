// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

namespace WinFormsCompatProbe;

/// <summary>
/// A Windows Forms application built for Windows (Microsoft's reference assemblies) that builds a form the way the
/// Windows Forms designer does and checks it, a MessageBox, the clipboard and System.Drawing at run time.
/// Exit code: the number of failed checks.
/// </summary>
public static class Program
{
    private static int s_checks;
    private static int s_failures;
    private static readonly StringBuilder s_log = new();

    [STAThread]
    public static int Main(string[] args)
    {
        bool keep = Array.IndexOf(args, "keep") >= 0;
        int shotIndex = Array.IndexOf(args, "shot");
        string? shot = shotIndex >= 0 && shotIndex + 1 < args.Length ? args[shotIndex + 1] : null;
        int delayIndex = Array.IndexOf(args, "dialog-delay");
        int dialogDelay = delayIndex >= 0 && delayIndex + 1 < args.Length ? int.Parse(args[delayIndex + 1]) : 300;

        // What ApplicationConfiguration.Initialize() does in a new Windows Forms project.
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetHighDpiMode(HighDpiMode.SystemAware);

        var form = new ProbeForm();
        var start = new Timer { Interval = 200 };
        start.Tick += (_, _) =>
        {
            start.Stop();
            try
            {
                Run(form, shot, dialogDelay);
            }
            catch (Exception e)
            {
                Fail("unexpected exception", $"{e.GetType().Name}: {e.Message}\n{e.StackTrace}");
            }

            s_log.AppendLine($"WinFormsCompatProbe: {s_checks} checks, {s_failures} failed");
            Console.Write(s_log.ToString());
            form.Status.Text = $"{s_checks} checks, {s_failures} failed";
            if (!keep)
            {
                form.Close();
            }
        };
        if (Array.IndexOf(args, "interactive") < 0)
        {
            form.Shown += (_, _) => start.Start();
        }

        Application.Run(form);
        return s_failures;
    }

    private static void Run(ProbeForm form, string? shot, int dialogDelay)
    {
        // Which Windows Forms this is: winforms-nt (it has a platform interface), shown through WPF NT's bridge.
        Assembly winforms = typeof(Form).Assembly;
        Check("System.Windows.Forms is winforms-nt", winforms.GetType("System.Windows.Forms.Platform.IPlatform") is not null, winforms.FullName);
        object? platform = typeof(Application).GetProperty("Platform", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
        string? platformName = platform?.GetType().GetProperty("Name")?.GetValue(platform) as string;
        Check("winforms-nt's platform is the WPF NT bridge", platformName == "WPF NT", platformName ?? "(none)");
        Check("WPF NT is loaded", AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "PresentationFramework"));
        Check("System.Drawing.Bitmap comes from System.Drawing.Managed", typeof(Bitmap).Assembly.GetName().Name == "System.Drawing.Managed", typeof(Bitmap).Assembly.GetName().Name);
        Check("Padding/HighDpiMode (System.Windows.Forms.Primitives) resolve", typeof(Padding).Assembly == winforms && typeof(HighDpiMode).Assembly == winforms);
        Check("Form is shown", form.Visible && form.IsHandleCreated, $"{form.Bounds}");

        // DataGridView bound to a list.
        DataGridView grid = form.Grid;
        Check("DataGridView rows from the BindingList", grid.Rows.Count == form.Orders.Count, $"{grid.Rows.Count} rows");
        Check("DataGridView columns from the properties", grid.Columns.Count == 4, string.Join(", ", grid.Columns.Cast<DataGridViewColumn>().Select(c => c.HeaderText)));
        Check("DataGridView cell value", Equals(grid.Rows[1].Cells[1].Value, "Bob"), $"{grid.Rows[1].Cells[1].Value}");
        form.Orders.Add(new Order(6, "Frank", "Gadget", 12.5m));
        Check("DataGridView follows the list", grid.Rows.Count == form.Orders.Count, $"{grid.Rows.Count} rows");
        grid.CurrentCell = grid.Rows[2].Cells[2];
        Check("DataGridView current cell", grid.CurrentCellAddress == new Point(2, 2) && grid.SelectedCells.Count >= 1);
        grid.Columns[3].DefaultCellStyle.Format = "N2";
        Check("DataGridView cell format", Equals(grid.Rows[0].Cells[3].FormattedValue, 19.99m.ToString("N2")), $"{grid.Rows[0].Cells[3].FormattedValue}");

        // TabControl, SplitContainer, RichTextBox.
        TabControl tabs = form.Tabs;
        Check("TabControl pages", tabs.TabPages.Count == 2 && tabs.SelectedIndex == 0);
        tabs.SelectedIndex = 1;
        Check("TabControl selects a page", tabs.SelectedTab == tabs.TabPages[1] && form.Notes.Visible);
        tabs.SelectedIndex = 0;
        form.Split.SplitterDistance = 420;
        Check("SplitContainer", form.Split.Panel1.Controls.Contains(grid) && form.Split.SplitterDistance == 420 && form.Split.Panel2.Width > 0,
            $"{form.Split.Panel1.Width} + {form.Split.Panel2.Width}");
        RichTextBox rich = form.Rich;
        rich.AppendText("\nAppended line.");
        rich.Select(0, 5);
        rich.SelectionFont = new Font(rich.Font, FontStyle.Bold);
        rich.SelectionColor = Color.DarkRed;
        Check("RichTextBox text and selection", rich.Text.EndsWith("Appended line.", StringComparison.Ordinal) && rich.SelectedText == "Rich ", $"{rich.TextLength} chars");
        Check("RichTextBox RTF", rich.Rtf?.StartsWith(@"{\rtf", StringComparison.Ordinal) == true);

        // MenuStrip and ToolStrip.
        Check("MenuStrip items", form.MenuBar.Items.Count == 2 && ((ToolStripMenuItem)form.MenuBar.Items[0]).DropDownItems.Count == 2);
        form.AddButton.PerformClick();
        Check("ToolStripButton click", form.Orders.Count == 7, $"{form.Orders.Count} orders");
        Check("ToolStripButton image (System.Drawing.Bitmap)", form.AddButton.Image is Bitmap { Width: 16 });

        // Clipboard.
        Clipboard.SetText("WPF NT clipboard äöü");
        Check("Clipboard text round trip", Clipboard.ContainsText() && Clipboard.GetText() == "WPF NT clipboard äöü", Clipboard.GetText());

        // MessageBox: modal; a timer answers it.
        Form? seen = null;
        var answer = new Timer { Interval = dialogDelay };
        answer.Tick += (_, _) =>
        {
            Form? box = Application.OpenForms.Cast<Form>().FirstOrDefault(f => f != form && f.Modal);
            if (box is not null)
            {
                answer.Stop();
                seen = box;
                box.DialogResult = DialogResult.OK;
            }
        };
        answer.Start();
        DialogResult result = MessageBox.Show(form, "A Windows Forms MessageBox shown through WPF NT.", "WinFormsCompatProbe", MessageBoxButtons.OKCancel, MessageBoxIcon.Information);
        answer.Stop();
        Check("MessageBox is modal and returns its answer", result == DialogResult.OK && seen is not null, $"{result}, {seen?.Text}");

        // System.Drawing: the form's picture (the whole window, as on Windows).
        using var bitmap = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
        var colors = new System.Collections.Generic.HashSet<int>();
        for (int y = 0; y < bitmap.Height; y += 7)
        {
            for (int x = 0; x < bitmap.Width; x += 7)
            {
                colors.Add(bitmap.GetPixel(x, y).ToArgb());
            }
        }

        Check("Form.DrawToBitmap draws the form", colors.Count > 8, $"{colors.Count} colors");
        if (shot is not null)
        {
            bitmap.Save(shot, ImageFormat.Png);
            s_log.AppendLine($"  picture: {shot}");
        }
    }

    private static void Check(string name, bool ok, string? detail = null)
    {
        s_checks++;
        if (!ok)
        {
            s_failures++;
        }

        s_log.AppendLine($"{(ok ? "ok  " : "FAIL")} {name}{(detail is null ? string.Empty : ": " + detail)}");
    }

    private static void Fail(string name, string detail) => Check(name, false, detail);
}

/// <summary>A row of the grid.</summary>
public sealed class Order(int id, string customer, string product, decimal total)
{
    public int Id { get; set; } = id;

    public string Customer { get; set; } = customer;

    public string Product { get; set; } = product;

    public decimal Total { get; set; } = total;
}

/// <summary>A form as the designer writes one (InitializeComponent style).</summary>
public sealed class ProbeForm : Form
{
    public readonly BindingList<Order> Orders = new()
    {
        new Order(1, "Alice", "Widget", 19.99m),
        new Order(2, "Bob", "Gizmo", 5.25m),
        new Order(3, "Carol", "Doohickey", 102.00m),
        new Order(4, "Dave", "Widget", 39.98m),
        new Order(5, "Eve", "Sprocket", 7.10m),
    };

    public MenuStrip MenuBar = new();
    public ToolStrip Tools = new();
    public ToolStripButton AddButton = new();
    public TabControl Tabs = new();
    public SplitContainer Split = new();
    public DataGridView Grid = new();
    public RichTextBox Rich = new();
    public TextBox Notes = new();
    public StatusStrip StatusBar = new();
    public ToolStripStatusLabel Status = new();

    public ProbeForm()
    {
        SuspendLayout();
        Text = "WinFormsCompatProbe";
        Font = new Font("Segoe UI", 9F);
        ClientSize = new Size(820, 520);
        StartPosition = FormStartPosition.Manual;
        Location = new Point(80, 60);

        var file = new ToolStripMenuItem("&File");
        file.DropDownItems.Add(new ToolStripMenuItem("&New order", null, (_, _) => AddOrder(), Keys.Control | Keys.N));
        file.DropDownItems.Add(new ToolStripMenuItem("E&xit", null, (_, _) => Close()));
        var help = new ToolStripMenuItem("&Help");
        help.DropDownItems.Add(new ToolStripMenuItem("&About", null, (_, _) => MessageBox.Show(this, "WinFormsCompatProbe")));
        MenuBar.Items.AddRange(new ToolStripItem[] { file, help });

        AddButton.Text = "Add order";
        AddButton.Image = MakeIcon(Color.SeaGreen);
        AddButton.DisplayStyle = ToolStripItemDisplayStyle.ImageAndText;
        AddButton.Click += (_, _) => AddOrder();
        Tools.Items.Add(AddButton);
        Tools.Items.Add(new ToolStripSeparator());
        Tools.Items.Add(new ToolStripLabel("Search:"));
        Tools.Items.Add(new ToolStripTextBox { Text = "Widget" });

        Grid.Dock = DockStyle.Fill;
        Grid.AllowUserToAddRows = false;
        Grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        Grid.DataSource = Orders;
        Grid.RowHeadersWidth = 30;
        Grid.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
        Grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(240, 245, 255);

        Rich.Dock = DockStyle.Fill;
        Rich.Text = "Rich text box on winforms-nt.\nThe selection above is bold and red.";
        Rich.BorderStyle = BorderStyle.None;

        Split.Dock = DockStyle.Fill;
        Split.Panel1.Controls.Add(Grid);
        Split.Panel2.Controls.Add(Rich);
        Split.Panel2.Padding = new Padding(6);

        var orders = new TabPage("Orders");
        orders.Controls.Add(Split);
        var notes = new TabPage("Notes");
        Notes.Multiline = true;
        Notes.Dock = DockStyle.Fill;
        Notes.Text = "Second page";
        notes.Controls.Add(Notes);
        Tabs.Dock = DockStyle.Fill;
        Tabs.TabPages.Add(orders);
        Tabs.TabPages.Add(notes);

        Status.Text = "Ready";
        StatusBar.Items.Add(Status);

        // Docking order: the fill control first, then the bars (as the designer writes them).
        Controls.Add(Tabs);
        Controls.Add(StatusBar);
        Controls.Add(Tools);
        Controls.Add(MenuBar);
        MainMenuStrip = MenuBar;
        ResumeLayout(false);
        PerformLayout();
    }

    private void AddOrder() => Orders.Add(new Order(Orders.Count + 1, "New customer", "Widget", 1m));

    // A 16x16 icon drawn with System.Drawing (as applications draw images at run time).
    private static Bitmap MakeIcon(Color color)
    {
        var bitmap = new Bitmap(16, 16);
        using Graphics g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        using var brush = new SolidBrush(color);
        g.FillEllipse(brush, 1, 1, 14, 14);
        using var pen = new Pen(Color.White, 2);
        g.DrawLine(pen, 8, 4, 8, 12);
        g.DrawLine(pen, 4, 8, 12, 8);
        return bitmap;
    }
}
