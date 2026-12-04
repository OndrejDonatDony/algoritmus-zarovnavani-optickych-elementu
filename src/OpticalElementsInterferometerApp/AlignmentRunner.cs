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
                            aligner.ReferenceSpot(imageToProces);
                            break;

                        case AlignError.TooManySpots:
                            Console.WriteLine("prilis mnoho bodu v snimku");
                            aligner.ReferenceSpot(imageToProces);
                            break;

                        case AlignError.SampleNotFound:
                            Console.WriteLine("nenasel se vzorek yy");
                            aligner.SampleMoveXY(imageToProces);
                            aligner.SampleSpot(imageToProces);
                            break;

                        case AlignError.SampleOnEdge:
                            Console.WriteLine("vzorek se nachazi na strane snimku");
                            aligner.SampleMoveXY(imageToProces);
                            aligner.SampleSpot(imageToProces);
                            break;

                        case AlignError.NoSampleShift:
                            Console.WriteLine("neni odkaz na puvodni info vzorku");
                            aligner.ReferenceSpot(imageToProces);
                            sw = AlignState.Test;
                            break;

                        case AlignError.MissingZ:
                            Console.WriteLine("neni zmerena hodnota Z");
                            aligner.SampleSpot(imageToProces);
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
}