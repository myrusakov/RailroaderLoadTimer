using System;
using RailroaderLoadTimer;

var tests = new (string Name, Action Run)[]
{
    ("ETA uses game seconds", EtaUsesGameSeconds),
    ("Stalled operation waits", StalledOperationWaits),
    ("Direction change resets estimate", DirectionChangeResetsEstimate),
    ("Cargo change resets tracker", CargoChangeResetsTracker),
    ("Game clock rollback resets tracker", GameClockRollbackResetsTracker),
    ("Slots remain independent", SlotsRemainIndependent),
    ("Completed operation is hidden", CompletedOperationIsFinished),
    ("Malformed samples are ignored", MalformedSamplesAreIgnored),
    ("Sparse industry ticks use full interval", SparseIndustryTicksUseFullInterval),
    ("Reported unload scenario predicts correctly", ReportedUnloadScenarioPredictsCorrectly),
    ("Timing jitter does not destabilize estimate", TimingJitterDoesNotDestabilizeEstimate),
    ("ETA counts down between industry ticks", EtaCountsDownBetweenIndustryTicks),
    ("Early noisy samples stay in measuring state", EarlyNoisySamplesStayInMeasuringState),
    ("Industry model covers fast unloading", IndustryModelCoversFastUnloading),
    ("Industry model covers storage bottleneck", IndustryModelCoversStorageBottleneck),
    ("Industry model includes queued cars", IndustryModelIncludesQueuedCars),
    ("Blocked storage has no estimate", BlockedStorageHasNoEstimate),
    ("Constant-time model matches hourly reference", ConstantTimeModelMatchesHourlyReference),
    ("Modeled ETA counts down without samples", ModeledEtaCountsDownWithoutSamples),
    ("Repeated native refresh leaves the finished tag alone", RepeatedTagRefreshDoesNotRedraw),
    ("Changed tag content or dimensions still trigger layout", ChangedTagStillUpdates)
};

foreach (var test in tests)
{
    test.Run();
    Console.WriteLine("PASS " + test.Name);
}

return 0;

static void RepeatedTagRefreshDoesNotRedraw()
{
    const string title = "SR 130008";
    const string destination = "Connelly Creek P3/P4";
    const string timer = "погрузка 1% — измерение…";
    var presentation = new TagPresentation();
    AssertEqual(true, presentation.UpdateText(destination, timer, destination));
    AssertEqual(true, presentation.NeedsLayout(title, 300f));
    var displayedText = presentation.Text;
    presentation.MarkLaidOut(title, 300f);

    for (var index = 0; index < 5; index++)
    {
        AssertEqual(false, presentation.UpdateText(destination, timer, displayedText));
        AssertEqual(false, presentation.NeedsLayout(title, 300f));
    }

    AssertEqual(destination + "\n<size=80%><color=#FFD166>" + timer + "</color></size>", displayedText);
}

static void ChangedTagStillUpdates()
{
    var presentation = new TagPresentation();
    AssertEqual(true, presentation.UpdateText(null, "погрузка 1%", null));
    AssertEqual("<size=80%><color=#FFD166>погрузка 1%</color></size>", presentation.Text);
    presentation.MarkLaidOut("SR 130008", 300f);

    AssertEqual(true, presentation.UpdateText(null, "погрузка 2%", presentation.Text));
    AssertEqual(true, presentation.NeedsLayout("SR 130008", 300f));
    presentation.MarkLaidOut("SR 130008", 300f);

    AssertEqual(true, presentation.UpdateText("Connelly Creek P3/P4", "погрузка 2%", presentation.Text));
    AssertEqual("Connelly Creek P3/P4", presentation.NativeText);
    AssertEqual(true, presentation.NeedsLayout("SR 130008", 300f));
    presentation.MarkLaidOut("SR 130008", 300f);

    AssertEqual(true, presentation.NeedsLayout("BM 109091", 300f));
    AssertEqual(true, presentation.NeedsLayout("SR 130008", 250f));
}

