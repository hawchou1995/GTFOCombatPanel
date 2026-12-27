using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.Json;
using System.Threading;

namespace HawChow.GTFOCombatPanel;

// Task 2: the optional HawCore tie-in. CombatPanel never references HawCore at compile time: at load it
// probes for a loaded HawCore plugin, registers its public parameters and its event topic, and on any
// refusal or absence it logs one degradation line and keeps running on the existing v8 path.
public enum HawCoreLinkState
{
    Absent,
    Attached,
    Degraded
}

// What a received byte run is at the first routing decision. V8 frames keep the existing SquadPackets
// path byte for byte; HawCore-namespaced JSON envelopes belong to HawCore and are never parsed as v8;
// unknown or malformed HawCore traffic is skipped; anything else stays the game's.
public enum HawFrameRoute
{
    Foreign,
    V8,
    HawCore,
    UnknownHawCore
}

public interface IHawCoreLink
{
    string Version { get; }

    bool RegisterParam(string key, object value);

    bool TryGetParam(string key, out object value);

    void Subscribe(string topic, Action<object> handler);

    bool AcceptFrame(byte[] frame);
}

public sealed class HawCoreLink
{
    public const string ParamVersionKey = "combatpanel.version";
    public const string ParamProtocolKey = "combatpanel.protocol";
    public const string EventTopicV8 = "combatpanel.v8";
    public const string HawCorePluginGuid = "HawChow.HawCore";
    public const string HawCoreNamespace = "hawcore";
    public const string CombatPanelNamespace = "combatpanel";
    public const int HawEnvelopeVersion = 1;
    private const string HawCorePluginType = "HawCore.HawCorePlugin";

    private static int _v8EventLogged;
    private static int _unknownHawLogged;
    private static HawCoreLink active;

    private readonly Action<string> log;

    private HawCoreLink(HawCoreLinkState state, IHawCoreLink core, Action<string> log)
    {
        State = state;
        Core = core;
        this.log = log;
    }

    // The link created by the most recent Attach call (null before Load reaches Attach). Kept here so
    // the receive path can route without depending on the Plugin type.
    public static HawCoreLink Active => active;

    public static bool ConsumeActiveFrame(byte[] buffer, int length)
    {
        var link = active;
        if (link != null)
        {
            return link.ConsumeHawCoreFrame(buffer, length);
        }

        var route = Classify(buffer, length);
        return route == HawFrameRoute.HawCore || route == HawFrameRoute.UnknownHawCore;
    }

    public HawCoreLinkState State { get; }

    public IHawCoreLink Core { get; }

    internal object Consumer => (Core as ReflectionHawCoreLink)?.Service;
    public bool Attached => State == HawCoreLinkState.Attached && Core != null;

    private static HawCoreLink Publish(HawCoreLink link)
    {
        active = link;
        return link;
    }

