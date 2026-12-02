using System;

namespace RailroaderLoadTimer
{
    internal sealed class LoadProgressTracker
    {
        internal const float QuantityEpsilon = 0.0001f;
        internal const double StalledAfterGameSeconds = 900d;
        internal const double ForgetAfterGameSeconds = 7200d;
        private const int MinimumChangeIntervals = 4;
        private const double MinimumEstimateSpanGameSeconds = 900d;
        private const double ReliableSingleSpanGameSeconds = 3600d;

        public readonly string CarId;
        public readonly int SlotIndex;
        public string LoadId { get; private set; }
        public string StatusText { get; private set; } = string.Empty;
        public float Quantity { get; private set; }
        public float Capacity { get; private set; }
        public double LastSampleAt { get; private set; }
        public double LastObservedAt { get; private set; }
        public double LastChangeAt { get; private set; }
        public int Direction { get; private set; }
        public int ChangeCount { get; private set; }
        public double RatePerGameSecond { get; private set; }
        public double EstimatedCompletionAt => _hasModeledEstimate
            ? _modeledCompletionAt
            : _empiricalCompletionAt;
        public bool HasModeledEstimate => _hasModeledEstimate;
        private float _rateSampleQuantity;
        private float _operationStartQuantity;
        private double _operationStartAt;
        private double _empiricalCompletionAt;
        private double _modeledCompletionAt;
        private bool _hasModeledEstimate;

        public LoadProgressTracker(
            string carId,
            int slotIndex,
            float quantity,
            float capacity,
            string loadId,
            double now)
        {
            CarId = carId;
            SlotIndex = slotIndex;
            LoadId = loadId;
            Reset(quantity, capacity, loadId, now);
        }

        public bool IsFinished => Direction > 0
            ? Quantity >= Capacity - QuantityEpsilon
            : Direction < 0 && Quantity <= QuantityEpsilon;

        public bool ShouldForget(double now)
        {
            return !_hasModeledEstimate &&
                (now < LastChangeAt || now - LastChangeAt > ForgetAfterGameSeconds);
        }

        public void ApplyModeledRemaining(double now, double gameSeconds)
        {
            if (!IsFinite(now) || !IsFinite(gameSeconds) || gameSeconds < 0d)
                return;

            Direction = -1;
            _modeledCompletionAt = now + gameSeconds;
            _hasModeledEstimate = true;
        }

        public void ClearModeledEstimate()
        {
            _hasModeledEstimate = false;
            _modeledCompletionAt = double.NaN;
        }

        public void Observe(float nextQuantity, float capacity, string loadId, double now)
        {
            if (!IsFinite(now) || !IsFinite(nextQuantity) || !IsFinite(capacity))
                return;

            if (now < LastObservedAt || !string.Equals(LoadId, loadId, StringComparison.Ordinal))
            {
                Reset(nextQuantity, capacity, loadId, now);
                return;
            }

            Capacity = Math.Max(0f, capacity);
            var elapsed = now - LastSampleAt;
            var delta = nextQuantity - _rateSampleQuantity;

            if (elapsed > 0d && Math.Abs(delta) > QuantityEpsilon)
            {
                var nextDirection = delta > 0f ? 1 : -1;

                if (Direction != nextDirection)
                {
                    Direction = nextDirection;
                    if (nextDirection > 0)
                        ClearModeledEstimate();
                    ChangeCount = 1;
                    _operationStartAt = LastSampleAt;
                    _operationStartQuantity = _rateSampleQuantity;
                    _empiricalCompletionAt = double.NaN;
                }
                else
                {
                    ChangeCount++;
                }

                LastChangeAt = now;
                LastSampleAt = now;
                _rateSampleQuantity = nextQuantity;

                var estimateSpan = now - _operationStartAt;
                var totalChange = Math.Abs(nextQuantity - _operationStartQuantity);
                RatePerGameSecond = estimateSpan > 0d ? totalChange / estimateSpan : 0d;

                if (EstimateIsReady(estimateSpan) && RatePerGameSecond > 0d)
                {
                    var remaining = Direction > 0 ? Capacity - nextQuantity : nextQuantity;
                    _empiricalCompletionAt = now + Math.Max(0d, remaining) / RatePerGameSecond;
                }
            }

            Quantity = Math.Max(0f, nextQuantity);
            LastObservedAt = now;
        }

        public void RefreshStatus(double now)
        {
            var percent = Capacity <= QuantityEpsilon
                ? 0
                : Clamp((int)Math.Round(Quantity / Capacity * 100f, MidpointRounding.AwayFromZero), 0, 100);
            var verb = Direction > 0 ? "погрузка" : "разгрузка";

            if (!_hasModeledEstimate &&
                (now < LastChangeAt || now - LastChangeAt > StalledAfterGameSeconds))
            {
                StatusText = string.Format("{0} {1}% — ожидание", verb, percent);
                return;
            }

            if (!IsFinite(EstimatedCompletionAt) ||
                (!_hasModeledEstimate && RatePerGameSecond <= 0d))
            {
                StatusText = string.Format("{0} {1}% — измерение…", verb, percent);
                return;
            }

            var seconds = Math.Max(0d, EstimatedCompletionAt - now);
            StatusText = string.Format("{0} {1}% — ещё ≈ {2}", verb, percent, FormatEstimatedDuration(seconds));
        }

        internal static string FormatEstimatedDuration(double seconds)
        {
            if (!IsFinite(seconds))
                return "—";

            var step = seconds < 3600d
                ? 300d
                : seconds < 21600d
                    ? 600d
                    : seconds < 86400d
                        ? 1800d
                        : 3600d;
            var rounded = Math.Ceiling(Math.Max(0d, seconds) / step) * step;
            return FormatDuration(rounded);
        }

        internal static string FormatDuration(double seconds)
        {
            if (!IsFinite(seconds))
                return "—";

            var roundedMinutes = Math.Ceiling(Math.Max(0d, seconds) / 60d);
            if (roundedMinutes > int.MaxValue)
                return "—";

            var totalMinutes = Math.Max(1, (int)roundedMinutes);
            if (totalMinutes < 60)
                return totalMinutes + " мин";

            var hours = totalMinutes / 60;
            var minutes = totalMinutes % 60;
            if (hours < 24)
                return minutes == 0 ? hours + " ч" : string.Format("{0} ч {1} мин", hours, minutes);

            var days = hours / 24;
            hours %= 24;
            return hours == 0 ? days + " д" : string.Format("{0} д {1} ч", days, hours);
        }

        private void Reset(float quantity, float capacity, string loadId, double now)
        {
            LoadId = loadId;
            Quantity = Math.Max(0f, quantity);
            Capacity = Math.Max(0f, capacity);
            LastSampleAt = now;
            LastObservedAt = now;
            LastChangeAt = now;
            Direction = 0;
            ChangeCount = 0;
            RatePerGameSecond = 0d;
            _empiricalCompletionAt = double.NaN;
            _modeledCompletionAt = double.NaN;
            _hasModeledEstimate = false;
            _rateSampleQuantity = Quantity;
            _operationStartQuantity = Quantity;
            _operationStartAt = now;
            StatusText = string.Empty;
        }

        private bool EstimateIsReady(double estimateSpan)
        {
            return estimateSpan >= ReliableSingleSpanGameSeconds ||
                ChangeCount >= MinimumChangeIntervals && estimateSpan >= MinimumEstimateSpanGameSeconds;
        }

        private static int Clamp(int value, int minimum, int maximum)
        {
            return Math.Max(minimum, Math.Min(maximum, value));
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
