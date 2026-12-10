using System.Globalization;
using System.Text.Json.Nodes;
using Barotrauma;
using Barotrauma.Items.Components;
using Barotrauma.Networking;
using BaroRemote.Core;
using Microsoft.Xna.Framework;

namespace BaroRemote.Tools;

/// <summary>Tools that read and change the entities of the running round.</summary>
public static class WorldTools
{
    public static ToolDef[] Create() =>
    [
        ToolDef.Sync(
            "world_list",
            "Lists entities of the running round that pass a filter: items, characters, hulls (rooms), structures (walls) or submarines. " +
            "Returns short summaries (id, prefab or species, name, position, hull, and for characters team, vitality, " +
            "dead) plus total and next_offset for paging. Use it to find entity ids for the other world_ tools; " +
            "always filter items by prefab, tag, hull, container or submarine, a submarine has thousands of items.",
            $$"""
            {"type":"object","properties":{
              {{Entities.FilterSchemaProperties}},
              "offset":{"type":"integer","minimum":0,"default":0},
              "limit":{"type":"integer","minimum":1,"maximum":200,"default":50}
            },"required":["kind"],"additionalProperties":false}
            """,
            List),

        ToolDef.Sync(
            "world_get",
            "Returns the details of one entity. Items: summary, tags, contained items, the item's serializable " +
            "properties and each component with its properties. Characters: health (vitality, oxygen, afflictions), " +
            "inventory, job, skills, team and AI state: the current order and objective (ai.objective is the objective's " +
            "identifier, which for an order is the order's identifier; ai.objective_type is its C# class and " +
            "ai.objective_is_order tells an order from an autonomous objective), ai.orders, ai.objectives (all autonomous " +
            "objectives with identifier, type and priority) and ai.delayed_objectives, and the unlocked talents. Hulls: water, " +
            "oxygen, fires and properties. Structures (walls): health of each section and properties. Items and structures " +
            "also list their submarine upgrades. Property names returned here are the ones world_set and assertions accept.",
            """
            {"type":"object","properties":{
              "id":{"type":"integer","description":"Entity id from world_list."},
              "properties":{"type":"string","enum":["all","editable","none"],"default":"all","description":"Which serializable properties to include. editable = only those the submarine editor can change (these are the ones world_set syncs in multiplayer)."},
              "component":{"type":"string","description":"Items only: return just this component (class name such as Powered, Reactor, ItemContainer)."}
            },"required":["id"],"additionalProperties":false}
            """,
            Get),

        ToolDef.Sync(
            "world_set",
            "Sets a serializable property of an entity, or of one component of an item, to a value. The value is parsed " +
            "like the game's XML attributes (numbers, true/false, \"x,y\" vectors, enum names). Instead of a value, " +
            "\"scale\" multiplies a number property by a factor, each entity from its own current value (1.08 = +8 %). " +
            "On a character, property skill.<identifier> sets a skill and skill.all every skill of its job (value: a level " +
            "or \"max\" = 100, or scale). Returns the old and the new value, and how the change reaches multiplayer " +
            "clients: \"entity_event\" (editable item properties are sent to clients), \"by_game\" (the game syncs this " +
            "value itself, e.g. item Condition and skills) or \"server_only\". Target one entity by id, or several with " +
            "filter and match=all (capped by max; over the cap nothing is changed).",
            $$"""
            {"type":"object","properties":{
              {{TargetSchemaProperties}},
              "component":{"type":"string","description":"Items only: component class name (e.g. Powered). Omit to set a property of the item itself. Use Name#1 for the second component of the same class."},
              "property":{"type":"string","description":"Property name as shown by world_get, case-insensitive. Characters also: skill.<identifier> or skill.all."},
              "value":{"type":["string","number","boolean"],"description":"New value. Give this or scale."},
              "scale":{"type":"number","exclusiveMinimum":0,"description":"Instead of value: multiply the current value of a number property (or a skill) by this factor."}
            },"required":["property"],"additionalProperties":false}
            """,
            Set, mutating: true),

        ToolDef.Async(
            "world_spawn",
            "Spawns an item or a character by prefab identifier and returns its summary with the new entity id. " +
            "Items go to a world position, the centre of a hull, or into the inventory of a character or container item. " +
            "Characters: use prefab \"human\" with an optional job for a crew bot, or a species name such as crawler for a " +
            "monster; without a place, humans appear at a crew spawn point in the main submarine and monsters at an " +
            "enemy spawn point outside. Needs a running round. In multiplayer the spawn is synced to clients.",
            """
            {"type":"object","properties":{
              "kind":{"type":"string","enum":["item","character"]},
              "prefab":{"type":"string","description":"Item identifier (e.g. oxygentank) or character species (human, crawler, ...)."},
              "at":{"type":"object","properties":{"x":{"type":"number"},"y":{"type":"number"}},"required":["x","y"],"description":"World position."},
              "hull":{"type":"integer","description":"Entity id of a hull: spawn at its centre."},
              "inventory":{"type":"integer","description":"Items only: entity id of a character or container item that receives the item. Fails if the item does not fit (the game would leave it on the floor)."},
              "condition":{"type":"number","description":"Items only: starting condition."},
              "job":{"type":"string","description":"Humans only: job identifier (captain, engineer, mechanic, securityofficer, medicaldoctor, assistant)."},
              "team":{"type":"string","description":"Characters only: Team1 (crew, default for humans), Team2, FriendlyNPC or None."},
              "add_to_crew":{"type":"boolean","default":true,"description":"Humans only: add the character to the crew list so it takes orders."},
              "name":{"type":"string","description":"Humans only: character name."}
            },"required":["kind","prefab"],"additionalProperties":false}
            """,
            Spawn, mutating: true, maxSeconds: 10),

        ToolDef.Async(
            "world_remove",
            "Removes an item or a character from the round (synced to multiplayer clients). Returns once the entity is gone. " +
            "Target one entity by id, or several with filter and match=all (capped by max; over the cap nothing is removed). " +
            "The game reuses the ids of removed entities for later spawns: do not keep an id after removing its entity.",
            $$"""{"type":"object","properties":{ {{TargetSchemaProperties}} },"additionalProperties":false}""",
            Remove, mutating: true, maxSeconds: 10),

        ToolDef.Sync(
            "character_order",
            "Controls an AI character in a minimal way. action=order gives a crew bot a vanilla or modded order by its " +
            "identifier (e.g. repairsystems, operatereactor, follow, wait; options and targets as in the game's command " +
            "interface). action=dismiss clears its orders. action=move_to sends a bot to a hull or position and makes " +
            "it wait there. action=interact makes the character select or use an item directly. action=teleport " +
            "moves any character instantly. An order counts like a player's order: the bot may change what a device " +
            "is set to (steer with navigatetodestination sets the autopilot's destination). Check the outcome with " +
            "world_get (ai.order, ai.objective) after game_tick.",
            """
            {"type":"object","properties":{
              "character":{"type":"integer","description":"Entity id of the character."},
              "action":{"type":"string","enum":["order","dismiss","move_to","interact","teleport"]},
              "order":{"type":"string","description":"action=order: order identifier."},
              "option":{"type":"string","description":"action=order: order option (e.g. powerup for operatereactor), if the order has options."},
              "target":{"type":"integer","description":"order/interact: entity id of the target item. move_to/teleport: entity id of a hull."},
              "at":{"type":"object","properties":{"x":{"type":"number"},"y":{"type":"number"}},"required":["x","y"],"description":"move_to/teleport: world position instead of a hull."}
            },"required":["character","action"],"additionalProperties":false}
            """,
            Order, mutating: true),
    ];

