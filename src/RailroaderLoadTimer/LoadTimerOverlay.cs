using System;
using System.Collections.Generic;
using System.Linq;
using Game.State;
using Model;
using Model.Ops;
using UnityEngine;

namespace RailroaderLoadTimer
{
    public sealed class LoadTimerOverlay : MonoBehaviour
    {
        private const float PollIntervalRealSeconds = 0.5f;
        private const long StalledAfterGameSeconds = 300;
        private const long ForgetAfterGameSeconds = 1800;
        private const float QuantityEpsilon = 0.0001f;
        private const int WindowId = 0x524C54;

        private readonly Dictionary<string, CarTracker> _trackers = new Dictionary<string, CarTracker>();
        private readonly List<CarTracker> _visible = new List<CarTracker>();
        private Rect _window = new Rect(20f, 110f, 370f, 78f);
        private float _nextPollAt;
        private GUIStyle? _rowStyle;
        private GUIStyle? _statusStyle;
        private bool _worldAvailable;

        private void Update()
        {
            if (Time.unscaledTime < _nextPollAt)
                return;

            _nextPollAt = Time.unscaledTime + PollIntervalRealSeconds;
            PollCars();
        }

        private void PollCars()
        {
            TrainController? controller;
            long now;

            try
            {
                controller = TrainController.Shared;
                now = StateManager.Now;
            }
            catch
            {
                ResetVisible();
                return;
            }

            if (controller == null || controller.Cars == null || now <= 0)
            {
                ResetVisible();
                return;
            }

            _worldAvailable = true;

            var seen = new HashSet<string>();
            foreach (var car in controller.Cars)
            {
                if (car == null || string.IsNullOrEmpty(car.id))
                    continue;

                if (!TryReadLoad(car, out var quantity, out var capacity, out var loadName))
                    continue;

                seen.Add(car.id);
                if (!_trackers.TryGetValue(car.id, out var tracker))
                {
                    tracker = new CarTracker(car.id, CarName(car), quantity, capacity, loadName, now);
                    _trackers.Add(car.id, tracker);
                    continue;
                }

                tracker.Name = CarName(car);
                tracker.Capacity = capacity;
                tracker.LoadName = loadName;
                tracker.Observe(quantity, now);
            }

            foreach (var id in _trackers.Keys.Where(id => !seen.Contains(id)).ToArray())
                _trackers.Remove(id);

            _visible.Clear();
            foreach (var tracker in _trackers.Values)
            {
                if (tracker.IsFinished || now - tracker.LastChangeAt > ForgetAfterGameSeconds)
                    continue;

                if (tracker.Direction != 0)
                    _visible.Add(tracker);
            }

            _visible.Sort((a, b) => b.LastChangeAt.CompareTo(a.LastChangeAt));
        }

        private static bool TryReadLoad(Car car, out float quantity, out float capacity, out string loadName)
        {
            quantity = 0f;
            capacity = 0f;
            loadName = string.Empty;

            var slots = car.Definition?.LoadSlots;
            var values = car.KeyValueObject?.Dictionary;
            if (slots == null || slots.Count == 0 || values == null)
                return false;

            var found = false;
            var names = new List<string>();
            for (var index = 0; index < slots.Count; index++)
            {
                var slot = slots[index];
                capacity += Math.Max(0f, slot.MaximumCapacity);

                if (!values.TryGetValue("load." + index, out var value))
                    continue;

                var info = CarLoadInfo.FromPropertyValue(value);
                if (!info.HasValue)
                    continue;

                found = true;
                quantity += Math.Max(0f, info.Value.Quantity);
                if (!string.IsNullOrEmpty(info.Value.LoadId) && !names.Contains(info.Value.LoadId))
                    names.Add(info.Value.LoadId);
            }

            loadName = string.Join(", ", names.ToArray());
            return found && capacity > QuantityEpsilon;
        }

        private static string CarName(Car car)
        {
            var ident = car.Ident.ToString();
            return string.IsNullOrWhiteSpace(ident) ? car.DisplayName : ident;
        }

        private void ResetVisible()
        {
            _worldAvailable = false;
            _visible.Clear();
            _trackers.Clear();
        }

