using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using DV.Damage;
using HarmonyLib;
using LocoSim.Definitions;
using LocoSim.Implementations;
using Mapify.Core;
using Mapify.Map;

namespace Mapify.Patches
{
    /// <summary>
    /// Scales Derail Valley's passive running wear on large custom maps by
    /// <see cref="MapWearScale"/> (<c>16.384 km / max(WorldSize.x, WorldSize.z)</c>,
    /// clamped to 10%-100%). Covers:
    /// - Wheels/bogies stress (<c>0.03/s</c>) and normal braking (<c>0.33/s</c>) wear in <see cref="DamageController"/>;
    /// - Steam engine <c>passiveDamagePerRev</c> in <see cref="ReciprocatingSteamEngine"/>;
    /// - Diesel passive <c>rpmDamagePerSecond</c> in <see cref="DieselEngineDirect"/> (excluding overrev),
    ///   <see cref="DieselEngineDirectDrive"/>, and <see cref="DieselEnginePowerSource"/>;
    /// - Traction motor passive <c>rpmDamagePerSecond</c> in <see cref="TractionMotor"/> and <see cref="TractionMotorSet"/>.
    ///
    /// Leaves wheelslip, wheelslide, collisions, derailments, fire, overrev, no-oil,
    /// overheating, water-in-cylinders, and all stock-map gameplay untouched.
    /// </summary>
    internal static class MapWearScalePatches
    {
        private const float StressBogieDamagePerSec = 0.03f;
        private const float BrakingBogieDamagePerSec = 0.33f;

        private static readonly MethodInfo CurrentScaleMethod =
            AccessTools.Method(typeof(MapWearScalePatches), nameof(CurrentScale));

        private static readonly FieldInfo SteamPassiveDamageField =
            AccessTools.Field(typeof(ReciprocatingSteamEngine), "passiveDamagePerRev");

        private static readonly FieldInfo DieselDirectRpmDamageField =
            AccessTools.Field(typeof(DieselEngineDirect), "rpmDamagePerSecond");

        private static readonly FieldInfo DieselDirectDriveRpmDamageField =
            AccessTools.Field(typeof(DieselEngineDirectDrive), "rpmDamagePerSecond");

        private static readonly FieldInfo DieselPowerSourceRpmDamageField =
            AccessTools.Field(typeof(DieselEnginePowerSource), "rpmDamagePerSecond");

        private static readonly FieldInfo TractionMotorRpmDamageField =
            AccessTools.Field(typeof(TractionMotor), "rpmDamagePerSecond");

        private static readonly FieldInfo TractionMotorSetRpmDamageField =
            AccessTools.Field(typeof(TractionMotorSet), "rpmDamagePerSecond");

        private static float activeScale = MapWearScale.MaxScale;

        public static float CurrentScale()
        {
            return Maps.IsDefaultMap ? MapWearScale.MaxScale : activeScale;
        }

        internal static string SetForMap(float worldSize)
        {
            activeScale = MapWearScale.Factor(worldSize, worldSize);
            return $"Passive wear scale: {worldSize / 1000f:0.###} km map -> {activeScale * 100f:0.#}% of stock " +
                   "(wheels/braking stress, steam/diesel/TM running wear)";
        }

        internal static void Clear()
        {
            activeScale = MapWearScale.MaxScale;
        }

        internal static List<CodeInstruction> PatchDamageControllerUpdate(IEnumerable<CodeInstruction> instructions, out int patchedCount)
        {
            var code = new List<CodeInstruction>(instructions);
            int hits = 0;
            for (int i = 0; i < code.Count; i++)
            {
                if (code[i].opcode == OpCodes.Ldc_R4 && code[i].operand is float value &&
                    (Math.Abs(value - StressBogieDamagePerSec) < 1e-6f || Math.Abs(value - BrakingBogieDamagePerSec) < 1e-6f))
                {
                    code.Insert(i + 1, new CodeInstruction(OpCodes.Call, CurrentScaleMethod));
                    code.Insert(i + 2, new CodeInstruction(OpCodes.Mul));
                    i += 2;
                    hits++;
                }
            }
            patchedCount = hits;
            return code;
        }

