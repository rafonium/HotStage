using UnityEngine;
using UnityEngine.Rendering;

namespace HotStage
{
    /// <summary>
    /// High-impact, maximally optimized GPU Waterfall hot-staging plume renderer.
    /// Uses 4 shared static GPU meshes (3 single-sided Waterfall/Additive Cull-Off layers +
    /// 1 subtle double-sided Waterfall/Alpha Directional daylight-contrast layer):
    ///   - Zero cylindrical _PlumeDir top-down singularities (pure 3D dot(N, V) across all angles)
    ///   - Zero hard tip cutoff edges (baked C2 vertex-color fade to exact 0 + monotonic V falloff)
    ///   - Zero CPU vertex updates, zero per-frame GC allocations, zero idle draw calls
    /// </summary>
    internal sealed class HotStagePlumeFx
    {
        private readonly Transform hostTransform;
        private readonly float seedOffset;

        private GameObject fxRoot;
        private Transform fxTransform;

        private MeshRenderer hazeRenderer;
        private MeshRenderer ventRenderer;
        private MeshRenderer archRenderer;
        private MeshRenderer wakeRenderer;
        private Light flashLight;

        private Material hazeMat;
        private Material ventMat;
        private Material archMat;
        private Material wakeMat;

        private MaterialPropertyBlock domeHeatMpb;
        private Renderer activeDomeRenderer;
        private bool domeGlowDirty;
        private bool fxVisible;
        private float fallbackScrollY;

        internal HotStagePlumeFx(Transform host)
        {
            hostTransform = host;
            seedOffset = (host.GetInstanceID() & 255) * 0.0137f;
        }

        internal void SetActiveDomeRenderer(Renderer domeRenderer)
        {
            if (activeDomeRenderer != null && activeDomeRenderer != domeRenderer && domeGlowDirty)
            {
                ClearDomeEmissive(activeDomeRenderer);
                domeGlowDirty = false;
            }

            activeDomeRenderer = domeRenderer;
        }

        internal void UpdateFx(
            float intensity,
            float ignitionSurge,
            float separationNorm,
            float domeHeat,
            float atmoDensity01,
            float diameter,
            float ventY,
            int ventCount,
            in Color coreColor,
            in Color outerColor,
            in Color wakeColor,
            in Vector2 biasXZ,
            float deltaTime)
        {
            UpdateDomeThermalGlow(domeHeat);

            if (intensity <= 0.001f)
            {
                Hide();
                return;
            }

            EnsureCreated();
            if (!fxVisible)
            {
                fxRoot.SetActive(true);
                fxVisible = true;
            }

            ApplyPlumeVisuals(
                intensity, ignitionSurge, separationNorm, atmoDensity01, diameter, ventY, ventCount,
                coreColor, outerColor, wakeColor, biasXZ, deltaTime);
        }

        internal void Hide()
        {
            if (!fxVisible || fxRoot == null)
            {
                return;
            }

            fxRoot.SetActive(false);
            if (flashLight != null)
            {
                flashLight.enabled = false;
            }

            fxVisible = false;
        }

        internal void Shutdown()
        {
            if (fxRoot != null)
            {
                Object.Destroy(fxRoot);
                fxRoot = null;
                fxTransform = null;
            }

            DestroyMaterial(ref hazeMat);
            DestroyMaterial(ref ventMat);
            DestroyMaterial(ref archMat);
            DestroyMaterial(ref wakeMat);

            if (activeDomeRenderer != null && domeGlowDirty)
            {
                ClearDomeEmissive(activeDomeRenderer);
                domeGlowDirty = false;
            }

            fxVisible = false;
        }

        private static void DestroyMaterial(ref Material mat)
        {
            if (mat != null)
            {
                Object.Destroy(mat);
                mat = null;
            }
        }

