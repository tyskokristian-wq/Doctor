namespace PCDoctorPro.Infrastructure.Storage;

/// <summary>User data lives in %AppData% (roaming) — never next to the EXE in Program Files.</summary>
public static class AppPaths
{
    public static string AppDataRoot
    {
        get
        {
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PCDoctorPro");
            Directory.CreateDirectory(root);
            return root;
        }
    }

    public static string DatabasePath => Path.Combine(AppDataRoot, Core.Constants.AppConstants.DatabaseFileName);
    public static string SettingsPath => Path.Combine(AppDataRoot, Core.Constants.AppConstants.SettingsFileName);
    public static string LogDirectory => Path.Combine(AppDataRoot, "logs");
    public static string ReportsDirectory
    {
        get
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PCDoctorPro", "Reports");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }
    public static string TempDirectory
    {
        get
        {
            var dir = Path.Combine(Path.GetTempPath(), "PCDoctorPro");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }
}
