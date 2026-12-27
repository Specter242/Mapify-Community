// Modified by Specter242 for the Mapify Continued community fork. See CHANGES.md.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Mapify.Core;
using UnityEngine;

namespace Mapify.Patches
{
    /// <summary>
    ///     A utility for disabling MonoBehaviours with setup logic in the GameContent scene.
    ///     This allows us to load it to copy assets from, without worrying about invalid states being created.
    /// </summary>
    public static class MonoBehaviourDisablerPatch
    {
        private static readonly HashSet<MethodInfo> patchedMethods = new HashSet<MethodInfo>();
        private static readonly HashSet<Assembly> scannedAssemblies = new HashSet<Assembly>();
        public static bool IsActive { get; private set; }
        private static readonly string[] methodNames = {
            "Awake",
            "OnEnable",
            "Start",
            "FixedUpdate",
            "Update",
            "LateUpdate",
            "OnDisable",
            "OnDestroy"
        };
        private static readonly MethodInfo prefix = AccessTools.DeclaredMethod(typeof(MonoBehaviourDisablerPatch), nameof(Prefix));
        private static readonly HarmonyMethod harmonyPrefix = new(prefix);

        /// <summary>Methods carrying an installed harvest gate.</summary>
        public static IReadOnlyCollection<MethodInfo> GatedMethods => patchedMethods;

        public static void Install()
        {
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (scannedAssemblies.Contains(assembly))
                    continue;
                foreach (MethodInfo method in SelectGateMethods(assembly))
                {
                    if (patchedMethods.Contains(method)) continue;
                    try
                    {
                        Mapify.LogDebugExtreme($"Installing harvest gate: {method.DeclaringType.FullName}.{method.Name}");
                        Mapify.Harmony.Patch(method, harmonyPrefix);
                        patchedMethods.Add(method);
                    }
                    catch (Exception e)
                    {
                        Mapify.LogWarning($"[{nameof(MonoBehaviourDisablerPatch)}] Failed to patch {method.DeclaringType.FullName}#{method.Name}. Exception: \n{e.Message}");
                        if (Mapify.Settings.VerboseLogging)
                        {
                            Mapify.LogException("", e);
                        }
                    }
                }
                scannedAssemblies.Add(assembly);
            }
        }

        /// <summary>
        ///     The lifecycle methods of <paramref name="assembly" /> that need a harvest gate. Uses
        ///     reflection only; nothing is patched.
        /// </summary>
        internal static IEnumerable<MethodInfo> SelectGateMethods(Assembly assembly)
        {
            // Game behavior also lives in DV.* assemblies (including time-based
            // events), not just Assembly-CSharp. Never patch mod assemblies here.
            string assemblyName = assembly.GetName().Name;
            bool copiedPlugin = assemblyName == "PsychoseInteractive.NGSS" || assemblyName == "Bolt.Core.Runtime";
            if (assembly != typeof(TrainCar).Assembly && !assemblyName.StartsWith("DV.", StringComparison.Ordinal) && !copiedPlugin)
                yield break;
            foreach (Type type in assembly.GetTypes().OrderBy(t => t.FullName, StringComparer.Ordinal))
            {
                bool copiedPluginType = type.FullName == "PI.NGSS.NGSS_FrustumShadows" || type.FullName == "Bolt.SceneVariables";
                if (!type.IsSubclassOf(typeof(MonoBehaviour)) ||
                    (!copiedPluginType && (copiedPlugin || (type.Namespace != null && !type.Namespace.StartsWith("DV.")))))
                    continue;
                if (type.ContainsGenericParameters)
                    continue; // Harmony cannot patch an open generic method.

                foreach (string methodName in methodNames)
                {
                    // AccessTools#DeclaredMethod logs a warning if the method isn't found :|
                    MethodInfo method = type.GetMethod(methodName, AccessTools.allDeclared);
                    if (method == null || method.IsAbstract || method.ContainsGenericParameters ||
                        method.GetMethodBody() == null) continue;
                    string exemption = HarvestGatePolicy.ExemptionReason(type.FullName, methodName);
                    if (exemption != null)
                    {
                        Mapify.LogDebug($"No harvest gate on {type.FullName}.{methodName}: {exemption}");
                        continue;
                    }
                    yield return method;
                }
            }
        }

        public static void DisableAll()
        {
            if (IsActive) throw new InvalidOperationException("Vanilla behavior suppression is already active");
            Install();
            IsActive = true;
            Mapify.LogDebug($"Vanilla behavior suppressed ({patchedMethods.Count} gates)");
        }

        public static void EnableAll()
        {
            // Leave hooks installed and toggle their gate. No lifecycle method
            // is rewritten while Unity is loading or unloading asset scenes.
            IsActive = false;
        }

        private static bool Prefix()
        {
            return !IsActive;
        }
    }
}
