using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;

namespace ReentrySoot
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class ReentrySootMaterialLoader : MonoBehaviour
    {
        private void Awake()
        {
            DontDestroyOnLoad(gameObject);
            ReentrySootMaterialLibrary.EnsureLoaded();
        }
    }

    internal static class ReentrySootMaterialLibrary
    {
        internal const string ShaderName = "ReentrySoot/MottledSoot";

        private static Shader sootShader;
        private static bool loadAttempted;
        private static bool usesCustomShader;
        private static bool warnedAboutFallback;

        internal static readonly int ColorId = Shader.PropertyToID("_Color");
        internal static readonly int SootAmountId = Shader.PropertyToID("_SootAmount");
        internal static readonly int MaxOpacityId = Shader.PropertyToID("_MaxOpacity");
        internal static readonly int SeedId = Shader.PropertyToID("_Seed");
        internal static readonly int FlowId = Shader.PropertyToID("_Flow");
        internal static readonly int AxisId = Shader.PropertyToID("_Axis");
        internal static readonly int NoiseScaleId = Shader.PropertyToID("_NoiseScale");
        internal static readonly int LightScaleId = Shader.PropertyToID("_LightScale");
        internal static readonly int WindwardId = Shader.PropertyToID("_Windward");

        internal static bool IsReady
        {
            get
            {
                EnsureLoaded();
                return sootShader != null;
            }
        }

        internal static bool UsesCustomShader => usesCustomShader;

        internal static void EnsureLoaded()
        {
            if (loadAttempted)
            {
                return;
            }

            loadAttempted = true;
            LoadBundle();

            if (sootShader == null)
            {
                sootShader = Shader.Find(ShaderName);
            }

            if (sootShader != null && sootShader.name == ShaderName)
            {
                usesCustomShader = true;
                Debug.Log("[ReentrySoot] Using shaped soot shader " + sootShader.name);
                return;
            }

            sootShader = Shader.Find("KSP/Alpha/Translucent")
                ?? Shader.Find("Legacy Shaders/Transparent/Diffuse")
                ?? Shader.Find("Unlit/Transparent");

            usesCustomShader = false;
            if (sootShader == null)
            {
                Debug.LogWarning("[ReentrySoot] Soot visuals disabled: no compatible shader was found.");
                return;
            }

            if (!warnedAboutFallback)
            {
                warnedAboutFallback = true;
                Debug.LogWarning(
                    "[ReentrySoot] Shader bundle was not found; using a simple translucent fallback. " +
                    "Build Source/Unity/ReentrySootShaders (menu ReentrySoot/Build Shader Bundle).");
            }

            Debug.Log("[ReentrySoot] Using fallback shader " + sootShader.name);
        }

        private static void LoadBundle()
        {
            try
            {
                string path = Path.Combine(
                    KSPUtil.ApplicationRootPath,
                    "GameData/ReentrySoot/Shaders/ReentrySoot.bundle");
                if (!File.Exists(path))
                {
                    return;
                }

                AssetBundle bundle = AssetBundle.LoadFromFile(path);
                if (bundle == null)
                {
                    Debug.LogWarning("[ReentrySoot] Failed to load soot shader bundle: " + path);
                    return;
                }

                Shader[] shaders = bundle.LoadAllAssets<Shader>();
                for (int i = 0; i < shaders.Length; i++)
                {
                    Shader shader = shaders[i];
                    if (shader != null && shader.name == ShaderName)
                    {
                        sootShader = shader;
                        break;
                    }
                }

                bundle.Unload(false);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[ReentrySoot] Soot shader bundle load failed: " + ex.Message);
            }
        }

        internal static Material CreateOverlayMaterial()
        {
            EnsureLoaded();
            if (sootShader == null)
            {
                return null;
            }

            Material material = new Material(sootShader)
            {
                name = "ReentrySoot Overlay",
                hideFlags = HideFlags.HideAndDontSave,
                renderQueue = (int)RenderQueue.Transparent + 80
            };

            if (material.HasProperty("_ZWrite"))
            {
                material.SetInt("_ZWrite", 0);
            }

            material.color = new Color(0.05f, 0.048f, 0.045f, 1f);
            return material;
        }
    }

    internal static class ReentrySootAxes
    {
        internal static Vector3 ChooseTankAxis(Bounds bounds)
        {
            Vector3 ext = bounds.extents;
            Vector3 longest = Vector3.up;
            float best = ext.y;
            if (ext.x > best)
            {
                best = ext.x;
                longest = Vector3.right;
            }

            if (ext.z > best)
            {
                longest = Vector3.forward;
            }

            return longest;
        }
    }

    internal sealed class TankSootOverlay : IDisposable
    {
        private const string OverlayPrefix = "RS_SootOverlay_";

        private readonly List<OverlayRenderer> overlays = new List<OverlayRenderer>();
        private readonly MaterialPropertyBlock propertyBlock = new MaterialPropertyBlock();
        private readonly Part part;
        private readonly float seed;

        private float lastSootAmount = -1f;
        private float lastLightScale = -1f;
        private float lastMaxOpacity = -1f;
        private Vector3 lastObjectFlow = new Vector3(float.NaN, 0f, 0f);
        private bool lastVisible;

        private sealed class OverlayRenderer
        {
            internal Renderer Source;
            internal Renderer Overlay;
            internal GameObject GameObject;
            internal ReentrySootOverlayKeeper Keeper;
            internal float CharacteristicExtent;
            internal float NoiseScale = 1.35f;
            internal Vector3 ObjectAxis = Vector3.up;
            internal Vector3 MeshLocalFlow = Vector3.forward;
            internal Vector3 Windward = Vector3.right;
            internal Mesh BakedMesh;
            internal Material Material;
            internal int OverlayIndex;
        }

        [DefaultExecutionOrder(32000)]
        internal sealed class ReentrySootOverlayKeeper : MonoBehaviour
        {
            internal Renderer Overlay;
            internal Material Material;
            internal bool WantsVisible;
            internal readonly MaterialPropertyBlock Block = new MaterialPropertyBlock();

            private void LateUpdate()
            {
                if (Overlay == null)
                {
                    return;
                }

                EnsureMaterials(Overlay, Material);
                Overlay.SetPropertyBlock(Block);
                Overlay.enabled = WantsVisible;
            }
        }

        private TankSootOverlay(Part part)
        {
            this.part = part;
            seed = part != null ? (part.flightID % 10000u) * 0.173f + part.craftID * 0.031f : 0f;
        }

        internal static TankSootOverlay Create(Part part, Vector3 objectFlow)
        {
            if (part == null || !ReentrySootMaterialLibrary.IsReady)
            {
                return null;
            }

            TankSootOverlay controller = new TankSootOverlay(part);
            controller.Build(part, objectFlow);
            if (controller.overlays.Count == 0)
            {
                controller.Dispose();
                return null;
            }

            return controller;
        }

        internal void Update(float sootAmount, float maxOpacity, Vector3 objectFlow, bool visible)
        {
            sootAmount = Mathf.Clamp01(sootAmount);
            maxOpacity = Mathf.Clamp(maxOpacity, 0.05f, 0.98f);
            objectFlow = objectFlow.sqrMagnitude < 1e-6f ? Vector3.forward : objectFlow.normalized;

            float lightScale = EvaluateLightScale();
            bool flowChanged = float.IsNaN(lastObjectFlow.x)
                || (lastObjectFlow - objectFlow).sqrMagnitude > 0.0025f;
            bool parametersChanged = Mathf.Abs(lastSootAmount - sootAmount) > 0.001f
                || Mathf.Abs(lastLightScale - lightScale) > 0.05f
                || Mathf.Abs(lastMaxOpacity - maxOpacity) > 0.005f
                || flowChanged;
            bool visibilityChanged = lastVisible != visible;
            bool wantsSoot = visible && sootAmount > 0.001f;

            if (flowChanged)
            {
                lastObjectFlow = objectFlow;
            }

            if (!parametersChanged && !visibilityChanged)
            {
                SyncSourceVisibility(wantsSoot);
                return;
            }

            lastSootAmount = sootAmount;
            lastLightScale = lightScale;
            lastMaxOpacity = maxOpacity;
            lastVisible = visible;

            // Shader owns irregular vertical clump shapes — only uniforms change here.
            float coverage = Mathf.Pow(sootAmount, 0.8f);
            float brightness = Mathf.Lerp(0.7f, 1f, lightScale);
            float rgb = Mathf.Lerp(0.06f, 0.018f, coverage) * brightness;
            Color color = new Color(rgb, rgb * 0.96f, rgb * 0.92f, 1f);
            float opacity = Mathf.Clamp(maxOpacity * 0.95f, 0.4f, 0.9f);

            for (int i = 0; i < overlays.Count; i++)
            {
                OverlayRenderer pair = overlays[i];
                if (pair.Overlay == null)
                {
                    continue;
                }

                float localSeed = seed + pair.OverlayIndex * 2.137f;
                MaterialPropertyBlock block = pair.Keeper != null ? pair.Keeper.Block : propertyBlock;
                if (flowChanged)
                {
                    ConfigureFlow(pair, objectFlow);
                }

                block.Clear();
                block.SetColor(ReentrySootMaterialLibrary.ColorId, color);
                block.SetFloat(ReentrySootMaterialLibrary.SootAmountId, sootAmount);
                block.SetFloat(ReentrySootMaterialLibrary.MaxOpacityId, opacity);
                block.SetFloat(ReentrySootMaterialLibrary.SeedId, localSeed);
                block.SetVector(ReentrySootMaterialLibrary.FlowId, pair.MeshLocalFlow);
                block.SetVector(ReentrySootMaterialLibrary.WindwardId, pair.Windward);
                block.SetVector(ReentrySootMaterialLibrary.AxisId, pair.ObjectAxis);
                block.SetFloat(ReentrySootMaterialLibrary.NoiseScaleId, pair.NoiseScale);
                block.SetFloat(ReentrySootMaterialLibrary.LightScaleId, lightScale);

                // Fallback translucent shaders only understand _Color alpha.
                if (!ReentrySootMaterialLibrary.UsesCustomShader)
                {
                    color.a = Mathf.Clamp01(sootAmount * opacity * 0.55f);
                    block.SetColor(ReentrySootMaterialLibrary.ColorId, color);
                }

                SyncSkinnedBones(pair);
                ApplyShellInflate(pair);
                EnsureMaterials(pair.Overlay, pair.Material);
                bool show = wantsSoot && IsSourcePresent(pair.Source);
                if (pair.Keeper != null)
                {
                    pair.Keeper.WantsVisible = show;
                }

                pair.Overlay.enabled = show;
                pair.Overlay.SetPropertyBlock(block);
            }
        }

        internal void LateTick()
        {
            for (int i = 0; i < overlays.Count; i++)
            {
                OverlayRenderer pair = overlays[i];
                if (pair.Overlay == null)
                {
                    continue;
                }

                EnsureMaterials(pair.Overlay, pair.Material);
                ExcludeFromHighlighter(part, pair.Overlay);
                bool show = pair.Keeper != null
                    && pair.Keeper.WantsVisible
                    && IsSourcePresent(pair.Source);
                if (show)
                {
                    ApplyShellInflate(pair);
                }

                if (pair.Keeper != null)
                {
                    pair.Overlay.SetPropertyBlock(pair.Keeper.Block);
                    pair.Overlay.enabled = show;
                }
            }
        }

        internal bool HasLostOverlays()
        {
            for (int i = 0; i < overlays.Count; i++)
            {
                if (overlays[i].Overlay == null || overlays[i].GameObject == null)
                {
                    return true;
                }
            }

            return overlays.Count == 0;
        }

        public void Dispose()
        {
            for (int i = 0; i < overlays.Count; i++)
            {
                OverlayRenderer pair = overlays[i];
                if (pair.GameObject != null)
                {
                    UnityEngine.Object.Destroy(pair.GameObject);
                }

                DestroyOwnedAssets(pair);
            }

            overlays.Clear();
        }

        private float EvaluateLightScale()
        {
            Vessel vessel = part != null ? part.vessel : null;
            if (vessel == null || !HighLogic.LoadedSceneIsFlight)
            {
                return 1f;
            }

            return vessel.directSunlight ? 1f : 0.45f;
        }

        private void Build(Part part, Vector3 objectFlow)
        {
            List<Renderer> renderers = part.FindModelComponents<Renderer>();
            List<Renderer> selected = SelectTankRenderers(renderers);
            for (int i = 0; i < selected.Count; i++)
            {
                AddOverlay(selected[i], i, objectFlow);
            }

            lastObjectFlow = objectFlow.sqrMagnitude < 1e-6f ? Vector3.up : objectFlow.normalized;
        }

        private static List<Renderer> SelectTankRenderers(List<Renderer> renderers)
        {
            List<Renderer> valid = new List<Renderer>();
            if (renderers == null)
            {
                return valid;
            }

            for (int i = 0; i < renderers.Count; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null
                    || renderer is ParticleSystemRenderer
                    || renderer is TrailRenderer
                    || renderer is LineRenderer
                    || renderer.gameObject.name.StartsWith(OverlayPrefix, StringComparison.Ordinal)
                    || ShouldSkipRenderer(renderer)
                    || !HasUsableMesh(renderer))
                {
                    continue;
                }

                valid.Add(renderer);
            }

            if (valid.Count == 0)
            {
                return valid;
            }

            List<Renderer> ranked = new List<Renderer>(valid);
            ranked.Sort((a, b) => ScoreRenderer(b).CompareTo(ScoreRenderer(a)));

            List<Renderer> selected = new List<Renderer>();
            float best = ScoreRenderer(ranked[0]);
            // Keep sibling barrel segments (stacked tank rings) — a high floor left
            // only the middle sleeve sooted and looked like a solid black band.
            float floor = Mathf.Max(best * 0.06f, 0.03f);

            for (int i = 0; i < ranked.Count; i++)
            {
                Renderer candidate = ranked[i];
                float score = ScoreRenderer(candidate);
                if (score < floor)
                {
                    break;
                }

                if (IsNestedDuplicate(candidate, selected))
                {
                    continue;
                }

                selected.Add(candidate);
                if (selected.Count >= 12)
                {
                    break;
                }
            }

            if (selected.Count == 0)
            {
                selected.Add(ranked[0]);
            }

            return selected;
        }

        private static bool HasUsableMesh(Renderer renderer)
        {
            MeshFilter filter = renderer.GetComponent<MeshFilter>();
            if (filter != null && filter.sharedMesh != null && filter.sharedMesh.vertexCount > 0)
            {
                return true;
            }

            SkinnedMeshRenderer skinned = renderer as SkinnedMeshRenderer;
            return skinned != null && skinned.sharedMesh != null && skinned.sharedMesh.vertexCount > 0;
        }

        private static bool IsNestedDuplicate(Renderer candidate, List<Renderer> selected)
        {
            Bounds candidateBounds = candidate.bounds;
            float candidateVolume = Mathf.Max(candidateBounds.size.x * candidateBounds.size.y * candidateBounds.size.z, 1e-6f);

            for (int i = 0; i < selected.Count; i++)
            {
                Renderer keep = selected[i];
                if (keep == null)
                {
                    continue;
                }

                if (candidate.transform.IsChildOf(keep.transform) || keep.transform.IsChildOf(candidate.transform))
                {
                    Bounds keepBounds = keep.bounds;
                    float keepVolume = Mathf.Max(keepBounds.size.x * keepBounds.size.y * keepBounds.size.z, 1e-6f);
                    float volumeRatio = candidateVolume / keepVolume;
                    if (volumeRatio > 0.45f && volumeRatio < 2.2f)
                    {
                        return true;
                    }
                }

                if ((candidateBounds.center - keep.bounds.center).sqrMagnitude < 0.05f
                    && (candidateBounds.size - keep.bounds.size).sqrMagnitude < 0.05f)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool ShouldSkipRenderer(Renderer renderer)
        {
            string name = (renderer.name + " " + renderer.gameObject.name).ToLowerInvariant();
            if (name.Contains("exhaust")
                || name.Contains("thrust")
                || name.Contains("nozzle")
                || name.Contains("plume")
                || name.Contains("fx")
                || name.Contains("flame")
                || name.Contains("light")
                || name.Contains("lamp")
                || name.Contains("flag")
                || name.Contains("decal")
                || name.Contains("collider")
                || name.Contains("coll_")
                || name.Contains("icon")
                || name.Contains("ladder")
                || name.Contains("handle")
                || name.Contains("strut")
                || name.Contains("fairing")
                || name.Contains("shroud")
                || name.Contains("gimbal")
                || name.Contains("piston")
                || name.Contains("wheel"))
            {
                return true;
            }

            Vector3 extents = renderer.bounds.extents;
            float[] edges = { extents.x * 2f, extents.y * 2f, extents.z * 2f };
            Array.Sort(edges);
            float thickness = Mathf.Max(edges[0], 0.001f);
            float longest = Mathf.Max(edges[2], 0.001f);
            return thickness < 0.04f && longest / thickness > 14f;
        }

        private static float ScoreRenderer(Renderer renderer)
        {
            Vector3 extents = renderer.bounds.extents;
            float[] edges = { extents.x * 2f, extents.y * 2f, extents.z * 2f };
            Array.Sort(edges);
            float thickness = Mathf.Max(edges[0], 0.001f);
            float mid = Mathf.Max(edges[1], 0.001f);
            float longest = Mathf.Max(edges[2], 0.001f);
            float surface = mid * longest + thickness * longest;

            float score = Mathf.Sqrt(Mathf.Max(surface, 0.001f));
            string name = (renderer.name + " " + renderer.gameObject.name).ToLowerInvariant();
            if (name.Contains("tank")
                || name.Contains("fuel")
                || name.Contains("body")
                || name.Contains("fuselage")
                || name.Contains("cylinder")
                || name.Contains("barrel")
                || name.Contains("hull")
                || name.Contains("booster")
                || name.Contains("srf"))
            {
                score *= 1.8f;
            }

            Material[] materials = renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++)
            {
                Material material = materials[i];
                if (material == null)
                {
                    continue;
                }

                string matName = material.name.ToLowerInvariant();
                if (matName.Contains("tank")
                    || matName.Contains("metal")
                    || matName.Contains("hull")
                    || matName.Contains("paint")
                    || matName.Contains("fuel")
                    || matName.Contains("booster"))
                {
                    score *= 1.35f;
                    break;
                }
            }

            return score;
        }

        private void AddOverlay(Renderer source, int index, Vector3 objectFlow)
        {
            Mesh sourceMesh = null;
            MeshFilter sourceFilter = source.GetComponent<MeshFilter>();
            SkinnedMeshRenderer sourceSkinned = source as SkinnedMeshRenderer;
            if (sourceFilter != null)
            {
                sourceMesh = sourceFilter.sharedMesh;
            }
            else if (sourceSkinned != null)
            {
                sourceMesh = sourceSkinned.sharedMesh;
            }

            if (sourceMesh == null || sourceMesh.subMeshCount == 0)
            {
                return;
            }

            Mesh bakedMesh = UnityEngine.Object.Instantiate(sourceMesh);
            bakedMesh.name = sourceMesh.name + "_RSSoot";
            bakedMesh.hideFlags = HideFlags.HideAndDontSave;

            Material material = ReentrySootMaterialLibrary.CreateOverlayMaterial();
            if (material == null)
            {
                UnityEngine.Object.Destroy(bakedMesh);
                return;
            }

            GameObject overlayObject = new GameObject(OverlayPrefix + source.gameObject.name)
            {
                layer = source.gameObject.layer,
                hideFlags = HideFlags.DontSave
            };
            Transform overlayTransform = overlayObject.transform;
            overlayTransform.SetParent(source.transform, false);
            overlayTransform.localPosition = Vector3.zero;
            overlayTransform.localRotation = Quaternion.identity;
            overlayTransform.localScale = Vector3.one;

            Renderer overlayRenderer;
            float characteristicExtent;
            if (sourceSkinned != null)
            {
                SkinnedMeshRenderer skinned = overlayObject.AddComponent<SkinnedMeshRenderer>();
                skinned.sharedMesh = bakedMesh;
                skinned.bones = sourceSkinned.bones;
                skinned.rootBone = sourceSkinned.rootBone;
                skinned.localBounds = sourceSkinned.localBounds;
                skinned.updateWhenOffscreen = sourceSkinned.updateWhenOffscreen;
                overlayRenderer = skinned;
                characteristicExtent = Mathf.Max(bakedMesh.bounds.extents.magnitude, 0.2f);
            }
            else
            {
                MeshFilter overlayFilter = overlayObject.AddComponent<MeshFilter>();
                overlayFilter.sharedMesh = bakedMesh;
                overlayRenderer = overlayObject.AddComponent<MeshRenderer>();
                characteristicExtent = Mathf.Max(bakedMesh.bounds.extents.magnitude, 0.2f);
            }

            overlayRenderer.shadowCastingMode = ShadowCastingMode.Off;
            overlayRenderer.receiveShadows = false;
            overlayRenderer.lightProbeUsage = LightProbeUsage.Off;
            overlayRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            overlayRenderer.sortingLayerID = source.sortingLayerID;
            overlayRenderer.sortingOrder = source.sortingOrder + 1;

            Material[] materials = new Material[bakedMesh.subMeshCount];
            for (int i = 0; i < materials.Length; i++)
            {
                materials[i] = material;
            }

            overlayRenderer.sharedMaterials = materials;
            overlayRenderer.enabled = false;

            ReentrySootOverlayKeeper keeper = overlayObject.AddComponent<ReentrySootOverlayKeeper>();
            keeper.Overlay = overlayRenderer;
            keeper.Material = material;
            keeper.WantsVisible = false;

            Vector3 axis = ReentrySootAxes.ChooseTankAxis(bakedMesh.bounds);
            // Higher scale → finer vertical streaks on stock tanks like FL-T800.
            // Clump grid density on the unwrapped tank surface.
            float noiseScale = Mathf.Clamp(2.8f / Mathf.Max(characteristicExtent, 0.35f), 0.85f, 3.6f);

            OverlayRenderer pair = new OverlayRenderer
            {
                Source = source,
                Overlay = overlayRenderer,
                GameObject = overlayObject,
                Keeper = keeper,
                CharacteristicExtent = characteristicExtent,
                NoiseScale = noiseScale,
                ObjectAxis = axis,
                BakedMesh = bakedMesh,
                Material = material,
                OverlayIndex = index
            };
            ConfigureFlow(pair, objectFlow);
            overlays.Add(pair);
            ApplyShellInflate(pair);
            ExcludeFromHighlighter(part, overlayRenderer);
        }

        private void ConfigureFlow(OverlayRenderer pair, Vector3 partLocalFlow)
        {
            if (pair == null || pair.Source == null || pair.BakedMesh == null)
            {
                return;
            }

            Vector3 worldFlow = part.transform.TransformDirection(partLocalFlow);
            Vector3 meshFlow = pair.Source.transform.InverseTransformDirection(worldFlow);
            if (meshFlow.sqrMagnitude < 1e-6f)
            {
                meshFlow = Vector3.forward;
            }

            meshFlow.Normalize();
            pair.MeshLocalFlow = meshFlow;

            // The barrel side facing the lateral airflow gets the heavy char.
            Vector3 axisDir = pair.ObjectAxis.sqrMagnitude < 1e-6f
                ? Vector3.up
                : pair.ObjectAxis.normalized;
            Vector3 lateral = meshFlow - axisDir * Vector3.Dot(meshFlow, axisDir);
            if (lateral.sqrMagnitude < 0.0004f)
            {
                // Near-axial flow: pick a deterministic side so every tank on
                // the same stack chars on the same face instead of a full ring.
                lateral = Vector3.ProjectOnPlane(Vector3.right, axisDir);
                if (lateral.sqrMagnitude < 0.01f)
                {
                    lateral = Vector3.ProjectOnPlane(Vector3.forward, axisDir);
                }
            }

            pair.Windward = lateral.normalized;
        }

        private static void ApplyShellInflate(OverlayRenderer pair)
        {
            if (pair.GameObject == null || pair.Source == null)
            {
                return;
            }

            float extent = Mathf.Max(pair.CharacteristicExtent, 0.2f);
            Vector3 center = pair.Source.bounds.center;
            float camDist = 25f;
            Camera cam = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : null;
            if (cam == null)
            {
                cam = Camera.main;
            }

            if (cam != null)
            {
                camDist = Vector3.Distance(cam.transform.position, center);
            }

            float shellMeters = Mathf.Clamp(0.015f + camDist * 0.0004f, 0.015f, 0.18f);
            float inflate = Mathf.Clamp(1f + shellMeters / extent, 1.01f, 1.08f);
            pair.GameObject.transform.localScale = Vector3.one * inflate;
        }

        private void SyncSourceVisibility(bool wantsSoot)
        {
            for (int i = 0; i < overlays.Count; i++)
            {
                OverlayRenderer pair = overlays[i];
                if (pair.Overlay == null)
                {
                    continue;
                }

                SyncSkinnedBones(pair);
                if (wantsSoot)
                {
                    ApplyShellInflate(pair);
                }

                EnsureMaterials(pair.Overlay, pair.Material);
                bool show = wantsSoot && IsSourcePresent(pair.Source);
                if (pair.Keeper != null)
                {
                    pair.Keeper.WantsVisible = show;
                }

                pair.Overlay.enabled = show;
                if (pair.Keeper != null)
                {
                    pair.Overlay.SetPropertyBlock(pair.Keeper.Block);
                }
            }
        }

        private static bool IsSourcePresent(Renderer source)
        {
            return source != null
                && source.gameObject != null
                && source.gameObject.activeInHierarchy;
        }

        private static void EnsureMaterials(Renderer overlay, Material material)
        {
            if (overlay == null || material == null)
            {
                return;
            }

            Material[] materials = overlay.sharedMaterials;
            bool needsRepair = materials == null || materials.Length == 0;
            if (!needsRepair)
            {
                for (int i = 0; i < materials.Length; i++)
                {
                    if (materials[i] == null || !ReferenceEquals(materials[i], material))
                    {
                        needsRepair = true;
                        break;
                    }
                }
            }

            if (!needsRepair)
            {
                return;
            }

            int count = 1;
            MeshFilter filter = overlay.GetComponent<MeshFilter>();
            if (filter != null && filter.sharedMesh != null)
            {
                count = Mathf.Max(1, filter.sharedMesh.subMeshCount);
            }
            else if (overlay is SkinnedMeshRenderer skinned && skinned.sharedMesh != null)
            {
                count = Mathf.Max(1, skinned.sharedMesh.subMeshCount);
            }

            Material[] restored = new Material[count];
            for (int i = 0; i < count; i++)
            {
                restored[i] = material;
            }

            overlay.sharedMaterials = restored;
        }

        private static void DestroyOwnedAssets(OverlayRenderer pair)
        {
            if (pair.Material != null)
            {
                UnityEngine.Object.Destroy(pair.Material);
                pair.Material = null;
            }

            if (pair.BakedMesh != null)
            {
                UnityEngine.Object.Destroy(pair.BakedMesh);
                pair.BakedMesh = null;
            }
        }

        private static void ExcludeFromHighlighter(Part part, Renderer renderer)
        {
            if (part == null || renderer == null)
            {
                return;
            }

            try
            {
                Component[] components = part.GetComponentsInChildren<Component>(true);
                for (int i = 0; i < components.Length; i++)
                {
                    Component component = components[i];
                    if (component == null)
                    {
                        continue;
                    }

                    Type type = component.GetType();
                    string fullName = type.FullName ?? type.Name;
                    if (fullName.IndexOf("Highlighter", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        continue;
                    }

                    if (TryInvokeRemoveRenderers(component, type, renderer))
                    {
                        continue;
                    }

                    TryInvokeRemoveRenderer(component, type, renderer);
                }
            }
            catch
            {
                // HighlightingSystem API varies slightly; LateTick material repair is the fallback.
            }
        }

        private static bool TryInvokeRemoveRenderers(Component component, Type type, Renderer renderer)
        {
            MethodInfo method = type.GetMethod(
                "RemoveRenderers",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (method == null)
            {
                return false;
            }

            ParameterInfo[] parameters = method.GetParameters();
            if (parameters.Length == 1)
            {
                object list = Activator.CreateInstance(typeof(List<>).MakeGenericType(typeof(Renderer)));
                typeof(List<Renderer>).GetMethod("Add")?.Invoke(list, new object[] { renderer });
                try
                {
                    method.Invoke(component, new[] { list });
                    return true;
                }
                catch
                {
                    try
                    {
                        method.Invoke(component, new object[] { new Renderer[] { renderer } });
                        return true;
                    }
                    catch
                    {
                        return false;
                    }
                }
            }

            if (parameters.Length == 2
                && parameters[0].ParameterType.IsAssignableFrom(typeof(Renderer[])))
            {
                method.Invoke(component, new object[] { new[] { renderer }, true });
                return true;
            }

            return false;
        }

        private static bool TryInvokeRemoveRenderer(Component component, Type type, Renderer renderer)
        {
            MethodInfo method = type.GetMethod(
                "RemoveRenderer",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(Renderer) },
                null);
            if (method == null)
            {
                return false;
            }

            method.Invoke(component, new object[] { renderer });
            return true;
        }

        private static void SyncSkinnedBones(OverlayRenderer pair)
        {
            SkinnedMeshRenderer sourceSkinned = pair.Source as SkinnedMeshRenderer;
            SkinnedMeshRenderer overlaySkinned = pair.Overlay as SkinnedMeshRenderer;
            if (sourceSkinned == null || overlaySkinned == null)
            {
                return;
            }

            overlaySkinned.bones = sourceSkinned.bones;
            overlaySkinned.rootBone = sourceSkinned.rootBone;
            overlaySkinned.localBounds = sourceSkinned.localBounds;
        }
    }
}
