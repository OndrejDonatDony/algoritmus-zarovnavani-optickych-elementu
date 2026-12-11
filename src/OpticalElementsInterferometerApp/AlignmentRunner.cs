using AligningOpticalElements;
using OpenCvSharp;
using System;
using System.Diagnostics;
using System.IO;

// Separate name to avoid collision with the simulator enum.
/// <summary>
/// Stavy řídicího automatu skutečného měření.
/// </summary>
enum MeasurementState
{
    WaitingForReferenceImage,
    WaitingForSampleImage,
    Processing,
    WaitingForImageXY,
    WaitingForImageZ,
    Test
}

/// <summary>
/// Řídí manuální měření interferometrem a komunikaci s uživatelem.
/// </summary>
class AlignmentRunner
{
    /// <summary>
    /// Vstupní bod aplikace; zachytává vybrané výjimky a nastavuje návratový kód.
    /// </summary>
    static void Main()
    {
        try { Run(); }
        catch (Exception ex) when (ex is ArgumentException ||
            ex is InvalidOperationException || ex is IOException ||
            ex is OpenCVException)
        {
            Console.Error.WriteLine($"Měření ukončeno: {ex.Message}");
            Environment.ExitCode = 1;
        }
    }

    /// <summary>
    /// Inicializuje algoritmus a řídí načítání snímků, posuny a výpis výsledku.
    /// </summary>
    /// <exception cref="InvalidOperationException">Neočekávaný stav měření nebo nedostupný výsledek.</exception>
    /// <exception cref="IOException">Ukončený vstup při načítání snímku.</exception>
    /// <remarks>Obrazová data jsou uvolněna i při výjimce.</remarks>
    static void Run()
    {
        var aligner = new OpticalElementsAligner
        {
            Task = AligningOpticalElements.Task.confocal,
            RangeLateral = 50f, //mm
            AxialMovement = 2, //mm
            Columns = Axis.positiveX, 
            Rows = Axis.negativeY,
            SampleShiftXY = 5, //mm,degree
            ShiftLayers = 3, 
            RangelateralAngle = 1, //degree
            LeverArmLength = 5 //mm
        };

        aligner.InitSpotMap();
        var state = MeasurementState.WaitingForReferenceImage;
        Mat? image = null;
        int width = 0, height = 0;
        bool zPairValid = false;
        try
        {
            for (long iteration = 0; iteration < aligner.MaxIterations; iteration++)
            {
                switch (state)
                {
                    case MeasurementState.WaitingForReferenceImage:
                        ReplaceImage(ref image, "Nahrajte referenční snímek bez vzorku.");
                        width = image!.Width; height = image.Height;
                        aligner.ReferenceSpot(image);

                        if (aligner.GetRefSpot != null)
                            state = MeasurementState.WaitingForSampleImage;
                        else Console.WriteLine($"Reference: {aligner.GetEvaluation}");
                        break;

                    case MeasurementState.WaitingForSampleImage:
                    case MeasurementState.WaitingForImageXY:

                        ReplaceImage(ref image, "Nahrajte snímek se vzorkem.", width, height);
                        aligner.SampleSpot(image!);
                        zPairValid = false;
                        state = MeasurementState.Processing;
                        break;

                    case MeasurementState.Processing:
                        switch (aligner.GetEvaluation)
                        {
                            case AlignError.NoSpots:
                            case AlignError.TooManySpots:

                                state = MeasurementState.WaitingForSampleImage;
                                break;

                            case AlignError.RefNotFound:
                                Console.WriteLine("Je nutné znovu získat referenci.");
                                aligner.InitSpotMap();
                                state = MeasurementState.WaitingForReferenceImage;
                                break;

                            case AlignError.SearchExhausted:
                                Console.WriteLine("Vyčerpány kroky prohledávání.");
                                return;

                            case AlignError.SampleNotFound:
                            case AlignError.SampleOnEdge:

                                if (aligner.Task != AligningOpticalElements.Task.ce)
                                {
                                    Console.WriteLine(aligner.SampleMoveXY(image!));
                                    if (aligner.GetEvaluation == AlignError.SearchExhausted) return;
                                }
                                else Console.WriteLine("Vzorek CE nebyl detekován.");
                                state = MeasurementState.WaitingForImageXY;
                                break;

                            case AlignError.NoSampleShift:
                                Console.WriteLine("Z nelze určit: nebyla zjištěna změna poloměru.");
                                return;

                            case AlignError.MissingZ:
                                Console.WriteLine($"Posuňte vzorek v ose Z o {aligner.AxialMovement} mm.");
                                zPairValid = true;
                                state = MeasurementState.WaitingForImageZ;
                                break;

                            case AlignError.Ok:
                                state = MeasurementState.Test;
                                break;

                            default:
                                throw new InvalidOperationException($"Unexpected state: {aligner.GetEvaluation}");
                        }
                        break;

                    case MeasurementState.WaitingForImageZ:
                        ReplaceImage(ref image, "Nahrajte snímek po axiálním posunu.", width, height);
                        aligner.SampleSpot(image!);
                        if (zPairValid && aligner.GetEvaluation == AlignError.MissingZ)
                        {
                            aligner.SampleMoveZ(image!);
                        }
                        else
                        {
                            Debug.WriteLine(
                                $"[AlignZ] Returning to processing: {aligner.GetEvaluation}");
                        }

                        zPairValid = false;
                        state = MeasurementState.Processing;
                        break;

                    case MeasurementState.Test:
                        Console.WriteLine(aligner.AlignerResult(width));
                        return;
                }
            }
            Console.WriteLine("Překročen maximální počet iterací.");
        }
        finally { image?.Dispose(); }
    }

    /// <summary>
    /// Načte nový snímek a po úspěšném načtení uvolní předchozí.
    /// </summary>
    /// <param name="current">Reference na aktuální snímek.</param>
    /// <param name="prompt">Instrukce pro uživatele.</param>
    /// <param name="width">Požadovaná šířka, nula vypíná kontrolu rozměrů.</param>
    /// <param name="height">Požadovaná výška.</param>
    /// <exception cref="IOException">Ukončený vstup.</exception>
    static void ReplaceImage(ref Mat? current, string prompt, int width = 0, int height = 0)
    {
        Mat next = WaitForImage(prompt, width, height);
        current?.Dispose();
        current = next;
    }

    /// <summary>
    /// Opakovaně požaduje cestu k souboru, dokud není načten platný snímek.
    /// </summary>
    /// <param name="prompt">Instrukce pro uživatele.</param>
    /// <param name="width">Požadovaná šířka, nula vypíná kontrolu rozměrů.</param>
    /// <param name="height">Požadovaná výška.</param>
    /// <returns>Načtený šedotónový snímek; volající odpovídá za jeho uvolnění.</returns>
    /// <exception cref="IOException">Vstup byl ukončen.</exception>
    static Mat WaitForImage(string prompt, int width, int height)
    {
        while (true)
        {
            Console.WriteLine(prompt + " Zadejte cestu k souboru:");
            string? path = Console.ReadLine();

            if (path == null) 
            {
                throw new IOException("Vstup byl ukončen.");
            } 

            if (!File.Exists(path)) 
            { 
                Console.WriteLine("Soubor neexistuje."); continue; 
            }

            Mat image = Cv2.ImRead(path, ImreadModes.Grayscale);

            if (!image.Empty() && (width == 0 || (image.Width == width && image.Height == height)))
                return image;

            image.Dispose();
            Console.WriteLine("Neplatný snímek nebo odlišné rozměry.");
        }
    }
}
