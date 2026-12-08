using System.Xml.Linq;
using Barotrauma;

namespace CrewExpanded.Core;

/// <summary>
/// Adds an entry to the autonomous objectives of every job, the list vanilla reads (from Jobs.xml) when it gives an
/// idle bot its own tasks (plan section 4.4).
/// </summary>
/// <remarks>
/// <para>
/// Added from code rather than as a Jobs.xml override, so jobs from other mods get it too and vanilla's job
/// definitions don't have to be copied.
/// </para>
/// <para>
/// The entry is a vanilla <see cref="AutonomousObjective"/> (no type from this assembly), and every entry added is
/// removed again in <see cref="RemoveAll"/>. Whether a bot actually acts on it is decided at runtime by the
/// objective, so changing a setting needs no change here.
/// </para>
/// </remarks>
public static class AutonomousObjectives
{
    private static readonly List<(JobPrefab Job, AutonomousObjective Entry)> added = new();

    /// <summary>
    /// Adds the entry to every job that doesn't have it yet. Returns whether anything was added (e.g. jobs that were
    /// loaded after the last call).
    /// </summary>
    public static bool AddToAllJobs(Identifier orderIdentifier, Identifier option, float priorityModifier, bool ignoreAtOutpost)
    {
        bool any = false;
        foreach (JobPrefab job in JobPrefab.Prefabs)
        {
            // Per job and order: several of the mod's orders each add their own entry to the same job.
            if (added.Any(entry => entry.Job == job && entry.Entry.Identifier == orderIdentifier)) { continue; }
            // A job that already has the entry (e.g. from another mod's Jobs.xml) keeps its own.
            if (job.AutonomousObjectives.Any(existing => existing.Identifier == orderIdentifier)) { continue; }

            var entry = new AutonomousObjective(new XElement("Order",
                new XAttribute("identifier", orderIdentifier.Value),
                new XAttribute("option", option.Value),
                new XAttribute("prioritymodifier", priorityModifier),
                new XAttribute("ignoreatoutpost", ignoreAtOutpost)));
            job.AutonomousObjectives.Add(entry);
            added.Add((job, entry));
            any = true;
        }
        // Forget jobs that were unloaded meanwhile.
        added.RemoveAll(entry => !JobPrefab.Prefabs.Contains(entry.Job));
        return any;
    }

    /// <summary>
    /// Whether the idle entry for <paramref name="orderIdentifier"/> on this character's job is one the mod added (not
    /// one the job had already, e.g. vanilla's own).
    /// </summary>
    public static bool IsAdded(Character character, Identifier orderIdentifier)
    {
        return character.Info?.Job?.Prefab is JobPrefab job
            && added.Any(entry => entry.Job == job && entry.Entry.Identifier == orderIdentifier);
    }

    public static void RemoveAll()
    {
        foreach (var (job, entry) in added)
        {
            job.AutonomousObjectives.Remove(entry);
        }
        added.Clear();
    }
}
