using System;
using System.Collections.Generic;
using Game;
using Model;
using Model.Definition;
using Model.Ops;
using UI.Tags;
using UnityEngine;

namespace RailroaderLoadTimer
{
    public sealed class LoadTimerOverlay : MonoBehaviour
    {
        private const float PollIntervalRealSeconds = 1f;
        private const float IndustryModelIntervalRealSeconds = 2f;
        private const float TagRefreshIntervalRealSeconds = 0.1f;
        private const float ErrorLogIntervalRealSeconds = 30f;
        private const string TimerColor = "#FFD166";

        private readonly Dictionary<SlotKey, LoadProgressTracker> _trackers =
            new Dictionary<SlotKey, LoadProgressTracker>();
        private readonly Dictionary<string, Car> _cars = new Dictionary<string, Car>();
        private readonly HashSet<SlotKey> _seen = new HashSet<SlotKey>();
        private readonly List<SlotKey> _trackerRemovals = new List<SlotKey>();
        private readonly List<LoadProgressTracker> _visible = new List<LoadProgressTracker>();
        private readonly List<string> _loadPropertyKeys = new List<string>();
        private readonly Dictionary<string, int> _activeSlotCounts = new Dictionary<string, int>();
        private readonly Dictionary<string, string> _tagTextByCar = new Dictionary<string, string>();
        private readonly Dictionary<TagCallout, TagDecoration> _decorations =
            new Dictionary<TagCallout, TagDecoration>();
        private readonly HashSet<TagCallout> _desiredTags = new HashSet<TagCallout>();
        private readonly List<TagCallout> _tagRemovals = new List<TagCallout>();
        private readonly Dictionary<string, IndustryUnloader?> _unloadersByIdentifier =
            new Dictionary<string, IndustryUnloader?>();

        private float _nextPollAt;
        private float _nextIndustryModelAt;
        private float _nextTagRefreshAt;
        private float _nextErrorLogAt;
        private bool _refreshIndustryModels;
        private OpsController? _unloaderCacheOwner;
        private Action<string>? _log;

        public void Initialize(Action<string> log)
        {
            _log = log;
        }

        private void Update()
        {
            var realNow = Time.unscaledTime;
            if (realNow < _nextPollAt)
                return;

            _nextPollAt = realNow + PollIntervalRealSeconds;
            _refreshIndustryModels = realNow >= _nextIndustryModelAt;
            if (_refreshIndustryModels)
                _nextIndustryModelAt = realNow + IndustryModelIntervalRealSeconds;

            PollCars();
        }

        private void LateUpdate()
        {
            var realNow = Time.unscaledTime;
            if (realNow < _nextTagRefreshAt)
                return;

            _nextTagRefreshAt = realNow + TagRefreshIntervalRealSeconds;
            UpdateTagTexts();
        }

        private void OnDestroy()
        {
            RestoreAllTagTexts();
        }

        private void PollCars()
        {
            TrainController? controller;
            double now;

            try
            {
                controller = TrainController.Shared;
                now = TimeWeather.Now.TotalSeconds;
            }
            catch (Exception exception)
            {
                LogPollingError("Не удалось прочитать состояние мира", exception);
                ResetTracking();
                return;
            }

            if (controller == null || controller.Cars == null || !IsFinite(now) || now <= 0d)
            {
                ResetTracking();
                return;
            }

            _seen.Clear();
            _cars.Clear();

            try
            {
                foreach (var car in controller.Cars)
                {
                    if (car == null || string.IsNullOrEmpty(car.id))
                        continue;

                    try
                    {
                        if (!car.Archetype.IsFreight())
                            continue;

                        _cars[car.id] = car;
                        ProcessFreightCar(car, now);
                    }
                    catch (Exception exception)
                    {
                        LogPollingError("Не удалось прочитать груз вагона " + car.id, exception);
                    }
                }
            }
            catch (Exception exception)
            {
                LogPollingError("Не удалось перебрать вагоны", exception);
                ResetTracking();
                return;
            }

            RemoveMissingTrackers();
            BuildTagText(now);
        }

