using CrewExpanded.Core.Settings;

namespace CrewExpanded.Core;

/// <summary>
/// Every setting of the mod, grouped by order the way the settings page shows them. Each order's block has the same
/// shape: its on/off switch, its idle mode where it has one, its own settings, then advanced tuning (hidden on the
/// settings page until the player asks for it).
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Registration order is display order within a heading (<see cref="SettingsRegistry"/>).</item>
/// <item>The identifiers (the string after the group) are the keys of players' saved settings and of the test
/// scenarios: never rename one. Older settings kept the identifiers they had before the settings were grouped.</item>
/// <item>Defaults keep the behaviour the mod had before a setting existed for it.</item>
/// </list>
/// </remarks>
public static class ModSettings
{
    public static void Register()
    {
        General.Register();
        Restock.Register();
        Mine.Register();
        Clean.Register();
        Deconstruct.Register();
        Recycle.Register();
        Loot.Register();
        Sort.Register();
        Gunnery.Register();
        Helm.Register();
    }

    /// <summary>What every order shares.</summary>
    public static class General
    {
        /// <summary>No order ever puts anything into a personal locker (container tag <c>crewcab</c>).</summary>
        public static BoolOption NoCrewCabinets { get; private set; } = null!;

        internal static void Register()
        {
            NoCrewCabinets = SettingsRegistry.Bool(SettingGroup.General, "storagenocrewcabinets", true);
        }
    }

    /// <summary>Restock, the mod's take on vanilla's Load Items (docs/PLAN.md).</summary>
    public static class Restock
    {
        /// <summary>Off: vanilla's Load Items runs as if the mod weren't there, and nobody restocks when idle.</summary>
        public static BoolOption Enabled { get; private set; } = null!;
        public static IdleMode Idle { get; private set; } = null!;
        /// <summary>Stored gear and devices below this condition fraction get a fresh tank or cell (plan G3).</summary>
        public static FloatOption Threshold { get; private set; } = null!;
        /// <summary>Plan G1.</summary>
        public static BoolOption StoredDivingGear { get; private set; } = null!;
        /// <summary>Plan G2.</summary>
        public static BoolOption Devices { get; private set; } = null!;
        /// <summary>Advanced: seconds between searches for new things to restock.</summary>
        public static FloatOption SearchInterval { get; private set; } = null!;

        internal static void Register()
        {
            SettingGroup group = SettingGroup.Restock;
            Enabled = SettingsRegistry.Bool(group, "restockenabled", true);
            Idle = new IdleMode(group, Enabled, "autonomousenabled", "autonomousjobs", "autonomousfallback",
                defaultEnabled: true, defaultJobs: "assistant", defaultFallback: true);
            Threshold = SettingsRegistry.Float(group, "restockthreshold", 0.25f, 0.05f, 0.95f, 0.05f, SettingUnit.Percent);
            StoredDivingGear = SettingsRegistry.Bool(group, "restockstoreddivinggear", true);
            Devices = SettingsRegistry.Bool(group, "restockdevices", true);
            SearchInterval = SettingsRegistry.Float(group, "restocksearchinterval", 10f, 2f, 60f, 1f, SettingUnit.Seconds, advanced: true);
        }
    }

