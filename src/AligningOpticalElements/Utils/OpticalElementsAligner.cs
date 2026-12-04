using OpenCvSharp;
using System.Text;

namespace AligningOpticalElements;

public enum AlignError
{
    Ok,
    NoSpots,
    TooManySpots,
    RefNotFound,
    SampleNotFound,
    SampleOnEdge,
    NoSampleShift,
    MissingZ
}

public enum SpotKeyA
{
    RefSpot,
    ParSpot,
    SampleSpot,
    SampleSpotShiftZ,
    unintSpot1,
    unintSpot2
}

public enum SpotOnBorder
{
    None,
    Left,
    Right,
    Top,
    Bottom,
}

public enum Axis
{
    positiveX,
    negativeX,
    negativeY,
    positiveY
}

public enum Task
{
    confocal,
    ce,
    flat
}
public class OpticalElementsAligner
{

    private List<Spot> spots = new();
    private Dictionary<SpotKeyA, Spot> spotMap = new();

    // Původní příznak sloužil k otočení znaménka při dalším výpočtu Z.
    // private bool firstAlignCoordZ = false;

    private int numOfFirstSpots;
    private bool allSpotsOnImage = false;

    private int sampleShiftXY = 0;
    private int pixelsDiff;

    private int stateOfShiftXY = 0;
    private float px = 5.248f;
    private AlignError evaluation = AlignError.NoSpots;
    private SpotOnBorder spotOnBorder;
    public IReadOnlyList<Spot> GetSpots => spots;
    public IReadOnlyDictionary<SpotKeyA, Spot> GetSpotMap => spotMap;
    public int GetStateOfPosition => stateOfShiftXY;
    public int GetPixelsDiff => pixelsDiff;

    private float rangeLateral = 50;//mm range -1 to 1
    private float rangelateralAngle = 1;//deg range -1 to 1
    private float axialMovement = 1;//mm default
    private Axis rows = Axis.positiveX;
    private Axis columns = Axis.positiveY;
    private Task task = Task.confocal;

    //settings start
    public float RangeLateral
    {
        get => rangeLateral;
        set
        {
            rangeLateral = Math.Max(0, value);
        }
    }

    public float AxialMovement
    {
        get => axialMovement;
        set
        {
            axialMovement = Math.Max(0, value);
        }
    }
    public float RangelateralAngle
    {
        get => rangelateralAngle;
        set
        {
            rangelateralAngle = Math.Max(0, value);
        }
    }
    public Axis Rows
    {
        get => rows;
        set => rows = value;
    }

    public Axis Columns
    {
        get => columns;
        set => columns = value;
    }

    public Task Task
    {
        get => task;
        set => task = value;
    }
    //settings end

