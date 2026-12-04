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
        var aligner = new OpticalElementsAligner();

        // Původní kalibrace měla pevnou hodnotu:
        // aligner.GetPx = 5.248f;
        // Stejně jako v AlignmentRunneru připadá na šířku snímku 50 mm.
      
        int frameWidthPx = sim.GetImages[ImageKey.SampleImageTrim].Width;
        
        aligner.GetSampleShiftXY = (settings.WidthExternal - settings.WidthInternal) / 2;
        aligner.Rows = Axis.positiveX;
        aligner.Columns = Axis.negativeY;
        aligner.AxialMovement = 2;//mm
        aligner.RangeLateral = 50f;//mm
        aligner.Task = AligningOpticalElements.Task.confocal;
        aligner.RangelateralAngle = 1;

        aligner.InitSpotMap();

        bool endProgram = false;
        string resultText = "";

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

            Mat imageToProcess = sim.GetImages[ImageKey.SampleImageTrim];

            switch (aligner.GetEvaluation)
            {
                case AlignError.NoSpots:
                case AlignError.TooManySpots:
                    aligner.ReferenceSpot(imageToProcess);
                    break;

                case AlignError.SampleNotFound:
                case AlignError.SampleOnEdge:
                    aligner.SampleMoveXY(imageToProcess);

                    sim.SimSampleMoveXY(
                        aligner.GetSampleShiftXY,
                        aligner.GetStateOfPosition,
                        aligner.GetSpotOnBorder());

                    aligner.SampleSpot(sim.GetImages[ImageKey.SampleImageTrim]);
                    break;

                case AlignError.NoSampleShift:
                    aligner.ReferenceSpot(imageToProcess);
                    endProgram = true;
                    break;

                case AlignError.MissingZ:
                    
                    Spot sampleBeforeMove = aligner.GetSampleSpot;
                    sim.SimSampleMoveZ(aligner.GetSampleShiftZ);

                    Mat shiftedImage = sim.GetImages[ImageKey.SampleImageTrim];
                    aligner.SampleSpot(shiftedImage);

                    Spot sampleAfterMove = aligner.GetSampleSpot;
                    if (sampleAfterMove == null ||
                        ReferenceEquals(sampleBeforeMove, sampleAfterMove))
                    {
                        resultText = "Po posunu v ose Z se nepodařilo znovu detekovat vzorek.";
                        endProgram = true;
                        break;
                    }

                    aligner.SampleMoveZ(shiftedImage);

                    if (ReferenceEquals(sampleAfterMove, aligner.GetSampleSpot))
                    {
                        resultText = "Z nelze určit. "
                            + $"Detekovaný poloměr před posunem: {sampleBeforeMove.GetRadius} px, "
                            + $"po posunu: {sampleAfterMove.GetRadius} px.";
                        endProgram = true;
                    }
                    else if (aligner.GetEvaluation == AlignError.MissingZ &&
                                aligner.GetSampleSpot.GetCoordZ == 0)
                    {
                        endProgram = true;
                    }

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
                sim.GetSpots[SpotKey.SampleSpotTrim],
                aligner.RangeLateral,
                frameWidthPx);
        }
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
            ResultText = resultText
        };
    }

    public static string Result(
        Spot spot,
        Spot spotSimTrim,
        float rangeLateralMm,
        int frameWidthPx)
    {
        var sb = new StringBuilder();

        if (spotSimTrim != null)
        {
            sb.AppendLine("Simulace (referenční hodnoty):");
            AppendSpotResult(sb, spotSimTrim, rangeLateralMm, frameWidthPx);
            sb.AppendLine();
        }

        if (spot != null)
        {
            sb.AppendLine("Výsledek detekce:");
            AppendSpotResult(sb, spot, rangeLateralMm, frameWidthPx);
        }
        else
        {
            sb.AppendLine("Aligner selhal.");
        }

        return sb.ToString();
    }

    private static void AppendSpotResult(
        StringBuilder sb, Spot spot, float rangeLateralMm, int frameWidthPx)
    {
        float xMm = spot.GetCoordX * rangeLateralMm / frameWidthPx;
        float yMm = spot.GetCoordY * rangeLateralMm / frameWidthPx;
        float zMm = spot.GetCoordZ;
        float radiusMm = spot.GetRadius * rangeLateralMm / frameWidthPx;

        sb.AppendLine($"X: {xMm:F4} mm");
        sb.AppendLine($"Y: {yMm:F4} mm");
        sb.AppendLine($"Z: {zMm:F4} mm");
        sb.AppendLine($"Poloměr: {radiusMm:F4} mm ({spot.GetRadius:0.##} px)");
        sb.AppendLine($"Průměr: {2 * radiusMm:F4} mm ({2 * spot.GetRadius:0.##} px)");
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
                ? imageSample.CvtColor(ColorConversionCodes.GRAY2BGR)
                : imageSample.Clone();

        int wExternal = img.Width;
        int hExternal = img.Height;

        int borderW = (wExternal - wInternal) / 2;
        int borderH = (hExternal - hInternal) / 2;

        // Zelený rámeček má smysl pouze u full obrázku.
        if (borderW >= 0 && borderH >= 0)
        {
            Cv2.Rectangle(
                img,
                new Rect(borderW, borderH, wInternal, hInternal),
                new Scalar(0, 255, 0),
                1);
        }

        if (spotRef != null)
        {
            Cv2.Circle(
                img,
                new Point(spotRef.GetCoordX, spotRef.GetCoordY),
                5,
                new Scalar(0, 0, 255),
                -1);
        }

        if (spotSample != null)
        {
            Cv2.Circle(
                img,
                new Point(spotSample.GetCoordX, spotSample.GetCoordY),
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