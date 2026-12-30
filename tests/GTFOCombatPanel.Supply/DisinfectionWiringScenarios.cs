using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace HawChow.GTFOCombatPanel.SupplyTests;

// 1.19.76: the *positive* wiring constraint on the shipped build. The source-shape checks in `Verify.ps1` and in
// `SupplyEfficiencyScenarios` can only say "this name is not in the file"; they cannot say what the built methods
// really call. This scenario reads the candidate `GTFOCombatPanel.dll` with Mono.Cecil - the same metadata reader the
// interop scenario uses, no game and nothing executed - and constrains the four production entry points the deleted
// measurement used to run through:
//
//   * `SupplyTracker.EndDisinfection(DisinfectionScope)`: its whole body may call `DisinfectionBracket::Release`
//     (and the `Note` diagnostic), and nothing else. A sample cannot be written here again without adding a call
//     this list does not allow - `SupplyTracker::Record`, `SupplyUse::AddChange`, `ImpactCounters::...`,
//     `Dam_PlayerDamageBase::get_Infection` or anything else is red on the spot.
//   * `SupplyTracker.BeginDisinfection(PlayerAgent)`: only the in-level gate, the per-thread bracket, `Enter`/`Release`
//     and the diagnostic. The infection read the 1.19.75 measurement performed is not on the list.
//   * `PackApplicationPatches.DisinfectionPrefix`/`DisinfectionFinalizer`: exactly the two tracker calls and the
//     diagnostic - so the give really is bracketed by the installed slot and by nothing else.
//   * `PackApplicationPatches.Install` still names those two slots beside `PlayerAgent.GiveDisinfection`, so the
//     bracket is not installed on some other method.
//   * `SupplyTracker.CaptureHealth` calls the guard, and `CompleteHealth` reads `HealthChange.Disinfection` *before*
//     any call that could record a use - so a heal inside a give cannot reach the average.
//
// Driven by `HAWCORE_DLL` (Verify.ps1 points it at the built shared HawCore.dll). Without it, or without the profile's
// Mono.Cecil, the scenario says so and skips, exactly like the interop signature scenario without `GTFO_DIR`.
internal static class DisinfectionWiringScenarios
{
    private const string Tracker = "HawChow.GTFOCombatPanel.SupplyTracker";
    private const string Patches = "HawChow.GTFOCombatPanel.PackApplicationPatches";
    private const string Bracket = "HawChow.GTFOCombatPanel.DisinfectionBracket";

    private static Action<bool, string> _check;

    internal static void Run(Action<bool, string> check)
    {
        _check = check;
        try
        {
            string hawcore = Environment.GetEnvironmentVariable("HAWCORE_DLL");
            string gtfo = Environment.GetEnvironmentVariable("GTFO_DIR");
            if (string.IsNullOrWhiteSpace(hawcore) || !File.Exists(hawcore))
            {
                Console.WriteLine("DISINFECTION_WIRING: SKIP HAWCORE_DLL is not set to a built HawCore.dll; the shipped "
                    + "BeginDisinfection/EndDisinfection bodies are only pinned by the source shape");
                return;
            }
            string cecil = string.IsNullOrWhiteSpace(gtfo) ? null : Path.Combine(gtfo, "BepInEx", "core", "Mono.Cecil.dll");
            if (cecil == null || !File.Exists(cecil))
            {
                Console.WriteLine("DISINFECTION_WIRING: SKIP this profile ships no Mono.Cecil beside it; the shipped bodies are "
                    + "only pinned by the source shape");
                return;
            }

            object module;
            try { module = ReadModule(cecil, hawcore); }
            catch (Exception error)
            {
                Console.WriteLine("DISINFECTION_WIRING: SKIP the candidate DLL could not be read: " + error.Message);
                return;
            }

            var types = new Dictionary<string, object>(StringComparer.Ordinal);
            Collect(module, types);

            EndDisinfectionCallsNothingButRelease(types);
            BeginDisinfectionReadsTheReceiverAndNothingElse(types);
            TheInstalledSlotsAreTheBracket(types);
            TheHealerIsStillGuarded(types);
            Console.WriteLine("DISINFECTION_WIRING: PASS " + hawcore
                + "; EndDisinfection calls whitelisted (Release + diagnostics only), BeginDisinfection whitelisted, "
                + "the two installed slots still bound to PlayerAgent.GiveDisinfection, CaptureHealth still asks the guard "
                + "and CompleteHealth leaves before any Record/AddChange");
        }
        finally { _check = null; }
    }

    // ---- 1. the close: one pop, and no way to write a use ---------------------------------------------

