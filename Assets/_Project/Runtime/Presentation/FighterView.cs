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

        [SerializeField, Range(0.02f, 0.6f), Tooltip("BD 时模型朝向的响应时间（秒）—— 临界阻尼，越小越快")]
        private float boostDashTurnResponseSeconds = 0.13f;

        [SerializeField, Range(0.02f, 0.6f), Tooltip("走路时模型朝向的响应时间（秒）")]
        private float walkTurnResponseSeconds = 0.11f;

        [SerializeField, Range(0f, 30f), Tooltip("转身时的侧倾（banking）上限（度）—— 让转身有重心，不像转盘硬转")]
        private float maxTurnBankDegrees = 14f;

        [SerializeField, Min(1f), Tooltip("转身角速度达到这个值（度/秒）时侧倾给满")]
        private float turnBankFullSpeedDegPerSec = 420f;

        [SerializeField, Min(0.01f), Tooltip("姿态前倾/侧倾的平滑时间常数（秒）")]
        private float leanSmoothTime = 0.08f;

        [SerializeField, Range(0.75f, 1f), Tooltip("无骨骼动画占位体的着地硬直压低比例（有 Animator 播放 act_common_land 时自动禁用，避免与骨骼下蹲叠加过重）")]
        private float landingCrouchScaleY = 1f;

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
        private float _heldFacingDeg;          // BD/走路期间跟随输入得到的朝向，之后继续沿用
        private float _turnVelocity;           // 临界阻尼用：当前角速度（度/秒）
        private bool _hasHeldFacing;           // 是否已有保持中的朝向（用武装会解除）
        private float _crouchScale = 1f;
        private bool _hasAnimator;
        private TrailRenderer _leftKick, _rightKick;
        private bool _kickRigChecked;
        private LineRenderer[] _rainbowBands;
        private int _seenRainbow;
        private Vector3 _rainbowOrigin, _rainbowAxis;
        private float _rainbowAge;
        private const float RainbowDuration = 0.19f;

        // G2-6 干净运行辨识度：纯表现层残影/闪光计时器（不回写模拟层 C1）
        private int _prevHitsLanded;
        private int _prevBlocks;
        private FighterState _prevState;
        private bool _countersInitialized;
        private float _beamTimer;
        private float _beamLength = 12f;
        private float _beamHeight = 1.4f;
        private bool _beamIsSonicWave;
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
            _hasAnimator = GetComponentInChildren<Animator>() != null;
            _tint = new MaterialPropertyBlock();
            _vfxTint = new MaterialPropertyBlock();
            _vfxMaterial = CreateUnlitVfxMaterial();

            _attack = CreateVfxPrimitive(PrimitiveType.Cube, "Training strike", out _attackRenderer);
            _beamTrail = CreateVfxPrimitive(PrimitiveType.Cube, "Beam trail", out _beamRenderer);
            _guardShield = CreateVfxPrimitive(PrimitiveType.Cylinder, "Guard shield", out _guardRenderer);
            _hitFlash = CreateVfxPrimitive(PrimitiveType.Sphere, "Impact flash", out _hitFlashRenderer);
            _thruster = CreateVfxPrimitive(PrimitiveType.Sphere, "Thruster flare", out _thrusterRenderer);

            if (GetComponent<JumpThrusterVfx>() == null)
                gameObject.AddComponent<JumpThrusterVfx>();
        }

        private TrailRenderer CreateKickTrail(Transform foot)
        {
            var go = new GameObject("Hibiki kick arc");
            go.transform.SetParent(foot, false);
            var trail = go.AddComponent<TrailRenderer>();
            trail.emitting = false;
            trail.sharedMaterial = _vfxMaterial;
            trail.time = 0.095f;
            trail.minVertexDistance = 0.025f;
            trail.numCapVertices = 3;
            trail.endWidth = 0f;
            trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            trail.receiveShadows = false;
            return trail;
        }

        // 仅跟随美术骨架。二段先用另一只脚点踢，两道轨迹共用一次模拟命中。
        private bool UpdateKickTrails(MoveRuntime move)
        {
            string id = move?.Row.Id;
            bool kicking = move != null && !move.InRush &&
                (id == "hibiki_s1" || id == "hibiki_s2" || id == "hibiki_s3");
            if (kicking && !_kickRigChecked)
            {
                _kickRigChecked = true;
                Animator rig = GetComponentInChildren<Animator>();
                if (rig != null && rig.isHuman && rig.isInitialized && _vfxMaterial != null)
                {
                    Transform left = rig.GetBoneTransform(HumanBodyBones.LeftFoot);
                    Transform right = rig.GetBoneTransform(HumanBodyBones.RightFoot);
                    if (left != null && right != null)
                    {
                        _leftKick = CreateKickTrail(left);
                        _rightKick = CreateKickTrail(right);
                    }
                }
            }
            if (_leftKick == null || _rightKick == null) return false;
            bool mirror = kicking && move.SideSign < 0;
            bool lead = kicking && id == "hibiki_s2" && move.Frame >= 3 && move.Frame <= 8;
            bool main = kicking && move.Frame >= move.Row.HitboxFrom - 4 && move.Frame <= move.Row.HitboxTo;
            SetKickTrail(mirror ? _rightKick : _leftKick, lead, false);
            SetKickTrail(mirror ? _leftKick : _rightKick, main, id == "hibiki_s3");
            return kicking;
        }

        private void SetKickTrail(TrailRenderer trail, bool emit, bool finisher)
        {
            if (trail.emitting == emit) return;
            if (emit)
            {
                trail.Clear();
                trail.startWidth = finisher ? 0.19f : 0.11f;
                SetVfxColor(trail, finisher ? new Color(1f, 0.92f, 0.32f) : new Color(1f, 0.63f, 0.10f));
            }
            trail.emitting = emit;
        }

        // 虹光留在起步点，重新起格或转身时不会随骨架旋转。
        private void UpdateRainbow(float dt)
        {
            if (_seenRainbow != _sim.RainbowCount)
            {
                _seenRainbow = _sim.RainbowCount;
                if (_sim.IsRainbowStep && _vfxMaterial != null)
                {
                    if (_rainbowBands == null)
                    {
                        _rainbowBands = new LineRenderer[7];
                        for (int i = 0; i < _rainbowBands.Length; i++)
                        {
                            var go = new GameObject("Rainbow step band");
                            go.transform.SetParent(transform, false);
                            var band = go.AddComponent<LineRenderer>();
                            band.useWorldSpace = true;
                            band.sharedMaterial = _vfxMaterial;
                            band.positionCount = 13;
                            band.numCapVertices = 2;
                            band.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                            band.receiveShadows = false;
                            SetVfxColor(band, Color.HSVToRGB(i * 0.125f, 0.78f, 1f));
                            _rainbowBands[i] = band;
                        }
                    }
                    Vector3 velocity = new Vector3(_sim.Velocity.X, 0f, _sim.Velocity.Y);
                    _rainbowAxis = velocity.normalized;
                    _rainbowOrigin = transform.position + Vector3.up * 0.84f -
                        velocity * (_sim.StateFrame * MechMath.SecondsPerFrame);
                    _rainbowAge = 0f;
                }
            }
            if (_rainbowBands == null || _rainbowAge >= RainbowDuration) return;
            _rainbowAge += dt;
            float t = Mathf.Clamp01(_rainbowAge / RainbowDuration);
            Vector3 across = Vector3.Cross(Vector3.up, _rainbowAxis);
            for (int i = 0; i < _rainbowBands.Length; i++)
            {
                LineRenderer band = _rainbowBands[i];
                band.enabled = t < 1f;
                if (!band.enabled) continue;
                band.startWidth = 0.048f * (1f - t);
                band.endWidth = 0.008f * (1f - t);
                float dy = (3 - i) * 0.055f;
                for (int k = 0; k < band.positionCount; k++)
                {
                    float u = k / (band.positionCount - 1f);
                    float arc = 4f * u * (1f - u);
                    band.SetPosition(k, _rainbowOrigin +
                        _rainbowAxis * (0.5f * t + u * (0.75f + 1.8f * t)) +
                        Vector3.up * (dy + arc * 0.24f) + across * ((u - 0.5f) * (1f + dy)));
                }
            }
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

            // 视觉姿态：EXVS2IB 相机保持 0° 水平，速度感与重量感由机身俯仰/侧倾与落地微蹲表达
            float dt = Time.deltaTime;

            // 模型朝向：跟着**输入方向**走，BD 结束后保持，用武装才回正。
            //
            // 走向由**临界阻尼**驱动（`CriticalDampTurn`），不是定速限幅：
            //   定速限幅在远距离以恒定角速度直线逼近，到目标那一帧骤然停住 ——
            //   起步瞬间满速、到位瞬间归零，两端都不连续，观感就是"喀"一下（这就是"还是硬"）。
            //   临界阻尼起步从 0 角速度加速、接近时自然减速、且不过冲。
            //   调速率只能改"喀"的时长，改不掉那两处速度突变，所以本批换了驱动方式。
            //
            // 四种情形分开处理，顺序有意义：
            //   1. BD 中：目标 = `_sim.DashFacing`
            //   2. 走路/地面加速跟速度方向，自由升降跟摇杆方向
            //      （不能用 `_sim.Facing` —— 锁定期它挂着 `LockHoldsFacing`，会把人固定朝敌人）
            //   3. 用武装（`ResetsBodyTurn`）：回正到 `_sim.Facing`，解除保持
            //   4. 其余（Idle / Jump / Fall 等无输入）：保持 `_heldFacingDeg`，不回落到 `_sim.Facing`
            bool inBoostDash = FighterStates.IsDashLike(_sim.State);
            Vec2 airDirection = _sim.AirSteerDirection;
            bool movingOnGround = (_sim.State == FighterState.Walk || _sim.State == FighterState.Boost)
                                  && _sim.Velocity.SqrLength > 0.01f;

            if (inBoostDash)
            {
                if (!_hasHeldFacing) _heldFacingDeg = MechMath.RadiansToDegrees(facing);
                BoostDashQuantizer.CriticalDampTurn(
                    ref _heldFacingDeg, ref _turnVelocity,
                    MechMath.RadiansToDegrees(_sim.DashFacing),
                    boostDashTurnResponseSeconds, dt);
                _hasHeldFacing = true;
            }
            else if (movingOnGround || airDirection.SqrLength > 0f)
            {
                // 空中转身先响应输入，让 BD 惯性沿原方向逐步转弯。
                Vec2 turnDirection = movingOnGround ? _sim.Velocity : airDirection;
                if (!_hasHeldFacing) _heldFacingDeg = MechMath.RadiansToDegrees(facing);
                BoostDashQuantizer.CriticalDampTurn(
                    ref _heldFacingDeg, ref _turnVelocity,
                    MechMath.RadiansToDegrees(MechMath.Atan2(turnDirection.Y, turnDirection.X)),
                    walkTurnResponseSeconds, dt);
                _hasHeldFacing = true;
            }
            else if (BoostDashQuantizer.ResetsBodyTurn(_sim.State))
            {
                // 用武装 / 防御 / 觉醒 / Step → 回正并解除保持；
                // Step 要求起手瞬间强制面向锁定目标再执行闪避，直接同步朝向并清角速度避免残留侧倾。
                float targetDeg = MechMath.RadiansToDegrees(facing);
                if (_sim.State == FighterState.Step)
                {
                    _heldFacingDeg = targetDeg;
                    _turnVelocity = 0f;
                }
                else
                {
                    BoostDashQuantizer.CriticalDampTurn(
                        ref _heldFacingDeg, ref _turnVelocity,
                        targetDeg,
                        walkTurnResponseSeconds, dt);
                }
                _hasHeldFacing = false;
            }
            // 其余状态：保持不动。角速度必须归零 ——
            // 否则下次起步会带着上一次的残余角速度，反而生出一下"窜动"。
            else
            {
                _turnVelocity = 0f;
            }

            float bodyFacingDeg = _hasHeldFacing ? _heldFacingDeg : MechMath.RadiansToDegrees(facing);
            Quaternion turnedRotation = Quaternion.Euler(0f, YawFromFacing(MechMath.DegreesToRadians(bodyFacingDeg)), 0f);

            // 转身侧倾（banking）：转身时给一点横滚，让动作有重心。
            //
            // 为什么必须加：只把 Y 轴 yaw 硬转，机体像**绕脚底原地旋转的转盘** ——
            // 那是"硬"观感的主要来源，比转向速率影响更大。
            // 真人/机体转身会先把重心压向转身方向（banking），视觉上才"化"得开。
            //
            // 取当前角速度（`_turnVelocity`）而不是目标朝向差：角速度本身就是"正在转多快"，
            // 用它做侧倾能自然做到"起步渐入、到位渐出"，不需要额外曲线。
            float turnBank = 0f;
            if (maxTurnBankDegrees > 0f && turnBankFullSpeedDegPerSec > 0f)
            {
                float speedRatio = MechMath.Clamp(_turnVelocity / turnBankFullSpeedDegPerSec, -1f, 1f);
                turnBank = speedRatio * maxTurnBankDegrees;
            }

            // 俯仰/侧倾要相对**转身后的机身坐标系**算：身体已经朝冲刺方向了，
            // 那么速度在它自己坐标系里就主要是"前进"，该表达成前倾而不是横向侧倾。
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
                Vector3 localVel = Quaternion.Inverse(turnedRotation) * worldVel;
                float refSpeed = driver != null && driver.Ready && driver.World.Config.BoostSpeed > 1f
                    ? driver.World.Config.BoostSpeed
                    : 22f;
                targetPitch = Mathf.Clamp(localVel.z / refSpeed, -1f, 1f) * maxForwardLeanDegrees;
                targetRoll = -Mathf.Clamp(localVel.x / refSpeed, -1f, 1f) * maxLateralBankDegrees;
            }

            // 后向分量：把前倾翻成后仰（身体跟着走，别出现"脸朝前却往后飞"）
            if (inBoostDash)
            {
                float forwardSign = BoostDashQuantizer.ForwardSign(_sim.DashDirection);
                if (forwardSign < 0f)
                    targetPitch = forwardSign * Mathf.Abs(targetPitch > 0f ? targetPitch : maxForwardLeanDegrees * 0.6f);
            }

            // 俯仰/侧倾/下蹲的平滑系数（朝向是另一套逻辑，见上面 FollowTurnTowards）
            float k = dt > 0f ? 1f - Mathf.Exp(-dt / Mathf.Max(0.01f, leanSmoothTime)) : 1f;

            _leanPitch += (targetPitch - _leanPitch) * k;
            _leanRoll += (targetRoll - _leanRoll) * k;
            float targetCrouch = (_sim.State == FighterState.Land && !_hasAnimator) ? landingCrouchScaleY : 1f;
            _crouchScale += (targetCrouch - _crouchScale) * k;

            transform.position = new Vector3(foot.X, foot.Z, foot.Y);
            transform.rotation = turnedRotation * Quaternion.Euler(_leanPitch, 0f, _leanRoll + turnBank);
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
            // 独立飞行弹丸（如 hibiki_main）由 ProjectileVfxManager 接管视觉，不再画旧直条激光柱
            bool rangedSwing = swing && move.Row.Type == MoveType.Ranged && !move.Row.IsProjectile;
            bool kickTrail = UpdateKickTrails(move);
            bool meleeSwing = swing && move.Row.Type == MoveType.Melee && !kickTrail;

            // 近战打击光效（立花响拳脚三连为金色冲击波/踢击光弧，其余占位军刀为青白刀光）
            _attack.gameObject.SetActive(meleeSwing);
            if (meleeSwing)
            {
                float length = move.Row.HitboxReach;
                string id = move.Row.Id;
                bool isHibikiMelee = id == "hibiki_n1" || id == "hibiki_n2" || id == "hibiki_n3"
                                  || id == "hibiki_s1" || id == "hibiki_s2" || id == "hibiki_s3";
                bool isHibikiFinisher = id == "hibiki_n3" || id == "hibiki_s3";
                _attack.localPosition = new Vector3(0f, move.Row.HitboxHeight, length * 0.5f);
                if (id == "hibiki_n2")
                    _attack.localScale = new Vector3(1.55f, 0.14f, length * 0.78f);
                else if (id == "hibiki_n3")
                    _attack.localScale = new Vector3(0.72f, 0.72f, length * 1.02f);
                else if (id == "hibiki_n1")
                    _attack.localScale = new Vector3(0.42f, 0.36f, length * 0.85f);
                else if (id == "hibiki_s1")
                    _attack.localScale = new Vector3(1.48f, 0.14f, length * 0.78f);
                else if (id == "hibiki_s2")
                    _attack.localScale = new Vector3(1.32f, 0.28f, length * 0.82f);
                else if (id == "hibiki_s3")
                    _attack.localScale = new Vector3(1.76f, 0.34f, length * 0.92f);
                else
                    _attack.localScale = new Vector3(0.22f, 0.16f, length);

                Color bladeColor;
                if (isHibikiMelee)
                {
                    bladeColor = (_sim.HitstopFrames > 0 || landedHitNow || isHibikiFinisher)
                        ? new Color(1f, 0.92f, 0.32f, 1f)
                        : new Color(1f, 0.70f, 0.15f, 1f);
                }
                else
                {
                    bladeColor = (_sim.HitstopFrames > 0 || landedHitNow)
                        ? new Color(1f, 0.85f, 0.25f, 1f)
                        : new Color(0.55f, 0.95f, 1f, 1f);
                }
                SetVfxColor(_attackRenderer, bladeColor);
            }

            // 主射光束（保留 0.14s 渐细残影，并按锁定目标 3D 俯仰指向，干净运行下空挥与命中轨迹一目了然）
            if (rangedSwing)
            {
                _beamTimer = BeamFadeDuration;
                _beamLength = move.Row.HitboxReach;
                _beamHeight = move.Row.HitboxHeight;
                _beamIsSonicWave = move.Row.Id == "hibiki_main";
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
                    float thickness = _beamIsSonicWave
                        ? Mathf.Lerp(0.08f, 0.34f, t)
                        : Mathf.Lerp(0.03f, 0.16f, t);
                    Vector3 muzzleLocal = new Vector3(0f, _beamHeight, 0f);
                    _beamTrail.localPosition = muzzleLocal + _beamLocalDir * (_beamLength * 0.5f);
                    _beamTrail.localRotation = Quaternion.LookRotation(_beamLocalDir, Vector3.up);
                    _beamTrail.localScale = new Vector3(thickness, thickness, _beamLength);
                    Color trailColor = _beamIsSonicWave
                        ? Color.Lerp(new Color(1f, 0.62f, 0.10f, 1f), new Color(1f, 0.96f, 0.45f, 1f), t)
                        : Color.Lerp(new Color(1f, 0.45f, 0.85f, 1f), new Color(1f, 0.95f, 0.45f, 1f), t);
                    SetVfxColor(_beamRenderer, trailColor);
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
            UpdateRainbow(dt);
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
