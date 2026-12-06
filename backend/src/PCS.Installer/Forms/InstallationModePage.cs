using PCS.Installer.Models;
using PCS.Installer.Pages;
using PCS.Installer.Controls;
using PCS.Installer.Themes;
using System.Drawing;
using System.Windows.Forms;

namespace PCS.Installer.Forms;

public class InstallationModePage : InstallerPageBase
{
    private readonly InstallerContext context;


    private RadioButton newInstallRadio = null!;
    private RadioButton repairRadio = null!;
    private RadioButton upgradeRadio = null!;
    private RadioButton uninstallRadio = null!;
    private CheckBox removeUserDataCheckBox = null!;
    private Label uninstallWarningLabel = null!;



    public InstallationModePage(
        InstallerContext context)
    {
        this.context = context;


        PageTitle =
            "Installation Mode";


        PageDescription =
            "Choose what you want to do with PCS.";


        BuildContent();
    }





    private void BuildContent()
    {
        CardPanel card = new()
        {
            Location =
                new Point(50,50),

            Size =
                new Size(650,410)
        };



        Label title = new()
        {
            Text =
                "Select operation:",

            Location =
                new Point(25,25),

            AutoSize = true,

            Font =
                Fonts.Header,

            ForeColor =
                Colors.TextPrimary
        };



        newInstallRadio = CreateRadio(
            "New Installation",
            InstallationMode.NewInstall,
            80);



        repairRadio = CreateRadio(
            "Repair existing installation",
            InstallationMode.Repair,
            140);



        upgradeRadio = CreateRadio(
            "Upgrade PCS",
            InstallationMode.Upgrade,
            200);



        uninstallRadio = CreateRadio(
            "Uninstall PCS",
            InstallationMode.Uninstall,
            260);



        card.Controls.Add(title);

        card.Controls.Add(newInstallRadio);

        card.Controls.Add(repairRadio);

        card.Controls.Add(upgradeRadio);

        card.Controls.Add(uninstallRadio);


        removeUserDataCheckBox = new CheckBox
        {
            Text = "Also permanently delete the PCS database, backups, imports and exports",
            Location = new Point(35, 310),
            Size = new Size(570, 28),
            AutoSize = false,
            Checked = context.RemoveUserDataOnUninstall,
            Visible = context.Mode == InstallationMode.Uninstall
        };
        removeUserDataCheckBox.CheckedChanged += (_, _) =>
        {
            context.RemoveUserDataOnUninstall = removeUserDataCheckBox.Checked;
        };

        uninstallWarningLabel = new Label
        {
            Text = "This deletion is permanent and cannot be undone. Leave unchecked to preserve all user data.",
            Location = new Point(35, 342),
            Size = new Size(570, 42),
            AutoSize = false,
            ForeColor = Colors.TextSecondary,
            Visible = context.Mode == InstallationMode.Uninstall
        };

        card.Controls.Add(removeUserDataCheckBox);
        card.Controls.Add(uninstallWarningLabel);

        Controls.Add(card);
    }





    private RadioButton CreateRadio(
        string text,
        InstallationMode mode,
        int y)
    {
        RadioButton radio = new()
        {
            Text = text,

            Location =
                new Point(35,y),

            AutoSize = true,

            Checked =
                context.Mode == mode
        };


        radio.CheckedChanged +=
            (s,e)=>
            {
                if (radio.Checked)
                {
                    context.Mode = mode;
                    bool isUninstall = mode == InstallationMode.Uninstall;
                    removeUserDataCheckBox.Visible = isUninstall;
                    uninstallWarningLabel.Visible = isUninstall;
                    if (!isUninstall)
                    {
                        context.RemoveUserDataOnUninstall = false;
                        removeUserDataCheckBox.Checked = false;
                    }
                }
            };


        return radio;
    }
}
