using Microsoft.Data.Sqlite;
using PCS.Installer.Models;

namespace PCS.Installer.Services.Release;

/// <summary>
/// Creates a recoverable, out-of-installation snapshot before an SQLite upgrade.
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

        string installPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(context.InstallPath));
        DirectoryInfo? parent = Directory.GetParent(installPath);
        if (parent is null)
        {
            throw new InvalidOperationException(
                "The installation directory must have a parent directory for a safe external backup.");
        }

        string databasePath = GetSqliteDatabasePath(context);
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
                           Mode = SqliteOpenMode.ReadOnly
                       }.ToString()))
            using (var destination = new SqliteConnection(
                       new SqliteConnectionStringBuilder
                       {
                           DataSource = databaseBackupPath,
                           Mode = SqliteOpenMode.ReadWriteCreate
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
                       Mode = SqliteOpenMode.ReadOnly
                   }.ToString()))
        using (var destination = new SqliteConnection(
                   new SqliteConnectionStringBuilder
                   {
                       DataSource = databasePath,
                       Mode = SqliteOpenMode.ReadWriteCreate
                   }.ToString()))
        {
            source.Open();
            destination.Open();
            source.BackupDatabase(destination);
        }

        progress?.Report("Previous application files and SQLite database restored.");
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
