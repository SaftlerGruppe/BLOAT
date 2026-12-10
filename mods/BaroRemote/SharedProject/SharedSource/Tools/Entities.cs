using System.Globalization;
using System.Text.Json.Nodes;
using Barotrauma;
using Barotrauma.Items.Components;
using Microsoft.Xna.Framework;

namespace BaroRemote.Tools;

/// <summary>
/// Finds entities, filters them and describes them as JSON. Main thread only.
/// </summary>
public static class Entities
{
    public const string FilterSchemaProperties = """
        "kind":{"type":"string","enum":["item","character","hull","structure","submarine"],"description":"What to look for. structure = walls and the other structures with a collider (the ones wall upgrades and wall damage apply to)."},
        "prefab":{"type":"string","description":"Exact prefab identifier: item identifier (e.g. oxygentank), character species (e.g. human, crawler), structure identifier. Case-insensitive."},
        "tag":{"type":"string","description":"Items only: a tag the item has (e.g. weldingfuel)."},
        "name":{"type":"string","description":"Case-insensitive part of the display name (character name, room name, submarine name)."},
        "team":{"type":"string","description":"Characters only: Team1 (the crew), Team2, FriendlyNPC or None (monsters)."},
        "job":{"type":"string","description":"Characters only: job identifier (e.g. mechanic)."},
        "alive":{"type":"boolean","description":"Characters only: true = living, false = dead."},
        "hull":{"type":"integer","description":"Items and characters: entity id of the hull (room) they are in."},
        "container":{"type":"integer","description":"Items only: entity id of the item or character whose inventory directly holds the item."},
        "submarine":{"type":["integer","string"],"description":"Items, characters, hulls and structures: only those that belong to this submarine, by entity id or \"main\" for the main submarine. Docked shuttles and drones are other submarines and do not match."},
        "near":{"type":"integer","description":"Entity id to measure radius from."},
        "radius":{"type":"number","description":"With near: maximum distance in world units (100 units = 1 m)."}
        """;

    public static Entity Require(int id)
    {
        Entity? entity = id is > 0 and <= ushort.MaxValue ? Entity.FindEntityByID((ushort)id) : null;
        if (entity == null || entity.Removed)
        {
            throw new ToolException($"No entity with id {id}. Entity ids change between rounds: look it up again with world_list.");
        }
        return entity;
    }

    public static T Require<T>(int id, string what) where T : Entity
        => Require(id) as T ?? throw new ToolException($"Entity {id} is not {what} (it is a {Kind(Require(id))}).");

    public static string Kind(Entity entity) => entity switch
    {
        Item => "item",
        Character => "character",
        Hull => "hull",
        Structure => "structure",
        Submarine => "submarine",
        _ => entity.GetType().Name.ToLowerInvariant(),
    };

    /// <summary>All entities that pass the filter, in the game's own order.</summary>
    /// <summary>What a filter may hold; "offset" and "limit" belong to world_list, which passes its arguments as the filter.</summary>
    private static readonly string[] FilterKeys =
        ["id", "kind", "prefab", "tag", "name", "team", "job", "alive", "hull", "container", "submarine", "near", "radius", "offset", "limit"];

