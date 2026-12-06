using System;
using System.Collections.Generic;

namespace AgOpenGPS
{
    /// <summary>
    /// Conservative diagnostic for possible repeated spray corridors.
    /// It never changes the recorded area: a GPS vehicle trace cannot prove
    /// that liquid was flowing or that the full entered width was sprayed.
    /// </summary>
    public static class AgroChemGpsOverlapAnalyzer
    {
        private const double EarthRadiusMetres = 6371000.0;
        private const double MinimumChunkLengthMetres = 20.0;
        private const double MinimumLongitudinalOverlapMetres = 15.0;
        private const double MaximumDirectionDifferenceDegrees = 10.0;
        private const double MinimumPossibleOverlapWidthMetres = 0.5;

        private sealed class Chunk
        {
            public double X1, Y1, X2, Y2;
            public int RunIndex;
            public int ChunkIndex;
            public double Length;
        }

        public sealed class PotentialOverlapSegment
        {
            internal PotentialOverlapSegment(double startLatitude, double startLongitude, double endLatitude, double endLongitude)
            {
                StartLatitude = startLatitude;
                StartLongitude = startLongitude;
                EndLatitude = endLatitude;
                EndLongitude = endLongitude;
            }
            public double StartLatitude { get; private set; }
            public double StartLongitude { get; private set; }
            public double EndLatitude { get; private set; }
            public double EndLongitude { get; private set; }
        }

        public sealed class Result
        {
            internal Result(int comparisons, int potentialPairs, double maximumOverlapWidth, IList<PotentialOverlapSegment> segments)
            {
                ComparedChunkPairs = comparisons;
                PotentialOverlapPairs = potentialPairs;
                MaximumPotentialOverlapWidthMetres = maximumOverlapWidth;
                PotentialSegments = segments;
            }
            public int ComparedChunkPairs { get; private set; }
            public int PotentialOverlapPairs { get; private set; }
            public double MaximumPotentialOverlapWidthMetres { get; private set; }
            public IList<PotentialOverlapSegment> PotentialSegments { get; private set; }
            public bool HasPotentialOverlap { get { return PotentialOverlapPairs > 0; } }
        }

        /// <summary>
        /// Finds long, near-parallel, non-adjacent track fragments whose
        /// centerlines are closer than the entered effective spray width.
        /// Coordinates are locally projected from latitude/longitude.
        /// </summary>
        public static Result Analyze(IList<AgroChemGpsPoint> points, double effectiveWidthMetres)
        {
            if (points == null) throw new ArgumentNullException(nameof(points));
            if (double.IsNaN(effectiveWidthMetres) || double.IsInfinity(effectiveWidthMetres) ||
                effectiveWidthMetres <= 0.0 || effectiveWidthMetres > 100.0)
                throw new ArgumentOutOfRangeException(nameof(effectiveWidthMetres));

            if (points.Count < 2) return new Result(0, 0, 0.0, new List<PotentialOverlapSegment>());

            double referenceLatitude = 0.0;
            int validCount = 0;
            foreach (AgroChemGpsPoint point in points)
            {
                if (IsValid(point))
                {
                    referenceLatitude += point.Latitude;
                    validCount++;
                }
            }
            if (validCount < 2) return new Result(0, 0, 0.0, new List<PotentialOverlapSegment>());
            referenceLatitude /= validCount;

            double longitudeScale = EarthRadiusMetres * Math.Cos(referenceLatitude * Math.PI / 180.0) * Math.PI / 180.0;
            double latitudeScale = EarthRadiusMetres * Math.PI / 180.0;
            var chunks = new List<Chunk>();
            int runIndex = 0;
            int chunkIndex = 0;
            bool hasPrevious = false;
            double runStartX = 0, runStartY = 0, previousX = 0, previousY = 0;
            double accumulated = 0.0;

            Action flush = () =>
            {
                double length = Distance(runStartX, runStartY, previousX, previousY);
                if (length >= MinimumChunkLengthMetres)
                {
                    chunks.Add(new Chunk
                    {
                        X1 = runStartX,
                        Y1 = runStartY,
                        X2 = previousX,
                        Y2 = previousY,
                        RunIndex = runIndex,
                        ChunkIndex = chunkIndex++,
                        Length = length
                    });
                }
                runStartX = previousX;
                runStartY = previousY;
                accumulated = 0.0;
            };

            foreach (AgroChemGpsPoint point in points)
            {
                if (!IsValid(point))
                {
                    if (hasPrevious) flush();
                    hasPrevious = false;
                    runIndex++;
                    chunkIndex = 0;
                    continue;
                }

                double x = point.Longitude * longitudeScale;
                double y = point.Latitude * latitudeScale;
                if (!hasPrevious || point.StartsNewSegment)
                {
                    if (hasPrevious) flush();
                    hasPrevious = true;
                    runIndex++;
                    chunkIndex = 0;
                    runStartX = previousX = x;
                    runStartY = previousY = y;
                    accumulated = 0.0;
                    continue;
                }

                double step = Distance(previousX, previousY, x, y);
                if (step <= 0.5 || step > 30.0)
                {
                    flush();
                    runIndex++;
                    chunkIndex = 0;
                    runStartX = previousX = x;
                    runStartY = previousY = y;
                    accumulated = 0.0;
                    continue;
                }

                previousX = x;
                previousY = y;
                accumulated += step;
                if (accumulated >= MinimumChunkLengthMetres)
                    flush();
            }
            if (hasPrevious) flush();

            int comparisons = 0;
            int potentialPairs = 0;
            double maximumWidth = 0.0;
            var potentialSegments = new List<PotentialOverlapSegment>();
            double minimumDot = Math.Cos(MaximumDirectionDifferenceDegrees * Math.PI / 180.0);

            for (int i = 0; i < chunks.Count; i++)
            {
                Chunk a = chunks[i];
                double ax = a.X2 - a.X1;
                double ay = a.Y2 - a.Y1;
                double aLength = Math.Sqrt(ax * ax + ay * ay);
                if (aLength < MinimumChunkLengthMetres) continue;
                double ux = ax / aLength;
                double uy = ay / aLength;

                for (int j = i + 1; j < chunks.Count; j++)
                {
                    Chunk b = chunks[j];
                    if (a.RunIndex == b.RunIndex && Math.Abs(a.ChunkIndex - b.ChunkIndex) < 2)
                        continue;

                    double bx = b.X2 - b.X1;
                    double by = b.Y2 - b.Y1;
                    double bLength = Math.Sqrt(bx * bx + by * by);
                    if (bLength < MinimumChunkLengthMetres) continue;

                    comparisons++;
                    double dot = Math.Abs((ax * bx + ay * by) / (aLength * bLength));
                    if (dot < minimumDot) continue;

                    double midpointDx = ((b.X1 + b.X2) - (a.X1 + a.X2)) * 0.5;
                    double midpointDy = ((b.Y1 + b.Y2) - (a.Y1 + a.Y2)) * 0.5;
                    double lateralDistance = Math.Abs(midpointDx * -uy + midpointDy * ux);
                    double overlapWidth = effectiveWidthMetres - lateralDistance;
                    if (overlapWidth < MinimumPossibleOverlapWidthMetres) continue;

                    double aStart = a.X1 * ux + a.Y1 * uy;
                    double aEnd = a.X2 * ux + a.Y2 * uy;
                    double bStart = b.X1 * ux + b.Y1 * uy;
                    double bEnd = b.X2 * ux + b.Y2 * uy;
                    double overlapLength = Math.Min(Math.Max(aStart, aEnd), Math.Max(bStart, bEnd)) -
                        Math.Max(Math.Min(aStart, aEnd), Math.Min(bStart, bEnd));
                    if (overlapLength < MinimumLongitudinalOverlapMetres) continue;

                    potentialPairs++;
                    maximumWidth = Math.Max(maximumWidth, overlapWidth);
                    double overlapStart = Math.Max(Math.Min(aStart, aEnd), Math.Min(bStart, bEnd));
                    double overlapEnd = Math.Min(Math.Max(aStart, aEnd), Math.Max(bStart, bEnd));
                    potentialSegments.Add(CreateOverlapSegment(a, overlapStart, overlapEnd, ux, uy,
                        latitudeScale, longitudeScale));
                    potentialSegments.Add(CreateOverlapSegment(b, overlapStart, overlapEnd, ux, uy,
                        latitudeScale, longitudeScale));
                }
            }

            return new Result(comparisons, potentialPairs, maximumWidth, potentialSegments);
        }

