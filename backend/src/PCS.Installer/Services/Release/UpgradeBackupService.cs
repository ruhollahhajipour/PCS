using Microsoft.Data.Sqlite;
using System.Text.Json;
using PCS.Installer.Models;

namespace PCS.Installer.Services.Release;

/// <summary>
/// Creates a recoverable, out-of-installation snapshot before an SQLite repair or upgrade.
/// The snapshot is deliberately stored beside the install directory so the
/// deployment pipeline cannot copy it into itself.
/// </summary>
public sealed class UpgradeBackupService
{
    private static readonly string[] ApplicationDirectories =
    [
        "Backend",
        "Frontend",
        "Launcher",
        "Config"
    ];

    public string CreateBackup(
        InstallerContext context,
        IProgress<string>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.DatabaseType != DatabaseType.SQLite)
        {
            throw new NotSupportedException(
                "Automatic upgrade snapshots currently support SQLite only.");
        }

        if (string.IsNullOrWhiteSpace(context.InstallPath) ||
            !Path.IsPathRooted(context.InstallPath))
        {
            throw new InvalidOperationException(
                "The existing PCS installation path must be absolute. Repair/upgrade was stopped.");
        }

        string installPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(context.InstallPath));
        if (!Directory.Exists(installPath) ||
            (File.GetAttributes(installPath) & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidOperationException(
                "The existing PCS installation directory is missing or is a symbolic link/junction.");
        }

        DirectoryInfo? parent = Directory.GetParent(installPath);
        if (parent is null)
        {
            throw new InvalidOperationException(
                "The installation directory must have a parent directory for a safe external backup.");
        }

        string databasePath = GetSqliteDatabasePath(context);
        ValidateExistingSqliteConfiguration(context, databasePath);

        if (!File.Exists(databasePath))
        {
            throw new FileNotFoundException(
                "The existing SQLite database was not found. Upgrade was stopped before deployment.",
                databasePath);
        }

        if ((File.GetAttributes(databasePath) & FileAttributes.ReparsePoint) != 0)
        {
            throw new IOException(
                "The SQLite database is a reparse point. Upgrade was stopped to avoid backing up an unexpected file.");
        }

        string backupRoot = Path.Combine(
            parent.FullName,
            $"{Path.GetFileName(installPath)}-UpgradeBackups",
            $"{DateTime.UtcNow:yyyyMMddTHHmmssfffZ}-{Guid.NewGuid():N}");

        Directory.CreateDirectory(backupRoot);

        try
        {
            progress?.Report("Creating external recovery snapshot...");

            foreach (string directoryName in ApplicationDirectories)
            {
                string source = Path.Combine(installPath, directoryName);
                if (!Directory.Exists(source))
                {
                    continue;
                }

                string destination = Path.Combine(backupRoot, directoryName);
                CopyDirectory(source, destination);
            }

            string databaseBackupDirectory = Path.Combine(backupRoot, "Database");
            Directory.CreateDirectory(databaseBackupDirectory);

            string databaseBackupPath = Path.Combine(
                databaseBackupDirectory,
                Path.GetFileName(databasePath));

            using (var source = new SqliteConnection(
                       new SqliteConnectionStringBuilder
                       {
                           DataSource = databasePath,
                           Mode = SqliteOpenMode.ReadOnly,
                           Pooling = false
                       }.ToString()))
            using (var destination = new SqliteConnection(
                       new SqliteConnectionStringBuilder
                       {
                           DataSource = databaseBackupPath,
                           Mode = SqliteOpenMode.ReadWriteCreate,
                           Pooling = false
                       }.ToString()))
            {
                source.Open();
                destination.Open();
                source.BackupDatabase(destination);
            }

            if (!File.Exists(databaseBackupPath) ||
                new FileInfo(databaseBackupPath).Length == 0)
            {
                throw new IOException(
                    "The SQLite recovery snapshot was not created correctly.");
            }

            progress?.Report($"Recovery snapshot created: {backupRoot}");
            return backupRoot;
        }
        catch
        {
            TryDeleteDirectory(backupRoot);
            throw;
        }
    }

    public void Restore(
        InstallerContext context,
        string backupRoot,
        IProgress<string>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.DatabaseType != DatabaseType.SQLite)
        {
            throw new NotSupportedException(
                "Automatic rollback currently supports SQLite only.");
        }

        string installPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(context.InstallPath));
        string normalizedBackupRoot = Path.GetFullPath(backupRoot);
        string parentPath = Directory.GetParent(installPath)?.FullName
            ?? throw new InvalidOperationException(
                "The installation directory has no parent directory.");

        string expectedBackupParent = Path.Combine(
            parentPath,
            $"{Path.GetFileName(installPath)}-UpgradeBackups");

        if (!string.Equals(
                Directory.GetParent(normalizedBackupRoot)?.FullName,
                Path.GetFullPath(expectedBackupParent),
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "The recovery snapshot path is outside the expected PCS upgrade-backup directory.");
        }

        if (!Directory.Exists(normalizedBackupRoot))
        {
            throw new DirectoryNotFoundException(
                "The PCS upgrade recovery snapshot could not be found.");
        }

        string databasePath = GetSqliteDatabasePath(context);
        string databaseBackupPath = Path.Combine(
            normalizedBackupRoot,
            "Database",
            Path.GetFileName(databasePath));

        // Validate the complete recovery set before changing any installed files.
        if (!File.Exists(databaseBackupPath))
        {
            throw new FileNotFoundException(
                "The SQLite database snapshot is missing; rollback was stopped before changing installed files.",
                databaseBackupPath);
        }

        progress?.Report("Restoring previous application files...");

        foreach (string directoryName in ApplicationDirectories)
        {
            string target = Path.Combine(installPath, directoryName);
            string source = Path.Combine(normalizedBackupRoot, directoryName);

            if (Directory.Exists(target))
            {
                Directory.Delete(target, recursive: true);
            }

            if (Directory.Exists(source))
            {
                CopyDirectory(source, target);
            }
        }

        progress?.Report("Restoring the previous SQLite database...");

        Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);

        using (var source = new SqliteConnection(
                   new SqliteConnectionStringBuilder
                   {
                       DataSource = databaseBackupPath,
                       Mode = SqliteOpenMode.ReadOnly,
                       Pooling = false
                   }.ToString()))
        using (var destination = new SqliteConnection(
                   new SqliteConnectionStringBuilder
                   {
                       DataSource = databasePath,
                       Mode = SqliteOpenMode.ReadWriteCreate,
                       Pooling = false
                   }.ToString()))
        {
            source.Open();
            destination.Open();
            source.BackupDatabase(destination);
        }

        progress?.Report("Previous application files and SQLite database restored.");
    }

    private static void ValidateExistingSqliteConfiguration(
        InstallerContext context,
        string expectedDatabasePath)
    {
        string pcsConfigPath = Path.Combine(context.ConfigPath, "pcs.config.json");
        string appSettingsPath = Path.Combine(context.BackendPath, "appsettings.json");

        if (!File.Exists(pcsConfigPath) || !File.Exists(appSettingsPath))
        {
            throw new FileNotFoundException(
                "The existing PCS configuration is incomplete. Upgrade was stopped before deployment.");
        }

        using JsonDocument pcsConfig = JsonDocument.Parse(File.ReadAllText(pcsConfigPath));
        string? pcsProvider = pcsConfig.RootElement.TryGetProperty("Provider", out JsonElement providerElement)
            ? providerElement.GetString()
            : null;
        string? pcsConnection = pcsConfig.RootElement.TryGetProperty("ConnectionString", out JsonElement connectionElement)
            ? connectionElement.GetString()
            : null;
        string? installedProduct = pcsConfig.RootElement
            .TryGetProperty("Installation", out JsonElement installationElement) &&
            installationElement.TryGetProperty("Product", out JsonElement productElement)
                ? productElement.GetString()
                : null;

        bool hasApplicationBinary =
            File.Exists(Path.Combine(context.BackendPath, "PCS.API.exe")) ||
            File.Exists(context.LauncherPath);

        if (!string.Equals(installedProduct, context.ProductName, StringComparison.OrdinalIgnoreCase) ||
            !hasApplicationBinary)
        {
            throw new InvalidOperationException(
                "The selected directory could not be verified as the existing PCS installation. Upgrade was stopped.");
        }

        using JsonDocument appSettings = JsonDocument.Parse(File.ReadAllText(appSettingsPath));
        string? appProvider = appSettings.RootElement
            .TryGetProperty("Database", out JsonElement databaseElement) &&
            databaseElement.TryGetProperty("Provider", out JsonElement appProviderElement)
                ? appProviderElement.GetString()
                : null;
        string? appConnection = appSettings.RootElement
            .TryGetProperty("ConnectionStrings", out JsonElement connectionStringsElement) &&
            connectionStringsElement.TryGetProperty("DefaultConnection", out JsonElement defaultConnectionElement)
                ? defaultConnectionElement.GetString()
                : null;

        if (!string.Equals(pcsProvider, "Sqlite", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(appProvider, "Sqlite", StringComparison.OrdinalIgnoreCase))
        {
            throw new NotSupportedException(
                "The installed PCS configuration does not identify SQLite as its database provider. " +
                "Automated upgrade was stopped before migration.");
        }

        ValidateConfiguredDatabasePath(pcsConnection, expectedDatabasePath, "Config\\pcs.config.json");
        ValidateConfiguredDatabasePath(appConnection, expectedDatabasePath, "Backend\\appsettings.json");
    }

    private static void ValidateConfiguredDatabasePath(
        string? connectionString,
        string expectedDatabasePath,
        string sourceDescription)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                $"The SQLite connection string is missing from {sourceDescription}. Upgrade was stopped.");
        }

        var builder = new SqliteConnectionStringBuilder(connectionString);
        if (string.IsNullOrWhiteSpace(builder.DataSource) ||
            !Path.IsPathRooted(builder.DataSource))
        {
            throw new InvalidOperationException(
                $"The SQLite database path in {sourceDescription} is not absolute. Upgrade was stopped.");
        }

        string configuredPath = Path.TrimEndingDirectorySeparator(
            Path.GetFullPath(builder.DataSource));
        string expectedPath = Path.TrimEndingDirectorySeparator(
            Path.GetFullPath(expectedDatabasePath));

        if (!string.Equals(
                configuredPath,
                expectedPath,
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"The selected SQLite database does not match the installed database configured in {sourceDescription}. " +
                "Upgrade was stopped to prevent migrating the wrong database.");
        }
    }

    private static string GetSqliteDatabasePath(InstallerContext context)
    {
        string databaseName = context.DatabaseName;
        if (string.IsNullOrWhiteSpace(databaseName) ||
            !string.Equals(
                Path.GetFileName(databaseName),
                databaseName,
                StringComparison.Ordinal) ||
            databaseName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new InvalidOperationException(
                "The SQLite database name is not a valid file name. Upgrade was stopped.");
        }

        return Path.GetFullPath(
            Path.Combine(
                context.DatabasePath,
                $"{databaseName}.db"));
    }

    private static void CopyDirectory(string source, string destination)
    {
        var sourceInfo = new DirectoryInfo(source);
        if ((sourceInfo.Attributes & FileAttributes.ReparsePoint) != 0)
        {
            throw new IOException(
                $"Refusing to follow a reparse point during upgrade backup: {source}");
        }

        Directory.CreateDirectory(destination);

        foreach (FileInfo file in sourceInfo.GetFiles())
        {
            if ((file.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new IOException(
                    $"Refusing to copy a reparse point during upgrade backup: {file.FullName}");
            }

            string target = Path.Combine(destination, file.Name);
            file.CopyTo(target, overwrite: true);
        }

        foreach (DirectoryInfo directory in sourceInfo.GetDirectories())
        {
            if ((directory.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new IOException(
                    $"Refusing to follow a reparse point during upgrade backup: {directory.FullName}");
            }

            CopyDirectory(
                directory.FullName,
                Path.Combine(destination, directory.Name));
        }
    }

    private static void TryDeleteDirectory(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch
        {
            // Preserve the original backup failure as the primary exception.
        }
    }
}
