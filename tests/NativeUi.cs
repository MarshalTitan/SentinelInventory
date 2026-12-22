using System.Numerics;
using Dalamud.Bindings.ImGui;
using SentinelCore.UI;

namespace SentinelInventory;

internal static class NativeUi
{
    public static unsafe void Run(Action<bool, string> check)
    {
        var context = ImGui.CreateContext();
        try
        {
            var io = ImGui.GetIO();
            io.IniFilename = null;
            io.LogFilename = null;
            io.DeltaTime = 1f / 60;
            io.Fonts.AddFontDefault();
            check(io.Fonts.Build(), "Build native atlas");
            var prefs = new Settings();
            using var feature = Demo.Create(prefs);
            int frames = 0;
            using var panel = new SentinelPanel(prefs, "Sentinel Inventory", feature.Pages, () => { }, (page, canvas) =>
            {
                feature.Draw(page, canvas);
                frames++;
            }) { Open = true };
            foreach (var (width, height, scale) in new[] { (1920, 1080, 1f), (2560, 1440, 1.25f), (3840, 2160, 2f) })
            foreach (var theme in new[] { 0, 1, 2, 3, 4, 5 })
            foreach (var page in feature.Pages)
            foreach (var mini in new[] { false, true, false })
            {
                int before = frames;
                prefs.Page = page.Id;
                prefs.Minimized = mini;
                prefs.Theme = theme;
                io.DisplaySize = new Vector2(width, height);
                io.FontGlobalScale = scale;
                ImGui.NewFrame();
                int colors = context.ColorStack.Size, vars = context.StyleVarStack.Size;
                panel.Draw();
                check(context.ColorStack.Size == colors && context.StyleVarStack.Size == vars && !ObsidianStyle.Active,
                    "Style stack balanced across visibility and theme changes");
                ImGui.Render();
                check(frames - before == (mini ? 0 : 1), "Minimize and restore visibility");
            }
        }
        finally { ImGui.DestroyContext(context); }
    }
}
