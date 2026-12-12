using System;
using UnityEngine;
using UnityEngine.InputSystem;
using DSH.Simulation;

namespace DSH.Presentation
{
    /// <summary>
    /// 锁定相机（`S7` / `G2-8` / §5.4）：
    ///   - 有锁定目标时，机位由 `LockCameraSolver` 解算（两人都在画面里），这里只搬运 + 平滑 + 碰撞回退；
    ///   - 没有锁定目标时，退回"背后跟随"的老行为（= 阶段 2 增量 1 的 `CameraFollow`）。
    ///
    /// §5.4 的三条硬规则对应这里的三段代码：
    ///   距离维护  → `LockCameraSolver.DistanceForSeparation`（近拉远、远拉近）
    ///   最小 2.5m → 物理回退之后**再钳一次**，任何参数组合都不许贴脸
    ///   不弹跳    → `LimitStep`（单帧位移上限）+ `SmoothDamp`
    ///
    /// 手感层（2026-12-06 按本家标定锚点重做，见 项目私有标定文档（不入库））：
    ///   ① **分轴阻尼**：水平 0.05s / 垂直 0.02s（本家 FollowDampingTime*）。
    ///      旧实现是全轴一个 0.22s —— 纵向跟随滞后，跳到空中时机会看到镜头"追着往上飘"。
    ///   ② **按速度切档**：静止 3.0 / 低速 1.0 / 中速 10.0 / 高速 20.0（本家 MoveSpeed），
    ///      平滑时间 = 1/响应速度。本家低速反而更惰性：小幅移动不该带动镜头。
    ///   ③ **注视点独立阻尼**：水平 0.1s / 垂直 **0s**（本家 TowardDampingTime*）。
    ///      纵向零延迟是"不晃"的关键，别为了"平滑"给它加时间。
    ///   ④ **Rise/Fall 抬机位**：上升/下落时按垂直速度额外上抬（本家 ZOffset = 10，单位未定）。
    ///   ⑤ **横移滚转**：上限 5°（本家 ZRotate.MaxAngle），冲刺结束后**延迟 0.165s** 再花 **2s** 回正
    ///      （本家 DashEndZRotateRevertDelay / ZRotateRevertDuration）—— 冲刺后那一下镜头惯性就是它。
    ///   ⑥ **震动**：六档表在 `CameraShake`，本组件只负责在最后一步叠上去。
    ///
    /// 相机碰撞只在表现层做：它不影响任何判定（C1），纯粹是"别把镜头塞进墙里"。
    /// </summary>
    [AddComponentMenu("DSH/Lock On Camera")]
    public sealed class LockOnCamera : MonoBehaviour
    {
        [SerializeField, Tooltip("读取锁定状态与机体位姿")]
        private SimulationDriver driver;

        [SerializeField, Tooltip("没有锁定目标时跟随的机体（留空 = 用驱动器里的玩家）")]
        private Transform fallbackTarget;

        [SerializeField, Tooltip("震动组件（同物体上，留空则自动找；都没有就不震）")]
        private CameraShake shake;

        [Header("无锁定时的跟随参数（沿用增量 1 的默认值）")]
        [SerializeField, Min(2.5f)] private float followDistance = 8f;
        [SerializeField, Min(0f)] private float followHeight = 4f;

        [Header("平滑与碰撞")]
        [SerializeField, Min(0.01f), Tooltip("无锁定跟随的 SmoothDamp 平滑时间（秒）")]
        private float smoothTime = 0.22f;

        [SerializeField, Tooltip("相机碰撞的 LayerMask；0 = 不做回退（灰盒可以先关掉）")]
        private LayerMask collisionMask;

        [SerializeField, Min(0f), Tooltip("碰撞回退后留出的余量（米）")]
        private float collisionPadding = 0.3f;

        [SerializeField, Tooltip("S8 硬规则：机-相距离不得低于 2.5m")]
        private float hardMinDistance = 2.5f;

        [SerializeField, Tooltip("无目标时的注视点抬高量")]
        private float lookAtHeight = 1.2f;

        [Header("招式运镜（EXVS 实战克制风，F5 开关）")]
        [SerializeField, Tooltip("是否启用格斗/终结技招式运镜（对标 EXVS 格闘視点変更 ON/OFF，运行期按 F5 切换）")]
        private bool enableMoveCamera = true;

        private Vector3 _velocity;          // 无锁定跟随用（SmoothDamp）
        private float _lookReachVelocity;
        private float _lookReach;
        private Vector3 _appliedShake;
        private float _lookVelocityV;       // 注视点：垂直阻尼

