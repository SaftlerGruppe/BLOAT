using System.Text.Json.Nodes;
using Barotrauma;
using BaroRemote.Core;

namespace BaroRemote.Tools;

/// <summary>
/// Crew and submarine loadouts outside a campaign: talents for characters and the game's own submarine upgrades.
/// Skills are set with world_set (skill.&lt;identifier&gt;).
/// </summary>
public static class LoadoutTools
{
    public static ToolDef[] Create() =>
    [
        ToolDef.Sync(
            "character_talents",
            "Gives characters talents of a job's talent tree, the way the vanilla cheat unlocktalents does, but by " +
            "entity id or filter. \"talents\": a list of talent identifiers, or \"all\" for the whole tree. \"count\": " +
            "the number of talents of the tree the character should have; the missing ones are picked in a fixed order " +
            "that follows the tree's rules like a player levelling up: first the talents each stage needs to open the " +
            "next (lowest stage first, sub-trees in file order, so the primary tree and then the first specialization " +
            "fill up), then the remaining places; alphabetically within a stage. A stage's maximum and the blocks between " +
            "specializations are respected, so the same call gives the same talents every time. Talent points and " +
            "experience are not needed and not changed. Returns the " +
            "talents given and the character's talents of the tree. Synced to multiplayer clients by the game.",
            $$"""
            {"type":"object","properties":{
              {{WorldTools.TargetSchemaProperties}},
              "talents":{"type":["array","string"],"items":{"type":"string"},"description":"Talent identifiers to give, or \"all\" for every talent of the tree."},
              "count":{"type":"integer","minimum":0,"description":"Instead of talents: how many talents of the tree the character should have in the end."},
              "job":{"type":"string","description":"Job whose talent tree to use. Default: the character's own job."}
            },"additionalProperties":false}
            """,
            Talents, mutating: true),

        ToolDef.Sync(
            "submarine_upgrade",
            "Applies one of the game's submarine upgrades (UpgradeModules, e.g. increaseenginemaxforce, increasewallhealth) " +
            "to a submarine without a campaign, through the game's own Upgrade class: the same items and walls, " +
            "percentages and per-tier limits as a purchase in the campaign's upgrade store. \"level\" is the level the " +
            "upgrade ends up at (not added to what is there; 0 takes it off). Like the game, items and walls of docked " +
            "shuttles and drones are upgraded too. Levels above the submarine's limit for its tier and class are refused " +
            "unless ignore_max is set. Without \"upgrade\" it lists the upgrades with their categories, limits and the " +
            "current level on the submarine. Read a level back with the property upgrade.<identifier> of an item or wall.",
            """
            {"type":"object","properties":{
              "upgrade":{"type":"string","description":"Upgrade prefab identifier. Omit to list the upgrades."},
              "category":{"type":"string","description":"Only the items of this upgrade category (e.g. pumps, engines). Default: every category of the upgrade."},
              "level":{"type":"integer","minimum":0,"description":"Level the upgrade should have afterwards."},
              "submarine":{"type":["integer","string"],"default":"main","description":"Entity id of the submarine, or \"main\"."},
              "ignore_max":{"type":"boolean","default":false,"description":"Allow a level above the submarine's limit."}
            },"additionalProperties":false}
            """,
            UpgradeSubmarine, mutating: true),
    ];

    // --- character_talents --------------------------------------------------------------------

