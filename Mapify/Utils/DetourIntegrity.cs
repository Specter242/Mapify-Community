using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using HarmonyLib;
using Mapify.Core;
using Mapify.Patches;
using UnityEngine;

namespace Mapify.Utils
{
    /// <summary>
    ///     Finds Harmony detours whose native jump has gone bad and re-creates them.
    ///     <para>
    ///         A method whose detour Harmony re-created after a later patch can fault on its first
    ///         instruction (a NullReferenceException at <c>+ 0x00000</c> on every call) on the
    ///         Build 99/Proton installation. Which re-created detours break varies between
    ///         sessions. This class reads each patched method's entry, checks the memory its jump
    ///         depends on, and lets Harmony rebuild a broken detour once per method and session.
    ///     </para>
    /// </summary>
    public static class DetourIntegrity
    {
        private const float PASS_INTERVAL = 60f;
        private const int METHODS_PER_FRAME = 64;

        private static readonly HashSet<MethodBase> uninspectable = new HashSet<MethodBase>();
        private static readonly HashSet<MethodBase> reported = new HashSet<MethodBase>();
        private static readonly HashSet<MethodBase> repaired = new HashSet<MethodBase>();
        /// <summary>Methods whose detour was broken at their last check and could not be rebuilt.</summary>
        private static readonly HashSet<MethodBase> broken = new HashSet<MethodBase>();
        private static readonly List<MethodBase> pass = new List<MethodBase>();
        private static readonly WindowsMemory passMemory = new WindowsMemory();
        private static bool passActive;
        private static int passIndex;
        private static float nextPass;

        public static bool IsSupported => IntPtr.Size == 8 && Application.platform == RuntimePlatform.WindowsPlayer;

        /// <summary>Checks every patched method now and repairs broken detours.</summary>
        /// <returns>The number of broken detours found.</returns>
        public static int CheckAll(string reason)
        {
            if (!IsSupported || Mapify.Settings.DisableDetourChecks) return 0;
            var memory = new WindowsMemory();
            List<MethodBase> methods = Harmony.GetAllPatchedMethods().ToList();
            int broken = 0;
            foreach (MethodBase method in methods)
                if (!CheckOne(method, memory)) broken++;
            Mapify.LogDebug($"Detour check ({reason}): {methods.Count} patched methods, {broken} broken");
            return broken;
        }

        /// <summary>The methods that stayed broken after their rebuild, as "Type.Method".</summary>
        public static IReadOnlyList<string> BrokenMethods => broken.Select(Describe).OrderBy(n => n, StringComparer.Ordinal).ToList();

        /// <summary>
        ///     Checks every patched method now and says why a map must not load, or null
        ///     (<see cref="DetourLoadPolicy" />). Never blocks while detour checks are disabled.
        /// </summary>
        public static string LoadBlocker(string reason)
        {
            if (Mapify.Settings.DisableDetourChecks) return null;
            CheckAll(reason);
            return DetourLoadPolicy.Blocker(BrokenMethods);
        }

        /// <summary>Spreads a check of every patched method over several frames, outside loading.</summary>
        public static void Tick()
        {
            if (!IsSupported || Mapify.Settings.DisableDetourChecks) return;
            if (MonoBehaviourDisablerPatch.IsActive || LoadingScreenManager.IsLoading) return;
            if (!passActive)
            {
                if (Time.unscaledTime < nextPass) return;
                pass.Clear();
                pass.AddRange(Harmony.GetAllPatchedMethods());
                passIndex = 0;
                passMemory.Clear();
                passActive = true;
            }
            for (int end = Math.Min(pass.Count, passIndex + METHODS_PER_FRAME); passIndex < end; passIndex++)
                CheckOne(pass[passIndex], passMemory);
            if (passIndex < pass.Count) return;
            passActive = false;
            pass.Clear();
            passMemory.Clear();
            nextPass = Time.unscaledTime + PASS_INTERVAL;
        }