        private void EnsureCreated()
        {
            if (fxRoot != null)
            {
                return;
            }

            HotStageMeshFactory.EnsureInitialized();

            fxRoot = new GameObject("HotStage_PlumeFX") { layer = 1 }; // TransparentFX (matches Waterfall)
            fxTransform = fxRoot.transform;
            fxTransform.SetParent(hostTransform, worldPositionStays: false);
            fxTransform.localPosition = Vector3.zero;
            fxTransform.localRotation = Quaternion.identity;
            fxTransform.localScale = Vector3.one;

            hazeMat = CreateLayerMaterial(HotStageMeshFactory.AlphaShader, HotStageMeshFactory.NoiseBillowTex, seedOffset + 1.13f, isAlpha: true);
            ventMat = CreateLayerMaterial(HotStageMeshFactory.AdditiveShader, HotStageMeshFactory.NoiseStreaksTex, seedOffset + 0.17f, isAlpha: false);
            archMat = CreateLayerMaterial(HotStageMeshFactory.AdditiveShader, HotStageMeshFactory.NoiseBillowTex, seedOffset + 0.53f, isAlpha: false);
            wakeMat = CreateLayerMaterial(HotStageMeshFactory.AdditiveShader, HotStageMeshFactory.NoiseWispsTex, seedOffset + 0.89f, isAlpha: false);

            // Alpha volume renders right before additive fire layers (queue 2999 -> 3000) for clean sorting.
            hazeRenderer = CreateFxLayer("HS_VaporHaze", HotStageMeshFactory.VaporHazeMesh, hazeMat);
            ventRenderer = CreateFxLayer("HS_VentBurst", HotStageMeshFactory.VentBurstMesh, ventMat);
            archRenderer = CreateFxLayer("HS_FlameArch", HotStageMeshFactory.FlameArchMesh, archMat);
            wakeRenderer = CreateFxLayer("HS_BillowWake", HotStageMeshFactory.BillowWakeMesh, wakeMat);

            // Warm short-range combustion rim light illuminating the truss struts & upper booster shoulder.
            GameObject lightGo = new GameObject("HS_FlashLight") { layer = 1 };
            lightGo.transform.SetParent(fxTransform, worldPositionStays: false);
            lightGo.transform.localPosition = Vector3.zero;
            flashLight = lightGo.AddComponent<Light>();
            flashLight.type = LightType.Point;
            flashLight.shadows = LightShadows.None;
            flashLight.renderMode = LightRenderMode.Auto;
            flashLight.enabled = false;
        }

        private static Material CreateLayerMaterial(Shader shader, Texture tex, float seed, bool isAlpha)
        {
            Material mat = new Material(shader);
            mat.renderQueue = isAlpha ? 2999 : 3000;

            if (tex != null && mat.HasProperty(HotStageMeshFactory.PropMainTex))
            {
                mat.SetTexture(HotStageMeshFactory.PropMainTex, tex);
            }

            if (mat.HasProperty(HotStageMeshFactory.PropSeed))
            {
                mat.SetFloat(HotStageMeshFactory.PropSeed, seed);
            }

            if (mat.HasProperty(HotStageMeshFactory.PropFresnelInvert))
            {
                mat.SetFloat(HotStageMeshFactory.PropFresnelInvert, 0f);
            }

            if (isAlpha && HotStageMeshFactory.UsingWaterfallAlpha)
            {
                // Disable directional boost so top-down view uses pure isotropic dot(N, V) with zero singularity.
                if (mat.HasProperty(HotStageMeshFactory.PropDirAdjust)) mat.SetFloat(HotStageMeshFactory.PropDirAdjust, 0f);
                if (mat.HasProperty(HotStageMeshFactory.PropPlumeDir)) mat.SetVector(HotStageMeshFactory.PropPlumeDir, new Vector4(0f, 1f, 0f, 0f));
            }

            return mat;
        }

