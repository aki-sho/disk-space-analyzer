using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace DiskSpaceAnalyzer.App;

public sealed record Preferences
{
    public bool BinaryUnits { get; set; }
    public int RankLimit { get; set; } = 100;
    public bool ShowExtension { get; set; } = true;
    public bool ShowModified { get; set; } = true;
    public bool ShowFiles { get; set; }
    public double Width { get; set; } = 1240;
    public double Height { get; set; } = 800;
    public double? Left { get; set; }
    public double? Top { get; set; }
    public bool Maximized { get; set; }
}

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions SettingsJson = new() { WriteIndented = true };
    private Preferences _baseline = new();
    public string Mode { get; }
    public string Root { get; }
    public string? Notice { get; private set; }
    public Preferences Value { get; private set; } = new();
    public bool CanSave { get; private set; } = true;

    public SettingsStore(string mode, string executableDirectory, string localAppData)
    {
        Mode = mode;
        Root = mode switch
        {
            "Portable" or "SingleExe" => Path.Combine(executableDirectory, "UserData"),
            "Installed" or "Store" => Path.Combine(localAppData, "DiskSpaceAnalyzer", "Installed"),
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
        try
        {
            Directory.CreateDirectory(Root);
            Value = ReadPreferences(Path.Combine(Root, "settings.json"));
            string probe = Path.Combine(Root, Guid.NewGuid().ToString("N") + ".tmp");
            using var test = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch (JsonException)
        {
            Notice = "設定ファイルを読み取れませんでした。今回は初期設定で起動しました。";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            CanSave = false;
            Notice = "設定の保存先を利用できないため、一時利用モードで起動しています。";
        }
        _baseline = Value with { };
    }

    public static SettingsStore Current()
    {
        var mode = typeof(SettingsStore).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(a => a.Key == "DeploymentMode").Value!;
        var local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (string.IsNullOrWhiteSpace(local) || !Path.IsPathFullyQualified(local))
            local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return new(mode, Path.GetDirectoryName(Environment.ProcessPath!)!, local);
    }

    public void Save()
    {
        if (!CanSave || Value == _baseline) return;
        string path = Path.Combine(Root, "settings.json");
        string temp = Path.Combine(Root, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            // Keep the lock file in place so it also coordinates saves from different Windows sessions.
            using var saveLock = OpenSaveLock(Path.Combine(Root, "settings.lock"));
            Preferences latest;
            try { latest = ReadPreferences(path); }
            catch (JsonException) { latest = _baseline; }
            var merged = latest with
            {
                BinaryUnits = Value.BinaryUnits != _baseline.BinaryUnits ? Value.BinaryUnits : latest.BinaryUnits,
                RankLimit = Value.RankLimit != _baseline.RankLimit ? Value.RankLimit : latest.RankLimit,
                ShowExtension = Value.ShowExtension != _baseline.ShowExtension ? Value.ShowExtension : latest.ShowExtension,
                ShowModified = Value.ShowModified != _baseline.ShowModified ? Value.ShowModified : latest.ShowModified,
                ShowFiles = Value.ShowFiles != _baseline.ShowFiles ? Value.ShowFiles : latest.ShowFiles,
                Width = Value.Width != _baseline.Width ? Value.Width : latest.Width,
                Height = Value.Height != _baseline.Height ? Value.Height : latest.Height,
                Left = Value.Left != _baseline.Left ? Value.Left : latest.Left,
                Top = Value.Top != _baseline.Top ? Value.Top : latest.Top,
                Maximized = Value.Maximized != _baseline.Maximized ? Value.Maximized : latest.Maximized
            };
            File.WriteAllText(temp, JsonSerializer.Serialize(merged, SettingsJson));
            File.Move(temp, path, true);
            Value = merged;
            _baseline = merged with { };
            Notice = null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            CanSave = e is IOException && (e.HResult & 0xffff) == 32;
            Notice = "設定を保存できませんでした。今回の変更は終了時まで有効です。";
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private static Preferences ReadPreferences(string path)
    {
        Preferences preferences = new();
        if (File.Exists(path))
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            preferences = JsonSerializer.Deserialize<Preferences>(file) ?? new();
        }
        if (preferences.RankLimit is not (50 or 100 or 250 or 500)) preferences.RankLimit = 100;
        return preferences;
    }

    private static FileStream OpenSaveLock(string path)
    {
        var time = Stopwatch.StartNew();
        while (true)
        {
            try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException e) when ((e.HResult & 0xffff) == 32 && time.ElapsedMilliseconds < 500)
            {
                Thread.Sleep(25);
            }
        }
    }
}

internal static class ShellActions
{
    public static void Open(string path) => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    public static void Reveal(string path)
    {
        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        var start = new ProcessStartInfo(explorer) { UseShellExecute = false };
        if (Directory.Exists(path)) start.ArgumentList.Add(path);
        else start.Arguments = "/select,\"" + path + "\"";
        Process.Start(start);
    }

    public static void Properties(string path, IntPtr owner)
    {
        var request = new ShellExecuteInfo
        {
            Size = Marshal.SizeOf<ShellExecuteInfo>(), Mask = 0x0000000c, Window = owner,
            Verb = "properties", File = path, Show = 1
        };
        if (!ShellExecuteExW(ref request)) throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellExecuteInfo
    {
        internal int Size;
        internal uint Mask;
        internal IntPtr Window;
        internal string? Verb, File, Parameters, Directory;
        internal int Show;
        internal IntPtr Instance, IdList;
        internal string? Class;
        internal IntPtr ClassKey;
        internal uint HotKey;
        internal IntPtr Icon, Process;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern bool ShellExecuteExW(ref ShellExecuteInfo info);
}
