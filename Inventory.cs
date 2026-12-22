using System.Security.Cryptography;
using SentinelCore.UI;

namespace SentinelInventory;

public sealed class Settings : SentinelPreferences
{
    public bool TrackChanges { get; set; } = true;
    public Dictionary<string, Ledger> Ledgers { get; set; } = [];
    public bool Notifications { get; set; } = true;
    public bool WarnHub { get; set; } = true;
    public bool ProtectHq { get; set; } = true;
    public bool ProtectMaterials { get; set; }
    public bool ProtectGear { get; set; }
    public int ProtectGil { get; set; } = 1000;
    public HashSet<uint> Protected { get; set; } = [];
    public HashSet<uint> Favorites { get; set; } = [];
    public HashSet<uint> Categories { get; set; } = [];
    [Newtonsoft.Json.JsonProperty(ObjectCreationHandling = Newtonsoft.Json.ObjectCreationHandling.Replace)]
    public List<Watch> Supplies { get; set; } = Watch.Defaults();
    public bool RememberStorage { get; set; } = true;
    public string LocalKey { get; set; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
    public Dictionary<string, List<Bag>> Storage { get; set; } = [];
}

public enum SupplyGroup { Item, Food, Medicine, Materia, Bait }
public sealed record Watch(uint Item, SupplyGroup Group, int Minimum)
{
    public const uint Ventures = 21072;
    public static List<Watch> Defaults() =>
    [
        new(33916, SupplyGroup.Item, 10), new(0, SupplyGroup.Food, 3),
        new(0, SupplyGroup.Medicine, 0), new(0, SupplyGroup.Materia, 0),
        new(0, SupplyGroup.Bait, 0), new(Ventures, SupplyGroup.Item, 0),
        new(21800, SupplyGroup.Item, 0), new(7569, SupplyGroup.Item, 0)
    ];
    internal string Label(Func<uint, ItemInfo> lookup) => Group switch
    {
        SupplyGroup.Food => "Food",
        SupplyGroup.Medicine => "Medicine & potions",
        SupplyGroup.Materia => "Materia",
        SupplyGroup.Bait => "Fishing bait",
        _ => lookup(Item).Name
    };
    internal bool Matches(ItemInfo item) => Group == SupplyGroup.Item ? Item == item.Id : Group == item.Group;
}

public enum Area { Inventory, Armoury, Equipped, Saddlebag, Premium, Retainer, RetainerGear, RetainerCrystals, Crystals, Currency }
public enum Quality { NQ, HQ, Collectable }
[Flags]
public enum Detail { None = 0, Relic = 1, Glamour = 2, Melding = 4, Bonded = 8, Customized = 16 }
public readonly record struct Stack(uint Item, int Quantity, Quality Quality = Quality.NQ, Detail Detail = Detail.None, uint Glamour = 0);
public sealed record Bag(Area Area, int Page, int Owner, DateTime SeenUtc, Stack[] Items)
{
    internal bool Remote => Area is Area.Saddlebag or Area.Premium or Area.Retainer or Area.RetainerGear or Area.RetainerCrystals;
    internal bool Equipped => Area is Area.Equipped or Area.RetainerGear;
    internal bool Carried => Area is Area.Inventory or Area.Crystals or Area.Currency;
    internal string Label => Area switch
    {
        Area.Inventory => $"Inventory {Page}",
        Area.Saddlebag => $"Saddlebag {Page}",
        Area.Premium => $"Premium saddlebag {Page}",
        Area.Retainer => $"Retainer {Owner} · bag {Page}",
        Area.RetainerGear => $"Retainer {Owner} · equipped",
        Area.RetainerCrystals => $"Retainer {Owner} · crystals",
        Area.Armoury => "Armoury Chest · " + (Page switch
        {
            3200 => "off hand", 3201 => "head", 3202 => "body", 3203 => "hands", 3205 => "legs",
            3206 => "feet", 3207 => "ears", 3208 => "neck", 3209 => "wrists", 3300 => "rings",
            3400 => "soul crystals", 3500 => "main hand", _ => $"slot {Page}"
        }),
        _ => Area.ToString()
    };
    internal bool SameLocation(Bag other) => Area == other.Area && Page == other.Page && Owner == other.Owner;
}

internal sealed record ItemInfo(uint Id, string Name, uint Category = 0, string CategoryName = "Unknown",
    int Gil = 0, int Rarity = 0, bool Tradable = false, bool Market = false, bool Desynth = false,
    bool Delivery = false, bool Restricted = false, bool Material = false, bool Progression = false,
    uint Slot = 0, uint Jobs = 0, uint Level = 0, SupplyGroup Group = SupplyGroup.Item,
    uint UnlockAction = 0, uint UnlockId = 0, Area SupplyArea = Area.Inventory, int MaxStack=1)
{
    public bool Gear => Slot != 0;
    public bool Known => Category != 0;
    public static ItemInfo Missing(uint id) => new(id, $"Item #{id}");
}

[Flags]
internal enum Finding
{
    All = 0, Vendor = 1, Desynth = 2, Company = 4, Collectible = 8, Market = 16,
    Protected = 32, Duplicates = 64, Material = 128, Outleveled = 256, Valuable = 512, Favorite = 1024,
    Review = 2048
}

internal sealed record Location(string Name, long Quantity, DateTime SeenUtc, bool Cached, int Stacks=1);
internal sealed record Result(ItemInfo Item, Quality Quality, long Total, Location[] Locations, Finding Findings,
    string[] Shields, string[] Reasons)
{
    public bool Matches(string query, Finding filter) =>
        Findings.HasFlag(filter) && (query.Length == 0
        || Item.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || Item.Id.ToString() == query.TrimStart('#')
        || Item.CategoryName.Contains(query, StringComparison.OrdinalIgnoreCase)
        || Quality.ToString().Equals(query, StringComparison.OrdinalIgnoreCase)
        || Locations.Any(x => x.Name.Contains(query, StringComparison.OrdinalIgnoreCase)));
}

internal sealed record Supply(Watch Watch, string Name, long? Count)
{
    public bool Low => Count < Watch.Minimum;
    public string Status => Count == null ? "Unknown" : Watch.Minimum == 0 ? "Off" : $"{Count:N0} / {Watch.Minimum:N0}";
}

internal sealed class Report
{
    public int Free { get; init; }
    public int Capacity { get; init; }
    public List<Result> Rows { get; } = [];
    public List<Supply> Supplies { get; } = [];
    private readonly Dictionary<Finding, int> counts = [];
    public int Low { get; private set; }
    public Supply[] Priority { get; private set; } = [];
    public int Count(Finding flag) => counts.TryGetValue(flag, out var value)
        ? value : counts[flag] = Rows.Count(x => x.Findings.HasFlag(flag));
    public void Finish()
    {
        Low = Supplies.Count(x => x.Low);
        Priority = Supplies.Where(x => x.Watch.Minimum > 0).OrderByDescending(x => x.Low)
            .ThenBy(x => x.Count / (double)x.Watch.Minimum).Take(4).ToArray();
    }
    public string Warning()
    {
        var low = Supplies.Where(x => x.Low).ToArray();
        if (low.Length == 0) return "";
        string names = string.Join(" · ", low.Take(3).Select(x => $"{x.Name} {x.Status}"));
        string message = "Low supplies · " + names + (low.Length > 3 ? $" · +{low.Length - 3} more" : "");
        return message.Length > 220 ? message[..217] + "…" : message;
    }
}

internal sealed record Observation(Bag[] Loaded, HashSet<uint>? Gearsets, DateTime SeenUtc)
{
    public static string LocalId(ulong id, string key) =>
        Convert.ToHexString(HMACSHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key), BitConverter.GetBytes(id)))[..24];

    public bool SameContents(Observation other)
    {
        if (Loaded.Length != other.Loaded.Length || (Gearsets == null) != (other.Gearsets == null)
            || (Gearsets != null && !Gearsets.SetEquals(other.Gearsets!))) return false;
        for (int i = 0; i < Loaded.Length; i++)
            if (!Loaded[i].SameLocation(other.Loaded[i]) ||
                !Loaded[i].Items.AsSpan().SequenceEqual(other.Loaded[i].Items)) return false;
        return true;
    }

    // Only replace a location observed loaded in this snapshot. A missing container is unknown.
    public bool MergeInto(List<Bag> storage, bool stamp)
    {
        var changed = false;
        foreach (var bag in Loaded.Where(x => x.Remote))
        {
            var index = storage.FindIndex(x => x.SameLocation(bag));
            if (index < 0)
            {
                storage.Add(bag);
                changed = true;
                continue;
            }
            if (stamp || !storage[index].Items.AsSpan().SequenceEqual(bag.Items)) changed = true;
            storage[index] = bag;
        }
        return changed;
    }
}

