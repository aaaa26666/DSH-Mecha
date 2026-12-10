using System.Collections.Generic;
using UnityEngine;
using DSH.Simulation;

namespace DSH.Presentation
{
    /// <summary>
    /// 空格升空推进喷口特效（纯表现层，只读 FighterSim，遵守 C1）：
    ///   - 挂点：背后双主喷口（LinkPoint_Thruster_L / R）+ 双脚底辅喷口（LeftFoot / RightFoot）；
    ///   - 材质：URP Unlit Additive，白金内核 + 炽金外焰 + 起跳音击气浪环 + 下坠能量火花；
    ///   - 节奏：
    ///       1) 起跳 / 空中二段蹬踏瞬间：脚底生成扩散金色气浪环，四喷口瞬间点火拉长 1.65x；
    ///       2) 长按持续升空：四喷口稳定巡航并高频呼吸脉动 + 间歇吐出金色火花；
    ///       3) 松手转 Fall 或气槽过热：~0.08s 平滑收束熄火，直观反馈推进停止。
    /// </summary>
    [AddComponentMenu("DSH/Jump Thruster VFX")]
    public sealed class JumpThrusterVfx : MonoBehaviour
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        private static readonly Color CoreColor = new Color(1.00f, 0.97f, 0.86f, 0.96f);  // 白金高亮内核
        private static readonly Color OuterColor = new Color(1.00f, 0.67f, 0.14f, 0.82f); // 炽金外焰
        private static readonly Color RingColor = new Color(1.00f, 0.56f, 0.12f, 0.88f);  // 橙金起跳气浪环
        private static readonly Color SparkColor = new Color(1.00f, 0.84f, 0.36f, 0.92f); // 金色推进火花

        private struct NozzleRig
        {
            public Transform Anchor;
            public Vector3 FallbackLocalOffset;
            public Transform Root;
            public Transform Core;
            public Transform Outer;
            public Renderer CoreRenderer;
            public Renderer OuterRenderer;
            public float BaseRadius;
            public float BaseLength;
            public float BackTilt;
        }

        private sealed class ShockRing
        {
            public Transform Transform;
            public Renderer Renderer;
            public float Age;
            public float Duration;
        }

        private sealed class Spark
        {
            public Transform Transform;
            public Renderer Renderer;
            public Vector3 Velocity;
            public float Age;
            public float Lifetime;
        }

        private FighterView _view;
        private Material _additiveMat;
        private Mesh _coneMesh;
        private Mesh _ringMesh;
        private Mesh _sparkMesh;
        private MaterialPropertyBlock _mpb;

        private NozzleRig[] _nozzles;
        private readonly List<ShockRing> _rings = new List<ShockRing>(4);
        private readonly List<Spark> _sparks = new List<Spark>(14);
        private Transform _worldFxRoot;

        private bool _anchorsResolved;
        private bool _wasJumping;
        private int _prevJumpFrame = -1;
        private float _intensity;
        private float _burstTimer;
        private float _sparkCooldown;

        private void Awake()
        {
            _view = GetComponent<FighterView>();
            _mpb = new MaterialPropertyBlock();
            _additiveMat = CreateAdditiveMaterial();
            _coneMesh = BuildFlameConeMesh(12);
            _ringMesh = BuildTorusRingMesh(24, 8, 1.0f, 0.085f);
            _sparkMesh = BuildFlameConeMesh(6);

            var fxGo = new GameObject(name + "_JumpThrusterWorldFx");
            _worldFxRoot = fxGo.transform;

            BuildNozzles();
            PrewarmPools();
        }

        private void OnDestroy()
        {
            if (_worldFxRoot != null) Destroy(_worldFxRoot.gameObject);
            if (_additiveMat != null) Destroy(_additiveMat);
            if (_coneMesh != null) Destroy(_coneMesh);
            if (_ringMesh != null) Destroy(_ringMesh);
            if (_sparkMesh != null) Destroy(_sparkMesh);
        }

