using Barotrauma.Plugins;

namespace CrewExpanded.Core;

/// <summary>
/// The game's plugin services, fetched once.
/// </summary>
/// <remarks>
/// <see cref="PluginServiceProvider"/> hands each plugin its own service instances, identified by the calling
/// assembly, so these must be fetched from code in this assembly. The game cleans them up when the plugin unloads.
/// </remarks>
public static class Services
{
    public static readonly IDebugConsole DebugConsole = PluginServiceProvider.GetService<IDebugConsole>();
    public static readonly ISettingsService Settings = PluginServiceProvider.GetService<ISettingsService>();
    public static readonly IAIObjectiveRegistrar AIObjectiveRegistrar = PluginServiceProvider.GetService<IAIObjectiveRegistrar>();
    public static readonly ISimpleHookService Hooks = PluginServiceProvider.GetService<ISimpleHookService>();
    public static readonly IHarmonyProvider HarmonyProvider = PluginServiceProvider.GetService<IHarmonyProvider>();
}
