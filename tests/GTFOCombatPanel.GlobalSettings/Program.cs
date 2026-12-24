using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx.Configuration;
using HawChow.GTFOCombatPanel;

// Production wiring checks for PanelGlobalSettings / Plugin generic config paths:
//   1. no HawCore in the process: Resolve returns the plugin's original ConfigFile and stays active;
//   2. profile A (legacy cfg only): the first global run seeds <Root>/CombatPanel.cfg from the legacy profile file,
//      reads those values back and leaves the legacy file byte-identical;
//   3. profile B (global cfg already exists): the global values win, profile B's legacy file is not touched;
//   4. disabled module (global 启用模组 = false): Resolve reports inactive while the global settings stay editable;
//   5. hot reload / save on the global cfg: own Save is not an external edit, an external edit arms the production
//      watcher and ConfigFile.Reload updates the bound entry, and HawCore's own poller reloads the same file;
//   6. every production read/write of the plugin's settings goes through the resolved config (Plugin.Config,
//      PersistToggle, PollHotReload, CombatSync), and every Bind precedes the disabled early return.
// All HawCore work happens against a scratch root (HawSettings.UseRootForTests, internal, via reflection); the real
// user profile directory (%USERPROFILE%/AppData/LocalLow/GTFO_HawCore) is never read or written.
string scratch = Environment.GetEnvironmentVariable("PI_SCRATCH_DIR") ?? Path.GetTempPath();
string root = Path.Combine(scratch, "combatpanel-global-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);

int assertions = 0;
void Check(bool ok, string label)
{
    if (!ok) throw new Exception("FAIL: " + label);
    assertions++;
    Console.WriteLine("PASS: " + label);
}

string WriteLegacy(string name, string text)
{
    string directory = Path.Combine(root, name, "BepInEx", "config");
    Directory.CreateDirectory(directory);
    string path = Path.Combine(directory, "HawChow.GTFOCombatPanel.cfg");
    File.WriteAllText(path, text);
    return path;
}

string SourceRoot()
{
    var directory = new DirectoryInfo(AppContext.BaseDirectory);
    while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GTFOCombatPanel.csproj"))) directory = directory.Parent;
    return directory?.FullName;
}

string Segment(string text, string from, string to)
{
    int start = text.IndexOf(from, StringComparison.Ordinal);
    if (start < 0) return string.Empty;
    int end = text.IndexOf(to, start, StringComparison.Ordinal);
    return end < 0 ? text.Substring(start) : text.Substring(start, end - start);
}

bool SamePath(string a, string b) => string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

int Tally(string text, string needle)
{
    int count = 0, at = 0;
    while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0) { count++; at += needle.Length; }
    return count;
}

// ---------------------------------------------------------------------------------------------
// 1. No HawCore in this process yet: the soft dependency must fall back to the original config.
// ---------------------------------------------------------------------------------------------
const string LegacyTextA = "[General]\n\nLanguage = en\n\n[Panel]\n\nShowPanel = false\n\n[Scoring]\n\nStaggerNeedsAttack = false\n";
string legacyPathA = WriteLegacy("profileA", LegacyTextA);
string legacyTextA = File.ReadAllText(legacyPathA);
var originalA = new ConfigFile(legacyPathA, false);
bool activeNoCore;
ConfigFile fallback = PanelGlobalSettings.Resolve(originalA, null, out activeNoCore);
Check(ReferenceEquals(fallback, originalA), "no HawCore: Resolve returns the original plugin ConfigFile");
Check(activeNoCore, "no HawCore: the module is active");
Check(ReferenceEquals(PanelGlobalSettings.Current, originalA), "no HawCore: PanelGlobalSettings.Current is the original config");
Check(File.ReadAllText(legacyPathA) == legacyTextA, "no HawCore: the legacy profile config is not modified");

// ---------------------------------------------------------------------------------------------
// Real HawCore assembly (built for this profile) is loaded for scenarios 2-5.
// ---------------------------------------------------------------------------------------------
string gtfo = Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>()
    .FirstOrDefault(a => a.Key == "GTFO_DIR")?.Value;
