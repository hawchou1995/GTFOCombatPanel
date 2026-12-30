using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using HawChow.GTFOCombatPanel;

// HawCore Task 2 (CombatPanel side): the existing v8 wire format and kind 1-6 stay byte/semantic
// identical, unknown HawCore traffic never disturbs v8, and the optional HawCore link attaches,
// registers, or degrades with one log line instead of throwing.
internal static partial class Program
{
    private static void RunHawCoreTask2Scenarios()
    {
        Console.WriteLine("---- HawCore Task 2: v8 kinds 1-6, optional HawCore link and degradation ----");
        HawCoreTask2V8KindsOneToSixStayByteIdentical();
        HawCoreTask2UnknownHawCoreDoesNotAffectV8();
        HawCoreTask2MissingCoreDegrades();
        HawCoreTask2PresentCoreRegisters();
        HawCoreTask2RegistrationFailureDegrades();
        HawCoreTask2ConsumeRoutesOnlyHawCoreFrames();
        HawCoreTask2ManifestDeclaresDependency();
    }

    private static void HawCoreTask2V8KindsOneToSixStayByteIdentical()
    {
        Check(SyncProtocol.Version == 8, "v8 protocol version must stay 8");
        Check(SyncProtocol.KindHello == 1 && SyncProtocol.KindSnapshot == 2 && SyncProtocol.KindSupplyKinds == 3
            && SyncProtocol.KindMedicalReceipt == 4 && SyncProtocol.KindScanRoundEstimate == 5
            && SyncProtocol.KindPenetrationReport == 6, "v8 kinds 1-6 must stay unchanged");
        var frames = new List<KeyValuePair<SquadPacketKind, byte[]>>
        {
            new KeyValuePair<SquadPacketKind, byte[]>(SquadPacketKind.Hello, SquadPackets.Hello(0x1234UL, 7u, SyncProtocol.Version)),
            new KeyValuePair<SquadPacketKind, byte[]>(SquadPacketKind.Snapshot, SquadPackets.Snapshot(new SyncSnapshot { Owner = 0x1234UL }, 7u, SyncProtocol.Version)),
            new KeyValuePair<SquadPacketKind, byte[]>(SquadPacketKind.SupplyKinds, SquadPackets.SupplyKinds(new SyncProtocol.SupplyKinds { Owner = 0x1234UL, Total = 6, Ammo = 2, Tool = 1, Medical = 3 }, 7u, SyncProtocol.Version)),
            new KeyValuePair<SquadPacketKind, byte[]>(SquadPacketKind.MedicalReceipt, SquadPackets.MedicalReceiptPacket(new MedicalReceipt { Giver = 1UL, Recipient = 2UL, Count = 3 }, 7u, SyncProtocol.Version)),
            new KeyValuePair<SquadPacketKind, byte[]>(SquadPacketKind.ScanRoundEstimate, SquadPackets.ScanRoundEstimatePacket(new ScanRoundEstimate { Owner = 1UL, Rounds = 4, SenderRun = 7u }, 7u, SyncProtocol.Version)),
            new KeyValuePair<SquadPacketKind, byte[]>(SquadPacketKind.PenetrationReport, SquadPackets.PenetrationReportPacket(new PenetrationReport { Owner = 1UL, Hits = 12, Pellets = 9, SenderRun = 7u, Observed = 1 }, 7u, SyncProtocol.Version)),
        };
        foreach (var frame in frames)
        {
            Check(SquadPackets.Parse(frame.Value, frame.Value.Length).Kind == frame.Key, frame.Key + " baseline parse");
            Check(HawCoreLink.Classify(frame.Value, frame.Value.Length) == HawFrameRoute.V8, frame.Key + " must classify as V8");
            Check(SquadPackets.Parse(frame.Value, frame.Value.Length).Kind == frame.Key, frame.Key + " parse after classification");
        }

        var hello = frames[0].Value;
        Check(hello[0] == 0xFE && hello[1] == 0xFF && hello[2] == (byte)'C' && hello[3] == (byte)'M' && hello[4] == (byte)'P' && hello[5] == (byte)'L', "hello header key/magic unchanged");
        Check(hello[6] == 1 && hello[7] == 0 && hello[8] == 8 && hello[9] == 0 && hello[10] == 0 && hello[11] == 0, "hello kind/protocol header unchanged");
        Check(SquadPackets.Parse(hello, hello.Length).Sender == 0x1234UL, "hello sender body unchanged");

        var snapshot = SquadPackets.Parse(frames[1].Value, frames[1].Value.Length);
        Check(snapshot.Snapshot.Owner == 0x1234UL, "snapshot body unchanged");
        var kinds = SquadPackets.Parse(frames[2].Value, frames[2].Value.Length);
        Check(kinds.Kinds.Total == 6 && kinds.Kinds.Ammo == 2 && kinds.Kinds.Tool == 1 && kinds.Kinds.Medical == 3, "supply kinds body unchanged");
        var receipt = SquadPackets.Parse(frames[3].Value, frames[3].Value.Length);
        Check(receipt.Receipt.Giver == 1UL && receipt.Receipt.Recipient == 2UL && receipt.Receipt.Count == 3, "medical receipt body unchanged");
        var estimate = SquadPackets.Parse(frames[4].Value, frames[4].Value.Length);
        Check(estimate.ScanEstimate.Owner == 1UL && estimate.ScanEstimate.Rounds == 4 && estimate.ScanEstimate.SenderRun == 7u, "scan round estimate body unchanged");
        var penetration = SquadPackets.Parse(frames[5].Value, frames[5].Value.Length);
        Check(penetration.Penetration.Owner == 1UL && penetration.Penetration.Hits == 12 && penetration.Penetration.Pellets == 9
            && penetration.Penetration.SenderRun == 7u && penetration.Penetration.Observed == 1, "penetration report body unchanged");
    }

