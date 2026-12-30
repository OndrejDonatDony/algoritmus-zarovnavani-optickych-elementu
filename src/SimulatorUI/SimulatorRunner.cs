using AligningOpticalElements;
using OpenCvSharp;
using OpticalElementsSimulator;
using OpticalElementsSimulator.model;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

/// <summary>
/// Řídí generování náhledu, jednotlivé měření a hromadné testování.
/// </summary>
public class SimulatorRunner
{
    private SimulatorUtils? sim;
    private SimulationSettings? currentSettings;
    private bool simulationGenerated = false;

    private const float RangeLateral = 50f;
    private const float AxialMovement = 5f;
    private const double RadiusFactor = 0.95;

    /// <summary>
    /// Vygeneruje simulované snímky a jejich náhledy.
    /// </summary>
    /// <param name="settings">Konfigurace simulace.</param>
    /// <returns>Náhled plného snímku a výřezu.</returns>
    /// <remarks>Vrácené snímky musí volající uvolnit.</remarks>
    public SimulatorRunResult GeneratePreview(SimulationSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        GenerateSimulation(settings, settings.Seed);

        try
        {
            return CreatePreview(
                settings,
                sim!.GetSpots[SpotKey.RefSpotTrim],
                sim.GetSpots[SpotKey.SampleSpotTrim],
                "Náhled vygenerován.",
                false);
        }
        catch
        {
            simulationGenerated = false;
            throw;
        }
    }

    /// <summary>
    /// Vygeneruje novou simulaci pro zadaný seed bez tvorby náhledů.
    /// </summary>
    private void GenerateSimulation(SimulationSettings settings, int seed)
    {
        simulationGenerated = false;
        currentSettings = settings;
        sim ??= new SimulatorUtils();
        sim.SetSeed(seed);

        sim.ImageRandGenerator(
            settings.HeightExternal,
            settings.WidthExternal,
            settings.HeightInternal,
            settings.WidthInternal,
            settings.Noise,
            settings.RefRadius,
            settings.SampleRadius);

        simulationGenerated = true;
    }

    /// <summary>
    /// Spustí jedno měření a vrátí jeho náhledy a textový výsledek.
    /// </summary>
    public SimulatorRunResult Run()
    {
        RunMeasurement(true, out SimulatorRunResult? result);
        return result!;
    }