    // --- world_list / world_get ---------------------------------------------------------------

    private static JsonObject List(JsonObject args)
    {
        List<Entity> all = Entities.Select(args);
        int offset = Math.Max(0, Args.Int(args, "offset", 0));
        int limit = Math.Clamp(Args.Int(args, "limit", 50), 1, 200);

        var page = new JsonArray();
        foreach (Entity entity in all.Skip(offset).Take(limit)) { page.Add(Entities.Summary(entity)); }

        var result = new JsonObject { ["total"] = all.Count, ["offset"] = offset, ["entities"] = page };
        if (offset + page.Count < all.Count) { result["next_offset"] = offset + page.Count; }
        if (all.Count == 0 && !GameState.RoundRunning) { result["note"] = "No round is running, the world is empty. Start one with round_start."; }
        return result;
    }

    private static JsonObject Get(JsonObject args)
    {
        Entity entity = Entities.Require(Args.Int(args, "id", 0));
        string mode = Args.Str(args, "properties")?.ToLowerInvariant() ?? "all";
        bool withProperties = mode != "none";
        bool editableOnly = mode == "editable";
        string? componentFilter = Args.Str(args, "component");

        JsonObject json = Entities.Summary(entity);
        switch (entity)
        {
            case Item item:
                json["tags"] = item.Tags;
                json["quality"] = item.Quality;
                json["max_condition"] = JsonUtil.R(item.MaxCondition);

                var contained = new JsonArray();
                foreach (Item inner in item.ContainedItems.Take(50))
                {
                    contained.Add(new JsonObject { ["id"] = (int)inner.ID, ["prefab"] = inner.Prefab.Identifier.Value, ["condition"] = JsonUtil.R(inner.Condition) });
                }
                if (contained.Count > 0) { json["contained"] = contained; }
                if (UpgradesJson(item) is { } itemUpgrades) { json["upgrades"] = itemUpgrades; }

                if (withProperties && componentFilter == null) { json["properties"] = Entities.Properties(item, editableOnly); }

                var components = new JsonArray();
                if (componentFilter != null)
                {
                    var component = (ItemComponent)Entities.PropertyOwner(item, componentFilter);
                    components.Add(ComponentJson(component, withProperties, editableOnly));
                }
                else
                {
                    foreach (ItemComponent component in item.Components) { components.Add(ComponentJson(component, withProperties, editableOnly)); }
                }
                json["components"] = components;
                break;

            case Character character:
                json["health"] = HealthJson(character);
                json["inventory"] = InventoryJson(character);
                json["ai"] = AiJson(character);
                if (character.Info?.Job is { } job)
                {
                    var skills = new JsonObject();
                    foreach (Skill skill in job.GetSkills()) { skills[skill.Identifier.Value] = JsonUtil.R(skill.Level, 1); }
                    json["skills"] = skills;
                }
                if (character.Info is { } info)
                {
                    json["talents"] = new JsonArray(info.UnlockedTalents.Select(t => t.Value).Order(StringComparer.Ordinal).Select(t => (JsonNode)JsonValue.Create(t)).ToArray());
                }
                if (withProperties) { json["properties"] = Entities.Properties(character, editableOnly); }
                break;

            case Hull hull:
                json["room_name"] = hull.RoomName;
                json["water_volume"] = JsonUtil.R(hull.WaterVolume);
                json["volume"] = JsonUtil.R(hull.Volume);
                json["fires"] = hull.FireSources.Count;
                json["gaps"] = hull.ConnectedGaps.Count;
                json["size"] = new JsonObject { ["width"] = hull.Rect.Width, ["height"] = hull.Rect.Height };
                if (withProperties) { json["properties"] = Entities.Properties(hull, editableOnly); }
                break;

            case Structure structure:
                json["sections"] = structure.SectionCount;
                json["damaged_sections"] = Enumerable.Range(0, structure.SectionCount).Count(i => structure.GetSection(i).damage > 0);
                json["crush_depth"] = JsonUtil.R(structure.CrushDepth, 0);
                if (UpgradesJson(structure) is { } structureUpgrades) { json["upgrades"] = structureUpgrades; }
                if (withProperties) { json["properties"] = Entities.Properties(structure, editableOnly); }
                break;

            case Submarine sub:
                json["hulls"] = Hull.HullList.Count(h => h.Submarine == sub);
                json["items"] = Item.ItemList.Count(i => i.Submarine == sub);
                json["velocity"] = JsonUtil.Vec(sub.Velocity);
                json["at_start_exit"] = sub.AtStartExit;
                json["at_end_exit"] = sub.AtEndExit;
                break;
        }
        return json;
    }

