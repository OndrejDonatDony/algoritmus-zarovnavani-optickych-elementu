using AligningOpticalElements;
using OpenCvSharp;

namespace OpticalElementsSimulator
{
    public enum ImageKey
    {
        RefImage,
        RefImageTrim,
        SampleImage,
        SampleImageTrim
    }

    public enum SpotKey
    {
        RefSpot,
        ParSpot,
        SampleSpot,
        RefSpotTrim,
        ParSpotTrim,
        SampleSpotTrim
    }

    public class SimulatorUtils
    {
        private Dictionary<ImageKey, Mat> images = new();
        private Dictionary<SpotKey, Spot> spots = new();
        private Random rnd = new Random();
        private int noise;

        public void SetSeed(int seed)
        {
            rnd = new Random(seed);
        }

        public IReadOnlyDictionary<ImageKey, Mat> GetImages => images;
        public IReadOnlyDictionary<SpotKey, Spot> GetSpots => spots;

        public void ImageRandGenerator(
            int hExternal,
            int wExternal,
            int hInternal,
            int wInternal,
            int noise,
            int refRadiusMax,
            int sampleRadius)
        {
            spots.Clear();

            // Při opětovném generování uvolníme předchozí snímky.
            foreach (Mat image in images.Values)
            {
                image.Dispose();
            }

            images.Clear();
            this.noise = noise;

            int wExternalTrim = (wExternal - wInternal) / 2;
            int hExternalTrim = (hExternal - hInternal) / 2;

            int refCoordX = rnd.Next(wExternalTrim, wInternal + wExternalTrim);
            int refCoordY = rnd.Next(hExternalTrim, hInternal + hExternalTrim);
            int parCoordX = rnd.Next(wExternalTrim, wInternal + wExternalTrim);
            int parCoordY = rnd.Next(hExternalTrim, hInternal + hExternalTrim);

            int sampleCoordX = rnd.Next(0, wExternal);
            int sampleCoordY = rnd.Next(0, hExternal);

            int xr = wExternal / 2 - refCoordX;
            int yr = hExternal / 2 - refCoordY;
            int xp = wExternal / 2 - parCoordX;
            int yp = hExternal / 2 - parCoordY;

            int refRadius = rnd.Next(10, refRadiusMax);

            if (xr * xr + yr * yr > xp * xp + yp * yp)
            {
                (refCoordX, parCoordX) = (parCoordX, refCoordX);
                (refCoordY, parCoordY) = (parCoordY, refCoordY);
            }

            int sampRadius = sampleRadius;
            float sampleZ = rnd.Next(0, 200) - 100;
            if (sampleZ >= 0) sampleZ += 1;

            spots.Add(
                SpotKey.RefSpot,
                new Spot(refCoordX, refCoordY, refRadius, 0));

            spots.Add(
                SpotKey.ParSpot,
                new Spot(parCoordX, parCoordY, refRadius, 0));

            spots.Add(
                SpotKey.SampleSpot,
                new Spot(sampleCoordX, sampleCoordY, sampRadius, sampleZ));

            spots.Add(
                SpotKey.RefSpotTrim,
                new Spot(
                    refCoordX - wExternalTrim,
                    refCoordY - hExternalTrim,
                    refRadius,
                    0));

            spots.Add(
                SpotKey.ParSpotTrim,
                new Spot(
                    parCoordX - wExternalTrim,
                    parCoordY - hExternalTrim,
                    refRadius,
                    0));

            spots.Add(
                SpotKey.SampleSpotTrim,
                new Spot(
                    sampleCoordX - wExternalTrim,
                    sampleCoordY - hExternalTrim,
                    sampRadius,
                    sampleZ));

            // Ref image
            images.Add(
                ImageKey.RefImage,
                new Mat(hExternal, wExternal, MatType.CV_8UC1, Scalar.All(0)));

            SpotApplicator(images[ImageKey.RefImage], spots[SpotKey.RefSpot]);
            SpotApplicator(images[ImageKey.RefImage], spots[SpotKey.ParSpot]);
            NoiseApplicator(noise, images[ImageKey.RefImage]);

            // Sample image
            images.Add(ImageKey.SampleImage, images[ImageKey.RefImage].Clone());
            SpotApplicator(images[ImageKey.SampleImage], spots[SpotKey.SampleSpot]);
            NoiseApplicator(noise, images[ImageKey.SampleImage]);

            var roi = new Rect(wExternalTrim, hExternalTrim, wInternal, hInternal);

            // Ref trimmed
            using (var refRoi = new Mat(images[ImageKey.RefImage], roi))
            {
                images.Add(ImageKey.RefImageTrim, refRoi.Clone());
            }

            // Sample trimmed
            using (var sampleRoi = new Mat(images[ImageKey.SampleImage], roi))
            {
                images.Add(ImageKey.SampleImageTrim, sampleRoi.Clone());
            }
        }

