using System;
using System.Collections.Generic;
using AgOpenGPS;
using NUnit.Framework;

namespace AgOpenGPS.Tests.AgroChem
{
    public class AgroChemGpsOverlapAnalyzerTests
    {
        private const double Latitude = 52.0;
        private const double MetresPerDegreeLatitude = 111319.49079327358;

        private static AgroChemGpsPoint Point(double eastMetres, double northMetres, bool newSegment)
        {
            double latitude = Latitude + northMetres / MetresPerDegreeLatitude;
            double longitudeScale = MetresPerDegreeLatitude * Math.Cos(Latitude * Math.PI / 180.0);
            double longitude = 10.0 + eastMetres / longitudeScale;
            return new AgroChemGpsPoint
            {
                TimestampLocal = DateTime.Today,
                Latitude = latitude,
                Longitude = longitude,
                StartsNewSegment = newSegment
            };
        }

        private static void AddStraightRun(List<AgroChemGpsPoint> points, double northOffset, bool newSegment)
        {
            for (int east = 0; east <= 100; east += 10)
                points.Add(Point(east, northOffset, newSegment && east == 0));
        }

        [Test]
        public void DetectsRepeatedParallelTrackAsPotentialOverlap()
        {
            var points = new List<AgroChemGpsPoint>();
            AddStraightRun(points, 0, true);
            AddStraightRun(points, 0, true);

            var result = AgroChemGpsOverlapAnalyzer.Analyze(points, 24.0);

            Assert.That(result.HasPotentialOverlap, Is.True);
            Assert.That(result.PotentialOverlapPairs, Is.GreaterThan(0));
            Assert.That(result.MaximumPotentialOverlapWidthMetres, Is.EqualTo(24.0).Within(0.5));
        }

        [Test]
        public void DoesNotFlagAdjacentPassesAtFullWorkingWidth()
        {
            var points = new List<AgroChemGpsPoint>();
            AddStraightRun(points, 0, true);
            AddStraightRun(points, 24, true);

            var result = AgroChemGpsOverlapAnalyzer.Analyze(points, 24.0);

            Assert.That(result.HasPotentialOverlap, Is.False);
        }

        [Test]
        public void FlagsPartialOverlapBetweenCloseParallelPasses()
        {
            var points = new List<AgroChemGpsPoint>();
            AddStraightRun(points, 0, true);
            AddStraightRun(points, 18, true);

            var result = AgroChemGpsOverlapAnalyzer.Analyze(points, 24.0);

            Assert.That(result.HasPotentialOverlap, Is.True);
            Assert.That(result.MaximumPotentialOverlapWidthMetres, Is.EqualTo(6.0).Within(0.5));
        }

        [Test]
        public void IgnoresPerpendicularCrossingTracks()
        {
            var points = new List<AgroChemGpsPoint>();
            AddStraightRun(points, 0, true);
            for (int north = -50; north <= 50; north += 10)
                points.Add(Point(50, north, north == -50));

            var result = AgroChemGpsOverlapAnalyzer.Analyze(points, 24.0);

            Assert.That(result.HasPotentialOverlap, Is.False);
        }


        [Test]
        public void DetectsRepeatedPassInOppositeDirection()
        {
            var points = new List<AgroChemGpsPoint>();
            AddStraightRun(points, 0, true);
            for (int east = 100; east >= 0; east -= 10)
                points.Add(Point(east, 2, east == 100));

            var result = AgroChemGpsOverlapAnalyzer.Analyze(points, 24.0);

            Assert.That(result.HasPotentialOverlap, Is.True);
        }

        [Test]
        public void ReturnsOnlyTheSharedLongitudinalPartOfOverlappingTracks()
        {
            var points = new List<AgroChemGpsPoint>();
            AddStraightRun(points, 0, true);
            for (int east = 50; east <= 150; east += 10)
                points.Add(Point(east, 2, east == 50));

            var result = AgroChemGpsOverlapAnalyzer.Analyze(points, 24.0);

            Assert.That(result.PotentialSegments.Count, Is.GreaterThanOrEqualTo(2));
            foreach (var segment in result.PotentialSegments)
            {
                double longitudeScale = MetresPerDegreeLatitude * Math.Cos(Latitude * Math.PI / 180.0);
                double eastLength = (segment.EndLongitude - segment.StartLongitude) * longitudeScale;
                double northLength = (segment.EndLatitude - segment.StartLatitude) * MetresPerDegreeLatitude;
                double length = Math.Sqrt(eastLength * eastLength + northLength * northLength);
                Assert.That(length, Is.LessThanOrEqualTo(20.1));
                double startEast = (segment.StartLongitude - 10.0) * longitudeScale;
                double endEast = (segment.EndLongitude - 10.0) * longitudeScale;
                Assert.That(startEast, Is.InRange(49.5, 100.5));
                Assert.That(endEast, Is.InRange(49.5, 100.5));
            }
        }

        [Test]
        public void CountsGeometricCandidateComparisonsSeparatelyFromDetectedOverlaps()
        {
            var points = new List<AgroChemGpsPoint>();
            AddStraightRun(points, 0, true);
            for (int north = -50; north <= 50; north += 10)
                points.Add(Point(50, north, north == -50));

            var result = AgroChemGpsOverlapAnalyzer.Analyze(points, 24.0);

            Assert.That(result.ComparedChunkPairs, Is.GreaterThan(result.PotentialOverlapPairs));
        }

        [Test]
        public void RejectsInvalidWorkingWidth()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                AgroChemGpsOverlapAnalyzer.Analyze(new List<AgroChemGpsPoint>(), 0));
        }
    }
}