if (string.IsNullOrWhiteSpace(gtfo)) gtfo = Environment.GetEnvironmentVariable("GTFO_DIR");
string hawDll = string.IsNullOrWhiteSpace(gtfo) ? null : Path.Combine(gtfo, "BepInEx", "plugins", "HawChow-HawCore", "HawCore", "HawCore.dll");
if (!File.Exists(hawDll))
{
    Console.WriteLine("SKIP: HawCore.dll not present at " + hawDll + "; HawCore global-setting scenarios were not run.");
    Console.WriteLine($"PASS: {assertions} global-settings assertions");
    return;
}

Assembly hawAssembly = Assembly.LoadFrom(hawDll);
Type hawSettings = hawAssembly.GetType("HawCore.HawSettings", false);
Check(hawSettings != null, "soft dependency: HawCore.HawSettings is found by reflection once HawCore is loaded");
BindingFlags anyStatic = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
MethodInfo useRoot = hawSettings.GetMethod("UseRootForTests", anyStatic);
MethodInfo resetForTests = hawSettings.GetMethod("ResetForTests", anyStatic);
MethodInfo hawPoll = hawSettings.GetMethod("Poll", anyStatic);
Check(useRoot != null && resetForTests != null && hawPoll != null, "real HawCore.HawSettings exposes Root override, Reset and Poll through reflection");
MethodInfo registerMethod = hawSettings.GetMethod("Register", BindingFlags.Public | BindingFlags.Static, null,
    new[] { typeof(string), typeof(string), typeof(string), typeof(string), typeof(bool), typeof(bool) }, null);
Check(registerMethod != null, "real HawCore.HawSettings.Register(string,string,string,string,bool,bool) has the expected public signature");

void ResetHawCore() => resetForTests.Invoke(null, null);

// ---------------------------------------------------------------------------------------------
// 2. Profile A: legacy cfg only -> first global run copies it to <Root>/CombatPanel.cfg.
// ---------------------------------------------------------------------------------------------
ResetHawCore();
string rootA = Path.Combine(root, "haw-A");
useRoot.Invoke(null, new object[] { rootA });
string legacyPathA2 = WriteLegacy("profileA2", LegacyTextA);
string legacyTextA2 = File.ReadAllText(legacyPathA2);
var originalA2 = new ConfigFile(legacyPathA2, false);
bool activeA;
ConfigFile resolvedA = PanelGlobalSettings.Resolve(originalA2, null, out activeA);
string globalPathA = Path.Combine(rootA, "CombatPanel.cfg");
Check(activeA, "A: a fresh global module is active by default");
Check(File.Exists(globalPathA), "A: the first global run creates <Root>/CombatPanel.cfg from profile A's legacy config");
Check(ReferenceEquals(resolvedA, PanelGlobalSettings.Current), "A: Current is the resolved config");
Check(!ReferenceEquals(resolvedA, originalA2), "A: Resolve returns HawCore's ConfigFile, not the legacy one");
Check(SamePath(resolvedA.ConfigFilePath, globalPathA), "A: the returned ConfigFile is the global CombatPanel.cfg");
Check(resolvedA.Bind("General", "Language", "zh", "lang").Value == "en", "A: the migrated Language value is read from the global cfg");
Check(resolvedA.Bind("General", "Density", "compact", "density").Value == "compact", "A: the migrated default Density value is read from the global cfg");
Check(resolvedA.Bind("Panel", "ShowPanel", true, "show").Value == false, "A: the migrated ShowPanel=false value is read from the global cfg");
Check(resolvedA.Bind("Scoring", "StaggerNeedsAttack", true, "stagger").Value == false, "A: the migrated StaggerNeedsAttack=false value is read from the global cfg");
resolvedA.Save();
Check(File.ReadAllText(globalPathA).Contains("Language = en"), "A: saving the global cfg persists the migrated value");
Check(File.ReadAllText(legacyPathA2) == legacyTextA2, "A: profile A's legacy cfg is left byte-identical");
Check(!File.Exists(Path.Combine(rootA, "HawChow.GTFOCombatPanel.cfg")), "A: no second (profile-named) config file is created under the HawCore root");