    /// <summary>The submarine upgrades on an item or a wall, identifier → level; null when there are none.</summary>
    private static JsonObject? UpgradesJson(MapEntity entity)
    {
        List<Upgrade> upgrades = entity.GetUpgrades();
        if (upgrades.Count == 0) { return null; }
        var json = new JsonObject();
        foreach (Upgrade upgrade in upgrades) { json[upgrade.Identifier.Value] = upgrade.Level; }
        return json;
    }

    private static JsonObject ComponentJson(ItemComponent component, bool withProperties, bool editableOnly)
    {
        var json = new JsonObject { ["component"] = component.GetType().Name, ["is_active"] = component.IsActive };
        if (withProperties) { json["properties"] = Entities.Properties(component, editableOnly); }
        return json;
    }

    private static JsonObject HealthJson(Character character)
    {
        var afflictions = new JsonArray();
        foreach (Affliction affliction in character.CharacterHealth.GetAllAfflictions().Where(a => a.Strength > 0).OrderByDescending(a => a.Strength).Take(40))
        {
            afflictions.Add(new JsonObject
            {
                ["id"] = affliction.Prefab.Identifier.Value,
                ["strength"] = JsonUtil.R(affliction.Strength),
            });
        }

        return new JsonObject
        {
            ["vitality"] = JsonUtil.R(character.Vitality),
            ["max_vitality"] = JsonUtil.R(character.MaxVitality),
            ["dead"] = character.IsDead,
            ["unconscious"] = character.IsUnconscious,
            ["oxygen"] = JsonUtil.R(character.Oxygen),
            ["bloodloss"] = JsonUtil.R(character.Bloodloss),
            ["stun"] = JsonUtil.R(character.Stun),
            ["afflictions"] = afflictions,
        };
    }

    private static JsonArray InventoryJson(Character character)
    {
        var slots = new JsonArray();
        if (character.Inventory is not { } inventory) { return slots; }

        var seen = new HashSet<Item>();
        for (int i = 0; i < inventory.Capacity; i++)
        {
            if (inventory.GetItemAt(i) is not { } item || !seen.Add(item)) { continue; }
            slots.Add(new JsonObject
            {
                ["slot"] = inventory.SlotTypes[i].ToString(),
                ["id"] = (int)item.ID,
                ["prefab"] = item.Prefab.Identifier.Value,
                ["condition"] = JsonUtil.R(item.Condition),
                ["contained"] = item.ContainedItems.Count(),
            });
        }
        return slots;
    }

    private static JsonObject AiJson(Character character)
    {
        var json = new JsonObject { ["controller"] = character.AIController?.GetType().Name ?? "none" };
        switch (character.AIController)
        {
            case HumanAIController human:
                json["enabled"] = human.Enabled;
                json["objective"] = human.ObjectiveManager?.CurrentObjective?.DebugTag;
                if (human.ObjectiveManager is { } manager) { AddObjectives(json, manager); }
                if (character.GetCurrentOrderWithTopPriority() is { } order)
                {
                    json["order"] = order.Identifier.Value;
                    if (!order.Option.IsEmpty) { json["order_option"] = order.Option.Value; }
                    if (order.TargetEntity is { } target) { json["order_target"] = (int)target.ID; }
                }
                break;
            case EnemyAIController enemy:
                json["state"] = enemy.State.ToString();
                if (enemy.SelectedAiTarget?.Entity is { } aiTarget) { json["target"] = (int)aiTarget.ID; }
                break;
        }
        return json;
    }