static LoadProgressTracker Tracker(float quantity = 0f, string loadId = "coal")
{
    return new LoadProgressTracker("car-1", 0, quantity, 100f, loadId, 0d);
}

static void EtaUsesGameSeconds()
{
    var tracker = Tracker();
    tracker.Observe(10f, 100f, "coal", 600d);
    tracker.Observe(20f, 100f, "coal", 1200d);
    tracker.Observe(30f, 100f, "coal", 1800d);
    tracker.Observe(40f, 100f, "coal", 2400d);
    tracker.RefreshStatus(2400d);
    AssertEqual("погрузка 40% — ещё ≈ 1 ч", tracker.StatusText);
}

static void StalledOperationWaits()
{
    var tracker = Tracker();
    tracker.Observe(10f, 100f, "coal", 60d);
    tracker.Observe(20f, 100f, "coal", 120d);
    tracker.Observe(20f, 100f, "coal", 1021d);
    tracker.RefreshStatus(1021d);
    AssertContains(tracker.StatusText, "ожидание");
    AssertTrue(!tracker.ShouldForget(1021d), "Tracker was forgotten too early.");
    AssertTrue(tracker.ShouldForget(7321d), "Tracker was not forgotten after two game hours.");
}

static void DirectionChangeResetsEstimate()
{
    var tracker = Tracker();
    tracker.Observe(10f, 100f, "coal", 60d);
    tracker.Observe(20f, 100f, "coal", 120d);
    tracker.Observe(15f, 100f, "coal", 180d);
    tracker.RefreshStatus(180d);
    AssertEqual(-1, tracker.Direction);
    AssertEqual(1, tracker.ChangeCount);
    AssertContains(tracker.StatusText, "разгрузка 15% — измерение");
}

static void CargoChangeResetsTracker()
{
    var tracker = Tracker();
    tracker.Observe(10f, 100f, "coal", 60d);
    tracker.Observe(25f, 100f, "logs", 120d);
    AssertEqual(0, tracker.Direction);
    AssertEqual(0, tracker.ChangeCount);
    AssertEqual("logs", tracker.LoadId);
}

static void GameClockRollbackResetsTracker()
{
    var tracker = Tracker();
    tracker.Observe(10f, 100f, "coal", 60d);
    tracker.Observe(20f, 100f, "coal", 30d);
    AssertEqual(0, tracker.Direction);
    AssertEqual(30d, tracker.LastSampleAt);
}

static void SlotsRemainIndependent()
{
    var loading = new LoadProgressTracker("car-1", 0, 0f, 100f, "coal", 0d);
    var unloading = new LoadProgressTracker("car-1", 1, 80f, 200f, "water", 0d);
    loading.Observe(10f, 100f, "coal", 60d);
    unloading.Observe(70f, 200f, "water", 60d);
    AssertEqual(1, loading.Direction);
    AssertEqual(-1, unloading.Direction);
    AssertEqual(100f, loading.Capacity);
    AssertEqual(200f, unloading.Capacity);
}

static void CompletedOperationIsFinished()
{
    var tracker = Tracker(90f);
    tracker.Observe(100f, 100f, "coal", 60d);
    AssertTrue(tracker.IsFinished, "Full loading slot was not marked finished.");
}

static void MalformedSamplesAreIgnored()
{
    var tracker = Tracker();
    tracker.Observe(10f, 100f, "coal", 60d);
    tracker.Observe(float.NaN, 100f, "coal", 120d);
    tracker.Observe(20f, float.PositiveInfinity, "coal", 120d);
    tracker.Observe(20f, 100f, "coal", double.NaN);
    AssertEqual(10f, tracker.Quantity);
    AssertEqual(60d, tracker.LastSampleAt);
}

