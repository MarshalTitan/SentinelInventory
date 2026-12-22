using System.Text.Json;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace SentinelInventory;

internal readonly record struct StockRow(string Location, long Count, long ObservedUnix);

// Build one item index lazily for the current observation. Keep remote and
// carried bags distinct. Every quality for one base item contributes to its total.
internal sealed class StockIndex
{
    private readonly Dictionary<uint,List<Location>> index = [];
    private DateTime checkedAt;
    private readonly Dictionary<uint,string> payload = [];
    internal StockIndex(Report report, DateTime checkedUtc, bool includeRemembered)
    {
        checkedAt = checkedUtc;
        foreach (var row in report.Rows)
        {
            if (!index.TryGetValue(row.Item.Id, out var list)) index[row.Item.Id] = list = [];
            foreach (var location in row.Locations)
                if (!location.Cached || includeRemembered) list.Add(location);
        }
    }
    internal void UpdateTime(DateTime current)
    {
        if (current == checkedAt) return;
        checkedAt = current;
        payload.Clear();
    }
    internal string Fetch(uint id)
    {
        if (id is 0 or >= 500000) return "";
        if (!index.TryGetValue(id, out var records)) return "[]";
        if (payload.TryGetValue(id, out var json)) return json;
        List<StockRow> rows = [];
        foreach (var location in records.GroupBy(x => x.Name))
        {
            var timestamp = location.Min(x => x.Cached ? x.SeenUtc : checkedAt);
            long count = location.Sum(x => x.Quantity);
            if (count <= 0 || timestamp <= DateTime.UnixEpoch) continue;
            rows.Add(new(location.Key, count, new DateTimeOffset(timestamp.ToUniversalTime()).ToUnixTimeSeconds()));
        }
        payload[id] = json = JsonSerializer.Serialize(rows);
        return json;
    }
}

internal sealed partial class Feature
{
    private ICallGateProvider<uint,string>? stock;
    private ICallGateProvider<uint,bool>? lookup;
    private StockIndex? stockIndex;
    private DateTime checkedUtc;
    private bool lastRemember;
    private bool Eligible => !disposed && framework?.IsInFrameworkUpdateThread == true &&
        client?.IsLoggedIn == true && player?.IsLoaded == true && character != 0 && player.ContentId == character &&
        conditions?[ConditionFlag.BetweenAreas] != true && conditions?[ConditionFlag.BetweenAreas51] != true;

    internal void ConnectStock(IDalamudPluginInterface pi, Action reveal)
    {
        try
        {
            ConnectLedger(pi,reveal);
            var endpoint = pi.GetIpcProvider<uint,string>("Sentinel.SentinelInventory.Stock.v1");
            endpoint.RegisterFunc(id =>
            {
                if (!Eligible || observation == null || dirty || id is 0 or >= 500000) return "";
                if (lastRemember != options.RememberStorage) stockIndex = null;
                lastRemember = options.RememberStorage;
                stockIndex ??= new StockIndex(report, checkedUtc, lastRemember);
                return stockIndex.Fetch(id);
            });
            stock = endpoint;
        }
        catch { /* Optional. Inventory remains available. */ }
        try
        {
            var endpoint = pi.GetIpcProvider<uint,bool>("Sentinel.SentinelInventory.Lookup.v1");
            endpoint.RegisterFunc(id => Eligible && id is > 0 and < 500000 && catalog.Lookup(id).Known && OpenSearch(id, reveal));
            lookup = endpoint;
        }
        catch { /* Optional. Inventory remains available. */ }
    }
    internal bool OpenSearch(uint id, Action reveal)
    {
        if (disposed || id is 0 or >= 500000) return false;
        options.Page = 1;
        offset = searchFilter = 0;
        query = $"#{id}";
        selected = null;
        confirmClear = false;
        reveal();
        return true;
    }
    internal string SearchText => query;
    private void DisconnectStock()
    {
        try { estimates?.UnregisterFunc(); } catch { }
        try { planning?.Dispose(); } catch { }
        try { qualityStock?.UnregisterFunc(); } catch { }
        try { stock?.UnregisterFunc(); } catch { }
        try { lookup?.UnregisterFunc(); } catch { }
    }
}
