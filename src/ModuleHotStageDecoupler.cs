using System;
using System.Collections.Generic;
using UnityEngine;

namespace HotStage
{
    /// <summary>
    /// Core PartModule for HotStage interstage decouplers:
    /// 1. Detects active upper-stage engine exhaust impingement (same vessel & post-decouple separation)
    ///    and drives the batched radial deflection plume + blast-dome thermal glow.
    /// 2. Provides smooth VAB upper-stage mount height adjustment on adjustable variants without
    ///    distorting top/bottom flanges or breaking hollow upper colliders.
    /// 3. Shields the hot-stage blast deflector and underlying booster tank from stock KSP's
    ///    instantaneous exhaust raycast overheat while maintaining authentic heating feedback.
    /// </summary>
    public class ModuleHotStageDecoupler : PartModule
    {
        private sealed class StyleRuntimeSpec
        {
            public string StyleName;
            public string TransformName;
            public float BaseSkirtH;
            public float TopRingH;
            public float DomeApexY;
            public float DefaultHeight;
            public float MinHeight;
            public float MaxHeight;
            public bool AllowHeightAdjust;
            public int VentCount;

            public Transform StyleRoot;
            public Transform TrussBay;
            public Transform TopRing;
            public Renderer BlastDomeRenderer;
        }

        private const string UiGroupId = "HotStage";
        private const string UiGroupTitle = "Hot-Stage System";

        // Part-level configuration (loaded from PART MODULE node).
        [KSPField]
        public float diameter = 2.5f;

        [KSPField]
        public string topNodeId = "top";

        [KSPField]
        public string bottomNodeId = "bottom";

        // Persistent state & PAW controls.
        [KSPField(
            isPersistant = true,
            guiActive = false,
            guiActiveEditor = true,
            guiName = "Mount Height",
            guiUnits = " m",
            guiFormat = "F2",
            groupName = UiGroupId,
            groupDisplayName = UiGroupTitle)]
        [UI_FloatRange(minValue = 0.5f, maxValue = 5.0f, stepIncrement = 0.02f, scene = UI_Scene.Editor, affectSymCounterparts = UI_Scene.Editor)]
        public float mountHeight = -1f;

        [KSPField(
            isPersistant = true,
            guiActive = true,
            guiActiveEditor = true,
            guiName = "Hot-Stage FX",
            groupName = UiGroupId,
            groupDisplayName = UiGroupTitle)]
        [UI_Toggle(disabledText = "Off", enabledText = "Active", scene = UI_Scene.All, affectSymCounterparts = UI_Scene.All)]
        public bool fxEnabled = true;

        [KSPField(
            isPersistant = true,
            guiActive = true,
            guiActiveEditor = true,
            guiName = "Plume Color",
            groupName = UiGroupId,
            groupDisplayName = UiGroupTitle)]
        [UI_ChooseOption(
            options = new[] { "Auto", "Fire", "Methalox", "Cryo" },
            display = new[] { "Auto (Engine)", "Classic Fire", "Methalox Gold", "Cryo Cyan-Amber" },
            scene = UI_Scene.All,
            affectSymCounterparts = UI_Scene.All)]
        public string plumeColorMode = "Auto";

        [KSPField(
            isPersistant = true,
            guiActive = true,
            guiActiveEditor = true,
            guiName = "Blast Shielding",
            groupName = UiGroupId,
            groupDisplayName = UiGroupTitle)]
        [UI_Toggle(disabledText = "Off", enabledText = "Protected", scene = UI_Scene.All, affectSymCounterparts = UI_Scene.All)]
        public bool blastShieldEnabled = true;

        [KSPField(
            isPersistant = false,
            guiActive = true,
            guiActiveEditor = false,
            guiName = "Hot-Stage Status",
            groupName = UiGroupId,
            groupDisplayName = UiGroupTitle)]
        public string statusText = "Standby";

        private readonly List<StyleRuntimeSpec> styleSpecs = new List<StyleRuntimeSpec>(4);
        private StyleRuntimeSpec activeStyle;
        private int activeStyleIndex = -1;
        private float appliedHeight = -1f;
        private float loadedMountHeight = -1f;
        private bool heightInitialized;
        private bool editorPreviewActive;