    /// <summary>
    /// Provede zadaný počet měření s postupně se zvyšujícím seedem.
    /// </summary>
    /// <param name="settings">Konfigurace a počet měření.</param>
    /// <param name="csvPath">Cesta k výstupnímu CSV souboru.</param>
    /// <param name="progress">Volitelné hlášení počtu dokončených pokusů.</param>
    /// <returns>Souhrn přesnosti, úspěšnosti a časové náročnosti.</returns>
    public string RunBatch(
        SimulationSettings settings,
        string csvPath,
        IProgress<int>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (settings.SimulationCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(settings.SimulationCount));

        if ((long)settings.Seed + settings.SimulationCount - 1 > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(settings.Seed),
                "Rozsah seedů překračuje maximální hodnotu typu int.");

        if (settings.WidthExternal <= 0 || settings.HeightExternal <= 0 ||
            settings.WidthInternal <= 0 || settings.HeightInternal <= 0 ||
            settings.WidthInternal > settings.WidthExternal ||
            settings.HeightInternal > settings.HeightExternal ||
            settings.Noise < 0 || settings.Noise > 255 ||
            settings.RefRadius < 10 || settings.SampleRadius <= 0)
        {
            throw new ArgumentException("Neplatná konfigurace simulace.", nameof(settings));
        }

        simulationGenerated = false;

        var measurements = new List<Measurement>();
        var failures = new Dictionary<string, int>();
        int exceptionCount = 0;

        using var writer = new StreamWriter(csvPath, false, new UTF8Encoding(true));
        WriteCsvRow(writer,
            "Seed", "Status", "LastError", "ExceptionType", "ExceptionMessage",
            "X_sim_mm", "X_det_mm", "Abs_X_mm",
            "Y_sim_mm", "Y_det_mm", "Abs_Y_mm",
            "Z_sim_mm", "Z_det_mm", "Abs_Z_mm",
            "Radius_sim_mm", "Radius_det_mm", "Abs_Radius_mm",
            "RefRadius_sim_mm", "RefRadius_det_mm", "Abs_RefRadius_mm",
            "Frames", "InsertImage_ms", "Shift_ms", "AlignerResult_ms",
            "Total_ms", "AverageFrame_ms", "MaxFrame_ms",
            "Noise", "SampleRadius_px", "RefRadiusMax_px",
            "WidthExternal_px", "HeightExternal_px", "WidthInternal_px", "HeightInternal_px",
            "AxialMovement_mm", "RangeLateral_mm", "SampleShiftXY_mm", "RadiusFactor");

        for (int i = 0; i < settings.SimulationCount; i++)
        {
            int seed = settings.Seed + i;
            Measurement? measurement = null;
            Exception? exception = null;

            try
            {
                GenerateSimulation(settings, seed);
                measurement = RunMeasurement(false, out _);
            }
            catch (Exception ex) when (ex is ArgumentException ||
                ex is InvalidOperationException || ex is OverflowException ||
                ex is OpenCVException)
            {
                simulationGenerated = false;
                exception = ex;
            }

            if (measurement != null)
            {
                measurements.Add(measurement);

                if (!measurement.Succeeded)
                    AddFailure(failures, measurement.LastError);
            }
            else
            {
                exceptionCount++;
                AddFailure(failures, "Výjimka: " + exception!.GetType().Name);
            }

            WriteMeasurement(writer, seed, settings, measurement, exception);
            writer.Flush();

            progress?.Report(i + 1);
        }

        return CreateBatchSummary(settings.SimulationCount, measurements,
            exceptionCount, failures, csvPath);
    }

    /// <summary>
    /// Provede jedno měření a uchová číselné výsledky a naměřené časy.
    /// </summary>
    private Measurement RunMeasurement(bool showPreview, out SimulatorRunResult? preview)
    {
        preview = null;

        if (!simulationGenerated || sim == null || currentSettings == null)
        {
            throw new InvalidOperationException(
                "Nejdříve je nutné vygenerovat náhled.");
        }

        simulationGenerated = false;

        var settings = currentSettings;
        using var aligner = new OpticalElementsAligner();
        aligner.ImageOutputDirectory = null;

        int frameWidthPx = sim.GetImages[ImageKey.SampleImageTrim].Width;

        if (frameWidthPx <= 0)
            throw new InvalidOperationException("Snímek simulace má neplatnou šířku.");

        aligner.Columns = Axis.positiveX;
        aligner.Rows = Axis.positiveY;
        aligner.AxialMovement = AxialMovement;
        aligner.RangeLateral = RangeLateral;
        aligner.Task = AligningOpticalElements.Task.confocal;
        aligner.RangelateralAngle = 1;

        aligner.SampleShiftXY = GetSampleShiftXY(settings, frameWidthPx);

        float pxPerMm = frameWidthPx / aligner.RangeLateral;

        AlignError error = AlignError.Ok;
        var sw = new Stopwatch();
        double totalInsertTime = 0;
        double totalShiftTime = 0;
        double resultTime = 0;
        double maxFrameTime = 0;
        int frameCount = 0;

        while (error != AlignError.End)
        {
            Mat frame = sim.GetImages[
                aligner.GetRefSpot == null ? ImageKey.RefImageTrim : ImageKey.SampleImageTrim];

            sw.Restart();
            aligner.InsertImage(frame);
            sw.Stop();

            double insertTime = sw.Elapsed.TotalMilliseconds;

            sw.Restart();
            error = aligner.Shift(out double x, out double y, out double z);
            sw.Stop();

            double shiftTime = sw.Elapsed.TotalMilliseconds;

            totalInsertTime += insertTime;
            totalShiftTime += shiftTime;
            maxFrameTime = Math.Max(maxFrameTime, insertTime + shiftTime);
            frameCount++;

            if (error == AlignError.End)
                break;

            if (x != 0 || y != 0)
            {
                float dx = (float)(x * pxPerMm);
                float dy = (float)(y * pxPerMm);

                if (aligner.Columns == Axis.negativeX) dx = -dx;
                if (aligner.Rows == Axis.negativeY) dy = -dy;

                sim.SimSampleMoveXY(dx, dy);
            }

            if (z != 0)
                sim.SimSampleMoveZ((float)z);
        }

        CorrectionValues? reference = null;
        CorrectionValues? detected = null;

        if (aligner.Succeeded)
        {
            sw.Restart();
            var result = aligner.AlignerResult();
            sw.Stop();
            resultTime = sw.Elapsed.TotalMilliseconds;

            reference = GetReferenceValues(
                sim.GetSpots[SpotKey.SampleSpotTrim],
                sim.GetSpots[SpotKey.RefSpotTrim],
                aligner.RangeLateral,
                frameWidthPx,
                aligner.Columns,
                aligner.Rows);

            detected = new CorrectionValues(
                result.X, result.Y, result.Z, result.Radius, result.RefRadius);

            if (!reference.Value.ToArray().All(double.IsFinite) ||
                !detected.Value.ToArray().All(double.IsFinite) ||
                !detected.Value.AbsoluteError(reference.Value).ToArray().All(double.IsFinite))
            {
                throw new InvalidOperationException("Měření poskytlo neplatnou číselnou hodnotu.");
            }
        }

        var measurement = new Measurement(
            aligner.LastError.ToString(), reference, detected, frameCount,
            totalInsertTime, totalShiftTime, resultTime, maxFrameTime);

        if (showPreview)
        {
            string resultText = CreateResultText(measurement);

            if (aligner.SavedImagesDirectory != null)
                resultText += Environment.NewLine + $"Snímky: {aligner.SavedImagesDirectory}";

            preview = CreatePreview(settings, aligner.GetRefSpot,
                aligner.GetSampleSpot, resultText, true);
        }

        return measurement;
    }

