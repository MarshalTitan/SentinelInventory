using Dalamud.Bindings.ImGui;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using SentinelCore.UI;
using SentinelCore.Ipc;
using System.Text.Json;
using static SentinelCore.UI.Obsidian;

namespace SentinelInventory;

public sealed record ItemChange(DateTime Utc, uint Item, Quality Quality, string Location, long Change, bool Remote, string Source="Unconfirmed");
public sealed record CapacitySample(DateTime Utc,int Free);
public sealed class Ledger
{
    public List<ItemChange> Changes {get;set;}=[];
    public List<CapacitySample> Space {get;set;}=[];
    public Dictionary<uint,int> Prices {get;set;}=[];
    internal static IEnumerable<ItemChange> Differences(Observation before,Observation after,bool remember)
    {
        // Missing, newly opened and closed storage gives no evidence of a transfer.
        var pairs=before.Loaded.Where(b=>remember || !b.Remote)
            .Select(b=>(Old:b,New:after.Loaded.FirstOrDefault(x=>b.SameLocation(x))))
            .Where(p=>p.New!=null).GroupBy(p=>(p.Old.Area,p.Old.Owner));
        foreach(var group in pairs)
        {
            var row=group.First().Old;
            var place=row.Owner>0?$"{row.Area} {row.Owner}":row.Area.ToString();
            var items=group.SelectMany(p=>p.Old.Items.Select(s=>(s.Item,s.Quality,Delta:-(long)s.Quantity))
                .Concat(p.New!.Items.Select(s=>(s.Item,s.Quality,Delta:(long)s.Quantity))));
            foreach(var entry in items.GroupBy(i=>(i.Item,i.Quality)))
            {
                long delta=entry.Sum(d=>d.Delta);
                if(delta!=0)yield return new(after.SeenUtc,entry.Key.Item,entry.Key.Quality,place,delta,row.Remote);
            }
        }
    }
    internal void Track(Observation? before,Observation after,int free,bool remember)
    {
        if(before!=null)Changes.InsertRange(0,Differences(before,after,remember));
        if(Changes.Count>4000)Changes.RemoveRange(4000,Changes.Count-4000);
        if(Space.Count==0 || Space[^1].Free!=free || (after.SeenUtc-Space[^1].Utc).TotalMinutes>=5)
            Space.Add(new(after.SeenUtc,free));
        if(Space.Count>720)Space.RemoveRange(0,Space.Count-720);
    }
    internal double? Forecast(DateTime now)
    {
        var recent=Space.Where(x=>x.Utc<=now && (now-x.Utc).TotalMinutes<=60).ToArray();
        if(recent.Length<3 || (now-recent[^1].Utc).TotalMinutes>6)return null;
        var elapsed=(recent[^1].Utc-recent[0].Utc).TotalMinutes;
        int used=recent[0].Free-recent[^1].Free;
        return elapsed>=5 && used>0?recent[^1].Free*elapsed/used:null;
    }
    internal static int Saved(int stacks,long total,int size,Quality q) =>
        q==Quality.Collectable || size<=1 || total<=0 ? 0 : (int)Math.Max(0,stacks-(total+size-1)/size);
    internal static bool Match(ItemChange c,string name,string filter,int minimum,int direction)
    {
        if(Math.Abs(c.Change)<minimum || direction==1 && c.Change<0 || direction==2 && c.Change>0)return false;
        var s=$"{c.Utc.ToLocalTime():yyyy-MM-dd HH:mm:ss} {name} {c.Location} {c.Quality} {c.Source}";
        return filter.Split(' ',StringSplitOptions.RemoveEmptyEntries).All(x=>x[0]=='#'?x=="#"+c.Item:s.Contains(x,StringComparison.OrdinalIgnoreCase));
    }
}

