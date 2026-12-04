using AligningOpticalElements;
using OpenCvSharp;
using System.Text;

enum AlignState
{
    Processing,
    PreProcessing,
    Test,
}
class AlignmentRunner
{
    static void Main()
    {
        //real
        var aligner = new OpticalElementsAligner();
        Mat imageToProces = new Mat();
        imageToProces = Cv2.ImRead("image.png");

        //aligner.GetPx = 5.248f;
        aligner.GetSampleShiftXY = 5;
        //aligner.GetSampleShiftXY = (wExternal-wInternal)/2;
        //aligner.GetSampleShiftZ = -sampleShiftZ;

        aligner.GetSampleShiftXY = 5;
        aligner.Rows = Axis.positiveX;
        aligner.Columns = Axis.negativeY;
        aligner.AxialMovement = 2;//mm
        aligner.RangeLateral = 50f;//mm
        aligner.Task = AligningOpticalElements.Task.confocal;
        aligner.RangelateralAngle = 1;

        AlignState sw = AlignState.PreProcessing;
        bool endProgram = false;
        int threshold = 1;

        do
        {
            switch (sw)
            {
                case AlignState.PreProcessing:

                    aligner.InitSpotMap();
                    sw = AlignState.Processing;
                    break;

                case AlignState.Processing:

                    switch (aligner.GetEvaluation)
                    {
                        case AlignError.NoSpots:
                            Console.WriteLine("zadne body");
                            aligner.ReferenceSpot(imageToProces, threshold);
                            break;

                        case AlignError.TooManySpots:
                            Console.WriteLine("prilis mnoho bodu v snimku");
                            aligner.ReferenceSpot(imageToProces, threshold);
                            break;

                        case AlignError.SampleNotFound:
                            Console.WriteLine("nenasel se vzorek yy");
                            aligner.SampleMoveXY(imageToProces);
                            aligner.SampleSpot(imageToProces, threshold);
                            break;

                        case AlignError.SampleOnEdge:
                            Console.WriteLine("vzorek se nachazi na strane snimku");
                            aligner.SampleMoveXY(imageToProces);
                            aligner.SampleSpot(imageToProces, threshold);
                            break;

                        case AlignError.NoSampleShift:
                            Console.WriteLine("neni odkaz na puvodni info vzorku");
                            aligner.ReferenceSpot(imageToProces, threshold);
                            sw = AlignState.Test;
                            break;

                        case AlignError.MissingZ:
                            Console.WriteLine("neni zmerena hodnota Z");
                            aligner.SampleSpot(imageToProces, threshold);
                            aligner.SampleMoveZ(imageToProces);
                            break;

                        case AlignError.Ok:
                            Console.WriteLine("zadne problemy");
                            sw = AlignState.Test;
                            break;
                    }
                    break;

                case AlignState.Test:
                    String result = aligner.AlignerResult(imageToProces.Width);
                    Console.WriteLine(result);
                    endProgram = true;
                    break;
            }

        }
        while (!endProgram);
    }
    public static void ShowSpotsOnImage(Mat image, List<Spot> spots)
    {
        if (image == null || image.Empty())
        {
            Console.WriteLine("ShowImage: img je null nebo empty");
            return;
        }
        using var small = new Mat();
        Cv2.Resize(image, small, new Size(), 0.5, 0.5);

        foreach (var spot in spots)
        {
            int x = (int)(spot.GetCoordX * 0.5);
            int y = (int)(spot.GetCoordY * 0.5);

            int radius = (int)(spot.GetRadius * 0.5);
            int thickness = 1;
            Cv2.Circle(
                small,
                new Point(x, y),
                radius,
                Scalar.Red,
                thickness
            );
        }
        Cv2.ImShow("Reference", small);
        Cv2.WaitKey();
    }
}