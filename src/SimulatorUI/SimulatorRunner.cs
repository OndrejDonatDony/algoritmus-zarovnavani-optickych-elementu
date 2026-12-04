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

        // Původní kalibrace měla pevnou hodnotu:
        // aligner.GetPx = 5.248f;
        // Stejně jako v AlignmentRunneru připadá na šířku snímku 50 mm.
        const float rangeLateralMm = 50f;
        int frameWidthPx = sim.GetImages[ImageKey.SampleImageTrim].Width;

        aligner.RangeLateral = rangeLateralMm;
        aligner.GetPx = frameWidthPx / rangeLateralMm;
        aligner.GetSampleShiftXY = shiftCoordXY;
        aligner.GetSampleShiftZ = -sampleShiftZ;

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
                    aligner.ReferenceSpot(imageToProcess, threshold);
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
                    // Původně se tu vzorek ještě posunul v XY:
                    // sim.SimSampleMoveXY(
                    //     aligner.GetSampleShiftXY,
                    //     aligner.GetStateOfPosition,
                    //     aligner.GetSpotOnBorder());

                    // Stejně jako AlignmentRunner vyhodnotíme referenci
                    // v aktuálním snímku a přejdeme k výsledku.
                    aligner.ReferenceSpot(imageToProcess, threshold);
                    endProgram = true;
                    break;

                case AlignError.MissingZ:
                    {
                        // Původní postup pokračoval k výpočtu Z po každém pokusu o detekci.
                        // sim.SimSampleMoveZ(aligner.GetSampleShiftZ);
                        // aligner.SampleSpot(sim.GetImages[ImageKey.SampleImageTrim], threshold);
                        // aligner.SampleMoveZ(sim.GetImages[ImageKey.SampleImageTrim]);

                        // Uložíme objekt vzorku před pohybem, abychom poznali,
                        // zda ho SampleSpot po pohybu nahradil novou detekcí.
                        Spot sampleBeforeMove = aligner.GetSampleSpot;
                        sim.SimSampleMoveZ(aligner.GetSampleShiftZ);

                        // Detekce i výpočet pracují se stejným snímkem po posunu.
                        Mat shiftedImage = sim.GetImages[ImageKey.SampleImageTrim];
                        aligner.SampleSpot(shiftedImage, threshold);

                        Spot sampleAfterMove = aligner.GetSampleSpot;
                        if (sampleAfterMove == null ||
                            ReferenceEquals(sampleBeforeMove, sampleAfterMove))
                        {
                            resultText =
                                "Po posunu v ose Z se nepodařilo znovu detekovat vzorek.";
                            endProgram = true;
                            break;
                        }

                        // SampleMoveZ vytvoří nový Spot, pokud se podaří dopočítat Z.
                        // Pokud zůstane stejný objekt, vypíšeme poloměry pro diagnostiku.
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
                            // AlignTest používá nulu také jako značku chybějícího Z.
                            // Nový Spot už obsahuje vypočtené Z = 0, takže další posun není potřeba.
                            endProgram = true;
                        }

                        break;
                    }

                case AlignError.Ok:
                    endProgram = true;
                    break;
            }
        }

        if (string.IsNullOrEmpty(resultText))
        {
            // Detekce i referenční hodnota mají počátek v levém horním rohu výřezu.
            resultText = Result(
                aligner.GetSampleSpot,
                sim.GetSpots[SpotKey.SampleSpotTrim],
                aligner.RangeLateral,
                frameWidthPx);
        }

        //poslední stav obrázku
        // UI dostává až finální náhled, proto jej vytvoříme po skončení smyčky.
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
            // sb.AppendLine("Simulace:");
            // Tyto hodnoty pocházejí přímo z modelu simulátoru.
            sb.AppendLine("Simulace (referenční hodnoty):");
            AppendSpotResult(sb, spotSimTrim, rangeLateralMm, frameWidthPx);
            sb.AppendLine();
        }

        if (spot != null)
        {
            // sb.AppendLine("Real:");
            // Tyto hodnoty vrací algoritmus zpracovávající simulovaný snímek.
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
        // Stejný přepočet jako v AlignmentRunneru.
        float xMm = spot.GetCoordX * rangeLateralMm / frameWidthPx;
        float yMm = spot.GetCoordY * rangeLateralMm / frameWidthPx;
        float zMm = spot.GetCoordZ;
        float radiusMm = spot.GetRadius * rangeLateralMm / frameWidthPx;

        sb.AppendLine($"X: {xMm:F4} mm");
        sb.AppendLine($"Y: {yMm:F4} mm");
        sb.AppendLine($"Z: {zMm:F4} mm" + "frameWidthPx" +frameWidthPx);
        sb.AppendLine($"Poloměr: {radiusMm:F4} mm ({spot.GetRadius:0.##} px)");

        // Původní převod měl pevnou kalibraci 5,248 px/mm.
        // Například 26 px při 5,248 px/mm odpovídá hodnotě 4,9543 mm.
        // Průměr v pixelech umožňuje porovnat hodnoty před převodem na milimetry.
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