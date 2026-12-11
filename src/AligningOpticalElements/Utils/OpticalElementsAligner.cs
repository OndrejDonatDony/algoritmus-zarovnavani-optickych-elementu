using System.Diagnostics;
using OpenCvSharp;
using System.Text;

namespace AligningOpticalElements;

/// <summary>
/// Stavy vyhodnocení průběhu zarovnávání.
/// </summary>
public enum AlignError
{
    Ok,
    SearchExhausted,
    NoSpots,
    TooManySpots,
    RefNotFound,
    SampleNotFound,
    SampleOnEdge,
    NoSampleShift,
    MissingZ
}

/// <summary>
/// Identifikátory optických bodů v mapě bodů.
/// </summary>
public enum SpotKeyA
{
    RefSpot,
    ParSpot,
    SampleSpot,
    SampleSpotOld,
    unintSpot1,
    unintSpot2
}

/// <summary>
/// Hranice obrazu, na které byl nalezen neznámý bod.
/// </summary>
public enum SpotOnBorder
{
    None,
    Left,
    Right,
    Top,
    Bottom,
}

/// <summary>
/// Orientace souřadnicových os.
/// </summary>
public enum Axis
{
    positiveX,
    negativeX,
    negativeY,
    positiveY
}

/// <summary>
/// Režimy měření optických elementů.
/// </summary>
public enum Task
{
    confocal,
    ce,
    flat
}
/// <summary>
/// Zpracovává obrazová data a určuje polohu optických elementů.
/// </summary>
public class OpticalElementsAligner
{
    private int numOfFirstSpots;
    private bool allSpotsOnImage = false;
    private int thresholdOffset = 0;
    private int stateOfShiftXY = 0;

    private AlignError evaluation = AlignError.NoSpots;
    private SpotOnBorder spotOnBorder;

