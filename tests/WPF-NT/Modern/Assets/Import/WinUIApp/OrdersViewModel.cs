// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;

namespace WinUIApp;

public sealed class Order
{
    public string Name { get; set; } = string.Empty;
}

public sealed class OrdersViewModel
{
    public string Title { get; set; } = "Orders";

    public ObservableCollection<Order> Orders { get; } = new() { new Order { Name = "Order 7" }, new Order { Name = "Order 8" } };
}
