// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using RelayCrm.Controls;
using RelayCrm.Data;
using RelayCrm.Dialogs;
using RelayCrm.Services;
using RelayCrm.ViewModels;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace RelayCrm;

/// <summary>
/// Runs Relay CRM in a real window (on the platform WPF NT selects). Options:
/// <list type="bullet">
/// <item><c>--size WxH</c>: the window size (default 1600x1000; 1024x768 shows the navigation as an icon rail, 412x915
/// the phone layout).</item>
/// <item><c>--view &lt;page&gt;</c>: starts on a page (Dashboard, Contacts, Companies, Deals, Activities, Tasks, Reports,
/// Settings).</item>
/// <item><c>--user &lt;id&gt;</c>: signs in as that user without the sign-in dialog (1 is the demo Admin); also
/// <c>--contact</c>, <c>--company</c>, <c>--deal &lt;id&gt;</c> open a record (the Wisej app's development switches).</item>
/// <item><c>--db &lt;file&gt;</c>: the SQLite database (default: relay.db in the user's local application data folder;
/// created with the demo data on the first start).</item>
/// <item><c>--snapshot &lt;dir&gt;</c>: renders with the headless platform and saves every page, two records and the main
/// dialogs as &lt;dir&gt;/NN-Name.png, at <c>--size</c> or at 1600x1000, 1024x768 and 412x915 (desktop, tablet, phone).</item>
/// </list>
/// </summary>
public static class Program
{
    private static HeadlessPlatform s_headless;

