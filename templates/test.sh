#!/usr/bin/env bash
# Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.
#
# Packs IceTeaGroup.WPF-NT.Templates, installs it into a private template hive and checks every template the way a user
# would get it: dotnet new, build, and run (templates/README.md).
#
#   app        default, --theme each built-in, --ui markup, --reference sdk, --mcp always|off, --browser (publish),
#              --android/--ios (generated only: those builds need the workloads; --mobile builds Android)
#   lib, usercontrollib, customcontrollib, test (dotnet test against a generated app: the UI test drives MainWindow)
#   items      every item template added to one app, which must build
#   VB         the same in Visual Basic (-lang VB): desktop apps, libraries, test and every item template
#
#   templates/test.sh [--nt-version 1.0.0-preview.2] [--source <feed>] [--quick] [--mobile] [--keep]
#
# --source adds a local feed (a WPF-NT package just packed: eng/WPF-NT/pack-sdk.sh writes artifacts/packages).
# --quick skips the theme matrix and the browser publish. Output: artifacts/template-tests (logs, generated projects).
set -euo pipefail
HERE=$(cd "$(dirname "$0")" && pwd)
ROOT=$(cd "$HERE/.." && pwd)
NT_VERSION=""
SOURCE=""
QUICK=0
MOBILE=0
KEEP=0
while [ $# -gt 0 ]; do
  case "$1" in
    --nt-version) NT_VERSION=$2; shift ;;
    --source) SOURCE=$(cd "$2" && pwd); shift ;;
    --quick) QUICK=1 ;;
    --mobile) MOBILE=1 ;;
    --keep) KEEP=1 ;;
    *) echo "unknown argument: $1" >&2; exit 2 ;;
  esac
  shift
done
export PATH="$HOME/.dotnet:$PATH" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
OUT="$ROOT/artifacts/template-tests"
rm -rf "$OUT"; mkdir -p "$OUT/packs" "$OUT/work"
HIVE="$OUT/hive"
WORK="$OUT/work"

pack_args=(-c Release -o "$OUT/packs")
# The generated projects reference the version under test (published packs default to float: *-*).
[ -n "$NT_VERSION" ] && pack_args+=("-p:NtVersion=$NT_VERSION" "-p:NtDefault=$NT_VERSION")
dotnet pack "$HERE/WPF-NT.Templates.csproj" "${pack_args[@]}" > "$OUT/pack.log" 2>&1 || { tail -20 "$OUT/pack.log"; exit 1; }
dotnet new install "$OUT"/packs/IceTeaGroup.WPF-NT.Templates.*.nupkg --debug:custom-hive "$HIVE" > "$OUT/install.log" 2>&1 || { cat "$OUT/install.log"; exit 1; }

# Restore from nuget.org (and the local feed, when given) only; never from the machine's other feeds.
{
  echo '<?xml version="1.0" encoding="utf-8"?>'
  echo '<configuration><packageSources><clear />'
  [ -n "$SOURCE" ] && echo "<add key=\"template-tests-local\" value=\"$SOURCE\" />"
  echo '<add key="nuget.org" value="https://api.nuget.org/v3/index.json" /></packageSources>'
  echo '<packageSourceMapping><clear /></packageSourceMapping><disabledPackageSources><clear /></disabledPackageSources></configuration>'
} > "$WORK/NuGet.config"
echo '<Project />' > "$WORK/Directory.Build.props"
echo '<Project />' > "$WORK/Directory.Build.targets"

failed=0
check() { # name command...
  local name=$1; shift
  if "$@" > "$OUT/$name.log" 2>&1; then echo "ok     $name"; else echo "FAILED $name (see $OUT/$name.log)"; failed=1; fi
}
new() { # dir template args...
  local dir=$1 template=$2; shift 2
  (cd "$WORK" && dotnet new "$template" -o "$dir" -n "$dir" --no-restore --debug:custom-hive "$HIVE" "$@")
}
build() { dotnet build "$WORK/$1" -nologo -v q -warnaserror; }
# The app starts on the headless platform and is still running after 8 s: no exception at startup.
runs() {
  local dll
  dll=$(find "$WORK/$1" -name "$1.dll" -path "*/bin/Debug/*" -not -path "*/ref/*" | head -1)
  set +e
  WPFNT_PLATFORM=Headless timeout 8 dotnet "$dll"
  local code=$?
  set -e
  [ $code = 124 ]
}
app() { # name args...: generate, build, run
  local name=$1; shift
  check "$name" bash -c "$(declare -f new build runs); WORK='$WORK' HIVE='$HIVE'; new $name wpf-nt $* && build $name && runs $name"
}

