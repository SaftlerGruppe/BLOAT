using Barotrauma;
using Barotrauma.Items.Components;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Core.Fabrication;

/// <summary>
/// Fabricators a bot may use, the recipes they run, and the ingredients aboard for them (docs/RECYCLE.md 2.1, 2.2, R8).
/// Shared by Recycle and a later Fabricate order.
/// </summary>
public static class Recipes
{
    /// <summary>Why no fabricator is usable right now, for what the bot says.</summary>
    public enum FabricatorProblem { None, NoFabricator, NoPower, Busy }

    /// <summary>
    /// Every fabricator in the bot's usable subs (its own and docked ones, never outposts or wrecks) it may work:
    /// interactable, accessible, not ignored by bots.
    /// </summary>
    public static List<Fabricator> FindFabricators(Character character)
    {
        var found = new List<Fabricator>();
        foreach (Item item in Item.ItemList)
        {
            if (item.Removed || item.GetComponent<Fabricator>() is not Fabricator fabricator) { continue; }
            if (fabricator.InputContainer?.Inventory == null || fabricator.OutputContainer?.Inventory == null) { continue; }
            if (!ItemQueries.IsInUsableSub(item, character)) { continue; }
            if (item.IgnoreByAI(character) || !item.IsInteractable(character) || !item.HasAccess(character)) { continue; }
            found.Add(fabricator);
        }
        return found;
    }

    /// <summary>
    /// Whether the bot may start something on <paramref name="fabricator"/> now: not running, powered, not used by a
    /// player or another character, not claimed by another bot.
    /// </summary>
    public static FabricatorProblem CheckFree(Fabricator fabricator, Character character)
    {
        if (fabricator.IsActive) { return FabricatorProblem.Busy; }
        if (TargetReservations.IsReservedByOther(fabricator.Item, character)) { return FabricatorProblem.Busy; }
        if (UsedByOther(fabricator, character) != null) { return FabricatorProblem.Busy; }
        // An idle fabricator draws nothing; HasPower reads the grid's voltage (always true without power consumption).
        if (!fabricator.HasPower) { return FabricatorProblem.NoPower; }
        return FabricatorProblem.None;
    }

    /// <summary>Someone else with the fabricator open (a player at its screen), or <c>null</c>.</summary>
    public static Character? UsedByOther(Fabricator fabricator, Character character)
    {
        return Character.CharacterList.FirstOrDefault(other => other != character && !other.Removed && !other.IsDead
            && (other.SelectedItem == fabricator.Item || other.SelectedSecondaryItem == fabricator.Item));
    }

    /// <summary>
    /// Whether <paramref name="fabricator"/> holds <paramref name="recipe"/> and the bot may run it: the same filter as
    /// the fabricator's own recipe list (suitable fabricators), no money, no traitor recipes, a recipe anyone has if one
    /// is needed (public <see cref="Fabricator.MissingRequiredRecipe"/>), and an input with a slot per requirement.
    /// </summary>
    public static bool CanRun(Fabricator fabricator, FabricationRecipe recipe, Character character)
    {
        if (recipe.SuitableFabricatorIdentifiers.Length > 0
            && !recipe.SuitableFabricatorIdentifiers.Any(id => fabricator.Item.Prefab.Identifier == id || fabricator.Item.HasTag(id)))
        {
            return false;
        }
        if (recipe.RequiredMoney > 0 || recipe.HideForNonTraitors) { return false; }
        // As vanilla checks (Fabricator.OnItemLoaded): one slot per requirement, since several of one kind stack.
        if (recipe.RequiredItems.Length > fabricator.InputContainer.Capacity) { return false; }
        return !fabricator.MissingRequiredRecipe(recipe, character);
    }

    /// <summary>Whether the output has room for what the recipe makes (StartFabricating's own check).</summary>
    public static bool OutputHasRoom(Fabricator fabricator, FabricationRecipe recipe)
    {
        return fabricator.OutputContainer.Inventory.CanProbablyBePut(recipe.TargetItem, recipe.OutCondition * recipe.TargetItem.Health);
    }

    /// <summary>Whether <paramref name="item"/> counts for <paramref name="required"/> (kind and condition), as vanilla checks.</summary>
    public static bool Matches(FabricationRecipe.RequiredItem required, Item item)
    {
        return required.MatchesItem(item) && required.IsConditionSuitable(item.ConditionPercentage);
    }