    public static List<Entity> Select(JsonObject filter)
    {
        // A misspelt key would be skipped and the filter would match more than it says.
        if (filter.Select(p => p.Key).FirstOrDefault(k => !FilterKeys.Contains(k)) is { } unknown)
        {
            throw new ToolException($"Unknown filter key \"{unknown}\". Keys: {string.Join(", ", FilterKeys.Take(FilterKeys.Length - 2))}.");
        }

        if (Args.Has(filter, "id"))
        {
            return [Require(Args.Int(filter, "id", 0))];
        }

        string kind = Args.Str(filter, "kind")?.ToLowerInvariant()
            ?? throw new ToolException("A filter needs \"kind\" (item, character, hull, structure or submarine) or an \"id\".");

        string? prefab = Args.Str(filter, "prefab");
        string? tag = Args.Str(filter, "tag");
        string? name = Args.Str(filter, "name");
        string? team = Args.Str(filter, "team");
        string? job = Args.Str(filter, "job");
        bool? alive = Args.Bool(filter, "alive");
        Hull? hull = Args.Has(filter, "hull") ? Require<Hull>(Args.Int(filter, "hull", 0), "a hull") : null;
        Entity? container = Args.Has(filter, "container") ? Require(Args.Int(filter, "container", 0)) : null;
        Entity? near = Args.Has(filter, "near") ? Require(Args.Int(filter, "near", 0)) : null;
        Submarine? submarine = Args.Has(filter, "submarine") ? RequireSubmarine(filter["submarine"]) : null;
        float radius = (float)(Args.Num(filter, "radius") ?? 500);

        CharacterTeamType? teamType = null;
        if (team != null)
        {
            if (!Enum.TryParse(team, ignoreCase: true, out CharacterTeamType parsed))
            {
                throw new ToolException($"Unknown team \"{team}\". Use Team1, Team2, FriendlyNPC or None.");
            }
            teamType = parsed;
        }

        bool NearEnough(Entity e) => near == null || Vector2.DistanceSquared(e.WorldPosition, near.WorldPosition) <= radius * radius;
        bool NameMatches(string? candidate) => name == null || (candidate != null && candidate.Contains(name, StringComparison.OrdinalIgnoreCase));
        bool InSubmarine(Entity e) => submarine == null || e.Submarine == submarine;

        var result = new List<Entity>();
        switch (kind)
        {
            case "item":
                foreach (Item item in Item.ItemList)
                {
                    if (item.Removed) { continue; }
                    if (prefab != null && item.Prefab.Identifier != prefab) { continue; }
                    if (tag != null && !item.HasTag(tag.ToIdentifier())) { continue; }
                    if (!NameMatches(item.Name)) { continue; }
                    if (hull != null && item.CurrentHull != hull) { continue; }
                    if (container != null && item.ParentInventory?.Owner != container) { continue; }
                    if (!InSubmarine(item)) { continue; }
                    if (!NearEnough(item)) { continue; }
                    result.Add(item);
                }
                break;

            case "character":
                foreach (Character character in Character.CharacterList)
                {
                    if (character.Removed) { continue; }
                    if (prefab != null && character.SpeciesName != prefab) { continue; }
                    if (!NameMatches(character.Name)) { continue; }
                    if (teamType != null && character.TeamID != teamType) { continue; }
                    if (job != null && character.Info?.Job?.Prefab?.Identifier != job) { continue; }
                    if (alive != null && character.IsDead == alive) { continue; }
                    if (hull != null && character.CurrentHull != hull) { continue; }
                    if (!InSubmarine(character)) { continue; }
                    if (!NearEnough(character)) { continue; }
                    result.Add(character);
                }
                break;

            case "hull":
                foreach (Hull h in Hull.HullList)
                {
                    if (h.Removed) { continue; }
                    if (!NameMatches(h.DisplayName?.Value) && !NameMatches(h.RoomName)) { continue; }
                    if (!InSubmarine(h)) { continue; }
                    if (!NearEnough(h)) { continue; }
                    result.Add(h);
                }
                break;

            case "structure":
                // WallList holds every structure whose prefab has a collider: the walls the game's own wall
                // upgrades go through (Submarine.GetWalls). Background decorations are left out.
                foreach (Structure structure in Structure.WallList)
                {
                    if (structure.Removed) { continue; }
                    if (prefab != null && structure.Prefab.Identifier != prefab) { continue; }
                    if (!NameMatches(structure.Name)) { continue; }
                    if (!InSubmarine(structure)) { continue; }
                    if (!NearEnough(structure)) { continue; }
                    result.Add(structure);
                }
                break;

            case "submarine":
                foreach (Submarine sub in Submarine.Loaded)
                {
                    if (sub.Removed) { continue; }
                    if (!NameMatches(sub.Info?.Name)) { continue; }
                    if (!NearEnough(sub)) { continue; }
                    result.Add(sub);
                }
                break;

            default:
                throw new ToolException($"Unknown kind \"{kind}\". Use item, character, hull, structure or submarine.");
        }
        return result;
    }

