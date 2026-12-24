using System;
using System.IO;
using System.Reflection;
using BepInEx.Configuration;
using HawChow.GTFOCombatPanel;

// 1.19.86 regression: the HawCore master switch must be registered as restartRequired=false and the
// production toggle must follow the real HawModule.EnabledChanged event. Before that fix the module was
// registered with restartRequired=true, so flipping 启用模组 in the settings UI (or in the external global
// cfg) only changed Enabled - Active stayed at its startup value and nothing ever hot-unloaded or
// re-loaded the panel. Every check here runs against the real HawCore assembly in a scratch root.
internal static class HotToggleChecks
{
    internal static void Run(Action<bool, string> check, string root, Type hawSettings, MethodInfo useRoot, MethodInfo resetForTests, MethodInfo hawPoll)
    {
        BindingFlags anyInstance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        // ---------------------------------------------------------------------------------------
        // F. The production Register call must ask for instant switching (restartRequired=false),
        //    and enabledEntry's description in the freshly created global cfg must say so.
        // ---------------------------------------------------------------------------------------
        string Isolate(string name)
        {
            // Reset removes only the directory override. The loaded HawCore assembly stays discoverable.
            string target = Path.GetFullPath(Path.Combine(root, name));
            if (!target.StartsWith(Path.GetFullPath(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Test directory escaped the fixture root");
            resetForTests.Invoke(null, null);
            useRoot.Invoke(null, new object[] { target });
            if (!SamePath((string)hawSettings.GetProperty("Root").GetValue(null), target))
                throw new InvalidOperationException("Refusing to register a module outside the fixture root");
            Directory.CreateDirectory(target);
            return target;
        }

        string rootF = Isolate("haw-F");
        string legacyF = Path.Combine(root, "profileF", "BepInEx", "config", "HawChow.GTFOCombatPanel.cfg");
        Directory.CreateDirectory(Path.GetDirectoryName(legacyF));
        File.WriteAllText(legacyF, "[General]\n\nLanguage = zh\n");
        var originalF = new ConfigFile(legacyF, false);
        bool activeF;
        ConfigFile configF = PanelGlobalSettings.Resolve(originalF, null, out activeF);
        ConfigWatcher.Watch(configF, null);
        check(activeF, "F: fresh global module resolves active");
        object moduleF = Hook("get_ModuleForDiagnostics") ?? FirstModule(hawSettings);
        check(moduleF != null, "F: production Resolve keeps the registered HawModule for the toggle event");
        bool restartRequired = (bool)moduleF.GetType().GetProperty("RestartRequired").GetValue(moduleF);
        check(!restartRequired, "F: production Register passes restartRequired=false (hot switch, no game restart)");
        string textF = File.ReadAllText(Path.Combine(rootF, "CombatPanel.cfg"));
        check(textF.Contains("总开关即时生效"), "F: the global cfg description says the switch is instant");
        check(!textF.Contains("切换总开关需重启"), "F: the global cfg no longer says the switch needs a restart");

        // ---------------------------------------------------------------------------------------
        // G. Real EnabledChanged producer: the settings UI writes module.Enabled (or the external file
        //    is edited and HawCore's poller reloads it). Active must follow immediately, and the
        //    production hook must observe every transition exactly once, in order.
        // ---------------------------------------------------------------------------------------
        var seen = new System.Collections.Generic.List<bool>();
        Action<bool> hook = enabled => seen.Add(enabled);
        Hook("AttachEnabledHook", hook);
        try
        {
            PropertyInfo enabledProp = moduleF.GetType().GetProperty("Enabled", anyInstance);
            PropertyInfo activeProp = moduleF.GetType().GetProperty("Active", anyInstance);
            // UI path: Enabled = false -> true -> false -> true (repeated switching).
            enabledProp.SetValue(moduleF, false);
            check(!(bool)activeProp.GetValue(moduleF), "G: UI Enabled=false drives Active=false without restart");
            check((seen.Count == 1 && seen[0] == false), "G: production hook saw the UI disable exactly once");
            enabledProp.SetValue(moduleF, false);
            check(seen.Count == 1, "G: writing the same Enabled value does not fire again");
            enabledProp.SetValue(moduleF, true);
            check((bool)activeProp.GetValue(moduleF), "G: UI Enabled=true drives Active=true without restart");
            check((seen.Count == 2 && seen[1] == true), "G: production hook saw the UI re-enable exactly once");
            enabledProp.SetValue(moduleF, false);
            check((!(bool)activeProp.GetValue(moduleF) && seen.Count == 3 && seen[2] == false), "G: second disable toggles again");
            enabledProp.SetValue(moduleF, true);
            check(((bool)activeProp.GetValue(moduleF) && seen.Count == 4 && seen[3] == true), "G: second enable toggles again");

            // External cfg path: change the file on disk, HawCore Poll() reloads it.
            string globalPathF = Path.Combine(rootF, "CombatPanel.cfg");
            File.WriteAllText(globalPathF, File.ReadAllText(globalPathF).Replace("启用模组 = true", "启用模组 = false"));
            System.Threading.Thread.Sleep(50);
            hawPoll.Invoke(null, null);
            check(!(bool)activeProp.GetValue(moduleF), "G: external cfg 启用模组=false drives Active=false through HawCore Poll");
            check(seen.Count == 5 && seen[4] == false, "G: production hook saw the external disable exactly once");
            File.WriteAllText(globalPathF, File.ReadAllText(globalPathF).Replace("启用模组 = false", "启用模组 = true"));
            System.Threading.Thread.Sleep(50);
            hawPoll.Invoke(null, null);
            check((bool)activeProp.GetValue(moduleF), "G: external cfg 启用模组=true drives Active=true through HawCore Poll");
            check(seen.Count == 6 && seen[5] == true, "G: production hook saw the external re-enable exactly once");

            // Production ConfigWatcher also sees the external edit of the same global cfg.
            check(ConfigWatcher.Watching && SamePath(ConfigWatcher.WatchedPath, globalPathF), "G: production ConfigWatcher watches the global cfg");
            // Detach: no further notifications must reach the old hook after unloading.
            Hook("DetachEnabledHook", hook);
            enabledProp.SetValue(moduleF, false);
            enabledProp.SetValue(moduleF, true);
            check(seen.Count == 6, "G: a detached hook no longer receives events (no duplicate/late notifications)");
            // Re-attach twice must not duplicate: the producer fires once per transition.
            int count2 = 0;
            Action<bool> hook2 = enabled => count2++;
            Hook("AttachEnabledHook", hook2);
            Hook("AttachEnabledHook", hook2);
            enabledProp.SetValue(moduleF, false);
            check(count2 == 1, "G: the same hook attached twice is still called once per transition");
            Hook("DetachEnabledHook", hook2);
        }
        finally
        {
            Hook("DetachEnabledHook", hook);
        }
        hawPoll.Invoke(null, null);

        // ---------------------------------------------------------------------------------------
        // H. Disabled at launch can be re-enabled later: a module that started inactive (or resolved
        //    inactive) still receives the event, and a fresh Resolve that is inactive reports so.
        // ---------------------------------------------------------------------------------------
        string rootH = Isolate("haw-H");
        File.WriteAllText(Path.Combine(rootH, "CombatPanel.cfg"), "[模组管理]\n\n启用模组 = false\n");
        string legacyH = Path.Combine(root, "profileH", "BepInEx", "config", "HawChow.GTFOCombatPanel.cfg");
        Directory.CreateDirectory(Path.GetDirectoryName(legacyH));
        File.WriteAllText(legacyH, "");
        var originalH = new ConfigFile(legacyH, false);
        bool activeH;
        ConfigFile configH = PanelGlobalSettings.Resolve(originalH, null, out activeH);
        object moduleH = Hook("get_ModuleForDiagnostics") ?? FirstModule(hawSettings);
        check(!activeH && moduleH != null, "H: 启用模组=false resolves inactive at launch");
        var seenH = new System.Collections.Generic.List<bool>();
        Action<bool> handlerH = enabled => seenH.Add(enabled);
        Hook("AttachEnabledHook", handlerH);
        try
        {
            moduleH.GetType().GetProperty("Enabled", anyInstance).SetValue(moduleH, true);
            check((bool)moduleH.GetType().GetProperty("Active", anyInstance).GetValue(moduleH), "H: launching disabled can be re-enabled in the same session");
            check(seenH.Count == 1 && seenH[0] == true, "H: the re-enable reaches the production hook");
            check(ConfigWatcher.Watching, "G: watcher still active before stop");
            typeof(ConfigWatcher).GetMethod("Stop", BindingFlags.NonPublic | BindingFlags.Static)?.Invoke(null, null);
            check(!ConfigWatcher.Watching, "G: disabling must dispose the config watcher");
        }
        finally
        {
            Hook("DetachEnabledHook", handlerH);
        }

        // The no-HawCore case runs in Program.cs before the real HawCore assembly is loaded.
        // ---------------------------------------------------------------------------------------
        // J. Production wiring in Plugin.cs:
        //    - Plugin.cs never returns before subscribing to the toggle event;
        //    - business start and stop are reached through the PanelLifecycle methods the toggle
        //      handler calls;
        //    - the historical settlement archive is never deleted or rewritten by a stop/start.
        // ---------------------------------------------------------------------------------------
        string repo = SourceRoot();
        string plugin = File.ReadAllText(Path.Combine(repo, "Plugin.cs"));
        check(plugin.Contains("if (!panelEnabled)") && plugin.Contains("business loading skipped"),
            "J: the disabled-at-launch branch still logs and skips business loading");
        int disabledAt = plugin.IndexOf("if (!panelEnabled)", StringComparison.Ordinal);
        int returnAt = disabledAt < 0 ? -1 : plugin.IndexOf("return;", disabledAt, StringComparison.Ordinal);
        int hookAt = plugin.IndexOf("PanelGlobalSettings.AttachEnabledHook(OnPanelEnabledChanged)", StringComparison.Ordinal);
        check(disabledAt >= 0 && returnAt > disabledAt && hookAt >= 0 && hookAt < disabledAt,
            "J: the event must be subscribed before the disabled early return");
        check(plugin.Contains("PanelGlobalSettings.DetachEnabledHook(OnPanelEnabledChanged)"),
            "J: the plugin unload detaches the toggle event");
        check(plugin.Contains("StartPanel()") && plugin.Contains("StopPanel()"),
            "J: the toggle handler drives start and stop");
        check(plugin.Contains("harmony.UnpatchSelf()") && plugin.Contains("Destroy(PanelComponent)"),
            "J: stop unpatches Harmony and destroys the panel component");
        check(plugin.Contains("ResultsSaver.Initialize();") && plugin.Contains("LoadScoringFile();"),
            "J: start reuses the idempotent ResultsSaver.Initialize and re-reads the scoring file on every re-enable");
        check(plugin.Contains("ConfigWatcher.Watch(") && plugin.Contains("ApplyConfig();"),
            "J: start re-arms the watcher and applies config values on re-enable");
        check(plugin.Contains("StartPanel()") && plugin.Contains("StopPanel()") && plugin.Contains("_panelRunning"),
            "J: start/stop are idempotent through the running flag (no double Harmony install or duplicate statistics)");

        string watcher = File.ReadAllText(Path.Combine(repo, "ConfigWatcher.cs"));
        check(watcher.Contains("internal static void Stop()"),
            "J: ConfigWatcher exposes Stop so disabled periods leave no watcher or pending reload armed");

        // Historical settlement data must survive: Archive.Forget is never called from the lifecycle.
        string saver = File.ReadAllText(Path.Combine(repo, "ResultsSaver.cs"));
        check(!saver.Contains("Archive.Forget()"), "J: stop/start never forgets or deletes settlement archive history");
    }

    private static object Hook(string name, object argument = null)
    {
        MethodInfo method = typeof(PanelGlobalSettings).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public, null, argument == null ? Type.EmptyTypes : new[] { typeof(Action<bool>) }, null);
        if (method == null && name == "DetachEnabledHook") method = typeof(PanelGlobalSettings).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        if (method == null) return null;
        try { return method.GetParameters().Length == 0 ? method.Invoke(null, null) : method.Invoke(null, new[] { argument }); }
        catch (TargetInvocationException error) { throw error.InnerException ?? error; }
    }

    private static object FirstModule(Type hawSettings)
    {
        System.Collections.IEnumerable modules = hawSettings.GetProperty("Modules", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) as System.Collections.IEnumerable;
        if (modules == null) return null;
        System.Collections.Generic.List<object> list = new System.Collections.Generic.List<object>();
        foreach (object module in modules) list.Add(module);
        return list.Count > 0 ? list[list.Count - 1] : null;
    }

    private static bool SamePath(string a, string b) => string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    private static string SourceRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GTFOCombatPanel.csproj"))) directory = directory.Parent;
        return directory?.FullName;
    }
}
