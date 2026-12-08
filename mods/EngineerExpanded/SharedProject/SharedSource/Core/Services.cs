using Barotrauma.Plugins;

namespace EngineerExpanded.Core;

/// <summary>
/// Barotrauma plugin services retrieved once for this plugin assembly.
/// </summary>
public static class Services
{
    public static readonly IDebugConsole DebugConsole = PluginServiceProvider.GetService<IDebugConsole>();
    public static readonly IHarmonyProvider HarmonyProvider = PluginServiceProvider.GetService<IHarmonyProvider>();
    public static readonly IGameNetwork GameNetwork = PluginServiceProvider.GetService<IGameNetwork>();
    public static readonly ISettingsService Settings = PluginServiceProvider.GetService<ISettingsService>();
    public static readonly ISimpleHookService Hooks = PluginServiceProvider.GetService<ISimpleHookService>();
    public static readonly IContentPackageRetrievalService ContentPackage = PluginServiceProvider.GetService<IContentPackageRetrievalService>();
}