    private static void AddObjectives(JsonObject json, AIObjectiveManager manager)
    {
        if (manager.CurrentObjective is { } current)
        {
            json["objective_type"] = current.GetType().Name;
            json["objective_is_order"] = manager.IsOrder(current);
            json["objective_priority"] = JsonUtil.R(current.Priority, 1);
            if (manager.GetActiveObjective() is { } active && active != current)
            {
                // The deepest sub-objective: what the bot is doing this moment.
                json["active_objective"] = active.DebugTag;
                json["active_objective_type"] = active.GetType().Name;
            }
        }

        // Orders are kept apart from the autonomous objectives, each with the objective that carries it out.
        var orders = new JsonArray();
        foreach (Order order in manager.CurrentOrders)
        {
            var entry = new JsonObject { ["order"] = order.Identifier.Value, ["manual_priority"] = order.ManualPriority };
            if (!order.Option.IsEmpty) { entry["option"] = order.Option.Value; }
            if (order.Objective is { } objective)
            {
                entry["type"] = objective.GetType().Name;
                entry["priority"] = JsonUtil.R(objective.Priority, 1);
            }
            orders.Add(entry);
        }
        json["orders"] = orders;

        var objectives = new JsonArray();
        foreach (AIObjective objective in manager.Objectives) { objectives.Add(Entities.ObjectiveJson(manager, objective)); }
        json["objectives"] = objectives;

        // Objectives the manager will add after a delay (the idle ones a second or two after spawning, for example).
        var delayed = new JsonArray();
        foreach (AIObjective objective in manager.DelayedObjectives.Keys) { delayed.Add(Entities.ObjectiveJson(manager, objective)); }
        json["delayed_objectives"] = delayed;
    }

    // --- batches ------------------------------------------------------------------------------

    private const int DefaultBatchMax = 50;
    private const int HardBatchMax = 500;

    internal const string TargetSchemaProperties = """
        "id":{"type":"integer","description":"Entity id. Use this or filter."},
        "filter":{"type":"object","description":"Instead of id: a filter as in world_list, e.g. {\"kind\":\"item\",\"prefab\":\"oxygentank\",\"container\":123}."},
        "match":{"type":"string","enum":["first","all"],"default":"first","description":"With filter: act on the first match (none is an error) or on every match (none changes nothing)."},
        "max":{"type":"integer","minimum":1,"maximum":500,"default":50,"description":"With match=all: refuse, changing nothing, if more entities than this match."}
        """;

    /// <summary>
    /// The entities a mutating call acts on: one id, or the matches of a filter.
    /// </summary>
    /// <remarks>
    /// A filter that is too wide would damage a whole submarine in one call (it has thousands of
    /// items), so "all" is opt-in and capped, and a call over the cap changes nothing.
    /// </remarks>
    internal static List<Entity> Targets(JsonObject args, out bool batch)
    {
        batch = false;
        JsonObject? filter = Args.Obj(args, "filter");
        if (Args.Has(args, "id"))
        {
            if (filter != null) { throw new ToolException("Pass \"id\" or \"filter\", not both."); }
            return [Entities.Require(Args.Int(args, "id", 0))];
        }
        if (filter == null) { throw new ToolException("Missing target: pass \"id\" or \"filter\"."); }

        List<Entity> found = Entities.Select(filter);
        string match = Args.Str(args, "match")?.ToLowerInvariant() ?? "first";
        if (match == "first")
        {
            if (found.Count == 0) { throw new ToolException("No entity matches the filter " + filter.ToJsonString(JsonUtil.Compact) + "."); }
            return [found[0]];
        }
        if (match != "all") { throw new ToolException($"Unknown match \"{match}\". Use first or all."); }
        // "Every match" of nothing is nothing to do, e.g. emptying a container that random round-start loot left empty.

        batch = true;
        int max = Math.Clamp(Args.Int(args, "max", DefaultBatchMax), 1, HardBatchMax);
        if (found.Count > max)
        {
            throw new ToolException($"The filter matches {found.Count} entities, more than max ({max}). Nothing was changed. Narrow the filter, or raise max (at most {HardBatchMax}).");
        }
        return found;
    }

    // --- world_set ----------------------------------------------------------------------------

    private static JsonObject Set(JsonObject args)
    {
        List<Entity> targets = Targets(args, out bool batch);
        if (!batch) { return SetOne(targets[0], args); }

        // Check every target before changing the first, so a batch is not left half done by a missing property.
        string? componentName = Args.Str(args, "component");
        string name = Args.RequiredStr(args, "property");
        foreach (Entity target in targets)
        {
            if (IsSkill(name)) { SkillsToSet(target, name, componentName); }
            else { Entities.RequireProperty(Entities.PropertyOwner(target, componentName), name); }
        }

        var changed = new JsonArray();
        foreach (Entity target in targets)
        {
            JsonObject one = SetOne(target, args);
            if (changed.Count < 50) { changed.Add(new JsonObject { ["id"] = one["id"]!.DeepClone(), ["old"] = one["old"]?.DeepClone(), ["new"] = one["new"]?.DeepClone(), ["sync"] = one["sync"]?.DeepClone() }); }
        }
        var result = new JsonObject { ["matched"] = targets.Count, ["property"] = name, ["changed"] = changed };
        if (targets.Count > changed.Count) { result["note"] = $"All {targets.Count} were changed; the first {changed.Count} are listed."; }
        return result;
    }

