using OpenCvSharp;
using System.IO;

namespace AligningOpticalElements;

/// <summary>Stavy řízení jednoho měření. Snímek vždy dodává volající.</summary>
internal enum MeasurementState
{
    WaitingForReferenceImage,
    WaitingForSampleImage,
    WaitingForImageXY,
    WaitingForImageZ,
    End
}

/// <summary>
/// Nestatický řídicí automat. Neovládá kameru ani polohovací systém,
/// nečeká na uživatelský vstup a nezískává snímky uvnitř jednotlivých stavů.
/// </summary>
internal sealed class AlignmentRunner : IDisposable
{
    private readonly OpticalElementsAligner aligner;
    private MeasurementState state = MeasurementState.WaitingForReferenceImage;
    private Mat? image;
    private int width;
    private int height;
    private long iteration;
    private bool processingImage;
    private bool disposed;
    private string? result;

    public AlignmentRunner(OpticalElementsAligner aligner)
    {
        this.aligner = aligner;
    }

    public string? ImageOutputDirectory { get; set; } = "AlignmentImages";
    public string? SavedImagesDirectory { get; private set; }
    public AlignError LastError { get; private set; } = AlignError.Ok;
    public bool Succeeded => state == MeasurementState.End && LastError == AlignError.Ok;

    /// <summary>Uloží vlastní kopii snímku až do následujícího volání Shift.</summary>
    public void InsertImage(Mat img)
    {
        ThrowIfDisposed();

        if (state == MeasurementState.End)
            throw new InvalidOperationException("Měření již skončilo; vytvořte novou instanci.");

        if (image != null)
            throw new InvalidOperationException("Před vložením dalšího snímku zavolejte Shift.");

        if (width != 0 && (img.Width != width || img.Height != height))
            throw new ArgumentException("Rozměry snímku neodpovídají referenci.", nameof(img));

        // Kamera může Mat ihned po návratu z InsertImage uvolnit nebo znovu použít.
        image = img.Clone();
    }

    /// <summary>
    /// Jeden krok měření. Zpracuje jeden snímek, případně vypočte pohyb,
    /// uloží další stav a vrátí řízení externímu programu.
    /// </summary>
    public AlignError Shift(out double x, out double y, out double z)
    {
        x = y = z = 0;
        ThrowIfDisposed();

        if (state == MeasurementState.End)
            return AlignError.End;

        if (image == null)
            throw new InvalidOperationException("Nejprve vložte snímek pomocí InsertImage.");

        // Snímek se spotřebuje právě jednou a uvolní se i při výjimce.
        using Mat current = image;
        image = null;
        iteration++;

        processingImage = true;
        try
        {
            if (iteration == 1)
            {
                aligner.InitSpotMap();
                if (!string.IsNullOrWhiteSpace(ImageOutputDirectory))
                {
                    SavedImagesDirectory = Path.Combine(
                        Path.GetFullPath(ImageOutputDirectory),
                        $"{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}");
                    Directory.CreateDirectory(SavedImagesDirectory);
                }
            }

            SaveImage(current, "input");
            double dx = 0, dy = 0, dz = 0;
            AlignError error;

            switch (state)
            {
                case MeasurementState.WaitingForReferenceImage:
                    aligner.ReferenceSpot(current);

                    if (aligner.GetRefSpot != null)
                    {
                        width = current.Width;
                        height = current.Height;
                        state = MeasurementState.WaitingForSampleImage;
                        error = AlignError.Ok;
                    }
                    else
                    {
                        error = aligner.GetEvaluation;
                    }
                    break;

                case MeasurementState.WaitingForSampleImage:
                case MeasurementState.WaitingForImageXY:
                    aligner.SampleSpot(current);
                    error = ProcessSample(current, out dx, out dy, out dz);
                    break;

                case MeasurementState.WaitingForImageZ:
                    // SampleSpot uchová vzorek před Z posunem jako SampleSpotOld.
                    aligner.SampleSpot(current);

                    if (aligner.GetEvaluation == AlignError.MissingZ)
                        aligner.SampleMoveZ(current);

                    error = ProcessSample(current, out dx, out dy, out dz);
                    break;

                default:
                    throw new InvalidOperationException($"Neočekávaný stav: {state}.");
            }

            // Při dosažení limitu už nepožadujeme další pohyb.
            if (error != AlignError.End && iteration >= aligner.MaxIterations)
                return Finish(AlignError.IterationLimit);

            if (error != AlignError.End)
            {
                LastError = error;
                x = dx;
                y = dy;
                z = dz;
            }
            return error;
        }
        catch
        {
            // Výjimka se předá hostitelskému programu, ale žádný další pohyb
            // již z této instance nelze získat.
            Finish(AlignError.ProcessingFailed);
            throw;
        }
        finally
        {
            processingImage = false;
        }
    }

