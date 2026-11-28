using System.ComponentModel;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;

namespace DiskSpaceAnalyzer.Checks;

// Test windows belong to this noninteractive desktop for their entire lifetime.
internal static class PrivateDesktop
{
    internal static void Run(Action<string> action)
    {
        string name = "DiskSpaceAnalyzer-QA-" + Guid.NewGuid().ToString("N");
        IntPtr desktop = CreateDesktopW(name, null, IntPtr.Zero, 0, 0x1ff, IntPtr.Zero);
        if (desktop == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        Exception? failure = null;
        try
        {
            var thread = new Thread(() =>
            {
                try
                {
                    if (!SetThreadDesktop(desktop)) throw new Win32Exception(Marshal.GetLastWin32Error());
                    action(name);
                }
                catch (Exception e) { failure = e; }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start(); thread.Join();
            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
        }
        finally { CloseDesktop(desktop); }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern IntPtr CreateDesktopW(string name, string? device, IntPtr mode, int flags, int access, IntPtr security);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetThreadDesktop(IntPtr desktop);
    [DllImport("user32.dll")] private static extern bool CloseDesktop(IntPtr desktop);
}