    private static JsonObject Talents(JsonObject args)
    {
        RequireRound();
        bool hasList = Args.Has(args, "talents");
        if (hasList == Args.Has(args, "count")) { throw new ToolException("Pass either \"talents\" or \"count\"."); }

        List<Entity> targets = WorldTools.Targets(args, out bool batch);

        // Check every target before changing the first.
        var plans = new List<(Character Character, TalentTree Tree, List<Identifier> Wanted)>();
        foreach (Entity target in targets)
        {
            if (target is not Character { Info: { } } character)
            {
                throw new ToolException($"Only characters have talents; entity {target.ID} is a {Entities.Kind(target)}.");
            }
            TalentTree tree = TreeFor(character, Args.Str(args, "job"));
            List<Identifier> wanted = hasList
                ? ListedTalents(args, tree)
                : PickTalents(character, tree, Math.Max(0, Args.Int(args, "count", 0)));
            plans.Add((character, tree, wanted));
        }

        var results = new JsonArray();
        foreach ((Character character, TalentTree tree, List<Identifier> wanted) in plans)
        {
            var given = new JsonArray();
            foreach (Identifier talent in wanted)
            {
                if (character.HasTalent(talent)) { continue; }
                character.GiveTalent(talent);
                given.Add(talent.Value);
            }

            var result = new JsonObject
            {
                ["id"] = (int)character.ID,
                ["name"] = character.Name,
                ["tree"] = tree.Identifier.Value,
                ["given"] = given,
                ["talents"] = new JsonArray(tree.AllTalentIdentifiers.Where(character.HasTalent)
                    .Select(t => t.Value).Order(StringComparer.Ordinal).Select(t => (JsonNode)JsonValue.Create(t)).ToArray()),
            };
            if (!hasList && Args.Int(args, "count", 0) > tree.AllTalentIdentifiers.Count(character.HasTalent))
            {
                result["note"] = "The tree's rules allow no more talents for this character: it has fewer than count.";
            }
            results.Add(result);
        }
        return batch ? new JsonObject { ["matched"] = targets.Count, ["characters"] = results } : (JsonObject)results[0]!.DeepClone();
    }

    private static TalentTree TreeFor(Character character, string? jobName)
    {
        Identifier job = jobName?.ToIdentifier() ?? character.Info.Job?.Prefab.Identifier
            ?? throw new ToolException($"{character.Name} has no job. Pass \"job\".");
        if (!TalentTree.JobTalentTrees.TryGet(job, out TalentTree? tree))
        {
            throw new ToolException($"The job \"{job}\" has no talent tree. Trees: {string.Join(", ", TalentTree.JobTalentTrees.Select(t => t.Identifier.Value).Order())}.");
        }
        return tree;
    }

    private static List<Identifier> ListedTalents(JsonObject args, TalentTree tree)
    {
        if (args["talents"] is JsonValue value && value.TryGetValue(out string? text))
        {
            if (!text.Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                throw new ToolException("\"talents\" must be a list of talent identifiers or \"all\".");
            }
            // Like the vanilla cheat unlocktalents: the whole tree, whatever its rules say.
            return OrderedTalents(tree).ToList();
        }

        var talents = new List<Identifier>();
        foreach (JsonNode? node in Args.Arr(args, "talents") ?? [])
        {
            Identifier talent = (node?.ToString() ?? "").ToIdentifier();
            if (TalentPrefab.TalentPrefabs.Find(t => t.Identifier == talent) == null)
            {
                throw new ToolException($"No talent \"{talent}\". Talents of {tree.Identifier}: {string.Join(", ", OrderedTalents(tree).Select(t => t.Value))}.");
            }
            talents.Add(talent);
        }
        return talents;
    }

    /// <summary>The tree's talents: sub-trees in file order, their stages in order, alphabetically within a stage.</summary>
    private static IEnumerable<Identifier> OrderedTalents(TalentTree tree)
        => tree.TalentSubTrees.SelectMany(sub => sub.TalentOptionStages.SelectMany(stage => stage.TalentIdentifiers.OrderBy(t => t.Value, StringComparer.Ordinal)));

    /// <summary>
    /// The talents a character gets to have <paramref name="count"/> talents of the tree, chosen without randomness.
    /// </summary>
    /// <remarks>
    /// <c>TalentTree.IsViableTalentForCharacter</c> cannot choose them: it refuses every talent while the character has
    /// no talent points, which is the case for every bot of a new round. This follows the same rules without points:
    /// a stage opens when the stages before it have enough talents, a stage holds at most its maximum, and a sub-tree
    /// that another one blocks (<c>TalentTreeMeetsRequirements</c>) waits until that one is complete. Talents that open
    /// the next stage come first, the way a player progresses, so a few talents reach a specialization instead of
    /// filling the first stage of the primary tree.
    /// </remarks>
    private static List<Identifier> PickTalents(Character character, TalentTree tree, int count)
    {
        var selected = new HashSet<Identifier>(character.Info.UnlockedTalents);
        int have = tree.AllTalentIdentifiers.Count(selected.Contains);
        var picked = new List<Identifier>();
        while (have + picked.Count < count
            && (NextTalent(character, tree, selected, toOpenNextStage: true) ?? NextTalent(character, tree, selected, toOpenNextStage: false)) is { } next)
        {
            selected.Add(next);
            picked.Add(next);
        }
        return picked;
    }

