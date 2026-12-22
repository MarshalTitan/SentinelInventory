using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;
using Icon = SentinelCore.UI.ObsidianIcon;

namespace SentinelInventory;

internal sealed partial class Feature
{
    public ObsidianPage[] Pages { get; } =
    [
        new(0, "Overview", Icon.Grid), new(1, "Search", Icon.Search), new(2, "Cleanup", Icon.BagCheck),
        new(3, "Protection", Icon.Shield), new(4, "Supplies", Icon.Bell),
        new(5, "Analysis", Icon.Layers), new(6, "Item history", Icon.History)
    ];

    private static readonly (Finding Flag, string Label)[] Filters =
    [
        (Finding.All, "All items"), (Finding.Review, "To review"), (Finding.Vendor, "Vendor sales"),
        (Finding.Desynth, "Desynthesis"), (Finding.Company, "Grand Company"), (Finding.Market, "Market board"),
        (Finding.Collectible, "Unlocked collectibles"), (Finding.Protected, "Protected items"),
        (Finding.Duplicates, "Multiple stacks"), (Finding.Material, "Crafting materials"),
        (Finding.Outleveled, "Lower item level"), (Finding.Valuable, "Rare or valuable"), (Finding.Favorite, "Favorites")
    ];
    private static readonly string[] FilterNames = Filters.Select(x => x.Label).ToArray();
    private static readonly Watch[] Defaults = [.. Watch.Defaults()];
    private string query = "";
    private int searchFilter, reviewFilter = 1, offset, idInput, protectInput, ruleOffset, ruleFilter;
    private (uint Id, Quality Quality)? selected;
    private (Report? Report, string? Query, int Filter) listKey;
    private Result[] matches = [];
    private const int PageSize = 12;
    private bool confirmClear;

    public void Draw(int page, ObsidianCanvas c)
    {
        string title = page switch
        {
            1 => "Inventory search", 2 => "Cleanup review", 3 => "Protection", 4 => "Supply watch", 5 => "Storage analysis", 6 => "Where did this item go?", _ => "Inventory overview"
        };
        c.Text(title, 6, 36, 34, c.Width - 170, bold: true);
        if (c.Button("Refresh", "Refresh", c.Width - 146, 14, 146, 42, Icon.History)) Refresh();
        switch (page)
        {
            case 1: case 2: Browser(c, page == 2); break;
            case 3: Protection(c); break;
            case 4: Supplies(c); break;
            case 5: Analysis(c); break;
            case 6: History(c); break;
            default: Overview(c); break;
        }
    }

    private void Navigate(int page, int filter = 0)
    {
        options.Page = page;
        if (page == 2) reviewFilter = filter;
        if (page == 1) searchFilter = filter;
        offset = 0;
        query = "";
        selected = null;
        Save();
    }