        private void ProcessFreightCar(Car car, double now)
        {
            var slots = car.Definition?.LoadSlots;
            var values = car.KeyValueObject?.Dictionary;
            if (slots == null || slots.Count == 0 || values == null)
                return;

            for (var index = 0; index < slots.Count; index++)
            {
                var capacity = Math.Max(0f, slots[index].MaximumCapacity);
                if (capacity <= LoadProgressTracker.QuantityEpsilon)
                    continue;

                if (!values.TryGetValue(LoadPropertyKey(index), out var value))
                    continue;

                var info = CarLoadInfo.FromPropertyValue(value);
                if (!info.HasValue)
                    continue;

                var load = info.Value;
                var quantity = Math.Max(0f, load.Quantity);
                if (!IsFinite(capacity) || !IsFinite(quantity))
                    continue;

                var loadId = load.LoadId ?? string.Empty;
                var key = new SlotKey(car.id, index);
                _seen.Add(key);

                if (!_trackers.TryGetValue(key, out var tracker))
                {
                    tracker = new LoadProgressTracker(
                        car.id,
                        index,
                        quantity,
                        capacity,
                        loadId,
                        now);
                    _trackers.Add(key, tracker);
                }
                else
                {
                    tracker.Observe(quantity, capacity, loadId, now);
                }

                if (_refreshIndustryModels)
                {
                    if (tracker.Direction < 0 &&
                        TryEstimateIndustryUnload(car, loadId, quantity, out var modeledSeconds))
                    {
                        tracker.ApplyModeledRemaining(now, modeledSeconds);
                    }
                    else
                    {
                        tracker.ClearModeledEstimate();
                    }
                }
            }
        }

        private bool TryEstimateIndustryUnload(
            Car car,
            string loadId,
            float slotQuantity,
            out double gameSeconds)
        {
            gameSeconds = 0d;
            var opsController = OpsController.Shared;
            if (opsController == null)
                return false;

            var maybeWaybill = car.Waybill;
            if (!maybeWaybill.HasValue)
                return false;

            var destination = maybeWaybill.Value.Destination;
            var currentPosition = opsController.PositionForCar(car);
            if (!currentPosition.HasValue || !currentPosition.Value.Equals(destination))
                return false;

            var unloader = FindIndustryUnloader(opsController, destination.Identifier);
            if (unloader == null || unloader.load == null ||
                !string.Equals(unloader.load.id, loadId, StringComparison.Ordinal))
            {
                return false;
            }

            var industry = unloader.Industry;
            if (industry == null || industry.Storage == null)
                return false;

            var multiplier = ContractExtensions.GetContractMultiplier(industry);
            if (!IsFinite(multiplier) || multiplier <= 0f)
                return false;

            var targetQuantity = QuantityForLoad(car, loadId);
            if (targetQuantity <= LoadProgressTracker.QuantityEpsilon)
                targetQuantity = slotQuantity;

            var queuedQuantity = targetQuantity;
            var targetSeen = false;
            foreach (var otherCar in opsController.CarsAtPosition(destination))
            {
                if (otherCar == null)
                    continue;

                if (otherCar == car)
                {
                    targetSeen = true;
                    continue;
                }

                var otherWaybill = otherCar.Waybill;
                if (!otherWaybill.HasValue ||
                    !otherWaybill.Value.Destination.Equals(destination))
                {
                    continue;
                }

                var otherQuantity = QuantityForLoad(otherCar, loadId);
                if (otherQuantity > LoadProgressTracker.QuantityEpsilon &&
                    (otherQuantity < targetQuantity ||
                    otherQuantity == targetQuantity && !targetSeen))
                {
                    queuedQuantity += otherQuantity;
                }
            }

            if (!targetSeen)
                return false;

            var prefix = unloader.sharedStorage ? null : unloader.subIdentifier;
            var storedQuantity = industry.Storage.QuantityInStorage(unloader.load, prefix);
            return IndustryUnloadEstimator.TryEstimateGameSeconds(
                queuedQuantity,
                storedQuantity,
                unloader.maxStorage * multiplier,
                unloader.carUnloadRate * multiplier,
                unloader.storageConsumptionRate * multiplier,
                out gameSeconds);
        }