        /// <returns>False when the method's detour was found broken, even if it was then repaired.</returns>
        private static bool CheckOne(MethodBase method, WindowsMemory memory)
        {
            // Generic code can be shared between instantiations, so its entry need not be the one
            // Harmony patched.
            if (method.IsGenericMethod || method.DeclaringType == null || method.DeclaringType.IsGenericType) return true;
            DetourHealth health;
            DetourEntry entry;
            long target;
            try
            {
                health = Assess(method, memory, out entry, out target);
            }
            catch (Exception e)
            {
                if (uninspectable.Add(method))
                    Mapify.LogDebug($"Could not inspect the detour of {Describe(method)}: {e.Message}");
                return true;
            }
            if (health == DetourHealth.Healthy)
            {
                broken.Remove(method);
                return true;
            }
            HarmonyLib.Patches patches = Harmony.GetPatchInfo(method);
            if (patches == null || patches.Owners.Count == 0) return true;

            string owners = string.Join(", ", patches.Owners);
            string problem = $"{entry} at 0x{entry.EntryAddress:x}: {health}" +
                (health == DetourHealth.TargetNotExecutable ? $" (target 0x{target:x})" : "");
            if (!repaired.Add(method))
            {
                broken.Add(method);
                if (reported.Add(method))
                    Mapify.LogError($"Harmony detour of {Describe(method)} (patched by {owners}) broke again after repair: {problem}");
                return false;
            }

            Mapify.LogWarning($"Broken Harmony detour on {Describe(method)} (patched by {owners}): {problem}. Rebuilding it.");
            try
            {
                // Patching with no new patch methods makes Harmony rebuild the method's wrapper and
                // detour from its existing patches, whoever owns them.
                Mapify.Harmony.Patch(method);
                health = Assess(method, new WindowsMemory(), out entry, out _);
                if (health == DetourHealth.Healthy)
                {
                    broken.Remove(method);
                    Mapify.LogInfo($"Rebuilt the Harmony detour on {Describe(method)}: {entry}");
                }
                else
                {
                    broken.Add(method);
                    Mapify.LogError($"Rebuilt Harmony detour on {Describe(method)} is still broken: {entry}: {health}");
                }
            }
            catch (Exception e)
            {
                broken.Add(method);
                Mapify.LogException($"Failed to rebuild the Harmony detour on {Describe(method)}", e);
            }
            return false;
        }

        private static readonly byte[] codeBuffer = new byte[DetourEntry.MaxLength];

        private static DetourHealth Assess(MethodBase method, WindowsMemory memory, out DetourEntry entry, out long target)
        {
            long address = (long)method.MethodHandle.GetFunctionPointer();
            if (address == 0 || !memory.IsReadable(address, DetourEntry.MaxLength))
                throw new InvalidOperationException($"native entry 0x{address:x} is not readable");
            Marshal.Copy((IntPtr)address, codeBuffer, 0, codeBuffer.Length);
            entry = DetourEntry.Decode(codeBuffer, address);
            return entry.Assess(memory, out target);
        }

        private static string Describe(MethodBase method) => $"{method.DeclaringType?.FullName}.{method.Name}";

        /// <summary>VirtualQuery-backed memory checks, cached per 4 KiB page for one pass.</summary>
        private sealed class WindowsMemory : IDetourMemory
        {
            private const uint MEM_COMMIT = 0x1000;
            private const uint PAGE_GUARD = 0x100;
            private const uint READABLE = 0x02 | 0x04 | 0x08 | 0x20 | 0x40 | 0x80;
            private const uint EXECUTABLE = 0x10 | 0x20 | 0x40 | 0x80;
            private const long PAGE_MASK = ~0xFFFL;

            [StructLayout(LayoutKind.Sequential)]
            private struct MEMORY_BASIC_INFORMATION
            {
                public IntPtr BaseAddress;
                public IntPtr AllocationBase;
                public uint AllocationProtect;
                public UIntPtr RegionSize;
                public uint State;
                public uint Protect;
                public uint Type;
            }

            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern UIntPtr VirtualQuery(IntPtr address, out MEMORY_BASIC_INFORMATION buffer, UIntPtr length);

            private readonly Dictionary<long, uint> protectionByPage = new Dictionary<long, uint>();

            public void Clear() => protectionByPage.Clear();

            private uint Protection(long address)
            {
                long page = address & PAGE_MASK;
                if (protectionByPage.TryGetValue(page, out uint protection)) return protection;
                protection = 0;
                if (VirtualQuery((IntPtr)page, out MEMORY_BASIC_INFORMATION info, (UIntPtr)Marshal.SizeOf<MEMORY_BASIC_INFORMATION>()) != UIntPtr.Zero &&
                    info.State == MEM_COMMIT && (info.Protect & PAGE_GUARD) == 0)
                    protection = info.Protect;
                protectionByPage[page] = protection;
                return protection;
            }

            public bool IsReadable(long address, int size) =>
                (Protection(address) & READABLE) != 0 && (Protection(address + size - 1) & READABLE) != 0;

            public bool IsExecutable(long address) => (Protection(address) & EXECUTABLE) != 0;

            public long ReadInt64(long address) => Marshal.ReadInt64((IntPtr)address);
        }
    }
}