    public static Settings settings = new Settings(
       0.0008f, //zmizet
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
    public SpotOnBorder GetSpotOnBorder()
    {
        return spotOnBorder;
    }
    public float GetSampleShiftZ
    {
        get => axialMovement;
        set => axialMovement = value;
    }
    public Spot GetRefSpot => spotMap.TryGetValue(SpotKeyA.RefSpot, out var s) ? s : null;
    public Spot GetSampleSpot => spotMap.TryGetValue(SpotKeyA.SampleSpot, out var s) ? s : null;
    public Spot GetSampleSpotShiftZ => spotMap.TryGetValue(SpotKeyA.SampleSpotShiftZ, out var s) ? s : null;

    public AlignError GetEvaluation
    {
        get => evaluation;
    }

    public float GetPx
    {
        get => px;
        set => px = value;
    }

    public int GetSampleShiftXY
    {
        get => sampleShiftXY;
        set => sampleShiftXY = value;
    }


    public void AlignTest()
    {

        evaluation = AlignError.Ok;
        if (spots.Count == 0)
        {
            evaluation = AlignError.NoSpots;
            spots.Clear();
        }
        else if (spots.Count > 3)
        {
            evaluation = AlignError.TooManySpots;
            spots.Clear();
        }
        else if (spotMap[SpotKeyA.SampleSpot] == null)
        {
            evaluation = AlignError.SampleNotFound;
        }
        else if (spotOnBorder != SpotOnBorder.None)
        {
            evaluation = AlignError.SampleOnEdge;
            //spotMap[SpotKeyA.SampleSpotShiftZ] != null && spotMap[SpotKeyA.SampleSpot] != null &&
            //spots.Count != spotMap.Values.Count(v => v != null))
        }
        else if (spotMap[SpotKeyA.SampleSpot].GetCoordZ == 0)
        {
            evaluation = AlignError.MissingZ;
        }
        else if (spotMap[SpotKeyA.SampleSpot]?.GetCoordZ == spotMap[SpotKeyA.SampleSpotShiftZ]?.GetCoordZ)
        {
            evaluation = AlignError.NoSampleShift;
        }
        else if (evaluation == AlignError.Ok)
        {

        }
        return;
    }
    public void InitSpotMap()
    {
        spotMap.Clear();
        foreach (SpotKeyA key in Enum.GetValues(typeof(SpotKeyA)))
        {
            spotMap[key] = null;
        }
    }

    public void ReferenceSpot(Mat img)
    {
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

    public void SampleSpot(Mat img)
    {
        if (spotMap[SpotKeyA.SampleSpot] != null)
        {
            spotMap[SpotKeyA.SampleSpotShiftZ] = spotMap[SpotKeyA.SampleSpot].Clone();
        }

        //histo-por !!!
        LoadSpots(img);
        Console.WriteLine(numOfFirstSpots + " first");
        Console.WriteLine(spots.Count() + " actual");
        if (spots.Count == 0)
        {
            Console.WriteLine("zadny spot v samplu");
            AlignTest();
            return;
        }
        if (spots.Count == 1)
        {
            Console.WriteLine("jeden v samplu");
            AlignTest();
            return;
        }
        if (spots.Count == 2)
        {
            Console.WriteLine("dva v samplu");
            for (int i = 0; i < spots.Count; i++)
            {
                double dxRef = spotMap[SpotKeyA.RefSpot].GetCoordX - spots[i].GetCoordX;
                double dyRef = spotMap[SpotKeyA.RefSpot].GetCoordY - spots[i].GetCoordY;
                double refSpotCheck = dxRef * dxRef + dyRef * dyRef;

                Spot parCandidate = spotMap[SpotKeyA.unintSpot1];

                if (parCandidate != null)
                {
                    double dxPar = parCandidate.GetCoordX - spots[i].GetCoordX;
                    double dyPar = parCandidate.GetCoordY - spots[i].GetCoordY;
                    double parSpotCheck = dxPar * dxPar + dyPar * dyPar;

                    if (parSpotCheck < 9)
                    {
                        Console.WriteLine("parazit se nasel");
                        spotMap[SpotKeyA.ParSpot] = spots[i];
                    }
                }
                else
                {
                    Console.WriteLine("parazit neexistuje (null)");
                }
                if (refSpotCheck > 9 && parCandidate == null)
                {
                    Console.WriteLine("vzorek se nasel s");
                    spotMap[SpotKeyA.SampleSpot] = spots[i];
                }
            }
        }
        if (spots.Count == 3)
        {
            Console.WriteLine("tri v samplu");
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
                    spotMap[SpotKeyA.SampleSpot] = spots[i];

                    Console.WriteLine("vzorek se nasel");
                    AlignTest();
                }
            }

        }
        if (spots.Count > 3)
        {
            Console.WriteLine("prilis v samplu");
            AlignTest();
            return;
        }
    }

    public void SampleMoveXY(Mat img)
    {
        FindWhiteBorder(img);
        AlignTest();
        if (spotOnBorder != SpotOnBorder.None)
        {
            string shiftFromBorder = "";

            if (spotOnBorder == SpotOnBorder.Left)
            {
                shiftFromBorder = (-img.Width / 2f / px) + " mm doleva";
            }
            else if (spotOnBorder == SpotOnBorder.Right)
            {
                shiftFromBorder = (img.Width / 2f / px) + " mm doprava";
            }
            else if (spotOnBorder == SpotOnBorder.Top)
            {
                shiftFromBorder = (-img.Height / 2f / px) + " mm dolu";
            }
            else if (spotOnBorder == SpotOnBorder.Bottom)
            {
                shiftFromBorder = (img.Height / 2f / px) + " mm nahoru";
            }

            Console.WriteLine("posunte vzorek o " + shiftFromBorder);
            AlignTest();
            return;
        }


        if (stateOfShiftXY >= 9)
        {
            Console.WriteLine("spatne nastaveny posun");
            return;
        }
        if (spots.Count == 3 && !allSpotsOnImage)
        {
            stateOfShiftXY = 0;
            sampleShiftXY = sampleShiftXY / 4;
            allSpotsOnImage = true;
        }
        if (spots.Count != 3 && allSpotsOnImage)
        {
            stateOfShiftXY = 0;
            sampleShiftXY = sampleShiftXY * 4;
            allSpotsOnImage = false;
        }
        int shift = sampleShiftXY;

        (int dx, int dy)[] n8 =
        {
            (-shift, shift), (shift, 0), (shift, 0),
            (0, -shift), (0, -shift),
            (-shift, 0), (-shift, 0), (0, shift)
        };

        var move = n8[stateOfShiftXY];
        stateOfShiftXY++;
        Console.WriteLine($"MOVE {move.dx} {move.dy}");
        AlignTest();
        return;
    }

