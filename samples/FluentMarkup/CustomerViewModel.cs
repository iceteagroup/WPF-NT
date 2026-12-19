// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace FluentMarkup;

/// <summary>
///  The data the window binds to: a customer, its credit use and the commands of the form. CommunityToolkit.Mvvm's
///  source generators write the properties (<see cref="ObservablePropertyAttribute"/>, with change notification) and
///  the commands (<see cref="RelayCommandAttribute"/>: <c>SaveCommand</c>, <c>ResetCommand</c>); no reflection, so
///  they trim and compile ahead of time.
/// </summary>
internal sealed partial class CustomerViewModel : ObservableObject
{
    public static string[] Countries { get; } = ["Italy", "Germany", "United Kingdom", "United States", "Japan"];

    [ObservableProperty]
    public partial string Name { get; set; } = "Ada Lovelace";

    [ObservableProperty]
    public partial string Email { get; set; } = "ada@example.com";

    [ObservableProperty]
    public partial string Country { get; set; } = "United Kingdom";

    [ObservableProperty]
    public partial bool Vip { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CreditUse))]
    public partial double CreditLimit { get; set; } = 5000;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CreditUse))]
    public partial double CreditUsed { get; set; } = 3150;

    /// <summary>The share of the credit limit in use, in percent.</summary>
    public double CreditUse => CreditLimit == 0 ? 0 : CreditUsed * 100 / CreditLimit;

    [ObservableProperty]
    public partial string Status { get; set; } = "Ready";

    [RelayCommand]
    private void Save() => Status = $"Saved {Name} at {DateTime.Now:t}";

    [RelayCommand]
    private void Reset()
    {
        Name = "";
        Email = "";
        Vip = false;
        Status = "Cleared";
    }
}