// ---------------------------------------------------------------------------------------------
// 3. Profile B: a global CombatPanel.cfg already exists -> its values win.
// ---------------------------------------------------------------------------------------------
ResetHawCore();
string rootB = Path.Combine(root, "haw-B");
Directory.CreateDirectory(rootB);
string globalPathB = Path.Combine(rootB, "CombatPanel.cfg");
string globalTextB = "[模组管理]\n\n启用模组 = true\n\n[General]\n\nLanguage = zh\n\n[Panel]\n\nShowPanel = true\n";
File.WriteAllText(globalPathB, globalTextB);
string legacyPathB = WriteLegacy("profileB", "[General]\n\nLanguage = en\n\n[Panel]\n\nShowPanel = false\n");
string legacyTextB = File.ReadAllText(legacyPathB);
useRoot.Invoke(null, new object[] { rootB });
var originalB = new ConfigFile(legacyPathB, false);
bool activeB;
ConfigFile resolvedB = PanelGlobalSettings.Resolve(originalB, null, out activeB);
Check(SamePath(resolvedB.ConfigFilePath, globalPathB), "B: an existing global CombatPanel.cfg is used as-is");
Check(activeB, "B: 启用模组=true resolves active");
Check(resolvedB.Bind("General", "Language", "zh", "lang").Value == "zh", "B: the existing global Language=zh wins over profile B's legacy Language=en");
Check(resolvedB.Bind("Panel", "ShowPanel", true, "show").Value == true, "B: the existing global ShowPanel=true wins over profile B's legacy false");
Check(File.ReadAllText(legacyPathB) == legacyTextB, "B: profile B's legacy cfg is not touched");
ConfigFile resolvedBAgain = PanelGlobalSettings.Resolve(originalB, null, out bool activeBAgain);
Check(SamePath(resolvedBAgain.ConfigFilePath, globalPathB) && activeBAgain && ReferenceEquals(resolvedBAgain, resolvedB), "B: a second Resolve returns HawCore's already-registered module config (idempotent Register)");
Check(resolvedBAgain.Bind("General", "Language", "zh", "lang").Value == "zh", "B: re-resolving keeps the existing global value");

// ---------------------------------------------------------------------------------------------
// 4. Disabled module: 启用模组=false -> inactive, but the global settings stay editable.
// ---------------------------------------------------------------------------------------------
ResetHawCore();
string rootC = Path.Combine(root, "haw-C");
Directory.CreateDirectory(rootC);
string globalPathC = Path.Combine(rootC, "CombatPanel.cfg");
File.WriteAllText(globalPathC, "[模组管理]\n\n启用模组 = false\n");
string legacyPathC = WriteLegacy("profileC", "[General]\n\nLanguage = en\n");
string legacyTextC = File.ReadAllText(legacyPathC);
useRoot.Invoke(null, new object[] { rootC });
var originalC = new ConfigFile(legacyPathC, false);
bool activeC;
ConfigFile resolvedC = PanelGlobalSettings.Resolve(originalC, null, out activeC);
Check(!activeC, "C: 启用模组=false resolves the module inactive (HawModule.Active read by reflection)");
Check(SamePath(resolvedC.ConfigFilePath, globalPathC), "C: the inactive module still returns the global cfg for binding");
ConfigEntry<string> languageC = resolvedC.Bind("General", "Language", "zh", "lang");
ConfigEntry<bool> showC = resolvedC.Bind("Panel", "ShowPanel", true, "show");
languageC.Value = "en";
showC.Value = false;
resolvedC.Save();
string textC = File.ReadAllText(globalPathC);
Check(textC.Contains("Language = en") && textC.Contains("ShowPanel = false"), "C: global settings remain editable and save while the module is inactive");
Check(textC.Contains("启用模组 = false"), "C: editing other settings never flips the module's 启用模组 master switch");
Check(File.ReadAllText(legacyPathC) == legacyTextC, "C: profile C's legacy cfg is not touched");
Check(resolvedC.Bind("General", "Language", "zh", "lang").Value == "en", "C: the edited value is read back from the same global file");

