using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Inventory.InventoryEventArgTypes;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using SentinelCore.Diagnostics;
using SentinelCore.UI;

namespace SentinelInventory;

internal sealed partial class Feature : IDisposable
{
    private readonly Settings options;
    private readonly Action save;
    private readonly GameReader reader = new();
    private readonly Catalog catalog;
    private readonly IFramework? framework;
    private readonly IClientState? client;
    private readonly IPlayerState? player;
    private readonly IGameInventory? inventory;
    private readonly ICondition? conditions;
    private readonly INotificationManager? notifications;
    private readonly IUnlockState? unlocks;
    private readonly ICallGateProvider<string>? readiness;
    private readonly SentinelSignals? signals;
    private readonly HashSet<(uint, SupplyGroup)> activeAlerts = [];
    private readonly List<Bag> transient = [];
    private long nextRead, nextCheck, nextWrite;
    private bool pendingSave, wasAtBell, disposed, failed;
    private volatile bool dirty = true, forceAnalysis;
    private volatile string warning = "", summary = Waiting;
    private const string Waiting = "Inventory unavailable";
    private ulong character;
    private string localId = "";
    private Observation? observation;
    private Report report = new();
    private List<Bag> remembered = [];
    private string status = "Waiting for all four inventory bags";

    public Feature(Settings settings, Action save, IDalamudPluginInterface? pi, IFramework? framework, IClientState? client,
        IPlayerState? player, IDataManager? data, IGameInventory? inventory, ICondition? conditions,
        INotificationManager? notifications, IUnlockState? unlocks)
    {
        options = settings;
        this.save = save;
        this.framework = framework;
        this.client = client;
        this.player = player;
        this.inventory = inventory;
        this.conditions = conditions;
        this.notifications = notifications;
        this.unlocks = unlocks;
        catalog = new(data, unlocks);
        if (pi == null) return;
        try
        {
            signals = new(pi, SignalSource.Inventory);
            var ipc = pi.GetIpcProvider<string>("Sentinel.SentinelInventory.Readiness.v1");
            ipc.RegisterFunc(() => warning);
            readiness = ipc;
        }
        catch { /* Optional Hub and diagnostics channels. */ }
        if (client != null) client.Logout += OnLogout;
        if (inventory != null) inventory.InventoryChangedRaw += Changed;
        if (unlocks != null) unlocks.Unlock += Unlocked;
        if (framework != null) framework.Update += Tick;
    }

    public string Summary() => summary;
    public void ExtraDraw() { }

    public bool Command(string args)
    {
        if (string.Equals(args.Trim(), "refresh", StringComparison.OrdinalIgnoreCase))
        {
            Refresh();
            return true;
        }
        options.Page = args.Trim().ToLowerInvariant() switch
        {
            "overview" => 0, "search" => 1, "review" => 2, "protection" => 3, "supplies" => 4, "analysis" => 5, "history" => 6, _ => options.Page
        };
        return false;
    }

    private void Changed(IReadOnlyCollection<InventoryEventArgs> _) => dirty = true;
    private void Unlocked(Lumina.Excel.RowRef _) => Refresh();
    private void Refresh()
    {
        forceAnalysis = true;
        dirty = true;
    }
    private void OnLogout(int type, int code) => Reset();

