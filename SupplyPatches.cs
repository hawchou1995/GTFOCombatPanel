using System;
using HarmonyLib;
using Player;

namespace HawChow.GTFOCombatPanel;

[HarmonyPatch(typeof(PlayerAgent), nameof(PlayerAgent.GiveAmmoRel))]
internal static class SupplyAmmoSenderPatch
{
    [HarmonyPrefix]
    private static void Prefix(PlayerAgent __instance, PlayerAgent giverAgent, out SupplyTracker.AmmoScope __state)
        => __state = SupplyTracker.BeginAmmo(__instance, giverAgent);

    [HarmonyFinalizer]
    private static Exception Finalizer(SupplyTracker.AmmoScope __state, Exception __exception)
    {
        SupplyTracker.EndAmmo(__state, __exception);
        return __exception;
    }
}

[HarmonyPatch(typeof(PlayerBackpackManager), nameof(PlayerBackpackManager.ReceiveAmmoGive))]
internal static class SupplyAmmoReceiverPatch
{
    [HarmonyPrefix]
    private static void Prefix(pAmmoGive data, out SupplyTracker.AmmoScope __state)
        => __state = SupplyTracker.BeginAmmoPacket(data);

    [HarmonyFinalizer]
    private static Exception Finalizer(SupplyTracker.AmmoScope __state, Exception __exception)
    {
        SupplyTracker.EndAmmo(__state, __exception);
        return __exception;
    }
}

[HarmonyPatch(typeof(PlayerAmmoStorage), nameof(PlayerAmmoStorage.PickupAmmo))]
internal static class SupplyNativeAmmoPatch
{
    [HarmonyPrefix, HarmonyPriority(Priority.Last)]
    private static void Prefix(PlayerAmmoStorage __instance, AmmoType ammoType, float ammoAmount, out SupplyTracker.AmmoChange __state)
        => __state = SupplyTracker.CaptureAmmo(__instance, ammoType, ammoAmount);

    [HarmonyPostfix, HarmonyPriority(Priority.First)]
    private static void Postfix(SupplyTracker.AmmoChange __state) => SupplyTracker.CompleteAmmo(__state);
}

// 1.19.75 (revised): the heal a health pack hands out, measured in the receiver's own pool.
//
// `Dam_PlayerDamageBase.ReceiveAddHealth(pAddHealthData data)` is the write itself, and its body is the whole rule:
// it returns at once on a machine that is not the host, and on the host it decodes the packet with THIS damage
// object's `HealthMax` (`SNetwork.SFloat16.Get`), adds the value to THIS object's `Health`, clamps with
// `Mathf::Min(sum, HealthMax)` and replicates a set-health. `SupplyTracker.CaptureHealth` reads the same decode and
// refuses to sample anywhere else; `SupplyEfficiency` documents the body.
//
// This hook only reads the arguments it is already inside. It writes nothing to the game.
[HarmonyPatch(typeof(Dam_PlayerDamageBase), nameof(Dam_PlayerDamageBase.ReceiveAddHealth))]
internal static class SupplyMedicalReceiverPatch
{
    [HarmonyPrefix, HarmonyPriority(Priority.Last)]
    private static void Prefix(Dam_PlayerDamageBase __instance, pAddHealthData data, out SupplyTracker.HealthChange __state)
        => __state = SupplyTracker.CaptureHealth(__instance, data);

    [HarmonyPostfix, HarmonyPriority(Priority.First)]
    private static void Postfix(Dam_PlayerDamageBase __instance, SupplyTracker.HealthChange __state)
        => SupplyTracker.CompleteHealth(__instance, __state);
}

// The disinfection pack is NOT patched from here.
//
// `PlayerAgent.GiveDisinfection(PlayerAgent giverAgent, float amountRel)` applies its own write
// (`Dam_PlayerDamageBase.ModifyInfection(data, true, true)`, same call), so it is measured by the bracket that
// `PackApplicationPatches.Install` puts on that very call - the named-slot installer that already reports
// `disinfection=True/False` on the pack application contract. Keeping it there means one install path, one
// diagnostic line, and no second attribute patch on a method whose signature an interop update could change.
//
// `ReceiveModifyInfection` is deliberately NOT patched any more: it is the network callback (the only caller that
// passes `(data, false, true)`), and a disinfection pack this machine spends on itself or on a bot it simulates never
// reaches it. The 1.19.75 candidate hooked it and therefore could not measure exactly the local uses it was for.

