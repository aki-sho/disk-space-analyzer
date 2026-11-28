using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Automation;
using DiskSpaceAnalyzer.App;
using DiskSpaceAnalyzer.Core;

namespace DiskSpaceAnalyzer.Checks;

internal static class PackageChecks
{
    internal static void Run(string desktop, string run, string release)
    {
        string installed = Path.Combine(run, "installed"), portable = Path.Combine(run, "portable");
        string single = Directory.CreateDirectory(Path.Combine(run, "single")).FullName;
        string fixture = Path.Combine(run, "test files");
        Program.FileOfSize(fixture, "画像.png", 1024); Program.FileOfSize(fixture, "音声.wav", 4096);
        Program.FileOfSize(Path.Combine(fixture, "nested"), "work.txt", 880);
        string profile = Directory.CreateDirectory(Path.Combine(run, "profile")).FullName;
        string temp = Directory.CreateDirectory(Path.Combine(run, "temp")).FullName;
        var environment = new Dictionary<string, string>
        {
            ["LOCALAPPDATA"] = profile, ["TMP"] = temp, ["TEMP"] = temp,
            ["DOTNET_ROOT"] = Path.Combine(run, "empty-runtime"), ["DOTNET_ROOT_X64"] = Path.Combine(run, "empty-runtime"),
            ["DOTNET_MULTILEVEL_LOOKUP"] = "0", ["DOTNET_BUNDLE_EXTRACT_BASE_DIR"] = Path.Combine(run, "bundle")
        };
        var original = environment.Keys.ToDictionary(k => k, Environment.GetEnvironmentVariable);
        try
        {
            foreach (var entry in environment) Environment.SetEnvironmentVariable(entry.Key, entry.Value);
            var checksums = File.ReadAllLines(Path.Combine(release, "SHA256SUMS.txt"));
            var files = new[] { "DiskSpaceAnalyzer.exe", "DiskSpaceAnalyzer_Portable.zip", "DiskSpaceAnalyzer_Setup.exe" };
            Program.Require(checksums.Length == files.Length && files.All(file =>
            {
                using var stream = File.OpenRead(Path.Combine(release, file));
                var hash = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
                return checksums.Contains(hash + "  " + file);
            }), "SHA-256 manifest matches all three final artifacts");
            File.Copy(Path.Combine(release, files[0]), Path.Combine(single, files[0]));
            ZipFile.ExtractToDirectory(Path.Combine(release, files[1]), portable);
            string sevenZip = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "7-Zip", "7z.exe");
            var extract = new ProcessStartInfo(File.Exists(sevenZip) ? sevenZip : "7z.exe") { UseShellExecute = false, CreateNoWindow = true };
            foreach (var arg in new[] { "x", "-y", "-bso0", "-bsp0", "-o" + installed, Path.Combine(release, files[2]) }) extract.ArgumentList.Add(arg);
            using (var unzip = Process.Start(extract)!) { unzip.WaitForExit(); Program.Require(unzip.ExitCode == 0, "installer payload extracts successfully"); }
            Program.Require(Directory.GetFileSystemEntries(single).Length == 1, "standalone directory contains one executable");
            VerifyLaunch(desktop, installed, fixture, "インストーラー版", "6 KB");
            VerifyLaunch(desktop, portable, fixture, "ポータブル版", "6 KB");
            VerifyLaunch(desktop, single, fixture, "単体EXE版", "6 KB");
            string portableData = Path.Combine(portable, "UserData", "settings.json");
            string singleData = Path.Combine(single, "UserData", "settings.json");
            Program.Require(File.Exists(portableData) && File.Exists(singleData) && File.Exists(Path.Combine(profile, "DiskSpaceAnalyzer", "Installed", "settings.json"))
                && !Directory.Exists(Path.Combine(profile, "DiskSpaceAnalyzer", "SingleExe")), "packaged binaries write settings to their expected locations");
            var store = new SettingsStore("Portable", portable, profile); store.Value.BinaryUnits = true; store.Save();
            string moved = Path.Combine(run, "移動 後");
            Directory.Move(portable, moved);
            VerifyLaunch(desktop, moved, fixture, "ポータブル版", Display.Size(6000, true));
            var singleStore = new SettingsStore("SingleExe", single, profile);
            singleStore.Value.BinaryUnits = true; singleStore.Save();
            string movedSingle = Path.Combine(run, "単体版 移動後");
            Directory.Move(single, movedSingle);
            VerifyLaunch(desktop, movedSingle, fixture, "単体EXE版", Display.Size(6000, true));
            Program.Require(!Directory.Exists(Path.Combine(fixture, "UserData")) && !Directory.Exists(Path.Combine(profile, "DiskSpaceAnalyzer", "SingleExe")),
                "launching from another working directory creates no misplaced standalone settings");
        }
        finally { foreach (var entry in original) Environment.SetEnvironmentVariable(entry.Key, entry.Value); }
    }

    private static void VerifyLaunch(string desktop, string directory, string fixture, string expectedMode, string expectedSize)
    {
        var executable = Path.Combine(directory, "DiskSpaceAnalyzer.exe");
        var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>(), Desktop = desktop };
        var line = new StringBuilder($"\"{executable}\" \"{fixture}\"");
        if (!CreateProcessW(executable, line, IntPtr.Zero, IntPtr.Zero, false, 0x08000000, IntPtr.Zero, fixture, ref startup, out var info))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            using var child = Process.GetProcessById(info.Id);
            var timeout = Stopwatch.StartNew();
            IntPtr window = IntPtr.Zero;
            string mode = "", size = "", files = "";
            try
            {
                while (timeout.Elapsed.TotalSeconds < 35 && !child.HasExited)
                {
                    window = FindWindow(info.Id);
                    if (window != IntPtr.Zero)
                    {
                        try
                        {
                            var ui = AutomationElement.FromHandle(window);
                            mode = Read(ui, "StoreStatus"); size = Read(ui, "StatBytes"); files = Read(ui, "StatFiles");
                            if (mode == expectedMode && size == expectedSize && files == "3") break;
                        }
                        catch (ElementNotAvailableException) { }
                    }
                    Thread.Sleep(80);
                }
                Program.Require(window != IntPtr.Zero && mode == expectedMode && size == expectedSize && files == "3",
                    $"packaged scan {expectedMode}, {expectedSize}, 3 files (received '{mode}', '{size}', '{files}')");
                PostMessageW(window, 0x10, IntPtr.Zero, IntPtr.Zero);
                Program.Require(child.WaitForExit(8000) && GetExitCodeProcess(info.Process, out uint exitCode) && exitCode == 0, expectedMode + " closes normally");
            }
            finally { if (!child.HasExited) { child.Kill(); child.WaitForExit(5000); } }
        }
        finally { CloseHandle(info.Thread); CloseHandle(info.Process); }
    }
    private static string Read(AutomationElement window, string id)
    {
        var element = window.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id));
        return element?.Current.Name ?? "";
    }
    private static IntPtr FindWindow(int pid)
    {
        IntPtr found = IntPtr.Zero;
        EnumDesktopWindows(GetThreadDesktop(GetCurrentThreadId()), (hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out int owner);
            if (owner != pid || !IsWindowVisible(hwnd)) return true;
            var title = new StringBuilder(200); GetWindowTextW(hwnd, title, title.Capacity);
            if (title.ToString() != "Disk Space Analyzer") return true;
            found = hwnd; return false;
        }, IntPtr.Zero);
        return found;
    }
    private delegate bool EnumWindow(IntPtr window, IntPtr context);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        internal int Size;
        internal string? Reserved, Desktop, Title;
        internal int X, Y, Width, Height, XChars, YChars, Fill, Flags;
        internal short Show, ReservedCount;
        internal IntPtr ReservedData, Input, Output, Error;
    }
    [StructLayout(LayoutKind.Sequential)] private struct ProcessInfo { internal IntPtr Process, Thread; internal int Id, ThreadId; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern bool CreateProcessW(string executable, StringBuilder command, IntPtr processSecurity, IntPtr threadSecurity,
        bool inherit, int flags, IntPtr environment, string working, ref StartupInfo startup, out ProcessInfo info);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll")] private static extern bool GetExitCodeProcess(IntPtr handle, out uint exitCode);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern IntPtr GetThreadDesktop(uint id);
    [DllImport("user32.dll")] private static extern bool EnumDesktopWindows(IntPtr desktop, EnumWindow callback, IntPtr context);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int processId);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern int GetWindowTextW(IntPtr hwnd, StringBuilder title, int count);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool PostMessageW(IntPtr window, uint message, IntPtr wparam, IntPtr lparam);
}