    private static JsonObject SetOne(Entity entity, JsonObject args)
    {
        string? component = Args.Str(args, "component");
        string propertyName = Args.RequiredStr(args, "property");
        double? scale = Args.Num(args, "scale");
        if (scale != null == Args.Has(args, "value"))
        {
            throw new ToolException("Pass either \"value\" or \"scale\".");
        }
        if (scale is <= 0) { throw new ToolException("\"scale\" must be greater than 0."); }

        if (IsSkill(propertyName)) { return SetSkills(entity, propertyName, component, args, scale); }

        ISerializableEntity owner = Entities.PropertyOwner(entity, component);
        SerializableProperty property = Entities.RequireProperty(owner, propertyName);
        object? current = property.GetValue(owner);

        string value;
        if (scale is { } factor)
        {
            // Relative changes, e.g. an upgrade-like +8 %: each entity is scaled from its own value.
            value = current switch
            {
                float f => (f * factor).ToString("R", CultureInfo.InvariantCulture),
                double d => (d * factor).ToString("R", CultureInfo.InvariantCulture),
                int i => ((int)Math.Round(i * factor)).ToString(CultureInfo.InvariantCulture),
                _ => throw new ToolException($"\"scale\" works on number properties only; {property.Name} is a {property.PropertyType.Name}."),
            };
        }
        else
        {
            value = args["value"] is JsonValue jsonValue
                ? Args.ScalarToString(jsonValue)
                : throw new ToolException("Argument \"value\" must be a string, a number or true/false.");
        }

        JsonNode? before = Entities.ValueToJson(current);
        if (!property.TrySetValue(owner, value))
        {
            throw new ToolException($"Could not set {property.Name} ({property.PropertyType.Name}) to \"{value}\". Check the value format.");
        }

        return new JsonObject
        {
            ["id"] = (int)entity.ID,
            ["property"] = property.Name,
            ["type"] = property.PropertyType.Name,
            ["old"] = before,
            ["new"] = Entities.ValueToJson(property.GetValue(owner)),
            ["sync"] = SyncProperty(entity, owner, property),
        };
    }

    // --- skills -------------------------------------------------------------------------------

    private const string SkillPrefix = "skill.";

    private static bool IsSkill(string property) => property.StartsWith(SkillPrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The skills "skill.&lt;identifier&gt;" or "skill.all" names on a character.
    /// </summary>
    /// <remarks>
    /// <c>CharacterInfo.SetSkillLevel</c> adds a skill the job does not have, so a misspelt identifier would quietly
    /// create a new skill. Only identifiers some job defines are accepted.
    /// </remarks>
    private static List<Identifier> SkillsToSet(Entity entity, string property, string? component)
    {
        if (component != null) { throw new ToolException("Skills belong to the character: leave out \"component\"."); }
        if (entity is not Character { Info.Job: { } job } character)
        {
            throw new ToolException($"Only characters with a job have skills; entity {entity.ID} is a {Entities.Kind(entity)}" + (entity is Character ? " without a job." : "."));
        }

        string name = property[SkillPrefix.Length..];
        if (name.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            return job.GetSkills().Select(s => s.Identifier).ToList();
        }

        Identifier skill = name.ToIdentifier();
        HashSet<Identifier> known = JobPrefab.Prefabs.SelectMany(j => j.Skills).Select(s => s.Identifier).ToHashSet();
        if (!known.Contains(skill))
        {
            throw new ToolException($"No skill \"{name}\". Skills: {string.Join(", ", known.Select(k => k.Value).Order())}, or all.");
        }
        return [skill];
    }

#if SERVER
    private const string SkillSync = "by_game";
#else
    private const string SkillSync = "client_only (this is a multiplayer client: the server does not see the change)";
#endif

    private static JsonObject SetSkills(Entity entity, string property, string? component, JsonObject args, double? scale)
    {
        List<Identifier> skills = SkillsToSet(entity, property, component);
        var character = (Character)entity;

        float? level = null;
        if (scale == null)
        {
            string text = args["value"] is JsonValue jsonValue ? Args.ScalarToString(jsonValue) : "";
            level = text.Equals("max", StringComparison.OrdinalIgnoreCase)
                ? 100f
                : float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) && parsed >= 0
                    ? parsed
                    : throw new ToolException($"A skill level must be a number of at least 0 or \"max\", not \"{text}\".");
        }

        var before = new JsonObject();
        var after = new JsonObject();
        foreach (Identifier skill in skills)
        {
            float old = character.Info.Job.GetSkillLevel(skill);
            character.Info.SetSkillLevel(skill, level ?? (float)(old * scale!.Value));
            before[skill.Value] = JsonUtil.R(old, 1);
            after[skill.Value] = JsonUtil.R(character.Info.Job.GetSkillLevel(skill), 1);
        }

        bool one = skills.Count == 1 && !property.EndsWith(".all", StringComparison.OrdinalIgnoreCase);
        return new JsonObject
        {
            ["id"] = (int)entity.ID,
            ["property"] = property,
            ["type"] = "skill",
            ["old"] = one ? before[skills[0].Value]!.DeepClone() : before,
            ["new"] = one ? after[skills[0].Value]!.DeepClone() : after,
            // The server's CharacterInfo.OnSkillChanged sends the new level to the clients.
            ["sync"] = GameMain.NetworkMember == null ? "not_needed (singleplayer)" : SkillSync,
        };
    }