        private Vector3 _lookAt;            // 平滑后的注视点
        private bool _lookAtInitialized;

        // 随驾驶员平移：焦点（胸口）的每帧位移直接加到相机上，不参与平滑
        private Vector3 _prevFocus;
        private bool _focusInitialized;

        private float _roll;
        private float _rollAtDashEnd;   // 冲刺结束那一刻的姿态，回正按它算（幂等，不逐帧累积）
        private bool _wasDashing;
        private float _dashEndedAt = -1000f;

        private Camera _camera;
        private float _baseFov;
        private float _fovKick;

        private float _riseOffset;      // Rise/Fall 垂直偏移的平滑值（落地时不会一帧归零）
        private float _lateralLag;      // 横向 BD/Step 的弹性侧向滞后（米，相机右向为正）
        private Vector3 _appliedLateralLag; // 上一帧实际叠加的侧向平移量（下帧开头扣除，避免回灌进 OrbitTowards）

        // 招式运镜运行态（纯表现层，下帧开头扣除 _appliedMoveOffset 以免污染正常锁定轨）
        private MoveRuntime _trackedMove;
        private bool _trackedMoveLandedHit;
        private bool _trackedMoveSpawnedProjectile;
        private bool _chainedFromHit;
        private MoveCameraPlan _lastMovePlan;
        private float _moveCamWeight;
        private float _moveCamFovOffset;
        private float _moveCamRoll;
        private bool _sideOrbit;
        private float _lastMoveBlendOutSeconds = 0.14f;
        private Vector3 _moveCamPos;
        private Vector3 _moveCamLookAt;
        private bool _moveCamPosInitialized;
        private Vector3 _appliedMoveOffset;

        // G2-6 打击/防御/受击震屏联动（只读模拟层计数，不回写 C1）
        private int _prevPlayerHits;
        private int _prevPlayerBlocks;
        private FighterState _prevPlayerState;
        private bool _combatCountersInitialized;

        /// <summary>当前是否正锁着某个目标（HUD/调试用）。</summary>
        public bool HasLockTarget { get; private set; }

        /// <summary>当前期望机-相斜距（解算结果，HUD 用）。</summary>
        public float CurrentDistance { get; private set; }

        /// <summary>当前注视点权重（0 = 只看自己，1 = 只看目标；HUD 用）。</summary>
        public float CurrentLookAtWeight { get; private set; }

        /// <summary>当前滚转角（度）。</summary>
        public float CurrentRoll => _roll;

        /// <summary>当前跟随档位（HUD 用）。</summary>
        public CameraMoveTier CurrentTier { get; private set; }

        /// <summary>当前 Near ↔ Far 构型混合比（0 = 近身构型，1 = 远距构型；HUD 用）。</summary>
        public float CurrentRigBlend { get; private set; }

        /// <summary>是否开启招式运镜（F5 切换，HUD/调试用）。</summary>
        public bool EnableMoveCamera
        {
            get => enableMoveCamera;
            set => enableMoveCamera = value;
        }

        /// <summary>当前招式运镜混合权重（0..1，HUD 用）。</summary>
        public float MoveCameraWeight => _moveCamWeight;

        /// <summary>当前招式运镜所处阶段（HUD/调试用）。</summary>
        public MoveCameraStage CurrentMoveCameraStage => _lastMovePlan.Stage;

        /// <summary>基础垂直视野（度），供游戏内镜头调试器实时微调。</summary>
        public float BaseFov
        {
            get => _baseFov > 1f ? _baseFov : (_camera != null ? _camera.fieldOfView : 45f);
            set => _baseFov = Mathf.Clamp(value, 20f, 90f);
        }

        /// <summary>当前实际输出垂直 FOV（含冲刺/步进 FOV 冲击）。</summary>
        public float EffectiveFov => _camera != null ? _camera.fieldOfView : BaseFov;

        /// <summary>当前相机俯视角度（度，向下看为正）。</summary>
        public float CurrentPitchDegrees
        {
            get
            {
                float x = transform.eulerAngles.x;
                return x > 180f ? x - 360f : x;
            }
        }

        public void SetTarget(Transform t) => fallbackTarget = t;

        public void SetDriver(SimulationDriver d) => driver = d;

        private void Awake()
        {
            if (shake == null) shake = GetComponent<CameraShake>();
            _camera = GetComponent<Camera>();
            if (_camera != null) _baseFov = _camera.fieldOfView;
        }

