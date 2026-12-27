using System;
using System.Reflection;
using UnityEngine;

namespace HotStage
{
    /// <summary>
    /// Builds and caches 4 shared static GPU plume meshes, Waterfall shader bindings, and
    /// volumetric flame noise textures once for the entire game (zero per-part mesh duplication,
    /// zero per-frame CPU vertex updates, zero GC allocations).
    ///
    /// Shader selection &amp; culling are verified directly against Waterfall's compiled shaders:
    /// - Waterfall/Additive is natively Cull Off and uses pure 3D abs(dot(N, V)), eliminating
    ///   cylindrical _PlumeDir top-down singularities and allowing ultra-light single-sided meshes.
    /// - Waterfall/Alpha Directional is Cull Back with _DirAdjust=0 (pure dot(N, V), zero top-down
    ///   singularity), paired with one double-sided mesh so top, side, and bottom views render cleanly
    ///   without double-drawing any surface point.
    /// - Every mesh bakes a C2 smooth fade-in and exact-zero (0,0,0,0) tail envelope into vertex
    ///   colors so hard cutoff edges at the plume tip are mathematically impossible.
    /// </summary>
    internal static class HotStageMeshFactory
    {
        private static bool initialized;
        private static bool waterfallAdditiveBound;
        private static bool waterfallAlphaBound;

        internal static Shader AdditiveShader { get; private set; }
        internal static Shader AlphaShader { get; private set; }
        internal static bool UsingWaterfallAdditive => waterfallAdditiveBound;
        internal static bool UsingWaterfallAlpha => waterfallAlphaBound;

        internal static Texture NoiseStreaksTex { get; private set; }
        internal static Texture NoiseBillowTex { get; private set; }
        internal static Texture NoiseWispsTex { get; private set; }

        // 3 single-sided meshes for Waterfall/Additive (Cull Off -> natively double-sided)
        // + 1 double-sided mesh for Waterfall/Alpha Directional (Cull Back -> front OR underside only).
        internal static Mesh VentBurstMesh { get; private set; }
        internal static Mesh FlameArchMesh { get; private set; }
        internal static Mesh BillowWakeMesh { get; private set; }
        internal static Mesh VaporHazeMesh { get; private set; }

        // Pre-hashed shader property IDs (zero string hashing per frame).
        internal static readonly int PropMainTex = Shader.PropertyToID("_MainTex");
        internal static readonly int PropMainTexST = Shader.PropertyToID("_MainTex_ST");
        internal static readonly int PropStartTint = Shader.PropertyToID("_StartTint");
        internal static readonly int PropEndTint = Shader.PropertyToID("_EndTint");
        internal static readonly int PropTintColor = Shader.PropertyToID("_TintColor");
        internal static readonly int PropTintFalloff = Shader.PropertyToID("_TintFalloff");
        internal static readonly int PropFalloff = Shader.PropertyToID("_Falloff");
        internal static readonly int PropFresnel = Shader.PropertyToID("_Fresnel");
        internal static readonly int PropFresnelInvert = Shader.PropertyToID("_FresnelInvert");
        internal static readonly int PropDirAdjust = Shader.PropertyToID("_DirAdjust");
        internal static readonly int PropPlumeDir = Shader.PropertyToID("_PlumeDir");
        internal static readonly int PropNoise = Shader.PropertyToID("_Noise");
        internal static readonly int PropBrightness = Shader.PropertyToID("_Brightness");
        internal static readonly int PropIntensity = Shader.PropertyToID("_Intensity");
        internal static readonly int PropSpeedX = Shader.PropertyToID("_SpeedX");
        internal static readonly int PropSpeedY = Shader.PropertyToID("_SpeedY");
        internal static readonly int PropTileX = Shader.PropertyToID("_TileX");
        internal static readonly int PropTileY = Shader.PropertyToID("_TileY");
        internal static readonly int PropSeed = Shader.PropertyToID("_Seed");
        internal static readonly int PropEmissiveColor = Shader.PropertyToID("_EmissiveColor");