    /// <summary>
    /// Sends a changed property to multiplayer clients where the game has a channel for it.
    /// </summary>
    /// <remarks>
    /// The vanilla channel is the item's "change property" entity event, which only carries
    /// properties marked Editable. IGameNetwork messages are not an option: they need this plugin
    /// on every client, and BaroRemote is a host-side tool.
    /// </remarks>
    private static string SyncProperty(Entity entity, ISerializableEntity owner, SerializableProperty property)
    {
        if (GameMain.NetworkMember is not { } network) { return "not_needed (singleplayer)"; }
#if SERVER
        if (entity is Item item)
        {
            // The Condition setter creates its own status event.
            if (owner == item && property.Name.Equals(nameof(Item.Condition), StringComparison.OrdinalIgnoreCase)) { return "by_game"; }

            if (property.GetAttribute<Editable>() != null)
            {
                network.CreateEntityEvent(item, new Item.ChangePropertyEventData(property, owner));
                return "entity_event";
            }
        }
        return "server_only (clients keep their value until the game syncs this state itself)";
#else
        return "client_only (this is a multiplayer client: the server does not see the change)";
#endif
    }

    // --- world_spawn / world_remove -----------------------------------------------------------

    private static EntitySpawner RequireSpawner()
    {
        if (!GameState.RoundRunning || Entity.Spawner == null)
        {
            throw new ToolException("No round is running. Start one with round_start.");
        }
        return Entity.Spawner;
    }

    private static IEnumerator<ToolResult?> Spawn(JsonObject args)
    {
        EntitySpawner spawner = RequireSpawner();
        string kind = Args.RequiredStr(args, "kind").ToLowerInvariant();
        string prefabName = Args.RequiredStr(args, "prefab");

        Vector2? position = null;
        if (Args.Obj(args, "at") is { } at)
        {
            position = new Vector2((float)(Args.Num(at, "x") ?? 0), (float)(Args.Num(at, "y") ?? 0));
        }
        else if (Args.Has(args, "hull"))
        {
            position = Entities.Require<Hull>(Args.Int(args, "hull", 0), "a hull").WorldPosition;
        }

        Entity? spawned = null;
        Inventory? targetInventory = null;
        switch (kind)
        {
            case "item":
                ItemPrefab itemPrefab = FindItemPrefab(prefabName);
                float? condition = (float?)Args.Num(args, "condition");
                if (Args.Has(args, "inventory"))
                {
                    Entity holder = Entities.Require(Args.Int(args, "inventory", 0));
                    Inventory inventory = holder switch
                    {
                        Character c when c.Inventory != null => c.Inventory,
                        Item i when i.OwnInventory != null => i.OwnInventory,
                        _ => throw new ToolException($"Entity {holder.ID} has no inventory."),
                    };
                    targetInventory = inventory;
                    spawner.AddItemToSpawnQueue(itemPrefab, inventory, condition, onSpawned: item => spawned = item);
                }
                else if (position != null)
                {
                    spawner.AddItemToSpawnQueue(itemPrefab, position.Value, condition, onSpawned: item => spawned = item);
                }
                else
                {
                    throw new ToolException("An item needs a place: pass \"at\", \"hull\" or \"inventory\".");
                }
                break;

            case "character":
                SpawnCharacter(spawner, args, prefabName, position, character => spawned = character);
                break;

            default:
                throw new ToolException($"Unknown kind \"{kind}\". Use item or character.");
        }

        // The spawner creates queued entities in its next update.
        double deadline = MainThread.SimTime + 5;
        long lastUpdate = MainThread.UpdateCount + 300;
        while (spawned == null)
        {
            if (MainThread.SimTime > deadline || MainThread.UpdateCount > lastUpdate)
            {
                throw new ToolException("The game did not spawn the entity. Check logs_tail for the reason.");
            }
            yield return null;
        }
        // The game leaves an item that doesn't fit at the inventory's position, on the floor, without an error. Round-start
        // loot is random, so a container can be full in one round and not the next: fail here instead of later in a test.
        if (targetInventory != null && spawned is Item spawnedItem && spawnedItem.ParentInventory != targetInventory)
        {
            throw new ToolException(
                $"Item {spawnedItem.ID} ({spawnedItem.Prefab.Identifier}) did not fit into the inventory of {targetInventory.Owner.ID} and lies on the floor. " +
                "Make room first, e.g. world_remove with a container filter.");
        }
        yield return new ToolResult(Entities.Summary(spawned));
    }

    private static ItemPrefab FindItemPrefab(string name)
    {
        if (ItemPrefab.Prefabs.TryGet(name.ToIdentifier(), out ItemPrefab? prefab)) { return prefab; }

        string[] similar = ItemPrefab.Prefabs
            .Where(p => p.Identifier.Value.Contains(name, StringComparison.OrdinalIgnoreCase))
            .Select(p => p.Identifier.Value).Take(8).ToArray();
        throw new ToolException($"No item prefab \"{name}\"." + (similar.Length > 0 ? " Similar: " + string.Join(", ", similar) : ""));
    }

