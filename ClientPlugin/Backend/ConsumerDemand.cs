using System;
using System.Collections.Generic;
using System.Linq;

namespace ClientPlugin.Contracts;

[Flags]
public enum OwnedProducts : uint
{
    None = 0, Velocity = 1, LinearDepth = 2, HiZ = 4, HistoryColor = 8,
    HistoryDepth = 16, ReactiveMask = 32, LitMips = 64,
    Legacy = Velocity | LinearDepth | HiZ | HistoryColor | HistoryDepth | ReactiveMask,
    All = Legacy | LitMips
}

// Device-free model shared by both hosts. Snapshots contain values, never live collections.
public sealed class ConsumerDemandRegistry
{
    readonly object gate = new();
    readonly Dictionary<string, Tuple<string, OwnedProducts>> owners = new(StringComparer.OrdinalIgnoreCase);
    string[] legacy = Array.Empty<string>();
    IReadOnlyList<string> cachedHolds;
    OwnedProducts cachedMask;
    public static OwnedProducts Product(string name)
    {
        switch ((name ?? "").ToLowerInvariant())
        {
            case "velocity": return OwnedProducts.Velocity;
            case "lineardepth": return OwnedProducts.LinearDepth;
            case "hiz": return OwnedProducts.HiZ;
            case "historycolor": return OwnedProducts.HistoryColor;
            case "historydepth": return OwnedProducts.HistoryDepth;
            case "reactivemask": return OwnedProducts.ReactiveMask;
            case "litmips": return OwnedProducts.LitMips;
            default: return OwnedProducts.None;
        }
    }
    public static OwnedProducts Expand(OwnedProducts products) =>
        (products & (OwnedProducts.HiZ | OwnedProducts.HistoryDepth)) != 0 ? products | OwnedProducts.LinearDepth : products;
    public void Set(string owner, string assembly, string[] names)
    {
        if (string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(assembly) || names == null)
            throw new ArgumentException("Consumer demand requires an owner, calling assembly and catalog names (empty means idle).");
        var mask = OwnedProducts.None;
        foreach (var name in names) mask |= Product(name);
        lock (gate)
        {
            if (owners.TryGetValue(owner, out var old) && old.Item1 != assembly)
                throw new InvalidOperationException("Consumer demand owner belongs to another plugin: " + owner);
            owners[owner] = Tuple.Create(assembly, Expand(mask));
            cachedHolds = null;
        }
    }
    public void Release(string owner, string assembly)
    {
        lock (gate)
            if (owners.TryGetValue(owner ?? "", out var old) && old.Item1 == assembly)
            {
                owners.Remove(owner);
                cachedHolds = null;
            }
    }
    public void SetLegacyAssemblies(IEnumerable<string> assemblies)
    {
        lock (gate)
        {
            legacy = assemblies.Distinct(StringComparer.Ordinal).OrderBy(s => s, StringComparer.Ordinal).ToArray();
            cachedHolds = null;
        }
    }
    public OwnedProducts Capture(out IReadOnlyList<string> holds)
    {
        lock (gate)
        {
            if (cachedHolds != null)
            {
                holds = cachedHolds;
                return cachedMask;
            }
            var aware = new HashSet<string>(owners.Values.Select(v => v.Item1), StringComparer.Ordinal);
            cachedHolds = Array.AsReadOnly(legacy.Where(a => !aware.Contains(a)).ToArray());
            holds = cachedHolds;
            var mask = holds.Count == 0 ? OwnedProducts.None : OwnedProducts.Legacy;
            foreach (var value in owners.Values) mask |= value.Item2;
            return cachedMask = Expand(mask);
        }
    }
}
