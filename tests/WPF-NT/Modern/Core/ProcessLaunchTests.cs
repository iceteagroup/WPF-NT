// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using WpfNt.Win32Compat;

namespace WpfNt.Modern.Tests;

/// <summary>
/// Windows .NET executables started with Process.Start (docs/COMPATIBILITY.md, "Windows .NET executables"): which files
/// count as one, the command that replaces them, and the libSystem.Native forwarders of libwpfnt_win32compat called as
/// System.Diagnostics.Process calls them. The whole path through a Windows-built apphost is
/// tests/WPF-NT/Apps/ProcessLaunchProbe.
/// </summary>
public sealed unsafe class ProcessLaunchTests : ModernTest
{
    private static string NewDirectory()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"wpfnt-process-launch-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }

    /// <summary>A minimal PE file: DOS header (MZ, e_lfanew = 0x80) and the PE signature.</summary>
    private static void WritePortableExecutable(string path)
    {
        byte[] bytes = new byte[0x100];
        bytes[0] = (byte)'M';
        bytes[1] = (byte)'Z';
        BitConverter.GetBytes(0x80).CopyTo(bytes, 60);
        "PE\0\0"u8.CopyTo(bytes.AsSpan(0x80));
        File.WriteAllBytes(path, bytes);
    }

    private const string FrameworkDependent = """{ "runtimeOptions": { "tfm": "net8.0", "framework": { "name": "Microsoft.NETCore.App", "version": "8.0.0" } } }""";

