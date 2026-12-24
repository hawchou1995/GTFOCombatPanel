using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx.Configuration;

namespace HawChow.GTFOCombatPanel;

// F8 is a visibility switch, not a geometry edit: PersistToggle writes only Panel.ShowPanel and
// Results.ShowResultOverlay and saves the effective config. HawCore's poller then sees that same write and
// reloads the shared ConfigFile, which raises ConfigReloaded back into Plugin.OnSettingsReloaded -> ApplyConfig.
// Re-anchoring on that echo made the in-level table vanish for a fresh anchor settle round on every show.
// The layout signature covers every config entry except those two toggle switches, so an echo that changed
// nothing else answers "no invalidation", while a real edit (position, columns, language, scoring, ...) still
// invalidates the HUD anchor and the settlement board exactly as before.
internal static class ConfigLayoutPolicy
{
    private const string PanelSection = "Panel";
    private const string ShowPanelKey = "ShowPanel";
    private const string ResultsSection = "Results";
    private const string ShowResultOverlayKey = "ShowResultOverlay";

    internal static bool IsToggleVisibility(string section, string key)
        => (section == PanelSection && key == ShowPanelKey)
        || (section == ResultsSection && key == ShowResultOverlayKey);

    internal static string Signature(ConfigFile config)
    {
        if (config == null) return string.Empty;
        var parts = new List<string>();
        foreach (ConfigEntryBase entry in config.Values)
        {
            ConfigDefinition definition = entry.Definition;
            if (IsToggleVisibility(definition.Section, definition.Key)) continue;
            object value = entry.BoxedValue;
            string text = value is IFormattable formattable
                ? formattable.ToString(null, CultureInfo.InvariantCulture)
                : Convert.ToString(value, CultureInfo.InvariantCulture);
            parts.Add(definition.Section + "\u001f" + definition.Key + "\u001f" + (text ?? string.Empty));
        }
        parts.Sort(StringComparer.Ordinal);
        return string.Join("\u001e", parts);
    }

    internal static bool RequiresInvalidation(string previous, string current)
        => previous == null || !string.Equals(previous, current, StringComparison.Ordinal);
}
