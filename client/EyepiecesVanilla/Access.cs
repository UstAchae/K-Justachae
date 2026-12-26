using System;

[assembly: System.Runtime.CompilerServices.IgnoresAccessChecksTo("KNvgsVanilla")]

namespace System.Runtime.CompilerServices
{
    // (read by the runtime itself: the mod's own working is reached as if it were ours)
    [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
    internal sealed class IgnoresAccessChecksToAttribute : Attribute
    {
        public IgnoresAccessChecksToAttribute(string assemblyName) => AssemblyName = assemblyName;
        public string AssemblyName { get; }
    }
}
