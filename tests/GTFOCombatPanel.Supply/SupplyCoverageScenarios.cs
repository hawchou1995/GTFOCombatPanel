using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HawChow.GTFOCombatPanel;

namespace HawChow.GTFOCombatPanel.SupplyTests;

// The all-zero supply split (`— / 0 / 0 / 0`) is only confirmed when the local ammo/tool capture
// path is complete: `SupplyPatches` must have registered both hooks of GiveAmmoRel and
// ReceiveAmmoGive (Prefix + Finalizer) and both hooks of PickupAmmo (Prefix + Postfix), each as
// that patch class's own method, and the run must not have lost a measurement. The proof is taken
// once at the run's own edge, never on a frame; Reset invalidates it; a missing hook or gap that
// happened in the run cannot be recovered in the same run; medical coverage alone never confirms
// the ammo/tool split. Pure cases drive the shipped rules, and the built HawCore.dll is read to
// prove the frame refresh contains no Harmony/reflection call at all.
internal static class SupplyCoverageScenarios
{
    private const string Tracker = "HawChow.GTFOCombatPanel.SupplyTracker";

    private const SupplyPatchSlot All =
        SupplyPatchSlot.SenderPrefix | SupplyPatchSlot.SenderFinalizer
        | SupplyPatchSlot.ReceiverPrefix | SupplyPatchSlot.ReceiverFinalizer
        | SupplyPatchSlot.PickupPrefix | SupplyPatchSlot.PickupPostfix;

    internal static void Run(Action<bool, string> check)
    {
        PrefixesAloneAreNotAProof(check);
        EverySlotIsRequired(check);
        ProofIsCheckedOnceAndGapsStick(check);
        MedicalCoverageNeverConfirmsTheSplit(check);
        ProductionWiring(check);
        BuiltDll(check);
    }

    // The previous proof only asked whether each target had a Prefix. A prefix without its closing
    // Finalizer (or a pickup Prefix without its Postfix) is still an incomplete capture path.
    private static void PrefixesAloneAreNotAProof(Action<bool, string> check)
    {
        SupplyPatchSlot prefixesOnly = SupplyPatchSlot.SenderPrefix | SupplyPatchSlot.ReceiverPrefix | SupplyPatchSlot.PickupPrefix;
        check(!SupplyPatchEvidence.Complete(prefixesOnly, false),
            "three prefixes alone are not the ammo/tool capture contract: the two finalizers and the pickup postfix are missing");
        check(!SupplyPatchEvidence.Complete(SupplyPatchSlot.None, false), "no installed slots never confirm the split");
        check(!SupplyPatchEvidence.Complete(All, true), "a capture gap refuses the split even when all six slots are installed");
        check(SupplyPatchEvidence.Complete(All, false), "all six slots with no capture gap is the complete contract");
    }

    private static void EverySlotIsRequired(Action<bool, string> check)
    {
        foreach (SupplyPatchSlot slot in new[]
        {
            SupplyPatchSlot.SenderPrefix, SupplyPatchSlot.SenderFinalizer,
            SupplyPatchSlot.ReceiverPrefix, SupplyPatchSlot.ReceiverFinalizer,
            SupplyPatchSlot.PickupPrefix, SupplyPatchSlot.PickupPostfix,
        })
            check(!SupplyPatchEvidence.Complete(All & ~slot, false),
                "missing " + slot + " leaves the six-slot ammo/tool contract incomplete");
        check(SupplyPatchEvidence.Complete(All | (SupplyPatchSlot)64, false),
            "an unrelated extra registration can never mask a missing required slot");
    }

    private static void ProofIsCheckedOnceAndGapsStick(Action<bool, string> check)
    {
        var proof = new SupplyCaptureProof();
        check(!proof.Verified && !proof.Complete,
            "an unverified proof is incomplete (fail closed), so no row claims all zeros before the run edge");
        proof.Verify(SupplyPatchSlot.SenderPrefix | SupplyPatchSlot.ReceiverPrefix | SupplyPatchSlot.PickupPrefix);
        check(proof.Verified && !proof.HooksComplete && !proof.Complete,
            "prefix-only verification latches incomplete for this run");
        proof.Verify(All);
        check(!proof.Complete,
            "a later complete reading cannot backfill the same run after the missing hooks were observed");
        proof.Reset();
        check(!proof.Verified && !proof.Complete, "Reset invalidates the cached verification");
        proof.Verify(All);
        check(proof.Complete, "the next run verifies once and confirms the six slots");
        proof.NoteCaptureGap();
        check(!proof.Complete, "a capture gap observed in the run withdraws the proof");
        proof.Verify(All);
        check(!proof.Complete, "re-verifying cannot recover a run whose measurement was lost");
        proof.Reset();
        proof.Verify(All);
        check(proof.Complete, "only Reset clears the gap for a new run");
        var gapFirst = new SupplyCaptureProof();
        gapFirst.NoteCaptureGap();
        gapFirst.Verify(All);
        check(!gapFirst.Complete, "a gap before verification is sticky too");
    }

