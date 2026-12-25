using System;

[assembly: System.Runtime.CompilerServices.IgnoresAccessChecksTo("JustachaeThirdPersonCamera")]

namespace System.Runtime.CompilerServices
{
    // (read by the runtime itself: K-3PS-C's own working is reached as if it were ours)
    [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
    internal sealed class IgnoresAccessChecksToAttribute : Attribute
    {
        public IgnoresAccessChecksToAttribute(string assemblyName) => AssemblyName = assemblyName;
        public string AssemblyName { get; }
    }
}