    public void SampleMoveZ(Mat img)
    {
        LoadSpots(img);

        // Původní přepnutí znaménka probíhalo až po pohybu simulátoru.
        // Výpočet teď používá posun se znaménkem, se kterým byl pohyb proveden.
        // if (firstAlignCoordZ)
        // {
        //     sampleShiftZ = -sampleShiftZ;
        // }
        // firstAlignCoordZ = true;

        if (spotMap[SpotKeyA.SampleSpotShiftZ] == null ||
            spotMap[SpotKeyA.SampleSpot] == null ||
            spotMap[SpotKeyA.RefSpot] == null)
        {
            Console.WriteLine("nejaka chyba na z");
            return;
        }

        Spot shifted = spotMap[SpotKeyA.SampleSpotShiftZ];
        Spot sample = spotMap[SpotKeyA.SampleSpot];
        Spot reference = spotMap[SpotKeyA.RefSpot];

        // SampleSpot před novou detekcí uloží předchozí vzorek do SampleSpotShiftZ.
        // RVS tedy patří před posun a RV po posunu.
        

        float RVS = shifted.GetRadius * img.Width / rangeLateral;
        float RV = sample.GetRadius * img.Width / rangeLateral;
        float RC = reference.GetRadius * img.Width / rangeLateral;

        System.Diagnostics.Debug.WriteLine(
            $"Z vstupy [px]: RC={RC}, RVS={RVS}, RV={RV}, " +
            $"RV - RVS={RV - RVS}; posun={axialMovement} mm");

        Console.WriteLine("RVS " + RVS + " RV " + RV + " RC " + RC);

        // Stejné poloměry by způsobily dělení nulou.
        // Při nulovém posunu chybí druhé měření v jiné poloze.
        if (RV == RVS || axialMovement == 0)
        {
            Console.WriteLine("Z nelze určit bez změny poloměru a známého posunu.");
            return;
        }

        float zDistance = axialMovement * (RC - RVS) / (RV - RVS);
        Console.WriteLine("zdist " + zDistance);

        // Původní -zDistance představuje Z před posunem.
        // Přičtením provedeného posunu dostaneme Z pro stejný snímek jako XY a poloměr.
        float zAfterMove = -zDistance + axialMovement;

     
        // spotMap[SpotKeyA.SampleSpot] = new Spot(
        //     sample.GetCoordX,
        //     sample.GetCoordY,
        //     sample.GetRadius,
        //     -zDistance);

        spotMap[SpotKeyA.SampleSpot] = new Spot(
            sample.GetCoordX,
            sample.GetCoordY,
            sample.GetRadius,
            zAfterMove);
        Console.WriteLine("vzorek Z");
        AlignTest();
    }

