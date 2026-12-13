using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using System.Xml.Serialization;

namespace AgOpenGPS
{
    /// <summary>
    /// AgroChem GPS screen for spray records, quantity calculations, local
    /// label-catalog import, and exact-match checks against imported label data.
    /// This does not control sprayer hardware or replace the official product label.
    /// </summary>
    internal sealed class AgroChemForm : Form
    {
        private readonly FormGPS gps;
        private TableLayoutPanel rootLayout;
        private Control lastKeyboardTarget;
        private readonly System.Windows.Forms.Timer keyboardScrollTimer = new System.Windows.Forms.Timer { Interval = 500 };
        private readonly ComboBox txtCrop = new ComboBox();
        private readonly ComboBox txtProduct = new ComboBox();
        private readonly TextBox txtArea = new TextBox();
        private readonly TextBox txtDose = new TextBox();
        private readonly TextBox txtWater = new TextBox();
        private readonly TextBox txtTarget = new TextBox();
        private readonly TextBox txtBbch = new TextBox();
        private readonly Label lblBbchHint = new Label();
        private readonly Label lblDoseHint = new Label();
        private readonly TextBox txtApplicationDate = new TextBox();
        private readonly ComboBox cmbDoseUnit = new ComboBox();
        private readonly Label lblField = new Label();
        private readonly Label lblSelectedGeoportalParcels = new Label { AutoSize = true };
        private readonly List<string> selectedGeoportalParcelIds = new List<string>();
        private readonly Label lblPosition = new Label();
        private readonly Label lblResult = new Label();
        private readonly Label lblVerification = new Label();
        private readonly Label lblCatalog = new Label();
        private readonly Label lblMrirwDownload = new Label { AutoSize = true, Text = "Pobieranie bazy MRiRW: bezczynne" };
        private readonly ProgressBar prgMrirwDownload = new ProgressBar { Dock = DockStyle.Top, Height = 22, Minimum = 0, Maximum = 100, Style = ProgressBarStyle.Blocks };
        private readonly TextBox txtMrirwResults = new TextBox();
        private readonly Button btnFullMrirwUpdate = new Button { Text = "POBIERZ I AKTUALIZUJ CAŁĄ BAZĘ MRiRW", Width = 330, Height = 50 };
        private readonly Button btnImportLabelZip = new Button { Text = "IMPORTUJ ETYKIETY MRiRW ZIP", Width = 285, Height = 50 };
        private readonly Button btnSearchLabelPdf = new Button { Text = "SZUKAJ W TREŚCI ETYKIET PDF", Width = 285, Height = 50 };
        private readonly Button btnOpenLabelPdf = new Button { Text = "OTWÓRZ NAJLEPSZĄ ETYKIETĘ PDF", Width = 300, Height = 50, Enabled = false };
        private string bestLabelPdfPath;
        private readonly ListBox lstMrirwMatches = new ListBox();
        private IList<AgroChemMrirwUseRecord> currentMrirwMatches = new List<AgroChemMrirwUseRecord>();
        private readonly TextBox txtEffectiveWidth = new TextBox();
        private readonly Label lblGpsMeasure = new Label();
        private readonly Button btnGpsStart = new Button();
        private readonly Button btnGpsStop = new Button();
        private readonly Button btnGpsPause = new Button();
        private FlowLayoutPanel gpsMeasurePanel;
        private Button btnToggleMeasureView;
        private bool compactMeasureView;
        private readonly System.Windows.Forms.Timer gpsMeasureTimer = new System.Windows.Forms.Timer();
        private readonly System.Windows.Forms.Timer gpsStartWaitTimer = new System.Windows.Forms.Timer();
        private bool gpsMeasureActive;
        private bool gpsMeasurePaused;
        private double lastTrackLatitude;
        private double lastTrackLongitude;
        private DateTime lastTrackSample;
        private double trackDistanceMetres;
        private readonly List<AgroChemGpsPoint> gpsTrackPoints = new List<AgroChemGpsPoint>();
        private bool gpsTrackNeedsNewSegment;
        private bool gpsAreaEstimateApplied;
        private bool isSettingGpsEstimatedArea;

        private const decimal BoomWidthMeters = 24m;

        public AgroChemForm(FormGPS owner)
        {
            gps = owner ?? throw new ArgumentNullException(nameof(owner));
            Text = "AgroChem GPS – ewidencja zabiegów";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = true;
            MinimumSize = new System.Drawing.Size(600, 420);
            var workArea = Screen.FromControl(owner).WorkingArea;
            Width = Math.Min(900, Math.Max(600, workArea.Width - 24));
            Height = Math.Min(680, Math.Max(420, workArea.Height - 48));
            Font = new System.Drawing.Font("Tahoma", workArea.Width < 1200 ? 9.5F : 10.5F);
            BuildLayout();
            gps.AutoSteerStateChanged += OnAutoSteerStateChanged;
            FormClosing += (sender, args) =>
            {
                bool applicationIsClosing =
                    args.CloseReason == CloseReason.FormOwnerClosing ||
                    args.CloseReason == CloseReason.ApplicationExitCall ||
                    args.CloseReason == CloseReason.WindowsShutDown;

                if (!applicationIsClosing && (gpsMeasureActive || gpsMeasurePaused))
                {
                    args.Cancel = true;
                    MessageBox.Show(
                        "Pomiar GPS nie został zakończony. Najpierw zakończ pomiar przyciskiem „Zakończ pomiar” i zapisz zabieg. Zamknięcie okna w tej chwili przerwałoby niezapisany ślad.",
                        "Aktywny pomiar GPS",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
            };
            keyboardScrollTimer.Tick += (sender, args) =>
            {
                keyboardScrollTimer.Stop();
                ScrollKeyboardTargetIntoView();
            };
            FormClosed += (sender, args) =>
            {
                keyboardScrollTimer.Stop();
                gps.AutoSteerStateChanged -= OnAutoSteerStateChanged;
                gpsMeasureTimer.Stop();
                gpsStartWaitTimer.Stop();
            };
            RefreshGpsContext();
            RefreshCatalogStatus();
            RefreshMrirwDoseHint();
            Shown += async (sender, args) => await RefreshMrirwDataAsync();
            if (gps.isBtnAutoSteerOn) OnAutoSteerStateChanged(true);
        }

        private void BuildLayout()
        {
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(12),
                ColumnCount = 2,
                RowCount = 5,
                AutoScroll = true
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 66));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 34));
            for (int row = 0; row < 5; row++)
                root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            rootLayout = root;
            Controls.Add(root);

            var title = new Label
            {
                Text = "AGROCHEM GPS",
                AutoSize = true,
                Font = new System.Drawing.Font("Tahoma", 15F, System.Drawing.FontStyle.Bold),
                ForeColor = System.Drawing.Color.FromArgb(42, 90, 68),
                Margin = new Padding(3, 0, 3, 12)
            };
            root.Controls.Add(title, 0, 0);
            root.SetColumnSpan(title, 2);

