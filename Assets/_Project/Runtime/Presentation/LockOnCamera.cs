using UnityEngine;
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

        private Vector3 _velocity;          // 无锁定跟随用
        private Vector3 _followVelocityH;   // 锁定：水平阻尼
        private float _followVelocityV;     // 锁定：垂直阻尼
        private Vector3 _lookVelocityH;     // 注视点：水平阻尼
        private float _lookVelocityV;       // 注视点：垂直阻尼

        private Vector3 _lookAt;            // 平滑后的注视点
        private bool _lookAtInitialized;

        private float _roll;
        private bool _wasDashing;
        private float _dashEndedAt = -1000f;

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

        public void SetTarget(Transform t) => fallbackTarget = t;

        public void SetDriver(SimulationDriver d) => driver = d;

        private void Awake()
        {
            if (shake == null) shake = GetComponent<CameraShake>();
        }

        private void LateUpdate()
        {
            float dt = Time.deltaTime;

            // 先衰减震动，再摆相机 —— 顺序固定，不受脚本执行顺序影响
            if (shake != null) shake.Advance(dt);

            if (driver != null && driver.Ready) LateUpdateLocked(dt);
            else FollowFallback(dt);
        }

        private void LateUpdateLocked(float dt)
        {
            SimConfig cfg = driver.World.Config;
            FighterSim player = driver.Player;
            if (player == null) return;

            Vec3 playerFoot = new Vec3(player.Position.X, player.Position.Y, player.Height);

            TargetLock lockState = driver.PlayerLock;
            FighterSim target = lockState != null && lockState.HasTarget
                ? driver.FighterAt(lockState.TargetIndex)
                : null;

            HasLockTarget = target != null;

            if (target == null)
            {
                FollowFallback(dt);
                return;
            }

            Vec3 targetFoot = new Vec3(target.Position.X, target.Position.Y, target.Height);

            // 构型混合比（近身 ↔ 远距）—— 垂直偏移与滚转上限都跟着它走
            float rigBlend = CameraFeel.RigBlend(Vec3.PlanarDistance(playerFoot, targetFoot), cfg);
            CurrentRigBlend = rigBlend;

            // ① Rise/Fall：上升或下落时按垂直速度额外抬机位（本家 ZOffset；Far 的 Fall 是 Rise 的 1.5 倍）
            float verticalOffset = CameraFeel.VerticalOffsetFor(player.VerticalSpeed, rigBlend, cfg);

            LockCameraPlan plan = LockCameraSolver.Solve(playerFoot, player.Facing, targetFoot, verticalOffset, cfg);
            CurrentDistance = plan.Distance;
            CurrentLookAtWeight = plan.LookAtWeight;

            // ② 注视点：独立分轴阻尼（水平 0.1s / 垂直 0s）
            Vector3 rawLookAt = SimulationDriver.ToUnity(plan.LookAt);
            Vector3 lookAt = SmoothLookAt(rawLookAt, dt, cfg);

            Vector3 desired = ResolveCollision(lookAt, SimulationDriver.ToUnity(plan.Position));

            // §5.4：最小 2.5m —— 碰撞回退可能把相机顶到脸上，这里再钳一次
            Vector3 playerChest = SimulationDriver.ToUnity(playerFoot) + Vector3.up * cfg.ChestHeight;
            Vector3 offset = desired - playerChest;
            float minDistance = Mathf.Max(hardMinDistance, 2.5f);
            if (offset.magnitude < minDistance)
                desired = offset.sqrMagnitude > 1e-6f
                    ? playerChest + offset.normalized * minDistance
                    : playerChest - Vector3.forward * minDistance;

            // ③ 单帧位移上限：切目标瞬间不许一步跳过去（§5.4「速度不突变」）
            Vec3 currentLogic = SimulationDriver.ToLogic(transform.position);
            Vec3 desiredLogic = SimulationDriver.ToLogic(desired);
            Vec3 limitedLogic = LockCameraSolver.LimitStep(
                currentLogic, desiredLogic, cfg.LockCameraMaxStepPerFrame);
            Vector3 limited = SimulationDriver.ToUnity(limitedLogic);

            // ④ 分轴 SmoothDamp：按速度切档决定阻尼（本家 MoveSpeed）
            Vector3 position = SmoothPosition(limited, dt, cfg, player);

            // ⑤ 横移滚转（冲刺结束后延迟回正；上限按 Near 10° / Far 5° 插值）
            UpdateRoll(dt, cfg, player, rigBlend);

            // ⑥ 震动叠加 + 写回
            Vector3 lookDirection = lookAt - position;
            if (lookDirection.sqrMagnitude < 1e-8f) lookDirection = transform.forward; // 重合时别让 LookRotation 报零向量
            Quaternion rotation = Quaternion.LookRotation(lookDirection, Vector3.up);

            float shakeRoll = shake != null ? shake.RollDegrees : 0f;
            rotation *= Quaternion.Euler(0f, 0f, _roll + shakeRoll);

            transform.rotation = rotation;
            transform.position = position + (shake != null ? rotation * shake.LocalOffset : Vector3.zero);
        }

        /// <summary>
        /// 位置平滑（分轴）。水平阻尼由**速度档位**决定（本家 MoveSpeed：静止 3.0 / 低速 1.0 /
        /// 中速 10.0 / 高速 20.0，平滑时间 = 1/响应速度），垂直固定用 `CameraFollowDampingVertical`。
        ///
        /// 注意：档位阻尼是**直接用的**，不再和 `CameraFollowDampingHorizontal` 取小 ——
        /// 那两个是两条不同的路径（MoveSpeed 管跟随位移，FollowDampingTime 管别的层），
        /// 取 min 会把中速档（0.1s）悄悄压成高速档（0.05s），档位就白设了。
        /// </summary>
        private Vector3 SmoothPosition(Vector3 desired, float dt, SimConfig cfg, FighterSim player)
        {
            if (dt <= 0f) return transform.position;

            float planarSpeed = player.Velocity.Length;
            CurrentTier = CameraFeel.TierFor(planarSpeed, cfg);

            float horizontal = CameraFeel.PositionSmoothTime(CurrentTier, cfg);
            float vertical = cfg.CameraFollowDampingVertical;

            Vector3 current = transform.position;
            Vector3 currentH = new Vector3(current.x, 0f, current.z);
            Vector3 desiredH = new Vector3(desired.x, 0f, desired.z);

            currentH = Vector3.SmoothDamp(currentH, desiredH, ref _followVelocityH, Mathf.Max(0.001f, horizontal));
            float y = Mathf.SmoothDamp(current.y, desired.y, ref _followVelocityV, Mathf.Max(0.001f, vertical));

            return new Vector3(currentH.x, y, currentH.z);
        }

        /// <summary>注视点平滑：水平 0.1s、垂直 0s（本家纵向零延迟，别加时间否则晃）。</summary>
        private Vector3 SmoothLookAt(Vector3 desired, float dt, SimConfig cfg)
        {
            if (!_lookAtInitialized || dt <= 0f)
            {
                _lookAt = desired;
                _lookAtInitialized = true;
                return _lookAt;
            }

            Vector3 currentH = new Vector3(_lookAt.x, 0f, _lookAt.z);
            Vector3 desiredH = new Vector3(desired.x, 0f, desired.z);
            currentH = Vector3.SmoothDamp(currentH, desiredH, ref _lookVelocityH,
                Mathf.Max(0.001f, cfg.CameraLookAtDampingHorizontal));

            float y = cfg.CameraLookAtDampingVertical <= 0f
                ? desired.y
                : Mathf.SmoothDamp(_lookAt.y, desired.y, ref _lookVelocityV,
                    Mathf.Max(0.001f, cfg.CameraLookAtDampingVertical));

            _lookAt = new Vector3(currentH.x, y, currentH.z);
            return _lookAt;
        }

        /// <summary>
        /// 横移滚转：冲刺期间快速跟上目标角；冲刺结束后先保持 `CameraRollRevertDelay` 秒，
        /// 再用 `CameraRollRevertDuration` 秒回正（本家 ZRotateRevert*）。
        /// 上限跟着构型走：近身 10°（本家 Near）、远距 5°（本家 Far）。
        /// </summary>
        private void UpdateRoll(float dt, SimConfig cfg, FighterSim player, float rigBlend)
        {
            bool dashing = player.State == FighterState.BoostDash || player.State == FighterState.Boost;
            if (_wasDashing && !dashing) _dashEndedAt = Time.time;
            _wasDashing = dashing;

            if (dashing)
            {
                Vector3 velocity = new Vector3(player.Velocity.X, 0f, player.Velocity.Y);
                float lateral = Vector3.Dot(velocity, transform.right);
                float targetRoll = CameraFeel.RollDegreesFor(lateral, rigBlend, cfg);
                _roll = CameraFeel.RollFollowStep(_roll, targetRoll, dt, cfg);
                return;
            }

            float sinceDashEnd = Time.time - _dashEndedAt;
            _roll = CameraFeel.RollRevertStep(_roll, dt, sinceDashEnd, cfg);
        }

        /// <summary>无锁定：老规矩，站在机体背后（手感参数照旧，不套锁定构型）。</summary>
        private void FollowFallback(float dt)
        {
            // 滚转归零走平滑，不硬置 0：硬置会让"丢锁 → 再锁"的瞬间跳 5°
            _roll = dt > 0f ? Mathf.MoveTowards(_roll, 0f, 90f * dt) : 0f;

            Transform t = fallbackTarget;
            if (t == null && driver != null && driver.Player != null)
            {
                FighterSim p = driver.Player;
                Vector3 foot = new Vector3(p.Position.X, p.Height, p.Position.Y);
                // 与 FighterView 同一套换算：yaw = 90° - facing，前向 = yaw 旋转后的 +Z
                float yaw = FighterView.YawFromFacing(p.Facing);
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
