using System;
using System.IO;
using System.Reflection;
using BepInEx.Configuration;
using BepInEx.Logging;

namespace HawChow.GTFOCombatPanel;

// 生产接线：保留对 HawCore 的软依赖。HawCore 已加载时通过反射找到 HawCore.HawSettings 并登记本模块，
// 使用它返回的 ConfigFile（全局 HawSettings.Root/CombatPanel.cfg）与模块 Active 开关；HawCore 缺席、
// 登记失败或配置切换失败时，完全回退到插件自己的原 Config，行为与旧版一致。
// 1.19.86: the module registers with restartRequired=false so HawCore treats the master switch as live
// (HawModule.Active follows Enabled immediately, both for the settings UI and for an external cfg edit
// picked up by HawConfigPoller), and exposes the real HawModule.EnabledChanged event through AttachEnabledHook.
// The event subscription is made before the disabled return and stays attached while the module is inactive, so a
// module disabled at launch can still be switched on later in the same session.
internal static class PanelGlobalSettings
{
    internal const string ModuleId = "CombatPanel";
    internal const string ModuleName = "战斗面板";
    internal const string ModuleCategory = "辅助";
    internal const string ModuleDescription = "远征期间的战斗统计 HUD 与结算影响力看板：伤害、命中率、弱点率、弹丸、补给与工具效率等数据。";

    private const string HawSettingsTypeName = "HawCore.HawSettings";

    // 当前生效的配置（全局返回配置或原 Config），供 PersistToggle 与热重载等非 Load 路径使用。
    internal static ConfigFile Current { get; private set; }

    // The registered HawModule (null when HawCore is absent, registration failed or the switch came from
    // the legacy config). Kept so the panel can subscribe to the real EnabledChanged event and report state.
    internal static object ModuleForDiagnostics { get; private set; }

    private static Delegate enabledHook;
    private static EventInfo enabledChangedEvent;
    private static readonly object HookGate = new object();

    internal static ConfigFile Resolve(ConfigFile original, ManualLogSource log, out bool active)
    {
        active = true;
        Current = original;
        DetachEnabledHookInternal();
        ModuleForDiagnostics = null;
        try
        {
            Type settings = FindHawSettings();
            if (settings == null) return original;

            string root = settings.GetProperty("Root", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) as string;
            if (string.IsNullOrEmpty(root)) return original;

            string globalPath = Path.Combine(root, ModuleId + ".cfg");
            string originalPath = original != null ? original.ConfigFilePath : null;
            // 全局配置首次不存在时，从旧配置路径复制一份初始文件；已有全局配置优先，绝不覆盖旧文件或全局文件。
            if (!File.Exists(globalPath) && !string.IsNullOrEmpty(originalPath) && File.Exists(originalPath)
                && !string.Equals(Path.GetFullPath(originalPath), Path.GetFullPath(globalPath), StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    Directory.CreateDirectory(root);
                    File.Copy(originalPath, globalPath, false);
                }
                catch (Exception copyError)
                {
                    log?.LogWarning($"[HawCore] could not copy legacy config {originalPath} to {globalPath} ({copyError.Message}); keeping the original plugin config.");
                    Current = original;
                    return original;
                }
            }

            MethodInfo register = settings.GetMethod("Register", BindingFlags.Public | BindingFlags.Static, null,
                new[] { typeof(string), typeof(string), typeof(string), typeof(string), typeof(bool), typeof(bool) }, null);
            if (register == null) return original;

            object module = register.Invoke(null, new object[] { ModuleId, ModuleName, ModuleCategory, ModuleDescription, true, false });
            if (module == null) return original;


            Type moduleType = module.GetType();
            ConfigFile config = moduleType.GetProperty("Config", BindingFlags.Public | BindingFlags.Instance)?.GetValue(module) as ConfigFile;
            if (config == null) return original;

            PropertyInfo activeProperty = moduleType.GetProperty("Active", BindingFlags.Public | BindingFlags.Instance);
            if (activeProperty != null && activeProperty.GetValue(module) is bool enabled) active = enabled;

            ModuleForDiagnostics = module;
            Current = config;
            log?.LogInfo($"[HawCore] global settings registered as {ModuleId} at {config.ConfigFilePath}; active={active}.");
            return config;
        }
        catch (Exception error)
        {
            log?.LogWarning($"[HawCore] global settings registration failed ({error.Message}); continuing with the original plugin config.");
            Current = original;
            active = true;
            return original;
        }
    }

    // Subscribe the panel's toggle handler to the real HawModule.EnabledChanged event (Action<bool>).
    // Safe to call when HawCore is absent or when a hook is already attached: the previous hook is replaced,
    // so the same handler can never be registered twice and one transition still produces one callback.
    // Attaching while the module is inactive is allowed and required: that is how a launch-disabled module
    // gets switched back on later.
    internal static void AttachEnabledHook(Action<bool> hook)
    {
        lock (HookGate)
        {
            DetachEnabledHookInternal();
            if (hook == null) return;
            object module = ModuleForDiagnostics;
            if (module == null) return;
            EventInfo changed = module.GetType().GetEvent("EnabledChanged", BindingFlags.Public | BindingFlags.Instance);
            if (changed == null || changed.EventHandlerType != typeof(Action<bool>)) return;
            try
            {
                changed.AddEventHandler(module, hook);
                enabledHook = hook;
                enabledChangedEvent = changed;
            }
            catch
            {
                enabledHook = null;
                enabledChangedEvent = null;
            }
        }
    }

    internal static void DetachEnabledHook(Action<bool> hook)
    {
        lock (HookGate)
        {
            if (hook != null && !Equals(enabledHook, hook)) return;
            DetachEnabledHookInternal();
        }
    }

    private static void DetachEnabledHookInternal()
    {
        object module = ModuleForDiagnostics;
        Delegate hook = enabledHook;
        EventInfo changed = enabledChangedEvent;
        enabledHook = null;
        enabledChangedEvent = null;
        if (hook == null || changed == null || module == null) return;
        try { changed.RemoveEventHandler(module, hook); }
        catch { /* a module torn down by HawCore.Shutdown simply has nothing left to detach. */ }
    }

    private static Type FindHawSettings()
    {
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type type;
            try { type = assembly.GetType(HawSettingsTypeName, false); }
            catch { continue; }
            if (type != null) return type;
        }
        return null;
    }
}
