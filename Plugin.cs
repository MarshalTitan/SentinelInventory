using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using SentinelCore.UI;

namespace SentinelInventory;

public sealed class Plugin : IDalamudPlugin
{
    private readonly Feature feature;
    private readonly SentinelHost host;

    public Plugin(IDalamudPluginInterface pi, ICommandManager commands,
        IFramework framework,
        IClientState clientState,
        IPlayerState playerState,
        IDataManager dataManager,
        IGameInventory gameInventory,
        ICondition condition,
        INotificationManager notificationManager,
        IUnlockState unlockState, ITextureProvider textures)
    {
        var settings = pi.GetPluginConfig() as Settings ?? new Settings();
        void Save() => pi.SavePluginConfig(settings);
        feature = new Feature(settings, Save, pi, framework, clientState, playerState, dataManager, gameInventory, condition, notificationManager, unlockState);
        try
        {
            host = new SentinelHost(pi, commands, "SentinelInventory", "Sentinel Inventory", "/sinventory",
                settings, Save, feature.Pages, feature.Draw, feature.ExtraDraw, feature.Command,
                feature.Summary);
            feature.Icons=new(textures,dataManager);
            feature.ConnectStock(pi, host.Reveal);
        }
        catch { feature.Dispose(); throw; }
    }

    public void Dispose()
    {
        try { host.Dispose(); }
        finally { feature.Dispose(); }
    }
}
