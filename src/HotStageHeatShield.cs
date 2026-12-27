using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace HotStage
{
    /// <summary>
    /// Initializes HotStage's engine-exhaust heat-immunity Harmony patches once at startup.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    internal sealed class HotStageHarmonyBootstrap : MonoBehaviour
    {
        private void Start()
        {
            HotStageHeatShield.EnsurePatched();
        }
    }

    /// <summary>
    /// Surgical, near-zero-overhead engine plume heat immunity for HotStage interstage decouplers
    /// and the booster structure shielded directly beneath them.
    ///
    /// Intercepts ONLY Part.AddSkinThermalFlux calls originating inside ModuleEngines.EngineExhaustDamage
    /// (leaving re-entry aerodynamic heating, solar heating, and radiator physics 100% untouched):
    ///   - Zero exhaust heat enters shielded parts -> part temperature stays cool -> KSP's
    ///     temperature gauge bar and red part-edge highlight never appear during hot-staging.
    ///   - Also blocks fake KSP exhaust-bounce splashback back onto the firing upper-stage engine.
    ///   - BlastDome red/orange incandescent glow remains 100% active via ModuleHotStageDecoupler's
    ///     independent domeHeat emissive shader drive.
    ///   - Safely checks for 000_Harmony before touching HarmonyLib types so installs without
    ///     Harmony never fail to load and gracefully fall back to the sub-gauge FixedUpdate clamp.
    /// </summary>
    internal static class HotStageHeatShield
    {
        private const string HarmonyId = "HotStage.PlumeHeatImmunity";

        private static readonly List<ModuleHotStageDecoupler> ActiveShields = new List<ModuleHotStageDecoupler>(8);
        private static readonly HashSet<int> ImmunePartInstanceIds = new HashSet<int>();

        private static bool patchAttempted;
        private static bool harmonyPatched;
        private static bool registryDirty = true;
        private static ShieldEventRelay eventRelay;

        // Per-call state valid strictly inside ModuleEngines.EngineExhaustDamage() on the Unity main thread.
        private static bool inExhaustDamage;
        private static Part currentEnginePart;
        private static Part suppressSplashbackPart;

        internal static bool IsHarmonyPatched => harmonyPatched;

        private sealed class ShieldEventRelay
        {
            public void OnVesselStructureChanged(Vessel v)
            {
                registryDirty = true;
            }

            public void OnStageEvent(EventReport report)
            {
                registryDirty = true;
            }

            public void OnPartEvent(Part p)
            {
                registryDirty = true;
            }

            public void OnSceneSwitch(GameEvents.FromToAction<GameScenes, GameScenes> data)
            {
                ActiveShields.Clear();
                ImmunePartInstanceIds.Clear();
                registryDirty = true;
                inExhaustDamage = false;
                currentEnginePart = null;
                suppressSplashbackPart = null;
            }
        }

        internal static void EnsurePatched()
        {
            EnsureEventHooks();

            if (patchAttempted)
            {
                return;
            }

            patchAttempted = true;
            if (!IsHarmonyAssemblyLoaded())
            {
                Debug.Log("[HotStage] 000_Harmony not detected; using fallback sub-gauge thermal clamping.");
                return;
            }

            try
            {
                HarmonyPatchInstaller.Install(HarmonyId);
                harmonyPatched = true;
                Debug.Log("[HotStage] Installed Harmony engine-plume heat immunity patches (zero exhaust heating & zero temp gauge).");
            }
            catch (Exception ex)
            {
                harmonyPatched = false;
                Debug.LogWarning("[HotStage] Could not install Harmony heat-immunity patches (falling back to sub-gauge clamp): " + ex.Message);
            }
        }

        internal static void Register(ModuleHotStageDecoupler module)
        {
            if (module == null)
            {
                return;
            }

            EnsureEventHooks();
            if (!ActiveShields.Contains(module))
            {
                ActiveShields.Add(module);
                registryDirty = true;
            }
        }

        internal static void Unregister(ModuleHotStageDecoupler module)
        {
            if (module == null)
            {
                return;
            }

            if (ActiveShields.Remove(module))
            {
                registryDirty = true;
            }
        }

        internal static void MarkDirty()
        {
            registryDirty = true;
        }

        internal static void BeginExhaustDamage(ModuleEngines engine)
        {
            inExhaustDamage = true;
            currentEnginePart = engine != null ? engine.part : null;
            suppressSplashbackPart = null;
        }

        internal static void EndExhaustDamage()
        {
            inExhaustDamage = false;
            currentEnginePart = null;
            suppressSplashbackPart = null;
        }

        /// <summary>
        /// Returns false to cancel Part.AddSkinThermalFlux when the flux comes from engine exhaust
        /// hitting a shielded HotStage decoupler (or its shielded booster neighbors / bounce splashback).
        /// </summary>
        internal static bool AllowSkinThermalFlux(Part target, double kilowatts)
        {
            if (!inExhaustDamage || kilowatts <= 0.0 || target == null)
            {
                return true;
            }

            // Block fake KSP exhaust splashback onto the upper-stage engine firing into our blast dome.
            if (suppressSplashbackPart != null && ReferenceEquals(target, suppressSplashbackPart))
            {
                suppressSplashbackPart = null;
                return false;
            }

            if (IsPartImmuneToExhaust(target))
            {
                suppressSplashbackPart = currentEnginePart;
                return false;
            }

            return true;
        }

        private static bool IsPartImmuneToExhaust(Part target)
        {
            if (ActiveShields.Count == 0)
            {
                return false;
            }

            if (registryDirty)
            {
                RebuildRegistry();
            }

            return ImmunePartInstanceIds.Count > 0 && ImmunePartInstanceIds.Contains(target.GetInstanceID());
        }

        private static void RebuildRegistry()
        {
            registryDirty = false;
            ImmunePartInstanceIds.Clear();

            for (int i = ActiveShields.Count - 1; i >= 0; i--)
            {
                ModuleHotStageDecoupler shield = ActiveShields[i];
                if (shield == null || shield.part == null)
                {
                    ActiveShields.RemoveAt(i);
                    continue;
                }

                if (!shield.blastShieldEnabled)
                {
                    continue;
                }

                Part ringPart = shield.part;
                ImmunePartInstanceIds.Add(ringPart.GetInstanceID());

                // Also protect surface-attached parts mounted directly on the HotStage ring.
                if (ringPart.children != null)
                {
                    int childCount = ringPart.children.Count;
                    for (int c = 0; c < childCount; c++)
                    {
                        Part ch = ringPart.children[c];
                        if (ch != null && ch.attachMode == AttachModes.SRF_ATTACH)
                        {
                            ImmunePartInstanceIds.Add(ch.GetInstanceID());
                        }
                    }
                }

                // Protect the lower booster tank/adapter directly beneath the blast deflector
                // and its direct radial/stacked neighbors (e.g., grid fins, clamps, thin top adapter).
                AttachNode bottomNode = ringPart.FindAttachNode(shield.bottomNodeId);
                Part lowerPart = bottomNode != null ? bottomNode.attachedPart : null;
                if (lowerPart == null)
                {
                    continue;
                }

                ImmunePartInstanceIds.Add(lowerPart.GetInstanceID());

                if (lowerPart.children != null)
                {
                    int lowerChildren = lowerPart.children.Count;
                    for (int c = 0; c < lowerChildren; c++)
                    {
                        Part ch = lowerPart.children[c];
                        if (ch != null && !ReferenceEquals(ch, ringPart))
                        {
                            ImmunePartInstanceIds.Add(ch.GetInstanceID());
                        }
                    }
                }

                if (lowerPart.parent != null
                    && !ReferenceEquals(lowerPart.parent, ringPart)
                    && lowerPart.attachMode == AttachModes.STACK)
                {
                    ImmunePartInstanceIds.Add(lowerPart.parent.GetInstanceID());
                }
            }
        }

        private static void EnsureEventHooks()
        {
            if (eventRelay != null)
            {
                return;
            }

            eventRelay = new ShieldEventRelay();
            GameEvents.onVesselWasModified.Add(eventRelay.OnVesselStructureChanged);
            GameEvents.onStageSeparation.Add(eventRelay.OnStageEvent);
            GameEvents.onPartUndock.Add(eventRelay.OnPartEvent);
            GameEvents.onGameSceneSwitchRequested.Add(eventRelay.OnSceneSwitch);
        }

        private static bool IsHarmonyAssemblyLoaded()
        {
            try
            {
                if (AssemblyLoader.loadedAssemblies != null)
                {
                    int count = AssemblyLoader.loadedAssemblies.Count;
                    for (int i = 0; i < count; i++)
                    {
                        AssemblyLoader.LoadedAssembly loaded = AssemblyLoader.loadedAssemblies[i];
                        if (loaded != null && string.Equals(loaded.name, "0Harmony", StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                }
            }
            catch
            {
                // Ignore assembly inspection errors and let caller fall back safely.
            }

            return false;
        }

        /// <summary>
        /// Isolated nested type referencing HarmonyLib so HotStageHeatShield itself can be JIT-compiled
        /// even on KSP installations where 000_Harmony is not installed.
        /// </summary>
        private static class HarmonyPatchInstaller
        {
            internal static void Install(string harmonyId)
            {
                Harmony harmony = new Harmony(harmonyId);

                MethodInfo exhaustDamage = AccessTools.Method(typeof(ModuleEngines), nameof(ModuleEngines.EngineExhaustDamage));
                MethodInfo addSkinFlux = AccessTools.Method(typeof(Part), nameof(Part.AddSkinThermalFlux), new[] { typeof(double) });

                if (exhaustDamage == null || addSkinFlux == null)
                {
                    throw new MissingMethodException("Failed to resolve ModuleEngines.EngineExhaustDamage or Part.AddSkinThermalFlux.");
                }

                harmony.Patch(
                    exhaustDamage,
                    prefix: new HarmonyMethod(typeof(HarmonyPatchInstaller), nameof(ExhaustDamagePrefix)),
                    finalizer: new HarmonyMethod(typeof(HarmonyPatchInstaller), nameof(ExhaustDamageFinalizer)));

                harmony.Patch(
                    addSkinFlux,
                    prefix: new HarmonyMethod(typeof(HarmonyPatchInstaller), nameof(AddSkinThermalFluxPrefix)));
            }

            private static void ExhaustDamagePrefix(ModuleEngines __instance)
            {
                HotStageHeatShield.BeginExhaustDamage(__instance);
            }

            private static Exception ExhaustDamageFinalizer(Exception __exception)
            {
                HotStageHeatShield.EndExhaustDamage();
                return __exception;
            }

            private static bool AddSkinThermalFluxPrefix(Part __instance, double kilowatts)
            {
                return HotStageHeatShield.AllowSkinThermalFlux(__instance, kilowatts);
            }
        }
    }
}
