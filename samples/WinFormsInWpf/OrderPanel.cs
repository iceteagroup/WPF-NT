// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Drawing;
using System.Windows.Controls;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using Button = System.Windows.Forms.Button;
using CheckBox = System.Windows.Forms.CheckBox;
using ComboBox = System.Windows.Forms.ComboBox;
using GroupBox = System.Windows.Forms.GroupBox;
using Label = System.Windows.Forms.Label;
using Panel = System.Windows.Forms.Panel;
using Sparkline = System.Windows.Controls.Sparkline;
using TextBox = System.Windows.Forms.TextBox;
using UserControl = System.Windows.Forms.UserControl;
using WpfOrientation = System.Windows.Controls.Orientation;
using WpfThickness = System.Windows.Thickness;

namespace WinFormsInWpf;

/// <summary>
/// The Windows Forms (winforms-nt) part of the sample: an order entry form with a grid of lines, and at the bottom a
/// WPF NT summary hosted back in an <see cref="ElementHost"/>.
/// </summary>
internal sealed class OrderPanel : UserControl
{
    internal static readonly (string Name, decimal Price)[] Products =
    [
        ("Chai", 18.00m), ("Chang", 19.00m), ("Aniseed Syrup", 10.00m), ("Chef Anton's Cajun Seasoning", 22.00m),
        ("Grandma's Boysenberry Spread", 25.00m), ("Northwoods Cranberry Sauce", 40.00m), ("Ikura", 31.00m), ("Tofu", 23.25m),
    ];

    private readonly TextBox _customer;
    private readonly ComboBox _product;
    private readonly NumericUpDown _quantity;
    private readonly CheckBox _express;
    private readonly DataGridView _lines;
    private readonly System.Windows.Controls.TextBlock _total;
    private readonly Sparkline _sparkline;

    public OrderPanel()
    {
        Padding = new Padding(10);

        var entry = new GroupBox { Text = "Order line (Windows Forms)", Dock = DockStyle.Top, Height = 86, Padding = new Padding(10, 6, 10, 6) };
        entry.Controls.Add(new Label { Text = "Customer", Location = new Point(12, 26), AutoSize = true });
        _customer = new TextBox { Location = new Point(12, 46), Width = 170, TabIndex = 0 };
        entry.Controls.Add(_customer);
        entry.Controls.Add(new Label { Text = "Product", Location = new Point(194, 26), AutoSize = true });
        _product = new ComboBox { Location = new Point(194, 46), Width = 190, DropDownStyle = ComboBoxStyle.DropDownList, TabIndex = 1 };
        foreach ((string name, _) in Products)
        {
            _product.Items.Add(name);
        }

        _product.SelectedIndex = 0;
        entry.Controls.Add(_product);
        entry.Controls.Add(new Label { Text = "Qty", Location = new Point(396, 26), AutoSize = true });
        _quantity = new NumericUpDown { Location = new Point(396, 46), Width = 60, Minimum = 1, Maximum = 999, Value = 6, TabIndex = 2 };
        entry.Controls.Add(_quantity);
        _express = new CheckBox { Text = "Express", Location = new Point(468, 48), AutoSize = true, TabIndex = 3 };
        entry.Controls.Add(_express);

        var addButton = new Button { Text = "Add line", Dock = DockStyle.Right, Width = 90, TabIndex = 5 };
        addButton.Click += (_, _) => AddLine();
        var buttonRow = new Panel { Dock = DockStyle.Top, Height = 38, Padding = new Padding(0, 6, 0, 4) };
        buttonRow.Controls.Add(addButton);
        buttonRow.Controls.Add(new Label { Text = "Lines are added to the grid; the summary below is WPF content in an ElementHost.", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.DimGray });

        _lines = new DataGridView
        {
            Dock = DockStyle.Fill,
            AllowUserToAddRows = false,
            RowHeadersVisible = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            BackgroundColor = Color.White,
            TabIndex = 6,
        };
        _lines.Columns.Add("Customer", "Customer");
        _lines.Columns.Add("Product", "Product");
        _lines.Columns.Add(new DataGridViewTextBoxColumn { Name = "Qty", HeaderText = "Qty", FillWeight = 40 });
        _lines.Columns.Add(new DataGridViewTextBoxColumn { Name = "Amount", HeaderText = "Amount", FillWeight = 60, DefaultCellStyle = { Format = "C2", Alignment = DataGridViewContentAlignment.MiddleRight } });
        _lines.Columns.Add(new DataGridViewCheckBoxColumn { Name = "Express", HeaderText = "Express", FillWeight = 50 });

        // WPF NT content inside the Windows Forms panel.
        _total = new System.Windows.Controls.TextBlock { FontSize = 18, FontWeight = System.Windows.FontWeights.SemiBold, VerticalAlignment = System.Windows.VerticalAlignment.Center };
        _sparkline = new Sparkline { Width = 220, Height = 30, Margin = new WpfThickness(24, 0, 0, 0), MaxPoints = 20, Minimum = 0 };
        var summary = new System.Windows.Controls.Border
        {
            Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xEE, 0xF3, 0xFB)),
            Padding = new WpfThickness(12, 6, 12, 6),
            Child = new StackPanel
            {
                Orientation = WpfOrientation.Horizontal,
                Children =
                {
                    new System.Windows.Controls.TextBlock { Text = "Order total (WPF)  ", Foreground = System.Windows.Media.Brushes.SlateGray, VerticalAlignment = System.Windows.VerticalAlignment.Center },
                    _total,
                    _sparkline,
                },
            },
        };
        var elementHost = new ElementHost { Dock = DockStyle.Bottom, Height = 52, Child = summary, BackColorTransparent = true };

        Controls.Add(_lines);
        Controls.Add(elementHost);
        Controls.Add(buttonRow);
        Controls.Add(entry);
        UpdateTotal();
    }

    /// <summary>Raised when a line is added (the WPF window shows it in its status bar).</summary>
    public event EventHandler<string> LineAdded;

    public string Customer
    {
        get => _customer.Text;
        set => _customer.Text = value;
    }

    public void AddLine(string customer, int productIndex, int quantity, bool express)
    {
        (string name, decimal price) = Products[productIndex];
        decimal amount = price * quantity * (express ? 1.1m : 1m);
        int row = _lines.Rows.Add(customer, name, quantity, amount, express);
        _lines.ClearSelection();
        _lines.Rows[row].Selected = true;
        UpdateTotal();
        _sparkline.Push((double)amount);
        LineAdded?.Invoke(this, $"Added {quantity} x {name} for {(customer.Length > 0 ? customer : "(no customer)")}: {amount:C2}");
    }

    private void AddLine() => AddLine(_customer.Text.Trim(), _product.SelectedIndex, (int)_quantity.Value, _express.Checked);

    private void UpdateTotal()
    {
        decimal total = 0;
        foreach (DataGridViewRow row in _lines.Rows)
        {
            total += row.Cells["Amount"].Value is decimal d ? d : 0;
        }

        _total.Text = total.ToString("C2");
    }
}
