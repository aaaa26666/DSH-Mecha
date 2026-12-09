using System.Collections.Generic;
using UnityEngine;
using DSH.Simulation;

namespace DSH.Presentation
{
    /// <summary>
    /// 独立飞行弹丸与射击特效管理器（纯表现层，只读 SimWorld.Projectiles 与事件 —— 严守 C1/C4）。
    ///
    /// 立花响主射（hibiki_main · 音击波）视觉构成：
    ///   1. 拳锋击发爆闪（Muzzle Burst）：在 LinkPoint_Hand_R 迸发亮白金星核 + 双层急速扩散金色气浪环；
    ///   2. 飞行中音击波弹体：前缘白金高亮环 + 外层暖金能量环 + 后拖锥形冲击气流，按逻辑帧亚帧插值并随飞行略微扩宽；
    ///   3. 命中 / 格挡 / 射程消散爆裂：橙金双环爆散 / 青白护盾波纹 / 金色扩环淡出。
    /// </summary>
    [AddComponentMenu("DSH/Projectile VFX Manager")]
    public sealed class ProjectileVfxManager : MonoBehaviour
    {
        private sealed class ActiveVisual
        {
            public GameObject Root;
            public Transform OuterRing;
            public Transform InnerRing;
            public Transform WaveCone;
            public Renderer OuterRenderer;
            public Renderer InnerRenderer;
            public Renderer ConeRenderer;
            public float SpinAngle;
            public bool IsHibikiSonic;
        }

        private sealed class BurstEffect
        {
            public GameObject Root;
            public Transform RingA;
            public Transform RingB;
            public Transform Core;
            public Renderer RingARenderer;
            public Renderer RingBRenderer;
            public Renderer CoreRenderer;
            public float Elapsed;
            public float Duration;
            public float StartScale;
            public float EndScale;
            public Color PrimaryColor;
            public Color CoreColor;
        }

        private SimulationDriver _driver;
        private Mesh _torusMesh;
        private Mesh _coneMesh;
        private Mesh _sphereMesh;
        private Material _vfxMaterial;
        private MaterialPropertyBlock _mpb;

        private readonly Dictionary<int, ActiveVisual> _activeVisuals = new Dictionary<int, ActiveVisual>();
        private readonly List<int> _staleIds = new List<int>();
        private readonly List<BurstEffect> _bursts = new List<BurstEffect>();
        private readonly Dictionary<int, Transform> _muzzleCache = new Dictionary<int, Transform>();

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        private void Awake()
        {
            _driver = GetComponent<SimulationDriver>();
            _mpb = new MaterialPropertyBlock();
            _torusMesh = BuildTorusMesh(majorRadius: 0.5f, minorRadius: 0.055f, radialSegments: 28, tubularSegments: 10);
            _coneMesh = BuildWaveConeMesh(frontRadius: 0.48f, rearRadius: 0.16f, length: 0.65f, segments: 24);
            _sphereMesh = BuildBuiltinSphereMesh();
            _vfxMaterial = CreateTransparentAdditiveMaterial();
        }

        private void OnEnable()
        {
            if (_driver == null) _driver = GetComponent<SimulationDriver>();
            if (_driver != null) _driver.OnProjectileEvent += HandleProjectileEvent;
        }

        private void OnDisable()
        {
            if (_driver != null) _driver.OnProjectileEvent -= HandleProjectileEvent;
        }

        private void OnDestroy()
        {
            foreach (ActiveVisual v in _activeVisuals.Values)
            {
                if (v.Root != null) Destroy(v.Root);
            }
            _activeVisuals.Clear();

            for (int i = 0; i < _bursts.Count; i++)
            {
                if (_bursts[i].Root != null) Destroy(_bursts[i].Root);
            }
            _bursts.Clear();

            if (_torusMesh != null) Destroy(_torusMesh);
            if (_coneMesh != null) Destroy(_coneMesh);
            if (_vfxMaterial != null) Destroy(_vfxMaterial);
        }