    /// <summary>Mine Nearby (docs/MINE_NEARBY.md).</summary>
    public static class Mine
    {
        /// <summary>Off: bots given the order say it's switched off and do nothing.</summary>
        public static BoolOption Enabled { get; private set; } = null!;
        /// <summary>Idle bots do it on their own; off by default (docs/SETTINGS.md, idle modes).</summary>
        public static IdleMode Idle { get; private set; } = null!;
        /// <summary>Search radius around the sub, in meters.</summary>
        public static FloatOption RangeMeters { get; private set; } = null!;
        /// <summary>Bots outside turn back when the suit's tank drops below this fraction.</summary>
        public static FloatOption ReturnOxygen { get; private set; } = null!;
        /// <summary>Seconds outside before a bot turns back.</summary>
        public static FloatOption MaxTripTime { get; private set; } = null!;
        /// <summary>Bots below this health fraction don't go out, and come back.</summary>
        public static FloatOption MinHealth { get; private set; } = null!;
        /// <summary>A plasma cutter's tank must hold at least this fraction to be taken out.</summary>
        public static FloatOption MinCutterTank { get; private set; } = null!;
        /// <summary>Bots only leave while the sub moves slower than this, in m/s.</summary>
        public static FloatOption MaxSubSpeed { get; private set; } = null!;
        /// <summary>Advanced: hostiles closer than this, in meters, send bots outside home.</summary>
        public static FloatOption EnemyDistance { get; private set; } = null!;
        /// <summary>Advanced: oxygen kept back for the swim home, as a fraction of a full tank.</summary>
        public static FloatOption OxygenMargin { get; private set; } = null!;
        /// <summary>Advanced: a spare cutter tank must hold at least this fraction to be taken along.</summary>
        public static FloatOption MinSpareTank { get; private set; } = null!;
        /// <summary>Advanced: seconds a bot tries to cut a mineral free before giving up on it.</summary>
        public static FloatOption MaxCutTime { get; private set; } = null!;
        /// <summary>Advanced: seconds a target the bot gave up on is left alone (doubles with every failure).</summary>
        public static FloatOption RetryDelay { get; private set; } = null!;
        /// <summary>Advanced: shortest time between two of the same status lines.</summary>
        public static FloatOption SpeechInterval { get; private set; } = null!;

        internal static void Register()
        {
            SettingGroup group = SettingGroup.Mine;
            Enabled = SettingsRegistry.Bool(group, "mineenabled", true);
            Idle = new IdleMode(group, Enabled, "mineautonomousenabled", "mineautonomousjobs", "mineautonomousfallback",
                // No fallback by default: leaving the sub is risky, so only bots of the preferred jobs go out unless asked to.
                defaultEnabled: false, defaultJobs: "assistant", defaultFallback: false);
            RangeMeters = SettingsRegistry.Float(group, "miningrange", 200f, 50f, 400f, 10f, SettingUnit.Meters);
            ReturnOxygen = SettingsRegistry.Float(group, "miningreturnoxygen", 0.35f, 0.1f, 0.9f, 0.05f, SettingUnit.Percent);
            MaxTripTime = SettingsRegistry.Float(group, "miningmaxtriptime", 150f, 60f, 600f, 10f, SettingUnit.Seconds);
            MinHealth = SettingsRegistry.Float(group, "mineminhealth", 0.75f, 0.1f, 1f, 0.05f, SettingUnit.Percent);
            MinCutterTank = SettingsRegistry.Float(group, "minemincuttertank", 0.2f, 0.05f, 0.9f, 0.05f, SettingUnit.Percent);
            MaxSubSpeed = SettingsRegistry.Float(group, "minemaxsubspeed", 0.5f, 0.1f, 5f, 0.1f, SettingUnit.MetersPerSecond);
            EnemyDistance = SettingsRegistry.Float(group, "mineenemydistance", 15f, 5f, 50f, 1f, SettingUnit.Meters, advanced: true);
            OxygenMargin = SettingsRegistry.Float(group, "mineoxygenmargin", 0.1f, 0f, 0.3f, 0.01f, SettingUnit.Percent, advanced: true);
            MinSpareTank = SettingsRegistry.Float(group, "mineminsparetank", 0.5f, 0.2f, 1f, 0.05f, SettingUnit.Percent, advanced: true);
            MaxCutTime = SettingsRegistry.Float(group, "minemaxcuttime", 45f, 15f, 120f, 5f, SettingUnit.Seconds, advanced: true);
            RetryDelay = SettingsRegistry.Float(group, "mineretrydelay", 60f, 10f, 300f, 10f, SettingUnit.Seconds, advanced: true);
            SpeechInterval = SettingsRegistry.Float(group, "minespeechinterval", 60f, 10f, 300f, 10f, SettingUnit.Seconds, advanced: true);
        }
    }

