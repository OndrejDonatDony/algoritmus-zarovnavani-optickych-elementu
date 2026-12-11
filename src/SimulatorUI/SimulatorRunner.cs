using AligningOpticalElements;
using OpenCvSharp;
using OpticalElementsSimulator;
using OpticalElementsSimulator.model;
using System;
using System.Diagnostics;
using System.Text;

/// <summary>
/// Stavy řízení simulace.
/// </summary>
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

/// <summary>
/// Řídí generování náhledu a simulované měření optických elementů.
/// </summary>
public class SimulatorRunner
{
    private SimulatorUtils? sim;
    private SimulationSettings? currentSettings;
    private bool simulationGenerated = false;

    /// <summary>
    /// Vygeneruje simulované snímky a jejich náhledy.
    /// </summary>
    /// <param name="settings">Konfigurace simulace.</param>
    /// <returns>Náhled plného snímku a výřezu.</returns>
    /// <remarks>Vrácené snímky musí volající uvolnit.</remarks>
    /// <exception cref="ArgumentNullException">Konfigurace je null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Parametry simulace jsou mimo povolený rozsah.</exception>
    /// <exception cref="OpenCVException">Generování nebo vykreslení obrazu selhalo.</exception>
    public SimulatorRunResult GeneratePreview(SimulationSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        simulationGenerated = false;
        currentSettings = settings;

        sim ??= new SimulatorUtils();
        sim.SetSeed(settings.Seed);

        sim.ImageRandGenerator(
            settings.HeightExternal,
            settings.WidthExternal,
            settings.HeightInternal,
            settings.WidthInternal,
            settings.Noise,
            settings.RefRadius,
            settings.SampleRadius);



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

        simulationGenerated = true;
        return new SimulatorRunResult
        {
            PreviewFull = previewFull,
            PreviewTrim = previewTrim,
            ResultText = "Náhled vygenerován."
        };
    }