    private static void HawCoreTask2UnknownHawCoreDoesNotAffectV8()
    {
        var hello = SquadPackets.Hello(0x1234UL, 7u, SyncProtocol.Version);
        var hawFrame = Encoding.UTF8.GetBytes("{\"haw\":1,\"ns\":\"hawcore\",\"type\":\"future.unknown\",\"round\":\"r1\",\"sender\":\"peer\",\"seq\":1,\"ack\":0,\"payload\":\"\"}");
        var unknownMajor = Encoding.UTF8.GetBytes("{\"haw\":2,\"ns\":\"hawcore\",\"type\":\"x\",\"round\":\"r1\",\"sender\":\"peer\",\"seq\":1,\"ack\":0,\"payload\":\"\"}");
        var plainJson = Encoding.UTF8.GetBytes("{\"name\":\"not a hawcore frame\"}");
        Check(HawCoreLink.Classify(hawFrame, hawFrame.Length) == HawFrameRoute.HawCore, "hawcore envelope classifies as HawCore");
        Check(HawCoreLink.Classify(unknownMajor, unknownMajor.Length) == HawFrameRoute.UnknownHawCore, "unknown HawCore major is skipped as HawCore, not v8");
        Check(HawCoreLink.Classify(plainJson, plainJson.Length) == HawFrameRoute.Foreign, "json without haw stays foreign");
        Check(HawCoreLink.Classify(new byte[] { 1, 2, 3, 4, 5, 6 }, 6) == HawFrameRoute.Foreign, "unrelated bytes stay foreign");
        Check(HawCoreLink.Classify(hello, hello.Length) == HawFrameRoute.V8, "v8 route survives unknown HawCore traffic");
        var parsed = SquadPackets.Parse(hello, hello.Length);
        Check(parsed.Kind == SquadPacketKind.Hello && parsed.Sender == 0x1234UL, "v8 frame still parses unchanged after unknown HawCore traffic");
    }

    private static void HawCoreTask2MissingCoreDegrades()
    {
        var logs = new List<string>();
        var absent = HawCoreLink.Attach(() => null, "1.19.82", (int)SyncProtocol.Version, logs.Add);
        Check(absent.State == HawCoreLinkState.Absent && absent.Core == null && !absent.Attached, "missing HawCore degrades to Absent");
        Check(logs.Any(m => m.Contains("HawCore")), "missing HawCore writes a degradation log");
        var hello = SquadPackets.Hello(1UL, 1u, SyncProtocol.Version);
        Check(HawCoreLink.Classify(hello, hello.Length) == HawFrameRoute.V8, "v8 path stays available when HawCore is absent");
    }

