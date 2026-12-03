using OpenCvSharp.WpfExtensions;
using OpticalElementsSimulator.model;
using System;
using System.Windows;

namespace SimulatorUI
{
    public partial class MainWindow : Window
    {
        // DŮLEŽITÉ:
        // jedna instance musí přežít mezi kliknutím
        // "Generovat náhled" a "Spustit algoritmus"
        private readonly SimulatorRunner runner =
            new SimulatorRunner();

        private bool previewGenerated = false;

        public MainWindow()
        {
            InitializeComponent();
        }

        private SimulationSettings GetSettings()
        {
            return new SimulationSettings
            {
                Noise =
                    (int)NoiseSlider.Value,

                SampleRadius =
                    (int)SampleRadiusSlider.Value,

                RefRadius =
                    (int)RefRadiusSlider.Value,

                WidthExternal =
                    int.TryParse(
                        OuterWidthTextBox.Text,
                        out int ow)
                    ? ow
                    : 1480,

                HeightExternal =
                    int.TryParse(
                        OuterHeightTextBox.Text,
                        out int oh)
                    ? oh
                    : 1224,

                WidthInternal =
                    int.TryParse(
                        InnerWidthTextBox.Text,
                        out int iw)
                    ? iw
                    : 1280,

                HeightInternal =
                    int.TryParse(
                        InnerHeightTextBox.Text,
                        out int ih)
                    ? ih
                    : 1024,

                Seed =
                    int.TryParse(
                        SeedTextBox.Text,
                        out int s)
                    ? s
                    : 12345
            };
        }


        private void GeneratePreview_Click(
            object sender,
            RoutedEventArgs e)
        {
            try
            {
                var settings = GetSettings();

                var result =
                    runner.GeneratePreview(settings);

                PreviewImage.Source =
                    result.PreviewTrim.ToWriteableBitmap();

                ResultTextBox.Text =
                    "Náhled vygenerován.";

                previewGenerated = true;

                result.PreviewFull.Dispose();
                result.PreviewTrim.Dispose();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    ex.Message,
                    "Chyba",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }


        private void RunAlgorithm_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (!previewGenerated)
            {
                MessageBox.Show(
                    "Nejdříve klikni na Generovat náhled.",
                    "Simulace",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                return;
            }

            try
            {
                var result = runner.Run();

                PreviewImage.Source =
                    result.PreviewTrim.ToWriteableBitmap();

                ResultTextBox.Text =
                    result.ResultText;

                result.PreviewFull.Dispose();
                result.PreviewTrim.Dispose();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    ex.ToString(),
                    "Chyba",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }
    }
}