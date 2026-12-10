using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using DSH.Simulation;

namespace DSH.Presentation
{
    /// <summary>
    /// 模拟层 Hitbox / Hurtbox 实时可视化器（纯只读表现层，不参与任何判定，遵循 C1）：
    ///   - Scene 视图：自动用 Gizmos 画出全部机体的全身受击框（Hurtbox）与活跃攻击框（Attack/Projectile Hitbox）。
    ///   - Game 视图：按 F4 切换实时半透明 3D 胶囊显示（绿色=正常受击框，青色=格挡，蓝色=无敌，亮红=受击硬直；橙红=攻击 Hitbox）。
    /// </summary>
    [AddComponentMenu("DSH/Hitbox Debug Visualizer")]
    public sealed class HitboxDebugVisualizer : MonoBehaviour
    {
        [SerializeField] private SimulationDriver driver;
        [SerializeField, Tooltip("Play 运行时是否显示 3D 半透明 Hitbox / Hurtbox（可用 F4 键实时开关）")]
        private bool showInGameView = false;

        private readonly List<MeshRenderer> _pool = new List<MeshRenderer>();
        private Material _transparentMat;
        private MaterialPropertyBlock _mpb;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        private void Awake()
        {
            if (driver == null) driver = GetComponent<SimulationDriver>();
            _mpb = new MaterialPropertyBlock();
            _transparentMat = CreateTransparentMaterial();
        }

        private void OnDestroy()
        {
            if (_transparentMat != null) Destroy(_transparentMat);
        }

        private void Update()
        {
            Keyboard kb = Keyboard.current;
            if (kb != null && kb.f4Key.wasPressedThisFrame)
            {
                showInGameView = !showInGameView;
                Debug.Log("[DSH-Hitbox] 运行时 Hitbox/Hurtbox 可视化：" + (showInGameView ? "ON (F4 关闭)" : "OFF (F4 开启)"));
            }
        }

        private void LateUpdate()
        {
            if (driver == null) driver = GetComponent<SimulationDriver>();
            int used = 0;

            if (showInGameView && driver != null && driver.Ready)
            {
                SimWorld world = driver.World;
                IReadOnlyList<FighterSim> fighters = world.Fighters;
                for (int i = 0; i < fighters.Count; i++)
                {
                    FighterSim f = fighters[i];
                    if (!f.Alive) continue;

                    Capsule3 hurt = world.HurtboxOf(i);
                    Color hurtColor = ResolveHurtboxColor(f);
                    PlaceCapsule(used++, hurt, hurtColor);

                    if (world.TryGetActiveAttackHitbox(i, out Capsule3 atk))
                    {
                        PlaceCapsule(used++, atk, new Color(1f, 0.25f, 0.08f, 0.36f));
                    }
                }

                IReadOnlyList<ProjectileSim> projs = world.Projectiles;
                for (int i = 0; i < projs.Count; i++)
                {
                    ProjectileSim p = projs[i];
                    if (!p.Active) continue;
                    PlaceCapsule(used++, SimWorld.ProjectileHitbox(p), new Color(1f, 0.65f, 0.05f, 0.42f));
                }
            }

            for (int i = used; i < _pool.Count; i++)
            {
                if (_pool[i] != null && _pool[i].gameObject.activeSelf)
                    _pool[i].gameObject.SetActive(false);
            }
        }

        private void OnDrawGizmos()
        {
            if (driver == null) driver = GetComponent<SimulationDriver>();
            if (driver == null || !driver.Ready) return;

            SimWorld world = driver.World;
            IReadOnlyList<FighterSim> fighters = world.Fighters;
            for (int i = 0; i < fighters.Count; i++)
            {
                FighterSim f = fighters[i];
                if (!f.Alive) continue;

                DrawGizmoCapsule(world.HurtboxOf(i), ResolveHurtboxColor(f));

                if (world.TryGetActiveAttackHitbox(i, out Capsule3 atk))
                    DrawGizmoCapsule(atk, new Color(1f, 0.2f, 0.05f, 0.85f));
            }

            IReadOnlyList<ProjectileSim> projs = world.Projectiles;
            for (int i = 0; i < projs.Count; i++)
            {
                if (!projs[i].Active) continue;
                DrawGizmoCapsule(SimWorld.ProjectileHitbox(projs[i]), new Color(1f, 0.7f, 0.1f, 0.9f));
            }
        }

        private static Color ResolveHurtboxColor(FighterSim f)
        {
            if (f.Invulnerable) return new Color(0.25f, 0.55f, 1f, 0.24f);
            if (f.State == FighterState.Hitstun || f.State == FighterState.Down)
                return new Color(1f, 0.15f, 0.15f, 0.28f);
            if (f.State == FighterState.Guard)
                return new Color(0.15f, 0.90f, 1f, 0.26f);
            return new Color(0.18f, 0.92f, 0.35f, 0.22f);
        }

        private void PlaceCapsule(int slot, Capsule3 cap, Color color)
        {
            while (_pool.Count <= slot)
                _pool.Add(CreatePoolCapsule(_pool.Count));

            MeshRenderer rend = _pool[slot];
            if (rend == null) return;
            GameObject go = rend.gameObject;
            if (!go.activeSelf) go.SetActive(true);

            Vector3 a = SimulationDriver.ToUnity(cap.Start);
            Vector3 b = SimulationDriver.ToUnity(cap.End);
            Vector3 delta = b - a;
            float segLen = delta.magnitude;
            float r = Mathf.Max(0.02f, cap.Radius);

            Transform tr = go.transform;
            tr.position = (a + b) * 0.5f;
            tr.rotation = segLen > 1e-4f
                ? Quaternion.FromToRotation(Vector3.up, delta / segLen)
                : Quaternion.identity;
            // Unity 内置 Capsule 原始高 2m（半径 0.5m，圆柱段 1m），总高 = segLen + 2*r
            float totalHeight = segLen + 2f * r;
            tr.localScale = new Vector3(r * 2f, totalHeight * 0.5f, r * 2f);

            _mpb.Clear();
            _mpb.SetColor(BaseColorId, color);
            _mpb.SetColor(ColorId, color);
            rend.SetPropertyBlock(_mpb);
        }

        private MeshRenderer CreatePoolCapsule(int index)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            go.name = "DebugHitbox_" + index;
            Collider col = go.GetComponent<Collider>();
            if (col != null)
            {
                col.enabled = false;
                Destroy(col);
            }
            go.transform.SetParent(transform, false);
            var rend = go.GetComponent<MeshRenderer>();
            if (rend != null && _transparentMat != null)
            {
                rend.sharedMaterial = _transparentMat;
                rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                rend.receiveShadows = false;
            }
            go.SetActive(false);
            return rend;
        }

        private static void DrawGizmoCapsule(Capsule3 cap, Color color)
        {
            Vector3 a = SimulationDriver.ToUnity(cap.Start);
            Vector3 b = SimulationDriver.ToUnity(cap.End);
            float r = Mathf.Max(0.02f, cap.Radius);

            Color solid = new Color(color.r, color.g, color.b, 0.9f);
            Gizmos.color = solid;
            Gizmos.DrawWireSphere(a, r);
            if ((b - a).sqrMagnitude > 1e-5f)
            {
                Gizmos.DrawWireSphere(b, r);
                Gizmos.DrawLine(a, b);
            }
        }

        private static Material CreateTransparentMaterial()
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            if (shader == null) return null;

            var mat = new Material(shader);
            // 开启 URP Unlit 透明混合，不写深度，半透明叠加不遮挡角色模型
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 0f);
            mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.SetInt("_ZWrite", 0);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            return mat;
        }
    }
}
