using Newtonsoft.Json;
using SentinelInventory;
using SentinelCore.UI;

var assertions = 0;
void Check(bool pass, string reason)
{
    if (!pass) throw new InvalidOperationException(reason);
    assertions++;
}
var now = DateTime.UtcNow;
Bag BagOf(Area area, int page, params Stack[] slots) => new(area, page, area == Area.Retainer ? 2 : 0, now, slots);
var lookup = new Dictionary<uint, ItemInfo>
{
    [100] = new(100, "Iron Ore", 1, "Stone", Gil: 5, Tradable: true, Market: true, Material: true),
    [101] = new(101, "Copper Ore", 1, "Stone", Gil: 2, Tradable: true, Market: true, Material: true),
    [200] = new(200, "Meal", 2, "Food", Gil: 8, Group: SupplyGroup.Food),
    [300] = new(300, "Iron Helm", 3, "Head", Gil: 10, Rarity: 2, Desynth: true, Delivery: true, Slot: 1, Jobs: 2, Level: 35),
    [301] = new(301, "Steel Helm", 3, "Head", Gil: 14, Slot: 1, Jobs: 2, Level: 55),
    [302] = new(302, "Rare Helm", 3, "Head", Gil: 15, Rarity: 3, Slot: 1, Jobs: 4, Level: 65),
    [303] = new(303, "Visor", 3, "Head", Gil: 35, Slot: 1, Jobs: 4, Level: 70),
    [400] = new(400, "Companion", 4, "Minion", Gil: 1, UnlockAction: 853),
    [401] = new(401, "Mount", 4, "Whistle", Gil: 1, UnlockAction: 1322),
    [500] = new(500, "Rare Stone", 1, "Stone", Gil: 1100),
    [600] = new(600, "Crystal Sand", 5, "Other", Gil: 500, Progression: true),
    [Watch.Ventures] = new(Watch.Ventures, "Venture", 7, "Currency")
};
var options = new Settings { Supplies = [new(0, SupplyGroup.Food, 10), new(Watch.Ventures, SupplyGroup.Item, 15)] };
var bag1 = BagOf(Area.Inventory, 1, new Stack(100, 3), new(100, 4), new(200, 2), new(200, 3, Quality.HQ),
    new(300, 1), new(302, 1), new(400, 1), new(401, 1), new(500, 1), new(600, 1), new(888, 1));
var bag2 = BagOf(Area.Inventory, 2, new Stack(100, 6));
var equipped = BagOf(Area.Equipped, 0, new Stack(301, 1, Glamour: 303));
var armoury = BagOf(Area.Armoury, 3201, new Stack(303, 1));
var snapshot = new Observation([bag1, bag2, BagOf(Area.Inventory, 3), BagOf(Area.Inventory, 4), equipped, armoury],
    [], now);
var older = BagOf(Area.Retainer, 1, new Stack(100, 9), new(200, 44), new(101, 6)) with { SeenUtc = now.AddDays(-3) };
List<Bag> stored = [older];
Report Analyze(Observation sample) => Analyzer.Build(sample, stored, options,
    id => lookup.GetValueOrDefault(id) ?? ItemInfo.Missing(id), item => item.Id switch { 400 => true, 401 => false, _ => null });
var report = Analyze(snapshot);
var reserved=Analyzer.Build(snapshot, stored,options,id=>lookup.GetValueOrDefault(id)??ItemInfo.Missing(id),item=>false,needs:new Dictionary<uint,string>{{100,"Workshop ×4"}});
Check(reserved.Rows.First(r=>r.Item.Id==100).Shields.Contains("Workshop ×4"),"external reservation protects");
var old=new Observation([bag1,bag2,older],null,now.AddSeconds(-3));
var moved=new Observation([bag1 with {Items=[..bag1.Items.Skip(1)]},bag2 with {Items=[..bag2.Items,new Stack(100,3)]}],null,now);
Check(!Ledger.Differences(old,moved,true).Any(),"page transfer and missing retainer do not fabricate history");
var newBag=bag2 with {Items=[new Stack(100,3),new Stack(100,3,Quality.HQ)]};
var delta=Ledger.Differences(old,new Observation([bag1,newBag],null,now),true).ToArray();
Check(delta.Length==2 && delta.Sum(x=>x.Change)==0 && delta.Any(x=>Ledger.Match(x,"Iron Ore","Iron #100 inventory nq",3,2)),"HQ separated, searchable");
Check(Ledger.Saved(4,90,30,Quality.HQ)==1 && Ledger.Saved(4,90,30,Quality.Collectable)==0,"merge only like stackable types");
var journal=new Ledger {Space=[new(now.AddMinutes(-10),20),new(now.AddMinutes(-5),15),new(now,10)]};
Check(journal.Forecast(now)==10 && journal.Forecast(now.AddHours(2))==null,"bounded trend");
Check(!Feature.QualityJson(report,now,false).Contains("Retainer") && Feature.QualityJson(report,now,true).Contains("Retainer"),"remembered stock policy");