    /// <summary>
    /// Vypočítá z referenčních dat simulátoru skutečné korekční posuny a poloměry.
    /// </summary>
    private static CorrectionValues GetReferenceValues(
        Spot sampleSpot,
        Spot refSpot,
        float rangeLateralMm,
        int frameWidthPx,
        Axis columns,
        Axis rows)
    {
        ArgumentNullException.ThrowIfNull(sampleSpot);
        ArgumentNullException.ThrowIfNull(refSpot);

        if (frameWidthPx <= 0)
            throw new ArgumentOutOfRangeException(nameof(frameWidthPx));

        if (!float.IsFinite(rangeLateralMm) || rangeLateralMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(rangeLateralMm));

        float xMm = (sampleSpot.GetCoordX - refSpot.GetCoordX) * rangeLateralMm / frameWidthPx;
        float yMm = (sampleSpot.GetCoordY - refSpot.GetCoordY) * rangeLateralMm / frameWidthPx;

        if (columns == Axis.negativeX) xMm = -xMm;
        if (rows == Axis.negativeY) yMm = -yMm;

        return new CorrectionValues(
            -xMm,
            -yMm,
            -sampleSpot.GetCoordZ,
            sampleSpot.GetRadius * RadiusFactor * rangeLateralMm / frameWidthPx,
            refSpot.GetRadius * RadiusFactor * rangeLateralMm / frameWidthPx);
    }

    private static float GetSampleShiftXY(SimulationSettings settings, int frameWidthPx)
    {
        return Math.Max(1f, (settings.WidthExternal - settings.WidthInternal) / 2f)
            * RangeLateral / frameWidthPx;
    }

