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
        private readonly FormGPS owner;
        private AgroChemForm agroChemForm;
        private FormMagnumMonitor magnumMonitor;
        private FormMap geoportalForm;
        private bool closingChildren;

        public FormAgroChemModules(FormGPS owner, int selectedModuleIndex)
        {
            this.owner = owner ?? throw new ArgumentNullException(nameof(owner));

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

            moduleTabs.TabPages.Add(new TabPage("AgroChem GPS"));
            moduleTabs.TabPages.Add(new TabPage("Geoportal"));
            moduleTabs.TabPages.Add(new TabPage("Magnum Monitor"));
            moduleTabs.SelectedIndexChanged += (sender, args) => EnsureSelectedModuleLoaded();

            Controls.Add(moduleTabs);
            moduleTabs.SelectedIndex = Math.Max(0, Math.Min(selectedModuleIndex, moduleTabs.TabPages.Count - 1));
            EnsureSelectedModuleLoaded();
            FormClosing += FormAgroChemModules_FormClosing;
        }

        public void SelectModule(int selectedModuleIndex)
        {
            if (IsDisposed)
                return;

            moduleTabs.SelectedIndex = Math.Max(0, Math.Min(selectedModuleIndex, moduleTabs.TabPages.Count - 1));
            EnsureSelectedModuleLoaded();
            if (WindowState == FormWindowState.Minimized)
                WindowState = FormWindowState.Normal;
            Show();
            BringToFront();
            Activate();
        }

        private void EnsureSelectedModuleLoaded()
        {
            if (moduleTabs == null || moduleTabs.TabPages.Count == 0)
                return;

            int selectedIndex = moduleTabs.SelectedIndex;
            TabPage page = moduleTabs.TabPages[selectedIndex];

            // Load only the requested module. A failure in Geoportal or Magnum
            // must not prevent AgroChem GPS from opening.
            if (selectedIndex == 0 && agroChemForm == null)
            {
                agroChemForm = new AgroChemForm(owner);
                EmbedForm(agroChemForm, page);
            }
            else if (selectedIndex == 1 && geoportalForm == null)
            {
                geoportalForm = new FormMap(owner);
                geoportalForm.SelectedParcelsForAgroChem += HandleGeoportalParcelsSelected;
                EmbedForm(geoportalForm, page);
            }
            else if (selectedIndex == 2 && magnumMonitor == null)
            {
                magnumMonitor = new FormMagnumMonitor();
                EmbedForm(magnumMonitor, page);
            }
        }

        private void HandleGeoportalParcelsSelected(System.Collections.Generic.IList<GeoportalClient.ParcelResult> parcels)
        {
            if (agroChemForm == null)
            {
                agroChemForm = new AgroChemForm(owner);
                EmbedForm(agroChemForm, moduleTabs.TabPages[0]);
            }
            agroChemForm.SetGeoportalParcels(parcels);
            moduleTabs.SelectedIndex = 0;
            agroChemForm.BringToFront();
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
