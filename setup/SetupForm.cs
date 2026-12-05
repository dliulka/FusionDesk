using System;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace FusionDeskSetup
{
    /// <summary>
    /// The window: one switch, one button, a progress line and the log of the steps. The work runs in the background,
    /// so the window stays responsive during the download.
    /// </summary>
    sealed class SetupForm : Form
    {
        readonly Options opt;
        readonly Label intro = new Label();
        readonly CheckBox autostart = new CheckBox();
        readonly Button install = new Button();
        readonly ProgressBar bar = new ProgressBar();
        readonly TextBox log = new TextBox();
        readonly BackgroundWorker worker = new BackgroundWorker();

        /// <summary>The exit code of the setup: 0 when FusionDesk is installed.</summary>
        public int ExitCode = 1;

        public SetupForm(Options options)
        {
            opt = options;
            Text = "FusionDesk — setup";
            Font = new Font("Segoe UI", 9F);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(520, 362);

            intro.SetBounds(16, 14, 488, 74);
            intro.Text = "Downloads FusionDesk from GitHub, checks its checksum and installs it to this folder:\r\n" + opt.Dir +
                "\r\nThe default look will be written if there are no settings yet.";

            autostart.SetBounds(16, 96, 488, 24);
            autostart.Text = "Start with Windows";
            autostart.Checked = !opt.NoAutostart;

            install.SetBounds(360, 128, 144, 30);
            install.Text = "Install";
            install.Click += delegate { StartInstall(); };

            bar.SetBounds(16, 168, 488, 14);
            bar.Style = ProgressBarStyle.Marquee;
            bar.MarqueeAnimationSpeed = 30;
            bar.Visible = false;

            log.SetBounds(16, 192, 488, 154);
            log.Multiline = true;
            log.ReadOnly = true;
            log.ScrollBars = ScrollBars.Vertical;

            Controls.AddRange(new Control[] { intro, autostart, install, bar, log });
            AcceptButton = install;

            worker.WorkerReportsProgress = true;
            worker.DoWork += delegate(object sender, DoWorkEventArgs e)
            {
                var installer = new Installer(opt, delegate(string text)
                {
                    Program.Say(text);
                    worker.ReportProgress(0, text);
                });
                e.Result = installer.Run();
            };
            worker.ProgressChanged += delegate(object sender, ProgressChangedEventArgs e)
            {
                log.AppendText((string)e.UserState + Environment.NewLine);
            };
            worker.RunWorkerCompleted += delegate(object sender, RunWorkerCompletedEventArgs e)
            {
                bar.Visible = false;
                ExitCode = e.Error != null ? 5 : (int)e.Result;
                if (ExitCode == 0)
                {
                    MessageBox.Show(this, "FusionDesk is installed and running.", "FusionDesk", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    Close();
                    return;
                }
                MessageBox.Show(this, "The installation failed. See this window and the log for details:\r\n" + Program.LogPath,
                    "FusionDesk", MessageBoxButtons.OK, MessageBoxIcon.Error);
                install.Enabled = true;
                autostart.Enabled = true;
            };
        }

        void StartInstall()
        {
            install.Enabled = false;
            autostart.Enabled = false;
            opt.NoAutostart = !autostart.Checked;
            log.Clear();
            bar.Visible = true;
            worker.RunWorkerAsync();
        }
    }
}