    /// <summary>Mirrors the vanilla "spawn" console command, so spawned characters are set up the same way.</summary>
    private static void SpawnCharacter(EntitySpawner spawner, JsonObject args, string species, Vector2? position, Action<Character> onSpawned)
    {
        Identifier speciesName = species.ToIdentifier();
        bool isHuman = speciesName == CharacterPrefab.HumanSpeciesName;
        CharacterPrefab? prefab = CharacterPrefab.FindBySpeciesName(speciesName);
        if (prefab == null)
        {
            throw new ToolException($"No character species \"{species}\". Use \"human\" or a creature species such as crawler.");
        }

        CharacterTeamType? team = null;
        if (Args.Str(args, "team") is { } teamName)
        {
            team = Enum.TryParse(teamName, ignoreCase: true, out CharacterTeamType parsed)
                ? parsed
                : throw new ToolException($"Unknown team \"{teamName}\". Use Team1, Team2, FriendlyNPC or None.");
        }

        JobPrefab? job = null;
        if (Args.Str(args, "job") is { } jobName)
        {
            if (!isHuman) { throw new ToolException("Only humans have jobs."); }
            if (!JobPrefab.Prefabs.TryGet(jobName.ToIdentifier(), out job))
            {
                throw new ToolException($"No job \"{jobName}\". Jobs: {string.Join(", ", JobPrefab.Prefabs.Select(j => j.Identifier.Value))}.");
            }
        }

        WayPoint? spawnPoint = null;
        if (position == null)
        {
            spawnPoint = isHuman
                ? WayPoint.GetRandom(SpawnType.Human, job, Submarine.MainSub) ?? WayPoint.GetRandom(SpawnType.Human, assignedJob: null, Submarine.MainSub)
                : WayPoint.GetRandom(SpawnType.Enemy);
            position = spawnPoint?.WorldPosition
                ?? throw new ToolException("Found no spawn point. Pass \"at\" or \"hull\".");
        }

        bool addToCrew = Args.Bool(args, "add_to_crew") ?? true;
        string? name = Args.Str(args, "name");

        if (isHuman)
        {
            int variant = job != null ? Rand.Range(0, job.Variants, Rand.RandSync.ServerAndClient) : 0;
            var info = new CharacterInfo(CharacterPrefab.HumanSpeciesName, jobOrJobPrefab: job!, variant: variant);
            if (!string.IsNullOrWhiteSpace(name)) { info.Name = name.Length > 31 ? name[..31] : name; }

            spawner.AddCharacterToSpawnQueue(CharacterPrefab.HumanSpeciesName, position.Value, info, onSpawn: character =>
            {
                character.TeamID = team ?? CharacterTeamType.Team1;
                if (addToCrew) { GameMain.GameSession?.CrewManager?.AddCharacter(character); }
                character.GiveJobItems(isPvPMode: GameMain.GameSession?.GameMode is PvPMode, spawnPoint);
                character.GiveIdCardTags(spawnPoint);
                character.Info.StartItemsGiven = true;
                onSpawned(character);
            });
        }
        else
        {
            CharacterInfo? info = prefab.HasCharacterInfo ? new CharacterInfo(prefab.Identifier) : null;
            spawner.AddCharacterToSpawnQueue(speciesName, position.Value, info, onSpawn: character =>
            {
                if (team != null) { character.TeamID = team.Value; }
                onSpawned(character);
            });
        }
    }

    private static IEnumerator<ToolResult?> Remove(JsonObject args)
    {
        EntitySpawner spawner = RequireSpawner();
        List<Entity> targets = Targets(args, out bool batch);
        foreach (Entity target in targets)
        {
            if (target is not (Item or Character))
            {
                throw new ToolException($"Only items and characters can be removed, entity {target.ID} is a {Entities.Kind(target)}.");
            }
        }

        var summaries = new JsonArray();
        foreach (Entity target in targets)
        {
            if (summaries.Count < 50) { summaries.Add(Entities.Summary(target)); }
            spawner.AddEntityToRemoveQueue(target);
        }

        long lastUpdate = MainThread.UpdateCount + 300;
        while (targets.Any(t => !t.Removed))
        {
            if (MainThread.UpdateCount > lastUpdate) { throw new ToolException("The game did not remove the entity."); }
            yield return null;
        }

        if (!batch)
        {
            yield return new ToolResult(new JsonObject { ["removed"] = summaries[0]!.DeepClone() });
            yield break;
        }
        var result = new JsonObject { ["matched"] = targets.Count, ["removed"] = summaries };
        if (targets.Count > summaries.Count) { result["note"] = $"All {targets.Count} were removed; the first {summaries.Count} are listed."; }
        yield return new ToolResult(result);
    }

    // --- character_order ----------------------------------------------------------------------