    private void LoadSpots(Mat img) //TH zakomponovat
    {
        List<Spot> sp = new List<Spot>();

        if (img == null || img.Empty())
        {
            Console.WriteLine("LoadSpots: img je null nebo empty");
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
            if (area < 5) continue;

            int minY = int.MaxValue;
            int maxY = int.MinValue;

            for (int a = 0; a < contours[i].Length; a++)
            {
                int y = contours[i][a].Y;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            }

            int minX = contours[i].Min(p => p.X);
            int maxX = contours[i].Max(p => p.X);

            int diameterX = maxX - minX;
            int diameterY = maxY - minY;

            Moments mom = Cv2.Moments(contours[i]);

            if (Math.Abs(mom.M00) < 1e-9) continue;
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

                // Profil musí zůstat uvnitř snímku.
                int maxRadius = Math.Min(
                    Math.Min(spot.GetCoordX, gray.Cols - 1 - spot.GetCoordX),
                    Math.Min(spot.GetCoordY, gray.Rows - 1 - spot.GetCoordY));

                // Omezíme hledání, aby profil nesahal k sousední detekované skvrně.
                for (int j = 0; j < sp.Count; j++)
                {
                    if (i == j)
                    {
                        continue;
                    }

                    double dx = spot.GetCoordX - sp[j].GetCoordX;
                    double dy = spot.GetCoordY - sp[j].GetCoordY;
                    int halfDistance = (int)(Math.Sqrt(dx * dx + dy * dy) / 2.0);
                    maxRadius = Math.Min(maxRadius, halfDistance - 1);
                }

                int? measuredRadius = MeasureRadiusFromProfile(
                    gray, spot.GetCoordX, spot.GetCoordY, spot.GetRadius, maxRadius);

                if (measuredRadius.HasValue)
                {
                    sp[i] = new Spot(
                        spot.GetCoordX,
                        spot.GetCoordY,
                        measuredRadius.Value,
                        spot.GetCoordZ);
                }

                // Pokud okraj nelze odhadnout, ponecháme původní poloměr z kontury.
                System.Diagnostics.Debug.WriteLine(
                    $"Poloměr na ({spot.GetCoordX}, {spot.GetCoordY}): " +
                    $"kontura={spot.GetRadius} px, " +
                    $"profil={(measuredRadius.HasValue ? $"{measuredRadius.Value} px" : "nenalezen")}");
            }
        }
        //border
        FindWhiteBorder(img);