    private void Tick(IFramework _)
    {
        var now = Environment.TickCount64;
        if (disposed || now < nextCheck) return;
        nextCheck = now + 400;
        if (pendingSave && now >= nextWrite) Save();
        try
        {
            if (client?.IsLoggedIn != true || player?.IsLoaded != true || player.ContentId == 0)
            {
                if (character != 0) Reset();
                return;
            }
            if (conditions?[ConditionFlag.BetweenAreas] == true || conditions?[ConditionFlag.BetweenAreas51] == true)
            {
                if (observation != null) Unavailable("Waiting for the new area");
                reader.Reset();
                dirty = true;
                return;
            }
            if (character != player.ContentId)
            {
                Reset();
                character = player.ContentId;
                localId = Observation.LocalId(character, options.LocalKey);
                SelectStorage();
            }
            bool atBell = conditions?[ConditionFlag.OccupiedSummoningBell] == true;
            if (atBell != wasAtBell) { dirty = true; wasAtBell = atBell; }
            CheckNeeds(now);
            if (now < nextRead && !dirty) return;
            dirty = false;
            // Inventory events are coalesced. Bell transitions need a short poll even if storage is unchanged.
            nextRead = now + (atBell ? 1200 : 15000);
            nextCheck = now + 900;
            var snapshot = reader.Read(character, atBell, now);
            if (snapshot == null)
            {
                Unavailable("Waiting for all four inventory bags");
                nextRead = now + 1800;
                return;
            }
            if (options.RememberStorage)
            {
                if (snapshot.MergeInto(remembered, observation == null))
                {
                    if (remembered.Count > 0) options.Storage[localId] = remembered;
                    pendingSave = true;
                }
            }
            if (!forceAnalysis && observation != null && observation.SameContents(snapshot))
            {
                checkedUtc = snapshot.SeenUtc;
                stockIndex?.UpdateTime(checkedUtc);
                if(options.TrackChanges && ledger!=null && (ledger.Space.Count==0 || (checkedUtc-ledger.Space[^1].Utc).TotalMinutes>=5))
                { ledger.Track(null,snapshot,report.Free,options.RememberStorage);pendingSave=true; }
                status = $"Checked {snapshot.SeenUtc.ToLocalTime():HH:mm:ss}";
                return;
            }
            forceAnalysis = false;
            Publish(snapshot, Analyzer.Build(snapshot, remembered, options, catalog.Lookup, catalog.Unlocked, catalog.GroupKnown, reservations));
            failed = false;
        }
        catch
        {
            Unavailable("Inventory unavailable · retrying");
            if (!failed) signals?.Emit(SignalKind.Warning);
            failed = true;
            nextRead = now + 5000;
        }
    }

    private void SelectStorage()
    {
        if (!options.RememberStorage) { remembered = transient; return; }
        if (options.Storage.TryGetValue(localId, out var cached)) { remembered = cached; return; }
        remembered = [];
    }

    internal void Publish(Observation snapshot, Report next)
    {
        ObserveLedger(snapshot,next);
        checkedUtc = snapshot.SeenUtc;
        stockIndex = null;
        observation = snapshot;
        report = next;
        status = $"Updated {snapshot.SeenUtc.ToLocalTime():HH:mm:ss}";
        summary = $"{next.Free} free slots · {next.Count(Finding.Review)} to review\n{next.Low} low supplies";
        var message = next.Warning();
        warning = options.WarnHub ? message : "";
        var lows = next.Supplies.Where(x => x.Low).Select(s => (s.Watch.Item, s.Watch.Group)).ToHashSet();
        var newAlert = !lows.IsSubsetOf(activeAlerts);
        // Missing data cannot clear an active alert and retrigger a notification on the next good sample.
        activeAlerts.RemoveWhere(key => !next.Supplies.Any(x => (x.Watch.Item, x.Watch.Group) == key && (x.Low || x.Count == null)));
        activeAlerts.UnionWith(lows);
        if (!newAlert) return;
        signals?.Emit(SignalKind.SupplyLow, lows.Count);
        if (options.Notifications && notifications != null)
        {
            try { notifications.AddNotification(new Notification { Title = "Sentinel Inventory", Content = message, Type = NotificationType.Warning }); }
            catch { /* A missing notification service should never suppress the local warning. */ }
        }
    }

    private void Unavailable(string note)
    {
        stockIndex = null;
        observation = null;
        report = new();
        status = note;
        summary = Waiting;
        warning = "";
    }

    private void Reset()
    {
        if (pendingSave) Save();
        Unavailable("Waiting for all four inventory bags");
        reader.Reset();
        ResetLedger();
        character = 0;
        localId = "";
        activeAlerts.Clear();
        remembered = [];
        transient.Clear();
        Refresh();
        query = "";
        selected = null;
    }

    private void Save()
    {
        nextWrite = Environment.TickCount64 + 30000;
        try { save(); pendingSave = false; }
        catch { pendingSave = true; }
    }

    private void Edit()
    {
        Refresh();
        if (!options.WarnHub) warning = "";
        Save();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (framework != null) framework.Update -= Tick;
        if (inventory != null) inventory.InventoryChangedRaw -= Changed;
        if (unlocks != null) unlocks.Unlock -= Unlocked;
        if (client != null) client.Logout -= OnLogout;
        DisconnectStock();
        try { readiness?.UnregisterFunc(); } catch { }
        signals?.Dispose();
        Reset();
    }
}