        private MeshRenderer CreateFxLayer(string name, Mesh sharedMesh, Material mat)
        {
            GameObject go = new GameObject(name) { layer = 1 };
            go.transform.SetParent(fxTransform, worldPositionStays: false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;

            go.AddComponent<MeshFilter>().sharedMesh = sharedMesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            mr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            return mr;
        }

        private void ApplyPlumeVisuals(
            float intensity,
            float ignitionSurge,
            float separationNorm,
            float atmoDensity01,
            float diameter,
            float ventY,
            int ventCount,
            in Color coreColor,
            in Color outerColor,
            in Color wakeColor,
            in Vector2 biasXZ,
            float deltaTime)
        {
            float radius = diameter * 0.5f;
            float t = Time.unscaledTime + seedOffset * 19f;

            // High-frequency supersonic combustion crackle (zero allocations).
            float flicker = 1f
                + 0.07f * Mathf.Sin(t * 47.3f)
                + 0.04f * Mathf.Sin(t * 89.7f + 1.3f)
                + 0.03f * Mathf.Sin(t * 143.1f + 2.7f);

            // Soft-knee compression above 1.0 so heavy multi-engine clusters stay punchy & richly textured
            // instead of washing out to flat white.
            float clamped = Mathf.Clamp(intensity, 0f, 1.50f);
            float power = clamped <= 1f ? clamped : 1f + (clamped - 1f) * 0.45f;
            float surge = Mathf.Clamp01(ignitionSurge);
            float atmo = Mathf.Clamp01(atmoDensity01);
            float vacuumFactor = 1f - atmo;

            // Wide, grand Starship hot-staging expansion: inner mesh seam stays cleanly anchored to the
            // ring across sea level and vacuum while the broad shell profiles sweep wide & deep around the booster.
            float radialFlare = (0.98f + 0.07f * power + 0.14f * vacuumFactor + 0.12f * separationNorm + 0.10f * surge)
                * (0.985f + 0.025f * flicker);
            float sweepLen = 0.94f + 0.22f * power + 0.14f * atmo + 0.14f * separationNorm + 0.14f * surge;

            fxTransform.localPosition = new Vector3(biasXZ.x * radius * 0.14f, ventY, biasXZ.y * radius * 0.14f);

            // Scale the 4 static shells cleanly relative to ring radius R.
            hazeRenderer.transform.localScale = new Vector3(
                radius * (radialFlare * 1.02f),
                radius * (4.20f * sweepLen),
                radius * (radialFlare * 1.02f));
            ventRenderer.transform.localScale = new Vector3(
                radius * radialFlare,
                radius * (2.25f * sweepLen),
                radius * radialFlare);
            archRenderer.transform.localScale = new Vector3(
                radius * (radialFlare * 1.02f),
                radius * (4.30f * sweepLen),
                radius * (radialFlare * 1.02f));
            wakeRenderer.transform.localScale = new Vector3(
                radius * (radialFlare * 1.06f),
                radius * (5.90f * sweepLen),
                radius * (radialFlare * 1.06f));

            ventRenderer.transform.localPosition = new Vector3(0f, radius * (0.05f + 0.05f * separationNorm), 0f);
            archRenderer.transform.localPosition = new Vector3(0f, radius * 0.02f, 0f);
            hazeRenderer.transform.localPosition = Vector3.zero;
            wakeRenderer.transform.localPosition = new Vector3(0f, -radius * 0.03f, 0f);

            // Deep saturated fiery orange-gold -> crimson-amber palette tuned for airy translucent plumes.
            Color richOuter = new Color(
                outerColor.r,
                outerColor.g * 0.84f,
                outerColor.b * 0.58f,
                1f);
            Color richWake = new Color(
                Mathf.Min(1f, wakeColor.r * 1.12f),
                wakeColor.g * 0.72f,
                wakeColor.b * 0.42f,
                1f);

            float surgeBoost = 1f + 0.30f * surge;
            float sepFade = 1f - 0.16f * separationNorm;
            float streakTileX = Mathf.Clamp(ventCount * 0.27f, 3.6f, 5.4f);

            if (HotStageMeshFactory.UsingWaterfallAlpha)
            {
                // Layer 0 (Alpha): Delicate sheer fiery-orange volume (using fx-noise-2 RGB+Alpha turbulence)
                // providing subtle daylight readability while keeping the booster and sky clearly visible through it.
                float hazeIntensity = power * (0.14f + 0.20f * atmo) * (1f + 0.16f * surge) * (1f - 0.14f * separationNorm);
                bool showHaze = hazeIntensity > 0.015f;
                if (hazeRenderer.enabled != showHaze)
                {
                    hazeRenderer.enabled = showHaze;
                }

                if (showHaze)
                {
                    Color hazeTint = Color.Lerp(richOuter, richWake, 0.32f);
                    SetWaterfallAlphaProps(
                        hazeMat, hazeTint,
                        intensity: hazeIntensity,
                        falloff: 1.25f,
                        fresnel: 0.68f,
                        noise: 4.2f,
                        speedX: -3.6f,
                        speedY: 44f,
                        tileX: 3.2f,
                        tileY: 1.02f);
                }
            }
            else if (hazeRenderer.enabled)
            {
                hazeRenderer.enabled = false;
            }

            if (HotStageMeshFactory.UsingWaterfallAdditive)
            {
                // Layer 1: Wide translucent supersonic radial flame jets bursting broadly out of the vent slots.
                SetWaterfallAdditiveProps(
                    ventMat, coreColor, richOuter,
                    brightness: power * flicker * 0.64f * surgeBoost * sepFade,
                    tintFalloff: 1.22f,
                    falloff: 1.38f,
                    fresnel: 0.42f,
                    noise: 4.3f,
                    speedX: 1.8f,
                    speedY: 88f,
                    tileX: streakTileX,
                    tileY: 0.78f);

                // Layer 2: Large airy Starship billowing fiery exhaust veil sweeping wide around the booster flanks.
                SetWaterfallAdditiveProps(
                    archMat, Color.Lerp(coreColor, richOuter, 0.50f), richOuter,
                    brightness: power * flicker * 0.48f * surgeBoost,
                    tintFalloff: 1.35f,
                    falloff: 1.28f,
                    fresnel: 0.50f,
                    noise: 4.8f,
                    speedX: -4.2f,
                    speedY: 62f,
                    tileX: 3.4f,
                    tileY: 1.00f);

                // Layer 3: Wide translucent outer flame wisps & glowing amber trails fading seamlessly to zero.
                SetWaterfallAdditiveProps(
                    wakeMat, richOuter, richWake,
                    brightness: power * flicker * (0.42f + 0.12f * vacuumFactor) * surgeBoost,
                    tintFalloff: 1.45f,
                    falloff: 1.35f,
                    fresnel: 0.58f,
                    noise: 5.4f,
                    speedX: 5.0f,
                    speedY: 52f,
                    tileX: 3.4f,
                    tileY: 0.90f);
            }
            else
            {
                // Graceful fallback for installs without Waterfall.
                fallbackScrollY = (fallbackScrollY + deltaTime * 5.2f) % 100f;
                ApplyFallbackProps(ventMat, coreColor * (power * flicker * 0.42f), streakTileX, 0.8f, fallbackScrollY * 1.6f);
                ApplyFallbackProps(archMat, richOuter * (power * flicker * 0.34f), 3.2f, 1.0f, fallbackScrollY * 1.2f);
                ApplyFallbackProps(wakeMat, richWake * (power * flicker * 0.26f), 3.0f, 0.9f, fallbackScrollY * 0.85f);
            }

            // Warm short-range rim illumination around the interstage cage & upper booster shoulder.
            if (flashLight != null)
            {
                bool enableLight = power > 0.03f;
                if (flashLight.enabled != enableLight)
                {
                    flashLight.enabled = enableLight;
                }

                if (enableLight)
                {
                    flashLight.color = Color.Lerp(richOuter, coreColor, 0.35f);
                    flashLight.intensity = Mathf.Clamp(power * flicker * (1.55f + 0.65f * surge), 0f, 2.4f);
                    flashLight.range = diameter * (2.30f + 0.35f * surge);
                }
            }
        }

        private static void SetWaterfallAdditiveProps(
            Material mat,
            Color startTint,
            Color endTint,
            float brightness,
            float tintFalloff,
            float falloff,
            float fresnel,
            float noise,
            float speedX,
            float speedY,
            float tileX,
            float tileY)
        {
            mat.SetColor(HotStageMeshFactory.PropStartTint, startTint);
            mat.SetColor(HotStageMeshFactory.PropEndTint, endTint);
            mat.SetFloat(HotStageMeshFactory.PropBrightness, brightness);
            mat.SetFloat(HotStageMeshFactory.PropTintFalloff, tintFalloff);
            mat.SetFloat(HotStageMeshFactory.PropFalloff, falloff);
            mat.SetFloat(HotStageMeshFactory.PropFresnel, fresnel);
            mat.SetFloat(HotStageMeshFactory.PropNoise, noise);
            mat.SetFloat(HotStageMeshFactory.PropSpeedX, speedX);
            mat.SetFloat(HotStageMeshFactory.PropSpeedY, speedY);
            mat.SetFloat(HotStageMeshFactory.PropTileX, tileX);
            mat.SetFloat(HotStageMeshFactory.PropTileY, tileY);
        }

        private static void SetWaterfallAlphaProps(
            Material mat,
            Color startTint,
            float intensity,
            float falloff,
            float fresnel,
            float noise,
            float speedX,
            float speedY,
            float tileX,
            float tileY)
        {
            mat.SetColor(HotStageMeshFactory.PropStartTint, startTint);
            mat.SetFloat(HotStageMeshFactory.PropIntensity, intensity);
            mat.SetFloat(HotStageMeshFactory.PropFalloff, falloff);
            mat.SetFloat(HotStageMeshFactory.PropFresnel, fresnel);
            mat.SetFloat(HotStageMeshFactory.PropNoise, noise);
            mat.SetFloat(HotStageMeshFactory.PropSpeedX, speedX);
            mat.SetFloat(HotStageMeshFactory.PropSpeedY, speedY);
            mat.SetFloat(HotStageMeshFactory.PropTileX, tileX);
            mat.SetFloat(HotStageMeshFactory.PropTileY, tileY);
        }

        private static void ApplyFallbackProps(Material mat, Color tint, float tileX, float tileY, float offsetY)
        {
            mat.SetColor(HotStageMeshFactory.PropTintColor, tint);
            mat.SetVector(HotStageMeshFactory.PropMainTexST, new Vector4(tileX, tileY, 0f, offsetY));
        }

        private void ClearDomeEmissive(Renderer target)
        {
            if (target == null)
            {
                return;
            }

            if (domeHeatMpb == null)
            {
                domeHeatMpb = new MaterialPropertyBlock();
            }

            target.GetPropertyBlock(domeHeatMpb);
            domeHeatMpb.SetColor(HotStageMeshFactory.PropEmissiveColor, Color.black);
            target.SetPropertyBlock(domeHeatMpb);
        }

        private void UpdateDomeThermalGlow(float domeHeat)
        {
            if (activeDomeRenderer == null)
            {
                return;
            }

            if (domeHeat <= 0.002f)
            {
                if (domeGlowDirty)
                {
                    ClearDomeEmissive(activeDomeRenderer);
                    domeGlowDirty = false;
                }
                return;
            }

            if (domeHeatMpb == null)
            {
                domeHeatMpb = new MaterialPropertyBlock();
            }

            // Realistic red-hot blackbody glow on the BlastDome surface only (independent of KSP part
            // skinTemperature so the blast area glows cherry-red -> molten orange with zero temp gauge).
            float h = Mathf.Clamp01(domeHeat);
            Color glow = new Color(
                Mathf.Pow(h, 0.65f) * 1.75f,
                Mathf.Pow(h, 1.80f) * 0.62f,
                Mathf.Pow(h, 3.40f) * 0.14f,
                1f);

            activeDomeRenderer.GetPropertyBlock(domeHeatMpb);
            domeHeatMpb.SetColor(HotStageMeshFactory.PropEmissiveColor, glow);
            activeDomeRenderer.SetPropertyBlock(domeHeatMpb);
            domeGlowDirty = true;
        }
    }
}