        private HotStageEngineDetector detector;
        private HotStagePlumeFx plumeFx;
        private float smoothedIntensity;
        private float ignitionSurge;
        private float smoothedSep;
        private float domeHeat;
        private Color smoothedCore = new Color(1f, 0.90f, 0.62f, 1f);
        private Color smoothedOuter = new Color(0.97f, 0.49f, 0.15f, 1f);
        private Color smoothedWake = new Color(0.74f, 0.22f, 0.08f, 1f);
        private Vector2 smoothedBias;
        private float lastStatusUpdateTime;
        private int lastStatusPercent = -1;
        private bool loggedFirstImpingement;
        private bool lastBlastShieldEnabled = true;

        [KSPEvent(
            guiActive = false,
            guiActiveEditor = true,
            guiName = "Preview Hot-Stage FX",
            groupName = UiGroupId,
            groupDisplayName = UiGroupTitle)]
        public void ToggleEditorPreview()
        {
            editorPreviewActive = !editorPreviewActive;
            BaseEvent evt = Events[nameof(ToggleEditorPreview)];
            if (evt != null)
            {
                evt.guiName = editorPreviewActive ? "Stop FX Preview" : "Preview Hot-Stage FX";
            }

            if (editorPreviewActive)
            {
                ignitionSurge = 0.85f;
            }
            else if (plumeFx != null)
            {
                smoothedIntensity = 0f;
                ignitionSurge = 0f;
                domeHeat = 0f;
                plumeFx.UpdateFx(0f, 0f, 0f, 0f, 0.5f, diameter, GetVentElevation(), GetVentCount(),
                    smoothedCore, smoothedOuter, smoothedWake, Vector2.zero, 0.02f);
            }
        }

        public override void OnLoad(ConfigNode node)
        {
            base.OnLoad(node);
            LoadStyleSpecs(node);
            if (mountHeight > 0f)
            {
                loadedMountHeight = mountHeight;
            }
        }

        public override void OnStart(StartState state)
        {
            base.OnStart(state);
            editorPreviewActive = false;

            if (styleSpecs.Count == 0 && part != null && part.partInfo != null && part.partInfo.partConfig != null)
            {
                ConfigNode[] mods = part.partInfo.partConfig.GetNodes("MODULE");
                for (int i = 0; i < mods.Length; i++)
                {
                    if (string.Equals(mods[i].GetValue("name"), moduleName, StringComparison.Ordinal))
                    {
                        LoadStyleSpecs(mods[i]);
                        break;
                    }
                }
            }

            if (styleSpecs.Count == 0)
            {
                BuildDefaultStyleSpecs(diameter);
            }

            BindStyleTransforms();
            if (mountHeight > 0f && loadedMountHeight <= 0f)
            {
                loadedMountHeight = mountHeight;
            }

            // Only sync in OnStart if B9PartSwitch has already isolated a single active style;
            // otherwise defer cleanly to OnStartFinished so saved Soyuz/N1 heights are never clamped prematurely.
            if (CountActiveStyles() == 1)
            {
                SyncActiveStyle(shiftAttachedPart: false, resetToDefaultOnChange: false);
            }

            BaseField heightField = Fields[nameof(mountHeight)];
            if (heightField != null && heightField.uiControlEditor is UI_FloatRange range)
            {
                range.onFieldChanged = OnMountHeightChanged;
            }

            if (HighLogic.LoadedSceneIsFlight)
            {
                HotStageHeatShield.EnsurePatched();
                HotStageHeatShield.Register(this);
                lastBlastShieldEnabled = blastShieldEnabled;

                HotStageEngineDetector.EnsureGlobalHooks();
                detector = new HotStageEngineDetector();
                plumeFx = new HotStagePlumeFx(part.transform);
                if (activeStyle != null)
                {
                    plumeFx.SetActiveDomeRenderer(activeStyle.BlastDomeRenderer);
                }

                GameEvents.onVesselWasModified.Add(OnLocalVesselModified);
                GameEvents.onStageSeparation.Add(OnLocalStageEvent);
            }
            else if (HighLogic.LoadedSceneIsEditor)
            {
                plumeFx = new HotStagePlumeFx(part.transform);
                if (activeStyle != null)
                {
                    plumeFx.SetActiveDomeRenderer(activeStyle.BlastDomeRenderer);
                }
            }
        }