    private static void MedicalCoverageNeverConfirmsTheSplit(Action<bool, string> check)
    {
        var uncovered = new ImpactCounters();
        uncovered.SetMedicalCoverage(true);
        uncovered.SetZeroSupplyKindsCoverage(false);
        check(uncovered.SelfMedicalComplete && uncovered.SelfMedicalKnown && !uncovered.SelfSupplyKindsKnown,
            "whole-run medical coverage alone does not confirm the ammo/tool split");
        check(CombatStrings.SupplyCellWithCoverage("—", 0, 0, 0, 0, uncovered.SelfSupplyKindsKnown, uncovered.SelfMedicalComplete)
              == "— / ? / ? / 0",
            "complete medical coverage with an unconfirmed ammo/tool path still prints ? / ? / 0, never all zeros");
        var proof = new SupplyCaptureProof();
        proof.Verify(All);
        var confirmed = new ImpactCounters();
        confirmed.SetMedicalCoverage(true);
        confirmed.SetZeroSupplyKindsCoverage(proof.Complete);
        check(confirmed.SelfSupplyKindsKnown
              && CombatStrings.SupplyCellWithCoverage("—", 0, 0, 0, 0, confirmed.SelfSupplyKindsKnown, confirmed.SelfMedicalComplete)
              == "— / 0 / 0 / 0",
            "only the verified six-slot proof with medical coverage confirms the single-player all-zero row");
    }