        private IndustryUnloader? FindIndustryUnloader(
            OpsController opsController,
            string identifier)
        {
            if (!ReferenceEquals(_unloaderCacheOwner, opsController))
            {
                _unloadersByIdentifier.Clear();
                _unloaderCacheOwner = opsController;
            }

            if (_unloadersByIdentifier.TryGetValue(identifier, out var cached))
                return cached;

            IndustryUnloader? result = null;
            var industries = opsController.AllIndustries;
            if (industries != null)
            {
                foreach (var industry in industries)
                {
                    if (industry == null)
                        continue;

                    foreach (var component in industry.Components)
                    {
                        if (component != null &&
                            string.Equals(component.Identifier, identifier, StringComparison.Ordinal))
                        {
                            result = component as IndustryUnloader;
                            break;
                        }
                    }

                    if (result != null)
                        break;
                }
            }

            _unloadersByIdentifier.Add(identifier, result);
            return result;
        }

        private float QuantityForLoad(Car car, string loadId)
        {
            var slots = car.Definition?.LoadSlots;
            var values = car.KeyValueObject?.Dictionary;
            if (slots == null || values == null)
                return 0f;

            var quantity = 0f;
            for (var index = 0; index < slots.Count; index++)
            {
                if (!values.TryGetValue(LoadPropertyKey(index), out var value))
                    continue;

                var info = CarLoadInfo.FromPropertyValue(value);
                if (info.HasValue &&
                    string.Equals(info.Value.LoadId, loadId, StringComparison.Ordinal))
                {
                    quantity += Math.Max(0f, info.Value.Quantity);
                }
            }

            return quantity;
        }

        private void RemoveMissingTrackers()
        {
            _trackerRemovals.Clear();
            foreach (var pair in _trackers)
            {
                if (!_seen.Contains(pair.Key))
                    _trackerRemovals.Add(pair.Key);
            }

            foreach (var key in _trackerRemovals)
                _trackers.Remove(key);
        }

        private void BuildTagText(double now)
        {
            _visible.Clear();
            _activeSlotCounts.Clear();
            _tagTextByCar.Clear();

            foreach (var tracker in _trackers.Values)
            {
                if (tracker.Direction == 0 || tracker.IsFinished || tracker.ShouldForget(now))
                    continue;

                tracker.RefreshStatus(now);
                _visible.Add(tracker);

                _activeSlotCounts.TryGetValue(tracker.CarId, out var count);
                _activeSlotCounts[tracker.CarId] = count + 1;
            }

            _visible.Sort(CompareTrackers);
            foreach (var tracker in _visible)
            {
                var line = TrackerLine(tracker, _activeSlotCounts[tracker.CarId] > 1);
                if (_tagTextByCar.TryGetValue(tracker.CarId, out var current))
                    _tagTextByCar[tracker.CarId] = current + "\n" + line;
                else
                    _tagTextByCar.Add(tracker.CarId, line);
            }
        }

        private void UpdateTagTexts()
        {
            _desiredTags.Clear();

            foreach (var pair in _tagTextByCar)
            {
                if (!_cars.TryGetValue(pair.Key, out var car))
                    continue;

                var tag = car.TagCallout;
                if (tag == null || tag.callout == null)
                    continue;

                _desiredTags.Add(tag);
                ApplyTagText(tag, pair.Value);
            }

            _tagRemovals.Clear();
            foreach (var pair in _decorations)
            {
                if (pair.Key == null || !_desiredTags.Contains(pair.Key))
                {
                    RestoreTagText(pair.Key, pair.Value);
                    _tagRemovals.Add(pair.Key!);
                }
            }

            foreach (var tag in _tagRemovals)
                _decorations.Remove(tag);
        }

