using Microsoft.Data.Sqlite;
using System.Text.Json;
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
        string connectionString = $"Data Source={databasePath}";
        string oldAppSettings = JsonSerializer.Serialize(new
        {
            Database = new { Provider = "Sqlite" },
            ConnectionStrings = new { DefaultConnection = connectionString },
            Marker = "old-config"
        });
        File.WriteAllText(Path.Combine(backendPath, "appsettings.json"), oldAppSettings);
        File.WriteAllText(Path.Combine(configPath, "pcs.config.json"), JsonSerializer.Serialize(new
        {
            ConnectionString = connectionString,
            Provider = "Sqlite",
            Installation = new { Product = "PCS" }
        }));

        using (var database = new SqliteConnection($"Data Source={databasePath};Pooling=False"))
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
            File.WriteAllText(Path.Combine(backendPath, "appsettings.json"), "new-config");

            using (var database = new SqliteConnection($"Data Source={databasePath};Pooling=False"))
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
            Assert.Equal(oldAppSettings, File.ReadAllText(Path.Combine(backendPath, "appsettings.json")));

            using (var restoredDatabase = new SqliteConnection($"Data Source={databasePath};Pooling=False"))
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

    [Fact]
    public void CreateBackup_WhenSelectedDatabaseDiffersFromInstalledConfiguration_StopsBeforeSnapshot()
    {
        string root = Path.Combine(
            Path.GetTempPath(),
            "PCS-Installer-Upgrade-Tests",
            Guid.NewGuid().ToString("N"));
        string installPath = Path.Combine(root, "PCS");
        string backendPath = Path.Combine(installPath, "Backend");
        string configPath = Path.Combine(installPath, "Config");
        string launcherPath = Path.Combine(installPath, "Launcher");
        string installedDatabasePath = Path.Combine(installPath, "Database", "PCS.db");
        string selectedDatabasePath = Path.Combine(installPath, "Database", "Other.db");

        Directory.CreateDirectory(backendPath);
        Directory.CreateDirectory(configPath);
        Directory.CreateDirectory(launcherPath);
        Directory.CreateDirectory(Path.GetDirectoryName(installedDatabasePath)!);
        File.WriteAllText(Path.Combine(launcherPath, "PCS.Launcher.exe"), "launcher");

        using (var installedDatabase = new SqliteConnection($"Data Source={installedDatabasePath};Pooling=False"))
        {
            installedDatabase.Open();
        }

        using (var selectedDatabase = new SqliteConnection($"Data Source={selectedDatabasePath};Pooling=False"))
        {
            selectedDatabase.Open();
        }

        string installedConnection = $"Data Source={installedDatabasePath}";
        File.WriteAllText(
            Path.Combine(configPath, "pcs.config.json"),
            JsonSerializer.Serialize(new
            {
                ConnectionString = installedConnection,
                Provider = "Sqlite",
                Installation = new { Product = "PCS" }
            }));
        File.WriteAllText(
            Path.Combine(backendPath, "appsettings.json"),
            JsonSerializer.Serialize(new
            {
                Database = new { Provider = "Sqlite" },
                ConnectionStrings = new { DefaultConnection = installedConnection }
            }));

        var context = new InstallerContext
        {
            InstallPath = installPath,
            DatabaseType = DatabaseType.SQLite,
            DatabaseName = "Other"
        };

        try
        {
            Assert.Throws<InvalidOperationException>(
                () => new UpgradeBackupService().CreateBackup(context));

            Assert.False(Directory.Exists(Path.Combine(root, "PCS-UpgradeBackups")));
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
