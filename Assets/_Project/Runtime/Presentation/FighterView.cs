using UnityEngine;
using DSH.Simulation;

namespace DSH.Presentation
{
    /// <summary>
    /// 把 FighterSim 的位姿同步到 Transform。表现层只读模拟状态，不回写（C1）。
    ///
    /// 坐标与朝向映射（踩坑点，先说清楚）：
    ///   逻辑平面用 Vec2(X, Y)，X 向右、Y 向前；到 Unity 是 (X, 高度, Y) —— 即逻辑 Y 对应世界 Z。
    ///   逻辑 Facing 是弧度，0 指向 +X。Unity 的 yaw 前向是 +Z，所以 yaw = 90° − facing。
    ///   朝向最终要**看图确认**（同 `GM-7` 的道理：算不出来，只能看）。
    /// </summary>
    [AddComponentMenu("DSH/Fighter View")]
    public sealed class FighterView : MonoBehaviour
    {
        [SerializeField] private SimulationDriver driver;

        [SerializeField, Tooltip("机体下标（0 = 玩家）。-1 = 用下面的 isPlayer 兼容旧场景")]
        private int fighterIndex = -1;

        [SerializeField] private bool isPlayer = true;

        private FighterSim _sim;

        private Renderer[] _body;
        private Transform _attack;
        private MaterialPropertyBlock _tint;
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        private void Awake()
        {
            _body = GetComponentsInChildren<Renderer>();
            _tint = new MaterialPropertyBlock();
            var visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
            visual.name = "Training strike";
            var collider = visual.GetComponent<Collider>();
            collider.enabled = false;
            Destroy(collider);
            _attack = visual.transform;
            _attack.SetParent(transform, false);
            visual.SetActive(false);
        }

        public FighterSim Sim => _sim;

        /// <summary>由场景生成器/测试直接指定下标（阶段 2 有 1 玩家 + N 靶子）。</summary>
        public void SetFighterIndex(int index) => fighterIndex = index;

        public void Bind(FighterSim sim) => _sim = sim;

        private void LateUpdate()
        {
            if (_sim == null && driver != null)
            {
                int index = fighterIndex >= 0 ? fighterIndex : (isPlayer ? 0 : 1);
                _sim = driver.FighterAt(index);
            }
            if (_sim == null) return;

            Vec2 p = _sim.Position;
            transform.position = new Vector3(p.X, _sim.Height, p.Y);
            transform.rotation = Quaternion.Euler(0f, YawFromFacing(_sim.Facing), 0f);

            MoveRuntime move = _sim.State == FighterState.Attack ? _sim.Move : null;
            bool swing = move != null && move.HasHitbox;
            _attack.gameObject.SetActive(swing);
            if (swing)
            {
                float length = move.Row.HitboxReach;
                _attack.localPosition = new Vector3(0f, move.Row.HitboxHeight, length * 0.5f);
                _attack.localScale = new Vector3(0.12f, 0.12f, length);
            }

            bool hurt = _sim.State == FighterState.Hitstun || _sim.State == FighterState.Down;
            bool guarding = _sim.State == FighterState.Guard;
            _tint.Clear();
            if (hurt || guarding)
            {
                Color color = hurt ? Color.red : (_sim.HitstopFrames > 0 ? Color.white : Color.cyan);
                _tint.SetColor(BaseColor, color);
                _tint.SetColor(ColorId, color);
            }
            foreach (Renderer body in _body) body.SetPropertyBlock(_tint);
        }

        public static float YawFromFacing(float facingRadians) =>
            WorldAxes.UnityYawDegrees(facingRadians);
    }
}