    /// <param name="toOpenNextStage">Only stages that still lack the talents they need; otherwise any stage below its maximum.</param>
    private static Identifier? NextTalent(Character character, TalentTree tree, HashSet<Identifier> selected, bool toOpenNextStage)
    {
        int stages = tree.TalentSubTrees.Max(sub => sub.TalentOptionStages.Length);
        for (int stage = 0; stage < stages; stage++)
        {
            foreach (TalentSubTree sub in tree.TalentSubTrees)
            {
                if (stage >= sub.TalentOptionStages.Length) { continue; }
                if (!TalentTree.TalentTreeMeetsRequirements(tree, sub, selected)) { continue; }

                bool earlierStagesDone = true;
                for (int i = 0; i < stage; i++) { earlierStagesDone &= sub.TalentOptionStages[i].HasEnoughTalents(selected); }
                if (!earlierStagesDone) { continue; }

                TalentOption option = sub.TalentOptionStages[stage];
                if (toOpenNextStage ? option.HasEnoughTalents(selected) : option.HasMaxTalents(selected)) { continue; }

                foreach (Identifier talent in option.TalentIdentifiers.OrderBy(t => t.Value, StringComparer.Ordinal))
                {
                    if (!selected.Contains(talent) && !character.IsTalentLocked(talent)) { return talent; }
                }
            }
        }
        return null;
    }

    // --- submarine_upgrade --------------------------------------------------------------------

    private static JsonObject UpgradeSubmarine(JsonObject args)
    {
        RequireRound();
        Submarine sub = Entities.RequireSubmarine(args["submarine"] ?? "main");
        if (Args.Str(args, "upgrade") is not { Length: > 0 } upgradeName) { return ListUpgrades(sub); }

        if (!UpgradePrefab.Prefabs.TryGet(upgradeName.ToIdentifier(), out UpgradePrefab? prefab))
        {
            throw new ToolException($"No upgrade \"{upgradeName}\". Upgrades: {string.Join(", ", UpgradePrefab.Prefabs.Select(p => p.Identifier.Value).Order())}.");
        }
        if (Args.Num(args, "level") is not { } levelArg || levelArg < 0 || levelArg != Math.Floor(levelArg))
        {
            throw new ToolException("\"level\" must be a whole number of at least 0.");
        }
        int level = (int)levelArg;

        List<UpgradeCategory> categories = prefab.UpgradeCategories.ToList();
        if (Args.Str(args, "category") is { } categoryName)
        {
            categories = categories.Where(c => c.Identifier == categoryName).ToList();
            if (categories.Count == 0)
            {
                throw new ToolException($"Upgrade {prefab.Identifier} has no category \"{categoryName}\". Its categories: {string.Join(", ", prefab.UpgradeCategories.Select(c => c.Identifier.Value))}.");
            }
        }

        int maxLevel = sub.Info is { } info ? prefab.GetMaxLevel(info) : prefab.MaxLevel;
        if (level > maxLevel && !(Args.Bool(args, "ignore_max") ?? false))
        {
            throw new ToolException($"Level {level} is above the limit of {prefab.Identifier} for {sub.Info?.Name} ({maxLevel}, from its tier and class). Pass ignore_max to go past it.");
        }

        List<MapEntity> targets = UpgradeTargets(sub, prefab, categories);
        if (targets.Count == 0)
        {
            throw new ToolException($"Nothing on {sub.Info?.Name} takes {prefab.Identifier} ({string.Join(", ", categories.Select(c => c.Identifier.Value))}). Nothing was changed.");
        }

        int changed = 0;
        int entityEvents = 0;
        var samples = new JsonArray();
        foreach (MapEntity target in targets)
        {
            Upgrade? existing = target.GetUpgrade(prefab.Identifier);
            int old = existing?.Level ?? 0;
            if (old == level) { continue; }

            if (existing != null)
            {
                // MapEntity.AddUpgrade would add to the level. The game's own way to set one (MapEntity.SetUpgrade, used
                // by the upgrade manager's repairs) changes it in place: ApplyUpgrade computes from the stored originals.
                existing.Level = level;
                existing.ApplyUpgrade();
                if (target is Structure { IsDisabled: false } wall) { wall.UpdateSections(); }
            }
            else
            {
                // Items and walls are both ISerializableEntity; the game casts the same way (UpgradeManager.FixUpgradeOnItem).
                var upgrade = new Upgrade((ISerializableEntity)target, prefab, level);
                if (!target.AddUpgrade(upgrade)) { continue; }
                entityEvents += SyncNewUpgrade(target, upgrade);
            }

            changed++;
            if (samples.Count < 20)
            {
                samples.Add(new JsonObject
                {
                    ["id"] = (int)target.ID,
                    ["prefab"] = target.Prefab.Identifier.Value,
                    ["old"] = old,
                    ["new"] = target.GetUpgrade(prefab.Identifier)?.Level ?? 0,
                });
            }
        }

        var result = new JsonObject
        {
            ["upgrade"] = prefab.Identifier.Value,
            ["submarine"] = (int)sub.ID,
            ["level"] = level,
            ["max_level"] = maxLevel,
            ["matched"] = targets.Count,
            ["changed"] = changed,
            ["entities"] = samples,
            ["sync"] = SyncNote(changed, entityEvents),
        };
        if (changed > samples.Count) { result["note"] = $"All {changed} were changed; the first {samples.Count} are listed."; }
        return result;
    }