        private void ApplyTagText(TagCallout tag, string timerText)
        {
            var current = tag.callout.Text ?? string.Empty;
            if (_decorations.TryGetValue(tag, out var existingDecoration) &&
                string.Equals(existingDecoration.TimerText, timerText, StringComparison.Ordinal) &&
                current.EndsWith(existingDecoration.Suffix, StringComparison.Ordinal))
            {
                return;
            }

            var baseText = current;

            var decoration = existingDecoration;
            if (decoration != null &&
                current.EndsWith(decoration.Suffix, StringComparison.Ordinal))
            {
                baseText = current.Substring(0, current.Length - decoration.Suffix.Length);
            }

            var separator = string.IsNullOrEmpty(baseText) ? string.Empty : "\n";
            var suffix = separator + "<size=80%><color=" + TimerColor + ">" +
                timerText + "</color></size>";
            var desired = baseText + suffix;

            if (!string.Equals(current, desired, StringComparison.Ordinal))
            {
                tag.callout.Text = desired;
                tag.callout.Layout(300f);
            }

            if (decoration == null)
            {
                decoration = new TagDecoration();
                _decorations.Add(tag, decoration);
            }

            decoration.Suffix = suffix;
            decoration.TimerText = timerText;
        }

        private void RestoreAllTagTexts()
        {
            foreach (var pair in _decorations)
                RestoreTagText(pair.Key, pair.Value);

            _decorations.Clear();
            _desiredTags.Clear();
            _tagRemovals.Clear();
        }

        private static void RestoreTagText(TagCallout? tag, TagDecoration decoration)
        {
            if (tag == null || tag.callout == null)
                return;

            var current = tag.callout.Text ?? string.Empty;
            if (current.EndsWith(decoration.Suffix, StringComparison.Ordinal))
            {
                tag.callout.Text = current.Substring(0, current.Length - decoration.Suffix.Length);
                tag.callout.Layout(300f);
            }
        }

        private string LoadPropertyKey(int index)
        {
            while (_loadPropertyKeys.Count <= index)
                _loadPropertyKeys.Add("load." + _loadPropertyKeys.Count);

            return _loadPropertyKeys[index];
        }

        private static string TrackerLine(LoadProgressTracker tracker, bool showSlot)
        {
            if (!showSlot)
                return tracker.StatusText;

            var slotName = string.IsNullOrEmpty(tracker.LoadId)
                ? "слот " + (tracker.SlotIndex + 1)
                : tracker.LoadId;
            return slotName + ": " + tracker.StatusText;
        }

        private static int CompareTrackers(LoadProgressTracker left, LoadProgressTracker right)
        {
            var carComparison = string.Compare(left.CarId, right.CarId, StringComparison.Ordinal);
            return carComparison != 0 ? carComparison : left.SlotIndex.CompareTo(right.SlotIndex);
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private void LogPollingError(string message, Exception exception)
        {
            var now = Time.realtimeSinceStartup;
            if (now < _nextErrorLogAt)
                return;

            _nextErrorLogAt = now + ErrorLogIntervalRealSeconds;
            _log?.Invoke(message + ": " + exception);
        }

        private void ResetTracking()
        {
            _trackers.Clear();
            _cars.Clear();
            _seen.Clear();
            _trackerRemovals.Clear();
            _visible.Clear();
            _activeSlotCounts.Clear();
            _tagTextByCar.Clear();
            _unloadersByIdentifier.Clear();
            _unloaderCacheOwner = null;
        }

        private sealed class TagDecoration
        {
            public string Suffix = string.Empty;
            public string TimerText = string.Empty;
        }

        private readonly struct SlotKey : IEquatable<SlotKey>
        {
            private readonly string _carId;
            private readonly int _slotIndex;

            public SlotKey(string carId, int slotIndex)
            {
                _carId = carId;
                _slotIndex = slotIndex;
            }

            public bool Equals(SlotKey other)
            {
                return _slotIndex == other._slotIndex &&
                    string.Equals(_carId, other._carId, StringComparison.Ordinal);
            }

            public override bool Equals(object? obj)
            {
                return obj is SlotKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    return ((_carId != null ? _carId.GetHashCode() : 0) * 397) ^ _slotIndex;
                }
            }
        }
    }
}
