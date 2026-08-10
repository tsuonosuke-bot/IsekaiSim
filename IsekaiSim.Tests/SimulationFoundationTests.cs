using IsekaiSim.Core.Chronicle;
using IsekaiSim.Core.Sim;
using IsekaiSim.Cli.Data;
using System.Text;

namespace IsekaiSim.Tests;

public sealed class SimulationFoundationTests
{
    private const int RegressionSeed = 20260809;
    private const string Regression300YearFingerprint =
        "DA142640175E3634116DEA786B3B72A69889BEE94B5E69300F2B469579C83BBF";

    [Fact]
    public void SameSeedProducesIdenticalState()
    {
        Simulation first = TestWorldFactory.CreateSimulation(42);
        Simulation second = TestWorldFactory.CreateSimulation(42);

        first.AdvanceYears(120);
        second.AdvanceYears(120);

        Assert.Equal(TestWorldFactory.Fingerprint(first), TestWorldFactory.Fingerprint(second));
    }

    [Fact]
    public void MatterIsConservedAtEverySeasonBoundary()
    {
        Simulation simulation = TestWorldFactory.CreateSimulation(RegressionSeed);

        for (int season = 0; season < 300 * 4; season++)
        {
            simulation.AdvanceSeason();
            double expected = simulation.World.InitialTotalMass + simulation.World.CumulativeNutrientInflow;
            double actual = simulation.World.Map.TotalMass;
            double tolerance = Math.Max(1e-6, expected * 1e-11);
            Assert.InRange(Math.Abs(actual - expected), 0.0, tolerance);
        }
    }

    [Fact]
    public void FixedSeedAt300YearsMatchesRecordedBaseline()
    {
        Simulation simulation = TestWorldFactory.CreateSimulation(RegressionSeed);
        simulation.AdvanceYears(300);

        string actual = TestWorldFactory.Fingerprint(simulation);
        Assert.True(
            string.Equals(Regression300YearFingerprint, actual, StringComparison.Ordinal),
            $"300-year fingerprint: {actual}");
    }

