namespace SentinelInventory;

// Anonymous, deterministic test fixture, excluded from the release assembly.
internal static class Demo
{
    public static Feature Create(Settings settings)
    {
        settings.Supplies =
        [
            new(33916, SupplyGroup.Item, 20), new(0, SupplyGroup.Food, 10),
            new(0, SupplyGroup.Bait, 30), new(Watch.Ventures, SupplyGroup.Item, 40),
            new(7569, SupplyGroup.Item, 0), new(21800, SupplyGroup.Item, 0)
        ];
        var names = new Dictionary<uint, ItemInfo>
        {
            [33916] = new(33916, "Grade 8 Dark Matter", 1, "Catalyst"),
            [21800] = new(21800, "Glamour Prism", 1, "Catalyst"),
            [7569] = new(7569, "Aetheryte Ticket", 2, "Other", Restricted: true),
            [Watch.Ventures] = new(Watch.Ventures, "Ventures", 3, "Currency"),
            [1] = new(1, "Boiled Egg", 4, "Meal", Group: SupplyGroup.Food),
            [2] = new(2, "Versatile Lure", 5, "Fishing Tackle", Group: SupplyGroup.Bait),
            [3] = new(3, "Wind-up Airship", 6, "Minion", UnlockAction: 853, UnlockId: 10)
        };
        var items = new List<Stack> { new(33916, 13), new(1, 26), new(2, 18), new(3, 1), new(7569, 12), new(21800, 20) };
        string[] equipment = ["Helm", "Gloves", "Boots", "Circlet", "Shield", "Ring", "Bracelet", "Choker", "Armlets"];
        string[] tiers = ["Copper", "Bronze", "Iron", "Steel", "Mythril", "Cobalt", "Darksteel", "Titanium", "Silver", "Gold", "Platinum", "Electrum"];
        for (int i = 0; i < 106; i++)
        {
            uint id = (uint)(1000 + i);
            var rarity = i % 3;
            names[id] = new(id, $"{tiers[i / equipment.Length]} {equipment[i % equipment.Length]}", 7, "Armour",
                Gil: i < 52 ? 120 : 0, Rarity: rarity, Tradable: i % 3 != 2, Market: i < 60, Desynth: i < 44,
                Delivery: i < 44 && rarity == 2, Restricted: i % 5 == 0, Slot: (uint)(1 + i % 9), Jobs: 9, Level: 50);
            items.Add(new(id, 1, i % 6 == 0 ? Quality.HQ : Quality.NQ));
        }

        int[] occupancy = [31, 27, 25, 29];
        var stamp = DateTime.Today.AddHours(17).AddMinutes(32).ToUniversalTime();
        List<Bag> bags = [];
        for (int i = 0, start = 0; i < 4; start += occupancy[i++])
            bags.Add(new(Area.Inventory, i + 1, 0, stamp, items.GetRange(start, occupancy[i]).ToArray()));
        bags.Add(new(Area.Currency, 0, 0, stamp, [new(Watch.Ventures, 74)]));
        var snapshot = new Observation([.. bags], [1001, 1004, 1020], stamp);
        var feature = new Feature(settings, () => { }, null, null, null, null, null, null, null, null, null);
        feature.Publish(snapshot, Analyzer.Build(snapshot, [], settings, id => names[id], _ => true));
        return feature;
    }
}