    private static void EndDisinfectionCallsNothingButRelease(Dictionary<string, object> types)
    {
        object end = Method(types, Tracker, "EndDisinfection", 1);
        Check(end != null, "the candidate DLL ships SupplyTracker.EndDisinfection(DisinfectionScope) - the finalizer the give's scope is closed by");
        if (end == null) return;
        List<string> calls = Calls(end);
        Check(calls.Contains(Bracket + "::Release"),
            "its one production call is this give's own frame: DisinfectionBracket::Release (" + Describe(calls) + ")");
        var allowed = new List<string> { Bracket + "::Release", Tracker + "::Note", "System.Exception::get_Message" };
        Check(Only(calls, allowed),
            "and it may call nothing else - a use cannot be written here again: allowed=" + string.Join(", ", allowed)
            + "; actual=" + Describe(calls));
    }

    // ---- 2. the open: the receiver, the per-thread bracket, and the pop ---------------------------------

    private static void BeginDisinfectionReadsTheReceiverAndNothingElse(Dictionary<string, object> types)
    {
        object begin = Method(types, Tracker, "BeginDisinfection", 1);
        Check(begin != null, "the candidate DLL ships SupplyTracker.BeginDisinfection(PlayerAgent)");
        if (begin == null) return;
        List<string> calls = Calls(begin);
        Check(calls.Contains(Bracket + "::Enter"),
            "the give publishes its scope through the bracket: DisinfectionBracket::Enter (" + Describe(calls) + ")");
        var allowed = new List<string>
        {
            "GameStateManager::get_CurrentStateName",
            // The `UnityEngine.Object` null checks, the scope's own constructor and the `string` concatenation of the
            // diagnostic are the compiler's and the scope's, not a measurement: they are listed because this whitelist
            // is the give's *whole* call list, so any added call is red whether or not it was ever banned by name.
            "UnityEngine.Object::op_Equality",
            "UnityEngine.Object::op_Inequality",
            "System.String::Concat",
            "System.Exception::get_Message",
            Tracker + "/DisinfectionScope::.ctor",
            Tracker + "::get_Brackets",
            Bracket + "::Enter",
            Bracket + "::Release",
            Tracker + "::Note",
            "Player.PlayerAgent::get_Owner",
            "SNetwork.SNet_Player::get_Lookup",
        };
        Check(Only(calls, allowed),
            "and nothing is measured around the give: no plan, no infection read, no record (allowed=" + string.Join(", ", allowed)
            + "; actual=" + Describe(calls) + ")");
    }

    // ---- 3. the install: the two slots, on GiveDisinfection ---------------------------------------------

    private static void TheInstalledSlotsAreTheBracket(Dictionary<string, object> types)
    {
        object prefix = Method(types, Patches, "DisinfectionPrefix", 4);
        Check(prefix != null, "the candidate DLL ships the prefix the give bracket is installed with");
        if (prefix != null)
        {
            List<string> calls = Calls(prefix);
            var allowed = new List<string> { Tracker + "::NoteExcludedGive", Tracker + "::NoteDiagnostic", Tracker + "::BeginDisinfection" };
            Check(calls.Contains(Tracker + "::BeginDisinfection") && Only(calls, allowed),
                "the prefix counts the give as an excluded pack and opens the scope - and does nothing else (actual=" + Describe(calls) + ")");
        }

        object finalizer = Method(types, Patches, "DisinfectionFinalizer", 2);
        Check(finalizer != null, "and the finalizer it is closed with");
        if (finalizer != null)
        {
            List<string> calls = Calls(finalizer);
            var allowed = new List<string> { Tracker + "::EndDisinfection", Tracker + "::NoteDiagnostic" };
            Check(calls.Contains(Tracker + "::EndDisinfection") && Only(calls, allowed),
                "the finalizer closes exactly that scope and does nothing else (actual=" + Describe(calls) + ")");
        }

        object install = Method(types, Patches, "Install", 1);
        Check(install != null, "the installer is still the one place these two slots are bound");
        if (install == null) return;
        List<string> strings = Strings(install);
        Check(strings.Contains("PlayerAgent.GiveDisinfection") && strings.Contains("DisinfectionPrefix")
              && strings.Contains("DisinfectionFinalizer"),
            "and it binds them to `PlayerAgent.GiveDisinfection` by name, so the bracket is not installed on some other call "
            + "(actual=" + Describe(strings) + ")");
    }

    // ---- 4. the medical side: the guard, before anything can record -------------------------------------