        private void OnGUI()
        {
            if (!_worldAvailable)
                return;

            EnsureStyles();
            var rowCount = Math.Max(1, Math.Min(8, _visible.Count));
            _window.height = 54f + rowCount * 26f;
            _window = GUI.Window(WindowId, _window, DrawWindow, "Таймер погрузки");
            _window.x = Mathf.Clamp(_window.x, 0f, Math.Max(0f, Screen.width - _window.width));
            _window.y = Mathf.Clamp(_window.y, 0f, Math.Max(0f, Screen.height - _window.height));
        }

        private void DrawWindow(int id)
        {
            if (_visible.Count == 0)
            {
                GUI.Label(new Rect(12f, 28f, _window.width - 24f, 24f), "Нет активной погрузки или разгрузки", _statusStyle);
            }
            else
            {
                var count = Math.Min(8, _visible.Count);
                for (var index = 0; index < count; index++)
                {
                    var tracker = _visible[index];
                    var y = 27f + index * 26f;
                    GUI.Label(new Rect(12f, y, 122f, 23f), tracker.Name, _rowStyle);
                    GUI.Label(new Rect(136f, y, 220f, 23f), tracker.Status(StateManager.Now), _rowStyle);
                }
            }

            GUI.DragWindow(new Rect(0f, 0f, _window.width, 24f));
        }

        private void EnsureStyles()
        {
            if (_rowStyle != null)
                return;

            _rowStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleLeft,
                fontSize = 13,
                clipping = TextClipping.Clip
            };
            _statusStyle = new GUIStyle(_rowStyle)
            {
                alignment = TextAnchor.MiddleCenter
            };
        }

        private sealed class CarTracker
        {
            public readonly string Id;
            public string Name;
            public string LoadName;
            public float Quantity;
            public float Capacity;
            public long LastSampleAt;
            public long LastChangeAt;
            public int Direction;
            public int ChangeCount;
            public double RatePerGameSecond;

            public CarTracker(string id, string name, float quantity, float capacity, string loadName, long now)
            {
                Id = id;
                Name = name;
                LoadName = loadName;
                Quantity = quantity;
                Capacity = capacity;
                LastSampleAt = now;
                LastChangeAt = long.MinValue / 2;
            }

            public bool IsFinished => Direction > 0
                ? Quantity >= Capacity - QuantityEpsilon
                : Direction < 0 && Quantity <= QuantityEpsilon;

            public void Observe(float nextQuantity, long now)
            {
                var elapsed = now - LastSampleAt;
                var delta = nextQuantity - Quantity;

                if (elapsed > 0 && Math.Abs(delta) > QuantityEpsilon)
                {
                    var nextDirection = delta > 0f ? 1 : -1;
                    var instantRate = Math.Abs(delta) / elapsed;

                    if (Direction != nextDirection || now - LastChangeAt > StalledAfterGameSeconds)
                    {
                        Direction = nextDirection;
                        ChangeCount = 1;
                        RatePerGameSecond = instantRate;
                    }
                    else
                    {
                        ChangeCount++;
                        RatePerGameSecond = RatePerGameSecond <= 0d
                            ? instantRate
                            : RatePerGameSecond * 0.65d + instantRate * 0.35d;
                    }

                    LastChangeAt = now;
                }

                Quantity = nextQuantity;
                LastSampleAt = now;
            }

            public string Status(long now)
            {
                var percent = Capacity <= QuantityEpsilon
                    ? 0
                    : Mathf.Clamp(Mathf.RoundToInt(Quantity / Capacity * 100f), 0, 100);
                var verb = Direction > 0 ? "погрузка" : "разгрузка";

                if (now - LastChangeAt > StalledAfterGameSeconds)
                    return string.Format("{0} {1}% — ожидание", verb, percent);

                if (ChangeCount < 2 || RatePerGameSecond <= 0d)
                    return string.Format("{0} {1}% — измерение…", verb, percent);

                var remaining = Direction > 0 ? Capacity - Quantity : Quantity;
                var seconds = Math.Max(0d, remaining / RatePerGameSecond);
                return string.Format("{0} {1}% — ещё {2}", verb, percent, FormatDuration(seconds));
            }

            private static string FormatDuration(double seconds)
            {
                if (double.IsNaN(seconds) || double.IsInfinity(seconds))
                    return "—";

                var totalMinutes = Math.Max(1, (int)Math.Ceiling(seconds / 60d));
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
        }
    }
}