        spots = sp;
        bin.Dispose();
    }

    protected (Mat, int) BinaryImg(Mat img)
    {
        Mat g = ToGray(img);

        Mat blur = new();
        Cv2.GaussianBlur(g, blur, new Size(5, 5), 0);

        Mat bw = new();
        Cv2.Threshold(blur, bw, 20, 255, ThresholdTypes.Binary);

        Mat kernel = Cv2.GetStructuringElement(MorphShapes.Ellipse, new Size(5, 5));
        Mat cleaned = new();
        Cv2.MorphologyEx(bw, cleaned, MorphTypes.Open, kernel);
        Cv2.MorphologyEx(cleaned, cleaned, MorphTypes.Close, kernel);

        Mat result = AreaOpen(cleaned, 20);
        int currentWhitePixels = Cv2.CountNonZero(result);

        //ShowImage(result);

        g.Dispose();
        blur.Dispose();
        bw.Dispose();
        kernel.Dispose();
        cleaned.Dispose();

        return (result, currentWhitePixels);
    }

    protected Mat AreaOpen(Mat bw, int minArea)
    {
        Mat labels = new();
        Mat stats = new();
        Mat centroids = new();

        int nLabels = Cv2.ConnectedComponentsWithStats(
            bw, labels, stats, centroids,
            PixelConnectivity.Connectivity8, MatType.CV_32S);

        Mat cleaned = new(bw.Size(), MatType.CV_8UC1, Scalar.All(0));

        for (int label = 1; label < nLabels; label++)
        {
            int area = stats.At<int>(label, (int)ConnectedComponentsTypes.Area);
            if (area < minArea)
            {
                continue;
            }

            Mat mask = new();
            Cv2.InRange(labels, new Scalar(label), new Scalar(label), mask);
            cleaned.SetTo(new Scalar(255), mask);
            mask.Dispose();
        }

        labels.Dispose();
        stats.Dispose();
        centroids.Dispose();

        return cleaned;
    }

    protected void ShowImage(Mat img)
    {
        if (img == null || img.Empty())
        {
            Console.WriteLine("ShowImage: img je null nebo empty");
            return;
        }

        using var small = new Mat();
        Cv2.Resize(img, small, new Size(), 0.5, 0.5);

        Cv2.ImShow("Reference", small);
        Cv2.WaitKey();
    }

    protected void FindWhiteBorder(Mat img)
    {
        (Mat bw, int _) = BinaryImg(img);

        int rows = bw.Rows;
        int cols = bw.Cols;

        for (int x = 0; x < cols; x++)
        {
            if (bw.At<byte>(0, x) > 0)
            {
                spotOnBorder = SpotOnBorder.Top;
                Console.WriteLine("Vzorek se nachází na horním okraji");
                bw.Dispose();
                return;
            }
        }

        for (int x = 0; x < cols; x++)
        {
            if (bw.At<byte>(rows - 1, x) > 0)
            {
                spotOnBorder = SpotOnBorder.Bottom;
                Console.WriteLine("Vzorek se nachází na spodním okraji");
                bw.Dispose();
                return;
            }
        }

        for (int y = 0; y < rows; y++)
        {
            if (bw.At<byte>(y, 0) > 0)
            {
                spotOnBorder = SpotOnBorder.Left;
                Console.WriteLine("Vzorek se nachází na levém okraji");
                bw.Dispose();
                return;
            }
        }

        for (int y = 0; y < rows; y++)
        {
            if (bw.At<byte>(y, cols - 1) > 0)
            {
                spotOnBorder = SpotOnBorder.Right;
                Console.WriteLine("Vzorek se nachází na pravém okraji");
                bw.Dispose();
                return;
            }
        }

        spotOnBorder = SpotOnBorder.None;
        bw.Dispose();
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
        Cv2.CvtColor(img, g, ColorConversionCodes.BGR2GRAY);
        return g;
    }

    /// <summary>
    /// Zvýší kontrast obrazu a redukuje šum.
    /// </summary>
    /// <param name="img">Vstupní obraz.</param>
    /// <returns>Upravený obraz po aplikaci CLAHE a mediánového filtru.</returns>
    private Mat EnhanceImage(Mat img)
    {
        Mat claheImg = new Mat();
        var clahe = Cv2.CreateCLAHE(
            clipLimit: settings.ClipLimit,
            tileGridSize: new Size(settings.TileGridSize, settings.TileGridSize)
        );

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
        int minimumPixels = (int)(img.Height * img.Width / 100 * settings.MinimumPixels);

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
                th = th - (int)thCompute;
            }
            else
            {
                th = th + (int)thCompute;
            }
            k = k * 2;
        }

        int whiteCountPost = 0;
        int maxPixelsDiff = (int)(img.Height * img.Width / 100 * settings.MaxPixelsDiff);
        for (int i = 0; i < 50; i++)
        {
            th -= 1;
            Cv2.Threshold(img, bw, th, 255, ThresholdTypes.Binary);
            whiteCountPost = Cv2.CountNonZero(bw);

            if (whiteCountPost - whiteCount > maxPixelsDiff)
            {
                th += 1;
                Cv2.Threshold(img, bw, th, 255, ThresholdTypes.Binary);
                break;
            }
            else
            {
                whiteCount = whiteCountPost;
            }
        }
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
        Mat kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(5, 5));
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
    /// Zobrazí obraz v zmenšeném měřítku.
    /// </summary>
    /// <param name="img">Obraz určený k zobrazení.</param>

    private static int? MeasureRadiusFromProfile(
    Mat gray, int centerX, int centerY, int minRadius, int maxRadius)
    {
        const int angleCount = 72;
        const int window = 3;
        const double minBrightnessDrop = 4.0;

        // Pro každý zkoušený poloměr potřebujeme vzorky uvnitř i vně.
        int firstRadius = Math.Max(window, minRadius);
        int lastRadius = maxRadius - window;

        if (firstRadius > lastRadius)
        {
            return null;
        }

        var profile = new double[maxRadius + 1];

        // Nasčítáme jas pixelů na kružnicích kolem detekovaného středu.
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

        // Hledáme největší pokles jasu od okraje binární kontury směrem ven.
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

    public String AlignerResult(int imgWidth)
    {
        float xCoord = GetSampleSpot.GetCoordX * rangeLateral / imgWidth;
        float yCoord = GetSampleSpot.GetCoordY * rangeLateral / imgWidth;
        float zCoord = GetSampleSpot.GetCoordZ;
        float radius = GetSampleSpot.GetRadius * rangeLateral / imgWidth;

        var sb = new StringBuilder();
        sb.AppendLine($"X(mm) = {xCoord:F4}")
          .AppendLine($"Y(mm) = {yCoord:F4}")
          .AppendLine($"Z(mm) = {zCoord:F4}")
          .AppendLine($"radius(mm) = {radius:F4}");
        return sb.ToString();
    }

}