        public override void OnStartFinished(StartState state)
        {
            base.OnStartFinished(state);
            // Fallback if B9PartSwitch is absent: keep Style_Starship active and hide extra style meshes.
            if (CountActiveStyles() > 1)
            {
                for (int i = 1; i < styleSpecs.Count; i++)
                {
                    if (styleSpecs[i].StyleRoot != null)
                    {
                        styleSpecs[i].StyleRoot.gameObject.SetActive(false);
                    }
                }
            }

            if (loadedMountHeight > 0f)
            {
                mountHeight = loadedMountHeight;
            }

            // Re-sync after B9PartSwitch completes its OnStart so the persisted style & height align cleanly.
            SyncActiveStyle(shiftAttachedPart: false, resetToDefaultOnChange: false);
            heightInitialized = true;
            enabled = true;

            if (HighLogic.LoadedSceneIsFlight)
            {
                HotStageHeatShield.MarkDirty();
                string styleName = activeStyle != null ? activeStyle.StyleName : "none";
                Debug.Log($"[HotStage] Ready on {part.name} (style={styleName}, D={diameter:F2}, apex={GetDomeApexY():F2}, " +
                    $"ventY={GetVentElevation():F2}, fx={fxEnabled}, shield={blastShieldEnabled}, harmony={HotStageHeatShield.IsHarmonyPatched}, " +
                    $"detector={(detector != null)}, fxObj={(plumeFx != null)}).");
            }
        }

        private void OnDestroy()
        {
            HotStageHeatShield.Unregister(this);
            GameEvents.onVesselWasModified.Remove(OnLocalVesselModified);
            GameEvents.onStageSeparation.Remove(OnLocalStageEvent);
            if (plumeFx != null)
            {
                plumeFx.Shutdown();
                plumeFx = null;
            }
        }

        private void OnLocalVesselModified(Vessel v)
        {
            if (detector != null && (v == null || v == vessel))
            {
                detector.MarkDirty();
            }
        }

        private void OnLocalStageEvent(EventReport report)
        {
            if (detector != null)
            {
                detector.MarkDirty();
            }
        }

        private void OnMountHeightChanged(BaseField field, object oldValue)
        {
            if (activeStyle == null || !activeStyle.AllowHeightAdjust)
            {
                return;
            }

            float clamped = ClampHeight(activeStyle, mountHeight);
            mountHeight = clamped;
            ApplyHeightGeometry(activeStyle, clamped, shiftAttachedPart: heightInitialized && HighLogic.LoadedSceneIsEditor);

            // Sync symmetry counterparts smoothly in the editor.
            if (HighLogic.LoadedSceneIsEditor && part != null && part.symmetryCounterparts != null)
            {
                int symCount = part.symmetryCounterparts.Count;
                for (int i = 0; i < symCount; i++)
                {
                    Part symPart = part.symmetryCounterparts[i];
                    if (symPart == null) continue;
                    ModuleHotStageDecoupler other = symPart.FindModuleImplementing<ModuleHotStageDecoupler>();
                    if (other != null && other != this && other.activeStyle != null)
                    {
                        other.mountHeight = clamped;
                        other.ApplyHeightGeometry(other.activeStyle, clamped, shiftAttachedPart: true);
                    }
                }
            }
        }

