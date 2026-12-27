using System;
using System.Collections.Generic;
using System.Linq;
using HawChow.GTFOCombatPanel;

internal static class Release11994Scenarios
{
    private const ulong Host = 0x81, Guest = 0x82, Other = 0x83;
    private static SquadPeer[] Roster(ulong master) => new[] {
        new SquadPeer(Host,0,false,false,master==Host), new SquadPeer(Guest,1,true,false,false),
        new SquadPeer(Other,2,false,false,master==Other) };
    private static SquadExchange Open()
    {
        var ex=new SquadExchange(); ex.Configure(Guest,1,2,3,4); ex.SetRoster(Roster(Host),false);
        ex.OnHello(Host,1,1f,out _); ex.OnHello(Other,1,1f,out _); return ex;
    }
    private static SyncSnapshot Snap(ulong owner,uint total,uint ammo) => new SyncSnapshot { Owner=owner,SelfSupplyUses=total,SelfAmmoUses=ammo };
    private static SyncProtocol.SupplyKinds Kinds(ulong owner,uint total,uint ammo,uint med) => new SyncProtocol.SupplyKinds {
        Owner=owner,Total=total,Ammo=ammo,Tool=total-ammo-med,Medical=med };
    private static ImpactCounters Project(SquadExchange ex, CombatPlayer own, ulong owner=Guest)
        => ex.Project(new[] { own },Guest,false).Single(r=>r.Lookup==owner).Impact;
    internal static void RunInto(Action<bool,string> check)
    {
        var ex=Open(); var own=new CombatPlayer(Guest); own.Impact.CreditSelfSupply(SupplyPackKind.Ammo);
        var snap=Snap(Guest,3,1); var kinds=Kinds(Guest,3,1,2);
        check(ex.OnSnapshot(Host,1,snap,2f).Accepted,"1.19.94 host own-row snapshot received");
        check(ex.OnSupplyKinds(Host,1,kinds,2f).Accepted,"1.19.94 paired positive host split about own row accepted as separate observation");
        var row=Project(ex,own);
        check(row.HostMedicalObservedLowerBound==2 && row.SelfSupplyUses==1 && row.SelfAmmoUses==1 && row.SelfMedicalUses==0 && !row.SelfMedicalComplete
            && own.Impact.HostMedicalObservedLowerBound==0,"host witness leaves the stored and projected owned supply counts untouched");
        check(CombatStrings.SupplyCellWithHostObservation("100%",1,1,0,0,true,false,row.HostMedicalObservedLowerBound).EndsWith("/ 1 / 0 / 2"),
            "host's separate positive medical report is visible despite the owned pair containing only ammo");
        check(ex.OnSupplyKinds(Host,1,kinds,2.1f).Accepted && Project(ex,own).HostMedicalObservedLowerBound==2,"duplicate host report is idempotent");
        check(ex.OnMedicalReceipt(Host,ex.Generation,new MedicalReceipt { Giver=Host,Recipient=Guest,Count=1 },2.2f).Accepted,
            "host native receipt is still accepted");
        row=Project(ex,own);
        check(row.SelfMedicalUses==1 && row.HostMedicalObservedLowerBound==2 && row.SelfSupplyUses==2
            && CombatStrings.SupplyCellWithHostObservation("100%",2,1,0,1,true,false,2).EndsWith("/ 2"),
            "host and validated receipt witnesses overlap: max, not sum");
        check(CombatStrings.SupplyCellWithHostObservation("100%",4,1,0,3,true,false,2).EndsWith("/ 3"),"a stronger local witness wins");
        check(CombatStrings.SupplyCellWithHostObservation("100%",1,1,0,0,true,true,2).EndsWith("/ 0"),"exact local coverage is not changed by witness");
        check(CombatStrings.SupplyCellWithHostObservation("-",0,0,0,0,false,false,2).EndsWith("/ ? / ? / 2"),"no local pack data can still show host positive bound without false ammo/tool zeros");
        check(CombatStrings.SupplyCellWithHostObservation("100%",1,1,0,0,true,false,0).EndsWith("/ ?"),"host zero is not proof");
        var settlement=new SettlementRows(); var observed=own.Clone(); observed.Impact.HostMedicalObservedLowerBound=2;
        check(settlement.Update(new[]{observed},1)[0].Impact.HostMedicalObservedLowerBound==2,"settlement copies accepted witness as metadata");
        check(settlement.Update(new[]{own},1)[0].Impact.HostMedicalObservedLowerBound==0,"a subsequent row without valid witness cannot restore prior metadata");
        check(!ex.OnSupplyKinds(Other,1,kinds,2.3f).Accepted,"non-host cannot state a third-party witness");
        ex.OnSnapshot(Host,1,Snap(Other,4,2),3f);
        ex.OnSupplyKinds(Host,1,Kinds(Other,4,2,2),3f);
        ex.OnSnapshot(Other,1,Snap(Other,1,1),3.1f);
        ex.OnSupplyKinds(Other,1,Kinds(Other,1,1,0),3.1f);
        row=Project(ex,own,Other);
        check(row.SelfSupplyUses==1 && row.SelfMedicalUses==0 && row.HostMedicalObservedLowerBound==2,"third-party owner's own pair still wins but doesn't erase separate positive host evidence");
        ex.OnSupplyKinds(Host,1,Kinds(Guest,3,1,1),3.2f);
        check(Project(ex,own).HostMedicalObservedLowerBound==0,"two incompatible medical splits of same host pair are not trusted");
        ex.OnSupplyKinds(Host,1,kinds,3.3f);
        check(Project(ex,own).HostMedicalObservedLowerBound==0,"replay cannot resurrect a contradictory pair");
        ex.OnSnapshot(Host,1,Snap(Guest,4,1),3.4f);
        check(!ex.OnSupplyKinds(Host,1,kinds,3.5f).Accepted && Project(ex,own).HostMedicalObservedLowerBound==0,"mismatched host pair refused");
        ex.OnSnapshot(Host,1,snap,3.6f);
        check(!ex.OnSupplyKinds(Host,1,kinds,3.6f).Accepted && Project(ex,own).HostMedicalObservedLowerBound==0,
            "1.19.95 previously contradicted host tuple cannot revive after snapshot moves away and returns in same run");
        ex.OnSnapshot(Host,1,Snap(Guest,4,1),3.7f);
        ex.OnSupplyKinds(Host,1,Kinds(Guest,4,1,2),3.7f);
        check(Project(ex,own).HostMedicalObservedLowerBound==0,"new pair cannot repair ambiguity in the same host run without extra provenance");
        ex.SetRoster(Array.Empty<SquadPeer>(),false);
        ex.SetRoster(Roster(Host),false);
        ex.OnHello(Host,1,3.8f,out _);
        ex.OnSnapshot(Host,1,snap,3.8f);
        check(!ex.OnSupplyKinds(Host,1,kinds,3.9f).Accepted && Project(ex,own).HostMedicalObservedLowerBound==0,
            "unreadable roster followed by same host does not reset ambiguity");
        ex.OnHello(Host,2,4f,out _);
        check(Project(ex,own).HostMedicalObservedLowerBound==0,"new confirmed sender run invalidates old host observation");
        check(!ex.OnSupplyKinds(Host,1,Kinds(Guest,4,1,2),4.1f).Accepted && ex.GenerationOf(Host)==2,"stale host generation refused without rewriting handshake association");
        ex.OnSnapshot(Host,2,Snap(Guest,4,1),4.2f);
        ex.OnSupplyKinds(Host,2,Kinds(Guest,4,1,2),4.2f);
        check(Project(ex,own).HostMedicalObservedLowerBound==2,"current new host run can prove its own tuple");
        ex.SetRoster(Roster(Other),false);
        check(Project(ex,own).HostMedicalObservedLowerBound==0,"host migration removes old witness");
        check(!ex.OnSupplyKinds(Host,2,Kinds(Guest,4,1,2),4.3f).Accepted,"former host cannot assert for own seat after transfer");
        ex.OnHello(Other,3,5f,out _);
        ex.OnSnapshot(Other,3,Snap(Guest,4,1),5.1f);
        ex.OnSupplyKinds(Other,3,Kinds(Guest,4,1,2),5.1f);
        check(Project(ex,own).HostMedicalObservedLowerBound==2,"new roster host can supply valid evidence");
        ex.ResetForExpedition();
        check(Project(ex,own).HostMedicalObservedLowerBound==0,"new expedition drops current host observation");
        check(CombatStrings.SupplyCellWithHostObservation("-",0,0,0,0,false,false,0)=="-","no observation does not invent a zero");
        // The actual reentry path advances the local run but intentionally rebinds the host's old counter.
        var reentry=Open(); reentry.ObserveExpedition("session-A");
        reentry.OnSnapshot(Host,1,snap,1.1f);
        reentry.OnSupplyKinds(Host,1,kinds,1.1f);
        reentry.OnSupplyKinds(Host,1,Kinds(Guest,3,1,1),1.2f);
        check(Project(reentry,own).HostMedicalObservedLowerBound==0,"before reentry the host medical pair is contradicted");
        reentry.ResetPeers(); reentry.ResetForExpedition(); reentry.SetRoster(Roster(Host),false);
        reentry.ObserveExpedition("session-A");
        check(reentry.OnSnapshot(Host,1,snap,2f).Accepted,"existing same-GUID reentry deliberately accepts ordinary host snapshot from same sender run");
        check(!reentry.OnSupplyKinds(Host,1,kinds,2f).Accepted && Project(reentry,own).HostMedicalObservedLowerBound==0,
            "1.19.96 reentry of same GUID and host generation cannot resurrect contradicted host witness");
        reentry.OnHello(Host,2,3f,out _); reentry.OnSnapshot(Host,2,snap,3f);
        reentry.OnSupplyKinds(Host,2,kinds,3f);
        check(Project(reentry,own).HostMedicalObservedLowerBound==2,"a genuinely newer host run can report a fresh positive witness");
        reentry.ResetPeers(); reentry.ResetForExpedition(); reentry.SetRoster(Roster(Host),false);
        reentry.ObserveExpedition("session-B");
        check(reentry.OnSnapshot(Host,3,snap,4f).Accepted && reentry.OnSupplyKinds(Host,3,kinds,4f).Accepted
            && Project(reentry,own).HostMedicalObservedLowerBound==2,"different expedition GUID with new host generation accepts valid evidence");
        // The same slot bit and generation are not evidence of the same sender. Preserve exact identity.
        var cache = new SnapshotCache();
        cache.Store(Guest,1,snap,true,false,Other);
        check(!cache.StoreHostMedicalKinds(Host,Guest,1,kinds) && cache.HostMedicalLowerBound(Host,Guest,1)==0,
            "a host witness cannot borrow another sender's snapshot even when its pair and generation match");
        cache.Store(Guest,1,snap,true,false,Host);
        check(cache.StoreHostMedicalKinds(Host,Guest,1,kinds) && cache.HostMedicalLowerBound(Host,Guest,1)==2,
            "exact host sender, pair and generation are required");
        cache.Store(Guest,1,snap,true,false,Other);
        check(cache.HostMedicalLowerBound(Host,Guest,1)==0,"replacement by a different host sender invalidates evidence");
        cache.Store(Guest,1,snap,true,false,Host);
        check(cache.HostMedicalLowerBound(Host,Guest,1)==0,"the old claim cannot reattach without a new block");
        cache.StoreHostMedicalKinds(Host,Guest,1,kinds);
        check(!cache.StoreHostMedicalKinds(Host,Guest,1,Kinds(Guest,3,1,0)) && cache.HostMedicalLowerBound(Host,Guest,1)==0,
            "an actual incompatible zero witness withdraws a positive claim, never shows an exact zero");
        cache.Remove(Guest);
        cache.Store(Guest,1,snap,true,false,Host);
        check(!cache.StoreHostMedicalKinds(Host,Guest,1,kinds),"row removal/rejoin cannot erase the unresolved conflict");
        cache.Clear(true);
        cache.Store(Guest,1,snap,true,false,Host);
        check(!cache.StoreHostMedicalKinds(Host,Guest,1,kinds),"same-scope cache recovery cannot erase the conflict");
        cache.ClearHostMedicalObservations(false);
        check(!cache.StoreHostMedicalKinds(Host,Guest,1,kinds),"unconfirmed sender regression cannot clear the conflict latch");
        cache.Clear();
        check(!cache.StoreHostMedicalKinds(Host,Guest,1,kinds),"no paired snapshot means no witness");
        cache.Store(Guest,1,snap,true,false,Host);
        check(cache.StoreHostMedicalKinds(Host,Guest,1,kinds),"a clean scope starts with no contradiction");
        cache.Store(Guest,1,Snap(Guest,4,1),true,false,Host);
        check(cache.StoreHostMedicalKinds(Host,Guest,1,Kinds(Guest,4,1,3)) && cache.HostMedicalLowerBound(Host,Guest,1)==3,
            "a larger paired count remains usable when that owner has had no conflict");
        cache.Clear();
        for (ulong i=1; i<=(ulong)SnapshotCache.HostMedicalConflictLimit+1; i++)
        {
            ulong owner=1000+i; cache.Store(owner,1,Snap(owner,3,1),true,false,Host);
            cache.StoreHostMedicalKinds(Host,owner,1,Kinds(owner,3,1,2));
            cache.StoreHostMedicalKinds(Host,owner,1,Kinds(owner,3,1,1));
            cache.Remove(owner); // churn cannot silently grow/evict unresolved tombstones
        }
        cache.Store(Guest,1,snap,true,false,Host);
        check(!cache.StoreHostMedicalKinds(Host,Guest,1,kinds) && cache.HostMedicalLowerBound(Host,Guest,1)==0,
            "conflict saturation fails closed for all host observations until scope reset");
        cache.Clear();
        cache.Store(Guest,2,snap,true,false,Host);
        check(cache.StoreHostMedicalKinds(Host,Guest,2,kinds),"new verified scope resets saturation and allows new evidence");
        // The report/score consumes the old numeric counters unchanged; the extra field is evidence only.
        var counter=new ImpactCounters(); counter.CreditSelfSupply(SupplyPackKind.Ammo);
        var noWitness=ImpactScoring.Evaluate(new[]{new ImpactInput { Name="W", Counters=counter }},ImpactScoring.DefaultWeights,1.0,1.0);
        counter.HostMedicalObservedLowerBound=2;
        var report=ImpactScoring.Evaluate(new[]{new ImpactInput { Name="W", Counters=counter }},ImpactScoring.DefaultWeights,1.0,1.0);
        check(report.Entries[0].Score==noWitness.Entries[0].Score,"host medical metadata does not change scoring");
        var board=ImpactBoard.Build(report,true,true);
        using var doc=System.Text.Json.JsonDocument.Parse(ResultsLog.Build(true,new DateTime(2026,12,25),"1.19.94",board,report));
        var player=doc.RootElement.GetProperty("players")[0]; var archived=player.GetProperty("counters");
        check(archived.GetProperty("hostMedicalObservedLowerBound").GetInt64()==2 && archived.GetProperty("selfMedicalUses").GetInt64()==0
            && archived.GetProperty("selfSupplyUses").GetInt64()==1 && !archived.GetProperty("selfMedicalComplete").GetBoolean(),
            "archive records the independent witness and retains original counter semantics");
        check(player.GetProperty(CombatStrings.SupplyRowLabel).GetString().EndsWith("/ 2"),"archive renders the same confirmed integer as board");
        own.Impact.HostMedicalObservedLowerBound=2; own.Impact.Reset();
        check(own.Impact.HostMedicalObservedLowerBound==0,"counter reset clears additive metadata");
    }
}