    /// <summary>Clean Stains (docs/CLEAN_STAINS.md).</summary>
    public static class Clean
    {
        /// <summary>Off: bots given the order say it's switched off and do nothing, and nobody cleans when idle.</summary>
        public static BoolOption Enabled { get; private set; } = null!;
        public static IdleMode Idle { get; private set; } = null!;
        /// <summary>Idle cleaning only takes ethanol while the sub holds more than this many bottles (rule 7).</summary>
        public static FloatOption EthanolReserve { get; private set; } = null!;
        /// <summary>Rooms flooded above this fraction are left alone.</summary>
        public static FloatOption MaxWater { get; private set; } = null!;
        /// <summary>Advanced: seconds a bot sprays one stain before giving up on it.</summary>
        public static FloatOption MaxSprayTime { get; private set; } = null!;
        /// <summary>Advanced: seconds a stain the bot gave up on is left alone (doubles with every failure).</summary>
        public static FloatOption RetryDelay { get; private set; } = null!;
        /// <summary>Advanced: shortest time between two of the same status lines.</summary>
        public static FloatOption SpeechInterval { get; private set; } = null!;

        internal static void Register()
        {
            SettingGroup group = SettingGroup.Clean;
            Enabled = SettingsRegistry.Bool(group, "cleanenabled", true);
            Idle = new IdleMode(group, Enabled, "cleanautonomousenabled", "cleanautonomousjobs", "cleanautonomousfallback",
                defaultEnabled: true, defaultJobs: "assistant", defaultFallback: true);
            EthanolReserve = SettingsRegistry.Float(group, "cleanethanolreserve", 3f, 0f, 10f, 1f, SettingUnit.Count);
            MaxWater = SettingsRegistry.Float(group, "cleanmaxwater", 0.25f, 0f, 1f, 0.05f, SettingUnit.Percent);
            MaxSprayTime = SettingsRegistry.Float(group, "cleanmaxspraytime", 20f, 5f, 60f, 1f, SettingUnit.Seconds, advanced: true);
            RetryDelay = SettingsRegistry.Float(group, "cleanretrydelay", 60f, 10f, 300f, 10f, SettingUnit.Seconds, advanced: true);
            SpeechInterval = SettingsRegistry.Float(group, "cleanspeechinterval", 60f, 10f, 300f, 10f, SettingUnit.Seconds, advanced: true);
        }
    }

    /// <summary>Deconstruct, the mod's take on vanilla's Deconstruct Items (docs/DECONSTRUCT.md).</summary>
    public static class Deconstruct
    {
        /// <summary>Off: vanilla's Deconstruct Items runs as if the mod weren't there.</summary>
        public static BoolOption Enabled { get; private set; } = null!;
        /// <summary>Idle bots do it on their own; off by default (docs/SETTINGS.md, idle modes).</summary>
        public static IdleMode Idle { get; private set; } = null!;
        /// <summary>Most items a bot brings to a deconstructor in one trip.</summary>
        public static FloatOption MaxLoad { get; private set; } = null!;
        /// <summary>Advanced: seconds an item the bot gave up on is left alone.</summary>
        public static FloatOption RetryDelay { get; private set; } = null!;
        /// <summary>Advanced: shortest time between two of the same status lines.</summary>
        public static FloatOption SpeechInterval { get; private set; } = null!;

        internal static void Register()
        {
            SettingGroup group = SettingGroup.Deconstruct;
            Enabled = SettingsRegistry.Bool(group, "deconstructenabled", true);
            Idle = new IdleMode(group, Enabled, "deconstructautonomousenabled", "deconstructautonomousjobs", "deconstructautonomousfallback",
                defaultEnabled: false, defaultJobs: "assistant", defaultFallback: true);
            MaxLoad = SettingsRegistry.Float(group, "deconstructmaxload", 20f, 1f, 20f, 1f, SettingUnit.Count);
            RetryDelay = SettingsRegistry.Float(group, "deconstructretrydelay", 30f, 10f, 300f, 5f, SettingUnit.Seconds, advanced: true);
            SpeechInterval = SettingsRegistry.Float(group, "deconstructspeechinterval", 30f, 10f, 300f, 10f, SettingUnit.Seconds, advanced: true);
        }
    }