    [Fact]
    public void MasterFingerprintIgnoresCheckoutLineEndings()
    {
        string root = Path.Combine(Path.GetTempPath(), $"isekaisim-eol-{Guid.NewGuid():N}");
        string lfDirectory = Path.Combine(root, "lf");
        string crlfDirectory = Path.Combine(root, "crlf");
        Directory.CreateDirectory(lfDirectory);
        Directory.CreateDirectory(crlfDirectory);
        try
        {
            var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            foreach (string sourcePath in Directory.GetFiles(TestWorldFactory.DataDirectory, "*.json"))
            {
                string fileName = Path.GetFileName(sourcePath);
                string lf = File.ReadAllText(sourcePath, Encoding.UTF8)
                    .Replace("\r\n", "\n", StringComparison.Ordinal)
                    .Replace('\r', '\n');
                File.WriteAllText(Path.Combine(lfDirectory, fileName), lf, utf8);
                File.WriteAllText(
                    Path.Combine(crlfDirectory, fileName),
                    lf.Replace("\n", "\r\n", StringComparison.Ordinal),
                    utf8);
            }

            Assert.Equal(
                MasterLoader.ComputeContentFingerprint(lfDirectory),
                MasterLoader.ComputeContentFingerprint(crlfDirectory));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void SaveAndResumeMatchesContinuousRun()
    {
        const int seed = 314159;
        Simulation continuous = TestWorldFactory.CreateSimulation(seed);
        Simulation interrupted = TestWorldFactory.CreateSimulation(seed);

        continuous.AdvanceYears(120);
        continuous.AdvanceDays(37);
        interrupted.AdvanceYears(120);
        interrupted.AdvanceDays(37);

        string json = SimulationSaveSerializer.Serialize(interrupted);
        SimulationSave save = SimulationSaveSerializer.Deserialize(json);
        Simulation resumed = save.RestoreInto(TestWorldFactory.CreateSimulation(seed).World);
        long remainingDays = 180L * CampaignClock.DaysPerYear;
        continuous.AdvanceDays(remainingDays);
        resumed.AdvanceDays(remainingDays);

        Assert.Equal(TestWorldFactory.Fingerprint(continuous), TestWorldFactory.Fingerprint(resumed));
    }

    [Fact]
    public void EcologyAdvancesOnlyWhenCampaignCrossesASeasonBoundary()
    {
        Simulation simulation = TestWorldFactory.CreateSimulation(7);

        simulation.AdvanceWeeks(12);
        Assert.Equal(0, simulation.World.Clock.TotalTicks);
        Assert.Equal(Season.Spring, simulation.World.Clock.Season);
        Assert.Equal(13, simulation.Timeline.WeekOfSeason);

        simulation.AdvanceWeeks(1);
        Assert.Equal(1, simulation.World.Clock.TotalTicks);
        Assert.Equal(Season.Summer, simulation.World.Clock.Season);
        Assert.Equal(1, simulation.Timeline.WeekOfSeason);
    }

    [Fact]
    public void CampaignClockStateRoundTripsAtPartialWeek()
    {
        var original = new CampaignClock();
        original.AdvanceDays(123);

        var restored = new CampaignClock(original.CaptureState());

        Assert.Equal(original.CurrentDate, restored.CurrentDate);
        Assert.Equal(original.ElapsedDays, restored.ElapsedDays);
    }

    [Fact]
    public void AdvanceYearPreservesTheDayWithinTheYear()
    {
        Simulation simulation = TestWorldFactory.CreateSimulation(7);
        simulation.AdvanceDays(37);
        CampaignDate before = simulation.Timeline.CurrentDate;

        simulation.AdvanceYear();

        CampaignDate after = simulation.Timeline.CurrentDate;
        Assert.Equal(37 + CampaignClock.DaysPerYear, simulation.Timeline.ElapsedDays);
        Assert.Equal(before.Year + 1, after.Year);
        Assert.Equal(before.Season, after.Season);
        Assert.Equal(before.WeekOfSeason, after.WeekOfSeason);
        Assert.Equal(before.DayOfWeek, after.DayOfWeek);
        Assert.Equal(4, simulation.World.Clock.TotalTicks);
    }

    [Fact]
    public void TruthEventsCarryStructuredCauseSubjectAndMetrics()
    {
        Simulation simulation = TestWorldFactory.CreateSimulation(RegressionSeed);
        simulation.AdvanceYears(100);

        Assert.NotEmpty(simulation.World.Chronicle.Events);
        Assert.All(simulation.World.Chronicle.Events, e =>
        {
            Assert.NotNull(e.Subject);
            Assert.NotNull(e.Metrics);
            Assert.False(string.IsNullOrWhiteSpace(e.Text));
        });

        ChronicleEvent extinction = Assert.Single(
            simulation.World.Chronicle.Events,
            e => e.Kind == EventKind.GlobalExtinction && e.SpeciesId == "cloudscale");
        Assert.Equal(EventCause.PopulationBelowViability, extinction.Cause);
        Assert.IsType<SpeciesEventSubject>(extinction.Subject);
        Assert.True(Assert.IsType<ExtinctionMetrics>(extinction.Metrics).Permanent);
    }

    [Fact]
    public void ChronicleRejectsMismatchedStructuredTruth()
    {
        var chronicle = new IsekaiSim.Core.Chronicle.Chronicle();
        var invalid = new ChronicleEvent
        {
            Year = 1,
            Season = Season.Spring,
            Kind = EventKind.ClimateShift,
            Text = "型の食い違う出来事",
            Cause = EventCause.Migration,
            Subject = new RegionEventSubject("plains"),
            Metrics = new FamineMetrics(1, 1, 1.0, 1),
        };

        Assert.Throws<ArgumentException>(() => chronicle.Record(invalid));
    }

    [Fact]
    public void SaveRejectsDifferentMasterDataFingerprint()
    {
        const int seed = 99;
        Simulation simulation = TestWorldFactory.CreateSimulation(seed);
        SimulationSave save = SimulationSave.Capture(simulation) with
        {
            ContentFingerprint = new string('0', 64),
        };

        Assert.Throws<InvalidDataException>(
            () => save.RestoreInto(TestWorldFactory.CreateSimulation(seed).World));
    }

    [Fact]
    public void NamedRandomStreamsDoNotAffectEachOtherAndCanResume()
    {
        var first = new RandomStreams(1234);
        var second = new RandomStreams(1234);

        for (int i = 0; i < 100; i++)
        {
            first.Combat.NextDouble();
            first.Party("alpha").NextDouble();
        }

        Assert.Equal(second.Ecology.NextDouble(), first.Ecology.NextDouble());
        Assert.Equal(second.Climate.NextDouble(), first.Climate.NextDouble());
        Assert.Equal(second.Blight.NextDouble(), first.Blight.NextDouble());
        Assert.Equal(second.Party("beta").NextDouble(), first.Party("beta").NextDouble());

        RandomStreamsState state = first.CaptureState();
        double expectedNext = first.Climate.NextDouble();
        var restored = RandomStreams.FromState(state);
        Assert.Equal(expectedNext, restored.Climate.NextDouble());
    }
}
