using System;
using System.Collections.Generic;
using UnityEngine;

namespace HotStage
{
    internal enum HotStageColorMode
    {
        Auto = 0,
        Fire = 1,
        Methalox = 2,
        Cryo = 3
    }

    internal struct ImpingementSample
    {
        public float Intensity;          // 0..1.5 normalized hot-stage energy
        public float SeparationNorm;     // 0..1 separation above dome (0 = attached, 1 = max range)
        public float MaxThrustWeight;    // raw thrust factor for thermal load
        public Color CoreTint;           // inner incandescent impingement color
        public Color OuterTint;          // deflected outer flame curtain color
        public Color WakeTint;           // trailing ember/smoke edge color
        public Vector2 BiasXZ;           // subtle lateral impingement bias in ring local XZ
        public int HitNozzleCount;       // number of firing nozzles currently hitting the ring
        public string FirstEngineName;   // diagnostic name of primary hitting engine
    }

    /// <summary>
    /// Event-cached, zero-allocation detector that senses firing upper-stage engines both on the
    /// same vessel (pre-decouple hot-staging) and on nearby loaded vessels (post-decouple separation).
    /// Reads live ModuleEngines.thrustTransforms so dynamic engine-cluster mods (e.g., BestPartIsNoPart,
    /// B9PartSwitch, ModulePartVariants) never leave stale or destroyed transform references.
    /// </summary>
    internal sealed class HotStageEngineDetector
    {
        private struct CachedEngine
        {
            public ModuleEngines Engine;
            public Color CoreColor;
            public Color OuterColor;
            public Color WakeColor;
        }

        private sealed class VesselEngineEntry
        {
            public Vessel Vessel;
            public int PartCount;
            public readonly List<CachedEngine> Engines = new List<CachedEngine>(8);
        }

        // KSP's EventData<T>.EvtDelegate requires a non-null delegate Target (instance methods only;
        // passing static methods throws NullReferenceException inside EventData<T>.Add).
        private sealed class GlobalEventRelay
        {
            public void OnVesselStructureChanged(Vessel v)
            {
                if (v != null)
                {
                    VesselCache.Remove(v.persistentId);
                }
            }

            public void OnVesselRemoved(Vessel v)
            {
                if (v != null)
                {
                    VesselCache.Remove(v.persistentId);
                }
            }

            public void OnStageEvent(EventReport report)
            {
                VesselCache.Clear();
            }

            public void OnPartEvent(Part p)
            {
                VesselCache.Clear();
            }

            public void OnSceneSwitch(GameEvents.FromToAction<GameScenes, GameScenes> data)
            {
                VesselCache.Clear();
            }
        }

        // Static shared per-vessel engine cache so multiple decouplers don't rescan the same vessel.
        private static readonly Dictionary<uint, VesselEngineEntry> VesselCache = new Dictionary<uint, VesselEngineEntry>(8);
        private static GlobalEventRelay globalRelay;

        private ModuleEngines lastDiagMissedEngine;

        internal static void EnsureGlobalHooks()
        {
            if (globalRelay != null)
            {
                return;
            }

            globalRelay = new GlobalEventRelay();
            GameEvents.onVesselWasModified.Add(globalRelay.OnVesselStructureChanged);
            GameEvents.onVesselDestroy.Add(globalRelay.OnVesselRemoved);
            GameEvents.onVesselWillDestroy.Add(globalRelay.OnVesselRemoved);
            GameEvents.onVesselGoOnRails.Add(globalRelay.OnVesselRemoved);
            GameEvents.onStageSeparation.Add(globalRelay.OnStageEvent);
            GameEvents.onPartUndock.Add(globalRelay.OnPartEvent);
            GameEvents.onGameSceneSwitchRequested.Add(globalRelay.OnSceneSwitch);
        }

        internal void MarkDirty()
        {
            VesselCache.Clear();
        }