// ---------------------------------------------------------------------------------------------
// 5. Hot reload / save on the global cfg (production ConfigWatcher + HawCore's poller).
// ---------------------------------------------------------------------------------------------
ResetHawCore();
string rootD = Path.Combine(root, "haw-D");
useRoot.Invoke(null, new object[] { rootD });
string legacyPathD = WriteLegacy("profileD", "");
var originalD = new ConfigFile(legacyPathD, false);
bool activeD;
ConfigFile configD = PanelGlobalSettings.Resolve(originalD, null, out activeD);
string globalPathD = Path.Combine(rootD, "CombatPanel.cfg");
Check(activeD && SamePath(configD.ConfigFilePath, globalPathD), "D: fresh global config resolves active at the global path");
ConfigEntry<string> languageD = configD.Bind("General", "Language", "zh", "lang");
ConfigEntry<bool> showD = configD.Bind("Panel", "ShowPanel", true, "show");
configD.Save();
int reloadedD = 0;
configD.ConfigReloaded += (sender, args) => reloadedD++;
string scoringD = Path.Combine(rootD, "scoring.json");
ConfigWatcher.Watch(configD, scoringD);
Check(ConfigWatcher.Watching && SamePath(ConfigWatcher.WatchedPath, globalPathD), "D: ConfigWatcher watches the global CombatPanel.cfg path");
bool autoSaveD = configD.SaveOnConfigSet;
configD.SaveOnConfigSet = false;
languageD.Value = "en";
configD.Save();
ConfigWatcher.RecordOwnSave();
configD.SaveOnConfigSet = autoSaveD;
Check(File.ReadAllText(globalPathD).Contains("Language = en"), "D: an F8-style Save writes the value into the global CombatPanel.cfg");
Check(!Settle(), "D: the plugin's own save of the global cfg is not treated as an external edit");
File.WriteAllText(globalPathD, File.ReadAllText(globalPathD).Replace("Language = en", "Language = zh"));
Check(Settle(), "D: an external edit of the global cfg arms the production reload gate");
configD.Reload();
Check(languageD.Value == "zh", "D: ConfigFile.Reload reads the edited value from the global cfg");
Check(reloadedD == 1, "D: ConfigReloaded fires for the global ConfigFile (ApplyConfig subscribes to it)");
File.WriteAllText(globalPathD, File.ReadAllText(globalPathD).Replace("ShowPanel = true", "ShowPanel = false"));
Thread.Sleep(50);
hawPoll.Invoke(null, null);
Check(showD.Value == false && reloadedD == 2, "D: HawCore's own poller reloads the same global cfg and raises ConfigReloaded");
Check(File.ReadAllText(legacyPathD).Length == 0, "D: profile D's legacy cfg stays empty while the global cfg is used");

// F8 (1.19.87): the real toggle save changes only Panel.ShowPanel and Results.ShowResultOverlay. HawCore's
// poller echoes that same save back as ConfigReloaded; the production layout signature must stay identical so
// ApplyConfig does not re-anchor the HUD / invalidate the board, while a real edit still changes it.
ConfigEntry<bool> overlayD = configD.Bind("Results", "ShowResultOverlay", true, "overlay");
configD.Save();
Thread.Sleep(50);
hawPoll.Invoke(null, null);
string layoutBeforeF8 = ConfigLayoutPolicy.Signature(configD);
bool autoSaveF8 = configD.SaveOnConfigSet;
configD.SaveOnConfigSet = false;
showD.Value = false;
overlayD.Value = false;
configD.Save();
configD.SaveOnConfigSet = autoSaveF8;
ConfigWatcher.RecordOwnSave();
string layoutAfterHideSave = ConfigLayoutPolicy.Signature(configD);
Check(layoutAfterHideSave == layoutBeforeF8 && !ConfigLayoutPolicy.RequiresInvalidation(layoutBeforeF8, layoutAfterHideSave),
    "F8 hide: the toggle's own save changes only the two visibility switches, so the layout signature is unchanged");