    private void Overview(ObsidianCanvas c)
    {
        var snapshot = observation;
        var ready = snapshot != null;
        c.Text(status, 7, 79, 19, c.Width - 15, Silver);
        var overview = c.At(0, 109, c.Width, 188);
        overview.Fill(0, 0, c.Width, 188, Panel, 14, passive: true);
        overview.Edge(0, 0, c.Width, 188, Rule, 14);
        float split = Math.Clamp(c.Width * .34f, 145, 390);
        overview.Icon(Icon.Bag, 42, 40, 32, Mint);
        overview.Text("Free slots", 71, 40, 24, split - 82, bold: true);
        overview.Text(ready ? $"{report.Free} / {report.Capacity}" : "—", 26, 97, 40, split - 42, report.Free < 10 && ready ? Gold : Mint, true);
        overview.Text(ready ? $"{report.Rows.Count:N0} item records" : "Inventory unavailable", 28, 149, 19, split - 40, Silver);
        overview.Line(split, 23, split, 165);
        if (ready)
        {
            var main = snapshot!.Loaded.Where(x => x.Area == Area.Inventory).ToArray();
            var wide = c.Width > 640;
            var start = split + (wide ? 180 : 83);
            float end = c.Width - 105;
            for (int i = 0; i < main.Length; i++)
            {
                float y = 37 + i * 38;
                var free = 35 - main[i].Items.Length;
                overview.Text(wide ? $"Inventory {i + 1}" : $"#{i + 1}", split + 25, y, 20, start - split - 31, Silver);
                float step = (end - start) / 35;
                for (int j = 0; j < 35 && step > 3; j++)
                    overview.Fill(start + step * j, y - 8, step - 2, 16, j < free ? Mint : Rule, 2);
                if (step <= 3 && end > start) overview.Meter(start, y, end - start, free / 35f, Mint);
                overview.Text($"{free} free", c.Width - 102, y, 19, 80, free < 3 ? Gold : Silver, align: 1);
            }
        }
        else
        {
            overview.Text("Open your bags to start", split + 22, 80, 23, c.Width - split - 46, bold: true);
            overview.Text("Retainers are remembered when viewed.", split + 22, 119, 18, c.Width - split - 42, Silver);
        }
        if (overview.Hit("OpenSearch", 0, 0, c.Width, 188, "Find an item across all locations")) Navigate(1);

        bool side = c.Width >= 815;
        var w = side ? (c.Width - 18) / 2 : c.Width;
        var left = c.At(0, 316, w, 362);
        left.Card("Cleanup review", Icon.BagCheck, true);
        if (left.Hit("Review", 0, 0, w, 60)) Navigate(2, 1);
        int[] filters = [2, 3, 4, 5, 6, 7];
        for (int i = 0; i < filters.Length; i++)
        {
            var (flag, label) = Filters[filters[i]];
            var y = 88 + 48 * i;
            left.Text(label, 24, y, 21, w - 102, i == 5 ? Mint : Ink);
            left.Text(ready ? report.Count(flag).ToString("N0") : "—", w - 76, y, 21, 52, i == 5 ? Mint : Silver, align: 1);
            if (i < filters.Length - 1) left.Line(23, y + 24, w - 23, y + 24, alpha: .7f);
            if (left.Hit($"Filter{i}", 12, y - 23, w - 24, 46)) Navigate(2, filters[i]);
        }

        var right = c.At(side ? w + 18 : 0, side ? 316 : 696, w, 362);
        right.Card("Supply watch", Icon.Bell, true, 104);
        if (ready) right.Pill($"{report.Low} low", w - 150, 13, 95, 35, report.Low > 0 ? Gold : Mint);
        if (right.Hit("Watch", 0, 0, w, 60)) Navigate(4);
        var active = report.Priority;
        for (int i = 0; i < active.Length; i++)
        {
            var s = active[i];
            var y = 91 + 70 * i;
            right.Text(s.Name, 24, y, 20, w - 168);
            right.Text(s.Status, w - 148, y, 19, 124, s.Low ? Gold : Silver, align: 1);
            right.Meter(24, y + 25, w - 48, (float)(s.Count ?? 0) / s.Watch.Minimum, s.Low ? Gold : Mint);
        }
        if (active.Length == 0) right.Text(ready ? "Set a minimum to start monitoring" : status, 24, 114, 20, w - 48, Silver);
        if (active.Length < 4 && right.Button("Setup", "Manage supplies", 24, 294, w - 48, 43, Icon.Tune, Mint)) Navigate(4);

        float bottom = side ? 695 : 1075;
        int cached = remembered.Count(b => snapshot != null && !snapshot.Loaded.Any(x => x.SameLocation(b)));
        c.Icon(Icon.Shield, 18, bottom + 21, 26, Mint);
        c.Text(ready ? $"Read only  ·  {report.Count(Finding.Review)} to review  ·  {cached} cached storage pages" :
            "Read only  ·  No inventory actions", 42, bottom + 21, 19, c.Width - 52, Silver);
        c.At(0, 0, c.Width, bottom + 52).Finish();
    }