        private void HandleProjectileEvent(ProjectileEvent ev)
        {
            bool sonic = ev.MoveId == "hibiki_main";
            Vector3 worldPos = SimulationDriver.ToUnity(ev.Position);
            Vector3 worldDir = SimulationDriver.ToUnity(ev.Direction);
            if (worldDir.sqrMagnitude < 1e-6f) worldDir = Vector3.forward;
            Quaternion rot = Quaternion.LookRotation(worldDir.normalized, Vector3.up);

            switch (ev.Kind)
            {
                case ProjectileEventKind.Spawned:
                    Vector3 muzzlePos = ResolveMuzzleWorldPosition(ev.OwnerIndex, worldPos);
                    SpawnBurst(
                        muzzlePos, rot,
                        duration: 0.17f, startScale: 0.24f, endScale: sonic ? 1.15f : 0.75f,
                        primaryColor: sonic ? new Color(1.0f, 0.78f, 0.16f, 0.95f) : new Color(0.95f, 0.50f, 0.90f, 0.85f),
                        coreColor: new Color(1.0f, 0.98f, 0.80f, 1.0f));
                    break;

                case ProjectileEventKind.Hit:
                    SpawnBurst(
                        worldPos, rot,
                        duration: 0.22f, startScale: 0.35f, endScale: sonic ? 1.85f : 1.30f,
                        primaryColor: new Color(1.0f, 0.62f, 0.10f, 1.0f),
                        coreColor: new Color(1.0f, 0.96f, 0.65f, 1.0f));
                    break;

                case ProjectileEventKind.Blocked:
                    SpawnBurst(
                        worldPos, rot,
                        duration: 0.18f, startScale: 0.35f, endScale: 1.45f,
                        primaryColor: new Color(0.45f, 0.92f, 1.0f, 0.95f),
                        coreColor: new Color(0.88f, 0.98f, 1.0f, 1.0f));
                    break;

                case ProjectileEventKind.Expired:
                    SpawnBurst(
                        worldPos, rot,
                        duration: 0.16f, startScale: 0.85f, endScale: 1.40f,
                        primaryColor: sonic ? new Color(1.0f, 0.72f, 0.18f, 0.65f) : new Color(0.85f, 0.55f, 0.90f, 0.55f),
                        coreColor: new Color(1.0f, 0.90f, 0.50f, 0.40f));
                    break;
            }
        }

        private void LateUpdate()
        {
            if (_driver == null || !_driver.Ready) return;
            SyncActiveProjectiles();
            UpdateBursts(Time.deltaTime);
        }

        private void SyncActiveProjectiles()
        {
            IReadOnlyList<ProjectileSim> list = _driver.World.Projectiles;
            float alpha = _driver.Running ? _driver.Clock.Alpha : 1f;
            float dt = Time.deltaTime;

            var aliveIds = new HashSet<int>();
            for (int i = 0; i < list.Count; i++)
            {
                ProjectileSim proj = list[i];
                if (!proj.Active) continue;
                aliveIds.Add(proj.Id);

                if (!_activeVisuals.TryGetValue(proj.Id, out ActiveVisual vis))
                {
                    vis = CreateProjectileVisual(proj);
                    _activeVisuals[proj.Id] = vis;
                }

                Vec3 interp = Vec3.Lerp(proj.PreviousPosition, proj.Position, alpha);
                Vector3 pos = SimulationDriver.ToUnity(interp);
                Vector3 dir = SimulationDriver.ToUnity(proj.Direction);
                if (dir.sqrMagnitude < 1e-6f) dir = Vector3.forward;

                vis.Root.transform.position = pos;
                vis.Root.transform.rotation = Quaternion.LookRotation(dir.normalized, Vector3.up);

                // 音击波随飞行距离略微扩张（0.55 → 1.05 倍判定直径），并高速自旋增强能量流动感
                float radiusScale = Mathf.Lerp(0.65f, 1.12f, proj.Progress) * Mathf.Max(0.45f, proj.Row.HitboxRadius * 1.45f);
                vis.SpinAngle = (vis.SpinAngle + 540f * dt) % 360f;

                vis.OuterRing.localScale = new Vector3(radiusScale, radiusScale, radiusScale * 0.9f);
                vis.OuterRing.localRotation = Quaternion.Euler(0f, 0f, vis.SpinAngle);

                vis.InnerRing.localPosition = new Vector3(0f, 0f, 0.14f);
                vis.InnerRing.localScale = new Vector3(radiusScale * 0.68f, radiusScale * 0.68f, radiusScale * 0.65f);
                vis.InnerRing.localRotation = Quaternion.Euler(0f, 0f, -vis.SpinAngle * 1.3f);

                vis.WaveCone.localPosition = new Vector3(0f, 0f, -0.05f);
                vis.WaveCone.localScale = new Vector3(radiusScale * 0.92f, radiusScale * 0.92f, Mathf.Lerp(0.85f, 1.35f, proj.Progress));

                float fadeOut = proj.Progress > 0.82f ? Mathf.InverseLerp(1f, 0.82f, proj.Progress) : 1f;
                if (vis.IsHibikiSonic)
                {
                    SetColor(vis.OuterRenderer, new Color(1.0f, 0.72f, 0.12f, 0.92f * fadeOut));
                    SetColor(vis.InnerRenderer, new Color(1.0f, 0.97f, 0.72f, 0.98f * fadeOut));
                    SetColor(vis.ConeRenderer, new Color(1.0f, 0.58f, 0.08f, 0.36f * fadeOut));
                }
                else
                {
                    SetColor(vis.OuterRenderer, new Color(1.0f, 0.48f, 0.88f, 0.90f * fadeOut));
                    SetColor(vis.InnerRenderer, new Color(1.0f, 0.94f, 0.80f, 0.95f * fadeOut));
                    SetColor(vis.ConeRenderer, new Color(0.95f, 0.42f, 0.85f, 0.32f * fadeOut));
                }
            }

            _staleIds.Clear();
            foreach (int id in _activeVisuals.Keys)
            {
                if (!aliveIds.Contains(id)) _staleIds.Add(id);
            }
            for (int i = 0; i < _staleIds.Count; i++)
            {
                int id = _staleIds[i];
                if (_activeVisuals[id].Root != null) Destroy(_activeVisuals[id].Root);
                _activeVisuals.Remove(id);
            }
        }

