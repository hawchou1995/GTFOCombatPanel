using System;
using System.Collections.Generic;

namespace HawChow.GTFOCombatPanel;

// A single synchronous settlement-grid measurement at one font size.
internal sealed class SettlementWidthPass
{
    private readonly int _fontSize;
    private readonly Func<string, int, bool, float> _measure;
    private readonly Dictionary<string, float> _measured = new(StringComparer.Ordinal);
    internal SettlementWidthPass(int fontSize, Func<string, int, bool, float> measure)
    { _fontSize = fontSize; _measure = measure; }

    internal float Width(string text)
    {
        if (string.IsNullOrEmpty(text)) return 0f;
        if (_measured.TryGetValue(text, out float width)) return width;
        float native = _measure(text, _fontSize, true);
        float estimate = PanelGeometry.EstimateTextWidth(text, _fontSize);
        // Only successful native measurements are reusable. A failed or zero CalcSize can recover later in the pass.
        // No measured value escapes this BuildGrid call: font/skin/geometry changes on any later call remeasure it.
        if (!float.IsFinite(native) || !(native > 0)) return estimate;
        width = Math.Max(estimate, native);
        _measured.Add(text, width);
        return width;
    }
}
