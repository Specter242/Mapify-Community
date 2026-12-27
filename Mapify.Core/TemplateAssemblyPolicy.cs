using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace Mapify.Core
{
    /// <summary>Trust installation provenance, never a mod's assembly-name prefix.</summary>
    public sealed class TemplateAssemblyPolicy
    {
        private readonly string managedDirectory;
        private readonly HashSet<Assembly> trustedAssemblies;
        private readonly Dictionary<Assembly, bool> allowed = new Dictionary<Assembly, bool>();
        private static readonly StringComparison pathComparison = Path.DirectorySeparatorChar == '\\'
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        public TemplateAssemblyPolicy(string managedDirectory, params Assembly[] trustedAssemblies)
        {
            this.managedDirectory = Path.GetFullPath(managedDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            this.trustedAssemblies = new HashSet<Assembly>(trustedAssemblies);
        }

        public bool IsAllowed(Assembly assembly)
        {
            if (trustedAssemblies.Contains(assembly)) return true;
            if (allowed.TryGetValue(assembly, out bool result)) return result;
            try { result = !assembly.IsDynamic && IsShippedLocation(assembly.Location); }
            catch (NotSupportedException) { result = false; }
            allowed.Add(assembly, result);
            return result;
        }

        public bool IsShippedLocation(string location)
        {
            if (string.IsNullOrEmpty(location) || !Path.IsPathRooted(location)) return false;
            string fullPath = Path.GetFullPath(location);
            return string.Equals(Path.GetExtension(fullPath), ".dll", StringComparison.OrdinalIgnoreCase)
                && string.Equals(Path.GetDirectoryName(fullPath), managedDirectory, pathComparison);
        }
    }
}