static void SparseIndustryTicksUseFullInterval()
{
    var tracker = Tracker(100f);
    tracker.Observe(100f, 100f, "coal", 10d);
    tracker.Observe(100f, 100f, "coal", 20d);
    tracker.Observe(100f, 100f, "coal", 30d);
    tracker.Observe(90f, 100f, "coal", 60d);

    AssertEqual(60d, tracker.LastSampleAt);
    AssertNear(10d / 60d, tracker.RatePerGameSecond, 0.0000001d);

    tracker.Observe(90f, 100f, "coal", 90d);
    tracker.Observe(90f, 100f, "coal", 120d);
    AssertEqual(60d, tracker.LastSampleAt);

    tracker.Observe(80f, 100f, "coal", 180d);
    AssertNear(20d / 180d, tracker.RatePerGameSecond, 0.0000001d);
}

static void ReportedUnloadScenarioPredictsCorrectly()
{
    var tracker = Tracker(74.2f);
    tracker.Observe(71.3f, 83f, "coal", 3600d);

    for (var now = 3900d; now < 10800d; now += 300d)
        tracker.Observe(71.3f, 83f, "coal", now);

    tracker.Observe(65.5f, 83f, "coal", 10800d);
    tracker.RefreshStatus(10800d);

    AssertEqual("разгрузка 79% — ещё ≈ 23 ч", tracker.StatusText);
}

static void TimingJitterDoesNotDestabilizeEstimate()
{
    var tracker = Tracker(100f);
    tracker.Observe(90f, 100f, "coal", 350d);
    tracker.Observe(80f, 100f, "coal", 720d);
    tracker.Observe(70f, 100f, "coal", 1060d);
    tracker.Observe(60f, 100f, "coal", 1420d);
    tracker.RefreshStatus(1420d);

    AssertNear(40d / 1420d, tracker.RatePerGameSecond, 0.0000001d);
    AssertEqual("разгрузка 60% — ещё ≈ 40 мин", tracker.StatusText);

    tracker.Observe(50f, 100f, "coal", 1775d);
    tracker.RefreshStatus(1775d);
    AssertNear(50d / 1775d, tracker.RatePerGameSecond, 0.0000001d);
    AssertEqual("разгрузка 50% — ещё ≈ 30 мин", tracker.StatusText);
}

static void EtaCountsDownBetweenIndustryTicks()
{
    var tracker = Tracker();
    tracker.Observe(10f, 100f, "coal", 600d);
    tracker.Observe(20f, 100f, "coal", 1200d);
    tracker.Observe(30f, 100f, "coal", 1800d);
    tracker.Observe(40f, 100f, "coal", 2400d);
    tracker.RefreshStatus(2400d);
    AssertEqual("погрузка 40% — ещё ≈ 1 ч", tracker.StatusText);

    tracker.Observe(40f, 100f, "coal", 3000d);
    tracker.RefreshStatus(3000d);
    AssertEqual("погрузка 40% — ещё ≈ 50 мин", tracker.StatusText);
}

static void EarlyNoisySamplesStayInMeasuringState()
{
    var tracker = Tracker(100f);
    tracker.Observe(90f, 100f, "coal", 120d);
    tracker.Observe(80f, 100f, "coal", 390d);
    tracker.Observe(70f, 100f, "coal", 450d);
    tracker.RefreshStatus(450d);
    AssertContains(tracker.StatusText, "измерение");
}

static void IndustryModelCoversFastUnloading()
{
    AssertTrue(
        IndustryUnloadEstimator.TryEstimateGameSeconds(70d, 0d, 100d, 70d, 36d, out var seconds),
        "The industry model did not produce an estimate.");
    AssertEqual(24d * 3600d, seconds);
}

static void IndustryModelCoversStorageBottleneck()
{
    AssertTrue(
        IndustryUnloadEstimator.TryEstimateGameSeconds(65.5d, 100d, 100d, 70d, 36d, out var seconds),
        "The storage-limited model did not produce an estimate.");
    AssertEqual(45d * 3600d, seconds);
}

static void IndustryModelIncludesQueuedCars()
{
    AssertTrue(
        IndustryUnloadEstimator.TryEstimateGameSeconds(100d, 100d, 100d, 70d, 36d, out var seconds),
        "The queued-car model did not produce an estimate.");
    AssertEqual(68d * 3600d, seconds);
}