    private static JsonObject Order(JsonObject args)
    {
        if (!GameState.RoundRunning) { throw new ToolException("No round is running. Start one with round_start."); }

        Character character = Entities.Require<Character>(Args.Int(args, "character", 0), "a character");
        string action = Args.RequiredStr(args, "action").ToLowerInvariant();
        Entity? target = Args.Has(args, "target") ? Entities.Require(Args.Int(args, "target", 0)) : null;
        Vector2? at = Args.Obj(args, "at") is { } atObj
            ? new Vector2((float)(Args.Num(atObj, "x") ?? 0), (float)(Args.Num(atObj, "y") ?? 0))
            : null;

        switch (action)
        {
            case "teleport":
                Vector2 destination = at ?? (target as Hull)?.WorldPosition
                    ?? throw new ToolException("teleport needs \"at\" or a hull id in \"target\".");
                character.TeleportTo(destination);
                break;

            case "interact":
                if (target is not Item interactItem) { throw new ToolException("interact needs an item id in \"target\"."); }
                if (!interactItem.TryInteract(character, ignoreRequiredItems: true, forceSelectKey: true))
                {
                    throw new ToolException($"{character.Name} could not interact with item {interactItem.ID} ({interactItem.Prefab.Identifier}): the item accepted no interaction.");
                }
                break;

            case "dismiss":
                RequireBot(character);
                foreach (Order current in character.CurrentOrders.ToArray())
                {
                    GiveOrder(character, current.GetDismissal());
                }
                break;

            case "move_to":
                RequireBot(character);
                Hull? hull = target as Hull ?? (at != null ? Hull.FindHull(at.Value, guess: null, useWorldCoordinates: true) : null);
                Vector2 worldPosition = at ?? hull?.WorldPosition
                    ?? throw new ToolException("move_to needs \"at\" or a hull id in \"target\".");
                OrderPrefab wait = OrderPrefab.Prefabs["wait"];
                GiveOrder(character, new Order(wait, new OrderTarget(worldPosition, hull)));
                break;

            case "order":
                RequireBot(character);
                string orderName = Args.RequiredStr(args, "order");
                if (!OrderPrefab.Prefabs.TryGet(orderName.ToIdentifier(), out OrderPrefab? prefab))
                {
                    throw new ToolException($"No order \"{orderName}\". Orders: {string.Join(", ", OrderPrefab.Prefabs.Select(p => p.Identifier.Value).Order())}.");
                }

                Identifier option = (Args.Str(args, "option") ?? "").ToIdentifier();
                if (!option.IsEmpty && !prefab.AllOptions.Contains(option))
                {
                    throw new ToolException($"Order {prefab.Identifier} has no option \"{option}\". Options: {string.Join(", ", prefab.AllOptions)}.");
                }
                if (option.IsEmpty && prefab.HasOptions) { option = prefab.Options[0]; }

                Item? targetItem = target as Item;
                if (targetItem == null && prefab.MustSetTarget)
                {
                    // Like the command interface: take the matching item of the character's submarine.
                    targetItem = prefab.GetMatchingItems(character.Submarine ?? Submarine.MainSub, false, interactableFor: character).FirstOrDefault()
                        ?? throw new ToolException($"Order {prefab.Identifier} needs a target item and none was found. Pass \"target\".");
                }

                ItemComponent? targetComponent = targetItem != null ? prefab.GetTargetItemComponent(targetItem) : null;
                GiveOrder(character, new Order(prefab, option, targetItem, targetComponent));
                break;

            default:
                throw new ToolException($"Unknown action \"{action}\". Use order, dismiss, move_to, interact or teleport.");
        }

        return new JsonObject
        {
            ["character"] = Entities.Summary(character),
            ["ai"] = AiJson(character),
        };
    }

    private static readonly System.Reflection.PropertyInfo OverrideProperty =
        typeof(AIObjectiveOperateItem).GetProperty(nameof(AIObjectiveOperateItem.Override))!;

    /// <summary>
    /// Makes an order given through this tool count like a player's order.
    /// </summary>
    /// <remarks>
    /// A bot that operates a device only changes what the device is set to when its objective has
    /// <c>Override</c>, and the game sets that from the order's giver: "Don't override unless it's an order by a
    /// player" (<c>AIObjectiveManager.CreateObjective</c>: steer, pump, and the default for operating an item).
    /// An order from this tool has no giver, so "steer, navigate to destination" was accepted and carried out,
    /// and the autopilot stayed on "maintain position". A dedicated server has no player to name as the giver,
    /// and a client in the free camera has none either, so the flag is set on the objective the order created.
    /// <c>Override</c> is init-only, which is why this one assignment goes through reflection.
    /// </remarks>
    private static void LetOrderOverride(Character character, Order order)
    {
        if (order.IsDismissal || character.AIController is not HumanAIController { ObjectiveManager: { } manager }) { return; }
        foreach (Order current in manager.CurrentOrders)
        {
            if (current.Identifier == order.Identifier && current.Objective is AIObjectiveOperateItem { Override: false } operate)
            {
                OverrideProperty.SetValue(operate, true);
            }
        }
    }

    private static void RequireBot(Character character)
    {
        if (character.AIController is not HumanAIController)
        {
            throw new ToolException($"{character.Name} ({character.SpeciesName}) is not an AI-controlled human, orders do not apply to it.");
        }
    }

    private static void GiveOrder(Character character, Order order)
    {
        order = order.WithManualPriority(CharacterInfo.HighestManualOrderPriority);
        character.SetOrder(order, isNewOrder: true, speak: false, force: true);
        LetOrderOverride(character, order);
#if SERVER
        // Tells the clients, so their crew list shows the order.
        GameMain.Server?.SendOrderChatMessage(new OrderChatMessage(order, character, sender: null));
#endif
    }
}
