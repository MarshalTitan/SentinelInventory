using Dalamud.Game;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Lumina.Excel.Sheets;
using ItemFlags = FFXIVClientStructs.FFXIV.Client.Game.InventoryItem.ItemFlags;

namespace SentinelInventory;

internal sealed class Catalog(IDataManager? data, IUnlockState? unlocks)
{
    private readonly Dictionary<uint, ItemInfo> cache = [];
    public string Category(uint id) => data?.GetExcelSheet<ItemUICategory>().GetRowOrDefault(id)?.Name.ExtractText() ?? "Category";
    private HashSet<SupplyGroup>? groups;

    public bool GroupKnown(SupplyGroup group)
    {
        if (data == null) return false;
        groups ??= data.GetExcelSheet<ItemUICategory>(ClientLanguage.English)
            .Select(row => Classify(row.Name.ExtractText())).ToHashSet();
        return groups.Contains(group);
    }

    public ItemInfo Lookup(uint id)
    {
        if (cache.TryGetValue(id, out var info)) return info;
        if (data == null || id == 0 || id >= 500000) return ItemInfo.Missing(id);
        var row = data.GetExcelSheet<Item>().GetRowOrDefault(id);
        if (row is not { } item) return ItemInfo.Missing(id);
        string name = item.Name.ExtractText();
        if (string.IsNullOrWhiteSpace(name)) return ItemInfo.Missing(id);

        // Resolve category names once in English for classification, display in the client language.
        var category = item.ItemUICategory.RowId;
        var key = data.GetExcelSheet<ItemUICategory>(ClientLanguage.English).GetRowOrDefault(category)?.Name.ExtractText() ?? "";
        var local = item.ItemUICategory.ValueNullable?.Name.ExtractText() ?? "Unknown";
        var en = data.GetExcelSheet<Item>(ClientLanguage.English).GetRowOrDefault(id)?.Name.ExtractText() ?? "";
        uint action = 0, parameter = 0;
        if (item.ItemAction.RowId != 0 && item.ItemAction.ValueNullable is { } use
            && use.Action.RowId is 1322 or 853 && use.Data[0] != 0)
        {
            action = use.Action.RowId;
            parameter = use.Data[0];
        }

        bool gear = item.EquipSlotCategory.RowId > 0;
        bool delivery = gear && item.Rarity is 2 or 3 && item.Desynth > 0
            && data.GetExcelSheet<GCSupplyDutyReward>().GetRowOrDefault(item.LevelItem.RowId)?.SealsExpertDelivery > 0;
        bool material = key is "Ingredient" or "Seafood" or "Stone" or "Metal" or "Bone" or "Lumber"
            or "Cloth" or "Leather" or "Reagent" or "Part" or "Dye" or "Catalyst";
        bool restricted = item.IsIndisposable || item.IsUnique || item.AlwaysCollectable || item.IsPvP
            || (!gear && item.IsUntradable) || key is "" or "Soul Crystal" or "Currency" or "Crystal" or "Miscellany"
            || (gear && item.LevelEquip <= 1) || (key == "Other" && action == 0);
        info = new(id, name, category, local,
            item.PriceLow is > 0 and < int.MaxValue ? (int)item.PriceLow : 0, item.Rarity, !item.IsUntradable,
            item.ItemSearchCategory.RowId > 0, item.Desynth > 0, delivery, restricted, material,
            Progression(en), item.EquipSlotCategory.RowId, item.ClassJobCategory.RowId, item.LevelItem.RowId,
            Classify(key), action, parameter, key switch
            {
                "Currency" => Area.Currency, "Crystal" or "Crystals" => Area.Crystals, _ => Area.Inventory
            }, (int)Math.Clamp(item.StackSize,1,999999999));
        if (cache.Count > 8192) cache.Clear();
        return cache[id] = info;
    }

    internal static SupplyGroup Classify(string category) => category switch
    {
        "Meal" or "Meals" or "Food" or "Foods" => SupplyGroup.Food,
        "Medicine" or "Medicines" or "Potion" or "Potions" => SupplyGroup.Medicine,
        "Materia" => SupplyGroup.Materia,
        "Fishing Tackle" or "Fishing Bait" or "Bait" or "Fishing Bait & Tackle" => SupplyGroup.Bait,
        _ => SupplyGroup.Item
    };