    /// <summary>
    /// Index aktuálního kroku prohledávání.
    /// </summary>
    public int GetStateOfPosition => stateOfShiftXY;
    private float sampleShiftXY = 5;
    private float rangeLateral = 50;//mm range -1 to 1
    private float rangeLateralAngle = 1;//deg range -1 to 1
    private float axialMovement = 1;//mm default
    private Axis columns = Axis.positiveX;
    private Axis rows = Axis.positiveY;
    private Task task = Task.confocal;
    private float leverArmLength = 1;
    private int shiftLayers = 1;
    private bool isZCalculated;
    /// <summary>
    /// Určuje, zda byla vypočtena axiální vzdálenost, včetně platné nulové hodnoty.
    /// </summary>
    public bool IsZCalculated => isZCalculated;
    /// <summary>
    /// Horní limit iterací odvozený od počtu vrstev prohledávání.
    /// </summary>
    public long MaxIterations => 24L * shiftLayers * (shiftLayers + 1L) + 100;
    /// <summary>
    /// Určuje, zda zvolený režim vyžaduje výpočet osy Z.
    /// </summary>
    private bool RequiresZ => task == Task.confocal || task == Task.ce;
    private (float Y, float X)[] shiftArea = Array.Empty<(float Y, float X)>();
    private (float X, float Y) lastShiftXY;
    /// <summary>
    /// Poslední požadovaný posun v osách X a Y.
    /// </summary>
    public (float X, float Y) LastShiftXY => lastShiftXY;
    /// <summary>
    /// Vytvoří instanci algoritmu a připraví vyhledávací oblast.
    /// </summary>
    public OpticalElementsAligner()
    {
        shiftArea = shiftAreaFiller();
    }
    //settings start
    /// <summary>
    /// Laterální rozsah obrazu v milimetrech.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Hodnota není konečná a kladná.</exception>
    public float RangeLateral
    {
        get => rangeLateral;
        set
        {
            rangeLateral = Positive(value, nameof(value));
        }
    }
    /// <summary>
    /// Počet vrstev prohledávané oblasti.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Počet vrstev je záporný nebo překračuje povolenou velikost pole.</exception>
    public int ShiftLayers
    {
        get => shiftLayers;
        set
        {
            if (value < 0 || value > 23169 || 4L * value * (value + 1L) > Array.MaxLength)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }
            shiftLayers = value;
            shiftArea = shiftAreaFiller();
            stateOfShiftXY = 0;
        }
    }
    /// <summary>
    /// Velikost axiálního posunu v milimetrech.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Hodnota není konečná a kladná.</exception>
    public float AxialMovement
    {
        get => axialMovement;
        set
        {
            axialMovement = Positive(value, nameof(value));
        }
    }
    /// <summary>
    /// Úhlový rozsah obrazu ve stupních.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Hodnota není konečná a kladná.</exception>
    public float RangelateralAngle
    {
        get => rangeLateralAngle;
        set
        {
            rangeLateralAngle = Positive(value, nameof(value));
        }
    }
    /// <summary>
    /// Orientace osy X.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Hodnota neodpovídá ose X.</exception>
    public Axis Columns
    {
        get => columns;
        set
        {
            if (value != Axis.positiveX && value != Axis.negativeX)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value,
                    "Columns must be assigned to the X axis.");
            }
            columns = value;
        }
    }

    /// <summary>
    /// Orientace osy Y.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Hodnota neodpovídá ose Y.</exception>
    public Axis Rows
    {
        get => rows;
        set
        {
            if (value != Axis.positiveY && value != Axis.negativeY)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value,
                    "Rows must be assigned to the Y axis.");
            }

            rows = value;
        }
    }

    /// <summary>
    /// Zvolený režim měření.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Neznámý režim měření.</exception>
    public Task Task
    {
        get => task;
        set => task = Enum.IsDefined(value) ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }
    /// <summary>
    /// Délka ramene v milimetrech.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Hodnota není konečná a kladná.</exception>
    public float LeverArmLength
    {
        get => leverArmLength;
        set
        {
            leverArmLength = Positive(value, nameof(value));
        }
    }
    /// <summary>
    /// Velikost vyhledávacího kroku v milimetrech nebo stupních podle režimu.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Hodnota není konečná a kladná.</exception>
    public float SampleShiftXY
    {
        get => sampleShiftXY;
        set => sampleShiftXY = Positive(value, nameof(value));
    }
    //settings end

    /// <summary>
    /// Získá aktuálně detekovanou hranici obrazu.
    /// </summary>
    /// <returns>Identifikátor hranice nebo None.</returns>
    public SpotOnBorder GetSpotOnBorder()
    {
        return spotOnBorder;
    }
    /// <summary>
    /// Získá nebo nastaví velikost axiálního posunu v milimetrech.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Hodnota není konečná a kladná.</exception>
    public float GetSampleShiftZ
    {
        get => axialMovement;
        set => AxialMovement = value;
    }

    /// <summary>
    /// Aktuální stav vyhodnocení měření.
    /// </summary>
    public AlignError GetEvaluation
    {
        get => evaluation;
    }
    private List<Spot> spots = new();
    private Dictionary<SpotKeyA, Spot?> spotMap = new();

    /// <summary>
    /// Vytvoří posloupnost jednotkových posunů pro spirálové prohledávání.
    /// </summary>
    /// <returns>Pole relativních posunů ve složkách Y a X.</returns>
    private (float Y, float X)[] shiftAreaFiller()
    {
        (float Y, float X)[] shiftAreaToFill = new (float Y, float X)[checked((int)(4L * shiftLayers * (shiftLayers + 1L)))];

        if (shiftLayers >= 1)
        {
            int layerInterval = shiftLayers * 2;
            int n = 0;
            int m = -1;
            int k = 0;
            int index = 0;

            while (index < shiftAreaToFill.Length)
            {
                for (int j = 0; j < layerInterval; j++)
                {
                    shiftAreaToFill[index++] = (m, n);
                }

                //90degree
                if (n == 0)
                {
                    n = m;
                    m = 0;
                }
                else if (m == 0)
                {
                    m = -n;
                    n = 0;
                }

                k++;

                //first 3.
                if (k >= 3 && k % 2 == 1)
                {
                    layerInterval--;
                }
            }
        }

        Array.Reverse(shiftAreaToFill);

        Debug.WriteLine("========== SEARCH AREA ==========");
        Debug.WriteLine($"Shift layers: {shiftLayers}");
        Debug.WriteLine($"Sample shift XY: {sampleShiftXY}");
        Debug.WriteLine($"Array length: {shiftAreaToFill.Length}");

        for (int i = 0; i < shiftAreaToFill.Length; i++)
        {
            Debug.WriteLine(
                $"[{i}] Y = {shiftAreaToFill[i].Y}, " +
                $"X = {shiftAreaToFill[i].X}");
        }

        Debug.WriteLine("=================================");

        return shiftAreaToFill;
    }

    /// <summary>
    /// Referenční bod, nebo null, pokud není dostupný.
    /// </summary>
    public Spot? GetRefSpot => spotMap.TryGetValue(SpotKeyA.RefSpot, out var s) ? s : null;
    /// <summary>
    /// Bod vzorku, nebo null, pokud není dostupný.
    /// </summary>
    public Spot? GetSampleSpot => spotMap.TryGetValue(SpotKeyA.SampleSpot, out var s) ? s : null;


    /// <summary>
    /// Sdílená konfigurace parametrů zpracování obrazu.
    /// </summary>
    public static Settings settings = new Settings(
       20,
       16,
       3,
       0.05f,
       0.01f,
       5,
       3,
       MorphShapes.Rect,
       MorphShapes.Ellipse
    );
    /// <summary>
    /// Ověří konečnou kladnou hodnotu.
    /// </summary>
    /// <param name="value">Kontrolovaná hodnota.</param>
    /// <param name="name">Název parametru pro výjimku.</param>
    /// <returns>Ověřená hodnota.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Hodnota není konečná a kladná.</exception>
    private static float Positive(float value, string name)
    {
        if (!float.IsFinite(value) || value <= 0)
        {
            throw new ArgumentOutOfRangeException(name, value, "Expected a finite positive value.");
        }
        return value;
    }

    /// <summary>
    /// Ověří neprázdný osmibitový snímek s podporovaným počtem kanálů.
    /// </summary>
    /// <param name="img">Kontrolovaný snímek.</param>
    /// <exception cref="ArgumentNullException">Snímek je null.</exception>
    /// <exception cref="ArgumentException">Snímek je prázdný nebo má nepodporovaný formát.</exception>
    private static void ValidateImage(Mat img)
    {
        ArgumentNullException.ThrowIfNull(img);

        if (img.Empty() || img.Depth() != MatType.CV_8U ||
            (img.Channels() != 1 && img.Channels() != 3 && img.Channels() != 4))
        {
            throw new ArgumentException("Expected a nonempty 8-bit image with 1, 3 or 4 channels.", nameof(img));
        }
    }

    /// <summary>
    /// Vyhodnotí aktuální stav detekce a výpočtu Z.
    /// </summary>
    public void AlignTest()
    {
        if (spots.Count == 0)
        {
            evaluation = AlignError.NoSpots;
        }
        else if (spots.Count > 3)
        {
            thresholdOffset = Math.Min(255, thresholdOffset + 1);
            evaluation = AlignError.TooManySpots;
        }
        else if (GetRefSpot == null)
        {
            evaluation = AlignError.RefNotFound;
        }
        else if (spotOnBorder != SpotOnBorder.None && task != Task.ce)
        {
            evaluation = AlignError.SampleOnEdge;
        }
        else if (GetSampleSpot == null)
        {
            evaluation = AlignError.SampleNotFound;
        }
        else if (RequiresZ && !isZCalculated)
        {
            evaluation = AlignError.MissingZ;
        }
        else
        {
            evaluation = AlignError.Ok;
        }
    }

    /// <summary>
    /// Inicializuje mapu bodů a obnoví výchozí stav měření.
    /// </summary>
    public void InitSpotMap()
    {
        spotMap.Clear();

        foreach (SpotKeyA key in Enum.GetValues(typeof(SpotKeyA)))
        {
            spotMap[key] = null;
        }

        spots.Clear();
        isZCalculated = false;
        stateOfShiftXY = 0;
        thresholdOffset = 0;
        lastShiftXY = (0, 0);
        spotOnBorder = SpotOnBorder.None;
        evaluation = AlignError.NoSpots;

        if (allSpotsOnImage)
        {
            sampleShiftXY *= 4f;
        }

        allSpotsOnImage = false;
    }

    /// <summary>
    /// Detekuje referenční bod a uloží další nalezené body.
    /// </summary>
    /// <param name="img">Referenční snímek bez vzorku.</param>
    /// <exception cref="ArgumentNullException">Snímek je null.</exception>
    /// <exception cref="ArgumentException">Snímek je prázdný nebo má nepodporovaný formát.</exception>
    /// <exception cref="InvalidOperationException">Mapa bodů nebyla inicializována.</exception>
    public void ReferenceSpot(Mat img)
    {
        ValidateImage(img);

        if (!spotMap.ContainsKey(SpotKeyA.RefSpot))
        {
            throw new InvalidOperationException("Call InitSpotMap first.");
        }

        foreach (SpotKeyA key in Enum.GetValues(typeof(SpotKeyA)))
        {
            spotMap[key] = null;
        }

        isZCalculated = false;

        List<double> distances = new List<double>();
        LoadSpots(img);

        if (spots.Count == 0)
        {
            AlignTest();
            return;
        }

        if (spots.Count > 3)
        {
            AlignTest();
            return;
        }

        if (spots.Count == 1)
        {
            spotMap[SpotKeyA.RefSpot] = spots[0];
        }
        else
        {
            foreach (Spot sp in spots)
            {
                int x = img.Width / 2 - sp.GetCoordX;
                int y = img.Height / 2 - sp.GetCoordY;

                distances.Add(x * x + y * y);
            }

            double min = distances[0];
            spotMap[SpotKeyA.RefSpot] = spots[0];

            for (int i = 1; i < distances.Count; i++)
            {
                if (distances[i] < min)
                {
                    min = distances[i];
                    spotMap[SpotKeyA.RefSpot] = spots[i];
                }
            }

            spots.Remove(spotMap[SpotKeyA.RefSpot]);
            spots.Add(spotMap[SpotKeyA.RefSpot]);

            if (spots.Count == 3)
            {
                spotMap[SpotKeyA.unintSpot1] = spots[0];
                spotMap[SpotKeyA.unintSpot2] = spots[1];
            }
            else if (spots.Count == 2)
            {
                spotMap[SpotKeyA.unintSpot1] = spots[0];
            }
        }

        this.numOfFirstSpots = spots.Count;

        AlignTest();
    }

    /// <summary>
    /// Detekuje vzorek v novém snímku a uchová předchozí vzorek pro výpočet Z.
    /// </summary>
    /// <param name="img">Snímek se vzorkem.</param>
    /// <exception cref="ArgumentNullException">Snímek je null.</exception>
    /// <exception cref="ArgumentException">Snímek je prázdný nebo má nepodporovaný formát.</exception>
    public void SampleSpot(Mat img)
    {
        ValidateImage(img);
        if (GetRefSpot == null)
        {
            evaluation = AlignError.RefNotFound;
            return;
        }

        isZCalculated = false;
        spotMap[SpotKeyA.SampleSpotOld] = GetSampleSpot?.Clone();
        spotMap[SpotKeyA.SampleSpot] = null;
        LoadSpots(img);

        if (task == Task.ce)
        {
            SampleSpotCE();
            AlignTest();
            return;
        }

        foreach (Spot detected in spots)
        {
            Debug.WriteLine(
                $"[Detection] Detected spot: X={detected.GetCoordX}, " +
                $"Y={detected.GetCoordY}, R={detected.GetRadius}");
        }
        Debug.WriteLine($"[Detection] Detected spots: {spots.Count}");

        if (spots.Count == 0)
        {
            Debug.WriteLine("[Detection] No spots detected.");
            AlignTest();
            return;
        }
        if (spots.Count == 1)
        {
            Debug.WriteLine("[Detection] Only one spot detected.");
            AlignTest();
            return;
        }
        if (spots.Count == 2)
        {
            Debug.WriteLine("[Detection] Two spots detected.");

            for (int i = 0; i < spots.Count; i++)
            {
                double dxRef = spotMap[SpotKeyA.RefSpot].GetCoordX - spots[i].GetCoordX;
                double dyRef = spotMap[SpotKeyA.RefSpot].GetCoordY - spots[i].GetCoordY;
                double refSpotCheck = dxRef * dxRef + dyRef * dyRef;

                Spot unit1 = spotMap[SpotKeyA.unintSpot1];
                Spot unit2 = spotMap[SpotKeyA.unintSpot2];

                double Unit1SpotCheck = double.MaxValue;
                double Unit2SpotCheck = double.MaxValue;

                if (unit1 != null)
                {
                    double dxUnit1 = unit1.GetCoordX - spots[i].GetCoordX;
                    double dyUnit1 = unit1.GetCoordY - spots[i].GetCoordY;

                    Unit1SpotCheck = dxUnit1 * dxUnit1 + dyUnit1 * dyUnit1;
                }

                if (unit2 != null)
                {
                    double dxUnit2 = unit2.GetCoordX - spots[i].GetCoordX;
                    double dyUnit2 = unit2.GetCoordY - spots[i].GetCoordY;

                    Unit2SpotCheck = dxUnit2 * dxUnit2 + dyUnit2 * dyUnit2;
                }

                if (refSpotCheck < 9)
                {
                    continue;
                }

                if (Unit1SpotCheck < 9 || Unit2SpotCheck < 9)
                {
                    spotMap[SpotKeyA.ParSpot] = spots[i];
                    Debug.WriteLine("[Detection] Parasitic spot identified.");
                }
                else
                {
                    spotMap[SpotKeyA.SampleSpot] = spots[i];

                    Debug.WriteLine(
                        $"[Detection] Sample spot: X={spots[i].GetCoordX}, " +
                        $"Y={spots[i].GetCoordY}, " +
                        $"R={spots[i].GetRadius}");
                }
            }
        }
        if (spots.Count == 3)
        {
            Debug.WriteLine("[Detection] Three spots detected.");
            for (int i = 0; i < spots.Count; i++)
            {
                double dxRef = spotMap[SpotKeyA.RefSpot].GetCoordX - spots[i].GetCoordX;
                double dyRef = spotMap[SpotKeyA.RefSpot].GetCoordY - spots[i].GetCoordY;
                double refSpotCheck = dxRef * dxRef + dyRef * dyRef;

                Spot unit1 = spotMap[SpotKeyA.unintSpot1];
                Spot unit2 = spotMap[SpotKeyA.unintSpot2];

                double Unit1SpotCheck = double.MaxValue;
                double Unit2SpotCheck = double.MaxValue;

                if (unit1 != null)
                {
                    double dxUnit1 = unit1.GetCoordX - spots[i].GetCoordX;
                    double dyUnit1 = unit1.GetCoordY - spots[i].GetCoordY;
                    Unit1SpotCheck = dxUnit1 * dxUnit1 + dyUnit1 * dyUnit1;
                }

                if (unit2 != null)
                {
                    double dxUnit2 = unit2.GetCoordX - spots[i].GetCoordX;
                    double dyUnit2 = unit2.GetCoordY - spots[i].GetCoordY;
                    Unit2SpotCheck = dxUnit2 * dxUnit2 + dyUnit2 * dyUnit2;
                }

                double parSpotCheck = Unit2SpotCheck + Unit1SpotCheck;

                if (refSpotCheck < 9)
                {
                    continue;
                }
                if (Unit1SpotCheck < 9 || Unit2SpotCheck < 9)
                {
                    spotMap[SpotKeyA.ParSpot] = spots[i];
                }
                else
                {
                    Debug.WriteLine($"[Detection] Sample spot: X={spots[i].GetCoordX}, Y={spots[i].GetCoordY}, R={spots[i].GetRadius}");
                    spotMap[SpotKeyA.SampleSpot] = spots[i];

                }
            }

        }
        AlignTest();
    }
    /// <summary>
    /// Vyhledá bod vzorku v blízkosti reference v režimu CE.
    /// </summary>
    private void SampleSpotCE()
    {
        Spot reference = spotMap[SpotKeyA.RefSpot];

        if (reference == null)
        {
            evaluation = AlignError.RefNotFound;
            return;
        }

        foreach (Spot spot in spots)
        {
            double dx = reference.GetCoordX - spot.GetCoordX;
            double dy = reference.GetCoordY - spot.GetCoordY;

            double distance = dx * dx + dy * dy;

            if (distance < 9)
            {
                spotMap[SpotKeyA.SampleSpot] = spot;

                Debug.WriteLine(
                    $"[Detection/CE] Sample spot: R={spot.GetRadius}");

                return;
            }
        }
    }
    /// <summary>
    /// Určí další vyhledávací nebo korekční posun vzorku.
    /// </summary>
    /// <param name="img">Snímek předaný volajícím; aktuální implementace jej přímo nepoužívá.</param>
    /// <returns>Textová instrukce k posunu nebo informace o vyčerpání prohledávání.</returns>
    public string SampleMoveXY(Mat img)
    {
        AlignTest();

        float range = task == Task.flat
            ? rangeLateralAngle
            : rangeLateral;

        string unit = task == Task.flat ? "°" : " mm";

        float dx = 0;
        float dy = 0;

        lastShiftXY = (0, 0);

        if (spotOnBorder != SpotOnBorder.None)
        {
            Debug.WriteLine(
                $"[AlignXY] Spot detected at image boundary: {spotOnBorder}.");

            switch (spotOnBorder)
            {
                case SpotOnBorder.Left:
                    dx = sampleShiftXY;
                    break;

                case SpotOnBorder.Right:
                    dx = -sampleShiftXY;
                    break;

                case SpotOnBorder.Top:
                    dy = sampleShiftXY;
                    break;

                case SpotOnBorder.Bottom:
                    dy = -sampleShiftXY;
                    break;
            }

            if (columns == Axis.negativeX)
                dx = -dx;

            if (rows == Axis.negativeY)
                dy = -dy;

            lastShiftXY = (dx, dy);

            Debug.WriteLine(
                $"[AlignXY] Boundary correction: " +
                $"X={dx:F4}{unit}, Y={dy:F4}{unit}.");

            AlignTest();

            return $"Detekován bod na hranici obrazu. " +
                   $"Proveďte korekční posun vzorku: " +
                   $"X = {dx:F4}{unit}, Y = {dy:F4}{unit}.";
        }

        if (spots.Count == 3 && !allSpotsOnImage)
        {
            stateOfShiftXY = 0;
            sampleShiftXY /= 4f;
            allSpotsOnImage = true;

            Debug.WriteLine(
                $"[AlignXY] Three spots detected. " +
                $"Search step reduced to {sampleShiftXY:F4}{unit}.");
        }
        else if (spots.Count != 3 && allSpotsOnImage)
        {
            stateOfShiftXY = 0;
            sampleShiftXY *= 4f;
            allSpotsOnImage = false;

            Debug.WriteLine(
                $"[AlignXY] Number of detected spots changed. " +
                $"Search step increased to {sampleShiftXY:F4}{unit}.");
        }

        if (shiftArea == null || shiftArea.Length == 0)
        {
            Debug.WriteLine(
                "[AlignXY] Search area has not been initialized.");

            evaluation = AlignError.SearchExhausted;

            return "Prohledávaná oblast nebyla inicializována.";
        }

        if (stateOfShiftXY >= shiftArea.Length)
        {
            Debug.WriteLine(
                $"[AlignXY] Search exhausted. " +
                $"Total search steps: {shiftArea.Length}.");

            evaluation = AlignError.SearchExhausted;

            return "Prohledávání oblasti bylo ukončeno. " +
                   "Všechny dostupné vyhledávací pozice byly vyčerpány.";
        }

        dx = shiftArea[stateOfShiftXY].X * sampleShiftXY;
        dy = shiftArea[stateOfShiftXY].Y * sampleShiftXY;

        if (columns == Axis.negativeX)
        {
            dx = -dx;
        }

        if (rows == Axis.negativeY)
        {
            dy = -dy;
        }

        lastShiftXY = (dx, dy);

        Debug.WriteLine(
            $"[AlignXY] Search step {stateOfShiftXY + 1}/{shiftArea.Length}: " +
            $"X={dx:F4}{unit}, Y={dy:F4}{unit}.");

        stateOfShiftXY++;

        AlignTest();

        return $"Proveďte posun vzorku: " + $"X = {dx:F4}{unit}, Y = {dy:F4}{unit}.";
    }
    /// <summary>
    /// Vypočítá axiální vzdálenost ze změny poloměru po známém posunu.
    /// </summary>
    /// <param name="img">Snímek po axiálním posunu, použitý k validaci vstupu.</param>
    /// <exception cref="ArgumentNullException">Snímek je null.</exception>
    /// <exception cref="ArgumentException">Snímek je prázdný nebo má nepodporovaný formát.</exception>
    /// <remarks>Při nezměněném poloměru nastaví stav NoSampleShift. Platný výsledek může být nulový.</remarks>
    public void SampleMoveZ(Mat img)
    {
        ValidateImage(img);
        isZCalculated = false;
        if (spotMap[SpotKeyA.SampleSpotOld] == null ||
            spotMap[SpotKeyA.SampleSpot] == null ||
            spotMap[SpotKeyA.RefSpot] == null)
        {
            evaluation = GetRefSpot == null ? AlignError.RefNotFound : GetSampleSpot == null ? AlignError.SampleNotFound : AlignError.NoSampleShift;
            Debug.WriteLine("[AlignZ] Missing reference, current or previous sample spot.");
            return;
        }

        Spot sampleOld = spotMap[SpotKeyA.SampleSpotOld];
        Spot sample = spotMap[SpotKeyA.SampleSpot];
        Spot reference = spotMap[SpotKeyA.RefSpot];

        Debug.WriteLine($"[AlignZ] Previous sample: X={sampleOld.GetCoordX}, Y={sampleOld.GetCoordY}, R={sampleOld.GetRadius}");
        Debug.WriteLine($"[AlignZ] Current sample: X={sample.GetCoordX}, Y={sample.GetCoordY}, R={sample.GetRadius}");
        Debug.WriteLine($"[AlignZ] Reference spot: X={reference.GetCoordX}, Y={reference.GetCoordY}, R={reference.GetRadius}");

        int sampleRadius = sampleOld.GetRadius;
        int sampleRadiusUpdate = sample.GetRadius;
        int refRadius = reference.GetRadius;

        Debug.WriteLine(
            $"[AlignZ] Input radii [px]: RC={refRadius}, RVS={sampleRadiusUpdate}, RV={sampleRadius}, " +
            $"RV - RVS={sampleRadius - sampleRadiusUpdate}; axial shift={axialMovement} mm");


        if (sampleRadius == sampleRadiusUpdate)
        {
            evaluation = AlignError.NoSampleShift;
            Debug.WriteLine("[AlignZ] No measurable radius change.");
            return;
        }
        float sampleDistanceZ = axialMovement * (refRadius - sampleRadiusUpdate) / (sampleRadius - sampleRadiusUpdate);
        Debug.WriteLine($"[AlignZ] Calculated distance: {sampleDistanceZ:F4} mm");

        spotMap[SpotKeyA.SampleSpot] = new Spot(
            sample.GetCoordX,
            sample.GetCoordY,
            sample.GetRadius,
            sampleDistanceZ);
        isZCalculated = true;
        AlignTest();
    }

    /// <summary>
    /// Detekuje kontury, těžiště a poloměry optických bodů a kontroluje hranici obrazu.
    /// </summary>
    /// <param name="img">Vstupní snímek.</param>
    private void LoadSpots(Mat img)
    {
        List<Spot> sp = new List<Spot>();

        if (img == null || img.Empty())
        {
            spots.Clear();
            spotOnBorder = SpotOnBorder.None;
            Debug.WriteLine("[Detection] Input image is null or empty.");
            return;
        }

        Mat bin = ProcessingImg(img);

        Cv2.FindContours(
            bin,
            out Point[][] contours,
            out HierarchyIndex[] hierarchy,
            RetrievalModes.External,
            ContourApproximationModes.ApproxSimple
        );

        int foundCount = 0;
        int devSpotY = (int)(bin.Height * bin.Width / 100 * settings.DevSpotY);

        for (int i = 0; i < contours.Length; i++)
        {
            double area = Cv2.ContourArea(contours[i]);

            if (area < 5)
            {
                continue;
            }

            int minY = int.MaxValue;
            int maxY = int.MinValue;

            for (int a = 0; a < contours[i].Length; a++)
            {
                int y = contours[i][a].Y;

                if (y < minY)
                {
                    minY = y;
                }

                if (y > maxY)
                {
                    maxY = y;
                }
            }

            int minX = contours[i].Min(p => p.X);
            int maxX = contours[i].Max(p => p.X);

            int diameterX = maxX - minX;
            int diameterY = maxY - minY;

            Moments mom = Cv2.Moments(contours[i]);

            if (Math.Abs(mom.M00) < 1e-9)
            {
                continue;
            }

            int xImg = (int)Math.Round(mom.M10 / mom.M00);
            int yImg = (int)Math.Round(mom.M01 / mom.M00);

            int radiusPx = (int)Math.Round(diameterY / 2.0);

            if (radiusPx >= 2)
            {
                foundCount++;
                sp.Add(new Spot(xImg, yImg, radiusPx, 0f));
            }
        }

        using (Mat gray = ToGray(img))
        {
            for (int i = 0; i < sp.Count; i++)
            {
                Spot spot = sp[i];

                int maxRadius = Math.Min(
                    Math.Min(spot.GetCoordX, gray.Cols - 1 - spot.GetCoordX),
                    Math.Min(spot.GetCoordY, gray.Rows - 1 - spot.GetCoordY));

                for (int j = 0; j < sp.Count; j++)
                {
                    if (i == j)
                    {
                        continue;
                    }

                    double dx = spot.GetCoordX - sp[j].GetCoordX;
                    double dy = spot.GetCoordY - sp[j].GetCoordY;

                    int distance = (int)Math.Floor(Math.Sqrt(dx * dx + dy * dy));

                    maxRadius = Math.Min(maxRadius, distance - sp[j].GetRadius - 1);
                }

                int? measuredRadius = MeasureRadiusFromProfile(
                    gray,
                    spot.GetCoordX,
                    spot.GetCoordY,
                    spot.GetRadius,
                    maxRadius);

                if (measuredRadius.HasValue)
                {
                    sp[i] = new Spot(
                        spot.GetCoordX,
                        spot.GetCoordY,
                        measuredRadius.Value,
                        spot.GetCoordZ);
                }

                Debug.WriteLine(
                    $"[Radius] Spot at ({spot.GetCoordX}, {spot.GetCoordY}): " +
                    $"contour={spot.GetRadius} px, " +
                    $"profile={(measuredRadius.HasValue ? $"{measuredRadius.Value} px" : "not found")}");
            }
        }

        FindWhiteBorder(bin);

        spots = sp;
        bin.Dispose();
    }

    /// <summary>
    /// Vyhledá neznámou souvislou komponentu dotýkající se hranice obrazu.
    /// </summary>
    /// <param name="bw">Binární obraz.</param>
    protected void FindWhiteBorder(Mat bw)
    {
        spotOnBorder = SpotOnBorder.None;

        using Mat labels = new();
        using Mat stats = new();
        using Mat centroids = new();

        int count = Cv2.ConnectedComponentsWithStats(
            bw, labels, stats, centroids,
            PixelConnectivity.Connectivity8,
            MatType.CV_32S);

        for (int i = 1; i < count; i++)
        {
            int x = stats.At<int>(i, (int)ConnectedComponentsTypes.Left);
            int y = stats.At<int>(i, (int)ConnectedComponentsTypes.Top);
            int w = stats.At<int>(i, (int)ConnectedComponentsTypes.Width);
            int h = stats.At<int>(i, (int)ConnectedComponentsTypes.Height);

            if (IsKnownSpot(x, y, w, h))
            {
                continue;
            }

            if (y == 0)
            {
                spotOnBorder = SpotOnBorder.Top;
            }
            else if (y + h >= bw.Rows)
            {
                spotOnBorder = SpotOnBorder.Bottom;
            }
            else if (x == 0)
            {
                spotOnBorder = SpotOnBorder.Left;
            }
            else if (x + w >= bw.Cols)
            {
                spotOnBorder = SpotOnBorder.Right;
            }

            if (spotOnBorder != SpotOnBorder.None)
            {
                return;
            }
        }
    }

    /// <summary>
    /// Ověří, zda ohraničující obdélník obsahuje známý bod.
    /// </summary>
    /// <param name="x">Levý okraj.</param>
    /// <param name="y">Horní okraj.</param>
    /// <param name="w">Šířka obdélníku.</param>
    /// <param name="h">Výška obdélníku.</param>
    /// <returns>True, pokud obdélník obsahuje známý bod.</returns>
    private bool IsKnownSpot(int x, int y, int w, int h)
    {
        SpotKeyA[] knownKeys =
        {
            SpotKeyA.RefSpot,
            SpotKeyA.ParSpot,
            SpotKeyA.unintSpot1,
            SpotKeyA.unintSpot2
        };

        foreach (var key in knownKeys)
        {
            if (!spotMap.TryGetValue(key, out var spot) || spot == null)
            {
                continue;
            }

            int sx = spot.GetCoordX;
            int sy = spot.GetCoordY;

            if (sx >= x && sx < x + w &&
                sy >= y && sy < y + h)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Provede kompletní předzpracování obrazu pro detekci bodů.
    /// </summary>
    /// <param name="img">Vstupní obraz.</param>
    /// <returns>Vyčištěný binární obraz připravený pro detekci kontur.</returns>
    private Mat ProcessingImg(Mat img)
    {
        Mat grayImg = ToGray(img);
        Mat enhancedImg = EnhanceImage(grayImg);
        Mat thresholdImg = Threshold(enhancedImg);
        Mat morphCloseImg = MorphClosing(thresholdImg);
        Mat morphOpenImg = MorphOpening(morphCloseImg);

        grayImg.Dispose();
        enhancedImg.Dispose();
        thresholdImg.Dispose();
        morphCloseImg.Dispose();

        return morphOpenImg;
    }

    /// <summary>
    /// Převede vstupní obraz do odstínů šedi.
    /// </summary>
    /// <param name="img">Vstupní obraz.</param>
    /// <returns>Jednokanálový šedotónový obraz.</returns>
    private Mat ToGray(Mat img)
    {
        if (img.Channels() == 1)
        {
            return img.Clone();
        }

        Mat g = new();

        Cv2.CvtColor(
            img,
            g,
            img.Channels() == 4
                ? ColorConversionCodes.BGRA2GRAY
                : ColorConversionCodes.BGR2GRAY);

        return g;
    }

    /// <summary>
    /// Zvýší kontrast obrazu a redukuje šum.
    /// </summary>
    /// <param name="img">Vstupní obraz.</param>
    /// <returns>Upravený obraz po mediánovém filtru a CLAHE.</returns>
    private Mat EnhanceImage(Mat img)
    {
        Mat claheImg = new Mat();

        var clahe = Cv2.CreateCLAHE(
            clipLimit: settings.ClipLimit,
            tileGridSize: new Size(
                settings.TileGridSize,
                settings.TileGridSize));

        clahe.Apply(img, claheImg);
        clahe.Dispose();

        Mat medianImg = new Mat();

        Cv2.MedianBlur(claheImg, medianImg, 3);
        claheImg.Dispose();

        return medianImg;
    }

    /// <summary>
    /// Provede binární prahování obrazu.
    /// </summary>
    /// <param name="img">Vstupní obraz.</param>
    /// <returns>Binární obraz.</returns>
    private Mat Threshold(Mat img)
    {
        Mat bw = new Mat();

        int minimumPixels = (int)(img.Height * img.Width / 100.0 * settings.MinimumPixels);

        int whiteCount = 0;
        int k = 2;
        int th = 127;

        for (int i = 0; i < 8; i++)
        {
            Cv2.Threshold(img, bw, th, 255, ThresholdTypes.Binary);

            double thCompute = 127.5 / k;
            whiteCount = Cv2.CountNonZero(bw);

            if (whiteCount < minimumPixels)
            {
                th -= (int)thCompute;
            }
            else
            {
                th += (int)thCompute;
            }

            k *= 2;
        }

        Cv2.Threshold(img, bw, th, 255, ThresholdTypes.Binary);
        whiteCount = Cv2.CountNonZero(bw);

        int whiteCountPost = 0;
        int maxPixelsDiff = (int)(img.Height * img.Width / 100.0 * settings.MaxPixelsDiff);

        for (int i = 0; i < 50 && th > 0; i++)
        {
            th--;

            Cv2.Threshold(img, bw, th, 255, ThresholdTypes.Binary);
            whiteCountPost = Cv2.CountNonZero(bw);

            if (whiteCountPost - whiteCount > maxPixelsDiff)
            {
                th++;
                break;
            }
            else
            {
                whiteCount = whiteCountPost;
            }
        }

        th = Math.Clamp(th + thresholdOffset, 0, 255);

        Cv2.Threshold(img, bw, th, 255, ThresholdTypes.Binary);

        Debug.WriteLine($"[Threshold] Value: {th}, offset: {thresholdOffset}");

        return bw;
    }

    /// <summary>
    /// Provede morfologickou operaci uzavření.
    /// </summary>
    /// <param name="img">Binární obraz.</param>
    /// <returns>Obraz po morfologickém uzavření.</returns>
    private Mat MorphClosing(Mat img)
    {
        Mat imgClosing = new Mat();

        Mat kernel = Cv2.GetStructuringElement(
            MorphShapes.Rect,
            new Size(5, 5));

        Cv2.MorphologyEx(img, imgClosing, MorphTypes.Close, kernel);

        kernel.Dispose();

        return imgClosing;
    }

    /// <summary>
    /// Odstraní malé objekty a šum z obrazu.
    /// </summary>
    /// <param name="img">Binární obraz.</param>
    /// <returns>Vyčištěný obraz bez malých artefaktů.</returns>
    private Mat MorphOpening(Mat img)
    {
        Mat result = new Mat();

        Mat kernel = Cv2.GetStructuringElement(
            MorphShapes.Ellipse,
            new Size(3, 3));

        Cv2.MorphologyEx(img, result, MorphTypes.Open, kernel);

        kernel.Dispose();

        return result;
    }

    /// <summary>
    /// Odhadne poloměr bodu z nejvýraznějšího radiálního poklesu jasu.
    /// </summary>
    /// <param name="gray">Šedotónový obraz.</param>
    /// <param name="centerX">Souřadnice X středu.</param>
    /// <param name="centerY">Souřadnice Y středu.</param>
    /// <param name="minRadius">Dolní mez hledání poloměru.</param>
    /// <param name="maxRadius">Horní mez hledání poloměru.</param>
    /// <returns>Odhad poloměru v pixelech nebo null, pokud nebyl nalezen.</returns>
    private static int? MeasureRadiusFromProfile(
        Mat gray,
        int centerX,
        int centerY,
        int minRadius,
        int maxRadius)
    {
        const int angleCount = 72;
        const int window = 3;
        const double minBrightnessDrop = 4.0;

        int firstRadius = Math.Max(window, minRadius);
        int lastRadius = maxRadius - window;

        if (firstRadius > lastRadius)
        {
            return null;
        }

        var profile = new double[maxRadius + 1];

        for (int angleIndex = 0; angleIndex < angleCount; angleIndex++)
        {
            double angle = 2.0 * Math.PI * angleIndex / angleCount;
            double cos = Math.Cos(angle);
            double sin = Math.Sin(angle);

            for (int radius = 0; radius <= maxRadius; radius++)
            {
                int x = centerX + (int)Math.Round(radius * cos);
                int y = centerY + (int)Math.Round(radius * sin);

                profile[radius] += gray.At<byte>(y, x);
            }
        }

        int? bestRadius = null;
        double bestDrop = minBrightnessDrop;

        for (int radius = firstRadius; radius <= lastRadius; radius++)
        {
            double inside = 0;
            double outside = 0;

            for (int offset = 1; offset <= window; offset++)
            {
                inside += profile[radius - offset];
                outside += profile[radius + offset];
            }

            double drop = (inside - outside) / (window * angleCount);

            if (drop > bestDrop)
            {
                bestDrop = drop;
                bestRadius = radius;
            }
        }

        return bestRadius;
    }

    /// <summary>
    /// Sestaví textový výsledek dokončeného měření podle zvoleného režimu.
    /// </summary>
    /// <param name="imgWidth">Šířka snímku v pixelech.</param>
    /// <returns>Formátované souřadnice a poloměry.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Šířka snímku není kladná.</exception>
    /// <exception cref="InvalidOperationException">Výsledek měření není dostupný.</exception>
    public String AlignerResult(int imgWidth)
    {
        if (imgWidth <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(imgWidth));
        }

        if (GetRefSpot == null || GetSampleSpot == null ||
            evaluation != AlignError.Ok || (RequiresZ && !isZCalculated))
        {
            throw new InvalidOperationException("No completed alignment result is available.");
        }

        float sampleDistanceX = 0;
        float sampleDistanceY = 0;

        float range = task == Task.flat ? rangeLateralAngle : rangeLateral;

        if (columns == Axis.positiveX)
        {
            sampleDistanceX = (GetSampleSpot.GetCoordX - GetRefSpot.GetCoordX) * range / imgWidth;
        }
        else if (columns == Axis.negativeX)
        {
            sampleDistanceX = -(GetSampleSpot.GetCoordX - GetRefSpot.GetCoordX) * range / imgWidth;
        }

        if (rows == Axis.positiveY)
        {
            sampleDistanceY = (GetSampleSpot.GetCoordY - GetRefSpot.GetCoordY) * range / imgWidth;
        }
        else if (rows == Axis.negativeY)
        {
            sampleDistanceY = -(GetSampleSpot.GetCoordY - GetRefSpot.GetCoordY) * range / imgWidth;
        }

        var sb = new StringBuilder();

        if (task == Task.confocal)
        {
            float sampleDistanceZ = GetSampleSpot.GetCoordZ;
            float radius = GetSampleSpot.GetRadius * rangeLateral / imgWidth;
            float refRadius = GetRefSpot.GetRadius * rangeLateral / imgWidth;

            sb.AppendLine($"X(mm) = {sampleDistanceX:F4}")
              .AppendLine($"Y(mm) = {sampleDistanceY:F4}")
              .AppendLine($"Z(mm) = {sampleDistanceZ:F4}")
              .AppendLine($"radius(mm) = {radius:F4}")
              .AppendLine($"refRadius(mm) = {refRadius:F4}");
        }
        else if (task == Task.flat)
        {
            float radius = (float)(GetSampleSpot.GetRadius * (leverArmLength * Math.Sin(rangeLateralAngle * Math.PI / 180) / imgWidth));
            float refRadius = (float)(GetRefSpot.GetRadius * (leverArmLength * Math.Sin(rangeLateralAngle * Math.PI / 180) / imgWidth));

            sb.AppendLine($"X(degree) = {sampleDistanceX:F4}")
              .AppendLine($"Y(degree) = {sampleDistanceY:F4}")
              .AppendLine($"radius(mm) = {radius:F4}")
              .AppendLine($"refRadius(mm) = {refRadius:F4}");
        }
        else if (task == Task.ce)
        {
            float radius = GetSampleSpot.GetRadius * rangeLateral / imgWidth;
            float refRadius = GetRefSpot.GetRadius * rangeLateral / imgWidth;
            float sampleDistanceZ = GetSampleSpot.GetCoordZ;

            sb.AppendLine($"Z(mm) = {sampleDistanceZ:F4}")
              .AppendLine($"radius(mm) = {radius:F4}")
              .AppendLine($"refRadius(mm) = {refRadius:F4}");
        }

        return sb.ToString();
    }
}
