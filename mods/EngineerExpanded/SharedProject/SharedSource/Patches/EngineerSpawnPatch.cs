using Barotrauma;
using EngineerExpanded.Core;
using HarmonyLib;

namespace EngineerExpanded.Patches;

/// <summary>
/// Gives newly spawned Engineers the EngineerExpanded Multimeter alongside their vanilla starting gear,
/// avoiding campaign round-reload duplicates and vanilla Jobs.xml overrides.
/// </summary>
[HarmonyPatch]
internal static class EngineerSpawnPatch
{
    private static readonly Identifier EngineerJobId = "engineer".ToIdentifier();

    [HarmonyPatch(typeof(Job), nameof(Job.GiveJobItems))]
    [HarmonyPostfix]
    private static void GiveEngineerMultimeter(Job __instance, Character character)
    {
        if (GameMain.NetworkMember is { IsClient: true }) { return; }
        if (character == null || character.Removed || character.Inventory == null) { return; }
        if (__instance?.Prefab?.Identifier != EngineerJobId) { return; }

        if (character.Inventory.FindItemByIdentifier(ItemIds.Multimeter, recursive: true) != null)
        {
            return;
        }

        if (MapEntityPrefab.FindByIdentifier(ItemIds.Multimeter) is not ItemPrefab multimeterPrefab)
        {
            return;
        }

        var multimeter = new Item(multimeterPrefab, character.Position, null);
#if SERVER
        if (GameMain.Server != null && Entity.Spawner != null)
        {
            Entity.Spawner.CreateNetworkEvent(new EntitySpawner.SpawnEntity(multimeter));
        }
#endif
        character.Inventory.TryPutItem(multimeter, null, multimeter.AllowedSlots);
    }
}