    /// <summary>The items or walls the game's upgrade store would upgrade (<c>UpgradeSubmarinePerk</c>, <c>UpgradeManager.BuyUpgrade</c>).</summary>
    private static List<MapEntity> UpgradeTargets(Submarine sub, UpgradePrefab prefab, List<UpgradeCategory> categories)
    {
        if (prefab.IsWallUpgrade)
        {
            return sub.GetWalls(UpgradeManager.UpgradeAlsoConnectedSubs)
                .Where(wall => categories.Any(c => c.CanBeApplied(wall, prefab)))
                .Cast<MapEntity>().ToList();
        }
        return sub.GetItems(UpgradeManager.UpgradeAlsoConnectedSubs)
            .Where(item => !item.DisallowedUpgradeSet.Contains(prefab.Identifier) && categories.Any(c => c.CanBeApplied(item, prefab)))
            .Cast<MapEntity>().ToList();
    }

    /// <summary>
    /// Tells the clients about an upgrade an item did not have before. Returns 1 when an event was sent.
    /// </summary>
    /// <remarks>
    /// The client adds the level of an upgrade event to the level it has (<c>Item.ClientEventRead</c> calls
    /// AddUpgrade), so only a first upgrade can be sent this way. Walls have no upgrade event at all.
    /// </remarks>
    private static int SyncNewUpgrade(MapEntity target, Upgrade upgrade)
    {
#if SERVER
        if (GameMain.Server is { } server && target is Item item)
        {
            server.CreateEntityEvent(item, new Item.UpgradeEventData(upgrade));
            return 1;
        }
#endif
        return 0;
    }

    private static string SyncNote(int changed, int entityEvents)
    {
        if (GameMain.NetworkMember == null) { return "not_needed (singleplayer)"; }
#if CLIENT
        return "client_only (this is a multiplayer client: the server does not see the change)";
#else
        if (changed == 0 || entityEvents == changed) { return "entity_event"; }
        return $"server_only for {changed - entityEvents} of {changed} (walls, and items that already had this upgrade, are not sent to clients; start the round with the upgrades in place for players)";
#endif
    }

    private static JsonObject ListUpgrades(Submarine sub)
    {
        var upgrades = new JsonArray();
        foreach (UpgradePrefab prefab in UpgradePrefab.Prefabs.OrderBy(p => p.Identifier.Value, StringComparer.Ordinal))
        {
            List<UpgradeCategory> categories = prefab.UpgradeCategories.ToList();
            List<MapEntity> targets = UpgradeTargets(sub, prefab, categories);
            upgrades.Add(new JsonObject
            {
                ["upgrade"] = prefab.Identifier.Value,
                ["categories"] = new JsonArray(categories.Select(c => (JsonNode)JsonValue.Create(c.Identifier.Value)).ToArray()),
                ["walls"] = prefab.IsWallUpgrade,
                ["max_level"] = sub.Info is { } info ? prefab.GetMaxLevel(info) : prefab.MaxLevel,
                ["targets"] = targets.Count,
                ["level"] = targets.Count == 0 ? 0 : targets.Max(t => t.GetUpgrade(prefab.Identifier)?.Level ?? 0),
            });
        }
        return new JsonObject { ["submarine"] = (int)sub.ID, ["name"] = sub.Info?.Name, ["upgrades"] = upgrades };
    }

    private static void RequireRound()
    {
        if (!GameState.RoundRunning) { throw new ToolException("No round is running. Start one with round_start."); }
    }
}