    // Probes for HawCore and, when present, registers CombatPanel's public parameters and event topic.
    // Never throws: absence or refusal is a logged degradation to the existing v8 path.
    public static HawCoreLink Attach(Func<IHawCoreLink> discover, string modVersion, int protocolVersion, Action<string> log)
    {
        IHawCoreLink core;
        try
        {
            core = discover != null ? discover() : null;
        }
        catch (Exception error)
        {
            log?.Invoke($"[HawCore] probe failed ({error.Message}); CombatPanel runs on its existing v8 path.");
            return Publish(new HawCoreLink(HawCoreLinkState.Degraded, null, log));
        }

        if (core == null)
        {
            log?.Invoke("[HawCore] HawCore is not installed; CombatPanel runs on its existing v8 path.");
            return Publish(new HawCoreLink(HawCoreLinkState.Absent, null, log));
        }

        try
        {
            if (!core.RegisterParam(ParamVersionKey, modVersion ?? string.Empty) || !core.RegisterParam(ParamProtocolKey, protocolVersion))
            {
                log?.Invoke($"[HawCore] HawCore {core.Version} refused CombatPanel parameter registration; CombatPanel degrades to its existing v8 path.");
                return Publish(new HawCoreLink(HawCoreLinkState.Degraded, null, log));
            }

            core.Subscribe(EventTopicV8, payload =>
            {
                if (Interlocked.Exchange(ref _v8EventLogged, 1) == 0)
                {
                    log?.Invoke($"[HawCore] event {EventTopicV8} received through HawCore {core.Version}; v8 routing is unchanged.");
                }
            });
            log?.Invoke($"[HawCore] attached HawCore {core.Version}; registered {ParamVersionKey}={modVersion}, {ParamProtocolKey}={protocolVersion}, topic={EventTopicV8}.");
            return Publish(new HawCoreLink(HawCoreLinkState.Attached, core, log));
        }
        catch (Exception error)
        {
            log?.Invoke($"[HawCore] attaching HawCore {core.Version} failed ({error.Message}); CombatPanel degrades to its existing v8 path.");
            return Publish(new HawCoreLink(HawCoreLinkState.Degraded, null, log));
        }
    }

    // Classifies a raw received byte run without mutating it and without touching the v8 decoder.
    public static HawFrameRoute Classify(byte[] buffer, int length)
    {
        if (buffer == null || length < 1 || buffer.Length < length)
        {
            return HawFrameRoute.Foreign;
        }

        // The v8 envelope: key 0xFFFE little-endian then the "CMPL" magic (see SquadPackets).
        if (length >= 6 && buffer[0] == 0xFE && buffer[1] == 0xFF
            && buffer[2] == (byte)'C' && buffer[3] == (byte)'M' && buffer[4] == (byte)'P' && buffer[5] == (byte)'L')
        {
            return HawFrameRoute.V8;
        }

        int start = 0;
        while (start < length && (buffer[start] == (byte)' ' || buffer[start] == (byte)'\t' || buffer[start] == (byte)'\r' || buffer[start] == (byte)'\n'))
        {
            start++;
        }

        if (start >= length || buffer[start] != (byte)'{')
        {
            return HawFrameRoute.Foreign;
        }

        try
        {
            var json = new byte[length - start];
            Buffer.BlockCopy(buffer, start, json, 0, json.Length);
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("haw", out var haw)
                || haw.ValueKind != JsonValueKind.Number
                || !haw.TryGetInt32(out var hawVersion))
            {
                return HawFrameRoute.Foreign;
            }

            if (hawVersion != HawEnvelopeVersion
                || !document.RootElement.TryGetProperty("ns", out var ns)
                || ns.ValueKind != JsonValueKind.String)
            {
                return HawFrameRoute.UnknownHawCore;
            }

            var value = ns.GetString();
            return string.Equals(value, HawCoreNamespace, StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, CombatPanelNamespace, StringComparison.OrdinalIgnoreCase)
                ? HawFrameRoute.HawCore
                : HawFrameRoute.UnknownHawCore;
        }
        catch (JsonException)
        {
            return HawFrameRoute.Foreign;
        }
    }

    // Receive-path hook: true means the run was consumed here (a HawCore-namespaced frame, known or
    // unknown); false means it is not HawCore's and the caller keeps its existing handling. A bad or
    // unknown HawCore frame is swallowed and never reaches the v8 parser or the game.
    public bool ConsumeHawCoreFrame(byte[] buffer, int length)
    {
        var route = Classify(buffer, length);
        if (route == HawFrameRoute.Foreign || route == HawFrameRoute.V8)
        {
            return false;
        }

        if (route == HawFrameRoute.UnknownHawCore)
        {
            if (Interlocked.Exchange(ref _unknownHawLogged, 1) == 0)
            {
                log?.Invoke("[HawCore] unknown HawCore frame skipped; v8 traffic is unaffected.");
            }
            return true;
        }

        if (Attached)
        {
            var frame = new byte[length];
            Buffer.BlockCopy(buffer, 0, frame, 0, length);
            try
            {
                Core.AcceptFrame(frame);
            }
            catch (Exception error)
            {
                if (Interlocked.Exchange(ref _unknownHawLogged, 1) == 0)
                {
                    log?.Invoke($"[HawCore] HawCore frame could not be accepted ({error.Message}); it was skipped and v8 traffic is unaffected.");
                }
            }
        }
        return true;
    }

    // Finds a loaded HawCore plugin among the process assemblies through its public entry properties
    // (HawCorePlugin.Current / .Service). Returns null when HawCore is not loaded.
    public static IHawCoreLink Discover() => Discover(AppDomain.CurrentDomain.GetAssemblies());
    // 1.19.98: the same reflected Consumer, for the optional host kill bridge.
    internal static object DiscoverConsumer() => (Discover() as ReflectionHawCoreLink)?.Service;

    public static IHawCoreLink Discover(IEnumerable<Assembly> assemblies)
    {
        if (assemblies == null)
        {
            return null;
        }

        foreach (var assembly in assemblies)
        {
            Type pluginType;
            try
            {
                pluginType = assembly.GetType(HawCorePluginType, false);
            }
            catch
            {
                continue;
            }
            if (pluginType == null)
            {
                continue;
            }

            var current = pluginType.GetProperty("Current", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
            if (current == null)
            {
                continue;
            }

            var service = pluginType.GetProperty("Consumer", BindingFlags.Public | BindingFlags.Instance)?.GetValue(current);
            if (service != null)
            {
                return new ReflectionHawCoreLink(service);
            }
        }
        return null;
    }
}

