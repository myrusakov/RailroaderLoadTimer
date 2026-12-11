using System;

namespace RailroaderLoadTimer
{
    internal sealed class TagPresentation
    {
        private string? _timer;
        private string? _layoutTitle;
        private float? _laidOutWidth;
        private bool _layoutDirty = true;

        public string? NativeText { get; private set; }
        public string Text { get; private set; } = string.Empty;

        public bool UpdateText(string? nativeText, string timer, string? displayedText)
        {
            if (!string.Equals(nativeText, NativeText, StringComparison.Ordinal) ||
                !string.Equals(timer, _timer, StringComparison.Ordinal))
            {
                NativeText = nativeText;
                _timer = timer;
                var separator = string.IsNullOrEmpty(nativeText) ? string.Empty : "\n";
                Text = nativeText + separator + "<size=80%><color=#FFD166>" + timer + "</color></size>";
            }

            if (string.Equals(displayedText, Text, StringComparison.Ordinal))
                return false;

            _layoutDirty = true;
            return true;
        }

        public bool NeedsLayout(string? title, float width)
        {
            return _layoutDirty || _laidOutWidth != width ||
                !string.Equals(title, _layoutTitle, StringComparison.Ordinal);
        }

        public void MarkLaidOut(string? title, float width)
        {
            _layoutTitle = title;
            _laidOutWidth = width;
            _layoutDirty = false;
        }

        public float LayoutWidth => _laidOutWidth ?? 300f;
    }
}
