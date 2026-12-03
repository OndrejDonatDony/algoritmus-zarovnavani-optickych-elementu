using AligningOpticalElements;
using OpenCvSharp;
using OpticalElementsSimulator;
using OpticalElementsSimulator.model;
using System.Text;

public enum AlignState
{
    MainMenu,
    SimulationImages,
    LoadImage,
    Processing,
    PreProcessing,
    AlignXY,
    AlignZ,
    Test,
    Error
}

public class SimulatorRunner
{
    private SimulatorUtils sim;
    private SimulationSettings currentSettings;
    private bool simulationGenerated = false;


    public SimulatorRunResult GeneratePreview(SimulationSettings settings)
    {
        currentSettings = settings;

        sim = new SimulatorUtils();
        sim.SetSeed(settings.Seed);

        sim.ImageRandGenerator(
            settings.HeightExternal,
            settings.WidthExternal,
            settings.HeightInternal,
            settings.WidthInternal,
            settings.Noise,
            settings.RefRadius,
            settings.SampleRadius);

        simulationGenerated = true;

        Mat previewFull = DrawSampleImage(
            sim.GetImages[ImageKey.SampleImage],
            sim.GetSpots[SpotKey.RefSpot],
            sim.GetSpots[SpotKey.SampleSpot],
            settings.WidthInternal,
            settings.HeightInternal);

        Mat previewTrim = DrawSampleImage(
            sim.GetImages[ImageKey.SampleImageTrim],
            sim.GetSpots[SpotKey.RefSpotTrim],
            sim.GetSpots[SpotKey.SampleSpotTrim],
            settings.WidthInternal,
            settings.HeightInternal);

        return new SimulatorRunResult
        {
            PreviewFull = previewFull,
            PreviewTrim = previewTrim,
            ResultText = "Náhled vygenerován."
        };
    }


