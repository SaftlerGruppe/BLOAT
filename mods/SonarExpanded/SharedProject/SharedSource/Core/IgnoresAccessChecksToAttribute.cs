// The mod compiles against the template's publicized reference assemblies (BuildData.props,
// UsePublicizedAssemblies), so it can read the vanilla Sonar's private state (zoom, active pings,
// sonar blips) directly instead of through reflection. At runtime the game's real assemblies still
// mark those members private; this attribute tells the .NET runtime to allow the access from this
// plugin. It only affects this assembly and only the listed game assemblies.
//
// HarmonyX's MonoMod.Utils ships a public copy of the attribute too (CS0436); the runtime matches it by name, so
// our own internal copy is used to keep this assembly free of a dependency for it.
#pragma warning disable CS0436
#if CLIENT
[assembly: System.Runtime.CompilerServices.IgnoresAccessChecksTo("Barotrauma")]
#elif SERVER
[assembly: System.Runtime.CompilerServices.IgnoresAccessChecksTo("DedicatedServer")]
#endif
[assembly: System.Runtime.CompilerServices.IgnoresAccessChecksTo("BarotraumaCore")]
#pragma warning restore CS0436

namespace System.Runtime.CompilerServices
{
    /// <summary>
    /// Recognised by the .NET runtime by name; it is not part of the public class library, so assemblies
    /// that use it declare it themselves.
    /// </summary>
    [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
    internal sealed class IgnoresAccessChecksToAttribute : Attribute
    {
        public IgnoresAccessChecksToAttribute(string assemblyName)
        {
            AssemblyName = assemblyName;
        }

        public string AssemblyName { get; }
    }
}