        private void LateUpdate()
        {
            if (_view == null) _view = GetComponent<FighterView>();
            FighterSim sim = _view != null ? _view.Sim : null;
            float dt = Time.deltaTime;

            if (!_anchorsResolved) TryResolveAnchors();

            bool jumping = sim != null && sim.State == FighterState.Jump && !sim.Boost.Overheated;
            if (jumping)
            {
                bool startedNow = !_wasJumping || sim.StateFrame < _prevJumpFrame;
                if (startedNow)
                {
                    _burstTimer = 0.14f;
                    SpawnShockRing(transform.position + Vector3.up * 0.06f);
                    EmitBurstSparks(4);
                }
                _prevJumpFrame = sim.StateFrame;
            }
            else
            {
                _prevJumpFrame = -1;
            }
            _wasJumping = jumping;

            if (_burstTimer > 0f) _burstTimer = Mathf.Max(0f, _burstTimer - dt);

            // 起跳快点火（0.025s），松手/过热平滑熄火（0.032s -> ~0.08s 归零）
            float targetIntensity = jumping ? 1f : 0f;
            float tau = jumping ? 0.025f : 0.032f;
            float k = 1f - Mathf.Exp(-Mathf.Max(0f, dt) / tau);
            _intensity += (targetIntensity - _intensity) * k;
            if (!jumping && _intensity < 0.015f) _intensity = 0f;

            UpdateNozzles(jumping, dt);
            UpdateRings(dt);
            UpdateSparks(dt);
        }

        private void BuildNozzles()
        {
            _nozzles = new NozzleRig[4];
            // 0, 1: 背后双主喷口
            _nozzles[0] = CreateNozzle("BackThruster_L", new Vector3(-0.18f, 1.15f, -0.22f), 0.072f, 0.66f, 0.40f);
            _nozzles[1] = CreateNozzle("BackThruster_R", new Vector3(+0.18f, 1.15f, -0.22f), 0.072f, 0.66f, 0.40f);
            // 2, 3: 双脚底辅喷口
            _nozzles[2] = CreateNozzle("FootThruster_L", new Vector3(-0.14f, 0.12f, -0.02f), 0.050f, 0.36f, 0.16f);
            _nozzles[3] = CreateNozzle("FootThruster_R", new Vector3(+0.14f, 0.12f, -0.02f), 0.050f, 0.36f, 0.16f);
        }

        private NozzleRig CreateNozzle(string label, Vector3 fallbackLocal, float radius, float length, float backTilt)
        {
            var rootGo = new GameObject(label);
            rootGo.transform.SetParent(_worldFxRoot, false);

            Transform outer = CreateMeshChild(rootGo.transform, "Outer", _coneMesh, out Renderer outerRend);
            Transform core = CreateMeshChild(rootGo.transform, "Core", _coneMesh, out Renderer coreRend);
            rootGo.SetActive(false);

            return new NozzleRig
            {
                Anchor = null,
                FallbackLocalOffset = fallbackLocal,
                Root = rootGo.transform,
                Core = core,
                Outer = outer,
                CoreRenderer = coreRend,
                OuterRenderer = outerRend,
                BaseRadius = radius,
                BaseLength = length,
                BackTilt = backTilt,
            };
        }

        private void PrewarmPools()
        {
            for (int i = 0; i < 4; i++)
            {
                Transform t = CreateMeshChild(_worldFxRoot, "JumpRing_" + i, _ringMesh, out Renderer r);
                t.gameObject.SetActive(false);
                _rings.Add(new ShockRing { Transform = t, Renderer = r, Age = 1f, Duration = 0.22f });
            }
            for (int i = 0; i < 14; i++)
            {
                Transform t = CreateMeshChild(_worldFxRoot, "JumpSpark_" + i, _sparkMesh, out Renderer r);
                t.gameObject.SetActive(false);
                _sparks.Add(new Spark { Transform = t, Renderer = r, Age = 1f, Lifetime = 0.2f });
            }
        }