Result Row(uint id) => report.Rows.Single(r => r.Item.Id == id);
bool Has(uint id, Finding finding) => Row(id).Findings.HasFlag(finding);
Check(report.Free == 128 && report.Capacity == 140, "Main bags alone determine free slots");
Check(Row(100).Total == 22 && Row(100).Locations.Length == 3, "Aggregate all stacks and locations");
Check(Row(100).Locations.Any(l => l.Cached && l.SeenUtc == older.SeenUtc && l.Name.Contains("Retainer 2")), "Cache timestamp");
Check(Row(100).Matches("iron", Finding.Material) && Row(100).Matches("#100", Finding.Duplicates) &&
    Row(100).Matches("retainer", Finding.Market), "Name, IDs and storage filters");
Check(Has(100, Finding.Vendor | Finding.Market | Finding.Review), "Potential market and vendor");
Check(!Has(101, Finding.Review) && Has(101, Finding.Protected), "Stale-only storage cannot drive review");
Check(Has(300, Finding.Desynth | Finding.Company | Finding.Outleveled), "Matched job and slot upgrade with delivery and desynth");
Check(Has(301, Finding.Protected) && Has(303, Finding.Protected), "Equipped and glamour references");
Check(Has(302, Finding.Valuable | Finding.Protected) && Has(500, Finding.Valuable | Finding.Protected), "Rarity and value");
Check(Has(400, Finding.Collectible) && Has(401, Finding.Protected) && !Has(401, Finding.Collectible), "Actual ownership test");
Check(Has(888, Finding.Protected) && Has(600, Finding.Protected), "Unknown and progression safety");
Check(report.Rows.Where(x => x.Findings.HasFlag(Finding.Review)).All(x => x.Reasons.Length > 0 && x.Shields.Length == 0),
    "Every recommendation has an explanation and no protected item gets an action");
Check(report.Rows.Count(x => x.Item.Id == 200) == 2, "Separate HQ and NQ records");
Check(report.Supplies[0].Count == 5 && report.Supplies[0].Low && report.Warning().Contains("5 / 10"),
    "HQ and NQ supplies combined but storage excluded");
Check(report.Supplies[1].Count == null && !report.Supplies[1].Low, "Missing currency container is unknown");
report = Analyze(snapshot with { Loaded = [..snapshot.Loaded, BagOf(Area.Currency, 0, new Stack(Watch.Ventures, 10))] });
Check(report.Supplies[1].Count == 10 && report.Low == 2 && report.Warning().Length <= 220, "Loaded ventures and bounded IPC");
report = Analyze(snapshot with { Loaded = [bag1] });
Check(report.Low == 0 && report.Warning() == "", "No false lows from partial data");
report = Analyze(snapshot with { Gearsets = null });
Check(Has(300, Finding.Protected) && !Has(300, Finding.Vendor), "Unreadable saved gearsets suppress gear cleanup");
report = Analyze(snapshot with { Gearsets = [300] });
Check(Has(300, Finding.Protected) && Row(300).Shields.Any(x => x.Contains("gearset")), "Saved gearset protection");
foreach (Detail flag in new[] { Detail.Relic, Detail.Glamour, Detail.Melding, Detail.Customized, Detail.Bonded })
{
    report = Analyze(snapshot with { Loaded = [..snapshot.Loaded, BagOf(Area.Saddlebag, 1, new Stack(100, 1, Detail: flag))] });
    Check(Has(100, Finding.Protected) && !Has(100, Finding.Review), "Stack protections across bags " + flag);
}
var current = older with { Items = [new(100, 1)], SeenUtc = now };
var refreshed = snapshot with { Loaded = [..snapshot.Loaded, current] };
report = Analyze(refreshed);
Check(Row(100).Total == 14 && !Row(100).Locations.Any(x => x.Cached), "New retainer data replaces old, no doubling");
Check(refreshed.MergeInto(stored, false) && !refreshed.MergeInto(stored, false), "Writes when contents change");
Check(!snapshot.MergeInto(stored, false) && stored[0] == current, "Unload does not erase storage");
options.Favorites.Add(100);
options.Protected.Add(101);
options.Categories.Add(3);
report = Analyze(snapshot);
Check(Has(100, Finding.Favorite | Finding.Protected) && !Has(100, Finding.Review), "User favorites");
Check(Has(300, Finding.Protected), "Category protection");
var key = Observation.LocalId(9, options.LocalKey);
options.Storage[key] = stored;
Check(key != Observation.LocalId(8, options.LocalKey) && key != Observation.LocalId(9, new Settings().LocalKey), "Local character separation");
var restored = JsonConvert.DeserializeObject<Settings>(JsonConvert.SerializeObject(options))!;
Check(restored.Supplies.SequenceEqual(options.Supplies) && restored.Protected.Contains(101) && restored.Categories.Contains(3) &&
    restored.Favorites.Contains(100) && restored.Storage[key][0].Items[0].Quantity == 1 && restored.LocalKey == options.LocalKey,
    "Config persistence without duplicated defaults");
