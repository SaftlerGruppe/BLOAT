using System.Runtime.CompilerServices;

// BaroRemote drives parts of the game the plugin services do not cover (running console commands,
// starting rounds, enabling content packages). Those are internal to the game, so the mod is built
// against the publicized reference assemblies, and these attributes tell the .NET runtime to allow
// the access. This is the mechanism the official modding documentation describes:
// https://regalis11.github.io/BaroModDoc/Plugins/PublicizedAssemblies.html
[assembly: IgnoresAccessChecksTo("BarotraumaCore")]
[assembly: IgnoresAccessChecksTo("Barotrauma")]
[assembly: IgnoresAccessChecksTo("DedicatedServer")]