    private static void ProductionWiring(Action<bool, string> check)
    {
        string root = SourceRoot();
        if (root == null) return;
        string tracker = Code(File.ReadAllText(Path.Combine(root, "SupplyTracker.cs")));
        string hooks = Code(File.ReadAllText(Path.Combine(root, "SupplyPatches.cs")));
        string runtime = Code(File.ReadAllText(Path.GetFullPath(Path.Combine(root, "..", "core", "HawCore", "Modules", "CombatSharing", "CombatSharingRuntime.cs"))));

        string sender = ClassBody(hooks, "SupplyAmmoSenderPatch");
        string receiver = ClassBody(hooks, "SupplyAmmoReceiverPatch");
        string native = ClassBody(hooks, "SupplyNativeAmmoPatch");
        check(hooks.Contains("[HarmonyPatch(typeof(PlayerAgent), nameof(PlayerAgent.GiveAmmoRel))]")
              && sender.Contains("HarmonyPrefix") && sender.Contains("HarmonyFinalizer") && !sender.Contains("HarmonyPostfix"),
            "GiveAmmoRel's patch class is targeted at GiveAmmoRel and carries both Prefix and Finalizer");
        check(hooks.Contains("[HarmonyPatch(typeof(PlayerBackpackManager), nameof(PlayerBackpackManager.ReceiveAmmoGive))]")
              && receiver.Contains("HarmonyPrefix") && receiver.Contains("HarmonyFinalizer") && !receiver.Contains("HarmonyPostfix"),
            "ReceiveAmmoGive's patch class is targeted at ReceiveAmmoGive and carries both Prefix and Finalizer");
        check(hooks.Contains("[HarmonyPatch(typeof(PlayerAmmoStorage), nameof(PlayerAmmoStorage.PickupAmmo))]")
              && native.Contains("HarmonyPrefix") && native.Contains("HarmonyPostfix") && !native.Contains("HarmonyFinalizer"),
            "PickupAmmo's patch class is targeted at PickupAmmo and carries both Prefix and Postfix");

        check(tracker.Contains("private static readonly SupplyCaptureProof AmmoToolProof = new SupplyCaptureProof();"),
            "the tracker holds one per-run capture proof");
        check(tracker.Contains("AmmoToolProof.Reset();"), "ResetCoverage invalidates the cached proof for the next run");
        check(tracker.Contains("bool zeroKinds = covered && AmmoToolProof.Complete;"),
            "the frame refresh only reads the cached proof for the all-zero split");
        check(tracker.Contains("SupplyPatchSlot.SenderPrefix, SupplyPatchSlot.None, SupplyPatchSlot.SenderFinalizer")
              && tracker.Contains("SupplyPatchSlot.ReceiverPrefix, SupplyPatchSlot.None, SupplyPatchSlot.ReceiverFinalizer")
              && tracker.Contains("SupplyPatchSlot.PickupPrefix, SupplyPatchSlot.PickupPostfix, SupplyPatchSlot.None"),
            "the verifier asks for the six named slots of the three patch classes");
        check(tracker.Contains("HasPatch(patches.Prefixes, patch, \"Prefix\")")
              && tracker.Contains("HasPatch(patches.Postfixes, patch, \"Postfix\")")
              && tracker.Contains("HasPatch(patches.Finalizers, patch, \"Finalizer\")")
              && tracker.Contains("info.DeclaringType == patch && info.Name == method"),
            "slot membership is read from Prefixes/Postfixes/Finalizers and matched to the class's own method name");
        check(CountOf(tracker, "AccessTools.Method") == 1 && CountOf(tracker, "GetPatchInfo") == 1,
            "the only reflection/Harmony query left in SupplyTracker is the single per-run verifier");
        check(CountOf(tracker, "VerifyAmmoToolHooks();") == 1,
            "the hook verifier is invoked at one low-frequency site only (BeginMedicalRun), never from the frame path");
        int refresh = tracker.IndexOf("internal static void RefreshMedicalCoverage()", StringComparison.Ordinal);
        int verify = tracker.IndexOf("private static void VerifyAmmoToolHooks()", StringComparison.Ordinal);
        check(refresh >= 0 && verify > refresh, "the frame refresh and the verifier are separately locatable");
        if (refresh >= 0 && verify > refresh)
        {
            string refreshBody = tracker.Substring(refresh, verify - refresh);
            check(!refreshBody.Contains("AccessTools") && !refreshBody.Contains("GetPatchInfo")
                  && !refreshBody.Contains("VerifyAmmoToolHooks") && !refreshBody.Contains("SupplyPatchSlots"),
                "RefreshMedicalCoverage contains no AccessTools/Harmony call and no verifier invocation");
        }
        check(tracker.Contains("if (error != null) { AmmoToolProof.NoteCaptureGap(); return; }")
              && tracker.Contains("if (scope.Use.Unmeasured != SupplyUseGap.None) AmmoToolProof.NoteCaptureGap();"),
            "EndAmmo marks a native throw or a measured scope without usable evidence as a capture gap instead of letting it claim all zeros");
        check(tracker.Contains("if (scope != null && source == SupplyGiverSource.None) AmmoToolProof.NoteCaptureGap();"),
            "an unattributed pickup only marks a gap when this machine actually measured a scope; a remote empty-scope echo does not");
        check(runtime.Contains("SupplyTracker.RefreshMedicalCoverage();"),
            "the production frame driver still calls the refresh (its body is cached now, not removed)");
    }