    private void Browser(ObsidianCanvas c, bool cleanup)
    {
        ref int filter = ref (cleanup ? ref reviewFilter : ref searchFilter);
        c.Text(cleanup ? "Review only. Check eligibility and value in game. Categories can overlap." :
            "Search by name, item ID, category, location or quality. Select a row for details.",
            6, 81, 19, c.Width - 12, Silver);
        bool narrow = c.Width < 670;
        float width = narrow ? c.Width : (c.Width - 18) * .58f;
        c.Cursor(0, 108);
        ImGui.SetNextItemWidth(width * c.Scale);
        bool changed = ImGui.InputTextWithHint("##Find", "Search items and storage", ref query, 90);
        var h = MathF.Max(47, ImGui.GetItemRectSize().Y / c.Scale + 12);
        c.Cursor(narrow ? 0 : width + 18, 108 + (narrow ? h : 0));
        ImGui.SetNextItemWidth((narrow ? c.Width : c.Width - width - 18) * c.Scale);
        changed |= ImGui.Combo("##Filter", ref filter, FilterNames, FilterNames.Length);
        if (changed) { offset = 0; selected = null; }
        if (listKey != (report, query, filter))
        {
            var text = query.Trim();
            var flag = Filters[filter].Flag;
            matches = report.Rows.Where(x => x.Matches(text, flag)).ToArray();
            listKey = (report, query, filter);
        }
        var y = 116 + h * (narrow ? 2 : 1);
        Pager(c, y, ref offset, matches.Length);
        y += 55;
        if (matches.Length == 0)
        {
            c.Text(observation == null ? status : "No matches · try another filter", 8, y + 44, 22, c.Width - 16, Silver);
            y += 94;
        }
        for (int i = offset; i < Math.Min(matches.Length, offset + PageSize); i++)
        {
            var row = matches[i];
            var key = (row.Item.Id, row.Quality);
            bool open = selected == key;
            var line = c.At(0, y, c.Width, 76);
            line.Fill(0, 0, c.Width, 76, Panel, 9, passive: true);
            line.Edge(0, 0, c.Width, 76, open ? Mint : Rule, 9);
            bool shield = row.Shields.Length > 0;
            line.Icon(options.Favorites.Contains(row.Item.Id) ? Icon.Star : shield ? Icon.Shield : Icon.Bag, 35, 38, 27, shield ? Mint : Silver);
            line.Text(row.Item.Name, 66, 24, 22, c.Width - 278, bold: true);
            line.Text(row.Quality.ToString(), c.Width - 201, 24, 18, 103, row.Quality == Quality.HQ ? Gold : Silver, align: 1);
            line.Text($"×{row.Total:N0}", c.Width - 94, 24, 20, 78, Ink, align: 1);
            var loc = row.Locations[0];
            string detail = cleanup ? row.Shields.FirstOrDefault() ?? row.Reasons.FirstOrDefault() ?? row.Item.CategoryName :
                loc.Name + (row.Locations.Length > 1 ? $" + {row.Locations.Length - 1} more" : "") + (loc.Cached ? " · cached" : "");
            line.Text(detail, 66, 54, 18, c.Width - 110, Silver);
            line.Icon(open ? Icon.Down : Icon.Right, c.Width - 25, 54, 17, Silver);
            if (line.Hit($"Record{row.Item.Id}-{row.Quality}", 0, 0, c.Width, 76)) selected = open ? null : key;
            if(Icons!=null && ImGui.IsItemHovered())
            {
                var info=row.Item;
                int Count(Quality q)=>(int)Math.Min(int.MaxValue,report.Rows.FirstOrDefault(x=>x.Item.Id==info.Id && x.Quality==q)?.Total??0);
                ItemInspector.Tooltip(Icons,new(info.Id,info.Name,info.CategoryName,Count(Quality.NQ),Count(Quality.HQ),
                    Storage:string.Join(", ",row.Locations.Take(5).Select(x=>x.Name+(x.Cached?" (cached)":""))),
                    Acquisition:reservations.GetValueOrDefault(info.Id,""),MarketEstimate:ledger?.Prices.GetValueOrDefault(info.Id,-1)??-1));
            }
            y += 84;
            if (open) y = Details(c, y, row);
        }
        c.At(0, 0, c.Width, y + 8).Finish();
    }

    private static void Pager(ObsidianCanvas c, float y, ref int start, int count)
    {
        start = Math.Clamp(start, 0, Math.Max(0, count - 1) / PageSize * PageSize);
        c.Text(count == 0 ? "0 results" : $"{start + 1}–{Math.Min(count, start + PageSize)} of {count:N0}",
            5, y + 18, 19, c.Width - 212, Silver);
        if (start > 0 && c.Button("Prev", "Prev", c.Width - 194, y, 91, 37)) start -= PageSize;
        if (start + PageSize < count && c.Button("Next", "Next", c.Width - 94, y, 94, 37)) start += PageSize;
    }