    private static readonly string[] ProgressionWords =
    [
        "relic", "atma", "animus", "anima", "novus", "nexus", "zodiac", "zeta", "replica",
        "eurekan", "anemos", "pagos", "pyros", "hydatos", "resistance weapon", "law's order",
        "blade's ", "manderville", "phantom weapon", "phantasmal", "alexandrite", "umbrite",
        "crystal sand", "aether oil", "thavnairian mist", "scalepowder", "memory of the dying",
        "raw emotion", "loathsome memory", "haunting memory", "vexatious memory", "mnemes",
        "skysteel", "skybuilders'", "splendorous", "luminous crystal", "demimateria"
    ];
    internal static bool Progression(string name) => string.IsNullOrEmpty(name)
        || ProgressionWords.Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase));

    public bool? Unlocked(ItemInfo item)
    {
        if (data == null || unlocks == null) return null;
        return item.UnlockAction switch
        {
            1322 when data.GetExcelSheet<Mount>().GetRowOrDefault(item.UnlockId) is { } mount => unlocks.IsMountUnlocked(mount),
            853 when data.GetExcelSheet<Companion>().GetRowOrDefault(item.UnlockId) is { } companion => unlocks.IsCompanionUnlocked(companion),
            _ => null
        };
    }
}

// Read only on the framework thread. No pointers, item handles, owners or character IDs enter a snapshot.
internal sealed class GameReader
{
    private ulong retainer;
    private long eligibleAt;
    private static readonly InventoryType[] Armoury =
    [
        InventoryType.ArmoryMainHand, InventoryType.ArmoryOffHand, InventoryType.ArmoryHead,
        InventoryType.ArmoryBody, InventoryType.ArmoryHands, InventoryType.ArmoryLegs, InventoryType.ArmoryFeets,
        InventoryType.ArmoryEar, InventoryType.ArmoryNeck, InventoryType.ArmoryWrist,
        InventoryType.ArmoryRings, InventoryType.ArmorySoulCrystal
    ];

    internal static uint BaseId(uint raw) => raw switch
    {
        >= 2000000 => 0,
        >= 1000000 => raw - 1000000,
        >= 500000 => raw - 500000,
        _ => raw
    };

    public void Reset() => retainer = 0;

    public unsafe Observation? Read(ulong character, bool atBell, long now)
    {
        var manager = InventoryManager.Instance();
        if (manager == null) return null;
        var stamp = DateTime.UtcNow;
        var bags = new List<Bag>();
        for (int i = 0; i < 4; i++)
        {
            if (Copy(manager, (InventoryType)((int)InventoryType.Inventory1 + i), Area.Inventory, i + 1, 0, stamp) is not { } bag) return null;
            bags.Add(bag);
        }
        var equipped = Copy(manager, InventoryType.EquippedItems, Area.Equipped, 0, 0, stamp);
        if (equipped != null) bags.Add(equipped);
        foreach (var type in Armoury)
            if (Copy(manager, type, Area.Armoury, (int)type, 0, stamp) is { } armoury) bags.Add(armoury);
        if (Copy(manager, InventoryType.Crystals, Area.Crystals, 0, 0, stamp) is { } crystals) bags.Add(crystals);
        if (Copy(manager, InventoryType.Currency, Area.Currency, 0, 0, stamp) is { } currency) bags.Add(currency);
        for (int i = 0; i < 2; i++)
        {
            if (Copy(manager, (InventoryType)((int)InventoryType.SaddleBag1 + i), Area.Saddlebag, i + 1, 0, stamp) is { } saddle) bags.Add(saddle);
            if (Copy(manager, (InventoryType)((int)InventoryType.PremiumSaddleBag1 + i), Area.Premium, i + 1, 0, stamp) is { } premium) bags.Add(premium);
        }
        if (atBell) ReadRetainer(manager, bags, stamp, now);
        else Reset();
        var ids = equipped is null ? null : Gearsets(character);
        return new([.. bags], ids, stamp);
    }