    // The positive proof on the built shared assembly: the per-frame method really has no
    // Harmony/reflection call, while the run-edge verifier reads all three slot collections.
    private static void BuiltDll(Action<bool, string> check)
    {
        string hawcore = Environment.GetEnvironmentVariable("HAWCORE_DLL");
        string gtfo = Environment.GetEnvironmentVariable("GTFO_DIR");
        if (string.IsNullOrWhiteSpace(hawcore) || !File.Exists(hawcore) || string.IsNullOrWhiteSpace(gtfo))
        {
            Console.WriteLine("SUPPLY_COVERAGE_WIRING: SKIP HAWCORE_DLL/GTFO_DIR is not set; the built-DLL IL check is skipped");
            return;
        }
        string cecil = Path.Combine(gtfo, "BepInEx", "core", "Mono.Cecil.dll");
        if (!File.Exists(cecil))
        {
            Console.WriteLine("SUPPLY_COVERAGE_WIRING: SKIP no Mono.Cecil beside this profile");
            return;
        }
        Dictionary<string, object> types;
        try { types = ReadTypes(cecil, hawcore); }
        catch (Exception error)
        {
            Console.WriteLine("SUPPLY_COVERAGE_WIRING: SKIP built HawCore.dll could not be read: " + error.Message);
            return;
        }

        object refresh = FindMethod(types, Tracker, "RefreshMedicalCoverage");
        check(refresh != null, "the built HawCore.dll ships SupplyTracker.RefreshMedicalCoverage");
        if (refresh == null) return;
        List<string> refreshCalls = Calls(refresh);
        check(refreshCalls.Contains("HawChow.GTFOCombatPanel.SupplyCaptureProof::get_Complete")
              && !HasPrefix(refreshCalls, "HarmonyLib.") && !HasPrefix(refreshCalls, "System.Reflection.")
              && !refreshCalls.Contains(Tracker + "::VerifyAmmoToolHooks"),
            "the per-frame refresh reads only the cached proof: no Harmony, no reflection, no verifier call ("
            + Describe(refreshCalls) + ")");

        object begin = FindMethod(types, Tracker, "BeginMedicalRun");
        check(begin != null && Calls(begin).Contains(Tracker + "::VerifyAmmoToolHooks"),
            "BeginMedicalRun is the one run-edge entry that verifies the local ammo/tool hooks");
        object verify = FindMethod(types, Tracker, "VerifyAmmoToolHooks");
        check(verify != null && Calls(verify).Contains("HawChow.GTFOCombatPanel.SupplyCaptureProof::Verify")
              && CountOf(Calls(verify), Tracker + "::SupplyPatchSlots") == 3
              && Strings(verify).Contains("GiveAmmoRel") && Strings(verify).Contains("ReceiveAmmoGive")
              && Strings(verify).Contains("PickupAmmo"),
            "the verifier asks the three native targets' slot sets and hands them to the per-run proof");
        object slots = FindMethod(types, Tracker, "SupplyPatchSlots");
        check(slots != null && Calls(slots).Contains("HarmonyLib.AccessTools::Method")
              && Calls(slots).Contains("HarmonyLib.Harmony::GetPatchInfo")
              && Fields(slots).Contains("HarmonyLib.Patches::Prefixes")
              && Fields(slots).Contains("HarmonyLib.Patches::Postfixes")
              && Fields(slots).Contains("HarmonyLib.Patches::Finalizers"),
            "the verifier reads Prefixes, Postfixes and Finalizers from the shipped HarmonyX Patches fields ("
            + Describe(Fields(slots)) + ")");
        object match = FindMethod(types, Tracker, "HasPatch");
        check(match != null && Calls(match).Contains("HarmonyLib.Patch::get_PatchMethod")
              && HasSuffix(Calls(match), "::get_DeclaringType") && HasSuffix(Calls(match), "::get_Name"),
            "slot membership is matched by the patch method's declaring class and method name ("
            + Describe(Calls(match)) + ")");
        object reset = FindMethod(types, Tracker, "ResetCoverage");
        check(reset != null && Calls(reset).Contains("HawChow.GTFOCombatPanel.SupplyCaptureProof::Reset"),
            "the reset edge calls the proof's Reset");
        object end = FindMethod(types, Tracker, "EndAmmo");
        check(end != null && Calls(end).Contains("HawChow.GTFOCombatPanel.SupplyCaptureProof::NoteCaptureGap")
              && Calls(end).Contains("HawChow.GTFOCombatPanel.SupplyUse::get_Unmeasured"),
            "EndAmmo withdraws the proof on a throw or a measurement without usable evidence");
        Console.WriteLine("SUPPLY_COVERAGE_WIRING: PASS " + hawcore
            + "; RefreshMedicalCoverage has no Harmony/reflection call; VerifyAmmoToolHooks reads Prefixes/Postfixes/Finalizers for the three targets");
    }

    // ---- source helpers -------------------------------------------------------------------------

    private static string ClassBody(string source, string className)
    {
        int start = source.IndexOf("internal static class " + className, StringComparison.Ordinal);
        if (start < 0) return string.Empty;
        int next = source.IndexOf("internal static class ", start + 1, StringComparison.Ordinal);
        return next < 0 ? source.Substring(start) : source.Substring(start, next - start);
    }

