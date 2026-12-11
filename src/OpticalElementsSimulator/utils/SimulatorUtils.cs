using AligningOpticalElements;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace OpticalElementsSimulator
{
    /// <summary>
    /// Identifikátory plných a oříznutých simulovaných snímků.
    /// </summary>
    public enum ImageKey
    {
        RefImage,
        RefImageTrim,
        SampleImage,
        SampleImageTrim
    }

    /// <summary>
    /// Identifikátory simulovaných bodů v plném snímku a výřezu.
    /// </summary>
    public enum SpotKey
    {
        RefSpot,
        ParSpot,
        SampleSpot,
        RefSpotTrim,
        ParSpotTrim,
        SampleSpotTrim
    }

    /// <summary>
    /// Generuje syntetické snímky a simuluje posuny vzorku.
    /// </summary>
    public class SimulatorUtils
    {
        private Dictionary<ImageKey, Mat> images = new();
        private Dictionary<SpotKey, Spot> spots = new();
        private Random rnd = new Random();
        private int noise;

        /// <summary>
        /// Nastaví počáteční hodnotu generátoru náhodných čísel.
        /// </summary>
        /// <param name="seed">Počáteční hodnota generátoru.</param>
        public void SetSeed(int seed)
        {
            rnd = new Random(seed);
        }

        /// <summary>
        /// Aktuální snímky vlastněné simulátorem.
        /// </summary>
        /// <remarks>Volající nesmí tyto snímky uvolňovat.</remarks>
        public IReadOnlyDictionary<ImageKey, Mat> GetImages => images;
        /// <summary>
        /// Aktuální referenční hodnoty simulovaných bodů.
        /// </summary>
        public IReadOnlyDictionary<SpotKey, Spot> GetSpots => spots;

        /// <summary>
        /// Vygeneruje referenční snímek, snímek se vzorkem a jejich výřezy.
        /// </summary>
        /// <param name="hExternal">Výška plného snímku.</param>
        /// <param name="wExternal">Šířka plného snímku.</param>
        /// <param name="hInternal">Výška výřezu.</param>
        /// <param name="wInternal">Šířka výřezu.</param>
        /// <param name="noise">Úroveň šumu od 0 do 255.</param>
        /// <param name="refRadiusMax">Horní mez náhodného poloměru reference (nejméně 10 px).</param>
        /// <param name="sampleRadius">Kladný poloměr vzorku v pixelech.</param>
        /// <exception cref="ArgumentOutOfRangeException">Neplatné rozměry, šum nebo poloměr.</exception>
        /// <exception cref="OpenCVException">Vytvoření snímků selhalo.</exception>
        public void ImageRandGenerator(
            int hExternal,
            int wExternal,
            int hInternal,
            int wInternal,
            int noise,
            int refRadiusMax,
            int sampleRadius)
        {
            if (hExternal <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(hExternal));
            }

            if (wExternal <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(wExternal));
            }

            if (hInternal <= 0 || hInternal > hExternal)
            {
                throw new ArgumentOutOfRangeException(nameof(hInternal));
            }

            if (wInternal <= 0 || wInternal > wExternal)
            {
                throw new ArgumentOutOfRangeException(nameof(wInternal));
            }

            if (noise < 0 || noise > 255)
            {
                throw new ArgumentOutOfRangeException(nameof(noise));
            }

            if (refRadiusMax < 10)
            {
                throw new ArgumentOutOfRangeException(nameof(refRadiusMax));
            }

            if (sampleRadius <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(sampleRadius));
            }
            spots.Clear();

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
                new Spot(sampleCoordX, sampleCoordY, sampleRadius, sampleZ));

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
                    sampleRadius,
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

        /// <summary>
        /// Posune vzorek v obrazových souřadnicích a překreslí snímek.
        /// </summary>
        /// <param name="dx">Posun X v pixelech.</param>
        /// <param name="dy">Posun Y v pixelech.</param>
        /// <exception cref="InvalidOperationException">Simulace není inicializována.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Posun není konečné číslo.</exception>
        /// <exception cref="OverflowException">Souřadnice překročily rozsah typu int.</exception>
        public void SimSampleMoveXY(float dx, float dy)
        {
            EnsureInitialized();
            if (!float.IsFinite(dx)) throw new ArgumentOutOfRangeException(nameof(dx));
            if (!float.IsFinite(dy)) throw new ArgumentOutOfRangeException(nameof(dy));
            Spot sample = spots[SpotKey.SampleSpot];

            spots[SpotKey.SampleSpot] = new Spot(
                checked(sample.GetCoordX + (int)Math.Round(dx)),
                checked(sample.GetCoordY + (int)Math.Round(dy)),
                sample.GetRadius,
                sample.GetCoordZ);

            RefreshImage();
        }

        /// <summary>
        /// Simuluje axiální posun a odpovídající změnu poloměru.
        /// </summary>
        /// <param name="axialMove">Axiální posun v milimetrech.</param>
        /// <remarks>Nekladný výsledný poloměr se podle původního modelu nevykreslí.</remarks>
        /// <exception cref="InvalidOperationException">Simulace není inicializována nebo výchozí Z je nulové.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Posun není konečné číslo.</exception>
        /// <exception cref="OverflowException">Vypočtený poloměr nelze reprezentovat typem int.</exception>
        public void SimSampleMoveZ(float axialMove)
        {
            EnsureInitialized();
            if (!float.IsFinite(axialMove))
            {
                throw new ArgumentOutOfRangeException(nameof(axialMove));
            }

            Spot sampleSpot = spots[SpotKey.SampleSpot];

            if (sampleSpot.GetCoordZ == 0)
            {
                throw new InvalidOperationException("Model změny poloměru není definován pro výchozí Z = 0.");
            }

            var sampleRadius = sampleSpot.GetRadius;
            var refRadius = spots[SpotKey.RefSpot].GetRadius;
            float sampleDistanceZ = axialMove + sampleSpot.GetCoordZ;
            int sampleRadiusUpdate = checked((int)((axialMove * refRadius - sampleDistanceZ * sampleRadius) / (axialMove - sampleDistanceZ)));

            spots[SpotKey.SampleSpot] = new Spot(
                sampleSpot.GetCoordX,
                sampleSpot.GetCoordY,
                sampleRadiusUpdate,
                sampleDistanceZ);

            System.Diagnostics.Debug.WriteLine(
                $"[Simulator/Z] Original radius: {sampleRadius} px, " +
                $"New radius: {sampleRadiusUpdate} px, " +
                $"Reference radius: {refRadius} px, " +
                $"Original Z: {sampleSpot.GetCoordZ} mm, " +
                $"New Z: {sampleDistanceZ} mm, " +
                $"Axial movement: {axialMove} mm");
            RefreshImage();
        }

        /// <summary>
        /// Ověří dostupnost všech simulovaných snímků a bodů.
        /// </summary>
        /// <exception cref="InvalidOperationException">Chybí snímek nebo bod.</exception>
        private void EnsureInitialized()
        {
            foreach (ImageKey key in Enum.GetValues(typeof(ImageKey)))
            {
                if (!images.TryGetValue(key, out var image) || image.Empty())
                {
                    throw new InvalidOperationException("Nejdříve vygenerujte simulované snímky.");
                }
            }

            foreach (SpotKey key in Enum.GetValues(typeof(SpotKey)))
            {
                if (!spots.ContainsKey(key))
                {
                    throw new InvalidOperationException("Simulované body nejsou inicializovány.");
                }
            }
        }

        /// <summary>
        /// Překreslí vzorek a aktualizuje výřez i jeho souřadnice.
        /// </summary>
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

            referenceImage.CopyTo(sampleImage);
            SpotApplicator(sampleImage, sample);
            NoiseApplicator(noise, sampleImage);

            using (var roiMat = new Mat(sampleImage, roi))
            {
                roiMat.CopyTo(images[ImageKey.SampleImageTrim]);
            }

            spots[SpotKey.SampleSpotTrim] = new Spot(
                sample.GetCoordX - roi.X,
                sample.GetCoordY - roi.Y,
                sample.GetRadius,
                sample.GetCoordZ);
        }

        /// <summary>
        /// Vykreslí eliptický bod s Gaussovým profilem a plynulým okrajem.
        /// </summary>
        /// <param name="img">Cílový jednokanálový obraz.</param>
        /// <param name="spot">Vykreslovaný bod.</param>
        /// <remarks>Nekladný poloměr se nevykreslí. Maximální intenzita je dočasně konstantní.</remarks>
        private void SpotApplicator(Mat img, Spot spot)
        {
            Debug.WriteLine(
                $"[Simulator/Spot] X={spot.GetCoordX}, " +
                $"Y={spot.GetCoordY}, " +
                $"Z={spot.GetCoordZ}, " +
                $"Radius={spot.GetRadius}");

            int radius = (int)spot.GetRadius;

            if (radius <= 0)
                return;

            int pointX = spot.GetCoordX;
            int pointY = spot.GetCoordY;

            double radiusX = radius * 0.9;
            double radiusY = radius;

            double peakIntensity = 255.0;

            int range = (int)Math.Ceiling(radius * 1.5);

            System.Diagnostics.Debug.WriteLine(
                $"[Simulator/Spot] X={pointX}, Y={pointY}, " +
                $"Radius={radius} px, Peak intensity={peakIntensity:F2}");

            for (int x = pointX - range; x <= pointX + range; x++)
            {
                if (x < 0 || x >= img.Width)
                    continue;

                for (int y = pointY - range; y <= pointY + range; y++)
                {
                    if (y < 0 || y >= img.Height)
                        continue;

                    double dx = (x - pointX) / radiusX;
                    double dy = (y - pointY) / radiusY;

                    double d2 = dx * dx + dy * dy;

                    // Gaussian intensity profile.
                    double profile = Math.Exp(-d2);

                    // Smooth edge attenuation.
                    double edge = 1.0 / (1.0 + Math.Exp(12.0 * (d2 - 1.0)));

                    // Simplified speckle noise model.
                    double speckle = noise > 0 ? 0.85 + rnd.NextDouble() * 0.3 : 1.0;

                    double value = peakIntensity * profile * edge * speckle;
                    // Preservation of existing spot intensities.
                    double original = img.At<byte>(y, x);

                    img.Set(y, x, (byte)Math.Clamp(original + value, 0.0, 255.0));
                }
            }
        }

        /// <summary>
        /// Nahradí intenzity pod zadanou mezí náhodnými hodnotami.
        /// </summary>
        /// <param name="noise">Horní mez šumu.</param>
        /// <param name="img">Upravovaný jednokanálový obraz.</param>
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