    private static void HawCoreTask2PresentCoreRegisters()
    {
        var fake = new HawTask2FakeCore();
        var logs = new List<string>();
        var link = HawCoreLink.Attach(() => fake, "1.19.82", (int)SyncProtocol.Version, logs.Add);
        Check(link.State == HawCoreLinkState.Attached && ReferenceEquals(link.Core, fake) && link.Attached, "present HawCore attaches");
        Check(fake.Params.TryGetValue(HawCoreLink.ParamVersionKey, out var version) && (string)version == "1.19.82", "combatpanel.version registered");
        Check(fake.Params.TryGetValue(HawCoreLink.ParamProtocolKey, out var protocol) && (int)protocol == 8, "combatpanel.protocol registered");
        Check(fake.Topics.Contains(HawCoreLink.EventTopicV8), "combatpanel.v8 event topic subscribed");
        Check(logs.Any(m => m.Contains("attached HawCore")), "attach is logged");
    }

    private static void HawCoreTask2RegistrationFailureDegrades()
    {
        var logs = new List<string>();
        var link = HawCoreLink.Attach(() => new HawTask2ThrowingCore(), "1.19.82", (int)SyncProtocol.Version, logs.Add);
        Check(link.State == HawCoreLinkState.Degraded && !link.Attached, "registration failure degrades");
        Check(logs.Count > 0 && logs.Any(m => m.Contains("HawCore")), "registration failure is logged");
    }

    private static void HawCoreTask2ConsumeRoutesOnlyHawCoreFrames()
    {
        var hello = SquadPackets.Hello(1UL, 1u, SyncProtocol.Version);
        var logs = new List<string>();
        var absent = HawCoreLink.Attach(() => null, "1.19.82", (int)SyncProtocol.Version, logs.Add);
        Check(!absent.ConsumeHawCoreFrame(hello, hello.Length), "v8 frame is never consumed by the HawCore hook");
        var foreign = new byte[] { 1, 2, 3, 4, 5, 6 };
        Check(!absent.ConsumeHawCoreFrame(foreign, foreign.Length), "foreign bytes stay the game's");
        var unknown = Encoding.UTF8.GetBytes("{\"haw\":1,\"ns\":\"future.namespace\",\"type\":\"x\"}");
        Check(absent.ConsumeHawCoreFrame(unknown, unknown.Length), "unknown HawCore frame is skipped, not handed to v8 or the game");

        var fake = new HawTask2FakeCore();
        var attached = HawCoreLink.Attach(() => fake, "1.19.82", (int)SyncProtocol.Version, logs.Add);
        var hawFrame = Encoding.UTF8.GetBytes("{\"haw\":1,\"ns\":\"hawcore\",\"type\":\"x\",\"round\":\"r1\",\"sender\":\"peer\",\"seq\":1,\"ack\":0,\"payload\":\"\"}");
        Check(attached.ConsumeHawCoreFrame(hawFrame, hawFrame.Length), "known HawCore frame is consumed");
        Check(fake.Accepted.Count == 1 && fake.Accepted[0].Length == hawFrame.Length, "known HawCore frame is handed to the attached core");
        Check(attached.ConsumeHawCoreFrame(hello, hello.Length) == false, "v8 frame still bypasses HawCore when attached");
    }

