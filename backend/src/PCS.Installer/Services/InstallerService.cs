using PCS.Installer.Models;
using PCS.Installer.Services.Pipeline;
using PCS.Installer.Services.Release;

namespace PCS.Installer.Services;

public class InstallerService
{
    private readonly InstallerContext context;

    private readonly InstallationPipeline installPipeline;

    private readonly UninstallerService uninstaller;

    private readonly UpgradeBackupService upgradeBackupService;



    public InstallerService(
        InstallerContext context)
    {
        this.context =
            context;


        /*
         * Main installation pipeline.
         *
         * PCS is installed completely inside
         * the current user's LocalAppData.
         *
         * No Administrator privileges are required.
         *
         * Pipeline order:
         *
         * Validation
         *      ↓
         * Directory
         *      ↓
         * API Deployment
         *      ↓
         * Database
         *      ↓
         * Configuration
         *      ↓
         * Frontend Deployment
         *      ↓
         * Launcher Deployment
         *      ↓
         * Startup Configuration
         *      ↓
         * Desktop / Start Menu Shortcuts
         *
         * IMPORTANT:
         *
         * API files are deployed before the final
         * appsettings.json is generated.
         *
         * This guarantees that the installer-generated
         * configuration cannot be overwritten by the
         * appsettings.json contained in the API publish
         * package.
         */

        installPipeline =
            new InstallationPipeline()
                .Add(new ValidationStep())
                .Add(new DirectoryStep())
                .Add(new ApiDeploymentStep())
                .Add(new DatabaseStep())
                .Add(new ConfigurationStep())
                .Add(new FrontendDeploymentStep())
                .Add(new LauncherDeploymentStep())
                .Add(new StartupStep())
                .Add(new ShortcutStep());


        uninstaller =
            new UninstallerService();

        upgradeBackupService =
            new UpgradeBackupService();
    }



    public async Task InstallAsync(
        IProgress<string>? progress = null,
        IProgress<int>? percentage = null)
    {
        try
        {
            context.Status =
                InstallationStatus.Running;

            context.ErrorMessage =
                null;


            WriteLog(
                "==================================================");

            WriteLog(
                "PCS installation started.");

            WriteLog(
                $"Mode: {context.Mode}");

            WriteLog(
                $"InstallPath: {context.InstallPath}");

            WriteLog(
                $"DatabaseType: {context.DatabaseType}");

            WriteLog(
                $"DatabaseServer: {context.DatabaseServer}");

            WriteLog(
                $"DatabaseName: {context.DatabaseName}");

            WriteLog(
                $"WindowsAuthentication: {context.WindowsAuthentication}");

            WriteLog(
                $"ApplicationBaseDirectory: {AppContext.BaseDirectory}");

            WriteLog(
                $"InstallerDirectory: {context.InstallerDirectory}");

            WriteLog(
                $"PublishPath: {context.PublishPath}");

            WriteLog(
                $"BackendPath: {context.BackendPath}");

            WriteLog(
                $"FrontendPath: {context.FrontendPath}");

            WriteLog(
                $"LauncherPath: {context.LauncherPath}");

            WriteLog(
                $"IconPath: {context.IconPath}");

            WriteLog(
                $"ApiUrl: {context.ApiUrl}");

            WriteLog(
                $"ServiceName: {context.ServiceName}");



            switch (context.Mode)
            {
                case InstallationMode.NewInstall:

                    await ExecuteInstallAsync(
                        progress,
                        percentage);

                    break;


                case InstallationMode.Repair:

                    await ExecuteRepairAsync(
                        progress,
                        percentage);

                    break;


                case InstallationMode.Upgrade:

                    await ExecuteUpgradeAsync(
                        progress,
                        percentage);

                    break;


                case InstallationMode.Uninstall:

                    ExecuteUninstall(
                        progress);

                    break;


                default:

                    throw new InvalidOperationException(
                        "Unknown installation mode.");
            }



            context.Status =
                InstallationStatus.Completed;

            context.ErrorMessage =
                null;



            WriteLog(
                "PCS installation completed successfully.");

            WriteLog(
                "==================================================");
        }
        catch (Exception ex)
        {
            context.Status =
                InstallationStatus.Failed;

            context.ErrorMessage =
                ex.ToString();



            WriteLog(
                "==================================================");

            WriteLog(
                "PCS installation FAILED.");

            WriteLog(
                $"Exception type: {ex.GetType().FullName}");

            WriteLog(
                $"Message: {ex.Message}");

            WriteLog(
                ex.ToString());

            WriteLog(
                "==================================================");



            throw new InvalidOperationException(
                "PCS installation failed."
                + Environment.NewLine
                + Environment.NewLine
                + ex.Message,
                ex);
        }
    }