    /// <summary>A submarine given by entity id, or "main" for the main submarine.</summary>
    public static Submarine RequireSubmarine(JsonNode? node)
    {
        if (node is JsonValue value)
        {
            if (value.TryGetValue(out int id)) { return Require<Submarine>(id, "a submarine"); }
            if (value.TryGetValue(out string? text))
            {
                if (text.Equals("main", StringComparison.OrdinalIgnoreCase))
                {
                    return Submarine.MainSub ?? throw new ToolException("There is no main submarine. Is a round running?");
                }
                if (int.TryParse(text, out int parsed)) { return Require<Submarine>(parsed, "a submarine"); }
            }
        }
        throw new ToolException($"\"submarine\" must be an entity id or \"main\", not {node?.ToJsonString() ?? "null"}.");
    }

    public static JsonObject Summary(Entity entity)
    {
        var json = new JsonObject { ["id"] = (int)entity.ID, ["kind"] = Kind(entity) };
        switch (entity)
        {
            case Item item:
                json["prefab"] = item.Prefab.Identifier.Value;
                json["name"] = item.Name;
                json["condition"] = JsonUtil.R(item.Condition);
                json["position"] = JsonUtil.Vec(item.WorldPosition);
                if (item.CurrentHull is { } itemHull) { json["hull"] = (int)itemHull.ID; }
                if (item.ParentInventory?.Owner is { } owner) { json["container"] = (int)owner.ID; }
                if (item.Submarine is { } itemSub) { json["submarine"] = (int)itemSub.ID; }
                break;

            case Character character:
                json["species"] = character.SpeciesName.Value;
                json["name"] = character.Name;
                if (character.Info?.Job?.Prefab is { } jobPrefab) { json["job"] = jobPrefab.Identifier.Value; }
                json["team"] = character.TeamID.ToString();
                json["dead"] = character.IsDead;
                json["vitality"] = JsonUtil.R(character.Vitality);
                json["position"] = JsonUtil.Vec(character.WorldPosition);
                if (character.CurrentHull is { } characterHull) { json["hull"] = (int)characterHull.ID; }
                json["control"] = character.IsPlayer ? "player" : character.IsBot ? "bot" : "ai";
                break;

            case Hull hull:
                json["name"] = hull.DisplayName?.Value ?? hull.RoomName;
                json["water_percentage"] = JsonUtil.R(hull.WaterPercentage);
                json["oxygen_percentage"] = JsonUtil.R(hull.OxygenPercentage);
                json["position"] = JsonUtil.Vec(hull.WorldPosition);
                if (hull.Submarine is { } hullSub) { json["submarine"] = (int)hullSub.ID; }
                break;

            case Structure structure:
                json["prefab"] = structure.Prefab.Identifier.Value;
                json["name"] = structure.Name;
                json["max_health"] = JsonUtil.R(structure.MaxHealth);
                json["position"] = JsonUtil.Vec(structure.WorldPosition);
                if (structure.Submarine is { } structureSub) { json["submarine"] = (int)structureSub.ID; }
                break;

            case Submarine sub:
                json["name"] = sub.Info?.Name;
                json["type"] = sub.Info?.Type.ToString();
                json["team"] = sub.TeamID.ToString();
                json["position"] = JsonUtil.Vec(sub.WorldPosition);
                json["main"] = sub == Submarine.MainSub;
                break;
        }
        return json;
    }

    // --- Properties ---------------------------------------------------------------------------