    /// <summary>Recycle (docs/RECYCLE.md).</summary>
    public static class Recycle
    {
        /// <summary>Off: bots given the order say it's switched off and do nothing.</summary>
        public static BoolOption Enabled { get; private set; } = null!;
        /// <summary>Idle bots do it on their own; off by default (docs/SETTINGS.md, idle modes).</summary>
        public static IdleMode Idle { get; private set; } = null!;
        /// <summary>Off: a refill that would use up the last of an ingredient aboard is skipped.</summary>
        public static BoolOption UseLastIngredient { get; private set; } = null!;
        /// <summary>Advanced: seconds an item or fabricator the bot gave up on is left alone.</summary>
        public static FloatOption RetryDelay { get; private set; } = null!;
        /// <summary>Advanced: shortest time between two of the same status lines.</summary>
        public static FloatOption SpeechInterval { get; private set; } = null!;

        internal static void Register()
        {
            SettingGroup group = SettingGroup.Recycle;
            Enabled = SettingsRegistry.Bool(group, "recycleenabled", true);
            Idle = new IdleMode(group, Enabled, "recycleautonomousenabled", "recycleautonomousjobs", "recycleautonomousfallback",
                defaultEnabled: false, defaultJobs: "assistant", defaultFallback: true);
            UseLastIngredient = SettingsRegistry.Bool(group, "recyclelastingredient", true);
            RetryDelay = SettingsRegistry.Float(group, "recycleretrydelay", 30f, 10f, 300f, 5f, SettingUnit.Seconds, advanced: true);
            SpeechInterval = SettingsRegistry.Float(group, "recyclespeechinterval", 30f, 10f, 300f, 10f, SettingUnit.Seconds, advanced: true);
        }
    }

    /// <summary>Loot Bodies, added to vanilla's Cleanup Items (docs/LOOT_BODIES.md).</summary>
    public static class Loot
    {
        /// <summary>Off: vanilla's Cleanup Items runs as if the mod weren't there, and nobody loots when idle.</summary>
        public static BoolOption Enabled { get; private set; } = null!;
        public static IdleMode Idle { get; private set; } = null!;
        /// <summary>Dead human enemies (pirates, bandits, hostile crews) are looted.</summary>
        public static BoolOption Humans { get; private set; } = null!;
        /// <summary>Dead monsters (crawlers, husks and the like) are looted.</summary>
        public static BoolOption Monsters { get; private set; } = null!;
        /// <summary>Suits and bags that don't fit in pockets are worn to carry them to storage.</summary>
        public static BoolOption WearToCarry { get; private set; } = null!;
        /// <summary>Loose items whose own storage is missing or full go into any storage with room.</summary>
        public static BoolOption StoreAnywhere { get; private set; } = null!;
        /// <summary>Advanced: seconds an item the bot couldn't loot or store is left alone.</summary>
        public static FloatOption RetryDelay { get; private set; } = null!;

        internal static void Register()
        {
            SettingGroup group = SettingGroup.Loot;
            Enabled = SettingsRegistry.Bool(group, "lootenabled", true);
            Idle = new IdleMode(group, Enabled, "lootautonomousenabled", "lootautonomousjobs", "lootautonomousfallback",
                defaultEnabled: true, defaultJobs: "assistant", defaultFallback: true);
            Humans = SettingsRegistry.Bool(group, "loothumans", true);
            Monsters = SettingsRegistry.Bool(group, "lootmonsters", true);
            WearToCarry = SettingsRegistry.Bool(group, "lootweartocarry", true);
            StoreAnywhere = SettingsRegistry.Bool(group, "lootstoreanywhere", true);
            RetryDelay = SettingsRegistry.Float(group, "lootretrydelay", 60f, 10f, 300f, 10f, SettingUnit.Seconds, advanced: true);
        }
    }

    /// <summary>Sort Storage (docs/SORT_STORAGE.md).</summary>
    public static class Sort
    {
        /// <summary>Off: bots given the order say it's switched off and do nothing.</summary>
        public static BoolOption Enabled { get; private set; } = null!;
        /// <summary>Idle bots do it on their own; off by default (docs/SETTINGS.md, idle modes).</summary>
        public static IdleMode Idle { get; private set; } = null!;
        /// <summary>The ordered bot first puts away what it carries but doesn't need (T8).</summary>
        public static BoolOption Pockets { get; private set; } = null!;
        /// <summary>Crates standing in a crate rack are unpacked (T2).</summary>
        public static BoolOption RackedCrates { get; private set; } = null!;
        /// <summary>A weapon in the bot's hands stays there.</summary>
        public static BoolOption KeepHeldWeapon { get; private set; } = null!;
        /// <summary>Advanced: seconds between checks once everything is sorted.</summary>
        public static FloatOption RescanInterval { get; private set; } = null!;
        /// <summary>Advanced: seconds an item the bot gave up on is left alone.</summary>
        public static FloatOption RetryDelay { get; private set; } = null!;
        /// <summary>Advanced: shortest time between two of the same status lines.</summary>
        public static FloatOption SpeechInterval { get; private set; } = null!;