    private unsafe void ReadRetainer(InventoryManager* manager, List<Bag> result, DateTime stamp, long now)
    {
        var roster = RetainerManager.Instance();
        if (roster == null || !roster->IsReady || roster->LastSelectedRetainerId == 0
            || roster->RetainerObjectId is 0 or 0xE0000000)
        {
            Reset();
            return;
        }
        if (retainer != roster->LastSelectedRetainerId)
        {
            retainer = roster->LastSelectedRetainerId;
            eligibleAt = now + 1000;
            return;
        }
        if (now < eligibleAt) return;
        for (int i = 0; i < roster->Retainers.Length; i++)
        {
            if (roster->Retainers[i].RetainerId != retainer || !roster->Retainers[i].Available) continue;
            var pages = new List<Bag>();
            for (int page = 0; page < 7; page++)
            {
                var bag = Copy(manager, (InventoryType)((int)InventoryType.RetainerPage1 + page), Area.Retainer, page + 1, i + 1, stamp);
                if (bag == null) return;
                pages.Add(bag);
            }
            // A remnant of the previous retainer or a partial load must not overwrite remembered storage.
            if (pages.Sum(x => x.Items.Length) != roster->Retainers[i].ItemCount) return;
            result.AddRange(pages);
            if (Copy(manager, InventoryType.RetainerEquippedItems, Area.RetainerGear, 0, i + 1, stamp) is { } gear)
                result.Add(gear);
            if (Copy(manager, InventoryType.RetainerCrystals, Area.RetainerCrystals, 0, i + 1, stamp) is { } crystals)
                result.Add(crystals);
            return;
        }
    }

    private static unsafe Bag? Copy(InventoryManager* manager, InventoryType type, Area area, int page, int owner, DateTime stamp)
    {
        var bag = manager->GetInventoryContainer(type);
        if (bag == null || bag->Type != type || !bag->IsLoaded || bag->Items == null || bag->Size is <= 0 or > 256) return null;
        if (area == Area.Inventory && bag->Size != 35) return null;
        var slots = new List<Stack>();
        for (int i = 0; i < bag->Size; i++)
        {
            var slot = bag->Items[i];
            if (slot.IsSymbolic) return null;
            if (slot.ItemId == 0) continue;
            uint id = BaseId(slot.ItemId);
            if (area is Area.Crystals or Area.Currency or Area.RetainerCrystals && slot.Quantity == 0) continue;
            if (id == 0 || slot.Quantity <= 0) return null;
            Detail detail = 0;
            if (slot.Flags.HasFlag(ItemFlags.Relic)) detail |= Detail.Relic;
            if (slot.GlamourId != 0) detail |= Detail.Glamour;
            if (slot.SpiritbondOrCollectability != 0) detail |= Detail.Bonded;
            if (slot.Materia.ContainsAnyExcept((ushort)0)) detail |= Detail.Melding;
            if (slot.Flags.HasFlag(ItemFlags.CompanyCrestApplied) || slot.Stains.ContainsAnyExcept((byte)0)) detail |= Detail.Customized;
            var quality = slot.Flags.HasFlag(ItemFlags.Collectable) ? Quality.Collectable :
                slot.Flags.HasFlag(ItemFlags.HighQuality) ? Quality.HQ : Quality.NQ;
            slots.Add(new(id, slot.Quantity, quality, detail, BaseId(slot.GlamourId)));
        }
        return new(area, page, owner, stamp, [.. slots]);
    }

    private static unsafe HashSet<uint>? Gearsets(ulong character)
    {
        var module = RaptureGearsetModule.Instance();
        if (module == null || module->CharacterContentId != character) return null;
        var protectedIds = new HashSet<uint>();
        foreach (ref var entry in module->Entries)
        {
            if ((entry.Flags & RaptureGearsetModule.GearsetFlag.Exists) == 0) continue;
            foreach (ref var item in entry.Items)
            {
                if (item.ItemId > 0) protectedIds.Add(BaseId(item.ItemId));
                if (item.GlamourId > 0) protectedIds.Add(BaseId(item.GlamourId));
            }
        }
        return protectedIds;
    }
}
