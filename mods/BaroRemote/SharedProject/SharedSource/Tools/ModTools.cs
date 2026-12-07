using System.Diagnostics;
using System.Text.Json.Nodes;
using Barotrauma;
using Barotrauma.Plugins;
using BaroRemote.Core;
using BaroRemote.Testing;

namespace BaroRemote.Tools;

/// <summary>Lists, enables and reloads content packages (mods).</summary>
public static class ModTools
{
    /// <summary>Work to do at the start of the next update, after the reply to the current call was sent.</summary>
    private static Action? deferred;

    public static ToolDef[] Create() =>
    [
        ToolDef.Sync(
            "mods_list",
            "Lists installed content packages (mods): name, version, source (local, workshop or dlc), whether enabled " +
            "and at which position, whether the package has code (a C# plugin), whether its plugin is loaded, its " +
            "code-approval status (approved, new, modified, moved) and load errors. Use it to check that the mod under " +
            "test is enabled and loaded, and after mods_reload to see errors.",
            """
            {"type":"object","properties":{
              "enabled_only":{"type":"boolean","default":false},
              "name":{"type":"string","description":"Only packages whose name contains this (case-insensitive)."},
              "offset":{"type":"integer","minimum":0,"default":0},
              "limit":{"type":"integer","minimum":1,"maximum":200,"default":100}
            },"additionalProperties":false}
            """,
            List),

        ToolDef.Sync(
            "mods_set_enabled",
            "Sets the list of enabled regular packages, in priority order (first = highest priority), and loads or unloads " +
            "content accordingly. Packages not in the list are disabled. Only possible outside a round (lobby or main " +
            "menu). Returns the resulting list and the errors logged while loading. The change lasts until the game " +
            "exits; it is not written to the game's config. Keep BaroRemote in the list: removing it unloads this " +
            "server and the connection drops (allowed only with allow_disable_self). On a client, code packages " +
            "that are new or modified need a human to approve them in the game's mod menu, unless the host listed them " +
            "in the dev setting bloat_baroremote_auto_approve_code_packages. No Workshop download.",
            """
            {"type":"object","properties":{
              "packages":{"type":"array","items":{"type":"string"},"description":"Package names (as in mods_list), highest priority first."},
              "allow_disable_self":{"type":"boolean","default":false}
            },"required":["packages"],"additionalProperties":false}
            """,
            SetEnabled, mutating: true),

        ToolDef.Sync(
            "mods_reload",
            "Reloads one content package from disk: re-reads its filelist.xml and, if it is enabled, unloads and loads " +
            "its content again. This is the fast loop for XML mods: edit the XML, call mods_reload, start a new round. " +
            "Only possible outside a round. Returns the errors logged while loading. Reloading BaroRemote itself is " +
            "applied after the reply is sent and drops the connection for a moment. For a code package this restarts its " +
            "plugin (Dispose, then Init) and reloads its XML, but a rebuilt DLL is NOT picked up: restart the game for that.",
            """{"type":"object","properties":{"package":{"type":"string","description":"Package name as in mods_list."}},"required":["package"],"additionalProperties":false}""",
            Reload, mutating: true),
    ];

    /// <summary>Runs work that was put off until the reply to the previous call was sent. Called every update.</summary>
    public static void RunDeferred()
    {
        if (deferred is not { } action) { return; }
        deferred = null;
        try
        {
            action();
        }
        catch (Exception e)
        {
            Log.Error("A deferred mod change failed.", e);
        }
    }

    private static ContentPackage Self => Services.Settings.ContentPackage;