        private void LateUpdate()
        {
            if (HighLogic.LoadedSceneIsEditor)
            {
                // Detect B9PartSwitch style changes in editor (~15 ns check across 4 bools).
                SyncActiveStyle(shiftAttachedPart: heightInitialized, resetToDefaultOnChange: heightInitialized);

                if (editorPreviewActive && plumeFx != null)
                {
                    HotStageColorMode mode = ParseColorMode(plumeColorMode);
                    if (mode == HotStageColorMode.Auto) mode = HotStageColorMode.Methalox;
                    HotStageEngineDetector.GetPresetPalette(mode, out Color core, out Color outer, out Color wake);

                    float dt = Time.deltaTime;
                    smoothedIntensity = Mathf.MoveTowards(smoothedIntensity, 1.0f, dt * 9.0f);
                    ignitionSurge = Mathf.MoveTowards(ignitionSurge, 0f, dt * 2.8f);
                    domeHeat = Mathf.MoveTowards(domeHeat, 0.85f, dt * 1.4f);
                    plumeFx.UpdateFx(
                        smoothedIntensity, ignitionSurge, 0.15f, domeHeat, 0.25f, diameter,
                        GetVentElevation(), GetVentCount(), core, outer, wake, Vector2.zero, dt);
                }
                return;
            }

            if (!HighLogic.LoadedSceneIsFlight || vessel == null || vessel.packed)
            {
                plumeFx?.Hide();
                return;
            }

            if (detector == null || plumeFx == null)
            {
                HotStageEngineDetector.EnsureGlobalHooks();
                if (detector == null) detector = new HotStageEngineDetector();
                if (plumeFx == null)
                {
                    plumeFx = new HotStagePlumeFx(part.transform);
                    if (activeStyle != null) plumeFx.SetActiveDomeRenderer(activeStyle.BlastDomeRenderer);
                }
            }

            float fdt = Time.deltaTime;
            if (fdt <= 0f)
            {
                return;
            }

            ImpingementSample sample = default;
            if (fxEnabled || blastShieldEnabled)
            {
                sample = detector.Evaluate(part, diameter, GetDomeApexY(), ParseColorMode(plumeColorMode));
            }

            if (!loggedFirstImpingement && sample.Intensity > 0.01f)
            {
                loggedFirstImpingement = true;
                Debug.Log($"[HotStage] Impingement ACTIVE on {part.name}: intensity={sample.Intensity:F2}, " +
                    $"engine={sample.FirstEngineName ?? "?"}, nozzles={sample.HitNozzleCount}, sep={sample.SeparationNorm:F2}.");
            }

            float targetIntensity = fxEnabled ? sample.Intensity : 0f;
            bool isIdle = targetIntensity <= 0.0005f && smoothedIntensity <= 0.0005f && domeHeat <= 0.001f;
            if (isIdle)
            {
                ignitionSurge = 0f;
                plumeFx.Hide();
                if (lastStatusPercent != 0)
                {
                    statusText = "Standby";
                    lastStatusPercent = 0;
                }
                return;
            }

            // Trigger a punchy hot-stage ignition overpressure flash whenever thrust snaps upward.
            float riseDelta = targetIntensity - smoothedIntensity;
            if (riseDelta > 0.18f && smoothedIntensity < 0.35f)
            {
                ignitionSurge = Mathf.Max(ignitionSurge, Mathf.Clamp01(riseDelta * 1.15f));
            }
            ignitionSurge = Mathf.MoveTowards(ignitionSurge, 0f, fdt * 3.4f);

            // Instantaneous supersonic ignition snap (~0.06s to full roar), followed by a crisp, smooth
            // dissipation tail (~0.45-0.75s) so post-staging fade-out clears quickly without popping off abruptly.
            float rate = targetIntensity > smoothedIntensity ? 36f : 5.4f;
            float blend = 1f - Mathf.Exp(-rate * fdt);
            smoothedIntensity = Mathf.Lerp(smoothedIntensity, targetIntensity, blend);
            if (targetIntensity <= 0.0005f && smoothedIntensity < 0.004f)
            {
                smoothedIntensity = 0f;
            }

            if (sample.Intensity > 0.001f)
            {
                float cBlend = 1f - Mathf.Exp(-18f * fdt);
                smoothedSep = Mathf.Lerp(smoothedSep, sample.SeparationNorm, cBlend);
                smoothedCore = Color.Lerp(smoothedCore, sample.CoreTint, cBlend);
                smoothedOuter = Color.Lerp(smoothedOuter, sample.OuterTint, cBlend);
                smoothedWake = Color.Lerp(smoothedWake, sample.WakeTint, cBlend);
                smoothedBias = Vector2.Lerp(smoothedBias, sample.BiasXZ, cBlend);
            }
            else if (smoothedIntensity > 0.001f)
            {
                // Let the residual exhaust briskly puff outward as it dissipates after separation.
                smoothedSep = Mathf.MoveTowards(smoothedSep, 1f, fdt * 1.35f);
            }

            // Thermal inertia on the blast deflector dome: heats rapidly under fire and glows cherry-red
            // while cooling gradually, completely independent of KSP's part skinTemperature & temp gauge.
            float targetHeat = Mathf.Clamp01(sample.Intensity * 0.96f);
            float heatRate = targetHeat > domeHeat ? 2.10f : 0.16f;
            domeHeat = Mathf.MoveTowards(domeHeat, targetHeat, heatRate * fdt);

            float atmoDensity01 = Mathf.Clamp01((float)(vessel.staticPressurekPa / 101.325));
            plumeFx.UpdateFx(
                smoothedIntensity, ignitionSurge, smoothedSep, domeHeat, atmoDensity01, diameter,
                GetVentElevation(), GetVentCount(),
                smoothedCore, smoothedOuter, smoothedWake, smoothedBias, fdt);

            // Throttled status string update (~5 Hz, zero spam when idle).
            float now = Time.unscaledTime;
            if (now - lastStatusUpdateTime > 0.20f)
            {
                lastStatusUpdateTime = now;
                if (smoothedIntensity > 0.02f)
                {
                    int pct = Mathf.Clamp(Mathf.RoundToInt(smoothedIntensity * 100f), 1, 150);
                    if (pct != lastStatusPercent)
                    {
                        lastStatusPercent = pct;
                        statusText = "Hot-Staging (" + pct + "%)";
                    }
                }
                else if (domeHeat > 0.05f)
                {
                    if (lastStatusPercent != -2)
                    {
                        lastStatusPercent = -2;
                        statusText = "Blast Dome Cooling";
                    }
                }
                else if (lastStatusPercent != 0)
                {
                    lastStatusPercent = 0;
                    statusText = "Standby";
                }
            }
        }

