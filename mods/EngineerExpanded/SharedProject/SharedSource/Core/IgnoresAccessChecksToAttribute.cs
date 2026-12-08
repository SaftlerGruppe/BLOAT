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
    /// Recognised by the .NET runtime by name; allows this plugin to access publicized internal members
    /// of the listed Barotrauma assemblies at runtime without reflection overhead.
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