internal sealed partial class Feature
{
    private IDalamudPluginInterface? bridge;
    internal GameIcons? Icons;
    private ICallGateProvider<uint,int>? estimates;
    private PlanningPort? planning;
    private ICallGateProvider<string>? qualityStock;
    private const string PluginId="SentinelInventory";
    private readonly Dictionary<uint,string> reservations=[];
    private string[] connected=[];
    private long checkNeeds;
    private Ledger? ledger;
    private string historyFilter="",analysisFilter="",comparison="",notice="";
    private int historyStart,historyMinimum,historyDirection,analysisStart,marketUnit;
    private uint analysisItem;
    private bool clearLog;
    private record ClientRow(int Slot,int Nq,int Hq,long ObservedUnix);
    private record Evidence(long At,uint Item,int Change,string Source);
    private record Look(bool Notifications,bool WarnHub,int ProtectGil);
    private void ConnectLedger(IDalamudPluginInterface pi,Action reveal)
    {
        bridge=pi;
        try
        {
            planning=new(pi,PluginId,Suggest,id=>Eligible && id is >0 and <500000 && catalog.Lookup(id).Known && OpenSearch(id,reveal),
                ()=>JsonSerializer.Serialize(new Look(options.Notifications,options.WarnHub,options.ProtectGil)),Restore);
            estimates=pi.GetIpcProvider<uint,int>("Sentinel.SentinelInventory.Estimate.v1");
            estimates.RegisterFunc(id=>Eligible && ledger?.Prices.GetValueOrDefault(id) is int value && value>0?value:-1);
            qualityStock=pi.GetIpcProvider<string>("Sentinel.SentinelInventory.QualityStock.v1");
            qualityStock.RegisterFunc(()=>!Eligible || observation==null || dirty?"":QualityJson(report,checkedUtc,options.RememberStorage));
        }
        catch { /* Local use remains independent. */ }
    }
    private bool Restore(string json,bool apply)
    {
        try
        {
            using var doc=JsonDocument.Parse(json);
            var root=doc.RootElement;
            if(root.EnumerateObject().Count()!=3 || root.GetProperty("Notifications").ValueKind is not (JsonValueKind.True or JsonValueKind.False)
                || root.GetProperty("WarnHub").ValueKind is not (JsonValueKind.True or JsonValueKind.False)
                || root.GetProperty("ProtectGil").GetInt32() is <1 or >999999999)return false;
            var l=JsonSerializer.Deserialize<Look>(json)!;
            if(apply){options.Notifications=l.Notifications; options.WarnHub=l.WarnHub; options.ProtectGil=l.ProtectGil;Edit();}
            return true;
        }catch{return false;}
    }
    private IEnumerable<ActivityOffer> Suggest()
    {
        if(!Eligible || observation==null || dirty)yield break;
        if(report.Free<=12)yield return new("Daily","Review inventory space",$"{report.Free} bag slots free","Make room before gathering or running duties",5,report.Free<=4?99:75,60);
        if(report.Low>0)yield return new("Daily","Review supply shortages",$"{report.Low} watched supplies below minimum","Plan restocking before the next activity",5,65,55,report.Low);
    }
    internal static string QualityJson(Report report, DateTime utc,bool cache) =>
        JsonSerializer.Serialize(report.Rows.SelectMany(r=>r.Locations.Where(l=>cache||!l.Cached)
            .Select(l=>(r.Item.Id,r.Quality,l))).GroupBy(x=>(x.Id,x.l.Name,x.l.Cached)).Select(g=>new{
                Item=g.Key.Id,Nq=g.Where(x=>x.Quality==Quality.NQ).Sum(x=>x.l.Quantity),
                Hq=g.Where(x=>x.Quality==Quality.HQ).Sum(x=>x.l.Quantity),
                Collectable=g.Where(x=>x.Quality==Quality.Collectable).Sum(x=>x.l.Quantity),
                Location=g.Key.Name,ObservedUnix=new DateTimeOffset(g.Key.Cached?g.Min(x=>x.l.SeenUtc):utc).ToUnixTimeSeconds(),g.Key.Cached}));
    private T? Pull<T>(string endpoint) where T:class
    {
        try
        {
            var gate=bridge?.GetIpcSubscriber<string>(endpoint);
            if(gate?.HasFunction==true && gate.InvokeFunc() is {Length:>0 and <=262144} s)return JsonSerializer.Deserialize<T>(s);
        }catch{}
        return null;
    }
    private void CheckNeeds(long now)
    {
        if(now<checkNeeds || bridge==null)return;
        checkNeeds=now+5000;
        var seen=new Dictionary<uint,string>();
        var sources=new List<string>();
        foreach(var plugin in new[]{"Workshop","Goals","Exchange","Glamour","Leves","Atlas"})
        {
            if(Pull<Dictionary<uint,int>>($"Sentinel.Sentinel{plugin}.Needs.v1") is not {} items)continue;
            sources.Add(plugin);
            foreach(var (id,count) in items.Where(i=>i.Key is >0 and <500000 && i.Value>0).Take(4096))
                seen[id]=(seen.TryGetValue(id,out var s)?s+" · ":"")+plugin+" ×"+count;
        }
        connected=sources.ToArray();
        if(seen.Count!=reservations.Count||seen.Any(p=>reservations.GetValueOrDefault(p.Key)!=p.Value))
        {
            reservations.Clear();foreach(var pair in seen)reservations.Add(pair.Key,pair.Value);
            Refresh();
        }
        if(ledger==null || !options.TrackChanges)return;
        var receipts=new List<Evidence>();
        foreach(var source in new[]{"Workshop","Exchange"})
            if(Pull<Evidence[]>($"Sentinel.Sentinel{source}.Evidence.v1") is {} evidence)
                receipts.AddRange(evidence.Where(r=>r!=null && r.Source is "Synthesis" or "Gathering" or "Exchange" or "Appraisal"));
        if(Attach(ledger.Changes,receipts,DateTime.UtcNow))pendingSave=true;
    }
    private static bool Attach(List<ItemChange> changes,List<Evidence> evidence,DateTime now)
    {
        bool touched=false;
        foreach(var r in evidence)
        {
            var candidates=changes.TakeWhile(c=>(now-c.Utc).TotalSeconds<30)
                .Where(c=>c.Item==r.Item && c.Change==r.Change && (c.Location is "Inventory" or "Currency" or "Crystals") &&
                    Math.Abs(new DateTimeOffset(c.Utc).ToUnixTimeMilliseconds()-(double)r.At)<=2500).Take(2).ToArray();
            if(candidates.Length!=1 || candidates[0].Source!="Unconfirmed")continue;
            var c=candidates[0];
            if(evidence.Count(e=>e.Item==c.Item&&e.Change==c.Change&&Math.Abs(new DateTimeOffset(c.Utc).ToUnixTimeMilliseconds()-(double)e.At)<=2500)!=1)continue;
            changes[changes.IndexOf(c)]=c with { Source=r.Source+" receipt match" };
            touched=true;
        }
        return touched;
    }
    private void ObserveLedger(Observation snapshot,Report next)
    {
        if(localId=="" || !options.TrackChanges)return;
        if(!options.Ledgers.TryGetValue(localId,out ledger))options.Ledgers[localId]=ledger=new();
        ledger.Track(observation,snapshot,next.Free,options.RememberStorage);
        pendingSave=true;
    }
    private void ResetLedger()
    {
        checkNeeds=0;ledger=null;reservations.Clear();connected=[];
        historyFilter=analysisFilter=comparison=notice="";
        historyStart=historyMinimum=historyDirection=analysisStart=marketUnit=0;
        analysisItem=0;clearLog=false;
    }
    private string replacement="";
    private string ReplacementCost(uint item)
    {
        const string missing="No verified gil offer. Check other currencies in Exchange.";
        try
        {
            var gate=bridge?.GetIpcSubscriber<string,string>(Production.VendorOrder);
            if(gate?.HasFunction!=true)return "Enable Exchange for vendor costs.";
            var reply=gate.InvokeFunc(JsonSerializer.Serialize(new{Op="vendors",Item=item,Currency=1,Offset=0}));
            if(reply is not {Length: >0 and <=262144})return missing;
            using var doc=JsonDocument.Parse(reply,new(){MaxDepth=12});
            var root=doc.RootElement;
            if(root.GetProperty("Status").GetString()!="Completed")return missing;
            foreach(var row in root.GetProperty("Rows").EnumerateArray())
            {
                if(row.GetProperty("Item").GetUInt32()!=item || row.GetProperty("Currency").GetUInt32()!=1)continue;
                long cost=row.GetProperty("Cost").GetInt64(),yieldCount=row.GetProperty("Yield").GetInt64();
                if(cost>0 && yieldCount>0)return $"NPC replacement · {cost:N0} gil for {yieldCount:N0} · {cost/(double)yieldCount:N2} each";
            }
        }
        catch { }
        return missing;
    }
    private void Compare(uint item)
    {
        replacement=ReplacementCost(item);
        analysisItem=item;marketUnit=ledger?.Prices.GetValueOrDefault(item)??0;
        comparison="Roster comparison unavailable";
        try
        {
            var gate=bridge?.GetIpcSubscriber<uint,string>("Sentinel.SentinelRoster.Compare.v1");
            if(gate?.HasFunction!=true || gate.InvokeFunc(item) is not {Length:>0 and <64000} json)return;
            var rows=JsonSerializer.Deserialize<ClientRow[]>(json)?.Where(x=>x.Nq>0 || x.Hq>0).Take(8).ToArray();
            comparison=rows is {Length:>0}?string.Join(" · ",rows.Select(x=>$"Slot {x.Slot}  NQ {x.Nq}  HQ {x.Hq}  {DateTimeOffset.FromUnixTimeSeconds(x.ObservedUnix).LocalDateTime:g}")):"No duplicates reported by other clients";
        }catch{}
    }
}