        private static PotentialOverlapSegment CreateOverlapSegment(
            Chunk chunk, double projectionStart, double projectionEnd,
            double axisX, double axisY, double latitudeScale, double longitudeScale)
        {
            double startProjection = chunk.X1 * axisX + chunk.Y1 * axisY;
            double endProjection = chunk.X2 * axisX + chunk.Y2 * axisY;
            double projectionLength = endProjection - startProjection;
            if (Math.Abs(projectionLength) < 0.000001)
                return new PotentialOverlapSegment(
                    chunk.Y1 / latitudeScale, chunk.X1 / longitudeScale,
                    chunk.Y2 / latitudeScale, chunk.X2 / longitudeScale);

            double startRatio = (projectionStart - startProjection) / projectionLength;
            double endRatio = (projectionEnd - startProjection) / projectionLength;
            startRatio = Math.Max(0.0, Math.Min(1.0, startRatio));
            endRatio = Math.Max(0.0, Math.Min(1.0, endRatio));

            double startX = chunk.X1 + (chunk.X2 - chunk.X1) * startRatio;
            double startY = chunk.Y1 + (chunk.Y2 - chunk.Y1) * startRatio;
            double endX = chunk.X1 + (chunk.X2 - chunk.X1) * endRatio;
            double endY = chunk.Y1 + (chunk.Y2 - chunk.Y1) * endRatio;

            return new PotentialOverlapSegment(
                startY / latitudeScale, startX / longitudeScale,
                endY / latitudeScale, endX / longitudeScale);
        }

        private static bool IsValid(AgroChemGpsPoint point)
        {
            return point != null &&
                !double.IsNaN(point.Latitude) && !double.IsInfinity(point.Latitude) &&
                !double.IsNaN(point.Longitude) && !double.IsInfinity(point.Longitude) &&
                point.Latitude >= -90.0 && point.Latitude <= 90.0 &&
                point.Longitude >= -180.0 && point.Longitude <= 180.0 &&
                !(point.Latitude == 0.0 && point.Longitude == 0.0);
        }

        private static double Distance(double x1, double y1, double x2, double y2)
        {
            double dx = x2 - x1;
            double dy = y2 - y1;
            return Math.Sqrt(dx * dx + dy * dy);
        }
    }
}