    private async Task ExecuteInstallAsync(
        IProgress<string>? progress,
        IProgress<int>? percentage)
    {
        progress?.Report(
            "Starting new installation...");


        WriteLog(
            "Executing new installation pipeline.");


        await installPipeline.ExecuteAsync(
            context,
            progress,
            percentage);
    }



    private Task ExecuteRepairAsync(
        IProgress<string>? progress,
        IProgress<int>? percentage)
    {
        return ExecuteRecoverablePipelineAsync(
            "repair",
            progress,
            percentage);
    }


    private Task ExecuteUpgradeAsync(
        IProgress<string>? progress,
        IProgress<int>? percentage)
    {
        return ExecuteRecoverablePipelineAsync(
            "upgrade",
            progress,
            percentage);
    }


    private async Task ExecuteRecoverablePipelineAsync(
        string operation,
        IProgress<string>? progress,
        IProgress<int>? percentage)
    {
        progress?.Report(
            $"Preparing a recoverable {operation}...");

        // Both repair and upgrade apply EF migrations. Do not start either
        // operation when this installer cannot guarantee database rollback.
        if (context.DatabaseType != DatabaseType.SQLite)
        {
            throw new NotSupportedException(
                $"Automated {operation} is currently available only for SQLite installations. " +
                "For SQL Server, a DBA-managed backup and restore workflow is required. " +
                "No SQL Server migration was started.");
        }

        string backupDirectory =
            upgradeBackupService.CreateBackup(
                context,
                progress);

        WriteLog(
            $"{operation} recovery snapshot created: {backupDirectory}");

        try
        {
            progress?.Report(
                $"Applying the PCS {operation} pipeline...");

            await installPipeline.ExecuteAsync(
                context,
                progress,
                percentage);

            progress?.Report(
                $"{operation} completed. Recovery snapshot retained at: {backupDirectory}");
        }
        catch (Exception operationException)
        {
            progress?.Report(
                $"{operation} failed. Restoring the previous application and database...");

            try
            {
                upgradeBackupService.Restore(
                    context,
                    backupDirectory,
                    progress);

                WriteLog(
                    $"{operation} rollback completed successfully.");
            }
            catch (Exception rollbackException)
            {
                WriteLog(
                    $"CRITICAL: {operation} rollback failed: {rollbackException}");

                throw new AggregateException(
                    $"PCS {operation} failed and automatic rollback was unsuccessful. " +
                    $"Recovery snapshot: {backupDirectory}",
                    operationException,
                    rollbackException);
            }

            throw new InvalidOperationException(
                $"PCS {operation} failed. The previous application files and SQLite database were restored. " +
                $"Recovery snapshot retained at: {backupDirectory}",
                operationException);
        }
    }


    private void ExecuteUninstall(
        IProgress<string>? progress)
    {
        progress?.Report(
            "Removing PCS...");


        WriteLog(
            "Starting uninstall.");


        uninstaller.Uninstall(
            context,
            context.RemoveUserDataOnUninstall);


        progress?.Report(
            "PCS removed successfully.");


        WriteLog(
            "PCS uninstall completed.");
    }



    private static void WriteLog(
        string message)
    {
        try
        {
            string timestamp =
                DateTime.Now.ToString(
                    "yyyy-MM-dd HH:mm:ss.fff");


            string line =
                $"{timestamp} - {message}"
                + Environment.NewLine;



            // ========================================
            // CommonApplicationData log
            // ========================================

            string programDataDirectory =
                Path.Combine(
                    Environment.GetFolderPath(
                        Environment.SpecialFolder.CommonApplicationData),
                    "PCS",
                    "Logs");


            Directory.CreateDirectory(
                programDataDirectory);


            string programDataLog =
                Path.Combine(
                    programDataDirectory,
                    "installer.log");


            File.AppendAllText(
                programDataLog,
                line);



            // ========================================
            // Installer local log
            // ========================================

            string localDirectory =
                Path.Combine(
                    AppContext.BaseDirectory,
                    "Logs");


            Directory.CreateDirectory(
                localDirectory);


            string localLog =
                Path.Combine(
                    localDirectory,
                    "installer.log");


            File.AppendAllText(
                localLog,
                line);
        }
        catch
        {
            /*
             * Logging must never be allowed to break
             * the installation process.
             */
        }
    }
}