        private Transform CreateMeshChild(Transform parent, string childName, Mesh mesh, out Renderer rend)
        {
            var go = new GameObject(childName);
            go.transform.SetParent(parent, false);
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _additiveMat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            rend = mr;
            return go.transform;
        }

        private void TryResolveAnchors()
        {
            Transform backL = FindDeepChild(transform, "LinkPoint_Thruster_L");
            Transform backR = FindDeepChild(transform, "LinkPoint_Thruster_R");
            Transform footL = FindDeepChild(transform, "LeftFoot");
            Transform footR = FindDeepChild(transform, "RightFoot");

            if (backL != null) _nozzles[0].Anchor = backL;
            if (backR != null) _nozzles[1].Anchor = backR;
            if (footL != null) _nozzles[2].Anchor = footL;
            if (footR != null) _nozzles[3].Anchor = footR;

            if (backL != null && backR != null && footL != null && footR != null)
                _anchorsResolved = true;
        }

        private void UpdateNozzles(bool jumping, float dt)
        {
            bool visible = _intensity > 0.015f;
            float burstRatio = _burstTimer / 0.14f;
            float burstLen = 1f + 0.65f * burstRatio;
            float burstRad = 1f + 0.35f * burstRatio;

            float time = Time.time;
            Vector3 backDir = -transform.forward;

            for (int i = 0; i < _nozzles.Length; i++)
            {
                ref NozzleRig n = ref _nozzles[i];
                if (n.Root.gameObject.activeSelf != visible)
                    n.Root.gameObject.SetActive(visible);
                if (!visible) continue;

                Vector3 pos = n.Anchor != null
                    ? n.Anchor.position
                    : transform.TransformPoint(n.FallbackLocalOffset);

                // 脚底挂点微向下偏移 4cm，避免火焰根部穿进鞋帮
                if (i >= 2 && n.Anchor != null)
                    pos += Vector3.down * 0.04f;

                Vector3 jetDir = (Vector3.down + backDir * n.BackTilt).normalized;
                n.Root.position = pos;
                n.Root.rotation = Quaternion.LookRotation(jetDir, transform.forward);

                // 高频呼吸抖动（每支喷口错开相位，视觉自然不死板）
                float flicker = 0.90f + 0.20f * Mathf.Sin(time * 54f + i * 1.9f);
                float len = n.BaseLength * _intensity * burstLen * flicker;
                float rad = n.BaseRadius * Mathf.Lerp(0.45f, 1f, _intensity) * burstRad * (0.94f + 0.10f * flicker);

                n.Outer.localScale = new Vector3(rad, rad, len);
                n.Core.localScale = new Vector3(rad * 0.52f, rad * 0.52f, len * 0.68f);

                Color outerCol = OuterColor;
                outerCol.a *= _intensity;
                Color coreCol = Color.Lerp(CoreColor, Color.white, burstRatio * 0.6f);
                coreCol.a *= _intensity;

                ApplyColor(n.OuterRenderer, outerCol);
                ApplyColor(n.CoreRenderer, coreCol);
            }

            if (jumping)
            {
                _sparkCooldown -= dt;
                if (_sparkCooldown <= 0f)
                {
                    _sparkCooldown = 0.032f;
                    EmitBurstSparks(1);
                }
            }
        }

        private void SpawnShockRing(Vector3 worldPos)
        {
            ShockRing slot = _rings[0];
            for (int i = 0; i < _rings.Count; i++)
            {
                if (_rings[i].Age >= _rings[i].Duration)
                {
                    slot = _rings[i];
                    break;
                }
                if (_rings[i].Age > slot.Age) slot = _rings[i];
            }

            slot.Age = 0f;
            slot.Duration = 0.22f;
            slot.Transform.position = worldPos;
            slot.Transform.rotation = Quaternion.identity;
            slot.Transform.localScale = new Vector3(0.32f, 0.32f, 0.32f);
            slot.Transform.gameObject.SetActive(true);
            ApplyColor(slot.Renderer, RingColor);
        }