Check(GameReader.BaseId(1000321) == 321 && GameReader.BaseId(500098) == 98 && GameReader.BaseId(2000001) == 0, "Normalize raw IDs");
Check(Catalog.Progression("Crystal Sand") && Catalog.Progression("Manderville Blade") && !Catalog.Progression("Iron Ore"), "Progression hints");
Check(Catalog.Classify("Meal") == SupplyGroup.Food && Catalog.Classify("Medicine") == SupplyGroup.Medicine
   && Catalog.Classify("Fishing Tackle") == SupplyGroup.Bait && Catalog.Classify("Materia") == SupplyGroup.Materia, "Grouped supplies");
var settings = new Settings();
using var feature = Demo.Create(settings);
Check(feature.Summary() is { Length: <= 160 } text && text.Contains("28 free") && text.Contains("2 low"), "Live summary format");
Check(!feature.Command("supplies") && settings.Page == 4 && feature.Command("refresh"), "Command navigation");
Check(settings.Theme == Obsidian.Theme && feature.Pages.Length == 7, "Default theme and navigation");
feature.Dispose();
Check(!feature.Summary().Contains("free"), "Disposal clears IPC snapshot");
Check(snapshot.SameContents(snapshot with { SeenUtc = now.AddSeconds(1) }) &&
    !snapshot.SameContents(refreshed) && !snapshot.SameContents(snapshot with { Gearsets = [300] }),
    "Skip unchanged observations but invalidate on storage and gearset changes");
Check(!snapshot.SameContents(snapshot with { Loaded = [bag1 with { Items = [] }, ..snapshot.Loaded[1..]] }),
    "Changes to the same bag invalidate analysis");
var unknown = Analyzer.Build(snapshot, stored, options, id => lookup.GetValueOrDefault(id) ?? ItemInfo.Missing(id), _ => null, _ => false);
Check(unknown.Low == 0 && unknown.Supplies[0].Count == null, "Unrecognized category suppresses supply alerts");
Check(unknown.Rows.Single(x => x.Item.Id == 400).Shields.Length > 0, "No player unlock info protects collectibles");
var stale = new Observation([bag1, bag2, BagOf(Area.Inventory, 3), BagOf(Area.Inventory, 4)], [], now);
var custom = new Settings { Supplies = [new(100, SupplyGroup.Item, 13)] };
var exact = Analyzer.Build(stale, stored, custom, id => lookup.GetValueOrDefault(id) ?? ItemInfo.Missing(id), _ => null);
Check(exact.Low == 0 && exact.Supplies[0].Count == 13 && exact.Rows.Single(x => x.Item.Id == 100).Shields.Length > 0,
    "Watch protects exact minimum and excludes retainer");
var stockReport = Analyzer.Build(stale, [older], options,
    id => lookup.GetValueOrDefault(id) ?? ItemInfo.Missing(id), _ => null);
var stock = new StockIndex(stockReport, now, true);
var locations = JsonConvert.DeserializeObject<StockRow[]>(stock.Fetch(100))!;
Check(locations.Length == 3 && locations.Sum(r => r.Count) == 22, "Read-only local lookup preserves each storage page");
Check(locations.Single(r => r.Location.Contains("Retainer 2")).ObservedUnix == new DateTimeOffset(older.SeenUtc).ToUnixTimeSeconds(),
    "Remembered timestamps are never promoted to current evidence");
stock.UpdateTime(now.AddMinutes(1));
var nextStock=JsonConvert.DeserializeObject<StockRow[]>(stock.Fetch(100))!;
Check(nextStock.Single(x=>x.Location=="Inventory 1").ObservedUnix == new DateTimeOffset(now.AddMinutes(1)).ToUnixTimeSeconds()
    && nextStock.Single(x=>x.Location.Contains("Retainer")).ObservedUnix == new DateTimeOffset(older.SeenUtc).ToUnixTimeSeconds(),
    "Rechecking unchanged bags updates live timestamps only");
Check(!new StockIndex(stockReport,now,false).Fetch(100).Contains("Retainer"), "Disabled storage memory omits saved observations");
Check(stock.Fetch(0) == "" && stock.Fetch(500000)=="" && stock.Fetch(999)=="[]", "Invalid request differs from no known locations");
Check(JsonConvert.DeserializeObject<StockRow[]>(stock.Fetch(200))!.Single(x=>x.Location=="Inventory 1").Count==5,
    "Quantities merge quality variants per location");
var noIds = Newtonsoft.Json.Linq.JArray.Parse(stock.Fetch(100));
Check(noIds.All(t=>((Newtonsoft.Json.Linq.JObject)t).Properties().Select(p=>p.Name).Order().SequenceEqual(new[]{"Count","Location","ObservedUnix"})),
    "Response is limited to labels, counts and timestamps");
using (var links = Demo.Create(options))
{
    int opened=0;
    Check(!links.OpenSearch(0,()=>opened++) && links.OpenSearch(100,()=>opened++) && opened==1 &&
        links.SearchText=="#100" && options.Page==1,"Direct search uses exact item ID and opens once");
    links.Dispose();
    Check(!links.OpenSearch(100,()=>opened++) && opened==1, "Inactive plugin refuses direct lookups");
}
if (args.Contains("--ui")) NativeUi.Run(Check);
SentinelInventory.SurfaceTests.Run();
Console.WriteLine($"Sentinel Inventory · {assertions} assertions passed");