        private void LateUpdate()
        {
            Keyboard kb = Keyboard.current;
            if (kb != null && kb.f5Key.wasPressedThisFrame)
            {
                enableMoveCamera = !enableMoveCamera;
                Debug.Log("[DSH] 招式运镜 (F5): " + (enableMoveCamera ? "ON" : "OFF"));
            }

            float dt = Time.deltaTime;
            transform.position -= _appliedShake + _appliedLateralLag + _appliedMoveOffset;
            _appliedShake = Vector3.zero;
            _appliedLateralLag = Vector3.zero;
            _appliedMoveOffset = Vector3.zero;

            // 先衰减震动，再摆相机 —— 顺序固定，不受脚本执行顺序影响
            if (shake != null) shake.Advance(dt);

            if (driver != null && driver.Ready)
            {
                UpdateMoveChainTracker(driver.Player);
                PollCombatShake(driver.Player);
                LateUpdateLocked(dt);
                // FOV 冲击与招式 FOV 叠加（在 LateUpdateLocked 解算完 _lastMovePlan 后执行）
                UpdateFov(dt, driver.World.Config, driver.Player);
            }
            else
            {
                _lastMovePlan = MoveCameraPlan.Inactive;
                _moveCamWeight = 0f;
                _moveCamPosInitialized = false;
                _moveCamRoll = 0f;
                _sideOrbit = false;
                FollowFallback(dt);
            }
        }

        private void UpdateMoveChainTracker(FighterSim player)
        {
            if (player == null || player.State != FighterState.Attack || player.Move == null)
            {
                _trackedMove = null;
                _trackedMoveLandedHit = false;
                _trackedMoveSpawnedProjectile = false;
                _chainedFromHit = false;
                return;
            }

            if (!ReferenceEquals(player.Move, _trackedMove))
            {
                _chainedFromHit = _trackedMove != null && (_trackedMoveLandedHit || _trackedMove.HasLandedHit);
                _trackedMove = player.Move;
                _trackedMoveLandedHit = player.Move.HasLandedHit;
                _trackedMoveSpawnedProjectile = false;
            }
            else if (player.Move.HasLandedHit)
            {
                _trackedMoveLandedHit = true;
            }
        }