        private void FixedUpdate()
        {
            if (!HighLogic.LoadedSceneIsFlight || part == null)
            {
                return;
            }

            if (lastBlastShieldEnabled != blastShieldEnabled)
            {
                lastBlastShieldEnabled = blastShieldEnabled;
                HotStageHeatShield.MarkDirty();
            }

            // When Harmony plume-heat immunity is active, engine exhaust never injects any heat flux
            // in the first place (zero gauge, zero edge highlight, zero overhead). Keep a lightweight
            // sub-gauge clamp strictly as fallback if 000_Harmony is absent.
            if (!blastShieldEnabled || HotStageHeatShield.IsHarmonyPatched)
            {
                return;
            }

            bool activeBlast = smoothedIntensity > 0.01f;
            if (!activeBlast && (part.thermalSkinFlux > 100.0 || part.skinTemperature > part.skinMaxTemp * 0.35) && detector != null)
            {
                ImpingementSample instant = detector.Evaluate(part, diameter, GetDomeApexY(), HotStageColorMode.Fire);
                if (instant.Intensity > 0.01f)
                {
                    smoothedIntensity = Mathf.Max(smoothedIntensity, instant.Intensity);
                    activeBlast = true;
                }
            }

            if (!activeBlast)
            {
                return;
            }

            // Keep well below KSP's edgeHighlightThreshold (0.50) and gaugeThreshold (0.70) so
            // neither the temperature gauge nor red part outline appears even without Harmony.
            ClampHotStageTemperature(part, maxFraction: 0.35);

            AttachNode bottom = part.FindAttachNode(bottomNodeId);
            if (bottom != null && bottom.attachedPart != null)
            {
                ClampHotStageTemperature(bottom.attachedPart, maxFraction: 0.35);
            }
        }

        private static void ClampHotStageTemperature(Part target, double maxFraction)
        {
            double maxSkin = target.skinMaxTemp * maxFraction;
            double maxInt = target.maxTemp * maxFraction;

            if (target.thermalSkinFlux > 0.0)
            {
                target.thermalSkinFlux = 0.0;
            }

            if (target.skinTemperature > maxSkin)
            {
                target.skinTemperature = maxSkin;
            }

            if (target.temperature > maxInt)
            {
                target.temperature = maxInt;
            }
        }