app HelloApp
app HelloSdk --reference sdk
app AppMarkup --ui markup --theme Bootstrap
app AppMcpAlways --mcp always --theme Dark
app AppMcpOff --mcp off --nt-version float
if [ $QUICK = 0 ]; then
  for theme in System Light Native Android iOS Breeze Neumorphic; do app "AppTheme_$theme" --theme "$theme"; done
  check AppBrowser bash -c "cd '$WORK' && dotnet new wpf-nt -o AppBrowser -n AppBrowser --browser --no-restore --debug:custom-hive '$HIVE' && dotnet build AppBrowser/AppBrowser/AppBrowser.csproj -nologo -v q -warnaserror && dotnet publish AppBrowser/AppBrowser.Browser -c Release -nologo -v q && find AppBrowser/AppBrowser.Browser/bin -path '*publish/wwwroot/index.html' | grep -q ."
fi
check AppMobileGenerated bash -c "cd '$WORK' && dotnet new wpf-nt -o AppMobile -n AppMobile --android --ios --no-restore --debug:custom-hive '$HIVE' && test -f AppMobile/AppMobile.Android/MainActivity.cs && test -f AppMobile/AppMobile.iOS/AppDelegate.cs && grep -q AppMobile.Android AppMobile/AppMobile.slnx && grep -q AppMobile.iOS AppMobile/AppMobile.slnx"
if [ $MOBILE = 1 ]; then
  check AppAndroid bash -c "cd '$WORK' && dotnet new wpf-nt -o AppAndroid -n AppAndroid --android --no-restore --debug:custom-hive '$HIVE' && dotnet build AppAndroid/AppAndroid.Android -nologo -v q"
fi

# The restore post-action restores the project files only, not the XAML or C# file the IDE opens (MSB4068 on a .xaml).
check RestoreAction bash -c "cd '$WORK' && for t in wpf-nt wpf-nt-usercontrollib; do out=\$(dotnet new \$t -o Restore\${t//-/} -n Restore\${t//-/} --debug:custom-hive '$HIVE' 2>&1); echo \"\$out\"; echo \"\$out\" | grep -q 'Restore succeeded' || exit 1; echo \"\$out\" | grep -q 'Post action failed' && exit 1; echo \"\$out\" | grep '^Restoring ' | grep -v 'proj:\$' && exit 1; done; true"
check Lib bash -c "$(declare -f new build); WORK='$WORK' HIVE='$HIVE'; new Lib wpf-nt-lib && build Lib"
check UserControlLib bash -c "$(declare -f new build); WORK='$WORK' HIVE='$HIVE'; new UserControlLib wpf-nt-usercontrollib && build UserControlLib"
check CustomControlLib bash -c "$(declare -f new build); WORK='$WORK' HIVE='$HIVE'; new CustomControlLib wpf-nt-customcontrollib && build CustomControlLib"
check LibrarySdk bash -c "$(declare -f new build); WORK='$WORK' HIVE='$HIVE'; new LibrarySdk wpf-nt-usercontrollib --reference sdk && build LibrarySdk"

# The UI test template against an app: MainWindow of the generated app, clicked headless.
check UITests bash -c "cd '$WORK' && dotnet new wpf-nt -o TestedApp -n TestedApp --no-restore --debug:custom-hive '$HIVE' \
  && dotnet new wpf-nt-test -o TestedApp.Tests -n TestedApp.Tests --app ../TestedApp/TestedApp.csproj --no-restore --debug:custom-hive '$HIVE' \
  && cat >> TestedApp.Tests/UITests.cs <<'CS'