    /// <summary>
    /// Spustí algoritmus nad vygenerovanou simulací a porovná výsledky.
    /// </summary>
    /// <returns>Náhledy a textový výsledek měření.</returns>
    /// <remarks>Očekávané neúspěchy detekce vrací jako text. Výjimky propaguje volajícímu.</remarks>
    /// <exception cref="InvalidOperationException">Simulace není připravena nebo nastal neočekávaný stav.</exception>
    /// <exception cref="OpenCVException">Zpracování obrazu selhalo.</exception>
    /// <exception cref="OverflowException">Simulovaný posun překročil rozsah souřadnic nebo poloměru.</exception>
    public SimulatorRunResult Run()
    {
        if (!simulationGenerated || sim == null || currentSettings == null)
        {
            throw new InvalidOperationException(
                "Nejdříve je nutné vygenerovat náhled.");
        }

        var settings = currentSettings;
        var aligner = new OpticalElementsAligner();

        int frameWidthPx = sim.GetImages[ImageKey.SampleImageTrim].Width;

        if (frameWidthPx <= 0)
        {
            throw new InvalidOperationException("Snímek simulace má neplatnou šířku.");
        }

        aligner.Columns = Axis.positiveX;
        aligner.Rows = Axis.positiveY;
        aligner.AxialMovement = 5;
        aligner.RangeLateral = 50f;
        aligner.Task = AligningOpticalElements.Task.confocal;
        aligner.RangelateralAngle = 1;

        // Conversion of the search step from pixels to millimetres.
        aligner.SampleShiftXY = Math.Max(1f, (settings.WidthExternal - settings.WidthInternal) / 2f)
            * aligner.RangeLateral / frameWidthPx;

        float pxPerMm = frameWidthPx / aligner.RangeLateral;

        aligner.InitSpotMap();

        bool endProgram = false;
        string resultText = "";

        long iteration = 0;
        long maxIterations = aligner.MaxIterations;

        while (!endProgram)
        {
            iteration++;

            if (iteration > maxIterations)
            {
                resultText = "Algoritmus byl ukončen - překročen maximální počet iterací.";
                break;
            }

            Mat imageToProcess =
                sim.GetImages[ImageKey.SampleImageTrim];

            switch (aligner.GetEvaluation)
            {
                case AlignError.NoSpots:
                case AlignError.TooManySpots:

                    if (aligner.GetRefSpot == null)
                    {
                        aligner.ReferenceSpot(sim.GetImages[ImageKey.RefImageTrim]);
                        if (aligner.GetRefSpot != null)
                            aligner.SampleSpot(imageToProcess);
                    }
                    else aligner.SampleSpot(imageToProcess);
                    break;

                case AlignError.SampleNotFound:
                case AlignError.SampleOnEdge:
                    {
                        string instruction =
                            aligner.SampleMoveXY(imageToProcess);

                        System.Diagnostics.Debug.WriteLine($"[Simulator/XY] {instruction}");

                        if (aligner.GetEvaluation == AlignError.SearchExhausted)
                        {
                            resultText =
                                "Prohledávaná oblast byla vyčerpána.";

                            endProgram = true;
                            break;
                        }

                        var move = aligner.LastShiftXY;

                        float dx = move.X * pxPerMm;
                        float dy = move.Y * pxPerMm;

                        if (aligner.Columns == Axis.negativeX)
                            dx = -dx;

                        if (aligner.Rows == Axis.negativeY)
                            dy = -dy;

                        System.Diagnostics.Debug.WriteLine(
                            $"[Simulator/XY] Displacement: " +
                            $"X={dx:F4} px, Y={dy:F4} px.");

                        sim.SimSampleMoveXY(dx, dy);

                        aligner.SampleSpot(
                            sim.GetImages[ImageKey.SampleImageTrim]);

                        break;
                    }

                case AlignError.SearchExhausted:
                    resultText = "Prohledávaná oblast byla vyčerpána.";
                    endProgram = true;
                    break;

                case AlignError.RefNotFound:
                    resultText = "Nepodařilo se detekovat referenční bod.";
                    endProgram = true;
                    break;

                case AlignError.NoSampleShift:
                    resultText = "Po posunu Z nebyla zaznamenána změna poloměru.";
                    endProgram = true;
                    break;

                case AlignError.MissingZ:
                    {
                        Spot? sampleBeforeMove = aligner.GetSampleSpot;
                        if (sampleBeforeMove == null) throw new InvalidOperationException("Missing sample before axial movement.");

                        sim.SimSampleMoveZ(aligner.GetSampleShiftZ);

                        Mat shiftedImage =
                            sim.GetImages[ImageKey.SampleImageTrim];

                        aligner.SampleSpot(shiftedImage);

                        if (aligner.GetEvaluation != AlignError.MissingZ)
                        {
                            Debug.WriteLine(
                                $"[Simulator/Z] Returning to processing: {aligner.GetEvaluation}");

                            break;
                        }

                        Spot? sampleAfterMove = aligner.GetSampleSpot;

                        if (sampleAfterMove == null ||
                            ReferenceEquals(sampleBeforeMove, sampleAfterMove))
                        {
                            resultText = "Po posunu v ose Z se nepodařilo znovu detekovat vzorek.";
                            endProgram = true;
                            break;
                        }

                        if (aligner.GetEvaluation == AlignError.SampleOnEdge)
                        {
                            Debug.WriteLine(
                                "[Simulator/Z] Sample on edge after axial movement. Returning to XY alignment.");

                            break;
                        }
                        aligner.SampleMoveZ(shiftedImage);

                        if (aligner.GetEvaluation != AlignError.Ok)
                        {
                            resultText = $"Z nelze určit: {aligner.GetEvaluation}.";
                            endProgram = true;
                        }

                        break;
                    }

                case AlignError.Ok:

                    endProgram = true;
                    break;

                default:
                    throw new InvalidOperationException($"Neočekávaný stav algoritmu: {aligner.GetEvaluation}.");
            }
        }

        if (string.IsNullOrEmpty(resultText))
        {
            var sb = new StringBuilder();

            sb.AppendLine("Simulace (referenční hodnoty):");

            AppendSpotResult(
                sb,
                sim.GetSpots[SpotKey.SampleSpotTrim],
                sim.GetSpots[SpotKey.RefSpotTrim],
                aligner.RangeLateral,
                frameWidthPx,
                aligner.Columns,
                aligner.Rows);

            sb.AppendLine();
            sb.AppendLine("Výsledek detekce:");

            if (aligner.GetEvaluation == AlignError.Ok && aligner.GetSampleSpot != null &&
                aligner.GetRefSpot != null)
            {
                sb.Append(aligner.AlignerResult(frameWidthPx));
            }
            else
            {
                sb.AppendLine("Aligner selhal.");
            }

            resultText = sb.ToString();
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

    /// <summary>
    /// Připojí skutečné simulované hodnoty v milimetrech.
    /// </summary>
    /// <param name="sb">Cílový textový buffer.</param>
    /// <param name="sampleSpot">Bod vzorku.</param>
    /// <param name="refSpot">Referenční bod.</param>
    /// <param name="rangeLateralMm">Rozsah snímku v mm.</param>
    /// <param name="frameWidthPx">Šířka snímku v pixelech.</param>
    /// <param name="columns">Orientace osy X.</param>
    /// <param name="rows">Orientace osy Y.</param>
    /// <exception cref="ArgumentNullException">Chybí buffer nebo bod.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Neplatná šířka nebo rozsah.</exception>
    private static void AppendSpotResult(
        StringBuilder sb,
        Spot sampleSpot,
        Spot refSpot,
        float rangeLateralMm,
        int frameWidthPx,
        Axis columns,
        Axis rows)
    {
        ArgumentNullException.ThrowIfNull(sb);
        ArgumentNullException.ThrowIfNull(sampleSpot);
        ArgumentNullException.ThrowIfNull(refSpot);

        if (frameWidthPx <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(frameWidthPx));
        }
        if (!float.IsFinite(rangeLateralMm) || rangeLateralMm <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(rangeLateralMm));
        }

        float xMm = (sampleSpot.GetCoordX - refSpot.GetCoordX) * rangeLateralMm / frameWidthPx;
        float yMm = (sampleSpot.GetCoordY - refSpot.GetCoordY) * rangeLateralMm / frameWidthPx;

        if (columns == Axis.negativeX)
        {
            xMm = -xMm;
        }
        if (rows == Axis.negativeY)
        {
            yMm = -yMm;
        }


        float zMm = sampleSpot.GetCoordZ;
        float radiusMm = sampleSpot.GetRadius * rangeLateralMm / frameWidthPx;
        float refRadiusMm = refSpot.GetRadius * rangeLateralMm / frameWidthPx;

        sb.AppendLine($"X: {xMm:F4} mm");
        sb.AppendLine($"Y: {yMm:F4} mm");
        sb.AppendLine($"Z: {zMm:F4} mm");
        sb.AppendLine($"Poloměr: {radiusMm:F4} mm ({sampleSpot.GetRadius:0.##} px)");
        sb.AppendLine($"Poloměr Ref: {refRadiusMm:F4} mm ({refSpot.GetRadius:0.##} px)");
    }