        private void SyncActiveStyle(bool shiftAttachedPart, bool resetToDefaultOnChange)
        {
            int detectedIndex = DetectActiveStyleIndex();
            if (detectedIndex < 0)
            {
                return;
            }

            StyleRuntimeSpec spec = styleSpecs[detectedIndex];
            bool styleChanged = detectedIndex != activeStyleIndex;

            if (styleChanged)
            {
                activeStyleIndex = detectedIndex;
                activeStyle = spec;

                if (plumeFx != null)
                {
                    plumeFx.SetActiveDomeRenderer(spec.BlastDomeRenderer);
                }

                UpdateHeightSliderUi(spec);

                float targetH;
                if (resetToDefaultOnChange || mountHeight <= 0f || !spec.AllowHeightAdjust)
                {
                    targetH = spec.DefaultHeight;
                }
                else
                {
                    targetH = ClampHeight(spec, mountHeight);
                }

                mountHeight = targetH;
                ApplyHeightGeometry(spec, targetH, shiftAttachedPart: shiftAttachedPart);
            }
            else if (appliedHeight < 0f)
            {
                float targetH = spec.AllowHeightAdjust && mountHeight > 0f
                    ? ClampHeight(spec, mountHeight)
                    : spec.DefaultHeight;
                mountHeight = targetH;
                ApplyHeightGeometry(spec, targetH, shiftAttachedPart: false);
            }
        }

        private int CountActiveStyles()
        {
            int active = 0;
            int count = styleSpecs.Count;
            for (int i = 0; i < count; i++)
            {
                Transform root = styleSpecs[i].StyleRoot;
                if (root != null && root.gameObject.activeSelf)
                {
                    active++;
                }
            }

            return active;
        }

        private int DetectActiveStyleIndex()
        {
            int count = styleSpecs.Count;
            for (int i = 0; i < count; i++)
            {
                Transform root = styleSpecs[i].StyleRoot;
                if (root != null && root.gameObject.activeSelf)
                {
                    return i;
                }
            }

            return count > 0 ? 0 : -1;
        }

        private void UpdateHeightSliderUi(StyleRuntimeSpec spec)
        {
            BaseField field = Fields[nameof(mountHeight)];
            if (field == null)
            {
                return;
            }

            field.guiActiveEditor = spec.AllowHeightAdjust;
            if (spec.AllowHeightAdjust && field.uiControlEditor is UI_FloatRange range)
            {
                range.minValue = spec.MinHeight;
                range.maxValue = spec.MaxHeight;
                range.stepIncrement = Mathf.Max(0.01f, Mathf.Round(diameter * 0.01f * 100f) / 100f);
            }
        }

        private void ApplyHeightGeometry(StyleRuntimeSpec spec, float newHeight, bool shiftAttachedPart)
        {
            if (spec == null)
            {
                return;
            }

            float clampedH = ClampHeight(spec, newHeight);
            float refTrussH = Mathf.Max(0.02f, spec.DefaultHeight - spec.BaseSkirtH - spec.TopRingH);
            float targetTrussH = Mathf.Max(0.02f, clampedH - spec.BaseSkirtH - spec.TopRingH);
            float trussScaleY = targetTrussH / refTrussH;

            if (spec.TrussBay != null)
            {
                spec.TrussBay.localPosition = new Vector3(0f, spec.BaseSkirtH, 0f);
                spec.TrussBay.localScale = new Vector3(1f, trussScaleY, 1f);
            }

            if (spec.TopRing != null)
            {
                spec.TopRing.localPosition = new Vector3(0f, clampedH - spec.TopRingH, 0f);
            }

            AttachNode topNode = part != null ? part.FindAttachNode(topNodeId) : null;
            if (topNode != null)
            {
                float oldY = appliedHeight >= 0f ? appliedHeight : topNode.position.y;
                float deltaY = clampedH - oldY;

                topNode.position = new Vector3(topNode.position.x, clampedH, topNode.position.z);
                topNode.originalPosition = new Vector3(topNode.originalPosition.x, clampedH, topNode.originalPosition.z);

                if (shiftAttachedPart && Mathf.Abs(deltaY) > 0.0001f && topNode.attachedPart != null)
                {
                    Vector3 worldDelta = part.transform.TransformDirection(new Vector3(0f, deltaY, 0f));
                    Part attached = topNode.attachedPart;
                    if (attached.parent == part)
                    {
                        attached.transform.position += worldDelta;
                    }
                    else if (part.parent == attached)
                    {
                        // Decoupler was attached downward underneath the upper stage: shift this decoupler & its children down.
                        part.transform.position -= worldDelta;
                    }

                    if (HighLogic.LoadedSceneIsEditor && EditorLogic.fetch != null && EditorLogic.fetch.ship != null)
                    {
                        GameEvents.onEditorShipModified.Fire(EditorLogic.fetch.ship);
                    }
                }
            }

            appliedHeight = clampedH;
        }

