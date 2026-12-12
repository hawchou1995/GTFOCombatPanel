using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace HawChow.GTFOCombatPanel.SupplyTests;

// The two supply hooks, checked against the signatures the installed profile really ships.
//
// The rest of this suite drives pure rules and reads the production sources. That cannot tell whether the methods those
// sources name still exist with the shape the hooks declare - and the 1.19.75 candidate's central mistake was exactly
// such a shape error: it bracketed `PlayerAgent.GiveDisinfection` and expected the write to arrive at
// `Dam_PlayerDamageBase.ReceiveModifyInfection`, while the give applies its own write through
// `ModifyInfection(pInfection, Boolean, Boolean)` in the same call.
//
// This scenario loads `Mono.Cecil.dll` out of the profile's own `BepInEx/core` (the same assembly the plugin's
// ScoutHookSafety receipt uses) and reads the two interop assemblies the hooks bind:
//
//   * `PlayerAgent.GiveDisinfection(PlayerAgent, Single)` and `PlayerAgent.Damage` / `Dam_PlayerDamageBase.Infection`
//     - the bracket's target, the damage object it reads around the call, and the infection field it reads;
//   * `Dam_PlayerDamageBase.ModifyInfection(pInfection, Boolean, Boolean)` beside
//     `ReceiveModifyInfection(pInfection)` - the same-call write and the separate network callback;
//   * `Dam_PlayerDamageBase.ReceiveAddHealth(pAddHealthData)` with `pAddHealthData { SFloat16 health; pAgent source; }`
//     and `SFloat16.Get(Single)` - the heal write and the share it decodes with a maximum size;
//   * the `pInfection` field list and the `pInfectionMode` / `pInfectionEffect` values the give builds
//     (`Add = 1`, `DisinfectionPack = 1`, `DisinfectionStation = 2`), and the absence of any source field.
//
// No game is needed and nothing is executed: it is a metadata check on the DLLs this profile would load. Without the
// profile (no `GTFO_DIR`, no Mono.Cecil) it skips, exactly like `HarmonyPatchSlotScenarios` does without 0Harmony.
internal static class InteropSignatureScenarios
{
    private static Action<bool, string> _check;

    internal static void Run(Action<bool, string> check)
    {
        _check = check;
        try
        {
            string gtfo = Environment.GetEnvironmentVariable("GTFO_DIR");
            if (string.IsNullOrWhiteSpace(gtfo))
            {
                Console.WriteLine("INTEROP_SIGNATURE: SKIP GTFO_DIR is not set; the hook signatures are only pinned by the source shape");
                return;
            }
            string cecil = Path.Combine(gtfo, "BepInEx", "core", "Mono.Cecil.dll");
            string modules = Path.Combine(gtfo, "BepInEx", "interop", "Modules-ASM.dll");
            string snet = Path.Combine(gtfo, "BepInEx", "interop", "SNet_ASM.dll");
            if (!File.Exists(cecil) || !File.Exists(modules) || !File.Exists(snet))
            {
                Console.WriteLine("INTEROP_SIGNATURE: SKIP this profile ships no Mono.Cecil/Modules-ASM/SNet_ASM beside it ("
                    + gtfo + "); the hook signatures are only pinned by the source shape");
                return;
            }

            Dictionary<string, object> types;
            try { types = ReadTypes(cecil, new[] { modules, snet }); }
            catch (Exception error)
            {
                Console.WriteLine("INTEROP_SIGNATURE: SKIP the interop metadata could not be read: " + error.Message);
                return;
            }

            DisinfectionGive(types);
            InfectionPacket(types);
            AddHealthWrite(types);
        }
        finally { _check = null; }
    }