        private void UpdateRings(float dt)
        {
            for (int i = 0; i < _rings.Count; i++)
            {
                ShockRing r = _rings[i];
                if (!r.Transform.gameObject.activeSelf) continue;

                r.Age += dt;
                if (r.Age >= r.Duration)
                {
                    r.Transform.gameObject.SetActive(false);
                    continue;
                }

                float t = Mathf.Clamp01(r.Age / r.Duration);
                float ease = 1f - (1f - t) * (1f - t);
                float radius = Mathf.Lerp(0.32f, 1.48f, ease);
                float thickness = Mathf.Lerp(1.1f, 0.35f, t);
                r.Transform.localScale = new Vector3(radius, thickness, radius);

                Color c = RingColor;
                c.a = RingColor.a * (1f - t) * (1f - t);
                ApplyColor(r.Renderer, c);
            }
        }

        private void EmitBurstSparks(int count)
        {
            for (int n = 0; n < count; n++)
            {
                Spark slot = null;
                for (int i = 0; i < _sparks.Count; i++)
                {
                    if (_sparks[i].Age >= _sparks[i].Lifetime)
                    {
                        slot = _sparks[i];
                        break;
                    }
                }
                if (slot == null) return;

                int nozzleIdx = Random.Range(0, _nozzles.Length);
                NozzleRig nz = _nozzles[nozzleIdx];
                Vector3 origin = nz.Anchor != null
                    ? nz.Anchor.position
                    : transform.TransformPoint(nz.FallbackLocalOffset);

                Vector3 jitter = new Vector3(
                    Random.Range(-0.10f, 0.10f),
                    Random.Range(-0.08f, 0.02f),
                    Random.Range(-0.10f, 0.10f));

                slot.Age = 0f;
                slot.Lifetime = Random.Range(0.14f, 0.24f);
                slot.Velocity = (Vector3.down * Random.Range(4.5f, 7.5f))
                                + (-transform.forward * Random.Range(0.8f, 2.2f))
                                + new Vector3(Random.Range(-0.9f, 0.9f), 0f, Random.Range(-0.9f, 0.9f));
                slot.Transform.position = origin + jitter;
                slot.Transform.rotation = Quaternion.LookRotation(slot.Velocity.normalized, Vector3.up);
                slot.Transform.localScale = new Vector3(0.022f, 0.022f, 0.18f);
                slot.Transform.gameObject.SetActive(true);
                ApplyColor(slot.Renderer, SparkColor);
            }
        }

        private void UpdateSparks(float dt)
        {
            for (int i = 0; i < _sparks.Count; i++)
            {
                Spark s = _sparks[i];
                if (!s.Transform.gameObject.activeSelf) continue;

                s.Age += dt;
                if (s.Age >= s.Lifetime)
                {
                    s.Transform.gameObject.SetActive(false);
                    continue;
                }

                s.Transform.position += s.Velocity * dt;
                float t = Mathf.Clamp01(s.Age / s.Lifetime);
                float len = Mathf.Lerp(0.18f, 0.05f, t);
                float rad = Mathf.Lerp(0.024f, 0.008f, t);
                s.Transform.localScale = new Vector3(rad, rad, len);

                Color c = SparkColor;
                c.a = SparkColor.a * (1f - t);
                ApplyColor(s.Renderer, c);
            }
        }

        private void ApplyColor(Renderer rend, Color color)
        {
            if (rend == null) return;
            _mpb.Clear();
            _mpb.SetColor(BaseColorId, color);
            _mpb.SetColor(ColorId, color);
            rend.SetPropertyBlock(_mpb);
        }