            var context = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                ColumnCount = 1,
                RowCount = 6,
                BackColor = System.Drawing.Color.FromArgb(242, 247, 244),
                Padding = new Padding(10),
                Margin = new Padding(0, 0, 0, 12)
            };
            lblField.AutoSize = true;
            lblField.Font = new System.Drawing.Font("Tahoma", 11F, System.Drawing.FontStyle.Bold);
            lblPosition.AutoSize = true;
            context.Controls.Add(lblField, 0, 0);
            context.Controls.Add(lblPosition, 0, 1);
            lblSelectedGeoportalParcels.Font = new System.Drawing.Font("Tahoma", 10F, System.Drawing.FontStyle.Bold);
            lblSelectedGeoportalParcels.Text = "Działki opryskiwane: nie wybrano z Geoportalu";
            context.Controls.Add(lblSelectedGeoportalParcels, 0, 2);
            lblCatalog.AutoSize = true;
            context.Controls.Add(lblCatalog, 0, 3);
            lblMrirwDownload.Margin = new Padding(0, 7, 0, 2);
            prgMrirwDownload.Margin = new Padding(0, 2, 0, 2);
            context.Controls.Add(lblMrirwDownload, 0, 4);
            context.Controls.Add(prgMrirwDownload, 0, 5);
            context.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            context.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            root.Controls.Add(context, 0, 1);
            root.SetColumnSpan(context, 2);

            lblVerification.Text = "KONTROLA ETYKIETY: NIEPOTWIERDZONA. Wczytaj zweryfikowane dane MRiRW, wpisz dokładną uprawę, preparat, agrofag i BBCH, a następnie uruchom kontrolę. Wynik programu nie zastępuje etykiety.";
            lblVerification.AutoSize = true;
            lblVerification.MaximumSize = new System.Drawing.Size(Math.Max(400, ClientSize.Width - 48), 0);
            lblVerification.ForeColor = System.Drawing.Color.DarkRed;
            lblVerification.Font = new System.Drawing.Font("Tahoma", 10F, System.Drawing.FontStyle.Bold);
            lblVerification.Padding = new Padding(9);
            lblVerification.BackColor = System.Drawing.Color.FromArgb(255, 242, 232);
            root.Controls.Add(lblVerification, 0, 2);
            root.SetColumnSpan(lblVerification, 2);

            var fields = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                ColumnCount = 2,
                Padding = new Padding(0, 12, 0, 8)
            };
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32));
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 68));
            root.Controls.Add(fields, 0, 3);

            txtCrop.DropDownStyle = ComboBoxStyle.DropDownList;
            txtCrop.IntegralHeight = true;
            txtCrop.MaxDropDownItems = 4;
            txtCrop.Items.AddRange(new object[]
            {
                "Pszenica ozima",
                "Żyto ozime",
                "Rzepak",
                "Kukurydza"
            });
            txtCrop.SelectedIndex = 0;
            AddField(fields, "Uprawa", txtCrop, "wybierz uprawę z listy");
            txtProduct.DropDownStyle = ComboBoxStyle.DropDown;
            txtProduct.MaxDropDownItems = 12;
            txtProduct.IntegralHeight = true;
            txtProduct.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
            txtProduct.AutoCompleteSource = AutoCompleteSource.CustomSource;
            AddField(fields, "Preparat", txtProduct, "wpisz pierwszą literę — wybierz podpowiedź");
            AddField(fields, "Agrofag / cel zabiegu", txtTarget, "dokładna nazwa z etykiety");
            AddField(fields, "Faza BBCH", txtBbch, "np. 31");
            lblBbchHint.AutoSize = true;
            lblBbchHint.MaximumSize = new System.Drawing.Size(Math.Max(320, ClientSize.Width - 48), 0);
            lblBbchHint.ForeColor = System.Drawing.Color.DarkSlateBlue;
            lblBbchHint.Text = "Zakres BBCH z etykiety pojawi się po wybraniu preparatu, uprawy, celu i daty.";
            lblBbchHint.Margin = new Padding(3, 0, 3, 6);
            fields.Controls.Add(lblBbchHint, 0, fields.RowCount);
            fields.SetColumnSpan(lblBbchHint, 2);
            fields.RowCount++;
            fields.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            txtApplicationDate.Text = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            AddField(fields, "Data planowanego zabiegu", txtApplicationDate, "RRRR-MM-DD; domyślnie dzisiaj");
            txtCrop.TextChanged += (sender, args) => RefreshBbchLabelHint();
            txtProduct.TextChanged += (sender, args) => RefreshBbchLabelHint();
            txtTarget.TextChanged += (sender, args) => RefreshBbchLabelHint();
            txtCrop.TextChanged += (sender, args) => RefreshMrirwDoseHint();
            txtCrop.SelectedIndexChanged += (sender, args) => RefreshMrirwAutoComplete();
            txtProduct.TextChanged += (sender, args) => RefreshMrirwDoseHint();
            txtTarget.TextChanged += (sender, args) => RefreshMrirwDoseHint();
            txtApplicationDate.TextChanged += (sender, args) => RefreshBbchLabelHint();
            txtBbch.TextChanged += (sender, args) => RefreshBbchLabelHint();
            AddField(fields, "Powierzchnia (ha)", txtArea, "wpisz powierzchnię zabiegu");
            txtArea.TextChanged += (sender, args) =>
            {
                if (!isSettingGpsEstimatedArea) gpsAreaEstimateApplied = false;
            };
            AddField(fields, "Dawka na hektar", txtDose, "wartość z etykiety");
            lblDoseHint.AutoSize = true;
            lblDoseHint.MaximumSize = new System.Drawing.Size(Math.Max(320, ClientSize.Width - 48), 0);
            lblDoseHint.ForeColor = System.Drawing.Color.DarkSlateBlue;
            lblDoseHint.Text = "Dawka z rejestru MRiRW pojawi się po dopasowaniu preparatu, uprawy i agrofaga.";
            lblDoseHint.Margin = new Padding(3, 0, 3, 6);
            fields.Controls.Add(lblDoseHint, 0, fields.RowCount);
            fields.SetColumnSpan(lblDoseHint, 2);
            fields.RowCount++;
            fields.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            cmbDoseUnit.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbDoseUnit.Items.AddRange(new object[] { "l/ha", "kg/ha", "ml/ha", "g/ha" });
            cmbDoseUnit.SelectedIndex = 0;
            AddField(fields, "Jednostka dawki", cmbDoseUnit, null);
            txtWater.Text = "300"; // Default planned spray volume; user may edit per label/conditions.
            AddField(fields, "Woda (l/ha)", txtWater, "domyślnie 300 l/ha; zmień, jeśli etykieta wymaga inaczej");
            AddField(fields, "Rzeczywista szerokość oprysku (m)", txtEffectiveWidth, "domyślnie 24 m; zmień, jeśli faktyczna szerokość jest inna");
            txtEffectiveWidth.Text = "24";
            txtEffectiveWidth.Leave += (sender, args) =>
            {
                if (gps.isBtnAutoSteerOn && !gpsMeasureActive && !gpsMeasurePaused)
                    OnAutoSteerStateChanged(true);
            };
            gpsMeasurePanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = true,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0, 8, 0, 4),
                Padding = new Padding(0, 2, 0, 2)
            };
            btnGpsStart.Text = "Rozpocznij pomiar oprysku";
            btnGpsStart.Width = 220;
            btnGpsStart.Height = 42;
            btnGpsStart.Margin = new Padding(3, 3, 8, 3);
            btnGpsStop.Text = "Zakończ pomiar";
            btnGpsStop.Width = 160;
            btnGpsStop.Height = 42;
            btnGpsStop.Margin = new Padding(3);
            btnGpsPause.Text = "Wstrzymaj";
            btnGpsPause.Width = 130;
            btnGpsPause.Height = 42;
            btnGpsPause.Margin = new Padding(3);
            btnGpsStart.Click += (sender, args) => StartGpsSprayMeasure();
            btnGpsStop.Click += (sender, args) => StopGpsSprayMeasure();
            btnGpsPause.Click += (sender, args) => PauseGpsSprayMeasure();
            btnGpsStop.Enabled = false;
            btnGpsPause.Enabled = false;
            btnToggleMeasureView = new Button { Text = "Tryb pomiaru", Width = 170, Height = 42 };
            btnToggleMeasureView.Margin = new Padding(3);
            btnToggleMeasureView.Click += (sender, args) => ToggleMeasureView();
            gpsMeasurePanel.Controls.Add(btnToggleMeasureView);
            gpsMeasurePanel.Controls.Add(btnGpsStart);
            gpsMeasurePanel.Controls.Add(btnGpsPause);
            gpsMeasurePanel.Controls.Add(btnGpsStop);
            // The GPS measurement controls are placed in the fixed bottom dock below.
            lblGpsMeasure.AutoSize = true;
            lblGpsMeasure.MaximumSize = new System.Drawing.Size(Math.Max(320, ClientSize.Width - 48), 0);
            lblGpsMeasure.Text = "Pomiar GPS nieaktywny. Wpisz rzeczywistą szerokość oprysku.";
            lblGpsMeasure.Margin = new Padding(8, 8, 8, 12);
            lblGpsMeasure.Font = new System.Drawing.Font("Tahoma", 12F, System.Drawing.FontStyle.Bold);
            gpsMeasurePanel.Controls.Add(lblGpsMeasure);
            gpsMeasureTimer.Interval = 1000;
            gpsMeasureTimer.Tick += (sender, args) => SampleGpsSprayTrack();
            gpsStartWaitTimer.Interval = 1000;
            gpsStartWaitTimer.Tick += (sender, args) =>
            {
                if (!gps.isBtnAutoSteerOn || gpsMeasureActive || gpsMeasurePaused)
                {
                    gpsStartWaitTimer.Stop();
                    return;
                }
                OnAutoSteerStateChanged(true);
            };

            var resultPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                ColumnCount = 1,
                RowCount = 3,
                Padding = new Padding(0, 4, 0, 4)
            };
            lblResult.Text = "Wynik obliczeń pojawi się po wybraniu „Przelicz”.";
            lblResult.AutoSize = true;
            lblResult.Padding = new Padding(10);
            lblResult.Dock = DockStyle.Top;
            lblResult.BackColor = System.Drawing.Color.FromArgb(242, 247, 244);
            resultPanel.Controls.Add(lblResult, 0, 0);
            lstMrirwMatches.Dock = DockStyle.Top;
            lstMrirwMatches.Height = 115;
            lstMrirwMatches.IntegralHeight = false;
            lstMrirwMatches.SelectedIndexChanged += (s, e) => ApplySelectedMrirwMatch();
            resultPanel.Controls.Add(lstMrirwMatches, 0, 1);
            txtMrirwResults.Multiline = true;
            txtMrirwResults.ReadOnly = true;
            txtMrirwResults.ScrollBars = ScrollBars.Vertical;
            txtMrirwResults.Dock = DockStyle.Top;
            txtMrirwResults.Height = 125;
            txtMrirwResults.Font = new System.Drawing.Font("Consolas", 9F);
            txtMrirwResults.Text = "Baza zastosowań MRiRW: importuj oryginalny XLSX lub eksport CSV z oficjalnej wyszukiwarki. Wyszukuj po uprawie, preparacie lub agrofagu. To dane referencyjne, nie pełna etykieta.";
            resultPanel.Controls.Add(txtMrirwResults, 0, 2);
            root.Controls.Add(resultPanel, 0, 4);

            var btnClose = new Button { Text = "Zamknij", Width = 120, Height = 42 };
            var btnKeyboard = new Button { Text = "Klawiatura", Width = 130, Height = 42 };
            btnKeyboard.Click += (sender, args) => ShowTouchKeyboard();
            var btnTracks = new Button { Text = "Historia / ślad GPS", Width = 175, Height = 42 };
            btnTracks.Click += (sender, args) => { using (var viewer = new AgroChemTrackViewerForm(gps)) viewer.ShowDialog(this); };
            var btnExportRecords = new Button { Text = "EKSPORT CSV – zapisz ewidencję", Width = 245, Height = 48 };
            var btnExportXlsx = new Button { Text = "EKSPORT XLSX – zapisz ewidencję", Width = 245, Height = 48 };
            var btnReuseLast = new Button { Text = "Wczytaj ostatni zabieg", Width = 195, Height = 42 };
            var btnSave = new Button { Text = "Zapisz wpis", Width = 150, Height = 42 };
            var btnCalculate = new Button { Text = "Przelicz", Width = 130, Height = 42 };
            var btnImport = new Button { Text = "Importuj bazę etykiet CSV", Width = 220, Height = 46 };
            var btnValidate = new Button { Text = "Sprawdź etykietę", Width = 160, Height = 42 };
            var btnImportMrirw = new Button { Text = "IMPORT CSV MRiRW – WCZYTAJ PLIK", Width = 290, Height = 50 };
            var btnSearchMrirw = new Button { Text = "Szukaj w bazie MRiRW", Width = 185, Height = 42 };
            var btnInspectXlsx = new Button { Text = "Podejrzyj XLSX MRiRW", Width = 185, Height = 42 };
            var btnImportXlsx = new Button { Text = "Importuj XLSX MRiRW", Width = 190, Height = 46 };

            btnClose.Click += (s, e) => Close();
            btnCalculate.Click += (s, e) => Calculate();
            btnSave.Click += (s, e) => SaveRecord();
            btnImport.Click += (s, e) => ImportCatalog();
            btnValidate.Click += (s, e) => ValidateCurrentUse();
            btnImportMrirw.Click += (s, e) => ImportMrirwUseExport();
            btnSearchMrirw.Click += (s, e) => SearchMrirwUseExport();
            btnInspectXlsx.Click += (s, e) => InspectMrirwXlsx();
            btnImportXlsx.Click += (s, e) => ImportMrirwXlsx();
            btnFullMrirwUpdate.Click += async (s, e) => await DownloadFullMrirwDatabaseAsync();
            btnImportLabelZip.Click += (s, e) => ImportMrirwLabelZip();
            btnSearchLabelPdf.Click += (s, e) => SearchImportedLabelPdfs();
            btnOpenLabelPdf.Click += (s, e) => OpenBestLabelPdf();

            // Group secondary actions into tabs so the right side stays compact.
            var actionTabs = new TabControl
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(4, 8, 0, 4)
            };
            var tabLabels = new TabPage("Etykiety");
            var tabRecords = new TabPage("Ewidencja");
            var tabTools = new TabPage("Narzędzia");

            FlowLayoutPanel MakeActionPanel()
            {
                return new FlowLayoutPanel
                {
                    Dock = DockStyle.Fill,
                    AutoScroll = true,
                    WrapContents = false,
                    FlowDirection = FlowDirection.TopDown,
                    Padding = new Padding(5),
                    Margin = new Padding(0)
                };
            }

            var labelActions = MakeActionPanel();
            var recordActions = MakeActionPanel();
            var toolActions = MakeActionPanel();

            foreach (Button button in new[] { btnImportMrirw, btnFullMrirwUpdate, btnImportLabelZip,
                btnSearchLabelPdf, btnOpenLabelPdf, btnImportXlsx, btnImport, btnInspectXlsx,
                btnSearchMrirw, btnValidate })
            {
                button.Width = 245;
                button.Height = 48;
                button.Margin = new Padding(3, 3, 3, 6);
                labelActions.Controls.Add(button);
            }

            foreach (Button button in new[] { btnSave, btnCalculate, btnReuseLast, btnExportRecords, btnExportXlsx })
            {
                button.Width = 245;
                button.Height = 48;
                button.Margin = new Padding(3, 3, 3, 6);
                recordActions.Controls.Add(button);
            }

            foreach (Button button in new[] { btnKeyboard, btnTracks, btnClose })
            {
                button.Width = 245;
                button.Height = 48;
                button.Margin = new Padding(3, 3, 3, 6);
                toolActions.Controls.Add(button);
            }

            tabLabels.Controls.Add(labelActions);
            tabRecords.Controls.Add(recordActions);
            tabTools.Controls.Add(toolActions);
            actionTabs.TabPages.Add(tabLabels);
            actionTabs.TabPages.Add(tabRecords);
            actionTabs.TabPages.Add(tabTools);
            root.Controls.Add(actionTabs, 1, 3);
            root.SetRowSpan(actionTabs, 2);

            // Only the three spray-measurement controls remain fixed at the bottom.
            gpsMeasurePanel.Dock = DockStyle.Bottom;
            gpsMeasurePanel.WrapContents = false;
            gpsMeasurePanel.FlowDirection = FlowDirection.LeftToRight;
            gpsMeasurePanel.AutoSize = false;
            gpsMeasurePanel.Height = 112;
            gpsMeasurePanel.Padding = new Padding(4, 5, 4, 5);
            gpsMeasurePanel.BackColor = System.Drawing.SystemColors.Control;
            btnGpsStart.Width = 230;
            btnGpsPause.Width = 135;
            btnGpsStop.Width = 160;
            Controls.Add(gpsMeasurePanel);
            gpsMeasurePanel.BringToFront();
            BackColor = System.Drawing.SystemColors.Control;
            ForeColor = System.Drawing.SystemColors.ControlText;
            Font = new System.Drawing.Font("Tahoma", 9.5F);
            ApplyAgOpenControlStyle(this);
        }

        private void ToggleMeasureView()
        {
            compactMeasureView = !compactMeasureView;
            if (compactMeasureView)
            {
                rootLayout.Visible = false;
                gpsMeasurePanel.Dock = DockStyle.Fill;
                gpsMeasurePanel.FlowDirection = FlowDirection.TopDown;
                gpsMeasurePanel.WrapContents = false;
                gpsMeasurePanel.AutoSize = true;
                gpsMeasurePanel.Padding = new Padding(12);
                gpsMeasurePanel.BackColor = System.Drawing.SystemColors.Control;
                btnToggleMeasureView.Text = "Pełny widok";
                btnGpsStart.Width = 300;
                btnGpsStart.Height = 64;
                btnGpsPause.Width = 300;
                btnGpsPause.Height = 64;
                btnGpsStop.Visible = false;
                lblGpsMeasure.MaximumSize = new System.Drawing.Size(900, 0);
                lblGpsMeasure.Font = new System.Drawing.Font("Tahoma", 16F, System.Drawing.FontStyle.Bold);
                lblGpsMeasure.Margin = new Padding(8, 18, 8, 18);
            }
            else
            {
                rootLayout.Visible = true;
                gpsMeasurePanel.Dock = DockStyle.Bottom;
                gpsMeasurePanel.FlowDirection = FlowDirection.LeftToRight;
                gpsMeasurePanel.WrapContents = false;
                gpsMeasurePanel.AutoSize = false;
                gpsMeasurePanel.Height = 112;
                gpsMeasurePanel.Padding = new Padding(4, 5, 4, 5);
                btnToggleMeasureView.Text = "Tryb pomiaru";
                btnGpsStart.Width = 230;
                btnGpsStart.Height = 42;
                btnGpsPause.Width = 135;
                btnGpsPause.Height = 42;
                btnGpsStop.Visible = true;
                lblGpsMeasure.Font = new System.Drawing.Font("Tahoma", 9.5F, System.Drawing.FontStyle.Bold);
                lblGpsMeasure.Margin = new Padding(3, 2, 3, 8);
            }
            gpsMeasurePanel.BringToFront();
            PerformLayout();
        }

        private static void ApplyAgOpenControlStyle(Control parent)
        {
            foreach (Control control in parent.Controls)
            {
                if (control is Button button)
                {
                    button.FlatStyle = FlatStyle.Flat;
                    button.FlatAppearance.BorderSize = 0;
                    button.FlatAppearance.MouseOverBackColor = System.Drawing.SystemColors.ControlLight;
                    button.FlatAppearance.MouseDownBackColor = System.Drawing.SystemColors.ControlDark;
                    button.BackColor = System.Drawing.Color.Transparent;
                    button.ForeColor = System.Drawing.SystemColors.ControlText;
                    button.Font = new System.Drawing.Font("Tahoma", 10F, System.Drawing.FontStyle.Bold);
                    button.UseVisualStyleBackColor = false;
                    button.Cursor = Cursors.Hand;
                    button.Padding = new Padding(4);
                }
                else if (control is TabControl)
                {
                    control.Font = new System.Drawing.Font("Tahoma", 10F, System.Drawing.FontStyle.Bold);
                }
                else if (control is TabPage)
                {
                    control.BackColor = System.Drawing.SystemColors.Control;
                    control.ForeColor = System.Drawing.SystemColors.ControlText;
                }
                else if (control is Panel || control is TableLayoutPanel || control is FlowLayoutPanel)
                {
                    control.BackColor = System.Drawing.SystemColors.Control;
                }

                if (control.HasChildren)
                    ApplyAgOpenControlStyle(control);
            }
        }

        public void SetGeoportalParcels(IList<GeoportalClient.ParcelResult> parcels)
        {
            selectedGeoportalParcelIds.Clear();
            if (parcels != null)
            {
                foreach (GeoportalClient.ParcelResult parcel in parcels)
                {
                    string id = !string.IsNullOrWhiteSpace(parcel.ParcelId) ? parcel.ParcelId : parcel.ParcelNumber;
                    if (!string.IsNullOrWhiteSpace(id) && !selectedGeoportalParcelIds.Contains(id, StringComparer.OrdinalIgnoreCase))
                        selectedGeoportalParcelIds.Add(id);
                }
            }
            lblSelectedGeoportalParcels.Text = selectedGeoportalParcelIds.Count == 0
                ? "Działki opryskiwane: nie wybrano z Geoportalu"
                : "Działki opryskiwane (" + selectedGeoportalParcelIds.Count.ToString(CultureInfo.CurrentCulture) + "): " + string.Join(", ", selectedGeoportalParcelIds);
        }

        private void AddField(TableLayoutPanel table, string caption, Control input, string placeholder)
        {
            int row = table.RowCount++;
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            var label = new Label
            {
                Text = caption,
                Dock = DockStyle.Fill,
                TextAlign = System.Drawing.ContentAlignment.MiddleLeft,
                Font = new System.Drawing.Font("Tahoma", 10F, System.Drawing.FontStyle.Bold),
                AutoSize = false
            };
            input.Dock = DockStyle.Fill;
            input.Margin = new Padding(4, 5, 4, 5);
            if (input is TextBox textBox)
            {
                textBox.Font = new System.Drawing.Font("Tahoma", 11F);
                textBox.AccessibleDescription = placeholder ?? caption;
                textBox.Enter += (sender, args) => PrepareKeyboardFor(input);
            }
            else if (input is ComboBox comboBox)
            {
                comboBox.Font = new System.Drawing.Font("Tahoma", 11F);
                comboBox.AccessibleDescription = placeholder ?? caption;
                comboBox.Enter += (sender, args) => PrepareKeyboardFor(input);
            }
            table.Controls.Add(label, 0, row);
            table.Controls.Add(input, 1, row);
        }

        private void PrepareKeyboardFor(Control target)
        {
            lastKeyboardTarget = target;
            ShowTouchKeyboard();
            keyboardScrollTimer.Stop();
            keyboardScrollTimer.Start();
        }

        private void ScrollKeyboardTargetIntoView()
        {
            if (IsDisposed || rootLayout == null || lastKeyboardTarget == null ||
                lastKeyboardTarget.IsDisposed || !lastKeyboardTarget.Visible)
                return;

            // WinForms scrolls the active input into the visible portion of the
            // form after the Windows touch keyboard has appeared.
            rootLayout.ScrollControlIntoView(lastKeyboardTarget);
            lastKeyboardTarget.Focus();
        }

        private void ShowTouchKeyboard()
        {
            // Windows tablet touch keyboard. Keep the hardware-independent
            // on-screen keyboard available even when Windows does not auto-show it.
            try
            {
                if (Process.GetProcessesByName("TabTip").Length > 0) return;
                string tabTip = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles),
                    "Microsoft Shared", "Ink", "TabTip.exe");
                if (File.Exists(tabTip))
                {
                    Process.Start(new ProcessStartInfo { FileName = tabTip, UseShellExecute = true });
                    return;
                }
            }
            catch (Exception) { }

            try
            {
                if (Process.GetProcessesByName("osk").Length == 0)
                    Process.Start(new ProcessStartInfo { FileName = "osk.exe", UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Nie można uruchomić klawiatury ekranowej Windows: " + ex.Message,
                    "AgroChem GPS", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void OnAutoSteerStateChanged(bool enabled)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action<bool>(OnAutoSteerStateChanged), enabled); }
                catch (InvalidOperationException) { }
                return;
            }

            if (!enabled)
            {
                gpsStartWaitTimer.Stop();
                StopGpsSprayMeasure();
                return;
            }

            if (gpsMeasureActive || gpsMeasurePaused) return;

            // Keep checking until both the real working width and a valid GPS fix are available.
            if (!gpsStartWaitTimer.Enabled) gpsStartWaitTimer.Start();

            double width;
            if (!double.TryParse(txtEffectiveWidth.Text.Trim().Replace(',', '.'),
                NumberStyles.Float, CultureInfo.InvariantCulture, out width) || width <= 0 || width > 24)
            {
                lblGpsMeasure.Text = "AUTOPROWADZENIE WŁĄCZONE — wpisz rzeczywistą szerokość oprysku (m), aby rozpocząć zapis śladu.";
                return;
            }

            var position = gps.AppModel.CurrentLatLon;
            if (!IsValidGpsCoordinate(position.Latitude, position.Longitude))
            {
                lblGpsMeasure.Text = "AUTOPROWADZENIE WŁĄCZONE — oczekiwanie na poprawną pozycję GPS; zapis jeszcze nie ruszył.";
                return;
            }

            StartGpsSprayMeasure();
        }

        private void StartGpsSprayMeasure()
        {
            if (gpsMeasureActive) return;
            if (gpsMeasurePaused)
            {
                var resumePosition = gps.AppModel.CurrentLatLon;
                if (!IsValidGpsCoordinate(resumePosition.Latitude, resumePosition.Longitude))
                {
                    MessageBox.Show(this, "Brak poprawnej pozycji GPS. Nie można wznowić pomiaru.",
                        "Pomiar GPS", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                lastTrackLatitude = resumePosition.Latitude;
                lastTrackLongitude = resumePosition.Longitude;
                lastTrackSample = DateTime.Now;
                gpsTrackPoints.Add(new AgroChemGpsPoint { TimestampLocal = lastTrackSample, Latitude = lastTrackLatitude, Longitude = lastTrackLongitude, StartsNewSegment = true });
                gpsStartWaitTimer.Stop();
                gpsMeasurePaused = false;
                gpsMeasureActive = true;
                txtEffectiveWidth.Enabled = false;
                btnGpsStart.Enabled = false;
                btnGpsPause.Enabled = true;
                btnGpsStop.Enabled = true;
                btnGpsPause.Text = "Wstrzymaj";
                gpsMeasureTimer.Start();
                lblGpsMeasure.Text = "POMIAR WZNOWIONY — dystans z czasu pauzy jest pomijany.";
                return;
            }
            double width;
            if (!double.TryParse(txtEffectiveWidth.Text.Trim().Replace(',', '.'),
                NumberStyles.Float, CultureInfo.InvariantCulture, out width) || width <= 0 || width > 24)
            {
                MessageBox.Show(this, "Wpisz rzeczywistą szerokość oprysku od 0 do 24 m. Przy ręcznych sekcjach nie zakładaj automatycznie pełnych 24 m.",
                    "Pomiar GPS", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                txtEffectiveWidth.Focus();
                return;
            }

            var position = gps.AppModel.CurrentLatLon;
            if (!IsValidGpsCoordinate(position.Latitude, position.Longitude))
            {
                MessageBox.Show(this, "Brak poprawnej pozycji GPS. Poczekaj na ustalenie pozycji przed rozpoczęciem pomiaru.",
                    "Pomiar GPS", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            lastTrackLatitude = position.Latitude;
            lastTrackLongitude = position.Longitude;
            lastTrackSample = DateTime.Now;
            trackDistanceMetres = 0;
            gpsTrackPoints.Clear();
            gpsTrackPoints.Add(new AgroChemGpsPoint { TimestampLocal = lastTrackSample, Latitude = lastTrackLatitude, Longitude = lastTrackLongitude, StartsNewSegment = true });
            gpsStartWaitTimer.Stop();
            gpsMeasureActive = true;
            gpsMeasurePaused = false;
            txtEffectiveWidth.Enabled = false;
            btnGpsStart.Enabled = false;
            btnGpsPause.Enabled = true;
            btnGpsStop.Enabled = true;
            gpsMeasureTimer.Start();
            lblGpsMeasure.Text = "POMIAR AKTYWNY — potwierdzono ręcznie rozpoczęcie oprysku.";
        }

        private void SampleGpsSprayTrack()
        {
            if (!gpsMeasureActive) return;
            var position = gps.AppModel.CurrentLatLon;
            DateTime now = DateTime.Now;
            double elapsed = (now - lastTrackSample).TotalSeconds;
            if (!IsValidGpsCoordinate(position.Latitude, position.Longitude))
            {
                lastTrackSample = now;
                gpsTrackNeedsNewSegment = true;
                lblGpsMeasure.Text = "BRAK POPRAWNEGO GPS — dystans nie jest doliczany.";
                return;
            }

            if (gpsTrackNeedsNewSegment)
            {
                lastTrackLatitude = position.Latitude;
                lastTrackLongitude = position.Longitude;
                lastTrackSample = now;
                gpsTrackPoints.Add(new AgroChemGpsPoint { TimestampLocal = now, Latitude = position.Latitude, Longitude = position.Longitude, StartsNewSegment = true });
                gpsTrackNeedsNewSegment = false;
                lblGpsMeasure.Text = "GPS POWRÓCIŁ — rozpoczęto nowy odcinek śladu.";
                return;
            }

            if (elapsed <= 0 || elapsed > 10)
            {
                lastTrackLatitude = position.Latitude;
                lastTrackLongitude = position.Longitude;
                lastTrackSample = now;
                gpsTrackPoints.Add(new AgroChemGpsPoint { TimestampLocal = now, Latitude = position.Latitude, Longitude = position.Longitude, StartsNewSegment = true });
                lblGpsMeasure.Text = "PRZERWA W PRÓBKACH GPS — dystans nie jest doliczany; ślad rozpoczyna nowy odcinek.";
                return;
            }

            double segment = DistanceMetres(lastTrackLatitude, lastTrackLongitude, position.Latitude, position.Longitude);
            double maxPlausible = Math.Max(30.0, elapsed * 15.0);
            if (segment <= maxPlausible && segment >= 0.5)
            {
                trackDistanceMetres += segment;
                gpsTrackPoints.Add(new AgroChemGpsPoint { TimestampLocal = now, Latitude = position.Latitude, Longitude = position.Longitude, StartsNewSegment = false });
            }
            else if (segment > maxPlausible)
            {
                gpsTrackPoints.Add(new AgroChemGpsPoint { TimestampLocal = now, Latitude = position.Latitude, Longitude = position.Longitude, StartsNewSegment = true });
            }

            lastTrackLatitude = position.Latitude;
            lastTrackLongitude = position.Longitude;
            lastTrackSample = now;
            lblGpsMeasure.Text = string.Format(CultureInfo.CurrentCulture,
                "POMIAR AKTYWNY | dystans: {0:N0} m | szacunek: {1:N3} ha (bez korekty nakładek)",
                trackDistanceMetres, trackDistanceMetres * Convert.ToDouble(txtEffectiveWidth.Text.Trim().Replace(',', '.')) / 10000.0);
        }

        private void PauseGpsSprayMeasure()
        {
            if (!gpsMeasureActive) return;
            SampleGpsSprayTrack();
            gpsMeasureActive = false;
            gpsMeasurePaused = true;
            gpsMeasureTimer.Stop();
            btnGpsStart.Text = "Wznów pomiar";
            btnGpsStart.Enabled = true;
            btnGpsPause.Enabled = false;
            btnGpsStop.Enabled = true;
            lblGpsMeasure.Text = "POMIAR WSTRZYMANY — dystans zachowany; przejazd podczas pauzy nie jest liczony.";
        }

        private void StopGpsSprayMeasure()
        {
            if (!gpsMeasureActive && !gpsMeasurePaused) return;
            if (gpsMeasureActive) SampleGpsSprayTrack();
            gpsMeasureActive = false;
            gpsMeasurePaused = false;
            gpsMeasureTimer.Stop();
            btnGpsStart.Text = "Rozpocznij pomiar oprysku";
            txtEffectiveWidth.Enabled = true;
            btnGpsStart.Enabled = true;
            btnGpsPause.Enabled = false;
            btnGpsStop.Enabled = false;
            double width = Convert.ToDouble(txtEffectiveWidth.Text.Trim().Replace(',', '.'), CultureInfo.InvariantCulture);
            double estimatedArea = trackDistanceMetres * width / 10000.0;
            isSettingGpsEstimatedArea = true;
            txtArea.Text = estimatedArea.ToString("0.000", CultureInfo.InvariantCulture);
            isSettingGpsEstimatedArea = false;
            gpsAreaEstimateApplied = trackDistanceMetres > 0 && width > 0;
            string overlapDiagnostic = "analiza nakładek: brak danych";
            if (gpsTrackPoints.Count >= 2 && width > 0)
            {
                try
                {
                    AgroChemGpsOverlapAnalyzer.Result overlap =
                        AgroChemGpsOverlapAnalyzer.Analyze(gpsTrackPoints, width);
                    overlapDiagnostic = overlap.HasPotentialOverlap
                        ? "UWAGA: możliwe nakładanie pasów (" + overlap.PotentialOverlapPairs.ToString(CultureInfo.CurrentCulture) + " par, do " + overlap.MaximumPotentialOverlapWidthMetres.ToString("N1", CultureInfo.CurrentCulture) + " m szerokości)"
                        : "nie wykryto długich, równoległych nakładek";
                }
                catch
                {
                    overlapDiagnostic = "analiza nakładek niedostępna";
                }
            }
            lblGpsMeasure.Text = string.Format(CultureInfo.CurrentCulture,
                "POMIAR ZAKOŃCZONY | dystans: {0:N0} m | szacunek: {1:N3} ha (bez korekty nakładek) | {2}. Zweryfikuj powierzchnię i popraw ją przed zapisem.",
                trackDistanceMetres, estimatedArea, overlapDiagnostic);
        }

        private static bool IsValidGpsCoordinate(double latitude, double longitude)
        {
            return !double.IsNaN(latitude) && !double.IsInfinity(latitude) && latitude >= -90 && latitude <= 90 &&
                !double.IsNaN(longitude) && !double.IsInfinity(longitude) && longitude >= -180 && longitude <= 180 &&
                (latitude != 0 || longitude != 0);
        }

        private static double DistanceMetres(double lat1, double lon1, double lat2, double lon2)
        {
            const double earthRadius = 6371000.0;
            double toRadians = Math.PI / 180.0;
            double dLat = (lat2 - lat1) * toRadians;
            double dLon = (lon2 - lon1) * toRadians;
            double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                Math.Cos(lat1 * toRadians) * Math.Cos(lat2 * toRadians) *
                Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
            return earthRadius * 2.0 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1.0 - a));
        }

        private void RefreshGpsContext()
        {
            string fieldName = string.IsNullOrWhiteSpace(gps.displayFieldName) ? "(brak aktywnego pola)" : gps.displayFieldName;
            lblField.Text = "Pole AgOpenGPS: " + fieldName + "    |    Szerokość opryskiwacza: 24 m";
            var position = gps.AppModel.CurrentLatLon;
            lblPosition.Text = string.Format(CultureInfo.CurrentCulture,
                "Pozycja GPS: {0:F6}, {1:F6}", position.Latitude, position.Longitude);
        }

        private void ValidateCurrentUse()
        {
            if (string.IsNullOrWhiteSpace(txtCrop.Text) || string.IsNullOrWhiteSpace(txtProduct.Text) || string.IsNullOrWhiteSpace(txtTarget.Text))
            {
                MessageBox.Show(this, "Wpisz uprawę, preparat i agrofag/cel dokładnie jak w etykiecie.", "Kontrola etykiety", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            decimal dose;
            if (!TryReadDecimal(txtDose, "dawka", out dose) || dose <= 0m) return;

            int bbch;
            int? bbchValue = null;
            if (!string.IsNullOrWhiteSpace(txtBbch.Text))
            {
                if (!int.TryParse(txtBbch.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out bbch) || bbch < 0 || bbch > 99)
                {
                    MessageBox.Show(this, "BBCH musi być liczbą całkowitą od 0 do 99.", "Kontrola etykiety", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    txtBbch.Focus();
                    return;
                }
                bbchValue = bbch;
            }

            IList<AgroChemLabelUse> catalog;
            try { catalog = AgroChemLabelCatalog.Load(); }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Nie można odczytać bazy etykiet: " + ex.Message, "Kontrola etykiety", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            var matches = new List<AgroChemLabelUse>();
            foreach (var item in catalog)
            {
                if (string.Equals(item.ProductName == null ? "" : item.ProductName.Trim(), txtProduct.Text.Trim(), StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(item.Crop == null ? "" : item.Crop.Trim(), txtCrop.Text.Trim(), StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(item.Target == null ? "" : item.Target.Trim(), txtTarget.Text.Trim(), StringComparison.OrdinalIgnoreCase))
                    matches.Add(item);
            }

            if (matches.Count != 1)
            {
                lblVerification.Text = matches.Count == 0
                    ? "KONTROLA: BRAK DOKŁADNEGO ZASTOSOWANIA W LOKALNEJ BAZIE. Nie potwierdzono możliwości użycia."
                    : "KONTROLA: ZNALEZIONO WIĘCEJ NIŻ JEDEN PASUJĄCY REKORD. Doprecyzuj dane źródłowe; niczego nie zatwierdzono.";
                lblVerification.ForeColor = System.Drawing.Color.DarkRed;
                return;
            }

            DateTime applicationDate;
            if (!DateTime.TryParseExact(txtApplicationDate.Text.Trim(), "yyyy-MM-dd",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out applicationDate))
            {
                MessageBox.Show(this, "Datę zabiegu wpisz w formacie RRRR-MM-DD.", "Kontrola etykiety", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                txtApplicationDate.Focus();
                return;
            }

            IList<AgroChemRecord> history;
            try { history = AgroChemRecordStore.LoadAll(); }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Nie można odczytać historii zabiegów: " + ex.Message, "Kontrola etykiety", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            var previousApplications = AgroChemLabelValidator.FindPreviousApplications(
                history, gps.displayFieldName, txtCrop.Text.Trim(), txtProduct.Text.Trim(), applicationDate);

            var request = new AgroChemValidationRequest
            {
                ProductName = txtProduct.Text.Trim(),
                Crop = txtCrop.Text.Trim(),
                Target = txtTarget.Text.Trim(),
                DoseUnit = Convert.ToString(cmbDoseUnit.SelectedItem, CultureInfo.InvariantCulture),
                DosePerHa = dose,
                ApplicationDate = applicationDate.Date,
                Bbch = bbchValue,

                PreviousApplications = previousApplications
            };
            var result = AgroChemLabelValidator.Validate(request, matches[0]);
            var lines = new List<string>();
            foreach (var issue in result.Issues) lines.Add((issue.IsBlocking ? "BLOKUJĄCE: " : "UWAGA: ") + issue.Message);
            if (lines.Count == 0) lines.Add("Dane wejściowe odpowiadają zaimportowanemu rekordowi.");
            lines.Add("Źródło: " + result.SourceTitle);
            lines.Add("Wersja etykiety: " + result.LabelVersion);
            lines.Add("Data pobrania źródła: " + (result.SourceRetrievedOn.HasValue ? result.SourceRetrievedOn.Value.ToString("yyyy-MM-dd") : "brak"));
            lblVerification.Text = "WYNIK: " + result.Status + "\r\n" + string.Join("\r\n", lines);
            lblVerification.ForeColor = result.Status == "RULES_MATCH_LABEL_DATA" ? System.Drawing.Color.DarkGreen : System.Drawing.Color.DarkRed;
        }

        private async System.Threading.Tasks.Task DownloadFullMrirwDatabaseAsync()
        {
            btnFullMrirwUpdate.Enabled = false;
            btnFullMrirwUpdate.Text = "POBIERANIE BAZY MRiRW…";
            lblCatalog.Text = "MRiRW: pobieranie zastosowań, rejestru oraz archiwum etykiet i decyzji…";
            try
            {
                prgMrirwDownload.Style = ProgressBarStyle.Marquee;
                prgMrirwDownload.MarqueeAnimationSpeed = 25;
                prgMrirwDownload.Value = 0;
                lblMrirwDownload.Text = "Łączenie z MRiRW…";
                var progress = new System.Progress<AgroChemMrirwDownloadProgress>(UpdateMrirwDownloadProgress);
                var bundle = await AgroChemMrirwAutoSync.DownloadFullBundleAsync(progress);
                AgroChemMrirwCatalog.Replace(bundle.UseRecords, bundle.ProductNames);
                RefreshCatalogStatus();
                RefreshMrirwDoseHint();
                txtMrirwResults.Text =
                    "AKTUALIZACJA MRiRW ZAKOŃCZONA\r\n" +
                    "Rekordy zastosowań zaimportowane: " + bundle.UseRecords.Count.ToString(CultureInfo.CurrentCulture) + "\r\n" +
                    "Preparaty z pełnego rejestru: " + bundle.RegisterProductCount.ToString(CultureInfo.CurrentCulture) + "\r\n" +
                    "Plik zastosowań XLSX: " + (bundle.UseWorkbookBytes / 1024).ToString("N0", CultureInfo.CurrentCulture) + " KB\r\n" +
                    "Rejestr środków XLSX: " + (bundle.RegisterWorkbookBytes / 1024).ToString("N0", CultureInfo.CurrentCulture) + " KB\r\n" +
                    "Archiwum etykiet/zezwoleń/decyzji ZIP: " + (bundle.LabelsArchiveBytes / 1024 / 1024).ToString("N1", CultureInfo.CurrentCulture) + " MB\r\n" +
                    "PDF w archiwum: " + bundle.LabelPdfCount.ToString(CultureInfo.CurrentCulture) + "\r\n" +
                    "PDF z tekstem w indeksie: " + bundle.LabelTextCount.ToString(CultureInfo.CurrentCulture) + "\r\n" +
                    "Puste/nieczytelne PDF: " + bundle.LabelEmptyCount.ToString(CultureInfo.CurrentCulture) + "\r\n" +
                    "Błędy odczytu PDF: " + bundle.LabelErrorCount.ToString(CultureInfo.CurrentCulture) + "\r\n" +
                    "Znaki tekstu: " + bundle.LabelTextCharacters.ToString("N0", CultureInfo.CurrentCulture) + "\r\n" +
                    (string.IsNullOrWhiteSpace(bundle.LabelIndexError) ? "Indeks etykiet zaktualizowano automatycznie.\r\n" : "Błąd indeksowania PDF: " + bundle.LabelIndexError + "\r\n") +
                    "Pliki źródłowe zapisano w: " + bundle.Folder + "\r\n\r\n" +
                    "Uwaga: indeks PDF służy do wyszukiwania treści. Nie jest automatycznie zweryfikowaną bazą dawek, BBCH, liczby zabiegów, odstępów ani karencji.";
                MessageBox.Show(this,
                    "Pobrano trzy oficjalne zestawy MRiRW. Zaimportowano " +
                    bundle.UseRecords.Count.ToString(CultureInfo.CurrentCulture) +
                    " rekordów zastosowań. Indeks etykiet PDF: " +
                    bundle.LabelTextCount.ToString(CultureInfo.CurrentCulture) + " dokumentów z tekstem.",
                    "Aktualizacja MRiRW", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                RefreshCatalogStatus();
                lblCatalog.Text += " | Aktualizacja pełnej bazy nieudana: " + ex.Message;
                MessageBox.Show(this, "Nie udało się pobrać pełnej bazy MRiRW.\r\n" + ex.Message +
                    "\r\nPoprzednia lokalna baza zastosowań pozostaje bez zmian.",
                    "Aktualizacja MRiRW", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                prgMrirwDownload.Style = ProgressBarStyle.Blocks;
                prgMrirwDownload.MarqueeAnimationSpeed = 0;
                btnFullMrirwUpdate.Enabled = true;
                btnFullMrirwUpdate.Text = "POBIERZ I AKTUALIZUJ CAŁĄ BAZĘ MRiRW";
            }
        }

        private void UpdateMrirwDownloadProgress(AgroChemMrirwDownloadProgress progress)
        {
            if (progress == null || IsDisposed) return;
            lblMrirwDownload.Text = progress.Stage ?? "Aktualizacja MRiRW…";
            if (progress.TotalBytes.HasValue && progress.TotalBytes.Value > 0)
            {
                prgMrirwDownload.Style = ProgressBarStyle.Blocks;
                prgMrirwDownload.MarqueeAnimationSpeed = 0;
                int percent = (int)Math.Min(100L, progress.BytesReceived * 100L / progress.TotalBytes.Value);
                prgMrirwDownload.Value = Math.Max(0, Math.Min(100, percent));
                lblMrirwDownload.Text += " — " +
                    (progress.BytesReceived / 1024d / 1024d).ToString("N1", CultureInfo.CurrentCulture) + " / " +
                    (progress.TotalBytes.Value / 1024d / 1024d).ToString("N1", CultureInfo.CurrentCulture) + " MB (" +
                    percent.ToString(CultureInfo.CurrentCulture) + "%)";
            }
            else
            {
                prgMrirwDownload.Style = ProgressBarStyle.Marquee;
                prgMrirwDownload.MarqueeAnimationSpeed = 25;
            }
        }

        private void SearchImportedLabelPdfs()
        {
            string folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AgOpenGPS", "AgroChem", "MRiRW", "LabelsText");
            if (!Directory.Exists(folder))
            {
                MessageBox.Show(this, "Najpierw zaimportuj archiwum etykiet MRiRW ZIP.",
                    "Wyszukiwanie etykiet", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string product = (txtProduct.Text ?? "").Trim();
            string crop = (txtCrop.Text ?? "").Trim();
            string target = (txtTarget.Text ?? "").Trim();
            if (product.Length < 2)
            {
                MessageBox.Show(this, "Wpisz nazwę preparatu (co najmniej 2 znaki).",
                    "Wyszukiwanie etykiet", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            btnOpenLabelPdf.Enabled = false;
            bestLabelPdfPath = null;
            var matches = new List<Tuple<int, string, string>>();
            foreach (string file in Directory.GetFiles(folder, "*.txt"))
            {
                string content;
                try { content = File.ReadAllText(file); }
                catch { continue; }
                // Normalize Polish diacritics for matching while preserving
                // one UTF-16 character per input character so snippet offsets
                // still point into the original PDF text.
                string searchableContent = NormalizeLabelSearchText(content);
                string searchableProduct = NormalizeLabelSearchText(product);
                string searchableCrop = NormalizeLabelSearchText(crop);
                string searchableTarget = NormalizeLabelSearchText(target);
                int productAt = searchableContent.IndexOf(searchableProduct, StringComparison.Ordinal);
                if (productAt < 0) continue;

                int score = 1;
                if (searchableCrop.Length > 0 && searchableContent.IndexOf(searchableCrop, StringComparison.Ordinal) >= 0) score++;
                if (searchableTarget.Length > 0 && searchableContent.IndexOf(searchableTarget, StringComparison.Ordinal) >= 0) score++;
                int start = Math.Max(0, productAt - 180);
                int length = Math.Min(content.Length - start, 520);
                string snippet = content.Substring(start, length).Replace("\r", " ").Replace("\n", " ");
                matches.Add(Tuple.Create(score, Path.GetFileName(file), snippet));
            }

            var ordered = matches.OrderByDescending(x => x.Item1).ThenBy(x => x.Item2).Take(8).ToList();
            var lines = new List<string>
            {
                "WYNIKI WYSZUKIWANIA W TEKSTACH ETYKIET MRiRW",
                "Preparat: " + product,
                "Uprawa: " + (crop.Length == 0 ? "(nie podano)" : crop),
                "Agrofag/cel: " + (target.Length == 0 ? "(nie podano)" : target),
                "Znalezione dokumenty: " + matches.Count.ToString(CultureInfo.CurrentCulture),
                ""
            };
            foreach (var item in ordered)
            {
                lines.Add("[" + item.Item1.ToString(CultureInfo.CurrentCulture) + "/3] " + item.Item2);
                lines.Add(item.Item3);
                lines.Add("");
            }
            if (matches.Count == 0)
                lines.Add("Nie znaleziono nazwy preparatu w zaimportowanych dokumentach.");
            lines.Add("Wyniki są wyszukiwaniem pełnotekstowym. Przed zabiegiem trzeba otworzyć oryginalną etykietę i zweryfikować pełne warunki stosowania.");
            txtMrirwResults.Text = string.Join("\r\n", lines);

            if (ordered.Count > 0)
            {
                string textName = Path.GetFileNameWithoutExtension(ordered[0].Item2);
                string pdfPath = Path.Combine(folder, "OriginalPdf", textName + ".pdf");
                if (File.Exists(pdfPath))
                {
                    bestLabelPdfPath = pdfPath;
                    btnOpenLabelPdf.Enabled = true;
                }
                else
                {
                    lines.Add("");
                    lines.Add("Brak zachowanego oryginału PDF. Zaimportuj ponownie archiwum MRiRW w tej wersji programu.");
                    txtMrirwResults.Text = string.Join("\r\n", lines);
                }
            }
        }

        private static string NormalizeLabelSearchText(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            var chars = value.ToLowerInvariant().ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                switch (chars[i])
                {
                    case 'ą': chars[i] = 'a'; break;
                    case 'ć': chars[i] = 'c'; break;
                    case 'ę': chars[i] = 'e'; break;
                    case 'ł': chars[i] = 'l'; break;
                    case 'ń': chars[i] = 'n'; break;
                    case 'ó': chars[i] = 'o'; break;
                    case 'ś': chars[i] = 's'; break;
                    case 'ź':
                    case 'ż': chars[i] = 'z'; break;
                }
            }
            return new string(chars);
        }

        private void OpenBestLabelPdf()
        {
            if (string.IsNullOrWhiteSpace(bestLabelPdfPath) || !File.Exists(bestLabelPdfPath))
            {
                btnOpenLabelPdf.Enabled = false;
                MessageBox.Show(this, "Nie znaleziono oryginalnego pliku PDF. Zaimportuj ponownie archiwum etykiet MRiRW.",
                    "Otwieranie etykiety", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = bestLabelPdfPath,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Nie udało się otworzyć etykiety PDF: " + ex.Message,
                    "Otwieranie etykiety", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void ImportMrirwLabelZip()
        {
            using (var dialog = new OpenFileDialog())
            {
                dialog.Title = "Wybierz archiwum etykiet MRiRW ZIP";
                dialog.Filter = "Archiwum ZIP (*.zip)|*.zip";
                dialog.CheckFileExists = true;
                dialog.Multiselect = false;
                if (dialog.ShowDialog(this) != DialogResult.OK) return;

                btnImportLabelZip.Enabled = false;
                btnImportLabelZip.Text = "ODCZYT ETYKIET PDF…";
                try
                {
                    var imported = AgroChemLabelArchiveImporter.Import(dialog.FileName);
                    txtMrirwResults.Text =
                        "INDEKS ETYKIET MRiRW UTWORZONY\r\n" +
                        "Pliki PDF w archiwum: " + imported.PdfCount.ToString(CultureInfo.CurrentCulture) + "\r\n" +
                        "Pliki z wyodrębnionym tekstem: " + imported.TextCount.ToString(CultureInfo.CurrentCulture) + "\r\n" +
                        "Puste/bez tekstu: " + imported.EmptyCount.ToString(CultureInfo.CurrentCulture) + "\r\n" +
                        "Błędy odczytu lub zapisu PDF: " + imported.ErrorCount.ToString(CultureInfo.CurrentCulture) + "\r\n" +
                        "Wyodrębnione znaki: " + imported.TextCharacters.ToString("N0", CultureInfo.CurrentCulture) + "\r\n" +
                        "Lokalizacja: " + imported.Folder + "\r\n\r\n" +
                        (imported.Errors != null && imported.Errors.Count > 0
                            ? "Przykładowe błędy:\r\n" + string.Join("\r\n", imported.Errors.Take(8)) + "\r\n\r\n"
                            : "") +
                        "To indeks tekstowy dokumentów. Reguły dawek, BBCH, liczby zabiegów, odstępów i karencji wymagają osobnej weryfikacji; sam import nie zatwierdza zabiegu.";
                    lblCatalog.Text = "Etykiety MRiRW: zaimportowano tekst " +
                        imported.TextCount.ToString(CultureInfo.CurrentCulture) + " dokumentów PDF.";
                    MessageBox.Show(this,
                        "Odczytano tekst z " + imported.TextCount.ToString(CultureInfo.CurrentCulture) +
                        " dokumentów PDF. Indeks jest zapisany lokalnie.",
                        "Import etykiet MRiRW", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Nie udało się zaimportować etykiet MRiRW ZIP.\r\n" + ex.Message,
                        "Import etykiet MRiRW", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                finally
                {
                    btnImportLabelZip.Enabled = true;
                    btnImportLabelZip.Text = "IMPORTUJ ETYKIETY MRiRW ZIP";
                }
            }
        }

        private void ImportMrirwXlsx()
        {
            using (var dialog = new OpenFileDialog())
            {
                dialog.Title = "Wybierz oryginalny plik XLSX MRiRW";
                dialog.Filter = "Skoroszyty Excel (*.xlsx)|*.xlsx";
                dialog.CheckFileExists = true;
                dialog.Multiselect = false;
                if (dialog.ShowDialog(this) != DialogResult.OK) return;

                AgroChemMrirwImportResult imported;
                try
                {
                    using (var stream = new FileStream(dialog.FileName, FileMode.Open, FileAccess.Read, FileShare.Read))
                        imported = AgroChemMrirwUseImporter.ImportXlsx(stream, DateTime.Today);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Nie udało się zaimportować XLSX MRiRW: " + ex.Message,
                        "AgroChem GPS", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                if (imported.Records.Count == 0)
                {
                    MessageBox.Show(this, "Nie znaleziono poprawnych rekordów.\r\n" + string.Join("\r\n", imported.Errors),
                        "Import XLSX MRiRW", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                string summary = "Zaimportowane rekordy zastosowań: " + imported.Records.Count.ToString(CultureInfo.CurrentCulture) +
                    "\r\nOdrzucone wiersze: " + imported.Errors.Count.ToString(CultureInfo.CurrentCulture) +
                    "\r\nData importu: " + DateTime.Today.ToString("yyyy-MM-dd") +
                    "\r\n\r\nDane pochodzą z wyszukiwarki MRiRW i nie zastępują pełnej etykiety. Poprzednia baza zostanie zarchiwizowana.\r\n\r\nKontynuować?";
                if (imported.Errors.Count > 0) summary += "\r\n\r\nBłędy:\r\n" + string.Join("\r\n", imported.Errors);
                if (MessageBox.Show(this, summary, "Potwierdź import XLSX", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;

                try
                {
                    AgroChemMrirwCatalog.Replace(imported.Records);
                    txtMrirwResults.Text = "Zaimportowano " + imported.Records.Count.ToString(CultureInfo.CurrentCulture) +
                        " rekordów z pliku XLSX MRiRW. Dane są referencyjne i nie zatwierdzają zabiegu.";
                    RefreshCatalogStatus();
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Nie udało się zapisać lokalnej bazy MRiRW: " + ex.Message,
                        "AgroChem GPS", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void InspectMrirwXlsx()
        {
            using (var dialog = new OpenFileDialog())
            {
                dialog.Title = "Wybierz oryginalny plik XLSX MRiRW";
                dialog.Filter = "Skoroszyty Excel (*.xlsx)|*.xlsx";
                dialog.CheckFileExists = true;
                if (dialog.ShowDialog(this) != DialogResult.OK) return;

                AgroChemXlsxInspectionResult inspection;
                try
                {
                    using (var stream = new FileStream(dialog.FileName, FileMode.Open, FileAccess.Read, FileShare.Read))
                        inspection = AgroChemXlsxInspector.Inspect(stream, 8, 20);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Nie udało się odczytać skoroszytu: " + ex.Message,
                        "Podgląd XLSX MRiRW", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                var output = new StringBuilder();
                output.AppendLine("PODGLĄD STRUKTURY XLSX — bez importowania danych");
                output.AppendLine("Arkusze: " + inspection.Sheets.Count.ToString(CultureInfo.CurrentCulture));
                output.AppendLine("Pokazano maksymalnie 8 pierwszych wierszy i 20 kolumn każdego arkusza.");
                output.AppendLine("Najpierw sprawdzamy rzeczywiste nagłówki i układ pliku. Podgląd nie zatwierdza zastosowania środka.");
                output.AppendLine();
                foreach (var sheet in inspection.Sheets)
                {
                    output.AppendLine("=== ARKUSZ: " + sheet.Name + " ===");
                    foreach (var row in sheet.Rows)
                        output.AppendLine(string.Join(" | ", row.Select(x => (x ?? "").Replace("\r", " ").Replace("\n", " "))));
                    output.AppendLine();
                }
                if (inspection.Errors.Count > 0)
                    output.AppendLine("BŁĘDY:\r\n" + string.Join("\r\n", inspection.Errors));
                txtMrirwResults.Text = output.ToString();
            }
        }

        private void ImportMrirwUseExport()
        {
            using (var dialog = new OpenFileDialog())
            {
                dialog.Title = "Wybierz eksport CSV z oficjalnej wyszukiwarki zastosowań MRiRW";
                dialog.Filter = "Pliki CSV (*.csv)|*.csv|Wszystkie pliki (*.*)|*.*";
                dialog.CheckFileExists = true;
                dialog.Multiselect = false;
                if (dialog.ShowDialog(this) != DialogResult.OK) return;

                AgroChemMrirwImportResult imported;
                try
                {
                    using (var stream = new FileStream(dialog.FileName, FileMode.Open, FileAccess.Read, FileShare.Read))
                        imported = AgroChemMrirwUseImporter.Import(stream, DateTime.Today);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Nie udało się odczytać eksportu MRiRW: " + ex.Message,
                        "AgroChem GPS", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                if (imported.Records.Count == 0)
                {
                    MessageBox.Show(this, "Nie znaleziono poprawnych rekordów.\r\n" + string.Join("\r\n", imported.Errors),
                        "Import MRiRW", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                string summary = "Rekordy zastosowań: " + imported.Records.Count.ToString(CultureInfo.CurrentCulture) +
                    "\r\nOdrzucone wiersze: " + imported.Errors.Count.ToString(CultureInfo.CurrentCulture) +
                    "\r\nData pobrania/importu: " + DateTime.Today.ToString("yyyy-MM-dd") +
                    "\r\n\r\nImport zastąpi poprzedni lokalny zestaw danych wyszukiwarki. Poprzednia wersja zostanie zarchiwizowana.";
                if (imported.Errors.Count > 0) summary += "\r\n\r\nBłędy:\r\n" + string.Join("\r\n", imported.Errors);
                summary += "\r\n\r\nKontynuować?";
                if (MessageBox.Show(this, summary, "Potwierdź import MRiRW", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;

                try
                {
                    AgroChemMrirwCatalog.Replace(imported.Records);
                    txtMrirwResults.Text = "Zaimportowano " + imported.Records.Count.ToString(CultureInfo.CurrentCulture) +
                        " rekordów referencyjnych. Wpisz uprawę, preparat lub agrofag i wybierz „Szukaj MRiRW”.";
                    RefreshCatalogStatus();
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Nie udało się zapisać lokalnej bazy MRiRW: " + ex.Message,
                        "AgroChem GPS", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void SearchMrirwUseExport()
        {
            string crop = txtCrop.Text.Trim();
            string product = txtProduct.Text.Trim();
            string target = txtTarget.Text.Trim();
            if (crop.Length == 0 && product.Length == 0 && target.Length == 0)
            {
                MessageBox.Show(this, "Wpisz przynajmniej uprawę, preparat lub agrofaga.", "Wyszukiwarka MRiRW",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            IList<AgroChemMrirwUseRecord> records;
            try { records = AgroChemMrirwCatalog.Load(); }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Nie można odczytać lokalnej bazy MRiRW: " + ex.Message,
                    "Wyszukiwarka MRiRW", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            var matches = records.Where(x =>
                CropMatches(x.Crop, crop) &&
                (product.Length == 0 || ContainsText(x.ProductName, product)) &&
                (target.Length == 0 || ContainsText(x.Target, target)))
                .Take(100).ToList();

            if (matches.Count == 0)
            {
                currentMrirwMatches = new List<AgroChemMrirwUseRecord>();
                lstMrirwMatches.Items.Clear();
                txtMrirwResults.Text = "Brak wyników dla podanych kryteriów w lokalnym eksporcie MRiRW.";
                return;
            }

            currentMrirwMatches = matches;
            lstMrirwMatches.BeginUpdate();
            try
            {
                lstMrirwMatches.Items.Clear();
                foreach (var item in matches)
                    lstMrirwMatches.Items.Add(item.ProductName + " | " + item.Crop + " | " + item.Target);
            }
            finally { lstMrirwMatches.EndUpdate(); }
            lstMrirwMatches.SelectedIndex = 0;
            txtMrirwResults.Text = "Wybierz pozycję z listy. Program uzupełni uprawę, preparat i agrofaga. Dawka pozostaje do ręcznego potwierdzenia na podstawie aktualnej etykiety.";
            lblVerification.Text = "WYSZUKIWARKA MRiRW: znaleziono " + matches.Count.ToString(CultureInfo.CurrentCulture) +
                " pozycji. To dane referencyjne, nie pełna etykieta i nie potwierdzenie dopuszczenia zabiegu.";
            lblVerification.ForeColor = System.Drawing.Color.DarkRed;
        }

        private void RefreshBbchLabelHint()
        {
            if (lblBbchHint == null) return;

            string product = (txtProduct.Text ?? "").Trim();
            string crop = (txtCrop.Text ?? "").Trim();
            string target = (txtTarget.Text ?? "").Trim();
            DateTime applicationDate;
            if (product.Length == 0 || crop.Length == 0 || target.Length == 0 ||
                !DateTime.TryParseExact((txtApplicationDate.Text ?? "").Trim(), "yyyy-MM-dd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out applicationDate))
            {
                lblBbchHint.Text = "Zakres BBCH z etykiety pojawi się po wybraniu preparatu, uprawy, celu i poprawnej daty.";
                lblBbchHint.ForeColor = System.Drawing.Color.DarkSlateBlue;
                return;
            }

            try
            {
                var matches = AgroChemLabelCatalog.Load().Where(item =>
                    string.Equals((item.ProductName ?? "").Trim(), product, StringComparison.OrdinalIgnoreCase) &&
                    CropMatches(item.Crop, crop) &&
                    string.Equals((item.Target ?? "").Trim(), target, StringComparison.OrdinalIgnoreCase)).ToList();

                if (matches.Count != 1)
                {
                    lblBbchHint.Text = matches.Count == 0
                        ? "Brak dokładnego rekordu etykiety z zakresem BBCH. Nie można podpowiedzieć fazy."
                        : "Znaleziono kilka pasujących rekordów etykiety. Zakres BBCH nie został wybrany.";
                    lblBbchHint.ForeColor = System.Drawing.Color.DarkRed;
                    return;
                }

                AgroChemLabelUse use = matches[0];
                if (!use.MinimumBbch.HasValue || !use.MaximumBbch.HasValue)
                {
                    lblBbchHint.Text = "Etykieta nie ma kompletnego zakresu BBCH — faza pozostaje do sprawdzenia.";
                    lblBbchHint.ForeColor = System.Drawing.Color.DarkRed;
                    return;
                }

                string range = use.MinimumBbch.Value.ToString(CultureInfo.InvariantCulture) +
                    "–" + use.MaximumBbch.Value.ToString(CultureInfo.InvariantCulture);
                bool dateValid = use.AuthorizationValidFrom.HasValue && use.AuthorizationValidTo.HasValue &&
                    applicationDate.Date >= use.AuthorizationValidFrom.Value.Date &&
                    applicationDate.Date <= use.AuthorizationValidTo.Value.Date;

                string stageText = (txtBbch.Text ?? "").Trim();
                string stageStatus = "";
                bool stageValid = true;
                if (stageText.Length > 0)
                {
                    int stage;
                    if (!int.TryParse(stageText, NumberStyles.Integer, CultureInfo.InvariantCulture, out stage) ||
                        stage < 0 || stage > 99)
                    {
                        stageValid = false;
                        stageStatus = " Wpisana faza BBCH jest nieprawidłowa.";
                    }
                    else if (stage < use.MinimumBbch.Value || stage > use.MaximumBbch.Value)
                    {
                        stageValid = false;
                        stageStatus = " UWAGA: wpisana faza BBCH " + stage.ToString(CultureInfo.InvariantCulture) +
                            " jest poza zakresem etykiety.";
                    }
                    else
                    {
                        stageStatus = " Wpisana faza BBCH " + stage.ToString(CultureInfo.InvariantCulture) +
                            " mieści się w zakresie etykiety.";
                    }
                }

                lblBbchHint.Text = "Zakres BBCH dopuszczony w zapisanej etykiecie: " + range +
                    ". Data zabiegu: " + (dateValid ? "w okresie ważności zezwolenia." :
                    "poza okresem ważności lub brak dat zezwolenia.") +
                    stageStatus + " To zakres etykiety, nie automatyczne rozpoznanie fazy rośliny.";
                lblBbchHint.ForeColor = dateValid && stageValid ? System.Drawing.Color.DarkGreen : System.Drawing.Color.DarkRed;
            }
            catch (Exception ex)
            {
                lblBbchHint.Text = "Nie można odczytać zakresu BBCH z lokalnej bazy etykiet: " + ex.Message;
                lblBbchHint.ForeColor = System.Drawing.Color.DarkRed;
            }
        }

        private void RefreshMrirwDoseHint()
        {
            string product = (txtProduct.Text ?? "").Trim();
            string crop = (txtCrop.Text ?? "").Trim();
            string target = (txtTarget.Text ?? "").Trim();
            if (product.Length == 0 || crop.Length == 0 || target.Length == 0)
            {
                lblDoseHint.Text = "Dawka z rejestru MRiRW pojawi się po dopasowaniu preparatu, uprawy i agrofaga.";
                lblDoseHint.ForeColor = System.Drawing.Color.DarkSlateBlue;
                return;
            }

            try
            {
                var matches = AgroChemMrirwCatalog.Load().Where(item =>
                    string.Equals((item.ProductName ?? "").Trim(), product, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals((item.Crop ?? "").Trim(), crop, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals((item.Target ?? "").Trim(), target, StringComparison.OrdinalIgnoreCase)).ToList();

                if (matches.Count == 0)
                {
                    lblDoseHint.Text = "Rejestr MRiRW: brak dokładnego dopasowania preparatu, uprawy i agrofaga. Dawka nie została potwierdzona.";
                    lblDoseHint.ForeColor = System.Drawing.Color.DarkRed;
                    return;
                }

                if (matches.Count > 1)
                {
                    lblDoseHint.Text = "Rejestr MRiRW: znaleziono " + matches.Count.ToString(CultureInfo.CurrentCulture) +
                        " pasujących zastosowań. Wybierz właściwe zezwolenie w wynikach wyszukiwania; dawka nie została potwierdzona.";
                    lblDoseHint.ForeColor = System.Drawing.Color.DarkRed;
                    return;
                }

                AgroChemMrirwUseRecord match = matches[0];
                string expiry = match.UseEndDate.HasValue
                    ? match.UseEndDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                    : "brak daty";
                lblDoseHint.Text = "Rejestr MRiRW — dawka/zapis źródłowy: " +
                    (string.IsNullOrWhiteSpace(match.DoseText) ? "brak danych" : match.DoseText) +
                    " | termin: " + (string.IsNullOrWhiteSpace(match.TimingText) ? "brak danych" : match.TimingText) +
                    " | zezwolenie: " + (match.AuthorizationNumber ?? "brak") +
                    " | stosowanie do: " + expiry +
                    ". To informacja z rejestru zastosowań, nie automatyczne potwierdzenie pełnej etykiety.";
                lblDoseHint.ForeColor = string.IsNullOrWhiteSpace(match.DoseText)
                    ? System.Drawing.Color.DarkRed : System.Drawing.Color.DarkSlateBlue;
            }
            catch (Exception ex)
            {
                lblDoseHint.Text = "Nie można odczytać danych dawek z rejestru MRiRW: " + ex.Message;
                lblDoseHint.ForeColor = System.Drawing.Color.DarkRed;
            }
        }

        private void ApplySelectedMrirwMatch()
        {
            int index = lstMrirwMatches.SelectedIndex;
            if (index < 0 || index >= currentMrirwMatches.Count) return;
            AgroChemMrirwUseRecord item = currentMrirwMatches[index];
            string supportedCrop = GetSupportedCrop(item.Crop);
            if (supportedCrop != null) txtCrop.SelectedItem = supportedCrop;
            txtProduct.Text = item.ProductName ?? "";
            txtTarget.Text = item.Target ?? "";
            RefreshBbchLabelHint();

            var output = new StringBuilder();
            output.AppendLine("DANE REFERENCYJNE MRiRW — NIE SĄ PEŁNĄ ETYKIETĄ");
            output.AppendLine("Preparat: " + item.ProductName);
            output.AppendLine("Numer zezwolenia: " + item.AuthorizationNumber);
            output.AppendLine("Uprawa: " + item.Crop);
            output.AppendLine("Agrofag: " + item.Target);
            output.AppendLine("Dawka z wyszukiwarki (do sprawdzenia): " + item.DoseText);
            output.AppendLine("Termin: " + item.TimingText);
            output.AppendLine("Ważność zezwolenia wg eksportu: " + (item.AuthorizationExpiry.HasValue ? item.AuthorizationExpiry.Value.ToString("yyyy-MM-dd") : "brak danych"));
            output.AppendLine("Termin stosowania wg eksportu: " + (item.UseEndDate.HasValue ? item.UseEndDate.Value.ToString("yyyy-MM-dd") : "brak danych"));
            output.AppendLine("Metoda: " + item.ApplicationMethod);
            output.AppendLine("Użytkownik: " + item.UserType);
            output.AppendLine("Łączne stosowanie: " + item.TankMixText);
            output.AppendLine();
            output.AppendLine("Dawki, BBCH, karencję i ograniczenia potwierdź w aktualnej pełnej etykiecie. Nie wpisano automatycznie dawki liczbowej.");
            txtMrirwResults.Text = output.ToString();
            lblVerification.Text = "WYBRANO REKORD REFERENCYJNY MRiRW. Pola uprawa/preparat/agrofag uzupełnione; zgodność zabiegu nadal NIEPOTWIERDZONA.";
            lblVerification.ForeColor = System.Drawing.Color.DarkRed;
        }

        private static bool ContainsText(string source, string query)
        {
            return !string.IsNullOrEmpty(source) &&
                source.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string NormalizeCropText(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "";
            var normalized = new StringBuilder();
            foreach (char character in value.Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
                    continue;
                normalized.Append(char.IsLetterOrDigit(character)
                    ? char.ToLowerInvariant(character) : ' ');
            }
            return string.Join(" ", normalized.ToString().Split(
                new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
        }

        private static bool CropMatches(string recordCrop, string selectedCrop)
        {
            string record = NormalizeCropText(recordCrop);
            string selected = NormalizeCropText(selectedCrop);
            if (record.Length == 0 || selected.Length == 0) return false;

            if (selected.Contains("pszenica"))
                return record.Contains("pszenica") && !record.Contains("jara");
            if (selected.Contains("zyto"))
                return record.Contains("zyto") && !record.Contains("jara");
            if (selected.Contains("rzepak"))
                return record.Contains("rzepak");
            if (selected.Contains("kukurydza"))
                return record.Contains("kukurydza");
            return string.Equals(record, selected, StringComparison.Ordinal);
        }

        private static string GetSupportedCrop(string recordCrop)
        {
            string[] supported = { "Pszenica ozima", "Żyto ozime", "Rzepak", "Kukurydza" };
            return supported.FirstOrDefault(crop => CropMatches(recordCrop, crop));
        }

        private void RefreshCatalogStatus()
        {
            try
            {
                int count = AgroChemLabelCatalog.Load().Count;
                int searchCount = AgroChemMrirwCatalog.Load().Count;
                lblCatalog.Text = "Baza etykiet zweryfikowanych: " + count.ToString(CultureInfo.CurrentCulture) +
                    " | Baza MRiRW: " + searchCount.ToString(CultureInfo.CurrentCulture) +
                    " (dane referencyjne, nie etykieta).";
                RefreshMrirwAutoComplete();
            }
            catch (Exception ex)
            {
                lblCatalog.Text = "Nie można odczytać lokalnych baz AgroChem: " + ex.Message;
            }
        }

        private void RefreshMrirwAutoComplete()
        {
            try
            {
                var records = AgroChemMrirwCatalog.Load();
                var cropRecords = records.Where(x => CropMatches(x.Crop, txtCrop.Text)).ToList();
                SetAutoComplete(txtProduct, cropRecords.Select(x => x.ProductName));
                SetAutoComplete(txtTarget, cropRecords.Select(x => x.Target));
            }
            catch (Exception ex)
            {
                lblCatalog.Text += " | Podpowiedzi niedostępne: " + ex.Message;
            }
        }

        private static void SetAutoComplete(TextBox box, IEnumerable<string> values)
        {
            var names = values.Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(20000).ToArray();
            var source = new AutoCompleteStringCollection();
            source.AddRange(names);
            box.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
            box.AutoCompleteSource = AutoCompleteSource.CustomSource;
            box.AutoCompleteCustomSource = source;
        }

        private static void SetAutoComplete(ComboBox box, IEnumerable<string> values)
        {
            // WinForms ComboBox opens its native suggestion list from the first
            // typed character; keep the list sorted and deduplicated for touch use.
            var names = values.Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase)
                .Take(20000).ToArray();
            var source = new AutoCompleteStringCollection();
            source.AddRange(names);
            box.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
            box.AutoCompleteSource = AutoCompleteSource.CustomSource;
            box.AutoCompleteCustomSource = source;
        }

        private async System.Threading.Tasks.Task RefreshMrirwDataAsync()
        {
            try
            {
                var cached = AgroChemMrirwCatalog.Load();
                var cachedRegisterProducts = AgroChemMrirwCatalog.LoadRegisterProducts();
                DateTime? lastSync = cached.Count == 0 ? (DateTime?)null : cached.Max(x => x.SourceRetrievedOn);
                if (lastSync.HasValue && lastSync.Value.Date >= DateTime.Today && cachedRegisterProducts.Count > 0)
                    return;

                lblCatalog.Text = "MRiRW: sprawdzanie aktualizacji oficjalnej bazy zastosowań…";
                var bundle = await AgroChemMrirwAutoSync.DownloadFullBundleAsync();
                AgroChemMrirwCatalog.Replace(bundle.UseRecords, bundle.ProductNames);
                RefreshCatalogStatus();
                txtMrirwResults.Text = "Automatycznie pobrano dane MRiRW: " +
                    bundle.UseRecords.Count.ToString(CultureInfo.CurrentCulture) + " rekordów zastosowań i " +
                    bundle.RegisterProductCount.ToString(CultureInfo.CurrentCulture) + " nazw preparatów z pełnego rejestru. " +
                    "Dane są referencyjne; warunki zabiegu należy potwierdzić w aktualnej etykiecie.";
            }
            catch (Exception ex)
            {
                RefreshCatalogStatus();
                lblCatalog.Text += " | Automatyczna aktualizacja MRiRW nieudana: " + ex.Message +
                    ". Zachowano ostatnią lokalną bazę.";
            }
        }

        private void ImportCatalog()
        {
            using (var dialog = new OpenFileDialog())
            {
                dialog.Title = "Wybierz przygotowany plik CSV z danymi etykiet";
                dialog.Filter = "Pliki CSV (*.csv)|*.csv|Wszystkie pliki (*.*)|*.*";
                dialog.CheckFileExists = true;
                dialog.Multiselect = false;
                if (dialog.ShowDialog(this) != DialogResult.OK) return;

                AgroChemCsvImportResult imported;
                try
                {
                    using (var stream = new FileStream(dialog.FileName, FileMode.Open, FileAccess.Read, FileShare.Read))
                        imported = AgroChemCsvImporter.Import(stream);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Nie udało się odczytać CSV: " + ex.Message, "AgroChem GPS", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                if (imported.Records.Count == 0)
                {
                    MessageBox.Show(this, "Brak poprawnych rekordów. Błędy:\r\n" + string.Join("\r\n", imported.Errors), "Import bazy etykiet", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                string summary = "Poprawne rekordy: " + imported.Records.Count.ToString(CultureInfo.CurrentCulture) +
                    "\r\nOdrzucone wiersze: " + imported.Errors.Count.ToString(CultureInfo.CurrentCulture) +
                    "\r\n\r\nImport zastąpi dotychczasową lokalną bazę etykiet.";
                if (imported.Errors.Count > 0) summary += "\r\n\r\nBłędy:\r\n" + string.Join("\r\n", imported.Errors);
                summary += "\r\n\r\nCzy zastąpić bazę poprawnymi rekordami?";
                if (MessageBox.Show(this, summary, "Potwierdź import", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;

                try
                {
                    AgroChemLabelCatalog.Replace(imported.Records);
                    RefreshCatalogStatus();
                    MessageBox.Show(this, "Zaimportowano " + imported.Records.Count.ToString(CultureInfo.CurrentCulture) + " rekordów. Import nie oznacza automatycznej zgody na wykonanie zabiegu.", "AgroChem GPS", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Nie udało się zapisać bazy: " + ex.Message, "AgroChem GPS", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }
        private bool TryReadDecimal(TextBox box, string caption, out decimal value)
        {
            // Accept comma or dot as the decimal separator without treating a dot
            // as a thousands separator on Polish Windows installations.
            string normalized = (box.Text ?? "").Trim().Replace(',', '.');
            const NumberStyles styles = NumberStyles.AllowLeadingSign |
                NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite |
                NumberStyles.AllowTrailingWhite;
            if (decimal.TryParse(normalized, styles, CultureInfo.InvariantCulture, out value))
                return true;

            MessageBox.Show(this, "Wpisz poprawną wartość: " + caption + ".", "AgroChem GPS",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            box.Focus();
            return false;
        }

        private bool TryGetValues(out decimal area, out decimal dose, out decimal water)
        {
            area = dose = water = 0m;
            if (string.IsNullOrWhiteSpace(txtCrop.Text))
            {
                MessageBox.Show(this, "Wpisz uprawę.", "AgroChem GPS", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                txtCrop.Focus();
                return false;
            }
            if (string.IsNullOrWhiteSpace(txtProduct.Text))
            {
                MessageBox.Show(this, "Wpisz nazwę preparatu.", "AgroChem GPS", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                txtProduct.Focus();
                return false;
            }
            if (!TryReadDecimal(txtArea, "powierzchnia", out area) || area <= 0m)
                return false;
            if (!TryReadDecimal(txtDose, "dawka", out dose) || dose <= 0m)
                return false;
            if (!TryReadDecimal(txtWater, "ilość wody", out water) || water <= 0m)
                return false;
            return true;
        }

        private void Calculate()
        {
            decimal area, dose, water;
            if (!TryGetValues(out area, out dose, out water)) return;

            decimal totalProduct = area * dose;
            decimal totalWater = area * water;
            lblResult.Text = string.Format(CultureInfo.CurrentCulture,
                "OBLICZENIA (nie są kontrolą etykiety)\r\n" +
                "Powierzchnia: {0:N2} ha\r\n" +
                "Preparat: {1:N3} {2}\r\n" +
                "Woda: {3:N0} l\r\n" +
                "Belka: {4:N0} m. Dawka cieczy: {5:N0} l/ha.",
                area, totalProduct, cmbDoseUnit.SelectedItem, totalWater, BoomWidthMeters, water);
        }

        private void ExportRecordsToCsv()
        {
            IList<AgroChemRecord> records;
            try
            {
                records = AgroChemRecordStore.LoadAll();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Nie można odczytać historii zabiegów: " + ex.Message,
                    "Eksport ewidencji", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            if (records.Count == 0)
            {
                MessageBox.Show(this, "Ewidencja nie zawiera jeszcze żadnych zapisanych zabiegów.",
                    "Eksport ewidencji", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using (var dialog = new SaveFileDialog
            {
                Title = "Eksportuj ewidencję zabiegów do CSV",
                Filter = "Plik CSV (*.csv)|*.csv",
                DefaultExt = "csv",
                AddExtension = true,
                FileName = "AgroChem_ewidencja_" + DateTime.Now.ToString("yyyyMMdd_HHmm", CultureInfo.InvariantCulture) + ".csv"
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    using (var writer = new StreamWriter(dialog.FileName, false, new UTF8Encoding(true)))
                    {
                        writer.WriteLine(string.Join(";", new[]
                        {
                            "Data zabiegu", "Pole", "Działki ewidencyjne Geoportal", "Uprawa", "Preparat", "Agrofag / cel", "BBCH",
                            "Planowany zbiór", "Powierzchnia ha", "Dawka/ha", "Jednostka dawki",
                            "Woda l/ha", "Łączna ilość preparatu", "Łączna ilość wody l",
                            "Szerokość belki m", "Szerokość robocza m", "Dystans GPS m",
                            "Metoda pomiaru powierzchni", "Liczba punktów GPS", "Szerokość geograficzna",
                            "Długość geograficzna", "Status kontroli etykiety"
                        }));

                        foreach (AgroChemRecord record in records.OrderBy(r => r.DateLocal))
                        {
                            var cells = new[]
                            {
                                CsvCell(record.DateLocal.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), false),
                                CsvCell(record.FieldName, true),
                                CsvCell(record.GeoportalParcelIds, true),
                                CsvCell(record.Crop, true),
                                CsvCell(record.Product, true),
                                CsvCell(record.Target, true),
                                CsvCell(record.Bbch.HasValue ? record.Bbch.Value.ToString(CultureInfo.InvariantCulture) : "", false),
                                CsvCell(record.PlannedHarvestDate.HasValue ? record.PlannedHarvestDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "", false),
                                CsvCell(record.AreaHa.ToString(CultureInfo.InvariantCulture), false),
                                CsvCell(record.DosePerHa.ToString(CultureInfo.InvariantCulture), false),
                                CsvCell(record.DoseUnit, true),
                                CsvCell(record.WaterPerHa.ToString(CultureInfo.InvariantCulture), false),
                                CsvCell(record.TotalProduct.ToString(CultureInfo.InvariantCulture), false),
                                CsvCell(record.TotalWaterLitres.ToString(CultureInfo.InvariantCulture), false),
                                CsvCell(record.BoomWidthMetres.ToString(CultureInfo.InvariantCulture), false),
                                CsvCell(record.EffectiveSprayWidthMetres.ToString(CultureInfo.InvariantCulture), false),
                                CsvCell(record.GpsTrackDistanceMetres.ToString("0.0", CultureInfo.InvariantCulture), false),
                                CsvCell(record.AreaMeasurementMethod == "GPS_TRACK_ESTIMATE" ? "Szacunek GPS — bez korekty nakładek" : "Wpis ręczny", true),
                                CsvCell(record.GpsTrack == null ? "0" : record.GpsTrack.Count.ToString(CultureInfo.InvariantCulture), false),
                                CsvCell(record.Latitude.ToString("0.0000000", CultureInfo.InvariantCulture), false),
                                CsvCell(record.Longitude.ToString("0.0000000", CultureInfo.InvariantCulture), false),
                                CsvCell(record.LabelVerification, true)
                            };
                            writer.WriteLine(string.Join(";", cells));
                        }
                    }

                    MessageBox.Show(this,
                        "Wyeksportowano " + records.Count.ToString(CultureInfo.CurrentCulture) +
                        " zabiegów. Plik CSV jest zapisany w UTF-8 z separatorem średnikowym i można go otworzyć w Excelu.",
                        "Eksport ewidencji", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Nie udało się wyeksportować ewidencji: " + ex.Message,
                        "Eksport ewidencji", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void ExportRecordsToXlsx()
        {
            IList<AgroChemRecord> records;
            try
            {
                records = AgroChemRecordStore.LoadAll();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Nie można odczytać historii zabiegów: " + ex.Message,
                    "Eksport ewidencji", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            if (records.Count == 0)
            {
                MessageBox.Show(this, "Ewidencja nie zawiera jeszcze żadnych zapisanych zabiegów.",
                    "Eksport ewidencji", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using (var dialog = new SaveFileDialog
            {
                Title = "Eksportuj ewidencję zabiegów do skoroszytu Excel",
                Filter = "Skoroszyt Excel (*.xlsx)|*.xlsx",
                DefaultExt = "xlsx",
                AddExtension = true,
                FileName = "AgroChem_ewidencja_" + DateTime.Now.ToString("yyyyMMdd_HHmm", CultureInfo.InvariantCulture) + ".xlsx"
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    AgroChemXlsxExporter.Export(dialog.FileName, records);
                    int gpsPoints = records.Sum(r => r.GpsTrack == null ? 0 : r.GpsTrack.Count);
                    MessageBox.Show(this,
                        "Wyeksportowano " + records.Count.ToString(CultureInfo.CurrentCulture) +
                        " zabiegów i " + gpsPoints.ToString(CultureInfo.CurrentCulture) +
                        " punktów GPS do skoroszytu Excel. Dane GPS opisują ślad przejazdu, a nie potwierdzają przepływu cieczy.",
                        "Eksport ewidencji", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Nie udało się wyeksportować skoroszytu XLSX: " + ex.Message,
                        "Eksport ewidencji", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private static string CsvCell(string value, bool protectFormula)
        {
            string safeValue = value ?? "";
            if (protectFormula)
            {
                string trimmed = safeValue.TrimStart();
                if (trimmed.Length > 0 && (trimmed[0] == '=' || trimmed[0] == '+' ||
                    trimmed[0] == '-' || trimmed[0] == '@' || trimmed[0] == '\t'))
                    safeValue = "'" + safeValue;
            }
            return "\"" + safeValue.Replace("\"", "\"\"") + "\"";
        }

        private void LoadLastRecordForReuse()
        {
            AgroChemRecord previous = AgroChemRecordStore.LoadAll()
                .OrderByDescending(record => record.DateLocal)
                .FirstOrDefault();
            if (previous == null)
            {
                MessageBox.Show(this, "Brak zapisanych zabiegów do ponownego wykorzystania.",
                    "AgroChem GPS", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (gpsMeasureActive || gpsMeasurePaused)
            {
                MessageBox.Show(this, "Najpierw zakończ bieżący pomiar GPS.",
                    "AgroChem GPS", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            txtCrop.Text = previous.Crop ?? "";
            txtProduct.Text = previous.Product ?? "";
            txtTarget.Text = previous.Target ?? "";
            txtBbch.Text = previous.Bbch.HasValue
                ? previous.Bbch.Value.ToString(CultureInfo.InvariantCulture) : "";
            txtArea.Clear();
            txtDose.Text = previous.DosePerHa.ToString(CultureInfo.InvariantCulture);
            txtWater.Text = previous.WaterPerHa.ToString(CultureInfo.InvariantCulture);

            int unitIndex = cmbDoseUnit.Items.IndexOf(previous.DoseUnit);
            cmbDoseUnit.SelectedIndex = unitIndex >= 0 ? unitIndex : 0;

            // Do not carry over GPS track, area, date of treatment, or label-verification result.
            // date of treatment, or label-verification result.
            txtApplicationDate.Text = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            txtEffectiveWidth.Text = "24";
            trackDistanceMetres = 0;
            gpsTrackPoints.Clear();
            gpsTrackNeedsNewSegment = false;
            lblVerification.Text = "KONTROLA ETYKIETY: NIEPOTWIERDZONA. Dane skopiowano z poprzedniego zabiegu — ponownie sprawdź aktualną etykietę.";
            lblVerification.ForeColor = System.Drawing.Color.DarkRed;
            lblResult.Text = "Wczytano dane poprzedniego zabiegu. Uzupełnij powierzchnię, sprawdź dawkę i ponownie zweryfikuj etykietę.";
        }

        private void SaveRecord()
        {
            if (gpsMeasureActive || gpsMeasurePaused)
            {
                MessageBox.Show(this, "Najpierw zakończ pomiar GPS. Nie można zapisać niezamkniętego przejazdu.",
                    "AgroChem GPS", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            decimal area, dose, water;
            if (!TryGetValues(out area, out dose, out water)) return;

            int? bbchValue = null;
            if (!string.IsNullOrWhiteSpace(txtBbch.Text))
            {
                int parsedBbch;
                if (!int.TryParse(txtBbch.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedBbch) || parsedBbch < 0 || parsedBbch > 99)
                {
                    MessageBox.Show(this, "BBCH musi być liczbą całkowitą od 0 do 99.", "AgroChem GPS", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    txtBbch.Focus();
                    return;
                }
                bbchValue = parsedBbch;
            }

            var position = gps.AppModel.CurrentLatLon;
            var record = new AgroChemRecord
            {
                DateLocal = DateTime.Now,
                FieldName = gps.displayFieldName,
                GeoportalParcelIds = string.Join(",", selectedGeoportalParcelIds),
                Crop = txtCrop.Text.Trim(),
                Product = txtProduct.Text.Trim(),
                Target = txtTarget.Text.Trim(),
                Bbch = bbchValue,
                PlannedHarvestDate = null,
                AreaHa = area,
                DosePerHa = dose,
                DoseUnit = Convert.ToString(cmbDoseUnit.SelectedItem, CultureInfo.InvariantCulture),
                WaterPerHa = water,
                TotalProduct = area * dose,
                TotalWaterLitres = area * water,
                BoomWidthMetres = BoomWidthMeters,
                GpsTrackDistanceMetres = trackDistanceMetres,
                EffectiveSprayWidthMetres = trackDistanceMetres > 0 ? Convert.ToDecimal(txtEffectiveWidth.Text.Trim().Replace(',', '.'), CultureInfo.InvariantCulture) : 0m,
                AreaMeasurementMethod = gpsAreaEstimateApplied ? "GPS_TRACK_ESTIMATE" : "MANUAL_ENTRY",
                GpsTrack = new List<AgroChemGpsPoint>(gpsTrackPoints),
                Latitude = position.Latitude,
                Longitude = position.Longitude,
                LabelVerification = "NOT_VERIFIED"
            };

            try
            {
                AgroChemRecordStore.Save(record);
                MessageBox.Show(this,
                    "Zapisano wpis w lokalnej ewidencji. Status kontroli etykiety pozostaje: NIEPOTWIERDZONA.",
                    "AgroChem GPS", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Nie udało się zapisać wpisu: " + ex.Message,
                    "AgroChem GPS", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    [Serializable]
    public sealed class AgroChemGpsPoint
    {
        public DateTime TimestampLocal { get; set; }
        public double Latitude { get; set; }
        public double Longitude { get; set; }
        public bool StartsNewSegment { get; set; }
    }

    [Serializable]
    public sealed class AgroChemRecord
    {
        public DateTime DateLocal { get; set; }
        public string FieldName { get; set; }
        public string GeoportalParcelIds { get; set; }
        public string Crop { get; set; }
        public string Product { get; set; }
        public string Target { get; set; }
        public int? Bbch { get; set; }
        public DateTime? PlannedHarvestDate { get; set; }
        public decimal AreaHa { get; set; }
        public decimal DosePerHa { get; set; }
        public string DoseUnit { get; set; }
        public decimal WaterPerHa { get; set; }
        public decimal TotalProduct { get; set; }
        public decimal TotalWaterLitres { get; set; }
        public decimal BoomWidthMetres { get; set; }
        public double GpsTrackDistanceMetres { get; set; }
        public decimal EffectiveSprayWidthMetres { get; set; }
        public string AreaMeasurementMethod { get; set; }
        public List<AgroChemGpsPoint> GpsTrack { get; set; }
        public double Latitude { get; set; }
        public double Longitude { get; set; }
        public string LabelVerification { get; set; }
    }

    [Serializable]
    public sealed class AgroChemRecordCollection
    {
        public List<AgroChemRecord> Records { get; set; }

        public AgroChemRecordCollection()
        {
            Records = new List<AgroChemRecord>();
        }
    }

    internal static class AgroChemRecordStore
    {
        private static string StorePath
        {
            get
            {
                string folder = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "AgOpenGPS", "AgroChem");
                Directory.CreateDirectory(folder);
                return Path.Combine(folder, "spray-records.xml");
            }
        }

        public static IList<AgroChemRecord> LoadAll()
        {
            return Load(StorePath).Records;
        }

        public static void Save(AgroChemRecord record)
        {
            if (record == null) throw new ArgumentNullException(nameof(record));
            string path = StorePath;
            string temporaryPath = path + ".tmp";
            AgroChemRecordCollection collection = Load(path);
            collection.Records.Add(record);

            var serializer = new XmlSerializer(typeof(AgroChemRecordCollection));
            using (var stream = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None))
                serializer.Serialize(stream, collection);

            File.Copy(temporaryPath, path, true);
            File.Delete(temporaryPath);
        }

        private static AgroChemRecordCollection Load(string path)
        {
            if (!File.Exists(path)) return new AgroChemRecordCollection();
            var serializer = new XmlSerializer(typeof(AgroChemRecordCollection));
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                return (AgroChemRecordCollection)serializer.Deserialize(stream);
        }
    }
}