    private static void TheHealerIsStillGuarded(Dictionary<string, object> types)
    {
        object capture = Method(types, Tracker, "CaptureHealth", 2);
        Check(capture != null, "the candidate DLL ships CaptureHealth, the heal's before-read");
        if (capture == null) return;
        Check(Calls(capture).Contains(Tracker + "::IsDisinfectionGive"),
            "it still asks the give's guard before it measures a heal (actual=" + Describe(Calls(capture)) + ")");

        object complete = Method(types, Tracker, "CompleteHealth", 2);
        Check(complete != null, "and CompleteHealth, the write");
        if (complete == null) return;
        List<object> instructions = Instructions(complete);
        int guardAt = -1;
        for (int index = 0; index < instructions.Count; index++)
        {
            object instruction = instructions[index];
            if (OpCode(instruction) != "ldfld") continue;
            string field = Operand(instruction);
            if (field != null && field.EndsWith("::Disinfection", StringComparison.Ordinal)) { guardAt = index; break; }
        }
        Check(guardAt >= 0,
            "the change still carries the `Disinfection` mark the guard reads (no such field read in the shipped body: the "
            + "guard was removed)");
        if (guardAt < 0) return;

        var counters = new HashSet<string>(StringComparer.Ordinal)
        {
            Tracker + "::Record", "HawChow.GTFOCombatPanel.SupplyUse::AddChange",
            "HawChow.GTFOCombatPanel.ImpactCounters::RecordSupply",
        };
        bool recordsBeforeTheGuard = false;
        string firstRecord = null;
        for (int index = 0; index < guardAt; index++)
        {
            string target = CounterAt(instructions, index, counters);
            if (target == null) continue;
            recordsBeforeTheGuard = true;
            firstRecord = target;
        }
        Check(!recordsBeforeTheGuard,
            "and no use can be recorded before that read: a heal arriving inside a give is returned before any "
            + "Record/AddChange is reachable" + (firstRecord != null ? " (found " + firstRecord + " before the guard)" : string.Empty));
        // The guard has to LEAVE the method, not merely read the mark. The C# compiler merges the `return;` of a block
        // inside `try` into one `leave`/`ret` epilogue, so what can be asserted is the branch: the guard's false path
        // jumps past the block, the block itself carries an unconditional transfer out, and the recording code sits on
        // the path where the mark was false only.
        int branchAt = -1;
        for (int index = guardAt + 1; index < instructions.Count && index <= guardAt + 3; index++)
        {
            string op = OpCode(instructions[index]);
            if (op == "brfalse" || op == "brfalse.s" || op == "brtrue" || op == "brtrue.s") { branchAt = index; break; }
        }
        Check(branchAt > guardAt,
            "the `Disinfection` mark is read as a branch, which is what makes the guard a guard (opcodes after the read: "
            + OpCodesAfter(instructions, guardAt) + ")");
        if (branchAt < 0) return;

        int branchTo = IndexOf(instructions, Get(instructions[branchAt], "Operand"));
        int leaveAt = -1;
        for (int index = branchAt + 1; index < instructions.Count && (branchTo < 0 || index < branchTo); index++)
        {
            string op = OpCode(instructions[index]);
            if (op == "leave" || op == "leave.s" || op == "br" || op == "br.s" || op == "ret") { leaveAt = index; break; }
        }
        Check(leaveAt > branchAt,
            "and its block leaves the method instead of falling through: a heal marked as the give's own must not reach "
            + "the code that records it (branch at index " + branchAt + ", target " + branchTo + ", opcodes in the block: "
            + OpCodesAfter(instructions, branchAt) + ")");

        int firstCounter = -1;
        string counter = null;
        for (int index = branchAt + 1; index < instructions.Count; index++)
        {
            string target = CounterAt(instructions, index, counters);
            if (target == null) continue;
            firstCounter = index;
            counter = target;
            break;
        }
        Check(firstCounter < 0 || (branchTo >= 0 && firstCounter >= branchTo),
            "and no use is written on the guarded path: the first Record/AddChange sits at or after the branch target, so "
            + "only a heal the guard let through can be recorded"
            + (firstCounter >= 0 ? " (first write " + counter + " at index " + firstCounter + ", branch target " + branchTo + ")" : string.Empty));
    }

    // The index of that exact instruction (branch operands are instruction references), or -1.
    private static int IndexOf(List<object> instructions, object instruction)
    {
        if (instruction == null) return -1;
        for (int index = 0; index < instructions.Count; index++)
            if (ReferenceEquals(instructions[index], instruction)) return index;
        return -1;
    }

