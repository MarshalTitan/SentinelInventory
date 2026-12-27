using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;

namespace SentinelInventory;

internal sealed partial class Feature
{
    private void History(ObsidianCanvas c)
    {
        c.Cursor(6,84);
        var enabled=options.TrackChanges;
        if(ImGui.Checkbox("Keep the last 4,000 observed changes",ref enabled))
        { options.TrackChanges=enabled; Edit(); }
        c.Cursor(6,136);
        ImGui.SetNextItemWidth((c.Width-12)*c.Scale);
        if(ImGui.InputTextWithHint("##where","Item, #ID, source, storage or YYYY-MM-DD",ref historyFilter,112))historyStart=0;
        c.Cursor(6,191);
        ImGui.SetNextItemWidth((c.Width*.42f)*c.Scale);
        if(ImGui.Combo("##direction",ref historyDirection,new[]{"All changes","Received","Removed"},3))historyStart=0;
        ImGui.SameLine();
        ImGui.SetNextItemWidth((c.Width*.29f)*c.Scale);
        if(ImGui.InputInt("Min qty",ref historyMinimum)) { historyMinimum=Math.Clamp(historyMinimum,0,999999999);historyStart=0; }
        c.Text("Only matching plugin receipts suggest a source. Gaps stay unconfirmed.",6,258,18,c.Width-12,Silver);
        var rows=ledger?.Changes.Where(x=>Ledger.Match(x,catalog.Lookup(x.Item).Name,historyFilter,historyMinimum,historyDirection)).ToArray()??[];
        Pager(c,288,ref historyStart,rows.Length);
        float y=342;
        foreach(var change in rows.Skip(historyStart).Take(PageSize))
        {
            c.Fill(0,y,c.Width,91,Panel,9,passive:true);
            c.Text(catalog.Lookup(change.Item).Name+"  ·  "+change.Quality,14,y+24,21,c.Width-180,Ink,true);
            c.Text(change.Change.ToString("+#,0;-#,0;0"),c.Width-164,y+24,22,148,change.Change<0?Gold:Mint,align:1);
            c.Text($"{change.Utc.ToLocalTime():yyyy-MM-dd HH:mm:ss}  ·  {change.Location}",14,y+51,17,c.Width-28,Silver);
            c.Text(change.Source,14,y+74,17,c.Width-28,Silver);
            y+=101;
        }
        if(c.Button("clear-log",clearLog?"Confirm clear":"Clear item history",0,y,218,40))
        {
            if(clearLog){ledger?.Changes.Clear();ledger?.Space.Clear();Save();}
            clearLog=!clearLog;
        }
        if(clearLog&&c.Button("keep-log","Cancel",240,y,120,40))clearLog=false;
        c.At(0,0,c.Width,y+65).Finish();
    }