    [Test]
    public void WindowsDotNetExecutable_IsAPortableExecutableNextToItsAssemblyAndRuntimeConfig()
    {
        string directory = NewDirectory();
        try
        {
            string exe = Path.Combine(directory, "Query.Host.exe");
            WritePortableExecutable(exe);
            True(!ProcessLaunch.IsWindowsDotNetExecutable(exe, out _), "no Query.Host.dll yet");
            File.WriteAllBytes(Path.Combine(directory, "Query.Host.dll"), [0x4D, 0x5A]);
            True(!ProcessLaunch.IsWindowsDotNetExecutable(exe, out _), "no runtimeconfig yet");
            File.WriteAllText(Path.Combine(directory, "Query.Host.runtimeconfig.json"), FrameworkDependent);
            True(ProcessLaunch.IsWindowsDotNetExecutable(exe, out string assembly));
            Equal(Path.Combine(directory, "Query.Host.dll"), assembly);

            // Several frameworks (a WPF application) count too.
            File.WriteAllText(Path.Combine(directory, "Query.Host.runtimeconfig.json"),
                """{ "runtimeOptions": { "frameworks": [ { "name": "Microsoft.NETCore.App", "version": "8.0.0" }, { "name": "Microsoft.WindowsDesktop.App", "version": "8.0.0" } ] } }""");
            True(ProcessLaunch.IsWindowsDotNetExecutable(exe, out _), "frameworks");

            // A self-contained application carries a Windows runtime: not started with dotnet.
            File.WriteAllText(Path.Combine(directory, "Query.Host.runtimeconfig.json"),
                """{ "runtimeOptions": { "includedFrameworks": [ { "name": "Microsoft.NETCore.App", "version": "8.0.0" } ] } }""");
            True(!ProcessLaunch.IsWindowsDotNetExecutable(exe, out _), "self-contained");

            // Not a PE file: a text file starting with MZ, an ELF file, a missing file.
            File.WriteAllText(Path.Combine(directory, "Query.Host.runtimeconfig.json"), FrameworkDependent);
            File.WriteAllText(exe, "MZ, but no program" + new string(' ', 100));
            True(!ProcessLaunch.IsPortableExecutable(exe), "text");
            File.WriteAllBytes(exe, [0x7F, (byte)'E', (byte)'L', (byte)'F', .. new byte[100]]);
            True(!ProcessLaunch.IsWindowsDotNetExecutable(exe, out _), "ELF");
            True(!ProcessLaunch.IsWindowsDotNetExecutable(Path.Combine(directory, "Missing.exe"), out _), "missing");

            // Without the .exe extension: Name next to Name.dll.
            string bare = Path.Combine(directory, "Query.Host");
            WritePortableExecutable(bare);
            True(ProcessLaunch.IsWindowsDotNetExecutable(bare, out assembly), "no extension");
            Equal(Path.Combine(directory, "Query.Host.dll"), assembly);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void Command_IsDotNetExecWithTheArgumentsAfterArgv0()
    {
        string[] command = ProcessLaunch.Command("/usr/share/dotnet/dotnet", "/q/Host.dll", ["/q/Host.exe", "a b", "--x"]);
        Equal(5, command.Length);
        Equal("/usr/share/dotnet/dotnet", command[0]);
        Equal("exec", command[1]);
        Equal("/q/Host.dll", command[2]);
        Equal("a b", command[3]);
        Equal("--x", command[4]);
    }

    [Test]
    public void DotNetHost_IsTheRunningInstallations()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string? host = ProcessLaunch.DotNetHost();
        True(host is not null, "a dotnet host");
        True(File.Exists(host), host!);
        Equal("dotnet", Path.GetFileName(host));
    }

    [Test]
    public void ProcessAssembly_ImportsOnlyForwardedFunctions()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        True(NativeLayer.TryLoad(), $"{NativeLayer.FileName} next to WpfNt.Win32Compat.dll");

        // The running .NET's System.Diagnostics.Process: every libSystem.Native import is forwarded, and
        // SystemNative_ForkAndExecProcess starts with the file name and the argument vector, as ProcessLaunch needs. A
        // later .NET that changes either fails here (the layer then leaves Process alone at run time, and says so).
        string? problem = ProcessLaunch.CheckImports(typeof(Process).Assembly, out List<string> imports);
        Equal<string?>(null, problem);
        True(imports.Contains("SystemNative_ForkAndExecProcess"));
        True(imports.Count > 10, $"{imports.Count} imports");

        // The forwarded names are exports of the runtime's libSystem.Native.
        string real = Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, OperatingSystem.IsMacOS() ? "libSystem.Native.dylib" : "libSystem.Native.so");
        IntPtr handle = NativeLibrary.Load(real);
        foreach (string import in imports)
        {
            True(NativeLibrary.TryGetExport(handle, import, out _), import);
            True(NativeLibrary.TryGetExport(NativeLayer.Handle, import, out _), $"libwpfnt_win32compat exports {import}");
        }
    }

    // Shapes of SystemNative_ForkAndExecProcess: .NET 8 to 10 (16 parameters), .NET 11 (18, others after the first
    // four), and ones the layer must refuse.
    private static class Shapes
    {
        internal static int Net10(byte* filename, byte** argv, byte** envp, byte* cwd, int redirectStdin, int redirectStdout, int redirectStderr,
            int setCredentials, uint userId, uint groupId, uint* groups, int groupsLength, out int childPid, out int stdinFd, out int stdoutFd, out int stderrFd) =>
            throw new NotSupportedException();

        internal static int Net11(byte* filename, byte** argv, byte** envp, byte* cwd, int setCredentials, uint userId, uint groupId, uint* groups,
            int groupsLength, int* childPid, int stdinFd, int stdoutFd, int stderrFd, int* inheritedFds, int inheritedFdCount, int a, int b, int c) =>
            throw new NotSupportedException();

        internal static int ByString(string filename, byte** argv, SafeHandle handle) => throw new NotSupportedException();

        internal static long ReturnsLong(byte* filename, byte** argv) => throw new NotSupportedException();

        internal static int ArgumentsFirst(byte** argv, byte* filename) => throw new NotSupportedException();

        internal static int NoArguments(byte* filename, byte* cwd) => throw new NotSupportedException();

        internal static int WithDouble(byte* filename, byte** argv, double timeout) => throw new NotSupportedException();

        internal static int WithStructure(byte* filename, byte** argv, Guid id) => throw new NotSupportedException();

        internal static int TooMany(byte* filename, byte** argv, int a2, int a3, int a4, int a5, int a6, int a7, int a8, int a9, int a10, int a11, int a12,
            int a13, int a14, int a15, int a16, int a17, int a18, int a19, int a20, int a21, int a22, int a23, int a24) =>
            throw new NotSupportedException();
    }

    [Test]
    public void ForkAndExec_IsReplacedWhateverFollowsTheFileNameAndTheArguments()
    {
        static string? Problem(string name) =>
            ProcessLaunch.ForkAndExecProblem(typeof(Shapes).GetMethod(name, System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!);

        // The parameters after the file name and the argument vector are passed on untouched, so their number and
        // meaning may change between .NET versions (.NET 11 changed them).
        Equal<string?>(null, Problem(nameof(Shapes.Net10)));
        Equal<string?>(null, Problem(nameof(Shapes.Net11)));
        Equal<string?>(null, Problem(nameof(Shapes.ByString)));

        True(Problem(nameof(Shapes.ReturnsLong))!.Contains("not int", StringComparison.Ordinal), Problem(nameof(Shapes.ReturnsLong))!);
        True(Problem(nameof(Shapes.ArgumentsFirst))!.Contains("file name", StringComparison.Ordinal), Problem(nameof(Shapes.ArgumentsFirst))!);
        True(Problem(nameof(Shapes.NoArguments))!.Contains("argument vector", StringComparison.Ordinal), Problem(nameof(Shapes.NoArguments))!);
        True(Problem(nameof(Shapes.WithDouble))!.Contains("Double", StringComparison.Ordinal), Problem(nameof(Shapes.WithDouble))!);
        True(Problem(nameof(Shapes.WithStructure))!.Contains("Guid", StringComparison.Ordinal), Problem(nameof(Shapes.WithStructure))!);
        True(Problem(nameof(Shapes.TooMany))!.Contains("25 parameters", StringComparison.Ordinal), Problem(nameof(Shapes.TooMany))!);
    }

    [Test]
    public void Forwarders_CallTheRealFunctions_ForkAndExecWithSixteenArguments()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        True(NativeLayer.TryLoad());
        True(ProcessLaunch.Prepare(typeof(Process).Assembly), $"forwarding table filled ({ProcessLaunch.Status})");
        True(ProcessLaunch.Status!.StartsWith("started with ", StringComparison.Ordinal), ProcessLaunch.Status);
        Equal<object?>(ProcessLaunch.Status, AppContext.GetData(ProcessLaunch.StatusData));

        // A forwarded function without arguments, and one with arguments.
        var getPid = (delegate* unmanaged<int>)NativeLibrary.GetExport(NativeLayer.Handle, "SystemNative_GetPid");
        Equal(Environment.ProcessId, getPid());

        // SystemNative_ForkAndExecProcess through the jump stub and ProcessLaunch (.NET 10's 16 arguments, half of them
        // on the stack; ProcessLaunch passes on 24 slots, whatever they are): /bin/sh -c "echo forwarded; exit 5" with
        // stdout redirected. (The tests run on .NET 10; tests/WPF-NT/Apps/ProcessLaunchProbe runs on the newest .NET.)
        var forkAndExec = (delegate* unmanaged<byte*, byte**, byte**, byte*, int, int, int, int, uint, uint, uint*, int, int*, int*, int*, int*, int>)
            NativeLibrary.GetExport(NativeLayer.Handle, "SystemNative_ForkAndExecProcess");
        var waitPid = (delegate* unmanaged<int, int*, int>)NativeLibrary.GetExport(NativeLayer.Handle, "SystemNative_WaitPidExitedNoHang");
        var read = (delegate* unmanaged<IntPtr, byte*, int, int>)NativeLibrary.GetExport(NativeLayer.Handle, "SystemNative_Read");
        var close = (delegate* unmanaged<IntPtr, int>)NativeLibrary.GetExport(NativeLayer.Handle, "SystemNative_Close");

        byte[] sh = Encoding.UTF8.GetBytes("/bin/sh\0");
        byte[] c = Encoding.UTF8.GetBytes("-c\0");
        byte[] script = Encoding.UTF8.GetBytes("echo forwarded; exit 5\0");
        byte[] cwd = Encoding.UTF8.GetBytes(Path.GetTempPath() + "\0");
        int pid = 0, stdin = -1, stdout = -1, stderr = -1;
        fixed (byte* pSh = sh, pC = c, pScript = script, pCwd = cwd)
        {
            byte** argv = stackalloc byte*[] { pSh, pC, pScript, null };
            byte** envp = stackalloc byte*[] { null };
            int result = forkAndExec(pSh, argv, envp, pCwd, 0, 1, 0, 0, 0, 0, null, 0, &pid, &stdin, &stdout, &stderr);
            Equal(0, result);
        }

        True(pid > 0, $"pid {pid}");
        True(stdout >= 0, $"stdout {stdout}");
        byte[] buffer = new byte[64];
        int total = 0;
        fixed (byte* p = buffer)
        {
            for (int n; (n = read(stdout, p + total, buffer.Length - total)) > 0;)
            {
                total += n;
            }
        }

        close(stdout);
        Equal("forwarded\n", Encoding.UTF8.GetString(buffer, 0, total));

        int exitCode = -1;
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (waitPid(pid, &exitCode) == 0 && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(10);
        }

        Equal(5, exitCode);
    }

    [Test]
    public void DacPinning_LoadsTheRuntimesDacToStay()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        // In-process ClrMD (docs/COMPATIBILITY.md): the DAC of the running runtime exists and is loaded with
        // RTLD_NODELETE.
        True(File.Exists(DacPinning.DacPath), DacPinning.DacPath);
        True(DacPinning.Pin());
    }

    [Test]
    public void DacFaults_HandlerStandsInFrontOfTheRuntimesAndPassesItsFaultsOn()
    {
        // In-process ClrMD (docs/COMPATIBILITY.md): the SIGSEGV handler that turns faults in the DAC into failed calls
        // installs on Linux, and every other fault still reaches the runtime: a null reference in managed code (a
        // SIGSEGV too) is a NullReferenceException, also from other threads. The recovery itself needs a DAC that reads
        // a running process: tests/WPF-NT/Apps/ClrMdProbe.
        if (!OperatingSystem.IsLinux() || RuntimeInformation.ProcessArchitecture is not (Architecture.X64 or Architecture.Arm64))
        {
            True(!DacFaults.Install());
            return;
        }

        if (Environment.GetEnvironmentVariable("WPFNT_WIN32COMPAT_DAC_FAULTS") == "0")
        {
            throw new TestSkippedException("WPFNT_WIN32COMPAT_DAC_FAULTS=0 turns the handler off");
        }

        True(NativeLayer.TryLoad(), $"{NativeLayer.FileName} next to WpfNt.Win32Compat.dll");
        True(DacFaults.Install(), DacFaults.Status ?? "no status");
        Equal("turned into failed calls", DacFaults.Status);
        Equal("turned into failed calls", AppContext.GetData(DacFaults.StatusData) as string);
        True(AppContext.GetData(DacFaults.RecoveredData) is Func<long>);

        int caught = 0;
        var threads = new List<Thread>();
        for (int t = 0; t < 4; t++)
        {
            var thread = new Thread(() =>
            {
                for (int i = 0; i < 500; i++)
                {
                    try
                    {
                        ReadThroughNull(null);
                    }
                    catch (NullReferenceException)
                    {
                        Interlocked.Increment(ref caught);
                    }
                }
            });
            thread.Start();
            threads.Add(thread);
        }

        foreach (Thread thread in threads)
        {
            thread.Join();
        }

        Equal(2000, caught);
        Equal(0L, DacFaults.Recovered);
        Equal(0L, DacFaults.NotRecovered);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static int ReadThroughNull(int[]? array) => array!.Length;
}