        private static Transform FindDeepChild(Transform root, string targetName)
        {
            if (root == null) return null;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform c = root.GetChild(i);
                if (c.name == targetName) return c;
                Transform found = FindDeepChild(c, targetName);
                if (found != null) return found;
            }
            return null;
        }

        private static Material CreateAdditiveMaterial()
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit")
                            ?? Shader.Find("Sprites/Default")
                            ?? Shader.Find("Unlit/Color");
            var mat = new Material(shader) { name = "JumpThrusterAdditiveMat" };
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 2f);
            if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
            if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 0f);
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent + 12;
            return mat;
        }

        /// <summary>流线型喷焰锥：z=0 处为喷口微鼓底座，z=+1 处收尖。</summary>
        private static Mesh BuildFlameConeMesh(int segs)
        {
            var mesh = new Mesh { name = "ThrusterFlameCone" };
            var verts = new Vector3[segs * 2 + 2];
            var tris = new int[segs * 12];

            verts[0] = new Vector3(0f, 0f, 0f);       // 底座中心
            verts[1] = new Vector3(0f, 0f, 1f);       // 尾尖
            for (int i = 0; i < segs; i++)
            {
                float a = i * (Mathf.PI * 2f / segs);
                float c = Mathf.Cos(a);
                float s = Mathf.Sin(a);
                verts[2 + i] = new Vector3(c * 0.65f, s * 0.65f, 0.04f);
                verts[2 + segs + i] = new Vector3(c * 1.0f, s * 1.0f, 0.24f);
            }

            int ti = 0;
            for (int i = 0; i < segs; i++)
            {
                int next = (i + 1) % segs;
                int b0 = 2 + i;
                int b1 = 2 + next;
                int m0 = 2 + segs + i;
                int m1 = 2 + segs + next;

                // 底座 → 膨大腰部
                tris[ti++] = 0; tris[ti++] = b1; tris[ti++] = b0;
                tris[ti++] = b0; tris[ti++] = b1; tris[ti++] = m1;
                tris[ti++] = b0; tris[ti++] = m1; tris[ti++] = m0;
                // 腰部 → 尾尖
                tris[ti++] = m0; tris[ti++] = m1; tris[ti++] = 1;
            }

            mesh.vertices = verts;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            return mesh;
        }

        /// <summary>XZ 平面水平扩散气浪环。</summary>
        private static Mesh BuildTorusRingMesh(int majorSegs, int minorSegs, float majorR, float minorR)
        {
            var mesh = new Mesh { name = "JumpShockRing" };
            var verts = new Vector3[majorSegs * minorSegs];
            var tris = new int[majorSegs * minorSegs * 6];

            for (int i = 0; i < majorSegs; i++)
            {
                float u = i * (Mathf.PI * 2f / majorSegs);
                float cu = Mathf.Cos(u);
                float su = Mathf.Sin(u);
                for (int j = 0; j < minorSegs; j++)
                {
                    float v = j * (Mathf.PI * 2f / minorSegs);
                    float cv = Mathf.Cos(v);
                    float sv = Mathf.Sin(v);
                    float r = majorR + minorR * cv;
                    verts[i * minorSegs + j] = new Vector3(r * cu, minorR * sv * 0.55f, r * su);
                }
            }

            int ti = 0;
            for (int i = 0; i < majorSegs; i++)
            {
                int ni = (i + 1) % majorSegs;
                for (int j = 0; j < minorSegs; j++)
                {
                    int nj = (j + 1) % minorSegs;
                    int a = i * minorSegs + j;
                    int b = ni * minorSegs + j;
                    int c = ni * minorSegs + nj;
                    int d = i * minorSegs + nj;
                    tris[ti++] = a; tris[ti++] = b; tris[ti++] = c;
                    tris[ti++] = a; tris[ti++] = c; tris[ti++] = d;
                }
            }

            mesh.vertices = verts;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            return mesh;
        }
    }
}
