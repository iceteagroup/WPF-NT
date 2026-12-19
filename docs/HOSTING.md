# WPF NT on the .NET generic host

`WpfNt.Hosting` runs a WPF NT application on the
[.NET generic host](https://learn.microsoft.com/dotnet/core/extensions/generic-host): dependency injection,
configuration (appsettings.json, environment variables, command line), logging and hosted services, the way ASP.NET
Core and MAUI applications are set up. The application and its main window come from the container, so their
constructors get their services.

```csharp
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args);
        builder.Services.AddSingleton<ICustomerStore, SqlCustomerStore>();
        builder.Services.AddTransient<CustomerViewModel>();
        builder.Services.AddTransient<OrderWindow>();          // windows opened later can be services too
        builder.Services.AddHostedService<SyncService>();      // runs beside the UI
        builder.UseWpfNT<App, MainWindow>();                   // or UseWpfNT<MainWindow>() without an App class
        return builder.Build().RunWpfNT();
    }
}

public sealed partial class MainWindow : Window
{
    public MainWindow(CustomerViewModel model) { InitializeComponent(); DataContext = model; }
}
```

With an App.xaml, turn off its generated entry point (`<EnableDefaultApplicationDefinition>`, or make App.xaml a
`Page` item) and leave out `StartupUri`: `RunWpfNT` creates the App from the container, calls its
`InitializeComponent` (its resources), starts the host's services, runs the application with the main window on the
calling thread and stops the host when the application ends. Stopping the host
(`IHostApplicationLifetime.StopApplication`, Ctrl+C in a console) shuts the application down. With
`LogUnhandledExceptions` (the default) an exception on the UI thread that no handler took is logged through `ILogger`
and ends the application with exit code 1.

| Option | Default |
| --- | --- |
| `ShutdownMode` | `OnMainWindowClose` |
| `LogUnhandledExceptions` | true |

The assembly is separate so that an application without the host doesn't carry Microsoft.Extensions.Hosting. It isn't
in the IceTeaGroup.WPF-NT package yet: it's meant to ship as its own package (`IceTeaGroup.WPF-NT.Hosting`).