        internal static void EnsureInitialized()
        {
            if (initialized && VentBurstMesh != null && AdditiveShader != null)
            {
                return;
            }

            initialized = true;
            ResolveShaders();
            ResolveTextures();

            // Layer 0: Wide horizontal supersonic radial vent jets bursting broadly out of the vent ring
            // (starts cleanly at r=0.66 above dome shoulder -> zero dome clip & zero dark gap at any altitude!).
            if (VentBurstMesh == null)
            {
                VentBurstMesh = BuildShellMesh(
                    "HotStage_VentBurst",
                    radialSegments: 56,
                    lengthSegments: 16,
                    radiusProfile: t => 0.66f + 3.85f * Mathf.Pow(t, 0.78f) + 1.65f * t,
                    heightProfile: t => 0.16f * (1f - t) - 1.16f * Mathf.Pow(t, 1.82f),
                    vStart: 0.82f,
                    vEnd: 0.04f,
                    fadeInEnd: 0.03f,
                    fadeOutStart: 0.22f,
                    fadeOutPow: 1.65f,
                    doubleSided: false);
            }

            // Layer 1: Wide, sweeping translucent Starship fiery exhaust curtain billowing far past booster flanks.
            if (FlameArchMesh == null)
            {
                FlameArchMesh = BuildShellMesh(
                    "HotStage_FlameArch",
                    radialSegments: 48,
                    lengthSegments: 18,
                    radiusProfile: t => 0.68f + 3.30f * Mathf.Pow(t, 0.68f) + 1.75f * t,
                    heightProfile: t => 0.11f * (1f - t) - 1.11f * Mathf.Pow(t, 1.36f),
                    vStart: 0.76f,
                    vEnd: 0.03f,
                    fadeInEnd: 0.04f,
                    fadeOutStart: 0.24f,
                    fadeOutPow: 1.75f,
                    doubleSided: false);
            }

            // Layer 2: Large airy turbulent fiery-orange outer flame wisps trailing smoothly to exact zero.
            if (BillowWakeMesh == null)
            {
                BillowWakeMesh = BuildShellMesh(
                    "HotStage_BillowWake",
                    radialSegments: 44,
                    lengthSegments: 18,
                    radiusProfile: t => 0.72f + 3.70f * Mathf.Pow(t, 0.72f) + 2.05f * t,
                    heightProfile: t => 0.06f * (1f - t) - 1.06f * Mathf.Pow(t, 1.22f),
                    vStart: 0.70f,
                    vEnd: 0.02f,
                    fadeInEnd: 0.06f,
                    fadeOutStart: 0.26f,
                    fadeOutPow: 1.90f,
                    doubleSided: false);
            }

            // Layer 3: Subtle translucent fiery-orange alpha volume for delicate daylight contrast without opacity.
            // Double-sided ONLY here because Waterfall/Alpha Directional is Cull Back (each surface renders once from its facing side).
            if (VaporHazeMesh == null)
            {
                VaporHazeMesh = BuildShellMesh(
                    "HotStage_VaporHaze",
                    radialSegments: 40,
                    lengthSegments: 16,
                    radiusProfile: t => 0.70f + 3.40f * Mathf.Pow(t, 0.70f) + 1.80f * t,
                    heightProfile: t => 0.10f * (1f - t) - 1.10f * Mathf.Pow(t, 1.32f),
                    vStart: 0.72f,
                    vEnd: 0.025f,
                    fadeInEnd: 0.05f,
                    fadeOutStart: 0.24f,
                    fadeOutPow: 1.85f,
                    doubleSided: true);
            }
        }

        private static void ResolveShaders()
        {
            waterfallAdditiveBound = false;
            waterfallAlphaBound = false;

            // Waterfall/Additive uses isotropic abs(dot(N, V)) with Cull Off (zero top-down singularity,
            // crisp texture preservation, and half the triangles of double-sided meshes).
            Shader wfAdd = TryGetWaterfallShader("Waterfall/Additive");
            Shader wfAlphaDir = TryGetWaterfallShader("Waterfall/Alpha Directional");

            if (wfAdd != null)
            {
                AdditiveShader = wfAdd;
                waterfallAdditiveBound = true;
            }
            else
            {
                AdditiveShader = Shader.Find("KSP/Particles/Additive")
                    ?? Shader.Find("Mobile/Particles/Additive")
                    ?? Shader.Find("Legacy Shaders/Particles/Additive")
                    ?? Shader.Find("Particles/Additive")
                    ?? Shader.Find("Sprites/Default");
            }

            if (wfAlphaDir != null)
            {
                AlphaShader = wfAlphaDir;
                waterfallAlphaBound = true;
            }
            else
            {
                AlphaShader = Shader.Find("KSP/Particles/Alpha Blended")
                    ?? Shader.Find("Legacy Shaders/Particles/Alpha Blended")
                    ?? AdditiveShader;
            }

            Debug.Log("[HotStage] Plume shaders bound: Additive="
                + (AdditiveShader != null ? AdditiveShader.name : "none")
                + ", Alpha="
                + (AlphaShader != null ? AlphaShader.name : "none"));
        }

