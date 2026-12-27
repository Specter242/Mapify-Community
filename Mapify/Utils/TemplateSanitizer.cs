using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mapify.Core;
using Mapify.Editor;
using Mapify.Patches;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Mapify.Utils
{
    /// <summary>Only registered, privately owned templates may enter this adapter.</summary>
    internal static class TemplateSanitizer
    {
        private static TemplateAssemblyPolicy policy;
        private static readonly Dictionary<Type, Type[]> requirements = new Dictionary<Type, Type[]>();
        private static readonly Dictionary<string, int> removedByAssembly = new Dictionary<string, int>(StringComparer.Ordinal);

        public static void BeginHarvest()
        {
            if (!MonoBehaviourDisablerPatch.IsActive)
                throw new InvalidOperationException("Template cleanup requires a closed harvest gate");
            // The known game assembly anchors the loader's path (including Proton drive
            // aliases). Fall back to the player installation if it was loaded from bytes.
            // Direct children exclude Managed/UnityModManager and every Mods directory.
            string gameLocation = typeof(TrainCar).Assembly.Location;
            string managedDirectory = string.IsNullOrEmpty(gameLocation)
                ? Path.Combine(Application.dataPath, "Managed") : Path.GetDirectoryName(gameLocation);
            policy = new TemplateAssemblyPolicy(managedDirectory,
                typeof(TrainCar).Assembly, typeof(Object).Assembly,
                typeof(AssetCopier).Assembly, typeof(VanillaAsset).Assembly, typeof(TemplateAssemblyPolicy).Assembly);
            removedByAssembly.Clear();
        }

        internal static IEnumerable<Type> RequiredTypes(Type type)
        {
            if (requirements.TryGetValue(type, out Type[] result)) return result;
            result = type.GetCustomAttributes(typeof(RequireComponent), true).Cast<RequireComponent>()
                .SelectMany(r => new[] { r.m_Type0, r.m_Type1, r.m_Type2 }).Where(t => t != null).Distinct().ToArray();
            requirements.Add(type, result);
            return result;
        }

        public static void Strip(GameObject template)
        {
            if (!MonoBehaviourDisablerPatch.IsActive || policy == null)
                throw new InvalidOperationException("Template cleanup requires an initialized, closed harvest gate");

            string templateName = template.name;
            var attempted = new HashSet<int>();
            // A mod's teardown may attach another helper. Rescan the hierarchy, bounded
            // so a hostile/broken teardown cannot keep the harvest in an infinite loop.
            for (int pass = 0; pass < 8 && template != null; pass++)
            {
                bool found = false;
                foreach (Transform node in template.GetComponentsInChildren<Transform>(true))
                {
                    if (node == null) continue;
                    Component[] components = node.GetComponents<Component>();
                    try
                    {
                        TemplateComponentRemoval.Remove(components, c => c.GetType(),
                            c => !attempted.Contains(c.GetInstanceID()) && !policy.IsAllowed(c.GetType().Assembly),
                            RequiredTypes, c => c != null,
                            c => { found = true; attempted.Add(c.GetInstanceID()); Object.DestroyImmediate(c); },
                            c =>
                            {
                                // GetType remains managed and usable after the native object dies.
                                string assembly = c.GetType().Assembly.GetName().Name;
                                removedByAssembly.TryGetValue(assembly, out int count);
                                removedByAssembly[assembly] = count + 1;
                                Mapify.LogDebug($"Template {templateName}: removed {c.GetType().FullName} ({assembly})");
                            },
                            (c, error) =>
                            {
                                attempted.Add(c.GetInstanceID());
                                Mapify.LogException($"Could not clear template component {c.GetType().FullName}", error);
                            });
                    }
                    catch (Exception error)
                    {
                        // Malformed mod dependency metadata must not abort other templates.
                        Mapify.LogException($"Could not inspect template components on {templateName}", error);
                    }
                }
                if (!found) return;
            }
            if (template != null && template.GetComponentsInChildren<Component>(true)
                .Any(c => c != null && !policy.IsAllowed(c.GetType().Assembly) && !attempted.Contains(c.GetInstanceID())))
                Mapify.LogWarning($"Template cleanup reached its teardown rescan limit: {template.name}");
        }

        public static void LogSummary()
        {
            foreach (var entry in removedByAssembly.OrderBy(e => e.Key, StringComparer.Ordinal))
                Mapify.LogInfo($"Mapify: templates cleared of {entry.Value} components from {entry.Key}");
        }
    }
}