    // `PlayerAgent.GiveDisinfection(PlayerAgent giverAgent, float amountRel)`: the bracket's target, the damage object
    // it reads before and after, and the same-call write the give applies.
    private static void DisinfectionGive(Dictionary<string, object> types)
    {
        object agent = Find(types, "Player.PlayerAgent");
        Check(agent != null, "the profile ships Player.PlayerAgent");
        if (agent == null) return;

        object give = CecilMethod(agent, "GiveDisinfection", "Player.PlayerAgent", "System.Single");
        Check(give != null && Signature(give) == "(Player.PlayerAgent, System.Single) -> System.Void" && !IsStatic(give),
            "`GiveDisinfection` is the interop's own instance method with (PlayerAgent giverAgent, Single amountRel) - the shape the bracket installs on ("
            + (give != null ? Signature(give) : "not found") + ")");

        object damageProperty = CecilProperty(agent, "Damage");
        Check(damageProperty != null && TypeNameOf(damageProperty, "PropertyType") == "Dam_PlayerDamageBase",
            "the agent exposes `Damage : Dam_PlayerDamageBase`, the object the native give writes to and this bracket reads before and after the call ("
            + (damageProperty != null ? TypeNameOf(damageProperty, "PropertyType") : "not found") + ")");

        object damage = Find(types, "Dam_PlayerDamageBase");
        Check(damage != null, "the profile ships Dam_PlayerDamageBase");
        if (damage == null) return;

        object infection = CecilProperty(damage, "Infection");
        Check(infection != null && TypeNameOf(infection, "PropertyType") == "System.Single",
            "and the receiver's infection is still a readable Single (`Dam_PlayerDamageBase.Infection`) - 1.19.76 reads nothing from it, so no ratio can be built out of it ("
            + (infection != null ? TypeNameOf(infection, "PropertyType") : "not found") + ")");

        object modify = CecilMethod(damage, "ModifyInfection", "pInfection", "System.Boolean", "System.Boolean");
        Check(modify != null && Signature(modify) == "(pInfection, System.Boolean, System.Boolean) -> System.Void",
            "the write a give applies in the same call is `ModifyInfection(pInfection, Boolean, Boolean)` - the method that adds the amount and clamps it ("
            + (modify != null ? Signature(modify) : "not found") + ")");

        object receive = CecilMethod(damage, "ReceiveModifyInfection", "pInfection");
        Check(receive != null && Signature(receive) == "(pInfection) -> System.Void",
            "`ReceiveModifyInfection(pInfection)` is a different, single-argument network callback, so hooking it can never see a give this machine applies itself ("
            + (receive != null ? Signature(receive) : "not found") + ")");
        Check(receive != null && modify != null && Signature(receive) != Signature(modify),
            "the two are not interchangeable, which is what the recorded candidate assumed when it hooked only the callback");
    }

    // `pInfection` and its two enums: the give builds amount = -amountRel, mode Add, effect DisinfectionPack, and the
    // packet names no source at all.
    private static void InfectionPacket(Dictionary<string, object> types)
    {
        object packet = Find(types, "pInfection");
        Check(packet != null, "the profile ships the pInfection struct the give builds");
        if (packet == null) return;
        List<string> fields = FieldNames(packet);
        Check(fields.Contains("amount") && fields.Contains("mode") && fields.Contains("effect"),
            "it carries the plan (`amount`, `mode`) and the game's own effect (`effect`) (" + string.Join(",", fields) + ")");
        Check(!fields.Contains("source") && !fields.Contains("giver") && !fields.Contains("Sender"),
            "and it carries no source at all, which is why the give's own `giverAgent` argument is the only attribution there is");
        Check(TypeNameOf(CecilField(packet, "amount"), "FieldType") == "System.Single"
              && TypeNameOf(CecilField(packet, "mode"), "FieldType") == "pInfectionMode"
              && TypeNameOf(CecilField(packet, "effect"), "FieldType") == "pInfectionEffect",
            "and its three fields have the types the measurement reads (Single, pInfectionMode, pInfectionEffect)");

        Check(Constant(Find(types, "pInfectionMode"), "Add") == 1 && Constant(Find(types, "pInfectionMode"), "Set") == 0,
            "mode Add is 1 and Set is 0: the give's write is an addition of `-amountRel`, not a target to decode");
        Check(Constant(Find(types, "pInfectionEffect"), "DisinfectionPack") == 1
              && Constant(Find(types, "pInfectionEffect"), "DisinfectionStation") == 2
              && Constant(Find(types, "pInfectionEffect"), "None") == 0,
            "effect DisinfectionPack is 1 and DisinfectionStation is 2: a pack is the effect the give writes, and a station's write is a different value that can never be mistaken for it");
    }

    // `ReceiveAddHealth(pAddHealthData)`: the heal write, the share it decodes and the source it names.
    private static void AddHealthWrite(Dictionary<string, object> types)
    {
        object damage = Find(types, "Dam_PlayerDamageBase");
        if (damage == null) return;
        object add = CecilMethod(damage, "ReceiveAddHealth", "pAddHealthData");
        Check(add != null && Signature(add) == "(pAddHealthData) -> System.Void",
            "`ReceiveAddHealth(pAddHealthData)` is the heal write this plugin measures around, with the interop's own signature ("
            + (add != null ? Signature(add) : "not found") + ")");

        object packet = Find(types, "pAddHealthData");
        Check(packet != null && TypeNameOf(CecilField(packet, "health"), "FieldType") == "SNetwork.SFloat16"
              && TypeNameOf(CecilField(packet, "source"), "FieldType") == "Agents.pAgent",
            "the packet is a `SNetwork.SFloat16` share plus the `pAgent` source - the two fields the tracker reads (health, source)");

        object sfloat = Find(types, "SNetwork.SFloat16");
        object get = sfloat != null ? CecilMethod(sfloat, "Get", "System.Single") : null;
        Check(get != null && Signature(get) == "(System.Single) -> System.Single",
            "`SFloat16.Get(Single maxSize)` decodes the share with a maximum size, which is the call `Get(receiver.HealthMax)` makes ("
            + (get != null ? Signature(get) : "not found") + ")");
        object set = sfloat != null ? CecilMethod(sfloat, "Set", "System.Single", "System.Single") : null;
        Check(set != null, "and `Set(Single, Single)` is the only way to write it - nothing in this plugin calls it");
    }