internal sealed class ReflectionHawCoreLink : IHawCoreLink
{
    internal object Service => service;
    private readonly object service;

    internal ReflectionHawCoreLink(object service)
    {
        this.service = service;
    }

    public string Version
    {
        get
        {
            var version = service.GetType().GetProperty("Version")?.GetValue(service);
            if (version == null)
            {
                return "unknown";
            }
            var type = version.GetType();
            var major = type.GetProperty("Major")?.GetValue(version);
            var minor = type.GetProperty("Minor")?.GetValue(version);
            return major != null && minor != null ? $"{major}.{minor}" : version.ToString();
        }
    }

    public bool RegisterParam(string key, object value)
    {
        var method = service.GetType().GetMethod("RegisterParam", new[] { typeof(string), typeof(object) });
        return method != null && method.Invoke(service, new[] { key, value }) is bool accepted && accepted;
    }

    public bool TryGetParam(string key, out object value)
    {
        var method = service.GetType().GetMethod("TryGetParam", new[] { typeof(string), typeof(object).MakeByRefType() });
        var arguments = new object[] { key, null };
        var found = method != null && method.Invoke(service, arguments) is bool accepted && accepted;
        value = found ? arguments[1] : null;
        return found;
    }

    public void Subscribe(string topic, Action<object> handler)
    {
        var subscribe = service.GetType().GetMethod("SubscribeEvent", new[] { typeof(string), typeof(Action<object>) });
        if (subscribe == null)
        {
            throw new InvalidOperationException("HawCore consumer API exposes no event subscription.");
        }
        subscribe.Invoke(service, new object[] { topic, handler });
    }

    public bool AcceptFrame(byte[] frame)
    {
        var assembly = service.GetType().Assembly;
        var envelopeType = assembly.GetType("HawCore.MessageEnvelope", false);
        var decode = envelopeType?.GetMethod("Decode", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(byte[]) }, null);
        var accept = service.GetType().GetMethod("AcceptEnvelope");
        if (decode == null || accept == null)
        {
            return false;
        }
        var envelope = decode.Invoke(null, new object[] { frame });
        return envelope != null && accept.Invoke(service, new object[] { envelope, true, false }) is bool ok && ok;
    }
}