        private static float ClampHeight(StyleRuntimeSpec spec, float h)
        {
            if (!spec.AllowHeightAdjust)
            {
                return spec.DefaultHeight;
            }

            return Mathf.Clamp(h, spec.MinHeight, spec.MaxHeight);
        }

        private float GetDomeApexY()
        {
            return activeStyle != null ? activeStyle.DomeApexY : diameter * 0.28f;
        }

        private float GetVentElevation()
        {
            if (activeStyle == null)
            {
                return diameter * 0.22f;
            }

            // Position plume origin flush with the outer blast-dome shoulder inside the lower-middle
            // of the open vent bay so exhaust visibly slides off the deflector and shoots through the slots.
            float height = appliedHeight > 0f ? appliedHeight : activeStyle.DefaultHeight;
            float bay = height - activeStyle.BaseSkirtH - activeStyle.TopRingH;
            float fraction = activeStyle.StyleName == "N1" || activeStyle.StyleName == "Lattice" ? 0.30f : 0.36f;
            return activeStyle.BaseSkirtH + Mathf.Min(bay * fraction,
                0.62f * (activeStyle.DomeApexY - activeStyle.BaseSkirtH));
        }

        private int GetVentCount()
        {
            return activeStyle != null ? activeStyle.VentCount : 16;
        }

        private void BindStyleTransforms()
        {
            if (part == null)
            {
                return;
            }

            Transform modelRoot = part.FindModelTransform("model") ?? part.transform;
            int count = styleSpecs.Count;
            for (int i = 0; i < count; i++)
            {
                StyleRuntimeSpec spec = styleSpecs[i];
                spec.StyleRoot = FindDeepChild(modelRoot, spec.TransformName);
                if (spec.StyleRoot == null)
                {
                    continue;
                }

                spec.TrussBay = FindDeepChild(spec.StyleRoot, "TrussBay");
                spec.TopRing = FindDeepChild(spec.StyleRoot, "TopRing");
                Transform domeTf = FindDeepChild(spec.StyleRoot, "BlastDome");
                spec.BlastDomeRenderer = domeTf != null ? domeTf.GetComponent<Renderer>() : null;
            }
        }

        private static Transform FindDeepChild(Transform parent, string targetName)
        {
            if (parent == null || string.IsNullOrEmpty(targetName))
            {
                return null;
            }

            int childCount = parent.childCount;
            for (int i = 0; i < childCount; i++)
            {
                Transform child = parent.GetChild(i);
                if (string.Equals(child.name, targetName, StringComparison.Ordinal))
                {
                    return child;
                }

                Transform nested = FindDeepChild(child, targetName);
                if (nested != null)
                {
                    return nested;
                }
            }

            return null;
        }