    private float Details(ObsidianCanvas c, float y, Result row)
    {
        void Note(string label, uint color)
        {
            c.Text(label, 24, y + 16, 19, c.Width - 48, color);
            y += 32;
        }
        var info = row.Item;
        Note($"#{info.Id}  ·  {info.CategoryName}  ·  {row.Quality}", Silver);
        if(c.Button("ledger","Item history",24,y,168,39)){historyFilter="#"+info.Id;historyStart=0;options.Page=6;}
        if(c.Button("compare","Compare clients",208,y,188,39)){Compare(info.Id);options.Page=5;}
        y+=51;
        foreach (var shield in row.Shields) Note("Protected · " + shield, Mint);
        foreach (var reason in row.Reasons) Note(reason, Ink);
        foreach (var l in row.Locations)
            Note($"{l.Name} ×{l.Quantity:N0}  ·  {(l.Cached ? "cached " : "")}{l.SeenUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}", l.Cached ? Gold : Silver);
        y += 10;
        int columns = c.Width < 716 ? 2 : 4;
        var w = (c.Width - 48 - (columns - 1) * 12) / columns;
        void Mark(int i, HashSet<uint> set, uint id, string label)
        {
            if (id == 0) return;
            var active = set.Contains(id);
            if (c.Button($"Mark{i}", label, 24 + (w + 12) * (i % columns), y + i / columns * 52, w, 41,
                color: active ? Mint : Ink, hint: active ? "Click to remove this protection" : "Click to protect all qualities"))
            {
                if (!set.Remove(id)) set.Add(id);
                Edit();
            }
        }
        Mark(0, options.Favorites, info.Id, "Favorite");
        Mark(1, options.Protected, info.Id, "Protect item");
        Mark(2, options.Categories, info.Category, "Protect category");
        if (c.Button("Track", "Track supply", 24 + (w + 12) * (3 % columns), y + 3 / columns * 52, w, 41))
        {
            AddWatch(info.Id);
            Navigate(4);
        }
        return y + (4 / columns) * 52 + 14;
    }

    private void Protection(ObsidianCanvas c)
    {
        c.Text("Equipped, saved, modified, rare and uncertain gear stays protected.", 6, 81, 19, c.Width - 12, Silver);
        c.Cursor(5, 113);
        Check("Protect all gear", options.ProtectGear, x => options.ProtectGear = x);
        Check("Protect high-quality items", options.ProtectHq, x => options.ProtectHq = x);
        Check("Protect crafting materials", options.ProtectMaterials, x => options.ProtectMaterials = x);
        ImGui.TextUnformatted("Protect items at or above this vendor value in gil");
        int threshold = options.ProtectGil;
        ImGui.SetNextItemWidth(Math.Min(c.Width - 12, 325) * c.Scale);
        if (ImGui.InputInt("##Value", ref threshold, 100, 1000))
        {
            options.ProtectGil = Math.Clamp(threshold, 1, 999999999);
            Edit();
        }
        ImGui.Spacing();
        Check("Remember saddlebag and retainer storage", options.RememberStorage, x =>
        {
            options.RememberStorage = x;
            SelectStorage();
        });
        if (ImGui.Button("Clear all stored snapshots")) confirmClear = true;
        if (confirmClear)
        {
            ImGui.TextWrapped("Clear remembered storage for all characters? Loaded bags can be observed again.");
            if (ImGui.Button("Clear snapshots"))
            {
                options.Storage.Clear();
                foreach(var log in options.Ledgers.Values)log.Changes.RemoveAll(x=>x.Remote);
                remembered = [];
                Edit();
                confirmClear = false;
            }
            ImGui.SameLine();
            if (ImGui.Button("Cancel")) confirmClear = false;
        }
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.TextWrapped("Select an item in Search to add permanent protections or enter an item ID below.");
        ImGui.SetNextItemWidth(Math.Min(c.Width - 12, 245) * c.Scale);
        ImGui.InputInt("##ProtectId", ref protectInput, 0);
        if (protectInput > 0 && catalog.Lookup((uint)protectInput) is { Known: true } known)
        {
            ImGui.TextUnformatted(known.Name);
            if (ImGui.Button("Always protect")) { options.Protected.Add(known.Id); Edit(); }
        }
        else if (protectInput != 0) ImGui.TextUnformatted("Enter a valid base item ID.");
        string[] rules = ["Protected items", "Favorites", "Protected categories"];
        ImGui.SetNextItemWidth(Math.Min(c.Width - 12, 420) * c.Scale);
        if (ImGui.Combo("##Rule", ref ruleFilter, rules, 3)) ruleOffset = 0;
        var current = ruleFilter switch { 1 => options.Favorites, 2 => options.Categories, _ => options.Protected };
        var y = (ImGui.GetCursorScreenPos().Y - c.Origin.Y) / c.Scale + 10;
        Pager(c, y, ref ruleOffset, current.Count);
        y += 54;
        foreach (var id in current.Skip(ruleOffset).Take(PageSize).ToArray())
        {
            var label = ruleFilter == 2 ? catalog.Category(id) : catalog.Lookup(id).Name;
            c.Text($"{label}  ·  #{id}", 6, y + 17, 19, c.Width - 158);
            if (c.Button($"Remove{id}", "Remove", c.Width - 136, y, 130, 37)) { current.Remove(id); Edit(); }
            y += 48;
        }
        c.At(0, 0, c.Width, y + 5).Finish();
    }