        internal static List<CodeInstruction> PatchDieselEngineDirectSimulateDamage(IEnumerable<CodeInstruction> instructions, out int patchedCount)
        {
            var code = new List<CodeInstruction>(instructions);
            int hits = 0;
            if (DieselDirectRpmDamageField != null)
            {
                for (int i = 0; i + 2 < code.Count; i++)
                {
                    // Match ONLY the passive running-wear load:
                    //   ldfld rpmDamagePerSecond
                    //   ldloc.3 (rpm / maxRpm)
                    //   mul
                    // The second load in SimulateDamage is followed by ldc.r4 0.1 (overrev) and stays unscaled.
                    if (code[i].opcode == OpCodes.Ldfld &&
                        Equals(code[i].operand, DieselDirectRpmDamageField) &&
                        IsLoadLocal(code[i + 1]) &&
                        code[i + 2].opcode == OpCodes.Mul)
                    {
                        code.Insert(i + 1, new CodeInstruction(OpCodes.Call, CurrentScaleMethod));
                        code.Insert(i + 2, new CodeInstruction(OpCodes.Mul));
                        i += 2;
                        hits++;
                    }
                }
            }
            patchedCount = hits;
            return code;
        }

        private static bool IsLoadLocal(CodeInstruction ci)
        {
            OpCode op = ci.opcode;
            return op == OpCodes.Ldloc_0 || op == OpCodes.Ldloc_1 || op == OpCodes.Ldloc_2 ||
                   op == OpCodes.Ldloc_3 || op == OpCodes.Ldloc_S || op == OpCodes.Ldloc;
        }

        private static void ScaleFloatField(object instance, FieldInfo field)
        {
            if (instance == null || field == null)
                return;
            float scale = CurrentScale();
            if (scale >= 0.9999f)
                return;
            float current = (float)field.GetValue(instance);
            if (current > 0f)
                field.SetValue(instance, current * scale);
        }

        [HarmonyPatch(typeof(DamageController), "Update")]
        private static class DamageController_Update_Patch
        {
            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var original = instructions.ToList();
                var patched = PatchDamageControllerUpdate(original, out int hits);
                if (hits != 2)
                {
                    Mapify.LogWarning($"Passive wear scale: expected 2 wheel/braking wear constants in DamageController.Update, found {hits}; leaving stock");
                    return original;
                }
                return patched;
            }
        }

        [HarmonyPatch(typeof(DieselEngineDirect), "SimulateDamage")]
        private static class DieselEngineDirect_SimulateDamage_Patch
        {
            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var original = instructions.ToList();
                var patched = PatchDieselEngineDirectSimulateDamage(original, out int hits);
                if (hits != 1)
                {
                    Mapify.LogWarning($"Passive wear scale: expected 1 passive rpmDamagePerSecond load in DieselEngineDirect.SimulateDamage, found {hits}; leaving stock");
                    return original;
                }
                return patched;
            }
        }

        [HarmonyPatch(typeof(ReciprocatingSteamEngine), MethodType.Constructor, new[] { typeof(ReciprocatingSteamEngineDefinition) })]
        private static class ReciprocatingSteamEngine_Ctor_Patch
        {
            private static void Postfix(ReciprocatingSteamEngine __instance)
            {
                ScaleFloatField(__instance, SteamPassiveDamageField);
            }
        }

        [HarmonyPatch(typeof(DieselEngineDirectDrive), MethodType.Constructor, new[] { typeof(DieselEngineDirectDriveDefinition) })]
        private static class DieselEngineDirectDrive_Ctor_Patch
        {
            private static void Postfix(DieselEngineDirectDrive __instance)
            {
                ScaleFloatField(__instance, DieselDirectDriveRpmDamageField);
            }
        }

        [HarmonyPatch(typeof(DieselEnginePowerSource), MethodType.Constructor, new[] { typeof(DieselEnginePowerSourceDefinition) })]
        private static class DieselEnginePowerSource_Ctor_Patch
        {
            private static void Postfix(DieselEnginePowerSource __instance)
            {
                ScaleFloatField(__instance, DieselPowerSourceRpmDamageField);
            }
        }

        [HarmonyPatch(typeof(TractionMotor), MethodType.Constructor, new[] { typeof(TractionMotorDefinition) })]
        private static class TractionMotor_Ctor_Patch
        {
            private static void Postfix(TractionMotor __instance)
            {
                ScaleFloatField(__instance, TractionMotorRpmDamageField);
            }
        }

        [HarmonyPatch(typeof(TractionMotorSet), MethodType.Constructor, new[] { typeof(TractionMotorSetDefinition) })]
        private static class TractionMotorSet_Ctor_Patch
        {
            private static void Postfix(TractionMotorSet __instance)
            {
                ScaleFloatField(__instance, TractionMotorSetRpmDamageField);
            }
        }
    }
}