    /// <summary>
    /// Vytvoří barevný náhled s vyznačením výřezu a středů bodů.
    /// </summary>
    /// <param name="imageSample">Zdrojový snímek.</param>
    /// <param name="spotRef">Referenční bod, případně null.</param>
    /// <param name="spotSample">Bod vzorku, případně null.</param>
    /// <param name="wInternal">Šířka výřezu.</param>
    /// <param name="hInternal">Výška výřezu.</param>
    /// <returns>Nový snímek vlastněný volajícím.</returns>
    /// <exception cref="ArgumentNullException">Snímek je null.</exception>
    /// <exception cref="ArgumentException">Neplatný formát snímku.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Neplatné rozměry výřezu.</exception>
    /// <exception cref="OpenCVException">Vykreslení selhalo.</exception>
    public static Mat DrawSampleImage(
        Mat imageSample,
        Spot? spotRef,
        Spot? spotSample,
        int wInternal,
        int hInternal)
    {
        ArgumentNullException.ThrowIfNull(imageSample);
        if (imageSample.Empty() || imageSample.Depth() != MatType.CV_8U ||
            (imageSample.Channels() != 1 && imageSample.Channels() != 3 && imageSample.Channels() != 4))
        {
            throw new ArgumentException("Neplatný formát snímku.", nameof(imageSample));
        }
        if (wInternal <= 0 || wInternal > imageSample.Width)
        {
            throw new ArgumentOutOfRangeException(nameof(wInternal));
        }
        if (hInternal <= 0 || hInternal > imageSample.Height)
        {
            throw new ArgumentOutOfRangeException(nameof(hInternal));
        }

        var img = imageSample.Channels() == 1 ? imageSample.CvtColor(ColorConversionCodes.GRAY2BGR) : imageSample.Clone();

        int wExternal = img.Width;
        int hExternal = img.Height;
        int borderW = (wExternal - wInternal) / 2;
        int borderH = (hExternal - hInternal) / 2;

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

/// <summary>
/// Obsahuje náhledy a textový výsledek simulace.
/// </summary>
/// <remarks>Volající odpovídá za uvolnění obou objektů Mat.</remarks>
public class SimulatorRunResult
{
    /// <summary>
    /// Náhled celého snímku.
    /// </summary>
    public required Mat PreviewFull { get; set; }
    /// <summary>
    /// Náhled výřezu snímku.
    /// </summary>
    public required Mat PreviewTrim { get; set; }
    /// <summary>
    /// Textový výsledek nebo popis neúspěšného měření.
    /// </summary>
    public string ResultText { get; set; } = string.Empty;
}