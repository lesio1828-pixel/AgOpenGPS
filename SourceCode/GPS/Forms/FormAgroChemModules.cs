using System;
using System.Drawing;
using System.Windows.Forms;

namespace AgOpenGPS.Forms
{
    /// <summary>
    /// Shared module window. AgroChem GPS and Magnum Monitor remain independent
    /// modules but are presented as tabs in one place inside AgOpenGPS.
    /// </summary>
    internal sealed class FormAgroChemModules : Form
    {
        private readonly TabControl moduleTabs;
        private readonly AgroChemForm agroChemForm;
        private readonly FormMagnumMonitor magnumMonitor;
        private readonly FormMap geoportalForm;
        private bool closingChildren;

        public FormAgroChemModules(FormGPS owner, int selectedModuleIndex)
        {
            if (owner == null)
                throw new ArgumentNullException(nameof(owner));

            Name = "FormAgroChemModules";
            Text = "Moduły AgOpenGPS";
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(760, 520);
            Size = new Size(1100, 760);
            ShowInTaskbar = false;

            moduleTabs = new TabControl
            {
                Dock = DockStyle.Fill,
                Font = new Font("Tahoma", 11F, FontStyle.Bold),
                BackColor = SystemColors.Control,
                ForeColor = SystemColors.ControlText,
                Padding = new Point(16, 8)
            };

            var agroChemPage = new TabPage("AgroChem GPS");
            var geoportalPage = new TabPage("Geoportal");
            var magnumPage = new TabPage("Magnum Monitor");

            agroChemForm = new AgroChemForm(owner);
            EmbedForm(agroChemForm, agroChemPage);

            geoportalForm = new FormMap(owner);
            EmbedForm(geoportalForm, geoportalPage);

            magnumMonitor = new FormMagnumMonitor();
            EmbedForm(magnumMonitor, magnumPage);

            moduleTabs.TabPages.Add(agroChemPage);
            moduleTabs.TabPages.Add(geoportalPage);
            moduleTabs.TabPages.Add(magnumPage);
            moduleTabs.SelectedIndex = Math.Max(0, Math.Min(selectedModuleIndex, moduleTabs.TabPages.Count - 1));

            Controls.Add(moduleTabs);
            FormClosing += FormAgroChemModules_FormClosing;
        }

        public void SelectModule(int selectedModuleIndex)
        {
            if (IsDisposed)
                return;

            moduleTabs.SelectedIndex = Math.Max(0, Math.Min(selectedModuleIndex, moduleTabs.TabPages.Count - 1));
            if (WindowState == FormWindowState.Minimized)
                WindowState = FormWindowState.Normal;
            Show();
            BringToFront();
            Activate();
        }

        private static void EmbedForm(Form child, TabPage page)
        {
            child.TopLevel = false;
            child.FormBorderStyle = FormBorderStyle.None;
            child.ShowInTaskbar = false;
            child.Dock = DockStyle.Fill;
            page.Controls.Add(child);
            child.Show();
        }

        private void FormAgroChemModules_FormClosing(object sender, FormClosingEventArgs e)
        {
            // The window X hides the module host instead of destroying embedded
            // forms. This keeps an active AgroChem GPS measurement and its state
            // intact; selecting MODUŁY again restores the same window.
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                return;
            }

            if (closingChildren)
                return;

            closingChildren = true;

            if (agroChemForm != null && !agroChemForm.IsDisposed)
            {
                agroChemForm.Close();
                if (!agroChemForm.IsDisposed)
                {
                    // AgroChem may cancel closing while a GPS measurement is active.
                    e.Cancel = true;
                    closingChildren = false;
                    return;
                }
            }

            if (geoportalForm != null && !geoportalForm.IsDisposed)
                geoportalForm.Close();

            if (magnumMonitor != null && !magnumMonitor.IsDisposed)
                magnumMonitor.Close();

            if ((geoportalForm != null && !geoportalForm.IsDisposed)
                || (magnumMonitor != null && !magnumMonitor.IsDisposed))
            {
                e.Cancel = true;
                closingChildren = false;
            }
        }
    }
}
