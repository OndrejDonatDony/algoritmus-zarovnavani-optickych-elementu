using Microsoft.Win32;
using OpenCvSharp.WpfExtensions;
using OpticalElementsSimulator.model;
using System;
using System.Threading.Tasks;
using System.Windows;

namespace SimulatorUI
{
    public partial class MainWindow : Window
    {
        private readonly SimulatorRunner runner = new SimulatorRunner();

        private bool previewGenerated = false;

        public MainWindow()
        {
            InitializeComponent();
        }

        private SimulationSettings GetSettings()
        {
            if (!int.TryParse(SimulationCountTextBox.Text, out int count) || count < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(count), "Počet simulací musí být kladné celé číslo.");
            }

            return new SimulationSettings
            {
                Noise = (int)NoiseSlider.Value,
                SampleRadius = (int)SampleRadiusSlider.Value,
                RefRadius = (int)RefRadiusSlider.Value,

                WidthExternal = int.TryParse(OuterWidthTextBox.Text, out int ow)
                    ? ow : 1480,

                HeightExternal = int.TryParse(OuterHeightTextBox.Text, out int oh)
                    ? oh : 1224,

                WidthInternal = int.TryParse(InnerWidthTextBox.Text, out int iw)
                    ? iw : 1280,

                HeightInternal = int.TryParse(InnerHeightTextBox.Text, out int ih)
                    ? ih : 1024,

                Seed = int.TryParse(SeedTextBox.Text, out int s)
                    ? s : 12345,

                SimulationCount = count
            };
        }

        private void GeneratePreview_Click(object sender, RoutedEventArgs e)
        {
            previewGenerated = false;

            try
            {
                var settings = GetSettings();
                var result = runner.GeneratePreview(settings);

                using var previewFull = result.PreviewFull;
                using var previewTrim = result.PreviewTrim;

                PreviewImage.Source = previewTrim.ToWriteableBitmap();
                ResultTextBox.Text = result.ResultText;
                previewGenerated = true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Chyba",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void RunAlgorithm_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var settings = GetSettings();

                if (settings.SimulationCount == 1)
                {
                    if (!previewGenerated)
                    {
                        MessageBox.Show(
                            "Nejdříve klikni na Generovat náhled.", "Simulace",
                            MessageBoxButton.OK, MessageBoxImage.Information);
                        return;
                    }

                    previewGenerated = false;

                    var result = runner.Run();

                    using var previewFull = result.PreviewFull;
                    using var previewTrim = result.PreviewTrim;

                    PreviewImage.Source = previewTrim.ToWriteableBitmap();
                    ResultTextBox.Text = result.ResultText;
                    return;
                }

                var dialog = new SaveFileDialog
                {
                    Title = "Uložení výsledků hromadného testování",
                    Filter = "CSV soubor (*.csv)|*.csv",
                    DefaultExt = ".csv",
                    AddExtension = true,
                    OverwritePrompt = true,
                    FileName = $"Simulace_{DateTime.Now:yyyyMMdd_HHmmss}.csv"
                };

                if (dialog.ShowDialog(this) != true)
                    return;

                string csvPath = dialog.FileName;

                previewGenerated = false;
                PreviewImage.Source = null;
                GeneratePreviewButton.IsEnabled = false;
                RunAlgorithmButton.IsEnabled = false;

                ResultTextBox.Text = $"Dokončeno: 0 / {settings.SimulationCount}";

                bool running = true;
                var progress = new Progress<int>(completed =>
                {
                    if (running)
                        ResultTextBox.Text =
                            $"Dokončeno: {completed} / {settings.SimulationCount}";
                });

                try
                {
                    string result = await Task.Run(() =>
                        runner.RunBatch(settings, csvPath, progress));

                    running = false;
                    ResultTextBox.Text = result;
                }
                finally
                {
                    running = false;
                    GeneratePreviewButton.IsEnabled = true;
                    RunAlgorithmButton.IsEnabled = true;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.ToString(), "Chyba",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
