using Microsoft.Data.Sqlite;
using PCS.Installer.Models;
using PCS.Installer.Services.Release;
using Xunit;

namespace PCS.Installer.Tests.Services;

public sealed class UpgradeBackupServiceTests
{
    [Fact]
    public void CreateBackupAndRestore_RestoresApplicationFilesAndSqliteDatabase()
    {
        string root = Path.Combine(
            Path.GetTempPath(),
            "PCS-Installer-Upgrade-Tests",
            Guid.NewGuid().ToString("N"));
        string installPath = Path.Combine(root, "PCS");
        string backendPath = Path.Combine(installPath, "Backend");
        string frontendPath = Path.Combine(installPath, "Frontend");
        string launcherPath = Path.Combine(installPath, "Launcher");
        string configPath = Path.Combine(installPath, "Config");
        string databasePath = Path.Combine(installPath, "Database", "PCS.db");

        Directory.CreateDirectory(backendPath);
        Directory.CreateDirectory(frontendPath);
        Directory.CreateDirectory(launcherPath);
        Directory.CreateDirectory(configPath);
        Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);

        File.WriteAllText(Path.Combine(backendPath, "PCS.API.dll"), "old-api");
        File.WriteAllText(Path.Combine(frontendPath, "index.html"), "old-ui");
        File.WriteAllText(Path.Combine(launcherPath, "PCS.Launcher.exe"), "old-launcher");
        File.WriteAllText(Path.Combine(configPath, "appsettings.json"), "old-config");

        using (var database = new SqliteConnection($"Data Source={databasePath}"))
        {
            database.Open();
            using var command = database.CreateCommand();
            command.CommandText = "CREATE TABLE Probe (Id INTEGER PRIMARY KEY); INSERT INTO Probe DEFAULT VALUES;";
            command.ExecuteNonQuery();
        }

        var context = new InstallerContext
        {
            InstallPath = installPath,
            DatabaseType = DatabaseType.SQLite,
            DatabaseName = "PCS"
        };
        var service = new UpgradeBackupService();

        try
        {
            string backupRoot = service.CreateBackup(context);

            Assert.StartsWith(root, backupRoot, StringComparison.OrdinalIgnoreCase);
            Assert.False(backupRoot.StartsWith(
                installPath + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase));

            File.WriteAllText(Path.Combine(backendPath, "PCS.API.dll"), "new-api");
            Directory.Delete(frontendPath, recursive: true);
            File.Delete(Path.Combine(launcherPath, "PCS.Launcher.exe"));
            File.WriteAllText(Path.Combine(configPath, "appsettings.json"), "new-config");

            using (var database = new SqliteConnection($"Data Source={databasePath}"))
            {
                database.Open();
                using var command = database.CreateCommand();
                command.CommandText = "INSERT INTO Probe DEFAULT VALUES;";
                command.ExecuteNonQuery();
            }

            service.Restore(context, backupRoot);

            Assert.Equal("old-api", File.ReadAllText(Path.Combine(backendPath, "PCS.API.dll")));
            Assert.Equal("old-ui", File.ReadAllText(Path.Combine(frontendPath, "index.html")));
            Assert.Equal("old-launcher", File.ReadAllText(Path.Combine(launcherPath, "PCS.Launcher.exe")));
            Assert.Equal("old-config", File.ReadAllText(Path.Combine(configPath, "appsettings.json")));

            using (var restoredDatabase = new SqliteConnection($"Data Source={databasePath}"))
            {
                restoredDatabase.Open();
                using var countCommand = restoredDatabase.CreateCommand();
                countCommand.CommandText = "SELECT COUNT(*) FROM Probe;";
                Assert.Equal(1L, (long)countCommand.ExecuteScalar()!);
            }
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void CreateBackup_WhenDatabaseIsSqlServer_StopsBeforeCreatingSnapshot()
    {
        string root = Path.Combine(
            Path.GetTempPath(),
            "PCS-Installer-Upgrade-Tests",
            Guid.NewGuid().ToString("N"));

        var context = new InstallerContext
        {
            InstallPath = Path.Combine(root, "PCS"),
            DatabaseType = DatabaseType.SqlServer
        };

        try
        {
            Assert.Throws<NotSupportedException>(
                () => new UpgradeBackupService().CreateBackup(context));

            Assert.False(Directory.Exists(root));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }
}