        internal ImpingementSample Evaluate(
            Part hostPart,
            float diameter,
            float domeApexY,
            HotStageColorMode colorMode)
        {
            ImpingementSample sample = default;
            if (hostPart == null || hostPart.vessel == null)
            {
                return sample;
            }

            Vessel hostVessel = hostPart.vessel;
            float radius = diameter * 0.5f;
            float maxRange = diameter * 3.6f;
            // Reference thrust scaled by cross-sectional area so both small 1.875m upper stages and
            // massive 7.5m Starship-class boosters deliver rich, proportionate impingement plumes.
            float referenceThrust = Mathf.Max(45f, 38f * diameter * diameter);

            Transform ringTf = hostPart.transform;
            Vector3 ringPos = ringTf.position;

            float accumIntensity = 0f;
            float accumTailWeighted = 0f;
            float accumSepWeighted = 0f;
            float accumColorWeight = 0f;
            float maxThrustWeight = 0f;
            Color accumCore = Color.black;
            Color accumOuter = Color.black;
            Color accumWake = Color.black;
            Vector2 accumBias = Vector2.zero;
            int hitNozzles = 0;
            string firstEngineName = null;

            ModuleEngines diagnosticFiringEngine = null;

            // 1. Evaluate all cached engines on the SAME vessel (pre-decouple hot-staging).
            // Non-firing engines exit on line 1 (~5 ns each); firing engines read live thrustTransforms.
            VesselEngineEntry hostEntry = GetOrBuildVesselEngines(hostVessel);
            int hostCount = hostEntry.Engines.Count;
            for (int i = 0; i < hostCount; i++)
            {
                CachedEngine ce = hostEntry.Engines[i];
                if (ce.Engine == null || ce.Engine.part == hostPart)
                {
                    continue;
                }

                bool wasFiring = EvaluateCachedEngine(
                    ce, ringTf, diameter, radius, domeApexY, maxRange, referenceThrust,
                    ref accumIntensity, ref accumTailWeighted, ref accumSepWeighted, ref accumColorWeight,
                    ref maxThrustWeight, ref accumCore, ref accumOuter, ref accumWake,
                    ref accumBias, ref hitNozzles, ref firstEngineName);

                if (wasFiring && diagnosticFiringEngine == null && ce.Engine.part != null)
                {
                    Vector3 partLocal = ringTf.InverseTransformPoint(ce.Engine.part.transform.position);
                    if (partLocal.y > -diameter)
                    {
                        diagnosticFiringEngine = ce.Engine;
                    }
                }
            }

            // 2. Evaluate nearby loaded vessels (post-decouple separation plume like Starship!).
            List<Vessel> loaded = FlightGlobals.VesselsLoaded;
            if (loaded != null)
            {
                int vCount = loaded.Count;
                float vesselRadiusLimit = maxRange + 45f;
                float vesselRadiusLimitSq = vesselRadiusLimit * vesselRadiusLimit;

                for (int vi = 0; vi < vCount; vi++)
                {
                    Vessel other = loaded[vi];
                    if (other == null || other == hostVessel || !other.loaded || other.packed)
                    {
                        continue;
                    }

                    // Super-cheap squared distance pre-filter (~50 ns).
                    Vector3 delta = other.CoM - ringPos;
                    if (delta.sqrMagnitude > vesselRadiusLimitSq)
                    {
                        continue;
                    }

                    VesselEngineEntry entry = GetOrBuildVesselEngines(other);
                    int eCount = entry.Engines.Count;
                    for (int ei = 0; ei < eCount; ei++)
                    {
                        bool wasFiring = EvaluateCachedEngine(
                            entry.Engines[ei], ringTf, diameter, radius, domeApexY, maxRange, referenceThrust,
                            ref accumIntensity, ref accumTailWeighted, ref accumSepWeighted, ref accumColorWeight,
                            ref maxThrustWeight, ref accumCore, ref accumOuter, ref accumWake,
                            ref accumBias, ref hitNozzles, ref firstEngineName);

                        if (wasFiring && diagnosticFiringEngine == null)
                        {
                            diagnosticFiringEngine = entry.Engines[ei].Engine;
                        }
                    }
                }
            }

            if (accumIntensity <= 0.0005f)
            {
                if (diagnosticFiringEngine != null && diagnosticFiringEngine != lastDiagMissedEngine)
                {
                    LogDiagnosticMiss(hostPart, diagnosticFiringEngine, ringTf, diameter, domeApexY, maxRange);
                    lastDiagMissedEngine = diagnosticFiringEngine;
                }
                return sample;
            }

            // Soft saturation curve so single engines read strongly and multi-engine clusters surge up to ~1.35,
            // modulated outside saturation by the distance tail so multi-engine clusters still fade briskly on separation.
            float avgTail = Mathf.Clamp01(accumTailWeighted / Mathf.Max(0.0001f, accumIntensity));
            sample.Intensity = 1.40f * (1f - Mathf.Exp(-accumIntensity * 1.45f)) * avgTail;
            sample.SeparationNorm = Mathf.Clamp01(accumSepWeighted / Mathf.Max(0.0001f, accumIntensity));
            sample.MaxThrustWeight = maxThrustWeight;
            sample.BiasXZ = Vector2.ClampMagnitude(accumBias / Mathf.Max(0.0001f, accumIntensity), 0.35f);
            sample.HitNozzleCount = hitNozzles;
            sample.FirstEngineName = firstEngineName;

            if (colorMode == HotStageColorMode.Auto && accumColorWeight > 0.0001f)
            {
                float inv = 1f / accumColorWeight;
                sample.CoreTint = new Color(accumCore.r * inv, accumCore.g * inv, accumCore.b * inv, 1f);
                sample.OuterTint = new Color(accumOuter.r * inv, accumOuter.g * inv, accumOuter.b * inv, 1f);
                sample.WakeTint = new Color(accumWake.r * inv, accumWake.g * inv, accumWake.b * inv, 1f);
            }
            else
            {
                GetPresetPalette(colorMode == HotStageColorMode.Auto ? HotStageColorMode.Fire : colorMode,
                    out sample.CoreTint, out sample.OuterTint, out sample.WakeTint);
            }

            return sample;
        }