    /// <summary>
    /// Vytvoří náhledy v souřadnicích celého obrazu a výřezu.
    /// </summary>
    private SimulatorRunResult CreatePreview(
        SimulationSettings settings,
        Spot? refSpot,
        Spot? sampleSpot,
        string resultText,
        bool showRadius)
    {
        Mat fullImage = sim!.GetImages[ImageKey.SampleImage];
        Mat trimImage = sim.GetImages[ImageKey.SampleImageTrim];

        int offsetX = (fullImage.Width - trimImage.Width) / 2;
        int offsetY = (fullImage.Height - trimImage.Height) / 2;

        Mat previewFull = DrawSampleImage(fullImage, refSpot, sampleSpot,
            settings.WidthInternal, settings.HeightInternal, offsetX, offsetY, showRadius);

        try
        {
            Mat previewTrim = DrawSampleImage(trimImage, refSpot, sampleSpot,
                settings.WidthInternal, settings.HeightInternal, showRadius: showRadius);

            return new SimulatorRunResult
            {
                PreviewFull = previewFull,
                PreviewTrim = previewTrim,
                ResultText = resultText
            };
        }
        catch
        {
            previewFull.Dispose();
            throw;
        }
    }

    private string CreateResultText(Measurement measurement)
    {
        var sb = new StringBuilder();

        if (measurement.Succeeded)
        {
            sb.AppendLine("Simulace (referenční korekční posuny):");
            AppendValues(sb, measurement.Reference!.Value,
                sim!.GetSpots[SpotKey.SampleSpotTrim], sim.GetSpots[SpotKey.RefSpotTrim]);

            sb.AppendLine();
            sb.AppendLine("Výsledek detekce (korekční posuny):");
            AppendValues(sb, measurement.Detected!.Value);

            sb.AppendLine();
            sb.AppendLine("Absolutní odchylky:");
            AppendValues(sb, measurement.Detected.Value.AbsoluteError(measurement.Reference.Value));
        }
        else
        {
            sb.AppendLine($"Měření ukončeno bez výsledku: {measurement.LastError}.");
        }

        sb.AppendLine();
        sb.AppendLine("Časová náročnost:");
        sb.AppendLine($"Počet snímků: {measurement.FrameCount}");
        sb.AppendLine($"InsertImage: {measurement.InsertTime:F3} ms");
        sb.AppendLine($"Shift: {measurement.ShiftTime:F3} ms");
        sb.AppendLine($"AlignerResult: {measurement.ResultTime:F3} ms");
        sb.AppendLine($"Celkový čas: {measurement.TotalTime:F3} ms");
        sb.AppendLine($"Průměr na snímek: {measurement.AverageFrameTime:F3} ms");
        sb.AppendLine($"Maximum na snímek: {measurement.MaxFrameTime:F3} ms");

        return sb.ToString();
    }

    private static void AppendValues(
        StringBuilder sb, CorrectionValues value, Spot? sample = null, Spot? reference = null)
    {
        sb.AppendLine($"X: {value.X:F4} mm");
        sb.AppendLine($"Y: {value.Y:F4} mm");
        sb.AppendLine($"Z: {value.Z:F4} mm");
        sb.AppendLine($"Poloměr: {value.Radius:F4} mm" +
            (sample != null ? $" ({sample.GetRadius * RadiusFactor:0.##} px)" : ""));
        sb.AppendLine($"Poloměr Ref: {value.RefRadius:F4} mm" +
            (reference != null ? $" ({reference.GetRadius * RadiusFactor:0.##} px)" : ""));
    }