    /// <summary>
    /// Whether a bot may take <paramref name="item"/> as an ingredient: in the sub's storage (cabinets, crates, toolboxes),
    /// lying loose, or waiting in the input of an idle fabricator. Never from someone's hands or inventory, a turret
    /// loader, a refiller, a running fabricator or a deconstructor, never anything stolen or claimed by another bot.
    /// </summary>
    public static bool IsTakeable(Item item, Character character)
    {
        if (item.Removed || item.IgnoreByAI(character) || TargetReservations.IsReservedByOther(item, character)) { return false; }
        if (ItemQueries.IsHeldByCharacter(item)) { return false; }
        if (character.IsOnPlayerTeam && item.Illegitimate) { return false; }
        if (!ItemQueries.IsInUsableSub(item, character)) { return false; }
        if (item.Container is not Item container)
        {
            // Loose: only inside the sub.
            return item.CurrentHull != null && item.GetComponent<Pickable>() != null;
        }
        if (InIdleFabricatorInput(item)) { return true; }
        return IsInStorage(container);
    }

    /// <summary>Whether <paramref name="container"/> and everything around it is plain storage bots may take from.</summary>
    public static bool IsInStorage(Item container)
    {
        for (Item? current = container; current != null; current = current.Container)
        {
            if (!ItemQueries.IsPlainStorage(current)) { return false; }
            if (current.HasTag(Tags.DontTakeItems) || current.HasTag(Tags.DontTakeItemsUnlessEmergency)) { return false; }
            if (current.GetComponent<Fabricator>() != null || current.GetComponent<Deconstructor>() != null) { return false; }
        }
        return true;
    }

    /// <summary>In the input of a fabricator that isn't running: left by a player or an earlier job.</summary>
    public static bool InIdleFabricatorInput(Item item)
    {
        return item.Container?.GetComponent<Fabricator>() is Fabricator fabricator
            && !fabricator.IsActive && item.ParentInventory == fabricator.InputContainer.Inventory;
    }

    /// <summary>
    /// Picks the ingredients for <paramref name="recipe"/> from <paramref name="candidates"/> (in order of preference),
    /// leaving out the requirements in <paramref name="skip"/> (e.g. the empty item, chosen by the caller). One item never
    /// serves two requirements. The most restrictive requirements go first, as in Fabricator.CanBeFabricated.
    /// </summary>
    /// <returns>The ingredients, or <c>null</c> with the requirements that couldn't be met in <paramref name="missing"/>.</returns>
    public static List<Item>? PickIngredients(FabricationRecipe recipe, IReadOnlyList<Item> candidates,
        IReadOnlyCollection<FabricationRecipe.RequiredItem>? skip, IReadOnlyCollection<Item>? alreadyUsed,
        out List<FabricationRecipe.RequiredItem> missing)
    {
        missing = new List<FabricationRecipe.RequiredItem>();
        var used = new HashSet<Item>(alreadyUsed ?? []);
        var picked = new List<Item>();
        foreach (FabricationRecipe.RequiredItem required in recipe.RequiredItems
            .Where(required => skip == null || !skip.Contains(required))
            .OrderBy(required => required.ItemPrefabs.Count())
            .ThenByDescending(required => required.Amount))
        {
            int found = 0;
            foreach (Item candidate in candidates)
            {
                if (found >= required.Amount) { break; }
                if (used.Contains(candidate) || !Matches(required, candidate)) { continue; }
                used.Add(candidate);
                picked.Add(candidate);
                found++;
            }
            if (found < required.Amount) { missing.Add(required); }
        }
        return missing.Count == 0 ? picked : null;
    }

    /// <summary>
    /// Every item a bot could use as an ingredient for one of <paramref name="recipe"/>'s requirements, those already in
    /// <paramref name="fabricator"/>'s input first, then the nearest to it.
    /// </summary>
    public static List<Item> IngredientCandidates(FabricationRecipe recipe, Fabricator fabricator, Character character)
    {
        Vector2 at = fabricator.Item.WorldPosition;
        return Item.ItemList
            .Where(item => recipe.RequiredItems.Any(required => Matches(required, item)))
            .Where(item => IsTakeable(item, character))
            .OrderBy(item => item.ParentInventory == fabricator.InputContainer.Inventory ? 0 : 1)
            .ThenBy(item => Vector2.DistanceSquared((item.RootContainer ?? item).WorldPosition, at))
            .ToList();
    }

    /// <summary>A readable name for a requirement: the item, or the first item with the tag.</summary>
    public static string Describe(FabricationRecipe.RequiredItem required)
    {
        // object.ToString is declared nullable; both kinds of RequiredItem (by identifier, by tag) override it and never return null.
        string name = required.FirstMatchingPrefab?.Name.Value ?? required.ToString() ?? "an item";
        return required.Amount > 1 ? $"{required.Amount}x {name}" : name;
    }
}