    private static void HawCoreTask2ManifestDeclaresDependency()
    {
        var root = FindHawGamesRoot();
        using var haw = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "core", "HawCore", "Thunderstore", "manifest.json")));
        var hawName = haw.RootElement.GetProperty("name").GetString();
        var hawVersion = haw.RootElement.GetProperty("version_number").GetString();
        Check(hawName == "HawCore" && !string.IsNullOrEmpty(hawVersion), "HawCore manifest name/version");
        var hawDeps = haw.RootElement.GetProperty("dependencies").EnumerateArray().Select(e => e.GetString()).ToList();
        Check(hawDeps.Count == 2 && hawDeps.Contains("BepInEx-BepInExPack_GTFO-3.2.4") && hawDeps.Contains("GTFOModding-GTFO_API-0.6.1"), "current HawCore depends only on BepInEx and GTFO API, not ForgeCore");
        using var panel = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "panel", "Thunderstore", "manifest.json")));
        var panelDeps = panel.RootElement.GetProperty("dependencies").EnumerateArray().Select(e => e.GetString()).ToList();
        Check(panelDeps.Contains("BepInEx-BepInExPack_GTFO-3.2.4"), "CombatPanel keeps the BepInEx dependency");
        Check(File.ReadAllText(Path.Combine(root, "panel", "Plugin.cs")).Contains("[BepInDependency(HawCoreLink.HawCorePluginGuid, \">=1.3.24\")]"),
            "CombatPanel declares the >=1.3.24 BepInDependency on HawCore");
        // CombatPanel 声明的最低 HawCore 依赖：1.19.99 起编译期依赖核心统计类型，1.19.100 起联机补给计数需要
        // HawCore 1.3.20，1.19.101 起医疗零显示需要 HawCore 1.3.24；发布下限为 1.3.24，且当前候选核心必须满足该下限。
        const string lowerBound = "1.3.24";
        var dep = panelDeps.FirstOrDefault(d => d.StartsWith("HawChow-HawCore-", StringComparison.Ordinal));
        Check(dep != null, "CombatPanel declares a HawCore dependency");
        var depVersion = dep.Substring("HawChow-HawCore-".Length);
        Check(SemanticGte(depVersion, lowerBound),
            "CombatPanel HawCore dependency " + depVersion + " must be at least the release lower bound " + lowerBound);
        Check(SemanticGte(hawVersion, depVersion),
            "current HawCore " + hawVersion + " must satisfy the declared dependency " + depVersion);
        Check(!IsHawCoreDepSatisfied("WrongTeam-HawCore-1.3.17", hawVersion, lowerBound), "a dependency from the wrong team must be rejected");
        Check(!IsHawCoreDepSatisfied("HawChow-HawCore-1.3.19", hawVersion, lowerBound), "a dependency below the release lower bound must be rejected");
        Check(!IsHawCoreDepSatisfied("HawChow-HawCore-2.0.0", hawVersion, lowerBound), "a dependency above the current version must be rejected");
    }

    private static bool IsHawCoreDepSatisfied(string dep, string currentVersion, string lowerBound)
    {
        if (!dep.StartsWith("HawChow-HawCore-", StringComparison.Ordinal)) return false;
        var depVersion = dep.Substring("HawChow-HawCore-".Length);
        return SemanticGte(depVersion, lowerBound) && SemanticGte(currentVersion, depVersion);
    }

    private static bool SemanticGte(string a, string b)
    {
        var pa = a.Split('.');
        var pb = b.Split('.');
        var len = Math.Min(pa.Length, pb.Length);
        for (var i = 0; i < len; i++)
        {
            var na = int.Parse(pa[i]);
            var nb = int.Parse(pb[i]);
            if (na != nb) return na > nb;
        }
        return pa.Length >= pb.Length;
    }

    private static string FindHawGamesRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (var depth = 0; depth < 10 && directory != null; depth++, directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "core", "HawCore", "Thunderstore", "manifest.json"))
                && File.Exists(Path.Combine(directory.FullName, "panel", "Thunderstore", "manifest.json")))
                return directory.FullName;
        }
        throw new Exception("Candidate root with core/HawCore and panel/Thunderstore manifests not found from " + AppContext.BaseDirectory);
    }

    private sealed class HawTask2FakeCore : IHawCoreLink
    {
        public string Version => "1.0";
        public Dictionary<string, object> Params { get; } = new Dictionary<string, object>();
        public List<string> Topics { get; } = new List<string>();
        public List<byte[]> Accepted { get; } = new List<byte[]>();

        public bool RegisterParam(string key, object value)
        {
            if (Params.ContainsKey(key)) return false;
            Params[key] = value;
            return true;
        }

        public bool TryGetParam(string key, out object value) => Params.TryGetValue(key, out value);

        public void Subscribe(string topic, Action<object> handler) => Topics.Add(topic);

        public bool AcceptFrame(byte[] frame)
        {
            Accepted.Add(frame);
            return true;
        }
    }

    private sealed class HawTask2ThrowingCore : IHawCoreLink
    {
        public string Version => "1.0";
        public bool RegisterParam(string key, object value) => throw new InvalidOperationException("registration refused");
        public bool TryGetParam(string key, out object value) { value = null; return false; }
        public void Subscribe(string topic, Action<object> handler) => throw new InvalidOperationException("registration refused");
        public bool AcceptFrame(byte[] frame) => false;
    }
}