    private static void RequireNoRound(string tool)
    {
        if (GameState.RoundRunning)
        {
            throw new ToolException($"{tool} is only possible outside a round (the game shows \"{GameState.ScreenName}\"). Call round_end first.");
        }
#if SERVER
        if (GameMain.Server is { GameStarted: true } or { initiatedStartGame: true })
        {
            throw new ToolException($"{tool} is not possible while a round is starting or running. Call round_end first.");
        }
#else
        if (GameMain.Client != null)
        {
            throw new ToolException($"{tool} is not possible on a client connected to a server: the server decides which mods are enabled.");
        }
        if (Screen.Selected != GameMain.MainMenuScreen)
        {
            throw new ToolException($"{tool} needs the main menu, but the game shows \"{GameState.ScreenName}\".");
        }
#endif
    }

    // --- mods_list ----------------------------------------------------------------------------

    private static JsonObject List(JsonObject args)
    {
        bool enabledOnly = Args.Bool(args, "enabled_only") ?? false;
        string? name = Args.Str(args, "name");
        int offset = Math.Max(0, Args.Int(args, "offset", 0));
        int limit = Math.Clamp(Args.Int(args, "limit", 100), 1, 200);

        IReadOnlyList<RegularPackage> enabled = ContentPackageManager.EnabledPackages.Regular;

        // Enabled packages first, in their order, then the rest by name.
        List<RegularPackage> all = enabled
            .Concat(ContentPackageManager.RegularPackages.Where(p => !enabled.Contains(p)).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
            .Where(p => !enabledOnly || enabled.Contains(p))
            .Where(p => name == null || p.Name.Contains(name, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var page = new JsonArray();
        foreach (RegularPackage package in all.Skip(offset).Take(limit)) { page.Add(Describe(package)); }

        var result = new JsonObject
        {
            ["core"] = ContentPackageManager.EnabledPackages.Core?.Name,
            ["total"] = all.Count,
            ["offset"] = offset,
            ["packages"] = page,
            ["note"] = "enabled_position 1 is the top of the list (highest priority). The game loads the list bottom-up.",
        };
        if (offset + page.Count < all.Count) { result["next_offset"] = offset + page.Count; }
        return result;
    }

    private static JsonObject Describe(RegularPackage package)
    {
        IReadOnlyList<RegularPackage> enabled = ContentPackageManager.EnabledPackages.Regular;
        int position = -1;
        for (int i = 0; i < enabled.Count; i++)
        {
            if (enabled[i] == package) { position = i + 1; }
        }

        PluginInfoFile[] pluginFiles = package.GetFiles<PluginInfoFile>().ToArray();
        bool hasCode = pluginFiles.Length > 0;

        var json = new JsonObject
        {
            ["name"] = package.Name,
            ["version"] = package.ModVersion,
            ["game_version"] = package.GameVersion.ToString(),
            ["source"] = SourceOf(package),
            ["path"] = package.Path,
            ["enabled"] = position > 0,
            ["has_code"] = hasCode,
        };
        if (position > 0) { json["enabled_position"] = position; }

        if (hasCode)
        {
            json["plugin_loaded"] = PluginLoader.LoadedPlugins.Any(p => p.Info.ContentPackage == package);
            json["approval"] = ApprovalOf(pluginFiles);
#if SERVER
            json["approval_note"] = "A dedicated server loads code packages without approval.";
#else
            json["needs_human_approval"] = package.FilesThatShouldPromptWarning.Any() && !IsAutoApproved(package);
#endif
        }

        var errors = new JsonArray();
        foreach (ContentPackage.LoadError error in package.FatalLoadErrors) { errors.Add(error.Message); }
        foreach (var dependency in package.MissingDependencies) { errors.Add("Missing dependency: " + dependency); }
        if (ContentPackageManager.EnabledPackages.FailedRegular.Contains(package)) { errors.Add("The game refused to enable this package."); }
        if (errors.Count > 0) { json["errors"] = errors; }
        return json;
    }

    private static string SourceOf(ContentPackage package)
    {
        if (ContentPackageManager.LocalPackages.Contains(package)) { return "local"; }
        if (ContentPackageManager.WorkshopPackages.Contains(package)) { return "workshop"; }
        return "dlc";
    }

    private static string ApprovalOf(IEnumerable<PluginInfoFile> files)
    {
        PluginApprovalStatus[] statuses = files.SelectMany(f => ContentPackageManager.GetApprovalStatus(f).Values).ToArray();
        if (statuses.Length == 0) { return "no_assembly_for_this_platform"; }
        if (statuses.Contains(PluginApprovalStatus.Modified)) { return "modified"; }
        if (statuses.Contains(PluginApprovalStatus.New)) { return "new"; }
        if (statuses.Contains(PluginApprovalStatus.Moved)) { return "moved"; }
        return statuses.All(s => s == PluginApprovalStatus.Approved) ? "approved" : "unknown";
    }

    private static RegularPackage Find(string name)
    {
        RegularPackage[] matches = ContentPackageManager.RegularPackages
            .Where(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || p.Path.Equals(name, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (matches.Length == 0)
        {
            string[] similar = ContentPackageManager.RegularPackages
                .Where(p => p.Name.Contains(name, StringComparison.OrdinalIgnoreCase)).Select(p => p.Name).Take(8).ToArray();
            throw new ToolException($"No installed package named \"{name}\"." + (similar.Length > 0 ? " Similar: " + string.Join(", ", similar) + "." : " See mods_list."));
        }

        // The same mod may be installed from the Workshop and as a local copy: the local copy is the one under development.
        return matches.FirstOrDefault(p => ContentPackageManager.LocalPackages.Contains(p)) ?? matches[0];
    }

    // --- Code-mod approval --------------------------------------------------------------------

    /// <summary>
    /// The dev-only setting: local packages the host has listed may be approved without the dialog.
    /// Never anything from the Workshop, never anything not listed.
    /// </summary>
    private static bool IsAutoApproved(ContentPackage package)
        => ContentPackageManager.LocalPackages.Contains(package)
           && RemoteSettings.AutoApproveCodePackages.Contains(package.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Makes sure every package that is about to be enabled may run its code.
    /// </summary>
    /// <remarks>
    /// The game's own approval prompt belongs to its mod menu and its startup. Enabling packages
    /// from code goes around both, so the same rule is applied here. A dedicated server has no
    /// approval at all: vanilla loads every code package there.
    /// </remarks>
    private static void RequireApproval(IEnumerable<RegularPackage> packages)
    {
#if CLIENT
        RegularPackage[] unapproved = packages.Where(p => p.FilesThatShouldPromptWarning.Any()).ToArray();
        if (unapproved.Length == 0) { return; }

        RegularPackage[] blocked = unapproved.Where(p => !IsAutoApproved(p)).ToArray();
        if (blocked.Length > 0)
        {
            throw new ToolException(
                $"These packages contain new or modified code that a human must approve first: {string.Join(", ", blocked.Select(p => p.Name))}. " +
                "Ask the user to enable them once in the game's mod menu and accept the prompt. For local mods under development the user can " +
                "instead list them in bloat_baroremote_auto_approve_code_packages in BaroRemoteSettings.xml (dev only).");
        }

        Log.Warning($"AUTO-APPROVING code packages because of the dev setting bloat_baroremote_auto_approve_code_packages: {string.Join(", ", unapproved.Select(p => p.Name))}");
        ContentPackageManager.ApproveContentPackages(unapproved);
#endif
    }

    /// <summary>Logged on every startup, so an enabled dev setting cannot go unnoticed.</summary>
    public static void AnnounceAutoApprove()
    {
        if (RemoteSettings.AutoApproveCodePackages.Count == 0) { return; }
#if CLIENT
        Log.Warning("DEV SETTING ACTIVE: code of these LocalMods packages is approved without the prompt when BaroRemote enables or reloads them: " +
                    string.Join(", ", RemoteSettings.AutoApproveCodePackages) +
                    $". Remove bloat_baroremote_auto_approve_code_packages from {RemoteSettings.SettingsFolder}/BaroRemoteSettings.xml to turn this off.");
#else
        Log.Warning("bloat_baroremote_auto_approve_code_packages is set but has no effect on a dedicated server, which loads code packages without approval.");
#endif
    }

    // --- mods_set_enabled / mods_reload -------------------------------------------------------

    private static JsonObject SetEnabled(JsonObject args)
    {
        RequireNoRound("mods_set_enabled");

        JsonArray names = Args.Arr(args, "packages") ?? throw new ToolException("Missing required argument \"packages\".");
        var wanted = new List<RegularPackage>();
        foreach (JsonNode? node in names)
        {
            RegularPackage package = Find(node?.ToString() ?? "");
            if (!wanted.Contains(package)) { wanted.Add(package); }
        }

        IReadOnlyList<RegularPackage> current = ContentPackageManager.EnabledPackages.Regular;
        RequireApproval(wanted.Where(p => !current.Contains(p)));

        bool disablesSelf = current.Contains(Self) && !wanted.Contains(Self);
        if (disablesSelf)
        {
            if (!(Args.Bool(args, "allow_disable_self") ?? false))
            {
                throw new ToolException("The list does not contain BaroRemote. Disabling it unloads this server. Add \"BaroRemote\" to the list, or pass allow_disable_self=true if that is what you want.");
            }

            deferred = () => Apply(wanted);
            return new JsonObject
            {
                ["deferred"] = true,
                ["note"] = "BaroRemote is being disabled: the change is applied after this reply and this server stops. Enable the mod in the game to get it back.",
            };
        }

        return Apply(wanted);
    }

    private static JsonObject Apply(List<RegularPackage> wanted)
    {
        long logCursor = LogCapture.NextCursor;
        long started = Stopwatch.GetTimestamp();

        ContentPackageManager.EnabledPackages.SetRegular(wanted);
        AfterPackagesChanged();

        var enabled = new JsonArray();
        foreach (RegularPackage package in ContentPackageManager.EnabledPackages.Regular) { enabled.Add(package.Name); }

        var notEnabled = new JsonArray();
        foreach (RegularPackage package in wanted.Where(p => !ContentPackageManager.EnabledPackages.Regular.Contains(p))) { notEnabled.Add(Describe(package)); }

        var result = new JsonObject
        {
            ["enabled"] = enabled,
            ["errors"] = ErrorsSince(logCursor),
            ["seconds"] = JsonUtil.R(Stopwatch.GetElapsedTime(started).TotalSeconds),
            ["logs_cursor"] = logCursor,
        };
        if (notEnabled.Count > 0) { result["not_enabled"] = notEnabled; }
        return result;
    }

    private static JsonObject Reload(JsonObject args)
    {
        RequireNoRound("mods_reload");
        RegularPackage package = Find(Args.RequiredStr(args, "package"));

        if (package == Self)
        {
            deferred = () => ReloadNow(package);
            return new JsonObject
            {
                ["deferred"] = true,
                ["note"] = "BaroRemote reloads itself after this reply. The connection drops for a moment: poll /health or game_state until it answers again.",
            };
        }
        return ReloadNow(package);
    }

    /// <summary>Packages (by path) that a failed reload disabled, with the list position they had.</summary>
    private static readonly Dictionary<string, int> disabledByFailedReload = [];

    private static JsonObject ReloadNow(RegularPackage package)
    {
        long logCursor = LogCapture.NextCursor;
        long started = Stopwatch.GetTimestamp();
        string name = package.Name;
        string path = package.Path;

        IReadOnlyList<RegularPackage> enabled = ContentPackageManager.EnabledPackages.Regular;
        int index = enabled.IndexOf(package);

        // The game disables a package whose content fails to load. Remember where it was, so that the
        // reload after the fix puts it back instead of leaving the agent with a silently disabled mod.
        bool restoring = false;
        if (index < 0 && disabledByFailedReload.TryGetValue(path, out int formerIndex))
        {
            restoring = true;
            index = formerIndex;
        }
        bool hasCode = package.GetFiles<PluginInfoFile>().Any();

#if CLIENT
        // A reload re-enables the package without any approval check. For code packages, take the
        // package out first, look at the reloaded files, and only put it back if its code may run.
        if (index >= 0 && hasCode)
        {
            ContentPackageManager.EnabledPackages.SetRegular(enabled.Where(p => p != package).ToArray());
        }
#endif

        Result<ContentPackage, Exception> result = ContentPackageManager.ReloadContentPackage(package);
        if (!result.TryUnwrapSuccess(out ContentPackage? reloaded))
        {
            string reason = result.TryUnwrapFailure(out Exception? e) ? e.Message : "unknown error";
            throw new ToolException($"Could not reload {name}: {reason}");
        }

        RegularPackage? fresh = ContentPackageManager.RegularPackages.FirstOrDefault(p => p.Path == path) ?? reloaded as RegularPackage;
        string? approvalProblem = null;

#if CLIENT
        if (index >= 0 && hasCode && fresh != null)
        {
            try
            {
                RequireApproval([fresh]);
                List<RegularPackage> list = ContentPackageManager.EnabledPackages.Regular.ToList();
                list.Insert(Math.Min(index, list.Count), fresh);
                ContentPackageManager.EnabledPackages.SetRegular(list);
            }
            catch (ToolException e)
            {
                approvalProblem = e.Message + " The package was reloaded but is now disabled.";
            }
        }
#endif
        if (restoring && fresh != null && approvalProblem == null && !ContentPackageManager.EnabledPackages.Regular.Contains(fresh))
        {
            try
            {
                RequireApproval([fresh]);
                List<RegularPackage> list = ContentPackageManager.EnabledPackages.Regular.ToList();
                list.Insert(Math.Min(index, list.Count), fresh);
                ContentPackageManager.EnabledPackages.SetRegular(list);
            }
            catch (ToolException e)
            {
                approvalProblem = e.Message;
            }
        }

        bool nowEnabled = fresh != null && ContentPackageManager.EnabledPackages.Regular.Contains(fresh);
        string? disabledNote = null;
        if ((index >= 0 || restoring) && !nowEnabled)
        {
            disabledByFailedReload[path] = Math.Max(index, 0);
            disabledNote = "The package failed to load and the game disabled it. Fix the errors and call mods_reload again: it is enabled again when it loads cleanly.";
        }
        else
        {
            disabledByFailedReload.Remove(path);
        }
        AfterPackagesChanged();

        var json = new JsonObject
        {
            ["package"] = fresh != null ? Describe(fresh) : new JsonObject { ["name"] = name },
            ["errors"] = ErrorsSince(logCursor),
            ["seconds"] = JsonUtil.R(Stopwatch.GetElapsedTime(started).TotalSeconds),
            ["logs_cursor"] = logCursor,
        };
        if (approvalProblem != null) { json["error"] = approvalProblem; }
        if (disabledNote != null) { json["disabled"] = disabledNote; }
        if (hasCode)
        {
            json["note"] = "This package has code. Its plugin was unloaded and started again, but the game usually keeps running the build it loaded first: a rebuilt DLL only takes effect after a restart of the game.";
        }
        return json;
    }

    private static void AfterPackagesChanged()
    {
        // Submarines can come from packages: the round tools look them up by name.
        SubmarineInfo.RefreshSavedSubs();
        GameEvents.Add("mods_changed", new JsonObject
        {
            ["enabled"] = new JsonArray(ContentPackageManager.EnabledPackages.Regular.Select(p => (JsonNode?)JsonValue.Create(p.Name)).ToArray()),
        });
    }

    private static JsonArray ErrorsSince(long cursor)
    {
        var errors = new JsonArray();
        foreach (LogEntry entry in LogCapture.Read(cursor, LogLevel.Error, null, 30, out _, out _))
        {
            errors.Add(entry.Text.Length > 1200 ? entry.Text[..1200] + " ..." : entry.Text);
        }
        return errors;
    }
}
