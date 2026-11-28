using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace DiskSpaceAnalyzer.App;

public sealed class Preferences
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
            "Installed" => Path.Combine(localAppData, "DiskSpaceAnalyzer", mode),
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
        try
        {
            Directory.CreateDirectory(Root);
            var path = Path.Combine(Root, "settings.json");
            if (File.Exists(path))
                Value = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(path)) ?? new();
            if (Value.RankLimit is not (50 or 100 or 250 or 500)) Value.RankLimit = 100;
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
        if (!CanSave) return;
        string temp = Path.Combine(Root, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(Value, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, Path.Combine(Root, "settings.json"), true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            CanSave = false;
            Notice = "設定を保存できませんでした。今回の変更は終了時まで有効です。";
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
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
