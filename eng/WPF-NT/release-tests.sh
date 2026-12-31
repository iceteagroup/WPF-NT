# The release tests of WPF-NT, run by test-release.sh: the modern-control tests and the Windows Forms interop tests,
# against a WPF-NT built from this source (docs/PACKAGING.md). The Android code only has to compile.
PREBUILT="$PWD/artifacts/prebuilt-tests"

# The Android code of the packages has to compile: no test runs it, and no other build here has it. Needs the android
# workload and a JDK; without ANDROID_HOME the Android SDK (about 500 MB) is downloaded once into artifacts/android-sdk.
android_sdk="${ANDROID_HOME:-${ANDROID_SDK_ROOT:-$PWD/artifacts/android-sdk}}"
android_build() { dotnet build "$1" -c Release -nologo -v:q "-p:AndroidSdkDirectory=$android_sdk" "${@:2}"; }
android_sdk_install() {
	mkdir -p "$android_sdk"
	# The installer needs USER, which containers may not have.
	USER="${USER:-$(id -un)}" android_build src/Microsoft.DotNet.Wpf/src/WpfNt.Platform.Android -t:InstallAndroidDependencies -p:AcceptAndroidSDKLicenses=True "-p:WpfNtPrebuilt=$PREBUILT"
}
if ! grep -q '^android ' <<< "$(dotnet workload list)"; then
	echo 'The Android code is compiled too: run "dotnet workload install android" first.' >&2; exit 1
fi

step prebuilt env WPFNT_PLATFORM=x64 eng/WPF-NT/make-prebuilt.sh "$PREBUILT"
[ -d "$android_sdk/platforms" ] || step android-sdk android_sdk_install
step android-platform android_build src/Microsoft.DotNet.Wpf/src/WpfNt.Platform.Android "-p:WpfNtPrebuilt=$PREBUILT"
step android-ai android_build src/Microsoft.DotNet.Wpf/src/WpfNt.AI -p:NtAIAndroid=true "-p:WpfNtPrebuilt=$PREBUILT"
for t in Modern Interop; do
	step "build-$t" dotnet build "tests/WPF-NT/$t" -c Release -p:Platform=x64 "-p:WpfNtPrebuilt=$PREBUILT" -clp:ErrorsOnly
done

# These test programs end with "<n>/<n> passed in <n>s (<n> skipped)" and exit with the number of failures.
run() {
	local log="$LOGS/$1.log" counts
	if ! env -u WPFNT_PLATFORM dotnet "artifacts/bin/WpfNt.$1.Tests/x64/Release/net10.0/WpfNt.$1.Tests.dll" > "$log" 2>&1; then
		echo "$1 FAILED: $log" >&2; grep '^FAIL' "$log" | head -20 >&2; return 1
	fi
	counts=$(sed -nE 's/^([0-9]+)\/\1 passed in [0-9.]+s( \(([0-9]+) skipped\))?$/\1 \3/p' "$log" | tail -1)
	result "$1" $counts
}
failed=
run Modern || failed=1
run Interop || failed=1
[ -z "$failed" ]