    /// <summary>
    /// Uloží číselné výsledky a stav jednoho měření do CSV.
    /// </summary>
    private static void WriteMeasurement(
        StreamWriter writer, int seed, SimulationSettings settings,
        Measurement? measurement, Exception? exception)
    {
        var fields = new List<object?>
        {
            seed,
            exception != null ? "Exception" : measurement!.Succeeded ? "Ok" : "Failed",
            measurement?.LastError,
            exception?.GetType().Name,
            exception?.Message
        };

        if (measurement?.Reference is CorrectionValues reference &&
            measurement.Detected is CorrectionValues detected)
        {
            double[] expected = reference.ToArray();
            double[] actual = detected.ToArray();
            double[] errors = detected.AbsoluteError(reference).ToArray();

            for (int i = 0; i < expected.Length; i++)
            {
                fields.Add(expected[i]);
                fields.Add(actual[i]);
                fields.Add(errors[i]);
            }
        }
        else
        {
            for (int i = 0; i < 15; i++)
                fields.Add(null);
        }

        fields.AddRange(new object?[]
        {
            measurement?.FrameCount, measurement?.InsertTime, measurement?.ShiftTime,
            measurement?.ResultTime, measurement?.TotalTime, measurement?.AverageFrameTime,
            measurement?.MaxFrameTime,
            settings.Noise, settings.SampleRadius, settings.RefRadius,
            settings.WidthExternal, settings.HeightExternal,
            settings.WidthInternal, settings.HeightInternal,
            AxialMovement, RangeLateral, GetSampleShiftXY(settings, settings.WidthInternal),
            RadiusFactor
        });

        WriteCsvRow(writer, fields.ToArray());
    }

    private static void WriteCsvRow(StreamWriter writer, params object?[] fields)
    {
        var culture = CultureInfo.GetCultureInfo("cs-CZ");

        writer.WriteLine(string.Join(";", fields.Select(field =>
        {
            string value = field switch
            {
                double d => d.ToString("R", culture),
                float f => f.ToString("R", culture),
                IFormattable formattable => formattable.ToString(null, culture),
                null => "",
                _ => field.ToString() ?? ""
            };

            return "\"" + value.Replace("\"", "\"\"") + "\"";
        })));
    }

    private static void AddFailure(Dictionary<string, int> failures, string reason)
    {
        failures.TryGetValue(reason, out int count);
        failures[reason] = count + 1;
    }

    /// <summary>
    /// Vyhodnotí přesnost platných výsledků a četnost neúspěšných měření.
    /// </summary>
    private static string CreateBatchSummary(
        int count, List<Measurement> measurements,
        int exceptionCount, Dictionary<string, int> failures, string csvPath)
    {
        var successful = measurements.Where(m => m.Succeeded).ToArray();
        var sb = new StringBuilder();

        sb.AppendLine("Hromadné testování (konfokální režim):");
        sb.AppendLine($"Počet simulací: {count}");
        sb.AppendLine($"Úspěšná měření: {successful.Length}");
        sb.AppendLine($"Neúspěšná měření (LastError): {measurements.Count - successful.Length}");
        sb.AppendLine($"Výjimky: {exceptionCount}");
        sb.AppendLine($"Úspěšnost: {100.0 * successful.Length / count:F2} %");

        if (failures.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Příčiny neúspěchu:");

            foreach (var failure in failures.OrderByDescending(f => f.Value))
                sb.AppendLine($"{failure.Key}: {failure.Value}");
        }

        sb.AppendLine();
        sb.AppendLine($"Přesnost úspěšných měření [mm], n = {successful.Length}:");

        if (successful.Length > 0)
        {
            var errors = successful.Select(m =>
                m.Detected!.Value.AbsoluteError(m.Reference!.Value).ToArray()).ToArray();

            string[] names = { "X", "Y", "Z", "Poloměr", "Poloměr ref." };

            sb.AppendLine($"{"Parametr",-14} {"MAE",10} {"RMSE",10} {"Maximum",10} {"Směr.odch.",10}");

            for (int i = 0; i < names.Length; i++)
            {
                double[] values = errors.Select(e => e[i]).ToArray();
                double mae = values.Average();
                double rmse = Math.Sqrt(values.Average(v => v * v));
                double max = values.Max();

                string deviation = values.Length > 1
                    ? Math.Sqrt(values.Sum(v => (v - mae) * (v - mae)) /
                        (values.Length - 1)).ToString("F4")
                    : "—";

                sb.AppendLine($"{names[i],-14} {mae,10:F4} {rmse,10:F4} {max,10:F4} {deviation,10}");
            }
        }
        else
        {
            sb.AppendLine("Žádné platné měření.");
        }

        sb.AppendLine();
        sb.AppendLine("Časová náročnost (měření ukončená bez výjimky):");
        sb.AppendLine($"Počet měření s úplným časem: {measurements.Count}");

        if (measurements.Count > 0)
        {
            long frames = measurements.Sum(m => (long)m.FrameCount);
            double processingTime = measurements.Sum(m => m.InsertTime + m.ShiftTime);

            sb.AppendLine($"Počet snímků: {frames}");
            sb.AppendLine($"Průměr InsertImage na měření: {measurements.Average(m => m.InsertTime):F3} ms");
            sb.AppendLine($"Průměr Shift na měření: {measurements.Average(m => m.ShiftTime):F3} ms");

            if (successful.Length > 0)
                sb.AppendLine($"Průměr AlignerResult při úspěchu: {successful.Average(m => m.ResultTime):F3} ms");

            sb.AppendLine($"Průměr celkem na měření: {measurements.Average(m => m.TotalTime):F3} ms");
            sb.AppendLine($"Maximum celkem na měření: {measurements.Max(m => m.TotalTime):F3} ms");

            if (frames > 0)
                sb.AppendLine($"Průměr na snímek: {processingTime / frames:F3} ms");

            sb.AppendLine($"Maximum na snímek: {measurements.Max(m => m.MaxFrameTime):F3} ms");
        }

        sb.AppendLine();
        sb.AppendLine($"CSV: {Path.GetFullPath(csvPath)}");

        return sb.ToString();
    }

