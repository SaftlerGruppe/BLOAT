using Barotrauma;
using Barotrauma.Items.Components;
using CrewExpanded.Core;
using CrewExpanded.Core.Fabrication;

namespace CrewExpanded.Orders.Recycle;

/// <summary>
/// Which fabrication recipes refill an empty item, and which option covers them (docs/RECYCLE.md 2.1, R2, R3).
/// </summary>
/// <remarks>
/// <para>
/// A refill recipe makes an item out of an empty one of the same kind: one of its required items asks for an empty
/// item (<c>maxcondition</c> at most 0.1, <c>usecondition="false"</c>) and matches the recipe's own target. Recycle
/// recipes that turn an empty item into something else (e.g. an empty fuel rod into depleted fuel) aren't refills.
/// Found from the recipes themselves, so refills added by other mods work too.
/// </para>
/// <para>
/// An empty item is refilled into its own kind (R3): an empty coilgun box becomes a coilgun box, even though the box
/// recipes accept any empty box (tag <c>ammobox</c>).
/// </para>
/// </remarks>
public static class RefillRecipes
{
    /// <summary>A refill recipe and its requirement for the empty item.</summary>
    public readonly record struct Refill(FabricationRecipe Recipe, FabricationRecipe.RequiredItem Empty);

    private const float EmptyMaxCondition = 0.1f;
    private static readonly Identifier AmmoBoxTag = "ammobox".ToIdentifier();

    private static Dictionary<Identifier, List<Refill>>? byItem;

    /// <summary>Every refill recipe, by the identifier of the item it refills.</summary>
    public static IReadOnlyDictionary<Identifier, List<Refill>> All => byItem ??= Build();

    /// <summary>The refill recipes for <paramref name="prefab"/>, in a fixed order; empty if none.</summary>
    public static IReadOnlyList<Refill> For(ItemPrefab prefab)
    {
        return All.TryGetValue(prefab.Identifier, out var refills) ? refills : [];
    }

    /// <summary>Whether <paramref name="item"/> is empty enough for one of its refill recipes.</summary>
    public static bool IsEmpty(Item item)
    {
        return For(item.Prefab).Any(refill => refill.Empty.IsConditionSuitable(item.ConditionPercentage));
    }

    /// <summary>Whether the order's option covers refilling items of <paramref name="prefab"/>.</summary>
    public static bool Covers(RecycleKind option, ItemPrefab prefab)
    {
        return option == RecycleKind.All || KindOf(prefab) == option;
    }

    /// <summary>
    /// The narrowest option an item falls under (RQ3): ammunition by category Weapon or an ammo tag (defense bot ammo
    /// has neither a parsable category nor the Weapon one), tool fuel by category Fuel with Equipment (welding and
    /// incendium fuel tanks; oxygenite tanks are diving gear, fuel rods aren't equipment), everything else only under All.
    /// </summary>
    public static RecycleKind KindOf(ItemPrefab prefab)
    {
        if (prefab.Category.HasFlag(MapEntityCategory.Weapon) || prefab.Tags.Contains(AmmoBoxTag)
            || prefab.Tags.Any(tag => tag.Value.EndsWith("ammo", StringComparison.OrdinalIgnoreCase)))
        {
            return RecycleKind.Ammo;
        }
        if (prefab.Category.HasFlag(MapEntityCategory.Fuel) && prefab.Category.HasFlag(MapEntityCategory.Equipment))
        {
            return RecycleKind.ToolFuel;
        }
        return RecycleKind.All;
    }

    private static Dictionary<Identifier, List<Refill>> Build()
    {
        var found = new Dictionary<Identifier, List<Refill>>();
        foreach (ItemPrefab prefab in ItemPrefab.Prefabs)
        {
            foreach (FabricationRecipe recipe in prefab.FabricationRecipes.Values.OrderBy(recipe => recipe.RecipeHash))
            {
                if (FindEmptyRequirement(recipe) is not FabricationRecipe.RequiredItem empty) { continue; }
                if (!found.TryGetValue(prefab.Identifier, out var list)) { found[prefab.Identifier] = list = new List<Refill>(); }
                list.Add(new Refill(recipe, empty));
            }
        }
        return found;
    }

    private static FabricationRecipe.RequiredItem? FindEmptyRequirement(FabricationRecipe recipe)
    {
        ItemPrefab target;
        try { target = recipe.TargetItem; }
        catch (KeyNotFoundException) { return null; }
        return recipe.RequiredItems.FirstOrDefault(required => !required.UseCondition
            && required.MaxCondition <= EmptyMaxCondition
            && required.ItemPrefabs.Contains(target));
    }

    public static void ClearCache() => byItem = null;
}
