<!-- Modifications Copyright (c) Ice Tea Group LLC. Licensed under the MIT license. -->
# Csp
Csp is an 'interpreter' (compile & run in one step), for projects written in either C#, or "C# Prime".

We use it for [MilCodeGen](../mcg/README.md).

Run it with "-h" for a list of options. It targets .NET Framework 4.8 (it compiles the project it is given at run
time), so it builds anywhere (`dotnet build eng/WPF-NT/tools/csp/csp.csproj`) but runs on Windows only. In dotnet/wpf it
is `src/Microsoft.DotNet.Wpf/src/WpfGfx/tools/csp`.
For a "Hello World" style example, look at test\CsProject\*.

## Tests
To run the Csp tests, run this command at the root of the WPF repo:
```
build.cmd -projects "eng\WPF-NT\tools\csp\RunUnitTests.proj"
```