    private readonly record struct CorrectionValues(
        double X, double Y, double Z, double Radius, double RefRadius)
    {
        public double[] ToArray() => new[] { X, Y, Z, Radius, RefRadius };

        public CorrectionValues AbsoluteError(CorrectionValues reference) => new(
            Math.Abs(X - reference.X),
            Math.Abs(Y - reference.Y),
            Math.Abs(Z - reference.Z),
            Math.Abs(Radius - reference.Radius),
            Math.Abs(RefRadius - reference.RefRadius));
    }

    private sealed record Measurement(
        string LastError, CorrectionValues? Reference, CorrectionValues? Detected,
        int FrameCount, double InsertTime, double ShiftTime, double ResultTime, double MaxFrameTime)
    {
        public bool Succeeded => Reference.HasValue && Detected.HasValue;
        public double TotalTime => InsertTime + ShiftTime + ResultTime;
        public double AverageFrameTime => FrameCount > 0
            ? (InsertTime + ShiftTime) / FrameCount
            : 0;
    }

    /// <summary>
    /// Vytvoří barevný náhled s vyznačením výřezu a středů bodů.
    /// </summary>
    /// <param name="imageSample">Zdrojový snímek.</param>
    /// <param name="spotRef">Referenční bod, případně null.</param>
    /// <param name="spotSample">Bod vzorku, případně null.</param>
    /// <param name="wInternal">Šířka výřezu.</param>
    /// <param name="hInternal">Výška výřezu.</param>
    /// <param name="offsetX">Posunutí souřadnic v ose X.</param>
    /// <param name="offsetY">Posunutí souřadnic v ose Y.</param>
    /// <param name="showRadius">Určuje vykreslení poloměrů bodů.</param>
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
        int hInternal,
        int offsetX = 0,
        int offsetY = 0,
        bool showRadius = false)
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

        try
        {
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
                var center = new Point(
                    spotRef.GetCoordX + offsetX,
                    spotRef.GetCoordY + offsetY);

                Cv2.Circle(img, center, 2, new Scalar(0, 0, 255), -1);

                if (showRadius)
                {
                    Cv2.Circle(img, center, spotRef.GetRadius,
                        new Scalar(0, 0, 255), 1);
                }
            }

            if (spotSample != null)
            {
                var center = new Point(
                    spotSample.GetCoordX + offsetX,
                    spotSample.GetCoordY + offsetY);

                Cv2.Circle(img, center, 2, new Scalar(255, 0, 0), -1);

                if (showRadius)
                {
                    Cv2.Circle(img, center, spotSample.GetRadius,
                        new Scalar(255, 0, 0), 1);
                }
            }

            return img;
        }
        catch
        {
            img.Dispose();
            throw;
        }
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
