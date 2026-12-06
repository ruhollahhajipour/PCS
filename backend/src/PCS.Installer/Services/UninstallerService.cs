using System.Diagnostics;
using System.Text.Json;
using PCS.Installer.Models;

namespace PCS.Installer.Services;

public class UninstallerService
{
    public void Uninstall(
        InstallerContext context,
        bool removeUserData = false)
    {
        ArgumentNullException.ThrowIfNull(context);
        ValidateInstallationRoot(context);


        /*
         * Current PCS Free / Local installation does
         * not create a Windows Service.
         *
         * These calls are intentionally kept harmless
         * for compatibility with future editions.
         */
        // Remove the current-user startup entry before deleting the launcher.
        new StartupService().Remove(context);

        StopWindowsService();

        RemoveWindowsService();



        /*
         * ======================================================
         * REMOVE APPLICATION DIRECTORIES
         * ======================================================
         */

        DeleteFolder(
            context.BackendPath);


        DeleteFolder(
            context.FrontendPath);


        DeleteFolder(
            Path.Combine(
                context.InstallPath,
                "Launcher"));


        DeleteFolder(
            context.ConfigPath);


        DeleteFolder(
            context.LogsPath);


        // Installer payloads are generated under Setup\\Resources and are not user data.
        DeleteFolder(
            Path.Combine(
                context.InstallPath,
                "Resources"));


        // Database, backups and user exchange files are retained by default.
        // They are removed only when the caller passes an explicit opt-in.
        if (removeUserData)
        {
            DeleteFolder(context.DatabasePath);
            DeleteFolder(context.BackupPath);
            DeleteFolder(context.ImportPath);
            DeleteFolder(context.ExportPath);
            DeleteFolder(GetUpgradeRecoveryBackupPath(context.InstallPath));
        }



        /*
         * ======================================================
         * REMOVE SHORTCUTS
         * ======================================================
         */

        RemoveDesktopShortcut(
            context.ProductName);


        RemoveStartMenuShortcut(
            context.ProductName);



        /*
         * ======================================================
         * REMOVE EMPTY INSTALL DIRECTORY
         * ======================================================
         */

        TryDeleteEmptyDirectory(
            context.InstallPath);
    }



    private static void StopWindowsService()
    {
        ExecuteCommand(
            "sc",
            "stop PCS.API.Service");
    }



    private static void RemoveWindowsService()
    {
        ExecuteCommand(
            "sc",
            "delete PCS.API.Service");
    }