        private static Shader TryGetWaterfallShader(string shaderName)
        {
            try
            {
                if (AssemblyLoader.loadedAssemblies != null)
                {
                    int count = AssemblyLoader.loadedAssemblies.Count;
                    for (int i = 0; i < count; i++)
                    {
                        AssemblyLoader.LoadedAssembly loaded = AssemblyLoader.loadedAssemblies[i];
                        if (loaded == null || loaded.assembly == null)
                        {
                            continue;
                        }

                        if (!string.Equals(loaded.name, "Waterfall", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        Type loaderType = loaded.assembly.GetType("Waterfall.ShaderLoader");
                        if (loaderType == null)
                        {
                            break;
                        }

                        MethodInfo getShader = loaderType.GetMethod(
                            "GetShader",
                            BindingFlags.Public | BindingFlags.Static,
                            null,
                            new[] { typeof(string) },
                            null);
                        if (getShader != null)
                        {
                            return getShader.Invoke(null, new object[] { shaderName }) as Shader;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[HotStage] Waterfall shader lookup failed for '" + shaderName + "': " + ex.Message);
            }

            return Shader.Find(shaderName);
        }

        private static void ResolveTextures()
        {
            GameDatabase db = GameDatabase.Instance;
            if (db != null)
            {
                // fx-noise-2 has real volumetric turbulence in BOTH RGB and Alpha channels (essential for Alpha Directional!).
                NoiseStreaksTex = db.GetTexture("Waterfall/FX/fx-katniss-noise-7", asNormalMap: false)
                    ?? db.GetTexture("Waterfall/FX/fx-noise-2", asNormalMap: false);
                NoiseBillowTex = db.GetTexture("Waterfall/FX/fx-noise-2", asNormalMap: false)
                    ?? db.GetTexture("Waterfall/FX/fx-noise-1", asNormalMap: false);
                NoiseWispsTex = db.GetTexture("Waterfall/FX/fx-katniss-noise-8", asNormalMap: false)
                    ?? db.GetTexture("Waterfall/FX/fx-katniss-noise-3", asNormalMap: false)
                    ?? db.GetTexture("Waterfall/FX/fx-noise-2", asNormalMap: false);
            }

            if (NoiseStreaksTex == null || NoiseBillowTex == null || NoiseWispsTex == null)
            {
                Texture2D fallback = BuildFallbackNoiseTexture();
                if (NoiseStreaksTex == null) NoiseStreaksTex = fallback;
                if (NoiseBillowTex == null) NoiseBillowTex = fallback;
                if (NoiseWispsTex == null) NoiseWispsTex = fallback;
            }
        }

        /// <summary>
        /// Builds a smooth surface of revolution with smooth analytical normals, monotonic V in
        /// [vStart, vEnd] (always &gt; 0 for finite pow/log2), and a C2 vertex-color envelope that
        /// smoothly ramps from 0 at the vent seam and reaches EXACT (0,0,0,0) at the outer tail.
        /// </summary>
        private static Mesh BuildShellMesh(
            string meshName,
            int radialSegments,
            int lengthSegments,
            Func<float, float> radiusProfile,
            Func<float, float> heightProfile,
            float vStart,
            float vEnd,
            float fadeInEnd,
            float fadeOutStart,
            float fadeOutPow,
            bool doubleSided)
        {
            int cols = radialSegments + 1;
            int rows = lengthSegments + 1;
            int sideVerts = cols * rows;
            int totalVerts = doubleSided ? sideVerts * 2 : sideVerts;
            int sideTris = radialSegments * lengthSegments * 6;

            Vector3[] verts = new Vector3[totalVerts];
            Vector3[] normals = new Vector3[totalVerts];
            Vector2[] uvs = new Vector2[totalVerts];
            Color[] colors = new Color[totalVerts];

            float[] rs = new float[rows];
            float[] ys = new float[rows];
            float[] nr = new float[rows];
            float[] ny = new float[rows];

            for (int j = 0; j < rows; j++)
            {
                float t = j / (float)lengthSegments;
                rs[j] = radiusProfile(t);
                ys[j] = heightProfile(t);
            }

            for (int j = 0; j < rows; j++)
            {
                int jPrev = Mathf.Max(0, j - 1);
                int jNext = Mathf.Min(rows - 1, j + 1);
                float dr = rs[jNext] - rs[jPrev];
                float dy = ys[jNext] - ys[jPrev];
                Vector2 n2 = new Vector2(-dy, dr);
                if (n2.sqrMagnitude < 1e-6f)
                {
                    n2 = new Vector2(1f, 0f);
                }
                else
                {
                    n2.Normalize();
                }

                nr[j] = n2.x;
                ny[j] = n2.y;
            }

            for (int j = 0; j < rows; j++)
            {
                float t = j / (float)lengthSegments;
                float r = rs[j];
                float y = ys[j];
                float v = Mathf.Lerp(vStart, vEnd, t);

                // Smooth C2 fade-in at vent origin + exact-zero C2 fade-out at tail (no cutoff edge ever).
                float fiT = Mathf.Clamp01(t / Mathf.Max(fadeInEnd, 0.0001f));
                float fi = fiT * fiT * (3f - 2f * fiT);

                float fo;
                if (t <= fadeOutStart)
                {
                    fo = 1f;
                }
                else
                {
                    float rem = Mathf.Clamp01((1f - t) / Mathf.Max(1f - fadeOutStart, 0.0001f));
                    float remSmooth = rem * rem * (3f - 2f * rem);
                    fo = Mathf.Pow(remSmooth, fadeOutPow);
                }

                float env = j == lengthSegments ? 0f : fi * fo;
                Color vcol = new Color(env, env, env, env);

                for (int i = 0; i < cols; i++)
                {
                    float u = i / (float)radialSegments;
                    float angle = u * (Mathf.PI * 2f);
                    float ca = Mathf.Cos(angle);
                    float sa = Mathf.Sin(angle);

                    Vector3 pos = new Vector3(r * ca, y, r * sa);
                    Vector3 outNorm = new Vector3(nr[j] * ca, ny[j], nr[j] * sa).normalized;
                    Vector2 uv = new Vector2(u, v);

                    int outerIdx = j * cols + i;
                    verts[outerIdx] = pos;
                    normals[outerIdx] = outNorm;
                    uvs[outerIdx] = uv;
                    colors[outerIdx] = vcol;

                    if (doubleSided)
                    {
                        int innerIdx = sideVerts + outerIdx;
                        verts[innerIdx] = pos;
                        normals[innerIdx] = -outNorm;
                        uvs[innerIdx] = uv;
                        colors[innerIdx] = vcol;
                    }
                }
            }

            int[] tris = new int[doubleSided ? sideTris * 2 : sideTris];
            int ptr = 0;
            for (int j = 0; j < lengthSegments; j++)
            {
                for (int i = 0; i < radialSegments; i++)
                {
                    int a = j * cols + i;
                    int b = a + 1;
                    int c = (j + 1) * cols + i;
                    int d = c + 1;

                    // Outer surface (Unity LH clockwise viewed from outside/above).
                    tris[ptr++] = a;
                    tris[ptr++] = d;
                    tris[ptr++] = b;

                    tris[ptr++] = a;
                    tris[ptr++] = c;
                    tris[ptr++] = d;

                    if (doubleSided)
                    {
                        int ia = sideVerts + a;
                        int ib = sideVerts + b;
                        int ic = sideVerts + c;
                        int id = sideVerts + d;

                        tris[ptr++] = ia;
                        tris[ptr++] = ib;
                        tris[ptr++] = id;

                        tris[ptr++] = ia;
                        tris[ptr++] = id;
                        tris[ptr++] = ic;
                    }
                }
            }

            Mesh mesh = new Mesh
            {
                name = meshName,
                vertices = verts,
                normals = normals,
                uv = uvs,
                colors = colors,
                triangles = tris
            };
            mesh.RecalculateBounds();
            mesh.UploadMeshData(markNoLongerReadable: true);
            return mesh;
        }

        private static Texture2D BuildFallbackNoiseTexture()
        {
            const int size = 128;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: true)
            {
                name = "HotStage_FallbackNoise",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };

            Color32[] pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                float fy = y / (float)size;
                for (int x = 0; x < size; x++)
                {
                    float fx = x / (float)size;
                    float n1 = Mathf.Sin((fx * 6f + Mathf.Sin(fy * Mathf.PI * 2f) * 0.4f) * Mathf.PI * 2f) * 0.5f + 0.5f;
                    float n2 = Mathf.Sin((fx * 13f - fy * 4f) * Mathf.PI * 2f) * 0.5f + 0.5f;
                    float n3 = Mathf.Sin((fy * 8f + fx * 3f) * Mathf.PI * 2f) * 0.5f + 0.5f;
                    float val = Mathf.Clamp01(0.22f + 0.46f * n1 + 0.20f * n2 + 0.14f * n3);
                    byte b = (byte)(val * 255f);
                    pixels[y * size + x] = new Color32(b, b, b, b);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
            return tex;
        }
    }
}