// 1.19.73: the pack charge that was spent on ANOTHER machine.
//
// `PlayerBackpackManager.ReceiveAmmoSync(pAmmoStorageData)` is the one edge that tells this machine that some
// player's ammo storage (and with it `ResourcePackAmmo.BulletsInPack`, the charges left in that player's resource
// pack) changed at all. `pAmmoStorageData` names its owner (`PlayerLookup`) and carries the resource-pack channel
// beside the three ammo ones, so the receiving machine - the host, for a teammate who runs no copy of this mod -
// sees a real charge leave a real hand. That reading is the credential `MedicalPackEvidence` needs; the healing
// callback on its own is not one (see `MedicalPackEvidence` for why).
//
// Installed by name after `PatchAll`, the way the pack bracket is, so an interop drift is one diagnostic line that
// says the medical figure stays unknown instead of a plugin that fails to load. The game's own method is private; the
// shipped interop (`Modules-ASM.dll`, `Player.PlayerBackpackManager`) exposes it and takes the packet struct by value,
// exactly like the `ReceiveAmmoGive` patch above, which is the same shape this project already runs in production.
internal static class PackChargePatches
{
    internal static bool Installed { get; private set; }
    internal static string Problem { get; private set; } = "not installed";

    internal static void Install(Harmony harmony)
    {
        if (harmony == null) { Problem = "no Harmony instance"; return; }
        try
        {
            System.Reflection.MethodInfo target = AccessTools.Method(typeof(PlayerBackpackManager), "ReceiveAmmoSync");
            if (target == null) { Problem = "PlayerBackpackManager.ReceiveAmmoSync is not in this build"; }
            else
            {
                harmony.Patch(target, postfix: new HarmonyMethod(
                    AccessTools.Method(typeof(PackChargePatches), nameof(AfterAmmoSync))));
                Installed = true;
                Problem = "the ammo storage sync is observed";
            }
        }
        catch (Exception error) { Problem = "the ammo storage sync could not be patched: " + error.Message; }
        Plugin.Logger?.LogInfo("[DIAG] pack charge contract: installed=" + Installed + "; " + Problem
            + (Installed ? string.Empty : "; a health pack spent on another machine is not counted, and the medical figure stays unknown rather than becoming a guess"));
    }

    // Reads only. `SupplyTracker.ObserveResourcePack` is the production reading and has its own guard; nothing here
    // touches the game's storage.
    private static void AfterAmmoSync(pAmmoStorageData data)
    {
        try { SupplyTracker.ObserveResourcePack(data.PlayerLookup); }
        catch (Exception error) { SupplyTracker.NoteDiagnostic("pack-charge-sync", error); }
    }
}

// 1.19.20: run-edge proof that both slots of the ReceiveAddHealth hook are registered on the native heal callback.
// Called once from `SupplyTracker.VerifyAmmoToolHooks` (never on a frame): the host's independent no-medical
// negative proof is only allowed while the heal entry point it relies on is actually observed.
internal static class SupplyMedicalHookProbe
{
    internal static bool Installed()
    {
        try
        {
            System.Reflection.MethodInfo info = AccessTools.Method(typeof(Dam_PlayerDamageBase), nameof(Dam_PlayerDamageBase.ReceiveAddHealth));
            Patches patches = info != null ? Harmony.GetPatchInfo(info) : null;
            if (patches == null) return false;
            return Contains(patches.Prefixes, "Prefix") && Contains(patches.Postfixes, "Postfix");
        }
        catch (Exception) { return false; }
    }

    private static bool Contains(System.Collections.Generic.IReadOnlyList<Patch> entries, string method)
    {
        if (entries == null) return false;
        for (int index = 0; index < entries.Count; index++)
        {
            System.Reflection.MethodInfo info = entries[index]?.PatchMethod;
            if (info != null && info.DeclaringType == typeof(SupplyMedicalReceiverPatch) && info.Name == method) return true;
        }
        return false;
    }
}