    private void Supplies(ObsidianCanvas c)
    {
        c.Text("Carried stock only. Set a minimum of zero to turn off a watch.", 6, 81, 19, c.Width - 12, Silver);
        c.Cursor(5, 113);
        Check("Show low supply notifications", options.Notifications, x => options.Notifications = x);
        Check("Share warnings with Hub Readiness", options.WarnHub, x => options.WarnHub = x);
        ImGui.Spacing();
        ImGui.TextWrapped("Track an item from Search or add a base item ID.");
        ImGui.SetNextItemWidth(Math.Min(c.Width - 12, 246) * c.Scale);
        ImGui.InputInt("##TrackId", ref idInput, 0);
        if (idInput > 0 && catalog.Lookup((uint)idInput) is { Known: true } known)
        {
            ImGui.TextUnformatted(known.Name);
            if (ImGui.Button("Track supply")) { AddWatch(known.Id); idInput = 0; }
        }
        else if (idInput != 0) ImGui.TextUnformatted("Enter a valid base item ID.");
        ImGui.Spacing();
        float y = (ImGui.GetCursorScreenPos().Y - c.Origin.Y) / c.Scale + 13;
        bool wide = c.Width >= 830;
        var input = wide ? c.Width - 395 : 19;
        c.Text("Supply", 20, y + 18, 19, c.Width - 200, Silver);
        if (wide) c.Text("Minimum", input, y + 18, 19, 150, Silver);
        c.Text("Carried", c.Width - 160, y + 18, 19, 140, Silver, align: 1);
        y += 44;
        foreach (var watch in options.Supplies.ToArray())
        {
            ImGui.PushID($"Supply{watch.Item}.{watch.Group}");
            try
            {
                var supply = report.Supplies.FirstOrDefault(x => x.Watch.Item == watch.Item && x.Watch.Group == watch.Group);
                bool preset = Defaults.Any(x => x.Item == watch.Item && x.Group == watch.Group);
                float h = Math.Max(62, ImGui.GetFrameHeight() / c.Scale + 26) + (wide ? 0 : 42);
                var row = c.At(0, y, c.Width, h);
                row.Fill(0, 0, c.Width, h, Panel, 9, passive: true);
                row.Edge(0, 0, c.Width, h, Rule, 9);
                var mid = wide ? h / 2 : 26;
                var left = (wide ? input : c.Width - 147) - 39;
                row.Text(supply?.Name ?? watch.Label(catalog.Lookup), 19, mid, 21, left);
                bool low = supply?.Low == true;
                var count = supply?.Count?.ToString("N0") ?? "Unknown";
                row.Text(low ? count + " · low" : count, c.Width - 157, mid, 20, 138, low ? Gold : Silver, align: 1);
                if (supply?.Count != null && watch.Minimum > 0)
                    row.Fill(20, mid + 19, left * Math.Min(1f, (float)supply.Count / watch.Minimum), 3, low ? Gold : Mint, 1);
                float inputY = (wide ? mid : (h + 42) / 2) - ImGui.GetFrameHeight() / c.Scale / 2;
                if (!wide) row.Text("Minimum", 19, inputY + ImGui.GetFrameHeight() / c.Scale / 2, 18, 105, Silver);
                float x = wide ? input : 132;
                row.Cursor(x, inputY);
                int minimum = watch.Minimum;
                float fieldWidth = wide ? 151 : Math.Min(204, c.Width - x - 115);
                ImGui.SetNextItemWidth(fieldWidth * c.Scale);
                if (ImGui.InputInt("##Minimum", ref minimum, 1, 10))
                {
                    var index = options.Supplies.IndexOf(watch);
                    options.Supplies[index] = watch with { Minimum = Math.Clamp(minimum, 0, 999999) };
                    Edit();
                }
                if (!preset && row.Button("Remove", "Remove", x + fieldWidth + 9, inputY, 88, 34))
                {
                    options.Supplies.Remove(watch);
                    Edit();
                }
                y += h + 10;
            }
            finally { ImGui.PopID(); }
        }
        c.At(0, 0, c.Width, y + 6).Finish();
    }

    private void Check(string label, bool value, Action<bool> change)
    {
        if (!ObsidianStyle.Checkbox(label, ref value)) return;
        change(value);
        Edit();
    }

    private void AddWatch(uint id)
    {
        int index = options.Supplies.FindIndex(x => x.Item == id);
        if (index < 0) options.Supplies.Add(new(id, SupplyGroup.Item, 1));
        else if (options.Supplies[index].Minimum == 0) options.Supplies[index] = new(id, SupplyGroup.Item, 1);
        Edit();
    }
}