    // ---- metadata plumbing (Mono.Cecil by reflection, no compile-time reference) ---------------------------

    private static Dictionary<string, object> ReadTypes(string cecilPath, string[] assemblies)
    {
        Assembly cecil = Assembly.LoadFrom(cecilPath);
        Type definition = cecil.GetType("Mono.Cecil.AssemblyDefinition", true);
        MethodInfo read = null;
        foreach (MethodInfo candidate in definition.GetMethods(BindingFlags.Public | BindingFlags.Static))
        {
            ParameterInfo[] parameters = candidate.GetParameters();
            if (candidate.Name == "ReadAssembly" && parameters.Length == 1 && parameters[0].ParameterType == typeof(string))
            {
                read = candidate;
                break;
            }
        }
        if (read == null) throw new InvalidOperationException("Mono.Cecil.AssemblyDefinition.ReadAssembly(string) is missing");

        var types = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (string path in assemblies)
        {
            object image = read.Invoke(null, new object[] { path });
            foreach (object module in Items(Get(image, "Modules")))
                foreach (object type in Items(Get(module, "Types")))
                {
                    string name = (string)Get(type, "FullName");
                    if (!string.IsNullOrEmpty(name)) types[name] = type;
                }
        }
        return types;
    }

    private static object Find(Dictionary<string, object> types, string name)
        => types.TryGetValue(name, out object found) ? found : null;

    // The method definition a Cecil type declares with exactly these parameter types, or null.
    private static object CecilMethod(object type, string name, params string[] parameters)
    {
        foreach (object method in Items(Get(type, "Methods")))
        {
            if ((string)Get(method, "Name") != name) continue;
            List<string> actual = ParameterTypes(method);
            if (actual.Count != parameters.Length) continue;
            bool same = true;
            for (int index = 0; index < parameters.Length; index++)
                if (actual[index] != parameters[index]) same = false;
            if (same) return method;
        }
        return null;
    }

    private static object CecilProperty(object type, string name)
    {
        foreach (object property in Items(Get(type, "Properties")))
            if ((string)Get(property, "Name") == name) return property;
        return null;
    }

    private static object CecilField(object type, string name)
    {
        if (type == null) return null;
        foreach (object field in Items(Get(type, "Fields")))
            if ((string)Get(field, "Name") == name) return field;
        return null;
    }

    private static List<string> FieldNames(object type)
    {
        var names = new List<string>(8);
        foreach (object field in Items(Get(type, "Fields"))) names.Add((string)Get(field, "Name"));
        return names;
    }

    private static List<string> ParameterTypes(object method)
    {
        var names = new List<string>(4);
        foreach (object parameter in Items(Get(method, "Parameters")))
            names.Add(RefName(Get(parameter, "ParameterType")));
        return names;
    }

    private static string Signature(object method)
        => "(" + string.Join(", ", ParameterTypes(method)) + ") -> " + RefName(Get(method, "ReturnType"));

    private static bool IsStatic(object method) => Get(method, "IsStatic") is bool value && value;

    private static string TypeNameOf(object owner, string property)
        => owner == null ? null : RefName(Get(owner, property));

    // Cecil prints a type by its own FullName, which is the identity these assertions compare.
    private static string RefName(object reference) => reference == null ? null : (string)Get(reference, "FullName");

    private static int? Constant(object type, string name)
    {
        object field = CecilField(type, name);
        if (field == null) return null;
        if (!(Get(field, "HasConstant") is bool has) || !has) return null;
        object value = Get(field, "Constant");
        return value == null ? (int?)null : Convert.ToInt32(value);
    }

    // Cecil's collections are non-generic `IEnumerable`s; a missing collection yields nothing instead of throwing.
    private static IEnumerable<object> Items(object collection)
    {
        if (!(collection is IEnumerable items)) yield break;
        foreach (object item in items) yield return item;
    }

    // One property of one Cecil object, read by reflection - this project never references Mono.Cecil at compile time.
    private static object Get(object target, string name)
    {
        if (target == null) return null;
        for (Type type = target.GetType(); type != null; type = type.BaseType)
        {
            PropertyInfo info = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (info != null) return info.GetValue(target);
        }
        return null;
    }

    private static void Check(bool condition, string message)
    {
        Action<bool, string> check = _check;
        if (check == null) throw new InvalidOperationException("no check sink");
        check(condition, message);
    }
}
