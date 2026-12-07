using Barotrauma.Plugins;

namespace BaroRemote.Core;

/// <summary>
/// Barotrauma plugin services retrieved once from this assembly.
/// </summary>
/// <remarks>
/// <see cref="PluginServiceProvider"/> scopes each service instance to the calling plugin assembly
/// and cleans them up automatically when the plugin unloads.
/// </remarks>
public static class Services
{
    public static readonly IDebugConsole DebugConsole = PluginServiceProvider.GetService<IDebugConsole>();
    public static readonly IHarmonyProvider HarmonyProvider = PluginServiceProvider.GetService<IHarmonyProvider>();
    public static readonly ISimpleHookService Hooks = PluginServiceProvider.GetService<ISimpleHookService>();
    public static readonly ISettingsService Settings = PluginServiceProvider.GetService<ISettingsService>();
}