    // The next three opcode names, for a failure message a reader can check against the body.
    private static string OpCodesAfter(List<object> instructions, int index)
    {
        var names = new List<string>(4);
        for (int at = index + 1; at < instructions.Count && at <= index + 3; at++) names.Add(OpCode(instructions[at]));
        return names.Count == 0 ? "none" : string.Join(" ", names);
    }

    // The counter call at this instruction, or null when the instruction is not one.
    private static string CounterAt(List<object> instructions, int index, HashSet<string> counters)
    {
        string op = OpCode(instructions[index]);
        if (op != "call" && op != "callvirt") return null;
        string target = Operand(instructions[index]);
        return target != null && counters.Contains(target) ? target : null;
    }

    // ---- Cecil, by reflection: the profile ships the reader, the test does not reference it ---------------

    private static object ReadModule(string cecilPath, string assemblyPath)
    {
        Assembly cecil = Assembly.LoadFrom(cecilPath);
        Type definition = cecil.GetType("Mono.Cecil.AssemblyDefinition", true);
        MethodInfo read = definition.GetMethod("ReadAssembly", new[] { typeof(string) });
        if (read == null) throw new InvalidOperationException("Mono.Cecil.AssemblyDefinition.ReadAssembly(string) is missing");
        object image = read.Invoke(null, new object[] { assemblyPath });
        return Get(image, "MainModule");
    }

    private static void Collect(object scope, Dictionary<string, object> types)
    {
        foreach (object type in Items(Get(scope, "Types")))
        {
            string name = (string)Get(type, "FullName");
            if (!string.IsNullOrEmpty(name)) types[name] = type;
            Collect(type, types);
        }
        foreach (object nested in Items(Get(scope, "NestedTypes")))
        {
            string name = (string)Get(nested, "FullName");
            if (!string.IsNullOrEmpty(name)) types[name] = nested;
            Collect(nested, types);
        }
    }

    // The method of that name with that many parameters; when the build has only one method of that name with another
    // arity, THAT one is returned instead. A build whose close takes a different shape is then judged on what it really
    // calls (the whitelist below reports the sample the old shape wrote) rather than on a bare "not found".
    private static object Method(Dictionary<string, object> types, string typeName, string methodName, int parameters)
    {
        if (!types.TryGetValue(typeName, out object type)) return null;
        object other = null;
        foreach (object method in Items(Get(type, "Methods")))
        {
            if ((string)Get(method, "Name") != methodName) continue;
            if (Items(Get(method, "Parameters")).Count == parameters) return method;
            if (other == null) other = method;
        }
        return other;
    }

    private static List<object> Instructions(object method)
    {
        object body = Get(method, "Body");
        var instructions = new List<object>(64);
        if (body == null) return instructions;
        foreach (object instruction in Items(Get(body, "Instructions"))) instructions.Add(instruction);
        return instructions;
    }

    // Every call this body makes, as `DeclaringType::Name`.
    private static List<string> Calls(object method)
    {
        var calls = new List<string>(8);
        foreach (object instruction in Instructions(method))
        {
            string op = OpCode(instruction);
            if (op != "call" && op != "callvirt" && op != "newobj") continue;
            string target = Operand(instruction);
            if (target != null) calls.Add(target);
        }
        return calls;
    }

    // The `ldstr` constants this body loads.
    private static List<string> Strings(object method)
    {
        var strings = new List<string>(4);
        foreach (object instruction in Instructions(method))
        {
            if (OpCode(instruction) != "ldstr") continue;
            object operand = Get(instruction, "Operand");
            if (operand is string text && !strings.Contains(text)) strings.Add(text);
        }
        return strings;
    }

    private static string OpCode(object instruction)
    {
        object code = Get(instruction, "OpCode");
        return code == null ? string.Empty : (string)Get(code, "Name");
    }

    // `DeclaringType::Name` for a member reference, the bare string for `ldstr`.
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
    private static bool Only(List<string> actual, List<string> allowed)
    {
        foreach (string call in actual)
            if (!allowed.Contains(call)) return false;
        return true;
    }

    private static string Describe(List<string> values) => values.Count == 0 ? "no calls" : string.Join(" + ", values);

    // Cecil's older builds declare some of these members twice along a hierarchy (`new` beside the inherited one), and
    // `Type.GetProperty(name)` throws on that. The first readable, non-indexed property of that name is the one asked
    // for here - the caller only ever passes a plain name.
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

    private static void Check(bool condition, string message)
    {
        Action<bool, string> check = _check;
        if (check == null) throw new InvalidOperationException("no check sink");
        check(condition, message);
    }
}