internal static class Analyzer
{
    private sealed record Entry(Bag Bag, Stack Stack, bool Cached);

    public static Report Build(Observation observation, IEnumerable<Bag> remembered, Settings options,
        Func<uint, ItemInfo> lookup, Func<ItemInfo, bool?> unlocked, Func<SupplyGroup, bool>? groupKnown = null, IReadOnlyDictionary<uint,string>? needs = null)
    {
        var live = observation.Loaded;
        var main = live.Where(x => x.Area == Area.Inventory).ToArray();
        var report = new Report { Capacity = main.Length * 35, Free = main.Sum(x => 35 - x.Items.Length) };
        var saved = remembered.Where(b => b.Remote && !live.Any(x => x.SameLocation(b)));
        var groups = live.SelectMany(b => b.Items.Select(s => new Entry(b, s, false)))
            .Concat(saved.SelectMany(b => b.Items.Select(s => new Entry(b, s, true))))
            .GroupBy(x => x.Stack.Item).Select(g => (Info: lookup(g.Key), Entries: g.ToArray())).ToArray();
        var glamour = groups.SelectMany(g => g.Entries).Select(x => x.Stack.Glamour).Where(x => x > 0).ToHashSet();
        var levels = groups.Where(g => g.Info.Gear && g.Info.Jobs > 0 && g.Entries.Any(x => !x.Cached && x.Bag.Owner == 0))
            .GroupBy(g => (g.Info.Slot, g.Info.Jobs)).ToDictionary(g => g.Key, g => g.Max(x => x.Info.Level));
        var watches = options.Supplies;
        foreach (var watch in watches)
        {
            bool available = main.Length == 4;
            if (watch.Group == SupplyGroup.Item)
            {
                var info = lookup(watch.Item);
                var area = watch.Item == Watch.Ventures ? Area.Currency : info.SupplyArea;
                available &= info.Known && live.Any(x => x.Area == area);
            }
            else available &= groupKnown?.Invoke(watch.Group) != false;
            var count = groups.Where(g => watch.Matches(g.Info)).SelectMany(g => g.Entries)
                .Where(e => e.Bag.Carried && e.Stack.Quality != Quality.Collectable).Sum(e => (long)e.Stack.Quantity);
            report.Supplies.Add(new(watch, watch.Label(lookup), available ? count : null));
        }

        foreach (var (item, entries) in groups.OrderBy(x => x.Info.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var shields = new List<string>();
            var reasons = new List<string>();
            Finding flags = Finding.All;
            var details = entries.Aggregate(Detail.None, (mask, e) => mask | e.Stack.Detail);
            if (needs?.TryGetValue(item.Id,out var reason)==true) shields.Add(reason);
            if (options.Favorites.Contains(item.Id)) { flags |= Finding.Favorite; shields.Add("Favorite"); }
            if (options.Protected.Contains(item.Id)) shields.Add("Always protected");
            if (options.Categories.Contains(item.Category)) shields.Add("Protected category");
            if (!item.Known) shields.Add("Item metadata unavailable");
            if (item.Restricted) shields.Add("Unique or restricted item");
            if (item.Progression || details.HasFlag(Detail.Relic)) shields.Add("Relic or possible progression item");
            if (entries.Any(e => e.Bag.Equipped)) shields.Add("Equipped");
            if (observation.Gearsets?.Contains(item.Id) == true) shields.Add("Saved gearset or its glamour");
            if (item.Gear && observation.Gearsets == null) shields.Add("Gearset data unavailable");
            if (options.ProtectGear && item.Gear) shields.Add("All equipment protected");
            if (glamour.Contains(item.Id) || details.HasFlag(Detail.Glamour)) shields.Add("Glamour reference");
            if (details.HasFlag(Detail.Customized)) shields.Add("Dye or company crest");
            if (details.HasFlag(Detail.Melding)) shields.Add("Materia attached");
            if (details.HasFlag(Detail.Bonded)) shields.Add("Spiritbond present");
            if (entries.Any(e => e.Bag.Area is Area.Currency or Area.Crystals or Area.RetainerCrystals)) shields.Add("Currency or crystals");
            if (entries.Any(e => e.Stack.Quality == Quality.Collectable)) shields.Add("Collectable");
            if (options.ProtectHq && entries.Any(e => e.Stack.Quality == Quality.HQ)) shields.Add("High quality");
            if (watches.Any(w => w.Minimum > 0 && w.Matches(item))) shields.Add("Watched supply");
            if (item.Rarity >= 3 || item.Gil >= Math.Max(1, options.ProtectGil))
            {
                flags |= Finding.Valuable;
                shields.Add(item.Rarity >= 3 ? $"Rare · grade {item.Rarity}" : $"Vendor value {item.Gil:N0} gil");
            }
            if (item.Material)
            {
                flags |= Finding.Material;
                reasons.Add($"Crafting material · {item.CategoryName}");
                if (options.ProtectMaterials) shields.Add("Materials protected");
            }
            if (entries.Length > 1)
            {
                flags |= Finding.Duplicates;
                reasons.Add($"Found in {entries.Length} stacks across all qualities");
            }
            if (item.Gear && item.Level > 0 && levels.TryGetValue((item.Slot, item.Jobs), out var higher) && higher > item.Level)
            {
                flags |= Finding.Outleveled;
                reasons.Add($"i{higher} also observed for this slot and job group · compare stats with i{item.Level}");
            }
            if (item.UnlockAction != 0)
            {
                bool? owns = unlocked(item);
                if (owns == true)
                {
                    flags |= Finding.Collectible;
                    reasons.Add(item.UnlockAction == 1322 ? "Mount already unlocked" : "Minion already unlocked");
                }
                else shields.Add(owns == false ? "Collectible still locked" : "Unlock state unknown");
            }

            foreach (var group in entries.GroupBy(x => x.Stack.Quality))
            {
                var why = new List<string>(reasons);
                var locks = new List<string>(shields);
                var result = flags;
                if (group.All(x => x.Cached)) locks.Add("Only seen in cached storage");
                var locations = group.GroupBy(x => x.Bag).Select(g => new Location(g.Key.Label,
                    g.Sum(x => (long)x.Stack.Quantity), g.Key.SeenUtc, g.First().Cached, g.Count())).ToArray();
                if (locks.Count == 0)
                {
                    if (item.Gil > 0) { result |= Finding.Vendor; why.Add($"Vendor · {item.Gil:N0} gil base price"); }
                    if (item.Desynth) { result |= Finding.Desynth; why.Add("Desynthesis level listed · check skill"); }
                    if (item.Delivery) { result |= Finding.Company; why.Add("Possible expert delivery · check GC eligibility"); }
                    if (item.Market && item.Tradable) { result |= Finding.Market; why.Add("Market category listed · check prices"); }
                    if ((result & (Finding.Vendor | Finding.Desynth | Finding.Company | Finding.Market | Finding.Collectible | Finding.Outleveled)) != 0)
                        result |= Finding.Review;
                }
                else result |= Finding.Protected;
                report.Rows.Add(new(item, group.Key, locations.Sum(x => x.Quantity), locations, result, [.. locks], [.. why]));
            }
        }
        report.Finish();
        return report;
    }
}