public class MainWindowTests
{
    [Fact]
    public void MainWindowCountsClicks()
    {
        using var app = HeadlessApp.Start();
        var window = app.Show(new TestedApp.MainWindow());
        app.Click(\"ClickButton\");
        app.Click(\"ClickButton\");
        Assert.Equal(\"Clicked 2 times\", app.Find<TextBlock>(\"StatusText\").Text);
    }
}
CS
  dotnet test TestedApp.Tests -nologo -v q"

# Every item template in one app.
check Items bash -c "cd '$WORK' && dotnet new wpf-nt -o ItemsApp -n ItemsApp --no-restore --debug:custom-hive '$HIVE' && cd ItemsApp && dotnet restore -v q \
  && for t in window page usercontrol customcontrol resourcedictionary markupwindow pdfwindow; do dotnet new wpf-nt-\$t --debug:custom-hive '$HIVE' || exit 1; done \
  && dotnet new wpf-nt-window -n CustomerWindow --debug:custom-hive '$HIVE' \
  && grep -q 'namespace ItemsApp;' CustomerWindow.xaml.cs && grep -q 'x:Class=\"ItemsApp.CustomerWindow\"' CustomerWindow.xaml && grep -q IceTeaGroup.WPF-NT.PdfViewer ItemsApp.csproj \
  && dotnet build -nologo -v q -warnaserror"

# Visual Basic (-lang VB): desktop apps (no browser, Android or iOS head), libraries, UI tests and every item template.
vbapp() { # name args...: generate, build, run
  local name=$1; shift
  check "$name" bash -c "$(declare -f new build runs); WORK='$WORK' HIVE='$HIVE'; new $name wpf-nt -lang VB $* && build $name && runs $name"
}
vbapp VbApp
vbapp VbSdk --reference sdk
vbapp VbMarkup --ui markup --theme Bootstrap
vbapp VbMcpAlways --mcp always --theme Dark
vbapp VbMcpOff --mcp off
check VbLib bash -c "$(declare -f new build); WORK='$WORK' HIVE='$HIVE'; new VbLib wpf-nt-lib -lang VB && build VbLib"
check VbUserControlLib bash -c "$(declare -f new build); WORK='$WORK' HIVE='$HIVE'; new VbUserControlLib wpf-nt-usercontrollib -lang VB && build VbUserControlLib"
check VbCustomControlLib bash -c "$(declare -f new build); WORK='$WORK' HIVE='$HIVE'; new VbCustomControlLib wpf-nt-customcontrollib -lang VB && build VbCustomControlLib"
check VbUITests bash -c "cd '$WORK' && dotnet new wpf-nt -lang VB -o VbTestedApp -n VbTestedApp --no-restore --debug:custom-hive '$HIVE' \
  && dotnet new wpf-nt-test -lang VB -o VbTestedApp.Tests -n VbTestedApp.Tests --app ../VbTestedApp/VbTestedApp.vbproj --no-restore --debug:custom-hive '$HIVE' \
  && cat >> VbTestedApp.Tests/UITests.vb <<'VB'

Public Class MainWindowTests
    <Fact>
    Public Sub MainWindowCountsClicks()
        Using app = HeadlessApp.Start()
            app.Show(New VbTestedApp.MainWindow())
            app.Click(\"ClickButton\")
            app.Click(\"ClickButton\")
            Assert.Equal(\"Clicked 2 times\", app.Find(Of TextBlock)(\"StatusText\").Text)
        End Using
    End Sub
End Class
VB
  dotnet test VbTestedApp.Tests -nologo -v q"
check VbItems bash -c "cd '$WORK' && dotnet new wpf-nt -lang VB -o VbItemsApp -n VbItemsApp --no-restore --debug:custom-hive '$HIVE' && cd VbItemsApp && dotnet restore -v q \
  && for t in window page usercontrol customcontrol resourcedictionary markupwindow pdfwindow; do dotnet new wpf-nt-\$t -lang VB --debug:custom-hive '$HIVE' || exit 1; done \
  && dotnet new wpf-nt-window -lang VB -n CustomerWindow --debug:custom-hive '$HIVE' \
  && grep -q 'x:Class=\"CustomerWindow\"' CustomerWindow.xaml && test -f CustomerWindow.xaml.vb && grep -q IceTeaGroup.WPF-NT.PdfViewer VbItemsApp.vbproj \
  && dotnet build -nologo -v q -warnaserror"

[ $KEEP = 1 ] || rm -rf "$WORK"/*/bin "$WORK"/*/obj "$WORK"/*/*/bin "$WORK"/*/*/obj
[ $failed = 0 ] && echo "template tests: OK" || { echo "template tests: FAILED"; exit 1; }
