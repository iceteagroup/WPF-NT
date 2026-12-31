# Monkey: random input on every control

`tests/WPF-NT/Monkey` opens every public control, those of the Suite package too, in a headless window, fills it with sample data and uses it as a careless user would:
clicks, drags, the wheel, keys, text, resizing, property changes, removing and adding it again. A seed always gives the
same actions, so a failure can be repeated and debugged.

```sh
eng/WPF-NT/make-prebuilt.sh "$PWD/artifacts/prebuilt"
dotnet build tests/WPF-NT/Monkey -c Release -p:Platform=x64 -p:WpfNtPrebuilt="$PWD/artifacts/prebuilt"
dotnet artifacts/bin/WpfNt.Monkey/x64/Release/net10.0/WpfNt.Monkey.dll --seeds 1-3 --steps 80                     # every control; exit code 1 when something failed
dotnet artifacts/bin/WpfNt.Monkey/x64/Release/net10.0/WpfNt.Monkey.dll --seeds 1-3 --out failures.json Tree       # the controls whose name contains Tree, with a report
dotnet artifacts/bin/WpfNt.Monkey/x64/Release/net10.0/WpfNt.Monkey.dll --replay System.Windows.Controls.TreeView --seeds 2-2    # one run in this process, printing every action
dotnet artifacts/bin/WpfNt.Monkey/x64/Release/net10.0/WpfNt.Monkey.dll --replay System.Windows.Controls.TreeView --seeds 1-3 --hold   # stays at a leak, for dotnet-dump and gcroot
```

| Reported | Meaning |
|---|---|
| an exception and a method | An exception that input or painting raised. A property that refuses a value is not counted |
| `Hang` | A step took longer than 20 seconds |
| `Crash` | The process died: a stack overflow, a fail-fast, an exception on another thread |
| `Leak` | All but one of the closed controls (three seeds or more) are still in memory. When a seed fails, the seeds that pass are repeated for this until there are three windows; a control without such seeds is listed as not checked |

Failures with the same exception and method count as one. Each control runs in a process of its own, four at a time, which
stops at its first failure and goes on with the next seed in a new one. New public controls are found by reflection.

`MonkeyDriver.cs` is the same file in WinForms-NT, WPF-NT and MAUI-NT. `Program.cs` is the part of this repository.
