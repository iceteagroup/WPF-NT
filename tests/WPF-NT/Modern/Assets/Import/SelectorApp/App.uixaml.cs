// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using Acme;
using Acme.Controls.ApplicationLifetimes;
using Acme.Markup.Xaml;

namespace SelectorApp;

public partial class App : Application
{
    public override void Initialize()
    {
        AcmeXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow { DataContext = new MainViewModel() };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