Thread.Sleep(50);
hawPoll.Invoke(null, null);
string layoutAfterHideEcho = ConfigLayoutPolicy.Signature(configD);
Check(showD.Value == false && overlayD.Value == false && layoutAfterHideEcho == layoutBeforeF8
      && !ConfigLayoutPolicy.RequiresInvalidation(layoutBeforeF8, layoutAfterHideEcho),
    "F8 hide: HawCore's reload echo raises ConfigReloaded with unchanged non-visibility settings, so no invalidation is owed");
configD.SaveOnConfigSet = false;
showD.Value = true;
overlayD.Value = true;
configD.Save();
configD.SaveOnConfigSet = autoSaveF8;
ConfigWatcher.RecordOwnSave();
string layoutAfterShowSave = ConfigLayoutPolicy.Signature(configD);
Check(layoutAfterShowSave == layoutBeforeF8 && !ConfigLayoutPolicy.RequiresInvalidation(layoutBeforeF8, layoutAfterShowSave),
    "F8 show: turning the HUD back on is again visibility-only for the layout signature");
Thread.Sleep(50);
hawPoll.Invoke(null, null);
string layoutAfterShowEcho = ConfigLayoutPolicy.Signature(configD);
Check(showD.Value && overlayD.Value && layoutAfterShowEcho == layoutBeforeF8
      && !ConfigLayoutPolicy.RequiresInvalidation(layoutBeforeF8, layoutAfterShowEcho),
    "F8 show: the visible config plus HawCore's reload echo owe no invalidation, so the locked anchor stays locked and the HUD can draw on the next Repaint");
File.WriteAllText(globalPathD, File.ReadAllText(globalPathD).Replace("Language = zh", "Language = en"));
Thread.Sleep(50);
hawPoll.Invoke(null, null);
string layoutAfterEdit = ConfigLayoutPolicy.Signature(configD);
Check(languageD.Value == "en" && ConfigLayoutPolicy.RequiresInvalidation(layoutAfterShowEcho, layoutAfterEdit),
    "F8: a real config edit (language) after the toggle echo still requires layout/board invalidation");
// No-HawCore fallback: PanelGlobalSettings.Resolve sets Current to the original ConfigFile (asserted above),
// and the same signature API works on that plain real ConfigFile too.
string fallbackPath = Path.Combine(root, "fallback-f8.cfg");
var fallbackConfig = new ConfigFile(fallbackPath, true);
ConfigEntry<bool> fallbackPanel = fallbackConfig.Bind("Panel", "ShowPanel", true, "show");
ConfigEntry<bool> fallbackOverlay = fallbackConfig.Bind("Results", "ShowResultOverlay", true, "overlay");
fallbackConfig.Bind("Layout", "PositionX", -0.03f, "x");
fallbackConfig.Save();
string fallbackBefore = ConfigLayoutPolicy.Signature(fallbackConfig);
fallbackPanel.Value = false;
fallbackOverlay.Value = false;
fallbackConfig.Save();
string fallbackAfter = ConfigLayoutPolicy.Signature(fallbackConfig);
Check(fallbackBefore.Length > 0 && fallbackAfter == fallbackBefore
      && !ConfigLayoutPolicy.RequiresInvalidation(fallbackBefore, fallbackAfter),
    "F8 fallback: the original (no-HawCore) ConfigFile yields the same unchanged signature for a visibility-only save");

// ---------------------------------------------------------------------------------------------
// 6. Source-shape wiring: every production read/write uses the resolved (effective) config.
// ---------------------------------------------------------------------------------------------
string repo = SourceRoot();
Check(repo != null, "E: production source root is located");
string plugin = File.ReadAllText(Path.Combine(repo, "Plugin.cs"));
Check(plugin.Contains("public new ConfigFile Config => PanelGlobalSettings.Current ?? base.Config;"),
    "E: Plugin.Config exposes the effective config (global while resolved, base only before/without Resolve)");
Check(Tally(plugin, "base.Config") == 2, "E: base.Config is referenced only by the Config fallback and the Resolve call");
Check(!plugin.Contains("Paths.ConfigPath") && !plugin.Contains("new ConfigFile("),
    "E: Plugin.cs never opens a config file of its own");