        private static bool EvaluateCachedEngine(
            in CachedEngine ce,
            Transform ringTf,
            float diameter,
            float radius,
            float domeApexY,
            float maxRange,
            float referenceThrust,
            ref float accumIntensity,
            ref float accumTailWeighted,
            ref float accumSepWeighted,
            ref float accumColorWeight,
            ref float maxThrustWeight,
            ref Color accumCore,
            ref Color accumOuter,
            ref Color accumWake,
            ref Vector2 accumBias,
            ref int hitNozzles,
            ref string firstEngineName)
        {
            ModuleEngines engine = ce.Engine;
            if (engine == null || !engine.EngineIgnited || engine.flameout)
            {
                return false;
            }

            float throttle = engine.currentThrottle;
            float thrust = engine.finalThrust;
            if (throttle <= 0.001f && thrust <= 0.05f)
            {
                return false;
            }

            // Read live thrustTransforms list so dynamic cluster/variant mods never leave stale references.
            List<Transform> tfs = engine.thrustTransforms;
            if (tfs == null || tfs.Count == 0)
            {
                return true;
            }

            int tfCount = tfs.Count;
            float thrustRatio = Mathf.Clamp(thrust / referenceThrust, 0.15f, 3.0f);
            float perNozzlePower = Mathf.Lerp(throttle, Mathf.Sqrt(thrustRatio), 0.55f) / Mathf.Sqrt(tfCount);
            float minY = Mathf.Min(domeApexY - diameter * 0.40f, -diameter * 0.25f);
            float maxY = domeApexY + maxRange;

            for (int n = 0; n < tfCount; n++)
            {
                Transform tf = tfs[n];
                if (tf == null)
                {
                    continue;
                }

                Vector3 localPos = ringTf.InverseTransformPoint(tf.position);
                if (localPos.y < minY || localPos.y > maxY)
                {
                    continue;
                }

                // ModuleEngines exhaust vector points along thrustTransform.forward (+Z).
                Vector3 localExhaustDir = ringTf.InverseTransformDirection(tf.forward);
                // Must point predominantly downward (-Y) toward the blast deflector dome.
                if (localExhaustDir.y > -0.35f)
                {
                    continue;
                }

                float align = Mathf.Clamp01((-localExhaustDir.y - 0.35f) / 0.65f);
                float axialDist = Mathf.Max(0f, localPos.y - domeApexY);

                // Project exhaust ray down to the blast dome plane (y = domeApexY) to check hit accuracy.
                float rayT = axialDist / Mathf.Max(0.35f, -localExhaustDir.y);
                float hitX = localPos.x + localExhaustDir.x * rayT;
                float hitZ = localPos.z + localExhaustDir.z * rayT;
                float hitRadial = Mathf.Sqrt(hitX * hitX + hitZ * hitZ);

                // Plume cone expands with distance; hits ring if within cone + ring capture radius.
                float captureRadius = radius * (1.25f + 0.42f * (axialDist / diameter));
                if (hitRadial > captureRadius)
                {
                    continue;
                }

                float normDist = axialDist / maxRange;
                float rangeTail = 1f - SmoothStep01(0.18f, 1.0f, normDist);
                if (rangeTail <= 0.0005f)
                {
                    continue;
                }

                float radialFactor = 1f - SmoothStep01(0.55f * captureRadius, captureRadius, hitRadial);
                float distFactor = 1f / (1f + Mathf.Pow(axialDist / (diameter * 1.15f), 1.75f));
                float contribution = perNozzlePower * align * radialFactor * distFactor;

                if (contribution <= 0.001f)
                {
                    continue;
                }

                accumIntensity += contribution;
                accumTailWeighted += contribution * rangeTail;
                accumSepWeighted += contribution * normDist;
                accumColorWeight += contribution;
                accumCore.r += ce.CoreColor.r * contribution;
                accumCore.g += ce.CoreColor.g * contribution;
                accumCore.b += ce.CoreColor.b * contribution;
                accumOuter.r += ce.OuterColor.r * contribution;
                accumOuter.g += ce.OuterColor.g * contribution;
                accumOuter.b += ce.OuterColor.b * contribution;
                accumWake.r += ce.WakeColor.r * contribution;
                accumWake.g += ce.WakeColor.g * contribution;
                accumWake.b += ce.WakeColor.b * contribution;

                if (radius > 0.01f)
                {
                    accumBias.x += (hitX / radius) * contribution;
                    accumBias.y += (hitZ / radius) * contribution;
                }

                float tWeight = thrust * align * radialFactor * distFactor;
                if (tWeight > maxThrustWeight)
                {
                    maxThrustWeight = tWeight;
                }

                hitNozzles++;
                if (firstEngineName == null && engine.part != null)
                {
                    firstEngineName = engine.part.name;
                }
            }

            return true;
        }

