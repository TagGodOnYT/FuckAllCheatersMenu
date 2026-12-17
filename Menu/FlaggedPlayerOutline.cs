using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;

namespace FuckAllCheatersMenu
{
    // Local GPU skinned-mesh outline. No CPU silhouette extraction.
    internal sealed class FlaggedPlayerOutline : IDisposable
    {
        private const int MaxVertices = 24000;
        private const int MaxSubmeshes = 8;
        private const int StencilBit = 128;
        private static readonly FieldInfo? MainSkin = typeof(VRRig).GetField("mainSkin",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        private readonly SkinnedMeshRenderer _source;
        private readonly Mesh _sourceMesh;
        private readonly GameObject _root;
        private readonly Transform _rim;
        private readonly Transform _glow;
        private readonly Vector3 _meshCenter;

        internal sealed class Materials : IDisposable
        {
            internal readonly Material Mask;
            internal readonly Material Glow;
            internal readonly Material Rim;

            internal Materials(Material mask, Material glow, Material rim)
            {
                Mask = mask;
                Glow = glow;
                Rim = rim;
            }

            public void Dispose()
            {
                UnityEngine.Object.Destroy(Mask);
                UnityEngine.Object.Destroy(Glow);
                UnityEngine.Object.Destroy(Rim);
            }
        }

        private FlaggedPlayerOutline(SkinnedMeshRenderer source, Materials materials)
        {
            _source = source;
            _sourceMesh = source.sharedMesh;
            _meshCenter = _sourceMesh.bounds.center;
            _root = new GameObject("FACM flagged mesh outline");
            _root.SetActive(false);
            _root.transform.SetParent(source.transform.parent, false);
            CreateSkinnedCopy("Stencil Mask", materials.Mask);
            _glow = CreateSkinnedCopy("Soft Red Glow", materials.Glow).transform;
            _rim = CreateSkinnedCopy("Red Outline", materials.Rim).transform;
        }

        public static Materials? CreateMaterials()
        {
            // UI/Default has configurable stencil and ColorMask in the player build.
            // No Unity Editor or external compiled shader bundle required.
            Shader shader = Shader.Find("UI/Default");
            if (shader == null || !shader.isSupported ||
                !shader.HasProperty("_Stencil") || !shader.HasProperty("_StencilComp") ||
                !shader.HasProperty("_StencilOp") || !shader.HasProperty("_ColorMask"))
            {
                return null;
            }

            Material? mask = null;
            Material? glow = null;
            Material? rim = null;
            try
            {
                mask = MakeMaterial(shader, "FACM silhouette stencil", Color.white, 4890,
                    CompareFunction.Always, StencilOp.Replace, 0);
                glow = MakeMaterial(shader, "FACM soft red halo", new Color32(255, 24, 45, 74), 4891,
                    CompareFunction.NotEqual, StencilOp.Keep, 15);
                rim = MakeMaterial(shader, "FACM red mesh outline", new Color32(255, 34, 48, 245), 4892,
                    CompareFunction.NotEqual, StencilOp.Keep, 15);
                return new Materials(mask, glow, rim);
            }
            catch (Exception)
            {
                if (mask != null) UnityEngine.Object.Destroy(mask);
                if (glow != null) UnityEngine.Object.Destroy(glow);
                if (rim != null) UnityEngine.Object.Destroy(rim);
                return null;
            }
        }

        private static Material MakeMaterial(Shader shader, string name, Color color, int queue,
            CompareFunction compare, StencilOp operation, int colorMask)
        {
            var material = new Material(shader)
            {
                name = name,
                renderQueue = queue
            };
            material.SetTexture("_MainTex", Texture2D.whiteTexture);
            material.SetColor("_Color", color);
            material.SetInt("_Stencil", StencilBit);
            material.SetInt("_StencilComp", (int)compare);
            material.SetInt("_StencilOp", (int)operation);
            material.SetInt("_StencilReadMask", StencilBit);
            material.SetInt("_StencilWriteMask", operation == StencilOp.Replace ? StencilBit : 0);
            material.SetInt("_ColorMask", colorMask);
            material.SetInt("unity_GUIZTestMode", (int)CompareFunction.Always);
            material.DisableKeyword("UNITY_UI_ALPHACLIP");
            return material;
        }

        public static FlaggedPlayerOutline? TryCreate(VRRig rig, Materials materials)
        {
            try
            {
                SkinnedMeshRenderer? source = MainSkin?.GetValue(rig) as SkinnedMeshRenderer;
                if (source == null || source.sharedMesh == null || !source.enabled)
                {
                    source = null;
                    float largest = 0f;
                    foreach (var candidate in rig.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                    {
                        if (candidate == null || !candidate.enabled || candidate.sharedMesh == null)
                        {
                            continue;
                        }
                        float area = candidate.bounds.size.sqrMagnitude;
                        if (area > largest)
                        {
                            largest = area;
                            source = candidate;
                        }
                    }
                }

                if (source == null || source.sharedMesh == null ||
                    source.sharedMesh.vertexCount < 3 || source.sharedMesh.vertexCount > MaxVertices ||
                    source.sharedMesh.subMeshCount < 1 || source.sharedMesh.subMeshCount > MaxSubmeshes)
                {
                    return null;
                }
                return new FlaggedPlayerOutline(source, materials);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private SkinnedMeshRenderer CreateSkinnedCopy(string name, Material material)
        {
            var copy = new GameObject(name, typeof(SkinnedMeshRenderer));
            copy.transform.SetParent(_root.transform, false);
            var renderer = copy.GetComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = _sourceMesh;
            renderer.rootBone = _source.rootBone;
            renderer.bones = _source.bones;
            renderer.quality = _source.quality;
            renderer.localBounds = _source.localBounds;
            renderer.updateWhenOffscreen = true;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.allowOcclusionWhenDynamic = false;

            var materials = new Material[_sourceMesh.subMeshCount];
            for (int i = 0; i < materials.Length; i++)
            {
                materials[i] = material;
            }
            renderer.sharedMaterials = materials;
            return renderer;
        }

        public void Tick(Camera camera)
        {
            if (_source == null || !_source.enabled ||
                !_source.gameObject.activeInHierarchy || _source.sharedMesh != _sourceMesh)
            {
                if (_root != null && _root.activeSelf)
                {
                    _root.SetActive(false);
                }
                return;
            }

            Transform source = _source.transform;
            Transform target = _root.transform;
            if (target.parent != source.parent)
            {
                target.SetParent(source.parent, false);
            }
            target.localPosition = source.localPosition;
            target.localRotation = source.localRotation;
            target.localScale = source.localScale;

            float distance = Vector3.Distance(camera.transform.position, source.position);
            float scale = Mathf.Clamp(1.035f + distance * 0.0015f, 1.045f, 1.11f);
            Expand(_rim, scale);
            Expand(_glow, scale + 0.028f);
            if (!_root.activeSelf)
            {
                _root.SetActive(true);
            }
        }

        private void Expand(Transform mesh, float scale)
        {
            // Grow the outline around the actual mesh bounds, not the rig pivot.
            mesh.localScale = Vector3.one * scale;
            mesh.localPosition = _meshCenter * (1f - scale);
        }

        public void Dispose()
        {
            if (_root != null)
            {
                _root.SetActive(false);
                UnityEngine.Object.Destroy(_root);
            }
            // Never destroy the game's shared avatar mesh or bones.
        }
    }
}