    private static int CountOf(string text, string needle)
    {
        int count = 0, at = 0;
        while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0) { count++; at += needle.Length; }
        return count;
    }

    private static int CountOf(List<string> values, string needle)
    {
        int count = 0;
        foreach (string value in values) if (value == needle) count++;
        return count;
    }

    private static bool HasPrefix(List<string> values, string prefix)
    {
        foreach (string value in values) if (value.StartsWith(prefix, StringComparison.Ordinal)) return true;
        return false;
    }

    private static bool HasSuffix(List<string> values, string suffix)
    {
        foreach (string value in values) if (value.EndsWith(suffix, StringComparison.Ordinal)) return true;
        return false;
    }

    private static string Describe(List<string> values) => values.Count == 0 ? "none" : string.Join(" + ", values);

    private static string Code(string text)
    {
        if (text == null) return string.Empty;
        var kept = new List<string>(text.Length / 40 + 8);
        foreach (string line in text.Split('\n'))
            if (!line.TrimStart().StartsWith("//", StringComparison.Ordinal)) kept.Add(line);
        return string.Join("\n", kept);
    }

    private static string SourceRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GTFOCombatPanel.csproj"))) directory = directory.Parent;
        return directory != null ? directory.FullName : null;
    }

    // ---- Cecil, by reflection (the test does not reference Mono.Cecil) --------------------------

    private static Dictionary<string, object> ReadTypes(string cecilPath, string assemblyPath)
    {
        Assembly cecil = Assembly.LoadFrom(cecilPath);
        Type definition = cecil.GetType("Mono.Cecil.AssemblyDefinition", true);
        MethodInfo read = definition.GetMethod("ReadAssembly", new[] { typeof(string) });
        object image = read.Invoke(null, new object[] { assemblyPath });
        object module = Get(image, "MainModule");
        var types = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (object type in Items(Get(module, "Types")))
        {
            string name = (string)Get(type, "FullName");
            if (!string.IsNullOrEmpty(name)) types[name] = type;
        }
        return types;
    }

    private static object FindMethod(Dictionary<string, object> types, string typeName, string methodName)
    {
        if (!types.TryGetValue(typeName, out object type)) return null;
        foreach (object method in Items(Get(type, "Methods")))
            if ((string)Get(method, "Name") == methodName) return method;
        return null;
    }

    private static List<object> Instructions(object method)
    {
        var instructions = new List<object>(64);
        object body = Get(method, "Body");
        if (body == null) return instructions;
        foreach (object instruction in Items(Get(body, "Instructions"))) instructions.Add(instruction);
        return instructions;
    }

    private static List<string> Calls(object method)
    {
        var calls = new List<string>(16);
        foreach (object instruction in Instructions(method))
        {
            string op = OpCode(instruction);
            if (op != "call" && op != "callvirt" && op != "newobj") continue;
            string target = Operand(instruction);
            if (target != null) calls.Add(target);
        }
        return calls;
    }

    private static List<string> Fields(object method)
    {
        var fields = new List<string>(8);
        foreach (object instruction in Instructions(method))
        {
            string op = OpCode(instruction);
            if (op != "ldfld" && op != "ldsfld") continue;
            string target = Operand(instruction);
            if (target != null) fields.Add(target);
        }
        return fields;
    }

    private static List<string> Strings(object method)
    {
        var strings = new List<string>(8);
        foreach (object instruction in Instructions(method))
        {
            if (OpCode(instruction) != "ldstr") continue;
            if (Get(instruction, "Operand") is string text) strings.Add(text);
        }
        return strings;
    }

    private static string OpCode(object instruction)
    {
        object code = Get(instruction, "OpCode");
        return code == null ? string.Empty : (string)Get(code, "Name");
    }

    private static string Operand(object instruction)
    {
        object operand = Get(instruction, "Operand");
        if (operand == null) return null;
        if (operand is string text) return text;
        object owner = Get(operand, "DeclaringType");
        string name = (string)Get(operand, "Name");
        if (name == null) return operand.ToString();
        string ownerName = owner == null ? null : (string)Get(owner, "FullName");
        return string.IsNullOrEmpty(ownerName) ? name : ownerName + "::" + name;
    }

    private static object Get(object target, string property)
    {
        if (target == null) return null;
        foreach (PropertyInfo info in target.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.NonPublic))
            if (info.Name == property && info.GetIndexParameters().Length == 0 && info.CanRead)
                return info.GetValue(target);
        return null;
    }

    private static List<object> Items(object collection)
    {
        var items = new List<object>(16);
        if (collection == null) return items;
        foreach (object item in (System.Collections.IEnumerable)collection) items.Add(item);
        return items;
    }
}