    private void Analysis(ObsidianCanvas c)
    {
        float y=87;
        void Text(string value,uint color=Silver)
        { c.Text(value,8,y,19,c.Width-16,color);y+=33; }
        var forecast=ledger?.Forecast(DateTime.UtcNow);
        Text($"Free slots · {(observation==null?"Unknown":report.Free.ToString())}   /   "+
            (forecast.HasValue?$"Estimated full in {forecast:N0} minutes at recent pace":"No reliable fill trend"),Mint);
        var bags=(observation?.Loaded??[]).Concat(remembered.Where(r=>observation?.Loaded.Any(b=>b.SameLocation(r))!=true))
            .Where(b=>b.Area==Area.Retainer).GroupBy(b=>b.Owner)
            .Select(g=>new{Id=g.Key,Used=g.Sum(b=>b.Items.Length),Slots=g.Count()*35,At=g.Min(b=>b.SeenUtc)})
            .OrderBy(b=>b.Used/(double)b.Slots).ToArray();
        foreach(var bag in bags) Text($"Retainer {bag.Id} · {bag.Used}/{bag.Slots} slots observed · {bag.At.ToLocalTime():g}");
        Text(bags.FirstOrDefault(b=>b.Used<b.Slots) is {} best ? $"Review Retainer {best.Id} for space. Verify before moving items." : "Open each retainer to update space estimates.");
        Text("Needs received · "+(connected.Length==0?"none":string.Join(", ",connected)));
        Text("No known use only reflects loaded sources. Cleanup is read-only.",Gold);
        if(analysisItem!=0)
        {
            Text(catalog.Lookup(analysisItem).Name,Ink);
            Text(replacement,Silver);
            if(c.Button("replaceCost","Find vendors",4,y,215,40))
            {
                try
                {
                    var search=bridge?.GetIpcSubscriber<uint,bool>(SentinelCore.Ipc.Production.VendorSearch);
                    if(search?.HasFunction!=true || !search.InvokeFunc(analysisItem))replacement="Check Exchange availability and item coverage.";
                }catch {replacement="Vendor search unavailable.";}
            }
            y+=48;
            foreach(var line in comparison.Split(" · "))Text(line);
            c.Cursor(6,y);ImGui.SetNextItemWidth(c.Width*.4f*c.Scale);
            if(ImGui.InputInt("Est. gil each",ref marketUnit))marketUnit=Math.Clamp(marketUnit,0,999999999);
            y+=47;
            if(ledger!=null && c.Button("savequote","Save estimate",4,y,190,40))
            { if(marketUnit>0)ledger.Prices[analysisItem]=marketUnit;else ledger.Prices.Remove(analysisItem);Save(); }
            if(c.Button("closequote","Close",210,y,125,40))analysisItem=0;
            y+=61;
        }
        c.Cursor(6,y);ImGui.SetNextItemWidth((c.Width-12)*c.Scale);
        if(ImGui.InputTextWithHint("##analysis","Search item, #ID, duplicate, merge, need or no known use",ref analysisFilter,84))analysisStart=0;
        y+=60;
        var joined=report.Rows.Select(r=>{
            var slots=Ledger.Saved(r.Locations.Sum(l=>l.Stacks),r.Total,r.Item.MaxStack,r.Quality);
            var note=reservations.TryGetValue(r.Item.Id,out var need)?"Need · "+need:
                r.Shields.Length>0?r.Shields[0]:r.Item.Material?"Crafting material":"No known use";
            string duplicate=r.Findings.HasFlag(Finding.Duplicates)?"Duplicate · ":"";
            var hint=slots>0?$"Merge · up to {slots} slots · ":duplicate;
            return (row:r,note:hint+note,slots);
        }).Where(x=>x.row.Matches(analysisFilter.Trim(),Finding.All)||x.note.Contains(analysisFilter.Trim(),StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(x=>x.slots).ThenByDescending(x=>reservations.ContainsKey(x.row.Item.Id)).ToArray();
        Pager(c,y,ref analysisStart,joined.Length);y+=55;
        foreach(var (r,note,slots) in joined.Skip(analysisStart).Take(PageSize))
        {
            c.Fill(0,y,c.Width,95,Panel,9);
            c.Text($"{r.Item.Name}  ·  {r.Quality} ×{r.Total:N0}",12,y+20,21,c.Width-25,Ink,true);
            c.Text(note,12,y+47,18,c.Width-25,slots>0?Mint:Silver);
            var estimate=ledger?.Prices.GetValueOrDefault(r.Item.Id)??0;
            c.Text((estimate>0?$"Estimated {estimate*r.Total:N0} gil":"No market estimate")+"  ·  Compare clients and edit price",12,y+73,17,c.Width-25,Silver);
            if(c.Hit($"compare{r.Item.Id}-{r.Quality}",0,y,c.Width,95))Compare(r.Item.Id);
            y+=103;
        }
        if(c.Button("report-analysis","Report Issue",5,y,180,42))notice=bridge!=null&&PlanningPort.Report(bridge,PluginId)?"Review in Rewind":"Enable Rewind";
        c.Text(notice,203,y+21,18,c.Width-208,Silver);
        c.At(0,0,c.Width,y+68).Finish();
    }
}
