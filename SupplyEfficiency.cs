using System;

namespace HawChow.GTFOCombatPanel;

// 1.19.76: what one supply use is measured by - and what is not a supply use at all.
//
// THE HEALTH PACK. The recorded 1.19.74 Survival run (2026-12-03 17:45:54, `LogOutput.log:2728-2729`) printed
//
//   supply utilization: medical, giver="A1pha", effective=5, intended=20, uses=1, mean=25.0%
//   one pack application: gives=1, creditedReceivers=1, ..., intendedRel=0.2
//
// against a squad whose player data (`GameData_PlayerDataBlock_bin.json`) says `"health": 25.0`, and the receiver
// really gained 5 points. `pAddHealthData.health` is an `SNetwork.SFloat16` (interop `SNet_ASM.dll`:
// `float Get(float maxSize)`), i.e. a relative share decoded with a maximum size, and 1.19.41-1.19.74 decoded it
// against a hard-coded 100 - the native slot cap, not the receiver.
//
// The native application reads it against the RECEIVER, not the giver:
//
//   Dam_PlayerDamageBase.ReceiveAddHealth   RVA 0x16172F0
//     cmp byte [SNet + 0B9h], 0 ; je return            <- the host's write; no other machine executes it
//     movss xmm1, [rbx+1Ch]                            <- this damage object's HealthMax
//     call  SNetwork::SFloat16::Get (&pkt.health, xmm1) <- decoded with THAT max
//     addss xmm6, [rbx+20h]                            <- + this damage object's Health
//     call  Mathf::Min (sum, HealthMax)
//     movss [rbx+20h], xmm0 ; call Dam_SyncedDamageBase::SendSetHealth
//
// so the plan is `pkt.health.Get(receiver.HealthMax)`, then `min(health + delta, HealthMax)`. `Get(max)` is linear
// in `max` (`SFloat16` is one normalised `ushort`), which is why 1.19.75's `Get(1f) * receiver.HealthMax` produced
// the same number; the shipping decode calls `Get(receiver.HealthMax)` directly and does not assume anything about
// the two players' maxima being equal. The giver's own `GiveHealth(giverAgent, amountRel)` argument is the
// caller's relative share, NOT a decoded amount, and is never used as the denominator here.
//
// Two consequences the rules below encode, both of which the 1.19.75 candidate got wrong:
//
//   * A machine that is not the host decodes nothing: the native body above returns before the write, so a
//     before/after pair read on a client is 0 because nothing happened there, not because the pack achieved 0%.
//     Such a machine takes no sample at all (`HealMeasurable`'s `authoritative`), instead of printing a fake 0%.
//   * A heal with no readable plan (an unreadable share, a pool this machine cannot read) is no sample either.
//     Nothing here fabricates a denominator, and nothing here writes to the game.
//
// THE DISINFECTION PACK IS NOT A SUPPLY USE. `PlayerAgent.GiveDisinfection(PlayerAgent giverAgent, float
// amountRel)` - RVA 0x1304950 - builds `pInfection { amount = -amountRel, mode = Add, effect = DisinfectionPack }`
// and applies it with `Dam_PlayerDamageBase.ModifyInfection(data, true, true)` (RVA 0x1616490) in the same call,
// which adds the amount to the receiver's own `Infection` and clamps it into 0..1. Its body contains no heal:
// there is no `AddHealth`, no health packet, and no native basis for "a disinfection pack heals as it
// disinfects". So the give hands out no supply at all - it removes infection, a quantity no ammo, tool or health
// pack is measured in.
//
// 1.19.75 measured it anyway: one sample per give, the give's own `amountRel` as the plan and the receiver's
// infection drop as the delivery, written to the giver's row with `Record(scope.Giver, use, "disinfection")`. That
// put a ratio of an infection removal into the same per-use average as the packs that really carry supply, for a
// player who spent no supply when the give was spent on themselves, and it printed a 0% for a give that removed
// nothing - a supply use that never happened. 1.19.76 deletes that measurement: no plan, no delivery, no `Record`,
// so a disinfection give adds no use, no sum and no mean for anybody - the giver, the receiver, a partial removal,
// a complete one, an overflow or a give that removed nothing - and no 0% is written for it either. What stays is
// the give's own scope, and it serves one guard only: `SupplyTracker.IsDisinfectionGive` (`DisinfectionBracket`)
// tells a heal that ever arrives inside the give that it is not this application's health pack. The game's own
// effect is untouched: nothing in this release writes to the game.
public static class SupplyEfficiency
{
    // One heal's plan, in the receiver's own health units. The caller passes the number the native packet
    // produced for THIS receiver (`pkt.health.Get(receiver.HealthMax)`); `NaN` when that read is unusable, so the
    // caller measures nothing instead of dividing by an invented denominator (1.19.74's `Get(100f)` was one).
    public static double HealPlan(double decodedDelta)
        => double.IsFinite(decodedDelta) && decodedDelta > 0 ? decodedDelta : double.NaN;

    // Whether this machine may measure a heal at all. `authoritative` is the host flag the native write itself is
    // gated on: on any other machine the packet changes nothing, so a before/after pair read there is 0 for a
    // reason that has nothing to do with the pack, and no sample may be taken from it.
    public static bool HealMeasurable(bool authoritative, double plan, double before)
        => authoritative && double.IsFinite(plan) && plan > 0 && double.IsFinite(before) && before >= 0;
}