static void BlockedStorageHasNoEstimate()
{
    AssertTrue(
        !IndustryUnloadEstimator.TryEstimateGameSeconds(10d, 100d, 100d, 70d, 0d, out _),
        "A permanently blocked storage should not have an ETA.");
}

static void ConstantTimeModelMatchesHourlyReference()
{
    var random = new Random(73191);
    for (var index = 0; index < 10000; index++)
    {
        var maximumStorage = 1d + random.NextDouble() * 199d;
        var storedQuantity = random.NextDouble() * maximumStorage;
        var queuedQuantity = 0.01d + random.NextDouble() * 499.99d;
        var unloadRatePerDay = 2.4d + random.NextDouble() * 397.6d;
        var consumptionRatePerDay = random.NextDouble() < 0.05d
            ? 0d
            : 2.4d + random.NextDouble() * 397.6d;

        var expected = ReferenceIndustryEstimate(
            queuedQuantity,
            storedQuantity,
            maximumStorage,
            unloadRatePerDay,
            consumptionRatePerDay,
            out var expectedSeconds);
        var actual = IndustryUnloadEstimator.TryEstimateGameSeconds(
            queuedQuantity,
            storedQuantity,
            maximumStorage,
            unloadRatePerDay,
            consumptionRatePerDay,
            out var actualSeconds);

        if (expected != actual || expected && expectedSeconds != actualSeconds)
        {
            throw new InvalidOperationException(
                $"Model mismatch at case {index}: expected {expected}/{expectedSeconds}, " +
                $"got {actual}/{actualSeconds}; queue={queuedQuantity}, storage={storedQuantity}, " +
                $"max={maximumStorage}, unload={unloadRatePerDay}, consume={consumptionRatePerDay}.");
        }
    }
}

static bool ReferenceIndustryEstimate(
    double queuedQuantity,
    double storedQuantity,
    double maximumStorage,
    double unloadRatePerDay,
    double consumptionRatePerDay,
    out double gameSeconds)
{
    const double epsilon = LoadProgressTracker.QuantityEpsilon;
    var remaining = queuedQuantity;
    var storage = Math.Max(0d, Math.Min(maximumStorage, storedQuantity));
    var unloadPerHour = unloadRatePerDay / 24d;
    var consumptionPerHour = Math.Max(0d, consumptionRatePerDay) / 24d;

    for (var hour = 1; hour <= 100000; hour++)
    {
        var unloaded = Math.Min(
            remaining,
            Math.Min(unloadPerHour, Math.Max(0d, maximumStorage - storage)));
        remaining -= unloaded;
        storage += unloaded;

        var consumed = Math.Min(storage, consumptionPerHour);
        storage -= consumed;

        if (remaining <= epsilon)
        {
            gameSeconds = hour * 3600d;
            return true;
        }

        if (unloaded <= epsilon && consumed <= epsilon)
            break;
    }

    gameSeconds = 0d;
    return false;
}

static void ModeledEtaCountsDownWithoutSamples()
{
    var tracker = Tracker(65.5f);
    tracker.ApplyModeledRemaining(0d, 45d * 3600d);
    tracker.RefreshStatus(0d);
    AssertEqual("разгрузка 66% — ещё ≈ 1 д 21 ч", tracker.StatusText);

    tracker.RefreshStatus(24d * 3600d);
    AssertEqual("разгрузка 66% — ещё ≈ 21 ч", tracker.StatusText);
    AssertTrue(!tracker.ShouldForget(24d * 3600d), "A modeled ETA was forgotten while active.");
}

static void AssertContains(string actual, string expected)
{
    if (!actual.Contains(expected, StringComparison.Ordinal))
        throw new InvalidOperationException($"Expected '{actual}' to contain '{expected}'.");
}

static void AssertEqual<T>(T expected, T actual)
{
    if (!Equals(expected, actual))
        throw new InvalidOperationException($"Expected '{expected}', got '{actual}'.");
}

static void AssertTrue(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}

static void AssertNear(double expected, double actual, double tolerance)
{
    if (Math.Abs(expected - actual) > tolerance)
        throw new InvalidOperationException($"Expected '{expected}', got '{actual}'.");
}