        public void SimSampleMoveXY(int shift, int state, SpotOnBorder border)
        {
            Spot sample = spots[SpotKey.SampleSpot];
            Mat frame = images[ImageKey.SampleImageTrim];

            int dx;
            int dy;

            if (border != SpotOnBorder.None)
            {
                const int divisor = 4;
                dx = 0;
                dy = 0;

                switch (border)
                {
                    case SpotOnBorder.Left:
                        dx = frame.Width / divisor;
                        break;

                    case SpotOnBorder.Right:
                        dx = -frame.Width / divisor;
                        break;

                    case SpotOnBorder.Top:
                        dy = frame.Height / divisor;
                        break;

                    case SpotOnBorder.Bottom:
                        // Původně se zde pro svislý posun používala šířka:
                        // dy = -frame.Width / divisor;
                        dy = -frame.Height / divisor;
                        break;
                }
            }
            else
            {
                (int dx, int dy)[] moves =
                {
                    (-shift, shift), (shift, 0), (shift, 0),
                    (0, -shift), (0, -shift),
                    (-shift, 0), (-shift, 0), (0, shift)
                };

                // Pořadí kroků z aligneru je číslované od jedničky.
                (dx, dy) = moves[state - 1];
            }

            spots[SpotKey.SampleSpot] = new Spot(
                sample.GetCoordX + dx,
                sample.GetCoordY + dy,
                sample.GetRadius,
                sample.GetCoordZ);

            RefreshImage();

            // Původní druhý průchod zasahoval jen do plného snímku.
            // NoiseApplicator(noise, images[ImageKey.SampleImage]);
        }

        public void SimSampleMoveZ(float ZS)
        {
            Spot sampleSpot = spots[SpotKey.SampleSpot];

            var RV = sampleSpot.GetRadius;
            var RC = spots[SpotKey.RefSpot].GetRadius;
            float Z = ZS + sampleSpot.GetCoordZ;
            int RVS = (int)((ZS * RC - Z * RV) / (ZS - Z));

            spots[SpotKey.SampleSpot] = new Spot(
                sampleSpot.GetCoordX,
                sampleSpot.GetCoordY,
                RVS,
                Z);

            RefreshImage();

            // Šum už je v obou snímcích z RefreshImage().
            // NoiseApplicator(noise, images[ImageKey.SampleImage]);
        }

        private void RefreshImage()
        {
            Mat referenceImage = images[ImageKey.RefImage];
            Mat referenceTrim = images[ImageKey.RefImageTrim];

            int borderW = (referenceImage.Width - referenceTrim.Width) / 2;
            int borderH = (referenceImage.Height - referenceTrim.Height) / 2;

            var roi = new Rect(
                borderW, borderH, referenceTrim.Width, referenceTrim.Height);

            Spot sample = spots[SpotKey.SampleSpot];
            Mat sampleImage = images[ImageKey.SampleImage];

            // Překreslíme vzorek v aktuální poloze a velikosti.
            referenceImage.CopyTo(sampleImage);
            SpotApplicator(sampleImage, sample);
            NoiseApplicator(noise, sampleImage);

            // Výřez kopírujeme teprve po aplikaci šumu.
            using (var roiMat = new Mat(sampleImage, roi))
            {
                roiMat.CopyTo(images[ImageKey.SampleImageTrim]);
            }

            // Bod ve výřezu má stejný poloměr a Z jako bod v plném snímku.
            spots[SpotKey.SampleSpotTrim] = new Spot(
                sample.GetCoordX - roi.X,
                sample.GetCoordY - roi.Y,
                sample.GetRadius,
                sample.GetCoordZ);
        }

        private void SpotApplicator(Mat img, Spot spot)
        {
            // Vykreslování pracuje s celočíselným poloměrem v pixelech.
            int radius = (int)spot.GetRadius;
            if (radius <= 0)
            {
                return;
            }

            int pointX = spot.GetCoordX;
            int pointY = spot.GetCoordY;
            int r2 = radius * radius;

            for (int x = pointX - radius; x <= pointX + radius; x++)
            {
                if (x < 0 || x >= img.Width) continue;

                for (int y = pointY - radius; y <= pointY + radius; y++)
                {
                    if (y < 0 || y >= img.Height) continue;

                    int dx = x - pointX;
                    int dy = y - pointY;
                    int d2 = dx * dx + dy * dy;

                    if (d2 <= r2)
                    {
                        double value = 255.0 * Math.Exp(-1.0 * d2 / (radius * radius))
                            / rnd.Next(1, 3) * Math.Sqrt(radius / 10.0) / (radius / 10.0);

                        img.Set(y, x, (byte)value);
                    }
                }
            }
        }

        private void NoiseApplicator(int noise, Mat img)
        {
            for (int i = 0; i < img.Height; i++)
            {
                for (int j = 0; j < img.Width; j++)
                {
                    if (img.At<byte>(i, j) < noise)
                    {
                        img.Set(i, j, (byte)rnd.Next(1, noise));
                    }
                }
            }
        }
    }
}