        private ActiveVisual CreateProjectileVisual(ProjectileSim proj)
        {
            var root = new GameObject("Proj_" + proj.Row.Id + "_" + proj.Id);
            var outer = CreateMeshChild(root.transform, "SonicRing_Outer", _torusMesh, out Renderer outerR);
            var inner = CreateMeshChild(root.transform, "SonicRing_Core", _torusMesh, out Renderer innerR);
            var cone = CreateMeshChild(root.transform, "SonicWave_Trail", _coneMesh, out Renderer coneR);

            return new ActiveVisual
            {
                Root = root,
                OuterRing = outer,
                InnerRing = inner,
                WaveCone = cone,
                OuterRenderer = outerR,
                InnerRenderer = innerR,
                ConeRenderer = coneR,
                IsHibikiSonic = proj.Row.Id == "hibiki_main",
            };
        }

        private void SpawnBurst(
            Vector3 worldPos,
            Quaternion rot,
            float duration,
            float startScale,
            float endScale,
            Color primaryColor,
            Color coreColor)
        {
            var root = new GameObject("ProjBurst");
            root.transform.SetPositionAndRotation(worldPos, rot);

            Transform ringA = CreateMeshChild(root.transform, "RingA", _torusMesh, out Renderer rA);
            Transform ringB = CreateMeshChild(root.transform, "RingB", _torusMesh, out Renderer rB);
            Transform core = CreateMeshChild(root.transform, "Core", _sphereMesh, out Renderer rC);
            ringB.localRotation = Quaternion.Euler(0f, 0f, 45f);

            _bursts.Add(new BurstEffect
            {
                Root = root,
                RingA = ringA,
                RingB = ringB,
                Core = core,
                RingARenderer = rA,
                RingBRenderer = rB,
                CoreRenderer = rC,
                Elapsed = 0f,
                Duration = duration,
                StartScale = startScale,
                EndScale = endScale,
                PrimaryColor = primaryColor,
                CoreColor = coreColor,
            });
        }

        private void UpdateBursts(float dt)
        {
            for (int i = _bursts.Count - 1; i >= 0; i--)
            {
                BurstEffect b = _bursts[i];
                b.Elapsed += dt;
                float u = Mathf.Clamp01(b.Elapsed / Mathf.Max(0.01f, b.Duration));
                if (u >= 1f)
                {
                    if (b.Root != null) Destroy(b.Root);
                    _bursts.RemoveAt(i);
                    continue;
                }

                float easeOut = 1f - (1f - u) * (1f - u);
                float alpha = 1f - u;

                float sA = Mathf.Lerp(b.StartScale, b.EndScale, easeOut);
                b.RingA.localScale = new Vector3(sA, sA, sA * 0.7f);
                SetColor(b.RingARenderer, new Color(b.PrimaryColor.r, b.PrimaryColor.g, b.PrimaryColor.b, b.PrimaryColor.a * alpha));

                float sB = Mathf.Lerp(b.StartScale * 0.7f, b.EndScale * 1.32f, easeOut);
                b.RingB.localPosition = new Vector3(0f, 0f, 0.12f * easeOut);
                b.RingB.localScale = new Vector3(sB, sB, sB * 0.55f);
                SetColor(b.RingBRenderer, new Color(b.CoreColor.r, b.CoreColor.g, b.CoreColor.b, b.CoreColor.a * alpha * 0.75f));

                float coreS = Mathf.Lerp(b.StartScale * 0.95f, 0.02f, u);
                b.Core.localScale = Vector3.one * coreS;
                SetColor(b.CoreRenderer, new Color(b.CoreColor.r, b.CoreColor.g, b.CoreColor.b, b.CoreColor.a * alpha));
            }
        }