        private void LoadStyleSpecs(ConfigNode node)
        {
            ConfigNode[] nodes = node.GetNodes("STYLE_SPEC");
            if (nodes == null || nodes.Length == 0)
            {
                return;
            }

            styleSpecs.Clear();
            for (int i = 0; i < nodes.Length; i++)
            {
                ConfigNode sn = nodes[i];
                StyleRuntimeSpec spec = new StyleRuntimeSpec
                {
                    StyleName = sn.GetValue("name") ?? ("Style" + i),
                    TransformName = sn.GetValue("transformName") ?? "Style_Starship",
                    BaseSkirtH = ReadFloat(sn, "baseSkirtH", diameter * 0.14f),
                    TopRingH = ReadFloat(sn, "topRingH", diameter * 0.06f),
                    DomeApexY = ReadFloat(sn, "domeApexY", diameter * 0.28f),
                    DefaultHeight = ReadFloat(sn, "defaultHeight", diameter * 0.44f),
                    MinHeight = ReadFloat(sn, "minHeight", diameter * 0.34f),
                    MaxHeight = ReadFloat(sn, "maxHeight", diameter * 0.85f),
                    AllowHeightAdjust = ReadBool(sn, "allowHeightAdjust", true),
                    VentCount = ReadInt(sn, "ventCount", 16)
                };
                styleSpecs.Add(spec);
            }
        }

        private void BuildDefaultStyleSpecs(float d)
        {
            styleSpecs.Clear();
            styleSpecs.Add(new StyleRuntimeSpec
            {
                StyleName = "Starship",
                TransformName = "Style_Starship",
                BaseSkirtH = 0.10f * d,
                TopRingH = 0.06f * d,
                DomeApexY = 0.28f * d,
                DefaultHeight = 0.44f * d,
                MinHeight = 0.34f * d,
                MaxHeight = 0.85f * d,
                AllowHeightAdjust = true,
                VentCount = 16
            });
            styleSpecs.Add(new StyleRuntimeSpec
            {
                StyleName = "Soyuz",
                TransformName = "Style_Soyuz",
                BaseSkirtH = 0.09f * d,
                TopRingH = 0.06f * d,
                DomeApexY = 0.37f * d,
                DefaultHeight = 0.56f * d,
                MinHeight = 0.42f * d,
                MaxHeight = 1.25f * d,
                AllowHeightAdjust = true,
                VentCount = 12
            });
            styleSpecs.Add(new StyleRuntimeSpec
            {
                StyleName = "N1",
                TransformName = "Style_N1",
                BaseSkirtH = 0.09f * d,
                TopRingH = 0.06f * d,
                DomeApexY = 0.40f * d,
                DefaultHeight = 0.68f * d,
                MinHeight = 0.48f * d,
                MaxHeight = 1.35f * d,
                AllowHeightAdjust = true,
                VentCount = 16
            });
            styleSpecs.Add(new StyleRuntimeSpec
            {
                StyleName = "Lattice",
                TransformName = "Style_Lattice",
                BaseSkirtH = 0.07f * d,
                TopRingH = 0.05f * d,
                DomeApexY = 0.20f * d,
                DefaultHeight = 0.36f * d,
                MinHeight = 0.36f * d,
                MaxHeight = 0.36f * d,
                AllowHeightAdjust = false,
                VentCount = 20
            });
        }

        private static HotStageColorMode ParseColorMode(string value)
        {
            if (string.Equals(value, "Fire", StringComparison.OrdinalIgnoreCase)) return HotStageColorMode.Fire;
            if (string.Equals(value, "Methalox", StringComparison.OrdinalIgnoreCase)) return HotStageColorMode.Methalox;
            if (string.Equals(value, "Cryo", StringComparison.OrdinalIgnoreCase)) return HotStageColorMode.Cryo;
            return HotStageColorMode.Auto;
        }

        private static float ReadFloat(ConfigNode n, string key, float fallback)
        {
            string raw = n.GetValue(key);
            return raw != null && float.TryParse(raw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v) ? v : fallback;
        }

        private static int ReadInt(ConfigNode n, string key, int fallback)
        {
            string raw = n.GetValue(key);
            return raw != null && int.TryParse(raw, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int v) ? v : fallback;
        }

        private static bool ReadBool(ConfigNode n, string key, bool fallback)
        {
            string raw = n.GetValue(key);
            return raw != null && bool.TryParse(raw, out bool v) ? v : fallback;
        }

        public override string GetInfo()
        {
            return "<b>Hot-Stage Blast Deflector System</b>\n"
                 + "• Radial exhaust plume deflection VFX\n"
                 + "• Active thermal blast-dome shielding\n"
                 + "• Adjustable upper-stage mount height (Starship / Soyuz / N1)";
        }
    }
}