        private static float SmoothStep01(float edge0, float edge1, float x)
        {
            float denom = edge1 - edge0;
            if (denom <= 1e-5f)
            {
                return x >= edge1 ? 1f : 0f;
            }

            float t = Mathf.Clamp01((x - edge0) / denom);
            return t * t * (3f - 2f * t);
        }

        private static void LogDiagnosticMiss(Part hostPart, ModuleEngines eng, Transform ringTf, float diameter, float domeApexY, float maxRange)
        {
            try
            {
                string pName = eng.part != null ? eng.part.name : "<null>";
                int tfCount = eng.thrustTransforms != null ? eng.thrustTransforms.Count : 0;
                string tfInfo = "none";
                if (tfCount > 0 && eng.thrustTransforms[0] != null)
                {
                    Transform tf0 = eng.thrustTransforms[0];
                    Vector3 lp = ringTf.InverseTransformPoint(tf0.position);
                    Vector3 ld = ringTf.InverseTransformDirection(tf0.forward);
                    tfInfo = $"tf0 localPos=({lp.x:F2},{lp.y:F2},{lp.z:F2}) localFwd=({ld.x:F2},{ld.y:F2},{ld.z:F2})";
                }

                Debug.Log($"[HotStage] Diag ({hostPart.name}): firing engine '{pName}' did not hit ring " +
                    $"(D={diameter:F2}, apex={domeApexY:F2}, maxRange={maxRange:F1}, throttle={eng.currentThrottle:F2}, " +
                    $"thrust={eng.finalThrust:F1}, tfs={tfCount}, {tfInfo}).");
            }
            catch
            {
                // Never throw from diagnostic logging.
            }
        }

        private static VesselEngineEntry GetOrBuildVesselEngines(Vessel vessel)
        {
            uint id = vessel.persistentId;
            if (VesselCache.TryGetValue(id, out VesselEngineEntry entry)
                && entry.Vessel == vessel
                && entry.PartCount == vessel.parts.Count)
            {
                return entry;
            }

            if (entry == null)
            {
                entry = new VesselEngineEntry();
                VesselCache[id] = entry;
            }

            entry.Vessel = vessel;
            entry.PartCount = vessel.parts.Count;
            entry.Engines.Clear();

            List<Part> parts = vessel.parts;
            int pCount = parts.Count;
            for (int i = 0; i < pCount; i++)
            {
                Part p = parts[i];
                if (p == null)
                {
                    continue;
                }

                PartModuleList modules = p.Modules;
                int mCount = modules.Count;
                for (int m = 0; m < mCount; m++)
                {
                    if (modules[m] is ModuleEngines eng)
                    {
                        ClassifyEnginePalette(eng, out Color core, out Color outer, out Color wake);
                        entry.Engines.Add(new CachedEngine
                        {
                            Engine = eng,
                            CoreColor = core,
                            OuterColor = outer,
                            WakeColor = wake
                        });
                    }
                }
            }

            return entry;
        }

