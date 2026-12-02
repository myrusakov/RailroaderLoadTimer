using System;

namespace RailroaderLoadTimer
{
    internal static class IndustryUnloadEstimator
    {
        private const double GameSecondsPerHour = 3600d;
        private const double HoursPerDay = 24d;

        public static bool TryEstimateGameSeconds(
            double queuedQuantity,
            double storedQuantity,
            double maximumStorage,
            double unloadRatePerDay,
            double consumptionRatePerDay,
            out double gameSeconds)
        {
            gameSeconds = 0d;
            if (!IsFinite(queuedQuantity) || !IsFinite(storedQuantity) ||
                !IsFinite(maximumStorage) || !IsFinite(unloadRatePerDay) ||
                !IsFinite(consumptionRatePerDay) || queuedQuantity <= 0d ||
                maximumStorage <= 0d || unloadRatePerDay <= 0d)
            {
                return false;
            }

            var storage = Math.Max(0d, Math.Min(maximumStorage, storedQuantity));
            var remaining = queuedQuantity;
            var unloadPerHour = Math.Min(maximumStorage, unloadRatePerDay / HoursPerDay);
            var consumptionPerHour = Math.Min(
                maximumStorage,
                Math.Max(0d, consumptionRatePerDay) / HoursPerDay);

            if (unloadPerHour <= LoadProgressTracker.QuantityEpsilon)
                return false;

            if (consumptionPerHour <= LoadProgressTracker.QuantityEpsilon)
            {
                var freeStorage = maximumStorage - storage;
                if (remaining > freeStorage + LoadProgressTracker.QuantityEpsilon)
                    return false;

                gameSeconds = HoursForQuantity(remaining, unloadPerHour) * GameSecondsPerHour;
                return true;
            }

            var hours = 1d;
            var firstUnload = Math.Min(
                remaining,
                Math.Min(unloadPerHour, maximumStorage - storage));
            remaining -= firstUnload;
            storage = Math.Max(0d, storage + firstUnload - consumptionPerHour);
            if (remaining <= LoadProgressTracker.QuantityEpsilon)
            {
                gameSeconds = GameSecondsPerHour;
                return true;
            }

            if (unloadPerHour <= consumptionPerHour)
            {
                hours += HoursForQuantity(remaining, unloadPerHour);
                gameSeconds = hours * GameSecondsPerHour;
                return true;
            }

            var storageGrowthPerHour = unloadPerHour - consumptionPerHour;
            var fullRateStorageLimit = maximumStorage - unloadPerHour;
            if (storage <= fullRateStorageLimit + LoadProgressTracker.QuantityEpsilon)
            {
                var fullRateHours = Math.Floor(
                    Math.Max(0d, fullRateStorageLimit - storage) / storageGrowthPerHour) + 1d;
                var fullRateQuantity = fullRateHours * unloadPerHour;
                if (remaining <= fullRateQuantity + LoadProgressTracker.QuantityEpsilon)
                {
                    hours += HoursForQuantity(remaining, unloadPerHour);
                    gameSeconds = hours * GameSecondsPerHour;
                    return true;
                }

                remaining -= fullRateQuantity;
                hours += fullRateHours;
                storage = Math.Min(maximumStorage, storage + fullRateHours * storageGrowthPerHour);
            }

            var freeBeforeLimitedHour = Math.Max(0d, maximumStorage - storage);
            if (freeBeforeLimitedHour > consumptionPerHour + LoadProgressTracker.QuantityEpsilon)
            {
                if (remaining <= freeBeforeLimitedHour + LoadProgressTracker.QuantityEpsilon)
                {
                    gameSeconds = (hours + 1d) * GameSecondsPerHour;
                    return true;
                }

                remaining -= freeBeforeLimitedHour;
                hours += 1d;
            }

            hours += HoursForQuantity(remaining, consumptionPerHour);
            gameSeconds = hours * GameSecondsPerHour;
            return true;
        }

        private static double HoursForQuantity(double quantity, double ratePerHour)
        {
            var effectiveQuantity = Math.Max(
                0d,
                quantity - LoadProgressTracker.QuantityEpsilon);
            return Math.Max(1d, Math.Ceiling(effectiveQuantity / ratePerHour));
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }
}