        private Vector3 ResolveMuzzleWorldPosition(int ownerIndex, Vector3 fallback)
        {
            if (!_muzzleCache.TryGetValue(ownerIndex, out Transform muzzle) || muzzle == null)
            {
                muzzle = null;
                FighterSim targetSim = _driver.FighterAt(ownerIndex);
                FighterView[] views = FindObjectsByType<FighterView>(FindObjectsSortMode.None);
                for (int i = 0; i < views.Length; i++)
                {
                    if (views[i].Sim != targetSim) continue;
                    Transform[] children = views[i].GetComponentsInChildren<Transform>(true);
                    for (int c = 0; c < children.Length; c++)
                    {
                        if (children[c].name == "LinkPoint_Hand_R")
                        {
                            muzzle = children[c];
                            break;
                        }
                    }
                    break;
                }
                _muzzleCache[ownerIndex] = muzzle;
            }
            return muzzle != null ? muzzle.position : fallback;
        }

        private Transform CreateMeshChild(Transform parent, string name, Mesh mesh, out Renderer rend)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _vfxMaterial;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            rend = mr;
            return go.transform;
        }

        private void SetColor(Renderer rend, Color color)
        {
            if (rend == null) return;
            _mpb.Clear();
            _mpb.SetColor(BaseColorId, color);
            _mpb.SetColor(ColorId, color);
            rend.SetPropertyBlock(_mpb);
        }

        private static Material CreateTransparentAdditiveMaterial()
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            if (shader == null) shader = Shader.Find("Unlit/Color");
            if (shader == null) return null;

            var mat = new Material(shader);
            mat.SetFloat("_Surface", 1f); // Transparent
            mat.SetFloat("_Blend", 2f);   // Additive
            mat.SetFloat("_Cull", 0f);    // Off (double-sided)
            mat.SetFloat("_ZWrite", 0f);
            mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            return mat;
        }

        private static Mesh BuildBuiltinSphereMesh()
        {
            var tmp = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Mesh mesh = tmp.GetComponent<MeshFilter>().sharedMesh;
            Destroy(tmp);
            return mesh;
        }

        /// <summary>生成朝向 +Z 的平滑 3D 圆环面（音击波主环）。</summary>
        private static Mesh BuildTorusMesh(float majorRadius, float minorRadius, int radialSegments, int tubularSegments)
        {
            int vertCount = (radialSegments + 1) * (tubularSegments + 1);
            var verts = new Vector3[vertCount];
            var norms = new Vector3[vertCount];
            var tris = new int[radialSegments * tubularSegments * 6];

            int v = 0;
            for (int r = 0; r <= radialSegments; r++)
            {
                float u = (float)r / radialSegments * Mathf.PI * 2f;
                float cu = Mathf.Cos(u);
                float su = Mathf.Sin(u);
                for (int t = 0; t <= tubularSegments; t++)
                {
                    float w = (float)t / tubularSegments * Mathf.PI * 2f;
                    float cw = Mathf.Cos(w);
                    float sw = Mathf.Sin(w);
                    float ringR = majorRadius + minorRadius * cw;
                    verts[v] = new Vector3(ringR * cu, ringR * su, minorRadius * sw);
                    norms[v] = new Vector3(cw * cu, cw * su, sw).normalized;
                    v++;
                }
            }

            int idx = 0;
            int stride = tubularSegments + 1;
            for (int r = 0; r < radialSegments; r++)
            {
                for (int t = 0; t < tubularSegments; t++)
                {
                    int a = r * stride + t;
                    int b = (r + 1) * stride + t;
                    int c = (r + 1) * stride + t + 1;
                    int d = r * stride + t + 1;
                    tris[idx++] = a; tris[idx++] = b; tris[idx++] = c;
                    tris[idx++] = a; tris[idx++] = c; tris[idx++] = d;
                }
            }

            var mesh = new Mesh { name = "DSH_SonicTorus" };
            mesh.vertices = verts;
            mesh.normals = norms;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>生成朝向 +Z 的开放锥形冲击气流面（拖尾气浪）。</summary>
        private static Mesh BuildWaveConeMesh(float frontRadius, float rearRadius, float length, int segments)
        {
            int vertCount = (segments + 1) * 2;
            var verts = new Vector3[vertCount];
            var tris = new int[segments * 6];

            for (int i = 0; i <= segments; i++)
            {
                float a = (float)i / segments * Mathf.PI * 2f;
                float ca = Mathf.Cos(a);
                float sa = Mathf.Sin(a);
                verts[i * 2] = new Vector3(frontRadius * ca, frontRadius * sa, 0f);
                verts[i * 2 + 1] = new Vector3(rearRadius * ca, rearRadius * sa, -length);
            }

            int idx = 0;
            for (int i = 0; i < segments; i++)
            {
                int f0 = i * 2;
                int r0 = f0 + 1;
                int f1 = f0 + 2;
                int r1 = f0 + 3;
                tris[idx++] = f0; tris[idx++] = f1; tris[idx++] = r1;
                tris[idx++] = f0; tris[idx++] = r1; tris[idx++] = r0;
            }

            var mesh = new Mesh { name = "DSH_SonicWaveCone" };
            mesh.vertices = verts;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