    /// <summary>Vyhodnotí právě zpracovaný snímek vzorku a připraví následující krok.</summary>
    private AlignError ProcessSample(Mat current, out double x, out double y, out double z)
    {
        x = y = z = 0;

        switch (aligner.GetEvaluation)
        {
            case AlignError.NoSpots:
            case AlignError.TooManySpots:
                // Nový snímek stejné polohy, bez dalšího pohybu.
                state = MeasurementState.WaitingForSampleImage;
                return aligner.GetEvaluation;

            case AlignError.RefNotFound:
                // Externí rozhraní neumí vyžádat odstranění vzorku.
                // Nová reference proto vyžaduje nové měření.
                return Finish(AlignError.RefNotFound);

            case AlignError.SearchExhausted:
            case AlignError.NoSampleShift:
                return Finish(aligner.GetEvaluation);

            case AlignError.SampleNotFound:
            case AlignError.SampleOnEdge:
                if (aligner.Task != Task.ce)
                {
                    aligner.SampleMoveXY(current);

                    if (aligner.GetEvaluation == AlignError.SearchExhausted)
                        return Finish(AlignError.SearchExhausted);

                    // Posun při prohledávání má původní orientaci Columns/Rows.
                    (x, y) = aligner.LastShiftXY;
                }
                state = MeasurementState.WaitingForImageXY;
                return aligner.GetEvaluation;

            case AlignError.MissingZ:
                z = aligner.AxialMovement;
                state = MeasurementState.WaitingForImageZ;
                return AlignError.MissingZ;

            case AlignError.Ok:
                return Finish(AlignError.Ok);

            default:
                throw new InvalidOperationException($"Neznámý výsledek: {aligner.GetEvaluation}.");
        }
    }

    /// <summary>Ukončí měření a uloží výsledek. Na konci už nevzniká pohyb.</summary>
    private AlignError Finish(AlignError error)
    {
        result = error == AlignError.Ok
            ? aligner.AlignerResult(width)
            : $"Měření ukončeno bez výsledku: {error}.";
        LastError = error;
        state = MeasurementState.End;
        return AlignError.End;
    }

    /// <summary>Vrátí výsledek až po ukončení měření.</summary>
    public string AlignerResult()
    {
        ThrowIfDisposed();

        if (state != MeasurementState.End)
            throw new InvalidOperationException("Měření ještě nebylo ukončeno.");

        return result!;
    }

    /// <summary>Uloží binární snímek při detekci, bez zobrazování okna.</summary>
    internal void SaveProcessedImage(Mat processed)
    {
        if (processingImage)
            SaveImage(processed, "processed");
    }

    private void SaveImage(Mat img, string kind)
    {
        if (SavedImagesDirectory == null)
            return;

        string path = Path.Combine(SavedImagesDirectory, $"{iteration:D5}_{kind}.png");
        if (!Cv2.ImWrite(path, img))
            throw new IOException($"Nepodařilo se uložit snímek: {path}");
    }

    private void ThrowIfDisposed()
    {
        if (disposed)
            throw new ObjectDisposedException(nameof(OpticalElementsAligner));
    }

    public void Dispose()
    {
        if (disposed) return;
        image?.Dispose();
        image = null;
        disposed = true;
    }
}