        private void PollCombatShake(FighterSim player)
        {
            if (player == null) return;
            if (!_combatCountersInitialized)
            {
                _prevPlayerHits = player.HitsLanded;
                _prevPlayerBlocks = player.Blocks;
                _prevPlayerState = player.State;
                _combatCountersInitialized = true;
                return;
            }

            if (shake != null)
            {
                if (player.HitsLanded > _prevPlayerHits)
                {
                    bool melee = player.Move != null && player.Move.Row.Type == MoveType.Melee;
                    bool isFinisher = player.Move != null
                        && (string.Equals(player.Move.Row.Id, "hibiki_n3", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(player.Move.Row.Id, "hibiki_s3", StringComparison.OrdinalIgnoreCase));
                    shake.Play(isFinisher ? 4 : (melee ? 3 : 1));
                }
                else if (player.Blocks > _prevPlayerBlocks)
                {
                    shake.Play(8);
                }
                else if ((player.State == FighterState.Hitstun || player.State == FighterState.Down)
                         && _prevPlayerState != player.State)
                {
                    shake.Play(2);
                }
                else if (player.Move != null && player.Move.HasSpawnedProjectile && !_trackedMoveSpawnedProjectile)
                {
                    // 主射出弹瞬间的轻微后坐力震动
                    shake.Play(1);
                }
            }

            if (player.Move != null && player.Move.HasSpawnedProjectile)
                _trackedMoveSpawnedProjectile = true;

            _prevPlayerHits = player.HitsLanded;
            _prevPlayerBlocks = player.Blocks;
            _prevPlayerState = player.State;
        }

        /// <summary>
        /// **BD / Step 的 FOV 冲击**：冲刺的"加速感"用视角变化表达，不用滚转。
        ///
        /// 这个做法来自同源项目（`AuroraCircuit/web/mobility-fx.js`）：
        /// 那边主玩法跟随镜头完全不滚，BD 只做 `fov += 1.4 + 1.5·exp(−(t−2)/5)`，
        /// 起手瞬间最大、随后衰减到一个较小的持续值，松手后快回落。
        ///
        /// **上升与回落用不同的时间常数**：升快（0.045s）才有"点火"的冲击力，
        /// 降慢（0.15s）才不会被看成"画面猛地一缩"。同源项目用单一时间常数是因为它的
        /// FOV 幅度小；我们照抄单一时常数，上机得到的就是"又突然回正"。
        /// </summary>
        private void UpdateFov(float dt, SimConfig cfg, FighterSim player)
        {
            if (_camera == null) return;

            float target = 0f;
            if (player.State == FighterState.BoostDash)
            {
                // 起手冲击衰减：第 2 帧最强，之后按 5 帧的时间常数衰减到 1/4 左右
                float ignition = Mathf.Exp(-Mathf.Max(0f, player.StateFrame - 2f) / 5f);
                target = cfg.CameraFovKickBoost * (0.25f + 0.75f * ignition);
            }
            else if (player.State == FighterState.Step)
            {
                target = cfg.CameraFovKickStep;
            }

            float tau = target > _fovKick ? cfg.CameraFovKickTime : cfg.CameraFovKickFallTime;
            float k = 1f - Mathf.Exp(-Mathf.Max(0f, dt) / Mathf.Max(0.001f, tau));
            _fovKick += (target - _fovKick) * k;
            if (_fovKick < 0.001f && target <= 0f) _fovKick = 0f;

            float moveFovTarget = _lastMovePlan.Active ? _lastMovePlan.FovDeltaDeg : 0f;
            float moveFovTau = _lastMovePlan.Active
                ? Mathf.Max(0.025f, _lastMovePlan.BlendInSeconds)
                : Mathf.Max(0.06f, _lastMoveBlendOutSeconds);
            float km = 1f - Mathf.Exp(-Mathf.Max(0f, dt) / moveFovTau);
            _moveCamFovOffset += (moveFovTarget - _moveCamFovOffset) * km;
            if (Mathf.Abs(_moveCamFovOffset) < 0.001f && Mathf.Approximately(moveFovTarget, 0f))
                _moveCamFovOffset = 0f;

            _camera.fieldOfView = Mathf.Clamp(_baseFov + _fovKick + _moveCamFovOffset, 25f, 95f);
        }

        private void LateUpdateLocked(float dt)
        {
            SimConfig cfg = driver.World.Config;
            FighterSim player = driver.Player;
            if (player == null) return;

            Vec3 playerFoot = driver.InterpolatedFoot(0);
            float playerFacing = driver.InterpolatedFacing(0);

            TargetLock lockState = driver.PlayerLock;
            FighterSim target = lockState != null && lockState.HasTarget
                ? driver.FighterAt(lockState.TargetIndex)
                : null;

            HasLockTarget = target != null;

            if (target == null)
            {
                _focusInitialized = false; // 切回锁定分支时重新取基准，避免累积一个巨大的 travel
                _lastMovePlan = MoveCameraPlan.Inactive;
                _moveCamWeight = 0f;
                _moveCamPosInitialized = false;
                _moveCamRoll = 0f;
                _sideOrbit = false;
                FollowFallback(dt);
                return;
            }

            Vec3 targetFoot = driver.InterpolatedFoot(lockState.TargetIndex);

            // ⓪ **随驾驶员平移**（移植自同源项目 AuroraCircuit）：
            //    把"驾驶员胸口这一帧的位移"按 `CameraFocusTravelScale` 加到相机上。
            //    被平滑的只剩"吊臂相对驾驶员的变化"。
            //
            //    为什么不取 1.0：AuroraCircuit 那边机体速度是几 m/s，100% 硬跟没问题；
            //    本项目 BD 22 m/s，完全硬跟会让画面失去任何滞后缓冲，速度感直接炸开
            //    （上机反馈的"镜头惯性太快、飞出去"）。取 0.85 保留轻微惯性，
            //    剩下 15% 由极坐标在后续帧补齐 —— 仍然远好于旧行为的"落后 6 米"。
            Vector3 focusNow = SimulationDriver.ToUnity(playerFoot) + Vector3.up * cfg.ChestHeight;
            Vector3 focusDelta = _focusInitialized ? focusNow - _prevFocus : Vector3.zero;
            if (_focusInitialized)
            {
                Vector3 travel = (focusNow - _prevFocus) * Mathf.Clamp01(cfg.CameraFocusTravelScale);

                // **只跟水平分量**：垂直方向交给 boom 的高度插值 + Rise/Fall 偏移。
                // 落地瞬间 Height 从悬浮高度 0.35m 掉到 0，如果让 travel 直接搬这一下，
                // 相机会在 1 帧内下移 0.35m（掉帧时更多），这是"落地砸镜头"的第一半。
                travel.y = 0f;

                float maxTravel = Mathf.Max(0f, cfg.CameraFocusTravelMaxPerFrame) * (dt * 60f);
                if (maxTravel > 0f && travel.magnitude > maxTravel) travel = travel.normalized * maxTravel;
                transform.position += travel;
            }
            _prevFocus = focusNow;
            _focusInitialized = true;

            // 构型混合比（近身 ↔ 远距）—— 垂直偏移与滚转上限都跟着它走
            float rigBlend = CameraFeel.RigBlend(Vec3.PlanarDistance(playerFoot, targetFoot), cfg);
            CurrentRigBlend = rigBlend;

            // ① Rise/Fall：上升或下落时按垂直速度额外抬机位（本家 ZOffset；Far 的 Fall 是 Rise 的 1.5 倍）。
            //    **必须过一道时间平滑**：落地瞬间 VerticalSpeed 被清零，原始值会一帧归零（0.5~1.2m），
            //    配合 0.02s 的垂直阻尼就是"相机往下砸一米" —— 这是"落地突然回正"的第二半。
            float rawOffset = CameraFeel.VerticalOffsetFor(player.VerticalSpeed, rigBlend, cfg);
            _riseOffset = CameraFeel.DampTowards(_riseOffset, rawOffset, dt, cfg.CameraRiseOffsetSmoothTime);
            float verticalOffset = _riseOffset;

            LockCameraPlan plan = LockCameraSolver.Solve(playerFoot, playerFacing, targetFoot, verticalOffset, cfg);
            CurrentDistance = plan.Distance;
            CurrentLookAtWeight = plan.LookAtWeight;

            Vector3 anchor = SimulationDriver.ToUnity(playerFoot) + Vector3.up * cfg.LockCameraAnchorHeight;
            Vector3 plannedPosition = SimulationDriver.ToUnity(plan.Position);
            Vector3 desired = ResolveCollision(anchor, plannedPosition);

            // §5.4：最小 2.5m —— 碰撞回退可能把相机顶到脸上，这里再钳一次
            Vector3 playerChest = SimulationDriver.ToUnity(playerFoot) + Vector3.up * cfg.ChestHeight;
            Vector3 offset = desired - playerChest;
            float minDistance = Mathf.Max(hardMinDistance, 2.5f);
            if (offset.magnitude < minDistance)
                desired = offset.sqrMagnitude > 1e-6f
                    ? playerChest + offset.normalized * minDistance
                    : playerChest - Vector3.forward * minDistance;

            // ③ 极坐标跟随：绕注视点锚走弧，方位角单独限速
            Vector3 position = OrbitTowards(anchor, desired, dt, cfg, player);

            // ④ 单帧位移上限：切目标瞬间不许一步跳过去（§5.4「速度不突变」）
            Vec3 currentLogic = SimulationDriver.ToLogic(transform.position);
            Vec3 orbitLogic = SimulationDriver.ToLogic(position);
            position = SimulationDriver.ToUnity(
                LockCameraSolver.LimitStep(currentLogic, orbitLogic, cfg.LockCameraMaxStepPerFrame * (dt * 60f)));

            // ⑤ 横移滚转（主玩法 0°；保留管线供演出扩展）+ 横向弹性滞后（EXVS2IB 实测 ±7% 屏幕偏置）
            UpdateRoll(dt, cfg, player, rigBlend);

            // ⑥ 注视点 + 横向滞后叠加（下帧开头扣除避免回灌）+ 视线始终锚向 lookAt 防止目标出画
            Vector3 lookAt = OrbitLookAt(anchor, plannedPosition, position, SimulationDriver.ToUnity(plan.LookAt), dt, cfg);
            Vector3 baseDirection = lookAt - position;
            Vector3 planarForward = Vector3.ProjectOnPlane(baseDirection, Vector3.up);
            if (planarForward.sqrMagnitude > 1e-6f)
            {
                Vector3 planarRight = Vector3.Cross(Vector3.up, planarForward.normalized);
                Vector3 velocity = new Vector3(player.Velocity.X, 0f, player.Velocity.Y);
                float lateral = Vector3.Dot(velocity, planarRight);
                float targetLag = CameraFeel.LateralLagTarget(lateral, cfg);
                _lateralLag = CameraFeel.DampTowards(_lateralLag, targetLag, dt, cfg.CameraLateralLagSmoothTime);
                _appliedLateralLag = planarRight * _lateralLag;
            }

            // ⑦ 招式运镜叠加（纯表现层，走完与主镜头一致的碰撞回退 + 2.5m 硬底 + 防穿地）
            MoveCameraPlan movePlan = MoveCameraSolver.Evaluate(
                enableMoveCamera, player, playerFoot, playerFacing, targetFoot, _chainedFromHit, cfg);
            _lastMovePlan = movePlan;
            if (movePlan.Active && movePlan.HasPoseOverride)
            {
                _sideOrbit = player.Move != null && player.Move.SideSign != 0;
                _lastMoveBlendOutSeconds = Mathf.Max(0.05f, movePlan.BlendOutSeconds);
                Vector3 rawMovePos = SimulationDriver.ToUnity(movePlan.Position);
                Vector3 movePos = ResolveCollision(anchor, rawMovePos);
                Vector3 moveOff = movePos - playerChest;
                if (moveOff.magnitude < minDistance)
                    movePos = moveOff.sqrMagnitude > 1e-6f
                        ? playerChest + moveOff.normalized * minDistance
                        : playerChest - Vector3.forward * minDistance;
                if (movePos.y < MoveCameraSolver.MinFloorClearance)
                    movePos.y = MoveCameraSolver.MinFloorClearance;

                Vector3 moveLook = SimulationDriver.ToUnity(movePlan.LookAt);
                if (!_moveCamPosInitialized || _moveCamWeight < 0.01f)
                {
                    _moveCamPos = movePos;
                    _moveCamLookAt = moveLook;
                    _moveCamPosInitialized = true;
                }
                else
                {
                    // 横格机位已按逻辑帧走弧，缩短二次滤波，保留命中顿帧内的拉远。
                    float tau = _sideOrbit ? 0.028f : 0.045f;
                    float followK = 1f - Mathf.Exp(-Mathf.Max(0f, dt) / tau);
                    _moveCamPos = Vector3.Lerp(_moveCamPos, movePos, followK);
                    _moveCamLookAt = Vector3.Lerp(_moveCamLookAt, moveLook, followK);
                }

                float inK = 1f - Mathf.Exp(-Mathf.Max(0f, dt) / Mathf.Max(0.02f, movePlan.BlendInSeconds));
                _moveCamWeight = Mathf.Lerp(_moveCamWeight, 1f, inK);
            }
            else if (_moveCamWeight > 0f)
            {
                // 取消时带走旧机位，避免虹 Step 或 BD 后还盯着原地。
                if (_sideOrbit)
                {
                    _moveCamPos += focusDelta;
                    _moveCamLookAt += focusDelta;
                }
                float exitTime = _sideOrbit && (player.IsRainbowStep || player.State == FighterState.BoostDash)
                    ? 0.055f : _lastMoveBlendOutSeconds;
                float outK = 1f - Mathf.Exp(-Mathf.Max(0f, dt) / Mathf.Max(0.05f, exitTime));
                _moveCamWeight = Mathf.Lerp(_moveCamWeight, 0f, outK);
                if (_moveCamWeight < 0.005f)
                {
                    _moveCamWeight = 0f;
                    _moveCamPosInitialized = false;
                }
            }

            if (_moveCamWeight > 0.001f)
                _appliedLateralLag *= (1f - _moveCamWeight);

            Vector3 baseFinalPosition = position + _appliedLateralLag;
            Vector3 finalPosition = _moveCamWeight > 0.001f && _moveCamPosInitialized
                ? Vector3.Lerp(baseFinalPosition, _moveCamPos, _moveCamWeight)
                : baseFinalPosition;
            if (_sideOrbit && _moveCamWeight > 0.001f)
            {
                // 换侧插值后的弦可能比起终点更贴身，最终机位再检查一次。
                finalPosition = ResolveCollision(anchor, finalPosition);
                Vector3 arm = finalPosition - playerChest;
                if (arm.sqrMagnitude < minDistance * minDistance)
                    finalPosition = playerChest + (arm.sqrMagnitude > 1e-6f ? arm.normalized : -transform.forward) * minDistance;
                finalPosition.y = Mathf.Max(finalPosition.y, MoveCameraSolver.MinFloorClearance);
            }
            _appliedMoveOffset = finalPosition - baseFinalPosition;

            Vector3 finalLookAt = _moveCamWeight > 0.001f && _moveCamPosInitialized
                ? Vector3.Lerp(lookAt, _moveCamLookAt, _moveCamWeight)
                : lookAt;

            Vector3 lookDirection = finalLookAt - finalPosition;
            if (lookDirection.sqrMagnitude < 1e-8f) lookDirection = transform.forward; // 重合时别让 LookRotation 报零向量
            Quaternion rotation = Quaternion.LookRotation(lookDirection, Vector3.up);

            float shakeRoll = shake != null ? shake.RollDegrees : 0f;
            float bankK = 1f - Mathf.Exp(-Mathf.Max(0f, dt) / 0.045f);
            _moveCamRoll = Mathf.Lerp(_moveCamRoll, movePlan.RollDeg, bankK);
            rotation *= Quaternion.Euler(0f, 0f, _roll + shakeRoll + _moveCamRoll * _moveCamWeight);

            transform.rotation = rotation;
            _appliedShake = shake != null ? rotation * shake.LocalOffset : Vector3.zero;
            transform.position = finalPosition + _appliedShake;
        }

        /// <summary>
        /// **极坐标跟随**（移植自同源项目 AuroraCircuit 的锁定分支）。
        ///
        /// 把相机相对**注视点锚**的位置拆成三个量分别逼近目标：
        ///   - 方位角（绕 yaw）：指数逼近 + **限角速度** `CameraYawTurnDegreesPerSecond`
        ///   - 水平半径：指数逼近（时间常数用速度档位，本家 MoveSpeed）
        ///   - 高度：指数逼近（`CameraFollowDampingVertical`，本家 0.02s 很快）
        ///
        /// 为什么不用直角坐标插值：切目标、或者对手从身边绕到背后时，"远离目标"的方向会突然翻转，
        /// 直角插值会让相机沿一条**穿过玩家身体**的直线过去；极坐标是绕弧走，构图不塌。
        /// 方位角限速则是为了"绕背"那一刻不要把镜头甩出去 —— 角速度比线速度更容易让人晕。
        /// </summary>
        private Vector3 OrbitTowards(Vector3 anchor, Vector3 desired, float dt, SimConfig cfg, FighterSim player)
        {
            if (dt <= 0f) return transform.position;

            Vector3 current = transform.position;

            float planarSpeed = player.Velocity.Length;
            CurrentTier = CameraFeel.TierFor(planarSpeed, cfg);

            float tau = CameraFeel.PositionSmoothTime(CurrentTier, cfg);
            float k = 1f - Mathf.Exp(-dt / Mathf.Max(0.001f, tau));
            float maxTurn = Mathf.Max(0f, cfg.CameraYawTurnDegreesPerSecond) * Mathf.Deg2Rad * dt;

            // 水平面做极坐标（方位角限速 + 半径插值），垂直方向单独指数逼近
            Vec2 curRel = new Vec2(current.x - anchor.x, current.z - anchor.z);
            Vec2 desRel = new Vec2(desired.x - anchor.x, desired.z - anchor.z);
            Vec2 planar = CameraFeel.OrbitStep(curRel, desRel, k, maxTurn);

            float verticalTau = Mathf.Max(0.001f, CameraFeel.VerticalFollowDampingFor(player.State, cfg));
            float kv = 1f - Mathf.Exp(-dt / verticalTau);
            float y = Mathf.Lerp(current.y, desired.y, kv);

            return new Vector3(anchor.x + planar.X, y, anchor.z + planar.Y);
        }

        // 在当前悬臂坐标系里取注视点。即使新目标在正后方，视线和机位也会走同一段弧。
        private Vector3 OrbitLookAt(Vector3 anchor, Vector3 planned, Vector3 position, Vector3 aim,
            float dt, SimConfig cfg)
        {
            Vector3 plannedArm = Vector3.ProjectOnPlane(planned - anchor, Vector3.up);
            Vector3 actualArm = Vector3.ProjectOnPlane(position - anchor, Vector3.up);
            Vector3 reach = Vector3.ProjectOnPlane(aim - anchor, Vector3.up);
            if (!_lookAtInitialized)
            {
                _lookReach = reach.magnitude;
                _lookAt = aim;
                _lookAtInitialized = true;
            }
            _lookReach = Mathf.SmoothDamp(_lookReach, reach.magnitude, ref _lookReachVelocity,
                cfg.CameraLookAtDampingHorizontal, Mathf.Infinity, dt);
            float y = cfg.CameraLookAtDampingVertical <= 0f ? aim.y :
                Mathf.SmoothDamp(_lookAt.y, aim.y, ref _lookVelocityV, cfg.CameraLookAtDampingVertical, Mathf.Infinity, dt);
            Vec2 direction = CameraFeel.AimAlongOrbit(new Vec2(reach.x, reach.z).Normalized,
                new Vec2(plannedArm.x, plannedArm.z), new Vec2(actualArm.x, actualArm.z));
            Vector3 point = anchor + new Vector3(direction.X, 0f, direction.Y) * _lookReach;
            point.y = y;

            // 留出机身上下缘：高低差过大时，限住相对自机胸口的俯仰角。
            if (_camera != null)
            {
                Vector3 chest = anchor + Vector3.up * (cfg.ChestHeight - cfg.LockCameraAnchorHeight);
                Vector3 toChest = chest - position;
                float chestPitch = Mathf.Atan2(toChest.y, Vector3.ProjectOnPlane(toChest, Vector3.up).magnitude);
                float depth = Vector3.ProjectOnPlane(point - position, Vector3.up).magnitude;
                float pitch = Mathf.Atan2(point.y - position.y, depth);
                float margin = _camera.fieldOfView * Mathf.Deg2Rad * 0.32f;
                float limited = Mathf.Clamp(pitch, chestPitch - margin, chestPitch + margin);
                if (limited != pitch) point.y = position.y + Mathf.Tan(limited) * depth;
            }
            _lookAt.y = y;
            return point;
        }

        /// <summary>
        /// 横移滚转：冲刺期间快速跟上目标角；冲刺结束后先保持 `CameraRollRevertDelay` 秒，
        /// 再用 `CameraRollRevertDuration` 秒回正（本家 ZRotateRevert*）。
        /// 上限跟着构型走：近身 10°（本家 Near）、远距 5°（本家 Far）。
        /// </summary>
        private void UpdateRoll(float dt, SimConfig cfg, FighterSim player, float rigBlend)
        {
            bool dashing = player.State == FighterState.BoostDash || player.State == FighterState.Boost;
            if (_wasDashing && !dashing)
            {
                _dashEndedAt = Time.time;
                _rollAtDashEnd = _roll; // 锁定这一刻的姿态：之后按"从它出发、smoothstep 归零"算
            }
            _wasDashing = dashing;

            if (dashing)
            {
                Vector3 velocity = new Vector3(player.Velocity.X, 0f, player.Velocity.Y);
                float lateral = Vector3.Dot(velocity, transform.right);
                float targetRoll = CameraFeel.RollDegreesFor(lateral, rigBlend, cfg);
                _roll = CameraFeel.RollFollowStep(_roll, targetRoll, dt, cfg);
                return;
            }

            // 幂等：直接由"距冲刺结束多久"算当前角度，不依赖上一帧（掉帧也不会改回正进度）
            _roll = CameraFeel.RollRevertAt(_rollAtDashEnd, Time.time - _dashEndedAt, cfg);
        }

        /// <summary>无锁定：老规矩，站在机体背后（手感参数照旧，不套锁定构型）。</summary>
        private void FollowFallback(float dt)
        {
            // 滚转与侧向滞后归零走平滑，不硬置 0
            _roll = dt > 0f ? Mathf.MoveTowards(_roll, 0f, 90f * dt) : 0f;
            _lateralLag = dt > 0f ? Mathf.MoveTowards(_lateralLag, 0f, 6f * dt) : 0f;

            _focusInitialized = false;
            _lookReach = 0f;
            _lookReachVelocity = 0f;
            _lookVelocityV = 0f;
            Transform t = fallbackTarget;
            if (t == null && driver != null && driver.Player != null)
            {
                Vec3 logicFoot = driver.InterpolatedFoot(0);
                Vector3 foot = SimulationDriver.ToUnity(logicFoot);
                // 与 FighterView 同一套换算：yaw = 90° - facing，前向 = yaw 旋转后的 +Z
                float yaw = FighterView.YawFromFacing(driver.InterpolatedFacing(0));
                Vector3 forward = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
                Vector3 desired = foot - forward * Mathf.Max(followDistance, 2.5f) + Vector3.up * followHeight;
                transform.position = Vector3.SmoothDamp(transform.position, desired, ref _velocity, smoothTime);
                Vector3 target = foot + Vector3.up * lookAtHeight;
                _lookAt = target;
                _lookAtInitialized = true;
                transform.LookAt(target);
                HasLockTarget = false;
                CurrentTier = CameraMoveTier.Idle;
                return;
            }

            if (t == null) return;

            float d = Mathf.Max(followDistance, 2.5f);
            Vector3 fallbackDesired = t.position - t.forward * d + Vector3.up * followHeight;
            transform.position = Vector3.SmoothDamp(transform.position, fallbackDesired, ref _velocity, smoothTime);
            Vector3 look = t.position + Vector3.up * lookAtHeight;
            _lookAt = look;
            _lookAtInitialized = true;
            transform.LookAt(look);
            HasLockTarget = false;
            CurrentTier = CameraMoveTier.Idle;
        }

        /// <summary>从注视点向期望机位打一条射线，撞到东西就把相机拉到撞点前方。</summary>
        private Vector3 ResolveCollision(Vector3 lookAt, Vector3 desired)
        {
            if (collisionMask.value == 0) return desired;

            Vector3 dir = desired - lookAt;
            float length = dir.magnitude;
            if (length <= 1e-4f) return desired;

            if (Physics.SphereCast(lookAt, 0.2f, dir.normalized, out RaycastHit hit, length,
                    collisionMask, QueryTriggerInteraction.Ignore))
            {
                return lookAt + dir.normalized * Mathf.Max(hit.distance - collisionPadding, hardMinDistance);
            }
            return desired;
        }
    }
}