        internal static void Register()
        {
            SettingGroup group = SettingGroup.Sort;
            Enabled = SettingsRegistry.Bool(group, "sortenabled", true);
            Idle = new IdleMode(group, Enabled, "sortautonomousenabled", "sortautonomousjobs", "sortautonomousfallback",
                defaultEnabled: false, defaultJobs: "assistant", defaultFallback: true);
            Pockets = SettingsRegistry.Bool(group, "sortpockets", true);
            RackedCrates = SettingsRegistry.Bool(group, "sortrackedcrates", true);
            KeepHeldWeapon = SettingsRegistry.Bool(group, "sortkeepheldweapon", true);
            RescanInterval = SettingsRegistry.Float(group, "sortrescaninterval", 30f, 5f, 300f, 5f, SettingUnit.Seconds, advanced: true);
            RetryDelay = SettingsRegistry.Float(group, "sortretrydelay", 30f, 10f, 300f, 5f, SettingUnit.Seconds, advanced: true);
            SpeechInterval = SettingsRegistry.Float(group, "sortspeechinterval", 30f, 10f, 300f, 10f, SettingUnit.Seconds, advanced: true);
        }
    }

    /// <summary>What the mod adds to vanilla's Operate Weapons (docs/GUNNERY_AND_HELM.md).</summary>
    public static class Gunnery
    {
        /// <summary>A gunner whose turret can't reach anything moves to one that can.</summary>
        public static BoolOption SwitchTurrets { get; private set; } = null!;
        /// <summary>Advanced: seconds a turret must have had nothing in reach before its gunner leaves it.</summary>
        public static FloatOption SwitchDelay { get; private set; } = null!;
        /// <summary>Advanced: quiet seconds before a gunner goes back to the turret it was ordered to.</summary>
        public static FloatOption ReturnDelay { get; private set; } = null!;

        internal static void Register()
        {
            SettingGroup group = SettingGroup.Gunnery;
            SwitchTurrets = SettingsRegistry.Bool(group, "gunneryswitchturrets", true);
            SwitchDelay = SettingsRegistry.Float(group, "gunneryswitchdelay", 2f, 0.5f, 15f, 0.5f, SettingUnit.Seconds, advanced: true);
            ReturnDelay = SettingsRegistry.Float(group, "gunneryreturndelay", 20f, 5f, 120f, 5f, SettingUnit.Seconds, advanced: true);
        }
    }

    /// <summary>What the mod adds to vanilla's Steer (docs/GUNNERY_AND_HELM.md).</summary>
    public static class Helm
    {
        /// <summary>A bot navigating to an outpost docks there.</summary>
        public static BoolOption Dock { get; private set; } = null!;
        /// <summary>Off: in a campaign the bot lines the sub up and leaves the docking, which changes the level, to the players.</summary>
        public static BoolOption DockInCampaign { get; private set; } = null!;
        /// <summary>Advanced: the approach starts this close to the outpost's port, in meters.</summary>
        public static FloatOption DockRange { get; private set; } = null!;
        /// <summary>Advanced: seconds before a bot gives up on an approach.</summary>
        public static FloatOption DockTimeout { get; private set; } = null!;

        internal static void Register()
        {
            SettingGroup group = SettingGroup.Helm;
            Dock = SettingsRegistry.Bool(group, "helmdock", true);
            DockInCampaign = SettingsRegistry.Bool(group, "helmdockincampaign", false);
            DockRange = SettingsRegistry.Float(group, "helmdockrange", 150f, 30f, 400f, 10f, SettingUnit.Meters, advanced: true);
            DockTimeout = SettingsRegistry.Float(group, "helmdocktimeout", 300f, 60f, 900f, 30f, SettingUnit.Seconds, advanced: true);
        }
    }
}