    private static void ValidateInstallationRoot(InstallerContext context)
    {
        if (string.IsNullOrWhiteSpace(context.InstallPath) ||
            !Path.IsPathRooted(context.InstallPath))
        {
            throw new InvalidOperationException(
                "The PCS installation path must be an absolute path.");
        }

        if (!Directory.Exists(context.InstallPath))
        {
            throw new DirectoryNotFoundException(
                $"The selected PCS installation directory was not found: {context.InstallPath}");
        }

        if ((File.GetAttributes(context.InstallPath) & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidOperationException(
                "The PCS installation directory cannot be a symbolic link or junction.");
        }

        string configFile = Path.Combine(context.ConfigPath, "pcs.config.json");
        if (!File.Exists(configFile))
        {
            throw new InvalidOperationException(
                "The selected directory does not contain the PCS installation marker. Uninstall was stopped.");
        }

        using JsonDocument configuration = JsonDocument.Parse(File.ReadAllText(configFile));
        string? product = configuration.RootElement
            .TryGetProperty("Installation", out JsonElement installationElement) &&
            installationElement.TryGetProperty("Product", out JsonElement productElement)
                ? productElement.GetString()
                : null;

        bool hasApplicationBinary =
            File.Exists(Path.Combine(context.BackendPath, "PCS.API.exe")) ||
            File.Exists(context.LauncherPath);

        if (!string.Equals(product, context.ProductName, StringComparison.OrdinalIgnoreCase) ||
            !hasApplicationBinary)
        {
            throw new InvalidOperationException(
                "The selected directory could not be verified as a PCS installation. Uninstall was stopped.");
        }
    }


    private static string GetUpgradeRecoveryBackupPath(string installPath)
    {
        string normalizedInstallPath = Path.TrimEndingDirectorySeparator(
            Path.GetFullPath(installPath));
        DirectoryInfo? parent = Directory.GetParent(normalizedInstallPath);

        if (parent is null)
        {
            throw new InvalidOperationException(
                "The PCS installation path has no parent directory.");
        }

        return Path.Combine(
            parent.FullName,
            $"{Path.GetFileName(normalizedInstallPath)}-UpgradeBackups");
    }


    private static void DeleteFolder(
        string folder)
    {
        if (!Directory.Exists(folder))
        {
            return;
        }

        try
        {
            DeleteDirectoryWithoutFollowingReparsePoints(folder);
        }
        catch (Exception ex)
        {
            // Do not report a successful uninstall when application files remain.
            throw new IOException(
                $"Unable to remove installation directory '{folder}'.",
                ex);
        }
    }


    private static void DeleteDirectoryWithoutFollowingReparsePoints(string path)
    {
        var directory = new DirectoryInfo(path);

        // Delete a junction/symlink itself; never enumerate or delete its target.
        if ((directory.Attributes & FileAttributes.ReparsePoint) != 0)
        {
            directory.Delete();
            return;
        }

        foreach (FileInfo file in directory.GetFiles())
        {
            if ((file.Attributes & FileAttributes.ReparsePoint) == 0)
            {
                file.IsReadOnly = false;
            }

            file.Delete();
        }

        foreach (DirectoryInfo child in directory.GetDirectories())
        {
            DeleteDirectoryWithoutFollowingReparsePoints(child.FullName);
        }

        directory.Delete();
    }



    private static void RemoveDesktopShortcut(
        string productName)
    {
        string desktop =
            Environment.GetFolderPath(
                Environment.SpecialFolder.DesktopDirectory);


        if (string.IsNullOrWhiteSpace(desktop))
        {
            return;
        }


        string shortcut =
            Path.Combine(
                desktop,
                "PCS.lnk");


        TryDeleteFile(
            shortcut);
    }



    private static void RemoveStartMenuShortcut(
        string productName)
    {
        string programs =
            Environment.GetFolderPath(
                Environment.SpecialFolder.Programs);


        if (string.IsNullOrWhiteSpace(programs))
        {
            return;
        }


        string folder =
            Path.Combine(
                programs,
                productName);


        string shortcut =
            Path.Combine(
                folder,
                "PCS.lnk");


        TryDeleteFile(
            shortcut);


        TryDeleteEmptyDirectory(
            folder);
    }



    private static void TryDeleteFile(
        string file)
    {
        try
        {
            if (!File.Exists(file))
            {
                return;
            }


            File.SetAttributes(
                file,
                FileAttributes.Normal);


            File.Delete(
                file);
        }
        catch
        {
            // Ignore cleanup errors.
        }
    }



    private static void TryDeleteEmptyDirectory(
        string directory)
    {
        try
        {
            if (!Directory.Exists(directory))
            {
                return;
            }


            if (
                Directory
                    .EnumerateFileSystemEntries(
                        directory)
                    .Any())
            {
                return;
            }


            Directory.Delete(
                directory);
        }
        catch
        {
            // Ignore cleanup errors.
        }
    }



    private static void ExecuteCommand(
        string fileName,
        string arguments)
    {
        try
        {
            using Process process =
                new();


            process.StartInfo.FileName =
                fileName;


            process.StartInfo.Arguments =
                arguments;


            process.StartInfo.CreateNoWindow =
                true;


            process.StartInfo.UseShellExecute =
                false;


            process.Start();


            process.WaitForExit();
        }
        catch
        {
            /*
             * Current Free / Local installation does
             * not require a Windows Service.
             *
             * Therefore service cleanup failures are
             * intentionally ignored.
             */
        }
    }
}