    public SimulatorRunResult Run()
    {
        if (!simulationGenerated || sim == null || currentSettings == null)
        {
            throw new InvalidOperationException(
                "Nejdříve je nutné vygenerovat náhled.");
        }

        var settings = currentSettings;

        float sampleShiftZ = 20;
        int threshold = 0;

        int shiftCoordXY =
            (settings.WidthExternal - settings.WidthInternal) / 2;

        var aligner = new OpticalElementsAligner();

        aligner.GetPx = 5.248f;
        aligner.GetSampleShiftXY = shiftCoordXY;
        aligner.GetSampleShiftZ = -sampleShiftZ;

        aligner.InitSpotMap();

        bool endProgram = false;
        string resultText = "";

        Mat previewFull = new Mat();
        Mat previewTrim = new Mat();

        // ochrana proti případnému nekonečnému cyklu
        int iteration = 0;
        const int maxIterations = 100;

        while (!endProgram)
        {
            iteration++;

            if (iteration > maxIterations)
            {
                resultText =
                    "Algoritmus byl ukončen - překročen maximální počet iterací.";
                break;
            }

            previewFull.Dispose();
            previewTrim.Dispose();

            previewFull = DrawSampleImage(
                sim.GetImages[ImageKey.SampleImage],
                sim.GetSpots[SpotKey.RefSpot],
                sim.GetSpots[SpotKey.SampleSpot],
                settings.WidthInternal,
                settings.HeightInternal);

            previewTrim = DrawSampleImage(
                sim.GetImages[ImageKey.SampleImageTrim],
                sim.GetSpots[SpotKey.RefSpotTrim],
                sim.GetSpots[SpotKey.SampleSpotTrim],
                settings.WidthInternal,
                settings.HeightInternal);

            Mat imageToProcess =
                sim.GetImages[ImageKey.SampleImageTrim];

            switch (aligner.GetEvaluation)
            {
                case AlignError.NoSpots:
                case AlignError.TooManySpots:

                    aligner.ReferenceSpot(
                        imageToProcess,
                        threshold);

                    break;


                case AlignError.SampleNotFound:
                case AlignError.SampleOnEdge:

                    aligner.SampleMoveXY(imageToProcess);

                    sim.SimSampleMoveXY(
                        aligner.GetSampleShiftXY,
                        aligner.GetStateOfPosition,
                        aligner.GetSpotOnBorder());

                    aligner.SampleSpot(
                        sim.GetImages[ImageKey.SampleImageTrim],
                        threshold);

                    break;


                case AlignError.NoSampleShift:

                    sim.SimSampleMoveXY(
                        aligner.GetSampleShiftXY,
                        aligner.GetStateOfPosition,
                        aligner.GetSpotOnBorder());

                    aligner.ReferenceSpot(
                        sim.GetImages[ImageKey.SampleImageTrim],
                        threshold);

                    endProgram = true;

                    break;


                case AlignError.MissingZ:

                    sim.SimSampleMoveZ(
                        aligner.GetSampleShiftZ);

                    aligner.SampleSpot(
                        sim.GetImages[ImageKey.SampleImageTrim],
                        threshold);

                    aligner.SampleMoveZ(
                        sim.GetImages[ImageKey.SampleImageTrim]);

                    break;


                case AlignError.Ok:

                    endProgram = true;

                    break;
            }
        }

        if (string.IsNullOrEmpty(resultText))
        {
            resultText = Result(
                aligner.GetSampleSpot,
                sim.GetSpots[SpotKey.SampleSpot],
                aligner.GetPx,
                true,
                settings.HeightExternal,
                settings.WidthExternal,
                settings.HeightInternal,
                settings.WidthInternal);
        }

        //poslední stav obrázku
        previewFull.Dispose();
        previewTrim.Dispose();

        previewFull = DrawSampleImage(
            sim.GetImages[ImageKey.SampleImage],
            sim.GetSpots[SpotKey.RefSpot],
            sim.GetSpots[SpotKey.SampleSpot],
            settings.WidthInternal,
            settings.HeightInternal);

        previewTrim = DrawSampleImage(
            sim.GetImages[ImageKey.SampleImageTrim],
            sim.GetSpots[SpotKey.RefSpotTrim],
            sim.GetSpots[SpotKey.SampleSpotTrim],
            settings.WidthInternal,
            settings.HeightInternal);

        return new SimulatorRunResult
        {
            PreviewFull = previewFull,
            PreviewTrim = previewTrim,
            ResultText = resultText
        };
    }
    public static string Result(
        Spot spot,
        Spot spotSim,
        float px,
        bool simulation,
        int hExternal,
        int wExternal,
        int hInternal,
        int wInternal)
    {
        StringBuilder sb = new StringBuilder();

        int borderW =
            (wExternal - wInternal) / 2;

        int borderH =
            (hExternal - hInternal) / 2;

        if (simulation && spotSim != null)
        {
            sb.AppendLine("Simulace:");

            sb.AppendLine(
                $"X: {((spotSim.GetCoordX - borderW) / px):F4} mm");

            sb.AppendLine(
                $"Y: {((spotSim.GetCoordY - borderH) / px):F4} mm");

            sb.AppendLine(
                $"Z: {spotSim.GetCoordZ:F4} mm");

            sb.AppendLine(
                $"Průměr: {spotSim.GetRadius * 2 / px:F4} mm");

            sb.AppendLine();
        }

        if (spot != null)
        {
            sb.AppendLine("Real:");

            sb.AppendLine(
                $"X: {(spot.GetCoordX / px):F4} mm");

            sb.AppendLine(
                $"Y: {(spot.GetCoordY / px):F4} mm");

            sb.AppendLine(
                $"Z: {spot.GetCoordZ:F4} mm");

            sb.AppendLine(
                $"Průměr: {spot.GetRadius * 2 / px:F4} mm");
        }
        else
        {
            sb.AppendLine("Aligner selhal.");
        }

        return sb.ToString();
    }

    public static Mat DrawSampleImage(
        Mat imageSample,
        Spot spotRef,
        Spot spotSample,
        int wInternal,
        int hInternal)
    {
        var img =
            imageSample.Channels() == 1
                ? imageSample.CvtColor(
                    ColorConversionCodes.GRAY2BGR)
                : imageSample.Clone();

        int wExternal = img.Width;
        int hExternal = img.Height;

        int borderW =
            (wExternal - wInternal) / 2;

        int borderH =
            (hExternal - hInternal) / 2;

        // Zelený rámeček má smysl pouze u full obrázku.
        if (borderW >= 0 && borderH >= 0)
        {
            Cv2.Rectangle(
                img,
                new Rect(
                    borderW,
                    borderH,
                    wInternal,
                    hInternal),
                new Scalar(0, 255, 0),
                1);
        }

        if (spotRef != null)
        {
            Cv2.Circle(
                img,
                new Point(
                    spotRef.GetCoordX,
                    spotRef.GetCoordY),
                5,
                new Scalar(0, 0, 255),
                -1);
        }

        if (spotSample != null)
        {
            Cv2.Circle(
                img,
                new Point(
                    spotSample.GetCoordX,
                    spotSample.GetCoordY),
                5,
                new Scalar(255, 0, 0),
                -1);
        }

        return img;
    }
}


public class SimulatorRunResult
{
    public Mat PreviewFull { get; set; }
    public Mat PreviewTrim { get; set; }
    public string ResultText { get; set; }
}