    /// <summary>
    /// The object a property name refers to: the entity itself, or one of an item's components.
    /// </summary>
    /// <param name="component">Component class name such as "Powered" or "Reactor", optionally "Name#index".</param>
    public static ISerializableEntity PropertyOwner(Entity entity, string? component)
    {
        if (string.IsNullOrEmpty(component))
        {
            return entity as ISerializableEntity
                ?? throw new ToolException($"A {Kind(entity)} has no serializable properties.");
        }

        if (entity is not Item item)
        {
            throw new ToolException($"Only items have components, entity {entity.ID} is a {Kind(entity)}.");
        }

        string name = component;
        int index = 0;
        int hash = component.IndexOf('#');
        if (hash > 0 && int.TryParse(component[(hash + 1)..], out index)) { name = component[..hash]; }

        List<ItemComponent> matches = item.Components
            .Where(c => c.GetType().Name.Equals(name, StringComparison.OrdinalIgnoreCase) || c.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (index < 0 || index >= matches.Count)
        {
            string available = string.Join(", ", item.Components.Select(c => c.GetType().Name).Distinct());
            throw new ToolException($"Item {item.ID} ({item.Prefab.Identifier}) has no component \"{component}\". Components: {available}.");
        }
        return matches[index];
    }

    public static SerializableProperty RequireProperty(ISerializableEntity owner, string property)
    {
        if (owner.SerializableProperties != null && owner.SerializableProperties.TryGetValue(property.ToIdentifier(), out SerializableProperty? found))
        {
            return found;
        }
        throw new ToolException($"\"{owner.Name}\" ({owner.GetType().Name}) has no property \"{property}\". Use world_get to list its properties.");
    }

    /// <summary>
    /// Reads a named value of an entity for assertions: first a few computed values the game keeps
    /// outside its serializable properties, then the serializable properties.
    /// </summary>
    public static JsonNode? ReadValue(Entity entity, string? component, string property)
    {
        if (string.IsNullOrEmpty(component) && TryReadComputed(entity, property, out JsonNode? computed))
        {
            return computed;
        }

        ISerializableEntity owner = PropertyOwner(entity, component);
        SerializableProperty found = RequireProperty(owner, property);
        try
        {
            return ValueToJson(GetValueQuietly(found, owner));
        }
        catch (Exception e)
        {
            throw new ToolException($"Property {found.Name} of \"{owner.Name}\" cannot be read: {e.Message}");
        }
    }

    /// <summary>
    /// Reads a property the way <c>SerializableProperty.GetValue</c> does, but lets a throwing getter throw.
    /// </summary>
    /// <remarks>
    /// The game's GetValue reports a throwing getter with <c>DebugConsole.ThrowError</c> and returns false. Some
    /// getters throw on purpose: <c>Character.Wallet</c> does in singleplayer. Listing a character's properties
    /// there logged an error for a value nobody asked for, which fails a scenario and, on a client, opened the
    /// console and paused the game.
    /// </remarks>
    private static object? GetValueQuietly(SerializableProperty property, object owner)
    {
        try
        {
            return property.PropertyInfo.GetValue(owner);
        }
        catch (System.Reflection.TargetInvocationException e) when (e.InnerException != null)
        {
            throw e.InnerException;
        }
    }

    private static bool TryReadComputed(Entity entity, string property, out JsonNode? value)
    {
        string key = property.ToLowerInvariant();
        value = null;

        switch (key)
        {
            case "positionx": value = JsonUtil.R(entity.WorldPosition.X, 1); return true;
            case "positiony": value = JsonUtil.R(entity.WorldPosition.Y, 1); return true;
        }

        switch (entity)
        {
            case Character c:
                const string afflictionPrefix = "affliction.";
                const string skillPrefix = "skill.";
                if (key.StartsWith(afflictionPrefix))
                {
                    value = JsonUtil.R(c.CharacterHealth.GetAfflictionStrengthByIdentifier(key[afflictionPrefix.Length..].ToIdentifier()));
                    return true;
                }
                const string talentPrefix = "talent.";
                const string baseSkillPrefix = "baseskill.";
                if (key.StartsWith(baseSkillPrefix))
                {
                    // The level world_set sets; Skill.<id> adds what clothing and talents give (Character.GetSkillLevel).
                    value = JsonUtil.R(c.Info?.Job?.GetSkillLevel(key[baseSkillPrefix.Length..].ToIdentifier()) ?? 0);
                    return true;
                }
                if (key.StartsWith(skillPrefix))
                {
                    value = JsonUtil.R(c.GetSkillLevel(key[skillPrefix.Length..].ToIdentifier()));
                    return true;
                }
                if (key.StartsWith(talentPrefix))
                {
                    value = c.HasTalent(key[talentPrefix.Length..].ToIdentifier());
                    return true;
                }
                switch (key)
                {
                    case "vitality": value = JsonUtil.R(c.Vitality); return true;
                    case "maxvitality": value = JsonUtil.R(c.MaxVitality); return true;
                    case "healthpercentage": value = JsonUtil.R(c.HealthPercentage); return true;
                    case "isdead": case "dead": value = c.IsDead; return true;
                    case "isunconscious": value = c.IsUnconscious; return true;
                    case "isincapacitated": value = c.IsIncapacitated; return true;
                    case "oxygen": value = JsonUtil.R(c.Oxygen); return true;
                    case "bloodloss": value = JsonUtil.R(c.Bloodloss); return true;
                    case "bleeding": value = JsonUtil.R(c.Bleeding); return true;
                    case "stun": value = JsonUtil.R(c.Stun); return true;
                    case "team": value = c.TeamID.ToString(); return true;
                    case "job": value = c.Info?.Job?.Prefab?.Identifier.Value ?? ""; return true;
                    case "hull": value = (int)(c.CurrentHull?.ID ?? 0); return true;
                    case "order": value = c.GetCurrentOrderWithTopPriority()?.Identifier.Value ?? ""; return true;
                    case "orderoption": value = c.GetCurrentOrderWithTopPriority()?.Option.Value ?? ""; return true;
                    case "objective": value = CurrentObjective(c) ?? ""; return true;
                    case "objectivetype": value = Manager(c)?.CurrentObjective?.GetType().Name ?? ""; return true;
                    case "objectiveisorder": value = Manager(c) is { CurrentObjective: { } current } m && m.IsOrder(current); return true;
                    case "activeobjective": value = Manager(c)?.GetActiveObjective()?.DebugTag ?? ""; return true;
                    case "activeobjectivetype": value = Manager(c)?.GetActiveObjective()?.GetType().Name ?? ""; return true;
                    case "objectives": value = JoinObjectives(Manager(c)?.Objectives, o => o.Identifier.Value); return true;
                    case "objectivetypes": value = JoinObjectives(Manager(c)?.Objectives, o => o.GetType().Name); return true;
                    case "delayedobjectives": value = JoinObjectives(Manager(c)?.DelayedObjectives.Keys, o => o.Identifier.Value); return true;
                    case "delayedobjectivetypes": value = JoinObjectives(Manager(c)?.DelayedObjectives.Keys, o => o.GetType().Name); return true;
                    // The objectives the bot's orders are carried out by: tells which class runs an order even while
                    // its priority is 0 and something else is the current objective.
                    case "orderobjectivetypes": value = JoinObjectives(Manager(c)?.CurrentOrders.Select(static o => o.Objective).OfType<AIObjective>(), o => o.GetType().Name); return true;
                    case "selecteditem": value = (int)(c.SelectedItem?.ID ?? 0); return true;
                    case "inventorycount": value = c.Inventory?.AllItems.Count() ?? 0; return true;
                    case "talentcount": value = c.Info?.UnlockedTalents.Count ?? 0; return true;
                    case "talents": value = c.Info == null ? "" : string.Join(",", c.Info.UnlockedTalents.Select(t => t.Value).Order(StringComparer.Ordinal)); return true;
                }
                break;

            case MapEntity mapEntity when key.StartsWith(UpgradePrefix):
                // The level of a submarine upgrade on this item or wall; 0 when it has none.
                value = mapEntity.GetUpgrade(key[UpgradePrefix.Length..].ToIdentifier())?.Level ?? 0;
                return true;

            case Item item:
                switch (key)
                {
                    case "hull": value = (int)(item.CurrentHull?.ID ?? 0); return true;
                    case "container": value = (int)(item.ParentInventory?.Owner?.ID ?? 0); return true;
                    case "containedcount": value = item.ContainedItems.Count(); return true;
                    case "conditionpercentage": value = JsonUtil.R(item.ConditionPercentage); return true;
                    case "prefab": value = item.Prefab.Identifier.Value; return true;
                }
                break;

            case Submarine sub:
                switch (key)
                {
                    // Metres per second. A submarine nobody steers is rarely at rest; one held by lock_sub is.
                    case "speed": value = JsonUtil.R(sub.Velocity.Length(), 3); return true;
                    case "velocityx": value = JsonUtil.R(sub.Velocity.X, 3); return true;
                    case "velocityy": value = JsonUtil.R(sub.Velocity.Y, 3); return true;
                }
                break;

            case Hull hull:
                switch (key)
                {
                    case "waterpercentage": value = JsonUtil.R(hull.WaterPercentage); return true;
                    case "firecount": value = hull.FireSources.Count; return true;
                }
                break;
        }
        return false;
    }

    private const string UpgradePrefix = "upgrade.";

    public static string? CurrentObjective(Character character) => Manager(character)?.CurrentObjective?.DebugTag;

    public static AIObjectiveManager? Manager(Character character)
        => character.AIController is HumanAIController human ? human.ObjectiveManager : null;

    private static string JoinObjectives(IEnumerable<AIObjective>? objectives, Func<AIObjective, string> text)
        => objectives == null ? "" : string.Join(",", objectives.Select(text));

    /// <summary>
    /// One AI objective for world_get.
    /// </summary>
    /// <remarks>
    /// The identifier alone does not say what the bot is doing: the game renames an objective made
    /// from an order to the order's identifier (<c>AIObjectiveManager.CreateObjective</c>), and an
    /// autonomous objective of the same class keeps the class's own identifier. So the C# type and
    /// whether the objective is an order are given next to it.
    /// </remarks>
    public static JsonObject ObjectiveJson(AIObjectiveManager manager, AIObjective objective)
    {
        var json = new JsonObject
        {
            ["identifier"] = objective.Identifier.Value,
            ["type"] = objective.GetType().Name,
            ["priority"] = JsonUtil.R(objective.Priority, 1),
            ["is_order"] = manager.IsOrder(objective),
        };
        if (objective.DebugTag != objective.Identifier.Value) { json["debug_tag"] = objective.DebugTag; }
        if (!objective.Option.IsEmpty) { json["option"] = objective.Option.Value; }
        if (objective.CurrentSubObjective is { } sub)
        {
            json["sub_objective"] = sub.DebugTag;
            json["sub_objective_type"] = sub.GetType().Name;
        }
        return json;
    }

    public static JsonNode? ValueToJson(object? value) => value switch
    {
        null => null,
        bool b => b,
        float f => JsonUtil.R(f, 4),
        double d => JsonUtil.R(d, 4),
        int i => i,
        uint u => u,
        long l => l,
        ushort s => s,
        byte b => b,
        string s => s,
        Enum e => e.ToString(),
        Identifier id => id.Value,
        Vector2 v => XMLExtensions.Vector2ToString(v),
        Vector3 v => XMLExtensions.Vector3ToString(v),
        Vector4 v => XMLExtensions.Vector4ToString(v),
        Color c => c.ToStringHex(),
        Point p => XMLExtensions.PointToString(p),
        Rectangle r => XMLExtensions.RectToString(r),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString(),
    };

    /// <summary>All serializable properties of an object as JSON, optionally only those editable in the sub editor.</summary>
    public static JsonObject Properties(ISerializableEntity owner, bool editableOnly)
    {
        var json = new JsonObject();
        if (owner.SerializableProperties == null) { return json; }

        foreach (SerializableProperty property in owner.SerializableProperties.Values.OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            if (editableOnly && property.GetAttribute<Editable>() == null) { continue; }
            try
            {
                json[property.Name] = ValueToJson(GetValueQuietly(property, owner));
            }
            catch (Exception e)
            {
                // A getter of a half-initialized component may throw, and some throw on purpose
                // (Character.Wallet in singleplayer). One bad property must not hide the rest.
                json[property.Name] = $"<unreadable: {e.Message}>";
            }
        }
        return json;
    }
}
