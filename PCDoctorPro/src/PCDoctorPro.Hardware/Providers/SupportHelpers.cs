using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Extensions.Logging;
using PCDoctorPro.Hardware.Wmi;

namespace PCDoctorPro.Hardware.Providers;

public static class AdminHelper
{
    public static bool IsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }
}

public static class AppVersionHelper
{
    public static string Version
        => Assembly.GetEntryAssembly()?.GetName().Version?.ToString() ?? "1.0.0";
}

public static class FirmwareHelper
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFirmwareEnvironmentVariableW(string name, string guid, IntPtr buffer, int size);

    public static bool? IsUefi()
    {
        try
        {
            // {00000000-0000-0000-0000-000000000000} with empty name fails differently on UEFI vs Legacy.
            GetFirmwareEnvironmentVariableW("", "{00000000-0000-0000-0000-000000000000}", IntPtr.Zero, 0);
            var err = Marshal.GetLastWin32Error();
            // ERROR_INVALID_FUNCTION (1) => Legacy BIOS; ERROR_ENVVAR_NOT_FOUND (203) => UEFI.
            if (err == 1) return false;
            if (err == 203) return true;
            return null;
        }
        catch { return null; }
    }
}

public static class SecureBootHelper
{
    public static bool? Query(ILogger? log)
    {
        try
        {
            var rows = WmiHelper.Query("SELECT SecureBoot FROM Win32_ComputerSystem", log: log);
            // Win32_ComputerSystem has no SecureBoot on all builds; use UEFI variable as fallback.
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State");
            if (key?.GetValue("UEFISecureBootEnabled") is int v) return v != 0;
            return null;
        }
        catch (Exception ex) { log?.LogDebug(ex, "SecureBoot query failed"); return null; }
    }
}

public static class TpmHelper
{
    public static string? Query(ILogger? log)
    {
        try
        {
            var rows = WmiHelper.Query("SELECT SpecVersion, IsActivated_InitialValue, IsEnabled_InitialValue FROM Win32_Tpm", @"\\.\root\cimv2\Security\MicrosoftTpm", log);
            var row = rows.FirstOrDefault();
            if (row is null) return "Not detected";
            var spec = WmiHelper.GetString(row, "SpecVersion");
            var enabled = WmiHelper.GetBool(row, "IsEnabled_InitialValue");
            var active = WmiHelper.GetBool(row, "IsActivated_InitialValue");
            return $"Present{(string.IsNullOrEmpty(spec) ? "" : $" ({spec})")}, enabled: {enabled}, activated: {active}";
        }
        catch (Exception ex) { log?.LogDebug(ex, "TPM query failed"); return "Unknown"; }
    }
}

public static class NativeMemoryStatus
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    public static void Get(out ulong total, out ulong avail)
    {
        total = 0; avail = 0;
        try
        {
            var st = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (GlobalMemoryStatusEx(ref st)) { total = st.ullTotalPhys; avail = st.ullAvailPhys; }
        }
        catch { /* Best-effort cleanup path: must never throw. */ }
    }
}

/// <summary>Small local database of documented TjMax values (verified entries only).</summary>
public static class TjMaxDatabase
{
    public sealed record Entry(string Match, double LimitC, string Note);

    private static readonly Entry[] Entries =
    [
        new("i9-13900K", 100, "Intel documented TJunction 100C"),
        new("i9-13900KF", 100, "Intel documented TJunction 100C"),
        new("i7-13700K", 100, "Intel documented TJunction 100C"),
        new("i5-13600K", 100, "Intel documented TJunction 100C"),
        new("i9-12900K", 100, "Intel documented TJunction 100C"),
        new("i7-12700K", 100, "Intel documented TJunction 100C"),
        new("i5-12600K", 100, "Intel documented TJunction 100C"),
        new("i9-14900K", 100, "Intel documented TJunction 100C"),
        new("Ryzen 9 7950X", 95, "AMD documented TjMax 95C"),
        new("Ryzen 9 7900X", 95, "AMD documented TjMax 95C"),
        new("Ryzen 7 7700X", 95, "AMD documented TjMax 95C"),
        new("Ryzen 5 7600X", 95, "AMD documented TjMax 95C"),
        new("Ryzen 9 5950X", 90, "AMD documented TjMax 90C"),
        new("Ryzen 9 5900X", 90, "AMD documented TjMax 90C"),
        new("Ryzen 7 5800X", 90, "AMD documented TjMax 90C"),
        new("Ryzen 5 5600X", 95, "AMD documented TjMax 95C"),
    ];

    public static Entry? Lookup(string cpuName)
    {
        if (string.IsNullOrWhiteSpace(cpuName)) return null;
        return Entries.FirstOrDefault(e => cpuName.Contains(e.Match, StringComparison.OrdinalIgnoreCase));
    }
}
