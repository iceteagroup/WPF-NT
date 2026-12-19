@echo off
rem Copyright (c) Ice Tea Group LLC.
rem Licensed under the MIT license.
rem
rem Stands in for perl.exe on Windows machines without Perl (eng/WPF-NT/WpfNt.targets sets PerlCommand to it when
rem neither upstream's bundled Strawberry Perl nor an installed Perl is found). The build runs two Perl scripts:
rem   GenXmlStringTable.pl -o <out> ...   WindowsBase's PackageXmlStringTable.cs: copied from the output committed
rem                                       next to this file (eng/WPF-NT/perl-fallback/update.sh regenerates it; CI
rem                                       checks it is current).
rem   ThemeGenerator.pl <page> <out>      PresentationUI's PUI.*.xaml for upstream's packaging only: skipped.
setlocal
set "SCRIPT=%~nx1"
if /I "%SCRIPT%"=="GenXmlStringTable.pl" (
  if /I not "%~2"=="-o" goto unsupported
  copy /Y "%~dp0PackageXmlStringTable.cs" "%~3" >nul
  exit /b %ERRORLEVEL%
)
if /I "%SCRIPT%"=="ThemeGenerator.pl" exit /b 0
:unsupported
echo perl-fallback: no Perl on this machine and no committed output for %* 1>&2
echo Install Strawberry Perl or Git for Windows, or run build.cmd -restore. 1>&2
exit /b 1