int resolveAt = plugin.IndexOf("PanelGlobalSettings.Resolve(base.Config, Logger, out bool panelEnabled)", StringComparison.Ordinal);
int disabledAt = resolveAt < 0 ? -1 : plugin.IndexOf("if (!panelEnabled)", resolveAt, StringComparison.Ordinal);
int lastBindAt = plugin.LastIndexOf("Config.Bind(", StringComparison.Ordinal);
int returnAt = disabledAt < 0 ? -1 : plugin.IndexOf("return;", disabledAt, StringComparison.Ordinal);
int harmonyAt = disabledAt < 0 ? -1 : plugin.IndexOf("harmony.PatchAll();", disabledAt, StringComparison.Ordinal);
Check(resolveAt >= 0 && disabledAt > resolveAt && lastBindAt > resolveAt && disabledAt > lastBindAt,
    "E: PanelGlobalSettings.Resolve runs first and every Config.Bind uses the resolved config before the disabled check");
Check(returnAt > disabledAt && harmonyAt > returnAt,
    "E: an inactive module returns after binding all settings and before Harmony patches or the panel component");
Check(plugin.Contains("if (!panelEnabled)") && plugin.Contains("business loading skipped"),
    "E: the disabled early return is logged");
string persist = Segment(plugin, "internal static void PersistToggle(bool visible)", "// The manual size multiplier in force");
Check(persist.Contains("ConfigFile file = PanelGlobalSettings.Current;") && !persist.Contains("Instance?.Config"),
    "E: PersistToggle saves through PanelGlobalSettings.Current (the effective config)");
string hotReload = Segment(plugin, "internal static void PollHotReload()", "internal static string DescribeColumns");
Check(hotReload.Contains("ConfigFile file = PanelGlobalSettings.Current;") && hotReload.Contains("file.Reload();"),
    "E: PollHotReload reloads PanelGlobalSettings.Current (the effective config)");
string loadSegment = Segment(plugin, "public override void Load()", "internal static PanelDensity Density");
Check(loadSegment.Contains("ConfigWatcher.Watch(Config, ScoringPath);") && loadSegment.Contains("Config.SettingChanged +=") && loadSegment.Contains("Config.ConfigReloaded +="),
    "E: ConfigWatcher and both config events are wired to the resolved Config");
string sync = File.ReadAllText(Path.Combine(repo, "CombatSync.cs"));
Check(sync.Contains("ConfigFile config = Plugin.Instance != null ? Plugin.Instance.Config : null;")
      && !sync.Contains("new ConfigFile(") && !sync.Contains("Paths.ConfigPath"),
    "E: squad-sync discovery binds through Plugin.Instance.Config (which resolves to Plugin.Config) and opens no file itself");

// F8 (1.19.87 regression): the toggle saves only Panel.ShowPanel and Results.ShowResultOverlay. HawCore's
// poller echoes that save back as ConfigReloaded; ApplyConfig must not re-anchor / invalidate the board
// for a visibility-only reload, while a real layout edit must still invalidate.
string applyConfig = Segment(plugin, "internal static void ApplyConfig()", "private static string DescribeColumns");
int layoutSignatureAt = applyConfig.IndexOf("ConfigLayoutPolicy.Signature(PanelGlobalSettings.Current)", StringComparison.Ordinal);
int layoutCheckAt = applyConfig.IndexOf("ConfigLayoutPolicy.RequiresInvalidation(", StringComparison.Ordinal);
int layoutInvalidateAt = applyConfig.IndexOf("PanelBehaviour.InvalidateLayout();", StringComparison.Ordinal);
Check(layoutSignatureAt >= 0 && layoutCheckAt > layoutSignatureAt && layoutInvalidateAt > layoutCheckAt,
    "F8: ApplyConfig guards layout/board invalidation with the non-visibility config signature (a visibility-only reload echo must not re-anchor)");

HotToggleChecks.Run(Check, root, hawSettings, useRoot, resetForTests, hawPoll);

Console.WriteLine($"PASS: {assertions} global-settings assertions; fixture retained at {root}");

bool Settle()
{
    // Let the real OS watcher deliver its notifications, then let the production debounce expire.
    Thread.Sleep(750);
    return ConfigWatcher.ConsumeReload();
}