    [STAThread]
    public static int Main(string[] args)
    {
        // Amounts in USD and dates in US English everywhere, as the Wisej app does.
        CultureInfo culture = Fmt.Culture;
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = culture;
        Thread.CurrentThread.CurrentCulture = Thread.CurrentThread.CurrentUICulture = culture;

        string snapshot = Option(args, "--snapshot");
        if (snapshot is not null)
        {
            s_headless = new HeadlessPlatform();
            WpfNt.Platform.PlatformServices.Use(s_headless);
        }

        // Binding errors on the standard error output while snapshots are taken (and with RELAY_TRACE_BINDINGS=1).
        if (snapshot is not null || Environment.GetEnvironmentVariable("RELAY_TRACE_BINDINGS") is not null)
        {
            System.Diagnostics.PresentationTraceSources.DataBindingSource.Listeners.Add(new System.Diagnostics.ConsoleTraceListener(useErrorStream: true));
            System.Diagnostics.PresentationTraceSources.DataBindingSource.Switch.Level = System.Diagnostics.SourceLevels.Warning;
        }

        // The database: a fresh one for snapshots (the same demo data every time), else the user's.
        string db = Option(args, "--db");
        if (db is null && snapshot is not null)
        {
            db = Path.Combine(Path.GetTempPath(), "relay-snapshot-" + Environment.ProcessId + ".db");
            File.Delete(db);
        }

        db ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "RelayCrm", "relay.db");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(db)));
        RelayDbContext.DatabasePath = db;

        var app = new App();
        app.InitializeComponent();
        if (!Notify.Try(DbSeeder.EnsureReady, "Opening the database"))
        {
            return 1;
        }

        Size size = Option(args, "--size") is string text && text.Split('x', 'X') is [string w, string h] && int.TryParse(w, out int width) && int.TryParse(h, out int height)
            ? new Size(width, height)
            : new Size(1600, 1000);
        Page page = Option(args, "--view") is string name && Enum.TryParse(name, true, out Page p) ? p : Page.Dashboard;
        int? userId = IntOption(args, "--user") ?? (snapshot is not null ? 1 : null);
        if (userId is int id)
        {
            Notify.Try(() => CurrentUser.SignIn(id), "Signing in");
        }

        if (snapshot is not null)
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            return Snapshot(snapshot, Option(args, "--size") is null ? null : size, Option(args, "--view") is null ? null : page);
        }

        var window = new MainWindow { Width = size.Width, Height = size.Height, WindowStartupLocation = WindowStartupLocation.CenterScreen };
        window.Loaded += async (s, e) =>
        {
            // The development sign-in when no user was given; closing it ends the app.
            if (!CurrentUser.IsSignedIn && !await AppDialogs.SignInAsync())
            {
                window.Close();
                return;
            }

            window.Shell.Start(page);
            if (IntOption(args, "--contact") is int contact)
            {
                Navigator.OpenContact(contact);
            }

            if (IntOption(args, "--company") is int company)
            {
                Navigator.OpenCompany(company);
            }

            if (IntOption(args, "--deal") is int deal)
            {
                await Navigator.OpenDealAsync(deal);
            }
        };
        return app.Run(window);
    }

    private static string Option(string[] args, string name)
    {
        int index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    private static int? IntOption(string[] args, string name) => int.TryParse(Option(args, name), out int value) && value > 0 ? value : null;

    #region Snapshots

    // Every page (or the one of --view), two records and the main dialogs, at each size.
    private static int Snapshot(string directory, Size? size, Page? only)
    {
        var sizes = size is Size s
            ? new[] { (Folder: directory, Size: s) }
            : new[] { (Folder: Path.Combine(directory, "desktop"), Size: new Size(1600, 1000)), (Folder: Path.Combine(directory, "tablet"), Size: new Size(1024, 768)), (Folder: Path.Combine(directory, "phone"), Size: new Size(412, 915)) };

        var window = new MainWindow { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Left = 0, Top = 0, Width = sizes[0].Size.Width, Height = sizes[0].Size.Height };
        window.Show();
        window.Shell.Start();
        HeadlessWindow main = s_headless.HeadlessWindows.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);
        foreach (var (folder, client) in sizes)
        {
            Directory.CreateDirectory(folder);
            window.Width = client.Width;
            window.Height = client.Height;
            main.Resize((int)client.Width, (int)client.Height);
            Settle(300);
            int index = 1;
            foreach (Page page in Enum.GetValues<Page>())
            {
                if (only is Page one && one != page)
                {
                    index++;
                    continue;
                }

                window.Shell.ShowPage(page);
                Settle(300);
                Save(main, Path.Combine(folder, $"{index++:00}-{page}.png"));
            }

            if (only is null)
            {

                // Records: a contact and a company (opened from their lists, so Back shows).
                window.Shell.ShowPage(Page.Contacts);
                Navigator.OpenContact(1);
                Settle(300);
                Save(main, Path.Combine(folder, "11-ContactDetail.png"));
                window.Shell.ShowPage(Page.Companies);
                Navigator.OpenCompany(1);
                Settle(300);
                Save(main, Path.Combine(folder, "12-CompanyDetail.png"));
                if (window.Shell.ShowPage(Page.Deals) is DealsViewModel deals)
                {
                    deals.IsList = true;
                    Settle(300);
                    Save(main, Path.Combine(folder, "13-DealsList.png"));
                }

                if (window.Shell.ShowPage(Page.Activities) is ActivitiesViewModel activities)
                {
                    activities.IsList = true;
                    Settle(300);
                    Save(main, Path.Combine(folder, "14-ActivitiesList.png"));
                }

                // The other tabs of Reports and Settings.
                int tabIndex = 15;
                if (window.Shell.ShowPage(Page.Reports) is ReportsViewModel reports)
                {
                    foreach (int tab in new[] { 1, 2, 3 })
                    {
                        reports.TabIndex = tab;
                        Settle(300);
                        Save(main, Path.Combine(folder, $"{tabIndex++}-Reports-{tab}.png"));
                    }
                }

                if (window.Shell.ShowPage(Page.Settings) is SettingsViewModel settings)
                {
                    foreach (int tab in new[] { 1, 2, 3, 4 })
                    {
                        settings.TabIndex = tab;
                        Settle(300);
                        Save(main, Path.Combine(folder, $"{tabIndex++}-Settings-{tab}.png"));
                    }
                }
            }

            // Dialogs over the dashboard.
            window.Shell.ShowPage(Page.Dashboard);
            Settle(200);
            int dialogIndex = 20;
            foreach ((string name, Func<DialogViewModel> create) in SnapshotDialogs())
            {
                DialogViewModel model = create();
                if (model is null)
                {
                    continue;
                }

                Task<bool?> shown = RelayCrm.Services.AppDialogs.Service.ShowAsync(model);
                Settle(400);
                if (shown.IsFaulted)
                {
                    Console.Error.WriteLine(name + ": " + shown.Exception.GetBaseException());
                }

                HeadlessWindow popup = s_headless.HeadlessWindows.Windows.LastOrDefault(w => w.Kind == PlatformWindowKind.TopLevel && w != main && w.IsVisible);
                if (popup is not null)
                {
                    SaveComposite(main, popup, Path.Combine(folder, $"{dialogIndex++}-{name}.png"));
                }

                model.Close(false);
                Settle(150);
            }
        }

        window.Close();
        File.Delete(RelayDbContext.DatabasePath);
        return 0;
    }

    // The dialogs of the snapshots, loaded as the app loads them; the contact dialog after a save without a name.
    private static IEnumerable<(string Name, Func<DialogViewModel> Create)> SnapshotDialogs()
    {
        yield return ("SignIn", () => new SignInViewModel() is var vm && vm.Load() ? vm : null);
        yield return ("ContactEdit", () => new ContactEditViewModel() is var vm && vm.Load(1) ? vm : null);
        yield return ("ContactEdit-Error", () =>
        {
            var vm = new ContactEditViewModel();
            vm.Load(null);
            vm.Email = "not an email";
            ((AsyncCommand)vm.SaveCommand).ExecuteAsync();
            return vm;
        });
        yield return ("CompanyEdit", () => new CompanyEditViewModel() is var vm && vm.Load(1) ? vm : null);
        yield return ("DealEdit", () => new DealEditViewModel() is var vm && vm.Load(1, null, null) ? vm : null);
        yield return ("TaskEdit", () => new TaskEditViewModel() is var vm && vm.Load(1, null, null, null) ? vm : null);
        yield return ("LogActivity", () => new LogActivityViewModel() is var vm && vm.Load(1, null, null, ActivityType.Call, null, "Call with Ava Hartley", null) ? vm : null);
        yield return ("DealDetail", () =>
        {
            var vm = new DealDetailViewModel();
            vm.Load(1);
            return vm;
        });
        yield return ("Filter", () =>
        {
            var contacts = new ContactsViewModel();
            var query = new FilterQuery();
            query.Rules.Add(new FilterRule { Field = contacts.Fields[1], Operator = FilterOperator.Contains, Value = "Manager" });
            query.Rules.Add(new FilterRule { Field = contacts.Fields[5], Operator = FilterOperator.Equal, Value = "Customer" });
            return new FilterViewModel(contacts.Fields, query);
        });
        yield return ("LostReason", () => new LostReasonViewModel("Summit Energy – Onboarding package"));
        yield return ("InviteUser", () => new InviteUserViewModel());
        yield return ("Confirm", () => new ConfirmViewModel("Delete contact", "Delete Ava Hartley? Their activities, tasks and deals are kept without the contact.", "Delete", true));
    }

    private static void SavePng(string path, byte[] premultipliedBgra, int width, int height)
    {
        var bitmap = System.Windows.Media.Imaging.BitmapSource.Create(width, height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32, null, premultipliedBgra, width * 4);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using FileStream file = File.Create(path);
        encoder.Save(file);
        Console.WriteLine(path);
    }

    private static void Save(HeadlessWindow window, string path)
    {
        (byte[] pixels, int width, int height) = window.GetFrame() ?? throw new InvalidOperationException("The window has not presented a frame.");
        SavePng(path, pixels, width, height);
    }

    // The dialog over the main window, washed like a modal mask.
    private static void SaveComposite(HeadlessWindow main, HeadlessWindow dialog, string path)
    {
        (byte[] back, int width, int height) = main.GetFrame().Value;
        if (dialog.GetFrame() is not (byte[] top, int dw, int dh))
        {
            return;
        }

        byte[] result = (byte[])back.Clone();
        for (int i = 0; i < result.Length; i += 4)
        {
            for (int k = 0; k < 3; k++)
            {
                result[i + k] = (byte)((result[i + k] * 0.55) + (255 * 0.45 * result[i + 3] / 255.0));
            }
        }

        int ox = dialog.ScreenPosition.X - main.ScreenPosition.X, oy = dialog.ScreenPosition.Y - main.ScreenPosition.Y;
        for (int y = 0; y < dh; y++)
        {
            for (int x = 0; x < dw; x++)
            {
                int tx = ox + x, ty = oy + y;
                if (tx < 0 || ty < 0 || tx >= width || ty >= height)
                {
                    continue;
                }

                int si = ((y * dw) + x) * 4, di = ((ty * width) + tx) * 4;
                double a = top[si + 3] / 255.0;
                for (int k = 0; k < 4; k++)
                {
                    result[di + k] = (byte)Math.Min(255, top[si + k] + (result[di + k] * (1 - a)));
                }
            }
        }

        SavePng(path, result, width, height);
    }

    // Processes pending work (layout, rendering, timers) until the frames settle.
    private static void Settle(int minimumMilliseconds, int quietMilliseconds = 400)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        int last = -1;
        long changed = 0;
        while (watch.ElapsedMilliseconds < minimumMilliseconds || watch.ElapsedMilliseconds - changed < quietMilliseconds)
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            int frames = s_headless.HeadlessWindows.Windows.Sum(w => w.FrameCount);
            if (frames != last)
            {
                last = frames;
                changed = watch.ElapsedMilliseconds;
            }

            Thread.Sleep(10);
            if (watch.ElapsedMilliseconds > 20000)
            {
                break;
            }
        }
    }

    #endregion
}