        private static void ClassifyEnginePalette(ModuleEngines engine, out Color core, out Color outer, out Color wake)
        {
            // Inspect propellant names once at cache build time (zero per-frame cost).
            bool hasMethane = false;
            bool hasHydrogen = false;
            bool hasSolid = false;
            bool hasHypergolic = false;
            bool hasXenonOrIon = false;

            if (engine.propellants != null)
            {
                int count = engine.propellants.Count;
                for (int i = 0; i < count; i++)
                {
                    string name = engine.propellants[i].name;
                    if (string.IsNullOrEmpty(name))
                    {
                        continue;
                    }

                    if (name.IndexOf("Methane", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        hasMethane = true;
                    }
                    else if (name.IndexOf("Hydrogen", StringComparison.OrdinalIgnoreCase) >= 0
                        || name.Equals("LqdHydrogen", StringComparison.OrdinalIgnoreCase))
                    {
                        hasHydrogen = true;
                    }
                    else if (name.IndexOf("Solid", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        hasSolid = true;
                    }
                    else if (name.IndexOf("MonoPropellant", StringComparison.OrdinalIgnoreCase) >= 0
                        || name.IndexOf("Aerozine", StringComparison.OrdinalIgnoreCase) >= 0
                        || name.IndexOf("Hydrazine", StringComparison.OrdinalIgnoreCase) >= 0
                        || name.IndexOf("UDMH", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        hasHypergolic = true;
                    }
                    else if (name.IndexOf("Xenon", StringComparison.OrdinalIgnoreCase) >= 0
                        || name.IndexOf("Argon", StringComparison.OrdinalIgnoreCase) >= 0
                        || name.IndexOf("Lithium", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        hasXenonOrIon = true;
                    }
                }
            }

            if (hasMethane)
            {
                GetPresetPalette(HotStageColorMode.Methalox, out core, out outer, out wake);
            }
            else if (hasHydrogen || hasXenonOrIon)
            {
                GetPresetPalette(HotStageColorMode.Cryo, out core, out outer, out wake);
            }
            else if (hasSolid)
            {
                core = new Color(1.00f, 0.96f, 0.80f, 1f);
                outer = new Color(1.00f, 0.64f, 0.22f, 1f);
                wake = new Color(0.88f, 0.36f, 0.12f, 1f);
            }
            else if (hasHypergolic)
            {
                core = new Color(1.00f, 0.84f, 0.56f, 1f);
                outer = new Color(0.96f, 0.44f, 0.18f, 1f);
                wake = new Color(0.76f, 0.22f, 0.18f, 1f);
            }
            else
            {
                GetPresetPalette(HotStageColorMode.Fire, out core, out outer, out wake);
            }
        }

        internal static void GetPresetPalette(HotStageColorMode mode, out Color core, out Color outer, out Color wake)
        {
            switch (mode)
            {
                case HotStageColorMode.Methalox:
                    core = new Color(1.00f, 0.91f, 0.72f, 1f);
                    outer = new Color(0.98f, 0.58f, 0.22f, 1f);
                    wake = new Color(0.76f, 0.29f, 0.11f, 1f);
                    break;
                case HotStageColorMode.Cryo:
                    core = new Color(0.84f, 0.93f, 1.00f, 1f);
                    outer = new Color(0.92f, 0.68f, 0.45f, 1f);
                    wake = new Color(0.55f, 0.38f, 0.48f, 1f);
                    break;
                case HotStageColorMode.Fire:
                default:
                    core = new Color(1.00f, 0.90f, 0.62f, 1f);
                    outer = new Color(0.97f, 0.49f, 0.15f, 1f);
                    wake = new Color(0.74f, 0.22f, 0.08f, 1f);
                    break;
            }
        }
    }
}
