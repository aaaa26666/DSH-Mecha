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

        [Header("视觉姿态（纯表现，不回写模拟层 C1）")]
        [SerializeField, Range(0f, 35f), Tooltip("前向/后向高速移动时的机身俯仰前倾上限（度）")]
        private float maxForwardLeanDegrees = 20f;

        [SerializeField, Range(0f, 35f), Tooltip("横向 BD / Step 时的机身侧倾上限（度）")]
        private float maxLateralBankDegrees = 24f;

        [SerializeField, Min(0.01f), Tooltip("姿态前倾/侧倾的平滑时间常数（秒）")]
        private float leanSmoothTime = 0.08f;

        [SerializeField, Range(0.75f, 1f), Tooltip("着地硬直期的下蹲压低比例（视觉重量感）")]
        private float landingCrouchScaleY = 0.86f;

        private FighterSim _sim;

        private Renderer[] _body;
        private Transform _attack;
        private Renderer _attackRenderer;
        private Transform _beamTrail;
        private Renderer _beamRenderer;
        private Transform _guardShield;
        private Renderer _guardRenderer;
        private Transform _hitFlash;
        private Renderer _hitFlashRenderer;
        private Transform _thruster;
        private Renderer _thrusterRenderer;
        private Material _vfxMaterial;
        private MaterialPropertyBlock _tint;
        private MaterialPropertyBlock _vfxTint;
        private Vector3 _baseScale = Vector3.one;
        private float _leanPitch;
        private float _leanRoll;
        private float _crouchScale = 1f;

        // G2-6 干净运行辨识度：纯表现层残影/闪光计时器（不回写模拟层 C1）
        private int _prevHitsLanded;
        private int _prevBlocks;
        private FighterState _prevState;
        private bool _countersInitialized;
        private float _beamTimer;
        private float _beamLength = 12f;
        private float _beamHeight = 1.4f;
        private Vector3 _beamLocalDir = Vector3.forward;
        private float _hitFlashTimer;
        private Color _hitFlashColor = Color.yellow;
        private float _blockPulseTimer;

        private const float BeamFadeDuration = 0.14f;
        private const float HitFlashDuration = 0.16f;
        private const float BlockPulseDuration = 0.18f;

        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        private void Awake()
        {
            _baseScale = transform.localScale;
            _body = GetComponentsInChildren<Renderer>();
            _tint = new MaterialPropertyBlock();
            _vfxTint = new MaterialPropertyBlock();
            _vfxMaterial = CreateUnlitVfxMaterial();

            _attack = CreateVfxPrimitive(PrimitiveType.Cube, "Training strike", out _attackRenderer);
            _beamTrail = CreateVfxPrimitive(PrimitiveType.Cube, "Beam trail", out _beamRenderer);
            _guardShield = CreateVfxPrimitive(PrimitiveType.Cylinder, "Guard shield", out _guardRenderer);
            _hitFlash = CreateVfxPrimitive(PrimitiveType.Sphere, "Impact flash", out _hitFlashRenderer);
            _thruster = CreateVfxPrimitive(PrimitiveType.Sphere, "Thruster flare", out _thrusterRenderer);
        }

        private void OnDestroy()
        {
            if (_vfxMaterial != null) Destroy(_vfxMaterial);
        }

        private Transform CreateVfxPrimitive(PrimitiveType type, string objectName, out Renderer rend)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = objectName;
            var col = go.GetComponent<Collider>();
            if (col != null)
            {
                col.enabled = false;
                Destroy(col);
            }
            rend = go.GetComponent<Renderer>();
            if (rend != null && _vfxMaterial != null) rend.sharedMaterial = _vfxMaterial;
            go.transform.SetParent(transform, false);
            go.SetActive(false);
            return go.transform;
        }

        private static Material CreateUnlitVfxMaterial()
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) shader = Shader.Find("Unlit/Color");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            return shader != null ? new Material(shader) : null;
        }

        private void SetVfxColor(Renderer rend, Color color)
        {
            if (rend == null) return;
            _vfxTint.Clear();
            _vfxTint.SetColor(BaseColor, color);
            _vfxTint.SetColor(ColorId, color);
            rend.SetPropertyBlock(_vfxTint);
        }

        public FighterSim Sim => _sim;

        /// <summary>由场景生成器/测试直接指定下标（阶段 2 有 1 玩家 + N 靶子）。</summary>
        public void SetFighterIndex(int index) => fighterIndex = index;

        public void Bind(FighterSim sim) => _sim = sim;

        private void LateUpdate()
        {
            int resolvedIndex = fighterIndex >= 0 ? fighterIndex : (isPlayer ? 0 : 1);
            if (_sim == null && driver != null)
            {
                _sim = driver.FighterAt(resolvedIndex);
            }
            if (_sim == null) return;

            bool useInterp = driver != null && driver.Ready && driver.FighterAt(resolvedIndex) == _sim;
            Vec3 foot = useInterp
                ? driver.InterpolatedFoot(resolvedIndex)
                : new Vec3(_sim.Position.X, _sim.Position.Y, _sim.Height);
            float facing = useInterp ? driver.InterpolatedFacing(resolvedIndex) : _sim.Facing;

            float yaw = YawFromFacing(facing);
            Quaternion baseRotation = Quaternion.Euler(0f, yaw, 0f);

            // 视觉姿态：EXVS2IB 相机保持 0° 水平，速度感与重量感由机身前倾/侧倾与落地微蹲表达
            float dt = Time.deltaTime;
            float targetPitch = 0f;
            float targetRoll = 0f;
            bool airborneOrDash = _sim.State == FighterState.BoostDash
                                  || _sim.State == FighterState.Step
                                  || _sim.State == FighterState.DashEnd
                                  || _sim.State == FighterState.Jump
                                  || _sim.State == FighterState.Fall;
            if (airborneOrDash)
            {
                Vector3 worldVel = new Vector3(_sim.Velocity.X, 0f, _sim.Velocity.Y);
                Vector3 localVel = Quaternion.Inverse(baseRotation) * worldVel;
                float refSpeed = driver != null && driver.Ready && driver.World.Config.BoostSpeed > 1f
                    ? driver.World.Config.BoostSpeed
                    : 22f;
                targetPitch = Mathf.Clamp(localVel.z / refSpeed, -1f, 1f) * maxForwardLeanDegrees;
                targetRoll = -Mathf.Clamp(localVel.x / refSpeed, -1f, 1f) * maxLateralBankDegrees;
            }

            float k = dt > 0f ? 1f - Mathf.Exp(-dt / Mathf.Max(0.01f, leanSmoothTime)) : 1f;
            _leanPitch += (targetPitch - _leanPitch) * k;
            _leanRoll += (targetRoll - _leanRoll) * k;

            float targetCrouch = _sim.State == FighterState.Land ? landingCrouchScaleY : 1f;
            _crouchScale += (targetCrouch - _crouchScale) * k;

            transform.position = new Vector3(foot.X, foot.Z, foot.Y);
            transform.rotation = baseRotation * Quaternion.Euler(_leanPitch, 0f, _leanRoll);
            transform.localScale = new Vector3(_baseScale.x, _baseScale.y * _crouchScale, _baseScale.z);

            if (!_countersInitialized)
            {
                _prevHitsLanded = _sim.HitsLanded;
                _prevBlocks = _sim.Blocks;
                _prevState = _sim.State;
                _countersInitialized = true;
            }

            bool landedHitNow = _sim.HitsLanded > _prevHitsLanded;
            bool blockedNow = _sim.Blocks > _prevBlocks;
            bool enteredHurtNow = (_sim.State == FighterState.Hitstun || _sim.State == FighterState.Down)
                                  && _prevState != _sim.State;
            _prevHitsLanded = _sim.HitsLanded;
            _prevBlocks = _sim.Blocks;
            _prevState = _sim.State;

            if (landedHitNow)
            {
                _hitFlashTimer = HitFlashDuration;
                _hitFlashColor = new Color(1f, 0.72f, 0.12f, 1f); // 命中：亮橙金爆闪
                float hitDist = _sim.Move != null ? Mathf.Min(_sim.Move.Row.HitboxReach, 2.2f) : 1.4f;
                float hitH = _sim.Move != null ? _sim.Move.Row.HitboxHeight : 1.2f;
                _hitFlash.localPosition = new Vector3(0f, hitH, hitDist);
            }
            else if (enteredHurtNow)
            {
                _hitFlashTimer = HitFlashDuration;
                _hitFlashColor = new Color(1f, 0.18f, 0.18f, 1f); // 被打：强红受击闪光
                _hitFlash.localPosition = new Vector3(0f, 1.15f, 0f);
            }
            if (blockedNow) _blockPulseTimer = BlockPulseDuration;

            MoveRuntime move = _sim.State == FighterState.Attack ? _sim.Move : null;
            bool swing = move != null && move.HasHitbox;
            bool rangedSwing = swing && move.Row.Type == MoveType.Ranged;
            bool meleeSwing = swing && move.Row.Type == MoveType.Melee;

            // 近战刀光（空挥=青白，命中停顿/命中瞬间=亮金）
            _attack.gameObject.SetActive(meleeSwing);
            if (meleeSwing)
            {
                float length = move.Row.HitboxReach;
                _attack.localPosition = new Vector3(0f, move.Row.HitboxHeight, length * 0.5f);
                _attack.localScale = new Vector3(0.22f, 0.16f, length);
                Color bladeColor = (_sim.HitstopFrames > 0 || landedHitNow)
                    ? new Color(1f, 0.85f, 0.25f, 1f)
                    : new Color(0.55f, 0.95f, 1f, 1f);
                SetVfxColor(_attackRenderer, bladeColor);
            }

            // 主射光束（保留 0.14s 渐细残影，并按锁定目标 3D 俯仰指向，干净运行下空挥与命中轨迹一目了然）
            if (rangedSwing)
            {
                _beamTimer = BeamFadeDuration;
                _beamLength = move.Row.HitboxReach;
                _beamHeight = move.Row.HitboxHeight;
                _beamLocalDir = Vector3.forward;
                if (driver != null && driver.Ready && move.Row.LockTurn)
                {
                    TargetLock lk = driver.World.LockOf(resolvedIndex);
                    if (lk != null && lk.HasTarget)
                    {
                        Vec3 targetFoot = driver.InterpolatedFoot(lk.TargetIndex);
                        Vector3 muzzleWorld = transform.TransformPoint(new Vector3(0f, _beamHeight, 0f));
                        Vector3 targetChest = SimulationDriver.ToUnity(targetFoot) + Vector3.up * driver.World.Config.ChestHeight;
                        Vector3 worldDir = targetChest - muzzleWorld;
                        if (worldDir.sqrMagnitude > 1e-4f)
                        {
                            _beamLocalDir = transform.InverseTransformDirection(worldDir.normalized);
                            _beamLength = Mathf.Min(_beamLength, worldDir.magnitude);
                        }
                    }
                }
            }
            if (_beamTimer > 0f)
            {
                _beamTimer = Mathf.Max(0f, _beamTimer - dt);
                float t = _beamTimer / BeamFadeDuration;
                _beamTrail.gameObject.SetActive(t > 0.01f);
                if (t > 0.01f)
                {
                    float thickness = Mathf.Lerp(0.03f, 0.16f, t);
                    Vector3 muzzleLocal = new Vector3(0f, _beamHeight, 0f);
                    _beamTrail.localPosition = muzzleLocal + _beamLocalDir * (_beamLength * 0.5f);
                    _beamTrail.localRotation = Quaternion.LookRotation(_beamLocalDir, Vector3.up);
                    _beamTrail.localScale = new Vector3(thickness, thickness, _beamLength);
                    SetVfxColor(_beamRenderer, Color.Lerp(new Color(1f, 0.45f, 0.85f, 1f), new Color(1f, 0.95f, 0.45f, 1f), t));
                }
            }
            else if (_beamTrail.gameObject.activeSelf)
            {
                _beamTrail.gameObject.SetActive(false);
            }

            // 命中 / 被打爆闪球
            if (_hitFlashTimer > 0f)
            {
                _hitFlashTimer = Mathf.Max(0f, _hitFlashTimer - dt);
                float t = _hitFlashTimer / HitFlashDuration;
                _hitFlash.gameObject.SetActive(t > 0.01f);
                if (t > 0.01f)
                {
                    float s = Mathf.Lerp(1.35f, 0.45f, t);
                    _hitFlash.localScale = Vector3.one * s;
                    SetVfxColor(_hitFlashRenderer, Color.Lerp(_hitFlashColor, Color.white, t * 0.6f));
                }
            }
            else if (_hitFlash.gameObject.activeSelf)
            {
                _hitFlash.gameObject.SetActive(false);
            }

            // 格挡盾牌（常驻青蓝光盾，成功挡下攻击瞬间纯白弹胀）
            bool guarding = _sim.State == FighterState.Guard;
            if (_blockPulseTimer > 0f) _blockPulseTimer = Mathf.Max(0f, _blockPulseTimer - dt);
            bool showShield = guarding || _blockPulseTimer > 0f;
            _guardShield.gameObject.SetActive(showShield);
            if (showShield)
            {
                float pulse = _blockPulseTimer / BlockPulseDuration;
                float radius = Mathf.Lerp(1.25f, 1.85f, pulse);
                _guardShield.localPosition = new Vector3(0f, 1.1f, 0.85f);
                _guardShield.localRotation = Quaternion.Euler(90f, 0f, 0f);
                _guardShield.localScale = new Vector3(radius, 0.05f, radius);
                SetVfxColor(_guardRenderer, Color.Lerp(new Color(0.15f, 0.78f, 1f, 1f), Color.white, pulse));
            }

            // BD / Step 机背喷口光焰（干净运行下清晰分辨闪避起步）
            bool showThruster = _sim.State == FighterState.BoostDash || _sim.State == FighterState.Step;
            _thruster.gameObject.SetActive(showThruster);
            if (showThruster)
            {
                bool isStep = _sim.State == FighterState.Step;
                _thruster.localPosition = new Vector3(0f, 0.95f, -0.75f);
                _thruster.localScale = isStep ? new Vector3(0.45f, 0.35f, 0.9f) : new Vector3(0.32f, 0.28f, 1.15f);
                SetVfxColor(_thrusterRenderer, isStep ? Color.white : new Color(0.25f, 0.85f, 1f, 1f));
            }

            bool hurt = _sim.State == FighterState.Hitstun || _sim.State == FighterState.Down;
            _tint.Clear();
            if (hurt || guarding || _blockPulseTimer > 0f)
            {
                Color color = hurt
                    ? (_sim.HitstopFrames > 0 ? Color.white : new Color(1f, 0.22f, 0.22f, 1f))
                    : (_blockPulseTimer > 0f || _sim.HitstopFrames > 0 ? Color.white : Color.cyan);
                _tint.SetColor(BaseColor, color);
                _tint.SetColor(ColorId, color);
            }
            foreach (Renderer body in _body) body.SetPropertyBlock(_tint);
        }

        public static float YawFromFacing(float facingRadians) =>
            WorldAxes.UnityYawDegrees(facingRadians);
    }
}
