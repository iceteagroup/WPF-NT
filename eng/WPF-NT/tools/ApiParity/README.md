# ApiParity

Binary-compatibility checks between Microsoft's WPF and WPF NT (spike S1; the "API parity gate" of the plan).

```sh
dotnet build eng/WPF-NT/tools/ApiParity -c Release
# Public/protected API of Microsoft's assemblies (e.g. from the Microsoft.WindowsDesktop.App.Runtime package)
# that WPF NT's assemblies lack:
dotnet artifacts/bin/ApiParity/Release/net10.0/ApiParity.dll surface \
    --reference <microsoft dir> --candidate <wpf-nt dir> --core <Microsoft.NETCore.App dir> WindowsBase PresentationCore ...
# Every WPF type/member a third-party library references, resolved against WPF NT:
dotnet artifacts/bin/ApiParity/Release/net10.0/ApiParity.dll refs \
    --library MahApps.Metro.dll --candidate <wpf-nt dir> --core <Microsoft.NETCore.App dir> [--extra <dependency dir>]...
```
