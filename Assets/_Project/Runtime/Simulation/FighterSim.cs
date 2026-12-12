using System;
using System.Collections.Generic;

namespace DSH.Simulation
{
    /// <summary>
    /// 一帧的行动意图：把「按下 / 按住 / 方向」三样东西一起传，避免各处理函数自己去读 InputFrame
    /// （那样会在取消窗口、缓冲补发的地方各写一套判断，两套一定会漂）。
    /// </summary>
    public readonly struct Intent
    {
        public readonly InputButtons Pressed;
        public readonly InputButtons Held;
        public readonly Vec2 Stick;

        public Intent(InputButtons pressed, InputButtons held, Vec2 stick)
        {
            Pressed = pressed;
            Held = held;
            Stick = stick;
        }

        public bool PressedAny(InputButtons b) => (Pressed & b) != 0;
        public bool HeldAny(InputButtons b) => (Held & b) != 0;
        public bool HasDirection => Stick.SqrLength > 0f;
    }

    /// <summary>
    /// 单台机体的逻辑模拟（阶段 2 核心：状态机 + 帧数据驱动 + 移动气槽）。
    ///
    /// 三条硬约束在代码里的样子：
    ///   C1/C2 —— 这里一行引擎代码都没有；时间只按整数帧推进，方法签名里不存在 dt。
    ///   C3    —— 每秒→每帧换算与三角函数一律走 MechMath，业务里没有裸 ÷60。
    ///   C4    —— 相位不存字段：MoveRuntime.Frame 是唯一状态量，相位由 MoveRow.PhaseAt 算出来。
    ///
    /// 判定框（G2-4/G2-5）与锁定（G2-8）不在本文件：它们读这里的状态，不写这里的状态。
    /// </summary>
    public sealed class FighterSim
    {
        private readonly SimConfig _cfg;
        private readonly InputBuffer _buffer;
        private readonly MoveSet _moves;
        private readonly Dictionary<string, int> _ammoLeft = new Dictionary<string, int>();
        private readonly Dictionary<string, int> _reloadFrames = new Dictionary<string, int>();
        private readonly Dictionary<string, int> _cooldownUntilTick = new Dictionary<string, int>();

        private Vec2 _prevStick;
        private bool _newDirection;
        private bool _hasLastTap;
        private int _lastTapTick = int.MinValue;
        private sbyte _lastTapX;
        private sbyte _lastTapY;
        private int _landStunFrames;

        /// <summary>
        /// 本次着地硬直是从哪一帧开始的。用来给输入冻结划下界：
        /// 只有**硬直开始之后**按的键才享受"不计时"，硬直之前（含空中）按的键照常过期。
        /// 少了这个下界，空中连点两下跳跃会在落地硬直结束后自动补发一次（`PROCESS.md` §10 v2.4）。
        /// </summary>
        private int _landStartedAt = int.MinValue;

        /// <summary>上一次 BD 结束的帧号（用于「BD 后 12F 不能 Step」）。初值取极小值避免相减溢出。</summary>
        private int _boostDashEndedAt = int.MinValue / 2;

        // ===== BD 方向（各向 BD，见 项目私有标定文档（不入库） §2）=====
        //
        // 位移方向与机体朝向是**两个量**：本家 BD 是「机体朝目标、往摇杆方向飞」（锁定时的侧移 BD），
        // 把它们合并成一个 `Facing` 会让锁定期只能朝目标冲，所谓"各向 BD"就没了。
        /// <summary>本次 BD 的**位移方向**（世界弧度）。起手时取摇杆方向，之后按 60°/帧收向新摇杆方向。</summary>
        private float _dashFacing;

        /// <summary>
        /// 本次 BD 的**方向基准轴**：起手那一刻的瞄准轴，BD 期间不再刷新。
        ///
        /// 为什么必须冻结：摇杆方向是"相对瞄准轴"算的，而瞄准轴是"从自己指向目标"。贴近敌机时
        /// 这两件事会互相喂 —— 你一帧飞 0.367m，在 0.6m 距离上等于把目标方向转过去 30°/帧，
        /// `_dashFacing` 于是每帧打满 60° 转向去追一个自己撑起来的目标，最后变成
        /// **绕着敌机快速公转**（实测 60 帧绕 51 rad ≈ 8 圈，现象就是"贴脸 BD 在转圈"）。
        /// 冻结成"起手时的轴"之后，推前就是朝那一刻的目标方向一路飞过去（贴着敌机掠过），
        /// BD 中途推左右仍按这个固定轴转向（BDC 变向照旧）。
        /// </summary>
        private float _dashReferenceAxis;

        /// <summary>本次 BD 的量化方向（8 向）。用于判断"方向变了没有"（变向再喷）与后向惩罚。</summary>
        private StepDir _dashDir;

        /// <summary>本次 BD 的动画方向组（本家 9 组之一）。逻辑不用它判定，只给表现层选动作。</summary>
        private DashGroup _dashGroup = DashGroup.Ground;

        /// <summary>连续后向 BD 的次数（惩罚累进用，非后向 BD 或落地清零）。</summary>
        private int _backDashStreak;

        /// <summary>锁定系统写进来的瞄准轴与目标三维脚底坐标（`S7`）。本类**只读**它，不决定目标是谁。</summary>
        private bool _hasLockTarget;
        private float _lockFacing;
        private bool _hasLockTargetPos;
        private Vec3 _lockTargetFoot;

        /// <summary>本机体已推进的逻辑帧数（不含 hitstop 冻结的帧）。</summary>
        public int ElapsedFrames { get; private set; }
        public Vec2 Position { get; private set; }
        public float Height { get; private set; }
        public float Facing { get; private set; }
        public Vec2 Velocity { get; private set; }

        /// <summary>当前自由升降的摇杆世界方向。表现层据此转身，锁定瞄准轴独立。</summary>
        public Vec2 AirSteerDirection =>
            (State == FighterState.Jump || State == FighterState.Fall) && _prevStick.SqrLength > 0f
                ? WorldDirection(_prevStick) : Vec2.Zero;

        public float VerticalSpeed { get; private set; }
        public FighterState State { get; private set; } = FighterState.Idle;
        public int StateFrame { get; private set; }
        public int HitsLanded { get; internal set; }
        public int DamageDealt { get; internal set; }
        public int Blocks { get; internal set; }
        public int ConsecutiveDodges { get; internal set; }
        public int HitToBoostCancels { get; private set; }
        private bool _rainbow;
        private bool _queuedMelee;
        private Vec2 _queuedStick;
        public bool IsRainbowStep => State == FighterState.Step && _rainbow;
        public int RainbowCount { get; private set; }
        public int HitToStepCancels { get; private set; }

        public int HitstopFrames { get; private set; }
        public int HitstunFrames { get; private set; }
        public int DownFrames { get; private set; }
        public bool Invulnerable { get; private set; }

        /// <summary>当前是否处于「格斗被对方 Guard 弹开」的特殊不可取消硬直中。</summary>
        public bool InGuardRecoil { get; private set; }
        public BoostTank Boost { get; }
        public MoveRuntime Move { get; private set; }
        public MoveSet Moves => _moves;

        /// <summary>
        /// 队伍编号（阶段 2 全是 -1 = 不分组）。锁定的"队友不可锁"判定只在两边都 ≥ 0 时生效，
        /// 这样 1v1 灰盒（两台都不分组）能互相锁定，2v2 时再填真队伍号。
        /// </summary>
        public int Team { get; }

        /// <summary>是否仍在场上。阶段 2 没有伤害与复活循环，这个标志由判定/AI 侧调用，锁定用。</summary>
        public bool Alive { get; private set; } = true;

        /// <summary>锁定系统是否给了瞄准轴（`HasLockTarget = false` 时机体回到"朝向随移动"）。</summary>
        public bool HasLockTarget => _hasLockTarget;

        /// <summary>瞄准轴（自身 → 锁定目标，弧度）。没有锁定时等于自身朝向。</summary>
        public float LockFacing => _hasLockTarget ? _lockFacing : Facing;

        /// <summary>本次 BD 的量化方向（8 向）。非 BD/DashEnd 期间是上一次的值。</summary>
        public StepDir DashDirection => _dashDir;

        /// <summary>本次 BD 的动画方向组（本家 P1/P1L/…/PNW 九组）。给表现层选动画，不参与判定。</summary>
        public DashGroup CurrentDashGroup => _dashGroup;

        /// <summary>本次 BD 的位移方向（世界弧度）。锁定时它可能不等于 `Facing` —— 那是侧移 BD。</summary>
        public float DashFacing => _dashFacing;

        /// <summary>连续后向 BD 次数（训练 HUD / 断言用）。</summary>
        public int BackDashStreak => _backDashStreak;

        public FighterSim(SimConfig cfg, MoveSet moves, int characterMilliCost, int team = -1)
        {
            if (cfg == null) throw new ArgumentNullException(nameof(cfg));
            _cfg = cfg;
            _moves = moves ?? new MoveSet(null);
            _buffer = new InputBuffer(cfg.InputBufferFrames);
            Boost = new BoostTank(cfg, characterMilliCost);
            Team = team;

            foreach (MoveRow row in _moves.Rows)
            {
                if (row.Ammo >= 0)
                {
                    _ammoLeft[row.Id] = row.Ammo;
                    _reloadFrames[row.Id] = 0;
                }
            }
        }

        public bool Grounded => Height <= SimConfig.Epsilon;

        public bool IsActionable => FighterStates.IsActionable(State);

        /// <summary>缓冲里有没有还没补发的指令（训练 HUD 显示用）。</summary>
        public bool HasBufferedInput => _buffer.HasPending;

        /// <summary>取消窗口是否开着（阶段 2 只有 Attack 有取消窗口）。</summary>
        public bool CancelWindowOpen => State == FighterState.Attack && Move != null && Move.CancelWindowOpen;

        // =====================================================================
        // 主循环：一逻辑帧
        // =====================================================================

        public void Tick(InputFrame input)
        {
            // 已击坠：不接受输入、不推进状态机（复活由 Revive 显式重置）。
            // 仍然推进帧号，否则"这一局已经走了多少帧"会随着击坠而失真。
            if (!Alive)
            {
                ElapsedFrames++;
                return;
            }

            // 命中停顿：双方冻结。连自己的帧计数一起停，否则 hitstop 里冷却与取消窗口会偷偷走。
            // 但输入仍要进缓冲 —— hitstop 有 4–6 帧，正好落在其中的按键不该凭空消失。
            if (HitstopFrames > 0)
            {
                BufferInput(input);
                HitstopFrames--;
                return;
            }

            BufferInput(input);
            Intent intent = Resolve(frame: input);

            switch (State)
            {
                case FighterState.Idle:
                case FighterState.Walk:
                case FighterState.Boost:
                    TickGroundedFree(intent);
                    break;

                case FighterState.Guard:
                    TickGuard(intent);
                    break;

                case FighterState.Jump:
                case FighterState.Fall:
                case FighterState.BoostDash:
                case FighterState.Awaken:
                    TickAirborneOrDash(intent);
                    break;

                case FighterState.DashEnd:
                    TickDashEnd(intent);
                    break;

                case FighterState.Step:
                    TickStep(intent);
                    break;

                case FighterState.Attack:
                    TickAttack(intent);
                    break;

                case FighterState.Land:
                case FighterState.Hitstun:
                case FighterState.Down:
                case FighterState.GetUp:
                    TickLocked();
                    break;
            }

            StateFrame++;
            Integrate();
            TickReloads();
            ElapsedFrames++;
        }

        // =====================================================================
        // 输入：缓冲 + 补发
        // =====================================================================

        private void BufferInput(InputFrame input)
        {
            if (State == FighterState.Attack && Move != null)
            {
                Move.ReadRainbowInput(input.MoveVector, _cfg.DoubleTapWindowFrames);
                if (Move.RainbowInput.SqrLength > 0f && (input.Pressed & InputButtons.Melee) != 0)
                {
                    Move.FollowRainbow = true;
                    Move.FollowStick = input.MoveVector;
                }
            }
            _newDirection = input.HasDirection &&
                            (input.MoveX != ToAxis(_prevStick.X) || input.MoveY != ToAxis(_prevStick.Y));

            // 只在"事件帧"入缓冲：按下，或出现新方向。
            // 每帧都 Push 会刷新时间戳，窗口永远不过期 —— G2-7 的"超窗口过期"就成假门了。
            if (input.Pressed != InputButtons.None || _newDirection)
                _buffer.Push(input, ElapsedFrames);

            _prevStick = input.MoveVector;
        }

        /// <summary>合并本帧输入与缓冲补发。Attack 的取消窗口也算接受新行动。</summary>
        private Intent Resolve(InputFrame frame)
        {
            InputButtons pressed = frame.Pressed;
            InputButtons held = frame.Held;
            Vec2 stick = frame.MoveVector;

            bool accepts = FighterStates.AcceptsIntent(State) || CancelWindowOpen;
            if (!accepts || !_buffer.HasPending) return new Intent(pressed, held, stick);
            if (!_buffer.TryConsume(ElapsedFrames, out InputButtons buffered, out sbyte bx, out sbyte by))
                return new Intent(pressed, held, stick);

            pressed |= buffered;
            held |= buffered;
            if (bx != 0 || by != 0) stick = new Vec2(bx, by);

            return new Intent(pressed, held, stick);
        }

        private static sbyte ToAxis(float v) => v > 0.5f ? (sbyte)1 : (v < -0.5f ? (sbyte)-1 : (sbyte)0);

        // =====================================================================
        // 贴地自由状态
        // =====================================================================

        private void TickGroundedFree(Intent intent)
        {
            if (TryStartAction(intent)) return;

            if (intent.HasDirection)
            {
                // 锁定时的"面朝对手"**只在有方向输入时**生效（出招另有 `lock_turn` 瞬转）。
                //
                // 静止时不再主动收向瞄准轴 —— 因为落地之后机身往往还停在落地那一刻的朝向
                // （BD 穿过对手、侧移落地都是），若这时自动拧回去，玩家看到的是
                // **"一落地视角就被强行锁到敌人身上"**：转身会连带把锁定相机的构图拽过去
                // （相机构型要用 `playerFacing`）。朝向该不该变，交给玩家的摇杆决定。
                if (_hasLockTarget && _cfg.LockHoldsFacing) FaceTowardsLock();
                else FaceTowards(intent.Stick, _cfg.WalkTurnDegreesPerFrame);

                SetVelocity(WorldDirection(intent.Stick) * _cfg.WalkSpeed);
                State = FighterState.Walk;
            }
            else
            {
                SetVelocity(Vec2.Zero);
                State = FighterState.Idle;
            }
        }

        /// <summary>
        /// 防御（举盾）每帧推进：维持当前高度静止并持续消耗气槽，直到被 BD 或武装（射击/格斗）取消；
        /// 若防御期间气槽过热，立刻强制解除防御并下落/着地。
        /// </summary>
        private void TickGuard(Intent intent)
        {
            if (intent.PressedAny(InputButtons.Awaken))
            {
                BeginAwaken();
                return;
            }

            // 仅允许被 BD、Step 或武装（射击 / 格斗）主动取消
            if (intent.PressedAny(InputButtons.Melee) && TryBeginMove(MoveType.Melee, null, intent.Stick)) return;
            if (intent.PressedAny(InputButtons.Shoot) && TryBeginMove(MoveType.Ranged, null, intent.Stick)) return;
            if (intent.PressedAny(InputButtons.Boost) && TryBeginBoostDash(intent.Stick)) return;
            if (_newDirection && intent.HasDirection && RegisterTapAndCheckDouble(intent.Stick))
            {
                if (TryBeginStep(intent.Stick)) return;
            }

            SetVelocity(Vec2.Zero);
            VerticalSpeed = 0f;
            Boost.DrainPerSecond(_cfg.GuardDrainPerSecond);

            if (Boost.Overheated)
            {
                if (Grounded) OnLanded();
                else State = FighterState.Fall;
            }
        }

        // =====================================================================
        // 空中 / 冲刺 / 觉醒
        // =====================================================================

        private void TickAirborneOrDash(Intent intent)
        {
            if (State == FighterState.Awaken)
            {
                // 阶段 2 只留状态与时长；觉醒的实质效果（回满 Boost、消耗减半）在阶段 3 接。
                if (StateFrame + 1 >= _cfg.AwakenFrames)
                    State = Grounded ? FighterState.Idle : FighterState.Fall;
                return;
            }

            if (State == FighterState.BoostDash)
            {
                UpdateBoostDash(intent);

                // BD 中按跳 = 直接转成上升（"空中任何时候按跳都能续飞"）。
                // **横向速度保留**（`AirBoostDashInheritScale`，默认全继承）：BD→跳 的位移延续是基本功，
                // 清零会变成"原地拔高"，玩家按出来的是"喷着喷着忽然钉住往上蹿"。
                // 带过去的速度由 `DampAirInertia` 在 Jump / Fall 里逐帧衰减，不会变成无限滑翔。
                // `_boostDashEndedAt` 照记，BD 后 12F 不能 Step 的硬直不因为跳一下就免掉。
                if (intent.PressedAny(InputButtons.Jump) && TryAirJump())
                {
                    SetVelocity(Velocity * _cfg.AirBoostDashInheritScale);
                    _boostDashEndedAt = ElapsedFrames;
                    return;
                }

                if (IsBoostDashOver(intent))
                {
                    _boostDashEndedAt = ElapsedFrames; // 开启「BD 后不能立刻 Step」的计时

                    // 气喷光（过热）不滑行：没有余力可喷，直接掉。
                    // 本家那里有一段 `EmptyBoostRecovery`，那是**表现**（推力熄灭的动画），不是逻辑状态。
                    if (Boost.Overheated || _cfg.BoostDashEndFrames <= 0)
                    {
                        SetVelocity(Vec2.Zero);
                        if (Grounded) OnLanded();
                        else State = FighterState.Fall;
                        return;
                    }

                    BeginDashEnd(); // 松手/段尾 → 收尾滑行段（本家 dash_end 24F）
                    return;
                }

                // BD 内的取消路线**全部查表**：BD→BD（变向，方向变了才算）、BD→射击 0.35、BD→格斗 0.50。
                // 查不到就直接 return，**不再走通用起手** ——
                // 否则输入层只要把"按住 Boost"报成"每帧按下"，就会每帧重新起手 BD，
                // 气槽被连扣 6 次直接过热，表现就是"按了冲一下就不动"。
                TryCancelFrom(FighterState.BoostDash, intent);
                return;
            }

            // 长按跳跃 = 持续升空，直到气槽耗尽（S5.2：长按至过热 ≈2.5 秒 / 150F）
            if (State == FighterState.Jump && intent.HeldAny(InputButtons.Jump) && !Boost.Overheated)
            {
                Boost.DrainPerSecond(_cfg.JumpHoldDrainPerSecond);
                if (!Boost.Overheated && VerticalSpeed < _cfg.JumpHoldSpeed)
                    VerticalSpeed = _cfg.JumpHoldSpeed; // 维持恒定爬升；松开或过热后重力接管
            }

            if (TryStartAction(intent)) return;

            // 空中蹬踏：**只要有气槽**，Jump / Fall 任意时刻按跳都能再抬一次（`PROCESS.md` §10 v2.5）。
            // 排在攻击起手之后，优先级与地面 `TryStartAction` 一致：同帧按攻击 + 跳，打招。
            if (intent.PressedAny(InputButtons.Jump) && TryAirJump())
            {
                if (intent.HasDirection) UpdateAirSteering();
                return;
            }

            if (State == FighterState.Jump && !(VerticalSpeed > 0f))
                State = FighterState.Fall;

            UpdateAirSteering();
        }

        private void UpdateAirSteering()
        {
            Vec2 direction = AirSteerDirection;
            if (direction.SqrLength == 0f)
            {
                DampAirInertia();
                return;
            }

            // BD 继承的超速先自然衰减，转弯半径随速度增大。摇杆不能把冲量续满。
            float speed = Velocity.Length;
            float acceleration = MechMath.PerFrame(_cfg.AirSteerAcceleration);
            if (speed > _cfg.AirSteerSpeed + SimConfig.Epsilon)
            {
                float heading = MechMath.TurnTowards(
                    MechMath.Atan2(Velocity.Y, Velocity.X),
                    MechMath.Atan2(direction.Y, direction.X), acceleration / speed);
                float coast = speed - MechMath.PerFrame(_cfg.AirInertiaDeceleration);
                SetVelocity(Vec2.FromAngle(heading) * MechMath.Max(coast, _cfg.AirSteerSpeed));
                return;
            }

            Vec2 target = direction * _cfg.AirSteerSpeed;
            Vec2 delta = target - Velocity;
            float distance = delta.Length;
            SetVelocity(distance <= acceleration ? target : Velocity + delta * (acceleration / distance));
        }

        /// <summary>松开方向、射击滑行和格挡反冲共用的惯性衰减。</summary>
        private void DampAirInertia()
        {
            float speed = Velocity.Length;
            if (speed <= SimConfig.Epsilon) return;

            float next = speed - MechMath.PerFrame(_cfg.AirInertiaDeceleration);
            if (next <= SimConfig.Epsilon)
            {
                SetVelocity(Vec2.Zero);
                return;
            }

            SetVelocity(Velocity * (next / speed)); // 只缩长度，不改方向
        }

        /// <summary>
        /// BD 巡航段的每帧推进。
        ///
        /// **位移方向与机体朝向在这里分开**（各向 BD 的核心）：
        ///   `_dashFacing` —— 往哪飞，跟摇杆（相对瞄准轴），60°/帧收；
        ///   `Facing`      —— 机体朝哪，锁定期仍收向瞄准轴（`LockHoldsFacing`）。
        /// 合并成一个量的话，锁定期就只能朝目标冲，侧移 BD / 后退 BD 全都做不出来。
        /// </summary>
        private void UpdateBoostDash(Intent intent)
        {
            // 巡航消耗按本机 Cost 分档；**起手前 12 帧不收费**（本家 `BD_MIN`），
            // 否则"起手 + 按住"会比本家的 4.3 秒提前过热。
            if (StateFrame >= _cfg.BoostDashMinFrames)
                Boost.DrainPerSecond(Boost.BoostDashSustainPerSecond);

            if (intent.HasDirection)
            {
                Vec2 dir = DashSpaceDirection(intent.Stick);
                float worldAngle = MechMath.Atan2(dir.Y, dir.X);
                _dashFacing = MechMath.TurnTowards(
                    _dashFacing, worldAngle, MechMath.DegreesToRadians(_cfg.BoostTurnDegreesPerFrame));

                FaceForMovement(intent.Stick, _cfg.BoostTurnDegreesPerFrame);
                _dashDir = BoostDashQuantizer.Quantize(intent.Stick, _dashReferenceAxis, out _, out _);
            }

            _dashGroup = BoostDashQuantizer.ResolveGroup(Grounded, true, intent.HasDirection, _dashDir);
            SetVelocity(Vec2.FromAngle(_dashFacing) * BoostDashSpeedAt(StateFrame));
        }

        /// <summary>方向量化与"摇杆相对谁"的基轴：有锁定用瞄准轴，否则用机体朝向。</summary>
        private float ReferenceAxis => _hasLockTarget ? _lockFacing : Facing;

        /// <summary>
        /// 进入 BD 收尾滑行段（本家 `dash_end`，实测 0.8s = 24F）。
        /// 速度从 `base` 一路衰减到 0，这一段里能再喷 BD / 接射击格斗，12F 后才能 Step。
        /// </summary>
        private void BeginDashEnd()
        {
            State = FighterState.DashEnd;
            StateFrame = 0;
            SetVelocity(Vec2.FromAngle(_dashFacing) * (_cfg.BoostSpeed * _cfg.BoostDashBaseSpeedRatio));
        }

        private void TickDashEnd(Intent intent)
        {
            int total = _cfg.BoostDashEndFrames;
            if (total <= 0) { State = Grounded ? FighterState.Idle : FighterState.Fall; return; }

            // 速度线性衰减到 0：起点就是 BD 速度曲线的 base，衰减曲线形状属手感项（[待填]）
            float t = MechMath.Clamp((StateFrame + 1f) / total, 0f, 1f);
            float speed = _cfg.BoostSpeed * _cfg.BoostDashBaseSpeedRatio * (1f - t);
            SetVelocity(Vec2.FromAngle(_dashFacing) * speed);

            // 收尾段的取消路线：再喷 BD（变向）/ 射击 / 格斗 / 防御 / 跳跃。
            // Step 在表里是 openAt 0（收尾段允许 Step 取消），但**另有一条 12F 冷却**
            // （`BoostDashNoStepFrames`，本家实测）由 `TryBeginStep` 把守 —— 两条都要有，
            // 去掉前者永远取消不了，去掉后者就是 BD→Step 无限闪避。
            if (TryCancelFrom(FighterState.DashEnd, intent)) return;

            if (StateFrame + 1 >= total)
            {
                SetVelocity(Vec2.Zero);
                if (Grounded) OnLanded();                       // 地面 → 着地硬直（26/28/42F）
                else State = FighterState.Fall;                 // 空中 → 交给重力
                if (State == FighterState.DashEnd) State = Grounded ? FighterState.Idle : FighterState.Fall;
            }
        }

        /// <summary>
        /// BD 速度曲线（本机标定确认，项目私有标定文档（不入库） §6）：
        /// 本家 `speed = clamp(base + thrust × rem, floor, ceiling)`，
        /// rem 从段长递减 → **前 55/60 帧恒定 ceiling，最后 5 帧线性回落到 base = ceiling × 4/6**。
        /// 也就是"起步即最高速、加速 0 帧、只有尾部回落"，与 `S5.2` 的锚点一致。
        /// </summary>
        private float BoostDashSpeedAt(int stateFrame)
        {
            float ceiling = _cfg.BoostSpeed;
            int segment = _cfg.BoostDashSegmentFrames;
            int drop = _cfg.BoostDashSpeedDropFrames;
            if (segment <= 0 || drop <= 0) return ceiling * BackwardSpeedScale;

            int phase = stateFrame % segment;   // 段内已过帧
            int rem = segment - phase;          // 段内剩余帧，1..segment
            if (rem > drop) return ceiling * BackwardSpeedScale; // base + thrust×rem 已被 ceiling 钳住

            float baseSpeed = ceiling * _cfg.BoostDashBaseSpeedRatio;
            float t = (float)rem / drop;        // rem=drop → 1（=ceiling）；rem=1 → 接近 base
            return MechMath.Lerp(baseSpeed, ceiling, t) * BackwardSpeedScale;
        }

        /// <summary>
        /// BD 的结束条件只有两个：松开 Boost，或者气槽见底（过热）。
        /// 没有固定帧数上限 —— 按住就是持续喷射，喷射时间由气槽经济决定（S6）。
        /// </summary>
        private bool IsBoostDashOver(Intent intent)
        {
            // 气喷光必须立刻停（推力熄灭不是"还能再撑一下"）
            if (Boost.Overheated) return true;

            // 起手段：短按（点喷）也要把这一段走完。
            // 没有它的话点一下 Boost 会直接跳进收尾段，一次 BD 只走 3.2m（"喷了一下没动"）。
            // 标定 `dash_start` = 10f @30fps = 0.333s → 本项 20F。
            if (StateFrame < _cfg.BoostDashStartFrames) return false;

            return !intent.HeldAny(InputButtons.Boost);
        }

        // =====================================================================
        // 取消表接线（BD / DashEnd / Step 共用一处，见 CancelRules.cs）
        // =====================================================================

        /// <summary>
        /// 从 `from` 这个动作尝试取消到本帧按下的动作。
        /// 返回 true = 已经切走了（调用方必须立刻 return，别再往下推进原状态）。
        ///
        /// 集中在这里的理由：同一套优先级（BD 最优先 → 射击 → 格斗 → 跳跃 → 防御 → Step）
        /// 原本在地面、空中、BD、Step 四处各写一份，改一条要改四个地方。
        /// </summary>
        private bool TryCancelFrom(FighterState from, Intent intent)
        {
            if (intent.PressedAny(InputButtons.Boost) && Allowed(from, CancelTag.BoostDash))
            {
                bool redirect = from == FighterState.BoostDash || from == FighterState.DashEnd;
                if (TryBeginBoostDash(intent.Stick, redirect)) return true;
            }

            if (intent.PressedAny(InputButtons.Shoot) && Allowed(from, CancelTag.Shoot) &&
                TryBeginMove(MoveType.Ranged, null, intent.Stick)) return true;

            if (intent.PressedAny(InputButtons.Melee) && Allowed(from, CancelTag.Melee) &&
                TryBeginMove(MoveType.Melee, null, intent.Stick)) return true;

            if (intent.PressedAny(InputButtons.Jump) && Allowed(from, CancelTag.Jump))
            {
                if (Grounded ? TryBeginJump() : TryAirJump()) return true;
            }

            if (intent.PressedAny(InputButtons.Guard) && Allowed(from, CancelTag.Guard))
            {
                if (TryBeginGuard()) return true;
            }

            // 觉醒不登记在取消表里：它随时可开，但**只从自由态开**（`IsActionable`）——
            // 放行到"任何取消窗口"就变成"BD 中按觉醒能打断自己的冲刺"，那不是本家形态。
            if (intent.PressedAny(InputButtons.Awaken) && FighterStates.IsActionable(State))
            {
                BeginAwaken();
                return true;
            }

            if (_newDirection && intent.HasDirection && Allowed(from, CancelTag.Step) &&
                RegisterTapAndCheckDouble(intent.Stick))
                return TryBeginStep(intent.Stick);

            return false;
        }

        /// <summary>
        /// 查表。BD → BD 的"方向没变就不算一次新 BD"这一条**不在这里** ——
        /// 它需要 `stick` 参与判断，放在 `TryBeginBoostDash(redirect:)` 里更合适
        /// （否则这里要为一个条件单独存一份当帧摇杆，两处状态容易不同步）。
        /// </summary>
        private bool Allowed(FighterState from, CancelTag to) =>
            CancelTable.CanCancel(from, to, CancelProgress(from, to));


        /// <summary>
        /// 取消窗口的进度（0..1）。分母是**该动作自己那段窗口的长度**：
        ///   BoostDash → 一个推进段（`BoostDashSegmentFrames`，与本家速度曲线的段长同源）
        ///   DashEnd   → `BoostDashEndFrames`（24F）
        ///   Step      → 位移段 + 收招（`StepFrames + GroundStepRecoveryFrames`）
        /// 刻意**不取模**：进度只涨不回落。取模会让过段瞬间窗口重新关上（能出招 → 又不能出招）。
        /// </summary>
        private float CancelProgress(FighterState from, CancelTag to)
        {
            switch (from)
            {
                case FighterState.BoostDash:
                {
                    int seg = _cfg.BoostDashSegmentFrames > 0 ? _cfg.BoostDashSegmentFrames : 60;
                    return MechMath.Clamp((float)StateFrame / seg, 0f, 1f);
                }
                case FighterState.DashEnd:
                {
                    int total = _cfg.BoostDashEndFrames > 0 ? _cfg.BoostDashEndFrames : 1;
                    return MechMath.Clamp((float)StateFrame / total, 0f, 1f);
                }
                case FighterState.Step:
                {
                    int total = _cfg.StepFrames + _cfg.GroundStepRecoveryFrames;
                    return MechMath.Clamp((float)StateFrame / (total <= 0 ? 1 : total), 0f, 1f);
                }
                default:
                    return 1f;
            }
        }


        /// <summary>
        /// Step 的每帧推进。Step **不是"不能动的 16 帧"** —— 本家 Step 立刻能被 BD 取消，
        /// 位移段走完后还能接射击/格斗（`CancelTable`）。所以这里要收 `intent`。
        /// </summary>
        private void TickStep(Intent intent)
        {
            Invulnerable = !_rainbow && StateFrame < _cfg.StepInvulnerableFrames;
            if (_rainbow)
            {
                if (intent.PressedAny(InputButtons.Melee))
                {
                    _queuedMelee = true;
                    _queuedStick = intent.Stick;
                }
                if (_queuedMelee && StateFrame >= _cfg.RainbowMeleeOpenFrame &&
                    !intent.PressedAny(InputButtons.Boost))
                {
                    _queuedMelee = false;
                    if (TryBeginMove(MoveType.Melee, null, _queuedStick)) return;
                }
            }

            int moving = _cfg.StepFrames;
            int total = moving + _cfg.GroundStepRecoveryFrames;

            if (StateFrame >= moving) SetVelocity(Vec2.Zero);

            // 取消路线查表：Step → BD（0.0）/ 射击·格斗·跳跃·防御（位移段过半）
            if (TryCancelFrom(FighterState.Step, intent))
            {
                Invulnerable = false;
                return;
            }

            if (StateFrame + 1 >= total)
            {
                Invulnerable = false;
                SetVelocity(Vec2.Zero);
                if (Grounded) Boost.RefillAfterStep(); // S5.2 只对**地上** Step 说"结束即回满"
                State = Grounded ? FighterState.Idle : FighterState.Fall;
            }
        }

        // =====================================================================
        // 招式（帧数据驱动 + 取消窗口）
        // =====================================================================

        private void TickAttack(Intent intent)
        {
            if (Move == null)
            {
                State = Grounded ? FighterState.Idle : FighterState.Fall;
                return;
            }

            // 单独识别虹取消，避免提前放开 BD、常规派生或空挥收招。
            if (Move.RainbowInput.SqrLength > 0f)
            {
                MoveRuntime source = Move;
                Vec2 direction = source.RainbowInput;
                source.RainbowInput = Vec2.Zero;
                if (source.AllowsRainbow && !intent.PressedAny(InputButtons.Boost) &&
                    TryBeginStep(direction, rainbow: true))
                {
                    if (source.LandedHit) HitToStepCancels++;
                    _queuedMelee = source.FollowRainbow;
                    _queuedStick = source.FollowStick;
                    _buffer.Clear();
                    Move = null;
                    return;
                }
                source.FollowRainbow = false;
            }

            // 格斗锁定高速突进子阶段：突进中允许主动 BD / Step 取消脱离；
            // 一旦进入近身触发圈（rush_stop）或跑满最大突进距离（rush_range），立刻刹车切入 1 段出招第 0 帧。
            if (Move.InRush)
            {
                if (intent.PressedAny(InputButtons.Boost) && TryBeginBoostDash(intent.Stick)) return;
                Vec3 rushTarget = Move.TrackingCut ? Move.CutFoot : _lockTargetFoot;
                bool reachedStop = !_hasLockTargetPos || Move.RushTraveled >= Move.Row.RushRange - SimConfig.Epsilon;
                bool stoppedNearTarget = false;
                if (!reachedStop)
                {
                    Vec3 toTarget = rushTarget - Vec3.FromPlanar(Position, Height);
                    if (toTarget.Length <= Move.Row.RushStop)
                    {
                        reachedStop = true;
                        stoppedNearTarget = true;
                    }
                }

                if (reachedStop)
                {
                    SetVelocity(Vec2.Zero);
                    VerticalSpeed = 0f;
                    if (stoppedNearTarget && _hasLockTargetPos)
                    {
                        // 突进贴近目标、切入近战出招动画第 0 帧前先把自身高度向目标拉齐，避免悬在对方头顶出拳
                        Height = MechMath.Clamp(rushTarget.Z, 0f, _cfg.CeilingHeight);
                    }
                    if (Move.Row.LockTurn && _hasLockTarget)
                        Facing = Move.TrackingCut ? MechMath.Atan2(rushTarget.Y - Position.Y, rushTarget.X - Position.X) : _lockFacing;
                    Move.EndRush();
                    return;
                }

                UpdateMeleeRushVelocity(Move);
                Move.AdvanceRush(MechMath.PerFrame(Move.Row.RushSpeed));
                return;
            }

            // 取消路线（G2-3 要验的两条：BD 取消 / Step 取消；顺带 Jump 与 Guard）
            MoveRuntime attack = Move;
            if (attack.CancelWindowOpen && TryCancel(intent))
            {
                if (attack.LandedHit && State == FighterState.BoostDash) HitToBoostCancels++;
                if (attack.LandedHit && State == FighterState.Step) HitToStepCancels++;
                return;
            }

            Move.Advance();

            // 空中非足止主射保留并平滑衰减水平惯性；足止招式已在起手清零水平速度
            if (!Grounded && Move.Row.Type == MoveType.Ranged && !Move.Row.AirStop) DampAirInertia();

            if (Move.IsFinished)
            {
                Move = null;
                if (Grounded) SetVelocity(Vec2.Zero);
                State = Grounded ? FighterState.Idle : FighterState.Fall;
            }
        }

        private void UpdateMeleeRushVelocity(MoveRuntime attack)
        {
            MoveRow row = attack.Row;
            int sideSign = attack.SideSign;
            Vec3 delta = (attack.TrackingCut ? attack.CutFoot : _lockTargetFoot) - Vec3.FromPlanar(Position, Height);
            float dist = delta.Length;
            if (dist <= 1e-4f)
            {
                if (row.LockTurn && _hasLockTarget) Facing = _lockFacing;
                SetVelocity(Vec2.Zero);
                VerticalSpeed = 0f;
                return;
            }

            Vec3 dir = delta / dist;
            Vec2 planarVelocityDir = dir.Planar;
            float planarLen = planarVelocityDir.Length;

            if (row.HasRushCurve && sideSign != 0 && row.RushRange > SimConfig.Epsilon && planarLen > 1e-4f)
            {
                float progress = MechMath.Clamp(attack.RushTraveled / row.RushRange, 0f, 1f);
                float planarDist = delta.Planar.Length;
                // 前中段保持饱满的新月侧切圆弧以绕开正面弹道，临近刹停圈（rush_stop + 1.4m 内）平滑回正切入目标怀里
                float nearFactor = MechMath.Clamp((planarDist - row.RushStop) / MechMath.Max(SimConfig.Epsilon, _cfg.MeleeCurveBlendDistance), 0f, 1f);
                // 坐标系约定：+angle 为向左旋转（见 BoostDash.cs），因此左绕（sideSign = -1）取正角，右绕（sideSign = +1）取负角
                float curveDeg = -sideSign * row.RushCurveDeg * (1f - progress) * nearFactor;
                float curveRad = MechMath.DegreesToRadians(curveDeg);
                // 前段逐步从起手朝向转入追踪，避免实时锁定过早抵消侧切。近身直接追踪。
                float tracking = MechMath.Clamp(progress * _cfg.MeleeCurveTrackingRate, 0f, 1f);
                float bearing = MechMath.Atan2(delta.Y, delta.X);
                float lead = MechMath.NormalizeAngle(attack.RushStartFacing - bearing);
                Vec2 unitPlanar = Vec2.FromAngle(bearing + lead * (1f - tracking) * nearFactor);
                float c = MechMath.Cos(curveRad);
                float s = MechMath.Sin(curveRad);
                Vec2 rotatedUnit = new Vec2(
                    unitPlanar.X * c - unitPlanar.Y * s,
                    unitPlanar.X * s + unitPlanar.Y * c);
                planarVelocityDir = rotatedUnit * planarLen;
                if (row.LockTurn)
                {
                    Facing = MechMath.Atan2(rotatedUnit.Y, rotatedUnit.X);
                }
            }
            else if (row.LockTurn && _hasLockTarget)
            {
                Facing = attack.TrackingCut ? MechMath.Atan2(delta.Y, delta.X) : _lockFacing;
            }

            SetVelocity(planarVelocityDir * row.RushSpeed);
            VerticalSpeed = dir.Z * row.RushSpeed;
        }

        private bool TryCancel(Intent intent)
        {
            if (intent.PressedAny(InputButtons.Boost) && Move.CanCancelTo(CancelKind.BoostDash))
                return TryBeginBoostDash(intent.Stick);

            if (intent.PressedAny(InputButtons.Jump) && Move.CanCancelTo(CancelKind.Jump) && TryBeginJump())
                return true;

            if (Move.Row.Type != MoveType.Melee && _newDirection && intent.HasDirection && Move.CanCancelTo(CancelKind.Step))
            {
                if (RegisterTapAndCheckDouble(intent.Stick)) return TryBeginStep(intent.Stick);
            }

            if (intent.PressedAny(InputButtons.Guard) && Move.CanCancelTo(CancelKind.Guard))
            {
                if (TryBeginGuard()) return true;
            }

            // 招式取消到招式：cancel_to 里点名了目标招式 id（或类别标签 melee / special）
            if (intent.PressedAny(InputButtons.Melee) && TryBeginMove(MoveType.Melee, Move, intent.Stick)) return true;
            if (intent.PressedAny(InputButtons.Shoot) && TryBeginMove(MoveType.Ranged, Move, intent.Stick)) return true;

            return false;
        }

        // =====================================================================
        // 受制状态
        // =====================================================================

        private void TickLocked()
        {
            // S3：**着地硬直期的输入不计时**。着地硬直 26F/28F/42F 比 8F 缓冲窗口长，
            // 不冻结的话硬直里按的键会在硬直结束前过期，手感上等于"按了没用"。
            //
            // 冻结必须带下界 `_landStartedAt`：只续命**硬直开始之后**按的键。
            // 空中（Jump / Fall）按下的键在缓冲里躺着，本来空中无事可做、也没人判过期；
            // 若冻结时一并刷新时间戳，它就能绕开窗口活到硬直结束 —— 现象是
            // **连点两下空格起跳，落地硬直一结束又自己跳一次**（`PROCESS.md` §10 v2.4）。
            //
            // 刻意只冻结 Land：受击硬直（Hitstun）仍按 G2-7 的"超窗口过期"走 ——
            // 受击是被动挨打，把 20F 硬直里的乱按全部兑现会变成"无脑压制反弹"。
            if (State == FighterState.Land) _buffer.Retouch(ElapsedFrames, _landStartedAt);

            switch (State)
            {
                case FighterState.Land:
                    if (StateFrame + 1 >= _landStunFrames) State = FighterState.Idle;
                    break;

                case FighterState.Hitstun:
                    if (InGuardRecoil) DampAirInertia();
                    HitstunFrames--;
                    if (HitstunFrames <= 0)
                    {
                        InGuardRecoil = false;
                        SetVelocity(Vec2.Zero);
                        State = Grounded ? FighterState.Idle : FighterState.Fall;
                    }
                    break;

                case FighterState.Down:
                    DownFrames--;
                    if (DownFrames <= 0) BeginGetUp();
                    break;

                case FighterState.GetUp:
                    Invulnerable = StateFrame < _cfg.GetUpInvulnerableFrames;
                    if (StateFrame + 1 >= _cfg.GetUpInvulnerableFrames)
                    {
                        Invulnerable = false;
                        State = FighterState.Idle;
                    }
                    break;
            }
        }

        // =====================================================================
        // 动作启动
        // =====================================================================

        /// <summary>通用起手（优先级写在一处，避免地面/空中各写一套而漂）。</summary>
        private bool TryStartAction(Intent intent)
        {
            if (intent.PressedAny(InputButtons.Awaken))
            {
                BeginAwaken();
                return true;
            }

            if (intent.PressedAny(InputButtons.Melee) && TryBeginMove(MoveType.Melee, null, intent.Stick)) return true;
            if (intent.PressedAny(InputButtons.Shoot) && TryBeginMove(MoveType.Ranged, null, intent.Stick)) return true;

            if (intent.PressedAny(InputButtons.Jump) && TryBeginJump()) return true;

            if (intent.PressedAny(InputButtons.Boost) && TryBeginBoostDash(intent.Stick)) return true;

            // 双击方向 → Step（S5.2：双击窗口 8–12F 候选）
            if (_newDirection && intent.HasDirection && RegisterTapAndCheckDouble(intent.Stick))
            {
                if (TryBeginStep(intent.Stick)) return true;
            }

            if (intent.PressedAny(InputButtons.Guard))
            {
                if (TryBeginGuard()) return true;
            }

            return false;
        }

        private static int ResolveMeleeSideSign(Vec2 stick)
        {
            sbyte ax = ToAxis(stick.X);
            return ax < 0 ? -1 : (ax > 0 ? 1 : 0);
        }

        private bool TryBeginMove(MoveType type, MoveRuntime cancelSource, Vec2 stick = default)
        {
            int stickSide = type == MoveType.Melee ? ResolveMeleeSideSign(stick) : 0;
            bool preferCurved = stickSide != 0;

            MoveRow row = default;
            bool found = false;
            if (cancelSource != null)
            {
                IReadOnlyList<MoveRow> rows = _moves.Rows;
                if (type == MoveType.Melee)
                {
                    // 优先按当前横向输入匹配（支持主射 cancel_to="melee" 时推左/右直出横格、不推直出 N 格）
                    for (int i = 0; i < rows.Count; i++)
                    {
                        if (rows[i].Type == type && rows[i].HasRushCurve == preferCurved && cancelSource.CanCancelToMove(rows[i]))
                        {
                            row = rows[i];
                            found = true;
                            break;
                        }
                    }
                }
                if (!found)
                {
                    // 回退按 CSV 顺序查找第一条被当前招式 cancel_to 授权的目标招式（如 S1→S2 / N1→N2 具体 id 派生）
                    for (int i = 0; i < rows.Count; i++)
                    {
                        if (rows[i].Type == type && cancelSource.CanCancelToMove(rows[i]))
                        {
                            row = rows[i];
                            found = true;
                            break;
                        }
                    }
                }
            }
            else if (type == MoveType.Melee)
            {
                found = _moves.TryGetFirstMelee(preferCurved, out row);
            }
            else
            {
                found = _moves.TryGetFirst(type, out row);
            }
            if (!found) return false;
            if (!CanUse(row)) return false;

            int moveSideSign = 0;
            if (row.HasRushCurve)
            {
                moveSideSign = stickSide != 0 ? stickSide : 1;
            }
            else if (cancelSource != null && cancelSource.Row.Type == MoveType.Melee)
            {
                moveSideSign = cancelSource.SideSign;
            }

            ConsumeMove(row);

            bool startRush = row.HasMeleeRush && _hasLockTargetPos &&
                (_lockTargetFoot - Vec3.FromPlanar(Position, Height)).Length > row.RushStop;

            Move = new MoveRuntime(row, startInRush: startRush, sideSign: moveSideSign,
                rushStartFacing: _lockFacing);
            Move.ReadRainbowInput(stick, _cfg.DoubleTapWindowFrames);
            State = FighterState.Attack;
            StateFrame = 0;

            if (startRush)
            {
                UpdateMeleeRushVelocity(Move);
                Move.AdvanceRush(MechMath.PerFrame(row.RushSpeed));
            }
            else if (!Grounded && type == MoveType.Ranged && !row.AirStop)
            {
                // 空中非足止远程（如标准 BR）：保留水平惯性并止住下坠初速，不再原地钉死直坠
                if (VerticalSpeed < 0f) VerticalSpeed = 0f;
            }
            else
            {
                // 足止招式（air_stop = 1）或近战/地面招式：起手瞬间刹停水平惯性，空中足止/空中格斗同步清零垂直速度
                SetVelocity(Vec2.Zero);
                if (!Grounded && (row.AirStop || type == MoveType.Melee)) VerticalSpeed = 0f;
            }

            // `lock_turn = 1`：无突进（或直线突进）起手瞬间把机体对向锁定目标；
            // 弧线绕枪突进期由 UpdateMeleeRushVelocity 让机体沿弧线切线疾驰，刹停瞬间再拧身正对目标。
            if (!startRush && row.LockTurn && _hasLockTarget) Facing = _lockFacing;

            return true;
        }

        private bool CanUse(MoveRow row)
        {
            if (row.Ammo >= 0 && _ammoLeft.TryGetValue(row.Id, out int ammo) && ammo <= 0) return false;
            if (row.Cooldown > 0 && _cooldownUntilTick.TryGetValue(row.Id, out int until) && ElapsedFrames < until) return false;
            if (row.BoostCost > SimConfig.Epsilon && !Boost.CanAfford(row.BoostCost)) return false;
            return true;
        }

        private void ConsumeMove(MoveRow row)
        {
            if (row.Ammo > 0 && _ammoLeft.ContainsKey(row.Id))
                _ammoLeft[row.Id] = _ammoLeft[row.Id] - 1;

            if (row.Cooldown > 0)
                _cooldownUntilTick[row.Id] = ElapsedFrames + row.Cooldown + row.TotalFrames;

            if (row.BoostBurst > SimConfig.Epsilon) Boost.TrySpend(row.BoostBurst);
            if (row.BoostCost > SimConfig.Epsilon) Boost.TrySpend(row.BoostCost);
        }

        public int AmmoOf(string moveId) => _ammoLeft.TryGetValue(moveId, out int ammo) ? ammo : 0;

        /// <summary>当前这一发自动回弹已推进的逻辑帧数（满弹或无自动回弹时为 0）。</summary>
        public int ReloadProgressOf(string moveId) => _reloadFrames.TryGetValue(moveId, out int frames) ? frames : 0;

        /// <summary>
        /// 常时逐发自动回弹：只要某招式当前弹数小于上限（Ammo &gt; 0 且 Reload &gt; 0），每逻辑帧累加 1；
        /// 到达 Reload 帧时回复 1 发并归零继续下一发（若已回满则保持 0 停止）。
        /// 按 _moves.Rows 固定顺序遍历，不遍历 Dictionary，确保执行顺序确定性。
        /// </summary>
        private void TickReloads()
        {
            IReadOnlyList<MoveRow> rows = _moves.Rows;
            for (int i = 0; i < rows.Count; i++)
            {
                MoveRow row = rows[i];
                if (row.Ammo <= 0 || row.Reload <= 0) continue;

                int current = _ammoLeft[row.Id];
                if (current >= row.Ammo)
                {
                    _reloadFrames[row.Id] = 0;
                    continue;
                }

                int next = _reloadFrames[row.Id] + 1;
                if (next >= row.Reload)
                {
                    _ammoLeft[row.Id] = current + 1;
                    _reloadFrames[row.Id] = 0;
                }
                else
                {
                    _reloadFrames[row.Id] = next;
                }
            }
        }

        /// <summary>
        /// 起手 BD（各向 BD，见 项目私有标定文档（不入库））。
        ///
        /// `redirect = true` 表示"已经在冲刺里再喷一次"（BD→BD / DashEnd→BD），也就是变向：
        ///   - 允许绕过重入保护；
        ///   - **方向没变时仍然拒绝** —— 输入层按住 Boost 会每帧报 Pressed，
        ///     不拦就是每帧重扣一次起手成本（气槽 6 帧见底，现象是"冲一下就没了"）。
        ///
        /// 后向惩罚两件一起扣（本家实测：满槽 8 回变 7 回）：
        ///   - 成本 ×`Pow(BackBoostPenaltyStep, streak)`，streak = 连续后 BD 次数；
        ///   - 速度 ×`BackBoostSpeedScale`（0.90）。
        /// </summary>
        private bool TryBeginBoostDash(Vec2 stick, bool redirect = false)
        {
            if (Boost.Overheated) return false;

            bool hasDir = stick.SqrLength > 0f;

            // 已经在喷的时候（BD→BD 变向）：必须是变向请求、必须给了方向、且方向确实变了。
            // 第三条是关键 —— 按住 Boost 期间输入层会每帧报 Pressed，
            // 不拦就是每帧重扣一次起手成本，气槽 6 帧见底（现象："冲一下就没了"）。
            bool alreadyDashing = State == FighterState.BoostDash;
            if (alreadyDashing)
            {
                if (!redirect || !hasDir) return false;
            }

            // 方向基准：**还在喷**就沿用本次 BD 冻结的轴，**新起手**才取当前瞄准轴。
            //
            // 这一行不能写成无条件 `_dashReferenceAxis = ReferenceAxis`：按住 Boost 时每帧都会
            // 重新走到这里（然后被下面的"方向没变"拦掉），无条件刷新就等于把冻结的轴又变回实时的，
            // 贴脸 BD 会立刻退回自转（实测 60 帧绕 51 rad）。
            float axis = alreadyDashing ? _dashReferenceAxis : ReferenceAxis;

            StepDir dir = BoostDashQuantizer.Quantize(stick, axis, out float worldAngle, out _);
            if (alreadyDashing && dir == _dashDir) return false;

            bool backward = BoostDashQuantizer.IsBackward(dir);
            float cost = Boost.BoostDashCost;
            if (backward) cost *= MechMath.Pow(_cfg.BackBoostPenaltyStep, _backDashStreak);
            if (!Boost.TrySpend(cost)) return false;

            _backDashStreak = backward ? _backDashStreak + 1 : 0;

            _dashReferenceAxis = axis; // 通过全部检查后才落定：新起手 = 当前轴，变向 = 沿用本次 BD 的轴
            _dashDir = dir;
            // 位移方向：有摇杆取摇杆方向，没有就沿当前朝向直冲（本家「未输入方向时朝当前面向冲刺」）
            _dashFacing = hasDir ? worldAngle : Facing;
            _dashGroup = BoostDashQuantizer.ResolveGroup(Grounded, true, hasDir, dir);

            if (hasDir) FaceForMovement(stick, _cfg.BoostTurnDegreesPerFrame);

            // 离地：地面 BD 起手抬到悬浮高度（本家地面 BD 会浮起来）；
            // 空中 BD **保持发起那一刻的高度** —— 不能因为起手把机体往下拽。
            if (Grounded) Height = _cfg.BoostDashHoverHeight;
            VerticalSpeed = 0f; // BD 期间垂直方向不积分（见 Integrate），起手先把下落速度清掉

            State = FighterState.BoostDash;
            StateFrame = 0;
            SetVelocity(Vec2.FromAngle(_dashFacing) * BoostDashSpeedAt(0));
            return true;
        }

        /// <summary>
        /// 后向 BD 的速度缩放（本家实测 ×0.90）。
        /// 按**当前**方向实时判：中途转向摆脱后退，速度就恢复 —— "后退才慢"才对得上语义。
        /// 消耗侧的惩罚则按起手方向计（见 `_backDashStreak`）。
        /// </summary>
        private float BackwardSpeedScale =>
            BoostDashQuantizer.IsBackward(_dashDir) ? _cfg.BackBoostSpeedScale : 1f;

        /// <summary>Step：地面不花气只花硬直（S5.2），空中按 StepCost。</summary>
        private bool TryBeginStep(Vec2 stick, bool rainbow = false)
        {
            if (stick.SqrLength == 0f) return false;

            // 本家「BD 硬直」：BD 结束进入收尾/自由态后约 12F 内不能 Step；
            // 主动在 BD 推进中用 Step 取消（BD → Step）不受上一次 BD 结束计时阻挡。
            if (State != FighterState.BoostDash && ElapsedFrames - _boostDashEndedAt < _cfg.BoostDashNoStepFrames)
                return false;

            bool grounded = Grounded;
            if ((rainbow || !grounded) && !Boost.TrySpend(Boost.StepCost)) return false;

            _rainbow = rainbow;
            _queuedMelee = false;
            if (rainbow) RainbowCount++;

            _hasLastTap = false; // 双击成立后清掉，避免三连点变两次 Step

            // 有锁定目标时，Step 起手先强制把朝向正对锁定目标，再按锁定轴执行闪避位移
            if (_hasLockTarget) Facing = _lockFacing;
            else FaceForMovement(stick, _cfg.BoostTurnDegreesPerFrame);
            State = FighterState.Step;
            StateFrame = 0;
            Invulnerable = !rainbow;
            VerticalSpeed = 0f; // 空中 Step 立刻止住原升降速度，转为纯水平闪避与硬直滞空
            SetVelocity(WorldDirection(stick) * _cfg.StepSpeed);
            return true;
        }

        /// <summary>
        /// 起跳。不在地面就不起跳（空中续跳走 `TryAirJump`）。
        ///
        /// 起跳先扣一次 `JumpCost`（本家 4）：余额不足按剩余扣（"有气就能跳"），扣光即过热。
        /// 之后的长按爬升由 `JumpHoldDrainPerSecond` 消耗剩下的部分 ——
        /// 那个速率是从 `(满槽 − 4) ÷ 2.5 秒` 反推的，所以两段加起来正好 2.5 秒过热。
        /// </summary>
        private bool TryBeginJump()
        {
            if (!Grounded) return false;

            float cost = Boost.Current < _cfg.JumpCost ? Boost.Current : _cfg.JumpCost;
            if (!Boost.TrySpend(cost)) return false;

            VerticalSpeed = _cfg.JumpSpeed;
            State = FighterState.Jump;
            StateFrame = 0;
            SetVelocity(Vec2.Zero);
            UpdateAirSteering();
            return true;
        }

        /// <summary>
        /// 空中蹬踏（空中跳）：**只要气槽还有余量**，空中任何时刻按跳都能再抬一次。
        ///
        /// 与地面起跳的区别只有两处：收一次 `AirJumpCost` 的气槽成本，且不要求贴地。
        /// 蹬完统一回到 `Jump` 态，于是"按住继续爬升"（`JumpHoldDrainPerSecond`）自然接上 ——
        /// 所以限流靠的是气槽经济（`S6`），不是帧数上限：气一空就过热，再按也没用。
        ///
        /// 余额不足一次成本时按剩余扣：否则"气还剩 3 却不能蹬"会变成令人费解的哑火。
        /// </summary>
        private bool TryAirJump()
        {
            if (Grounded) return false;
            if (Boost.Overheated || Boost.Current <= SimConfig.Epsilon) return false;

            float cost = Boost.Current < _cfg.AirJumpCost ? Boost.Current : _cfg.AirJumpCost;
            if (!Boost.TrySpend(cost)) return false;

            if (VerticalSpeed < _cfg.JumpSpeed) VerticalSpeed = _cfg.JumpSpeed;
            State = FighterState.Jump;
            StateFrame = 0;
            return true;
        }

        private bool TryBeginGuard()
        {
            if (Boost.Overheated) return false;
            State = FighterState.Guard;
            StateFrame = 0;
            SetVelocity(Vec2.Zero);
            VerticalSpeed = 0f;
            if (_hasLockTarget) Facing = _lockFacing;
            return true;
        }

        private void BeginAwaken()
        {
            State = FighterState.Awaken;
            StateFrame = 0;
            Boost.Fill();
            SetVelocity(Vec2.Zero);
        }

        private void BeginGetUp()
        {
            State = FighterState.GetUp;
            StateFrame = 0;
            Invulnerable = true;
            SetVelocity(Vec2.Zero);
        }

        // =====================================================================
        // 受击入口（判定系统 / AI 调用；判定系统本身不在本增量）
        // =====================================================================

        internal void ReceiveAttack(MoveRow row, Vec2 direction)
        {
            if (row.Down > 0) ApplyDown(row.Down);
            else if (row.Stun > 0) ApplyHitstun(row.Stun);
            if (row.Down > 0 || row.Stun > 0) SetVelocity(direction * row.Knockback);
        }

        /// <summary>近战命中时由 SimWorld 调用：拉齐敌我位置、高度与正对朝向并清零垂直速度。</summary>
        internal void AlignMeleePose(Vec2 position, float height, float facing)
        {
            Position = position;
            Height = MechMath.Clamp(height, 0f, _cfg.CeilingHeight);
            Facing = facing;
            VerticalSpeed = 0f;
        }

        /// <summary>命中停顿。双方各调用一次，帧数取招式的 hitstop。</summary>
        public void ApplyHitstop(int frames) => HitstopFrames = frames < 0 ? 0 : frames;

        /// <summary>格斗撞盾（被 Guard 防御）：中断当前格斗、向后弹开并进入不可取消的特殊硬直。</summary>
        internal void ApplyGuardRecoil(Vec2 recoilDirection)
        {
            HitstunFrames = _cfg.MeleeGuardRecoilFrames < 1 ? 1 : _cfg.MeleeGuardRecoilFrames;
            State = FighterState.Hitstun;
            StateFrame = 0;
            Move = null;
            Invulnerable = false;
            InGuardRecoil = true;
            Vec2 dir = recoilDirection.SqrLength > 1e-6f ? recoilDirection.Normalized : -Vec2.FromAngle(Facing);
            SetVelocity(dir * _cfg.MeleeGuardRecoilSpeed);
            VerticalSpeed = 0f;
        }

        /// <summary>受击硬直。硬直期间输入进缓冲，结束后补发（G2-7）。</summary>
        public void ApplyHitstun(int frames)
        {
            HitstunFrames = frames < 1 ? 1 : frames;
            State = FighterState.Hitstun;
            StateFrame = 0;
            Move = null;
            Invulnerable = false;
            InGuardRecoil = false;
            SetVelocity(Vec2.Zero);
        }

        /// <summary>倒地。frames=0 时用缺省值。</summary>
        public void ApplyDown(int frames)
        {
            DownFrames = frames > 0 ? frames : _cfg.DefaultDownFrames;
            State = FighterState.Down;
            StateFrame = 0;
            Move = null;
            Invulnerable = true;
            InGuardRecoil = false;
            SetVelocity(Vec2.Zero);
            VerticalSpeed = 0f;
            Height = 0f;
        }

        // =====================================================================
        // 运动积分与朝向
        // =====================================================================

        private void Integrate()
        {
            Position = Position + Velocity * MechMath.SecondsPerFrame;

            bool falling = State == FighterState.Jump || State == FighterState.Fall;
            bool dashing = State == FighterState.BoostDash;
            bool dashEnd = State == FighterState.DashEnd;

            // BD = 持续推进：**垂直方向不积分**，高度锁死在发起那一刻。
            //
            // 为什么不做"轻重力 + 起手初速"（上一版的做法，gravityScale 0.6）：
            // 那样空中 BD 会一边喷一边缓慢掉高度，玩家看到的是"喷了但没托住"。
            // 喷射悬浮的语义就是"推力抵消重力"，抵消不彻底就是没抵消。
            // 想要"边喷边掉"应该是另一个状态（例如过热后推力熄灭），不该用系数硬拧。
            if (dashing)
            {
                VerticalSpeed = 0f;
                if (Height < _cfg.BoostDashHoverHeight) Height = _cfg.BoostDashHoverHeight; // 贴地喷 → 顶到悬浮高度
                if (Height > _cfg.CeilingHeight) Height = _cfg.CeilingHeight;
                return;
            }

            // 防御中悬停保高（不吃重力），直到被取消或过热退出
            if (State == FighterState.Guard)
            {
                VerticalSpeed = 0f;
                return;
            }

            // 空中 Step（位移段 + 收招硬直段）：保持当前高度纯水平移动与滞空，
            // 直到 Step 硬直结束切入 Fall（或被 BD / 跳跃等取消）才恢复重力下落（对齐 EXVS 空中ステップ）。
            if (State == FighterState.Step)
            {
                VerticalSpeed = 0f;
                return;
            }

            // 格斗锁定高速突进：按三维追尾垂直速度直接积分并钳制在合法高度范围（不吃重力、俯冲贴地不误触发着地硬直）
            if (State == FighterState.Attack && Move != null && Move.InRush)
            {
                Height += VerticalSpeed * MechMath.SecondsPerFrame;
                if (Height < 0f) Height = 0f;
                if (Height > _cfg.CeilingHeight) Height = _cfg.CeilingHeight;
                return;
            }

            // 空中格斗挥击（连段中）与空中足止招式（air_stop = 1）：全程滞空不下落，
            // 直到动作收招结束切入 Fall，或中途被 BD / Step / 格斗等取消打断；
            // 非足止空中远程（如标准 BR）：前摇+持续帧悬停，后摇 35% 轻重力滑翔下落。
            bool airRanged = State == FighterState.Attack && Move != null && Move.Row.Type == MoveType.Ranged && !Grounded;
            bool airStop = State == FighterState.Attack && Move != null &&
                (Move.Row.AirStop || Move.Row.Type == MoveType.Melee) && !Grounded;
            if (airStop || (airRanged && Move.Frame < Move.Row.Startup + Move.Row.Active))
            {
                VerticalSpeed = 0f;
                return;
            }

            // Jump / Fall / DashEnd 吃全重力；空中非足止远程后摇吃 35% 轻重力；空中足止后摇恢复正常重力下落；
            // 其它状态贴地时不垂直积分 —— 否则地面动作的第一帧就会被算成"落地"。
            if (!falling && !dashEnd && !airRanged && !airStop &&
                Height <= SimConfig.Epsilon && VerticalSpeed <= SimConfig.Epsilon)
                return;

            Height += VerticalSpeed * MechMath.SecondsPerFrame;
            float gravityScale = (airRanged && !airStop) ? 0.35f : 1f;
            VerticalSpeed -= MechMath.PerFrame(_cfg.Gravity * gravityScale);

            if (Height >= _cfg.CeilingHeight)
            {
                Height = _cfg.CeilingHeight;
                if (VerticalSpeed > 0f) VerticalSpeed = 0f;
            }

            if (Height <= 0f)
            {
                Height = 0f;
                VerticalSpeed = 0f;
                // 触地即立刻转入着地硬直（对齐 EXVS 非地走机：低空 BD 松手短暂下坠减速，触地即着地，
                // 不在地面额外滑完剩余 40F DashEnd 再吃第二次硬直）。
                OnLanded();
            }
        }

        private void OnLanded()
        {
            VerticalSpeed = 0f;
            SetVelocity(Vec2.Zero);
            _backDashStreak = 0; // 落地即清"连续后 BD"惩罚（惩罚只惩罚一直往后退）

            // 受击 / 倒地不掉进着地硬直，由各自的倒计时接管
            if (FighterStates.IsLocked(State) && State != FighterState.Land) return;

            _landStunFrames = _cfg.LandingStunFrames(Boost.Current, Boost.Overheated);
            Boost.RefillOnLand(); // S5.2：着地瞬间全满，硬直只限制行动
            _landStartedAt = ElapsedFrames; // 输入冻结的下界：只有这一帧之后按的键才"不计时"
            State = FighterState.Land;
            StateFrame = 0;
        }

        private void SetVelocity(Vec2 v) => Velocity = v;

        /// <summary>摇杆（相对瞄准坐标系：Y=前后，X=左右）→ 世界方向。</summary>
        private Vec2 WorldDirection(Vec2 stick)
        {
            // 锁定时基准是**瞄准轴**（自身 → 目标），不是机体朝向。
            // 这样"推后"永远是"朝远离对手的方向退"，本家的后退射击依赖这一条。
            Vec2 forward = Vec2.FromAngle(_hasLockTarget ? _lockFacing : Facing);
            Vec2 right = new Vec2(forward.Y, -forward.X);
            return (forward * stick.Y + right * stick.X).Normalized;
        }

        /// <summary>
        /// BD 期间的方向基准：用**起手时冻结的轴**（`_dashReferenceAxis`），不追实时瞄准轴。
        /// 追实时轴会形成正反馈环 —— 详见 `_dashReferenceAxis` 的注释。
        /// </summary>
        private Vec2 DashSpaceDirection(Vec2 stick)
        {
            Vec2 forward = Vec2.FromAngle(_dashReferenceAxis);
            Vec2 right = new Vec2(forward.Y, -forward.X);
            return (forward * stick.Y + right * stick.X).Normalized;
        }

        /// <summary>
        /// 移动/冲刺时的转身。两套朝向逻辑在这里汇合，避免"锁定一套、移动一套"互相打架：
        ///   - 锁定期（且 `LockHoldsFacing`）：机体始终向瞄准轴收，**不随移动转身**；
        ///   - 无锁定/关掉该开关：老规矩，朝移动方向转。
        /// </summary>
        private void FaceForMovement(Vec2 stick, float degreesPerFrame)
        {
            if (_hasLockTarget && _cfg.LockHoldsFacing)
            {
                FaceTowardsLock();
                return;
            }

            FaceTowards(stick, degreesPerFrame);
        }

        /// <summary>向瞄准轴收（锁定期间唯一的转身来源，速率见 `LockFacingTurnDegreesPerFrame`）。</summary>
        private void FaceTowardsLock()
        {
            Facing = MechMath.TurnTowards(
                Facing, _lockFacing, MechMath.DegreesToRadians(_cfg.LockFacingTurnDegreesPerFrame));
        }

        /// <summary>
        /// AI 用：把朝向收向锁定目标。
        ///
        /// 玩家侧**不走**这条 —— 玩家只在有方向输入或出招时转身（见 `TickGroundedFree`），
        /// 否则落地后会自己拧向敌人，观感就是"视角被强行锁到对手身上"。
        /// AI 没有摇杆，所以要一个显式入口，否则靶机会背对玩家开枪（侧移一步就打不中）。
        /// </summary>
        public void AimAtLock()
        {
            if (_hasLockTarget) FaceTowardsLock();
        }

        private void FaceTowards(Vec2 stick, float degreesPerFrame)
        {
            Vec2 dir = WorldDirection(stick);
            if (dir.SqrLength <= 0f) return;

            float target = MechMath.Atan2(dir.Y, dir.X);
            float step = MechMath.DegreesToRadians(degreesPerFrame);
            Facing = MechMath.TurnTowards(Facing, target, step);
        }

        /// <summary>双击方向判定：同向、窗口内、且这是新的一次方向输入。</summary>
        internal bool RegisterTapAndCheckDouble(Vec2 stick)
        {
            sbyte x = ToAxis(stick.X);
            sbyte y = ToAxis(stick.Y);
            bool same = _hasLastTap && _lastTapX == x && _lastTapY == y;
            bool inWindow = ElapsedFrames - _lastTapTick <= _cfg.DoubleTapWindowFrames;

            _hasLastTap = true;
            _lastTapTick = ElapsedFrames;
            _lastTapX = x;
            _lastTapY = y;

            return same && inWindow;
        }

        /// <summary>
        /// 只平移位置（机体互斥用，见 `SimWorld.SeparateOverlaps`）。
        /// **刻意不清速度、不动朝向、不改状态** —— 推挤表达的是"两台实体站不进同一个点"，
        /// 不是"被撞飞"。用 `PlaceAt` 会顺手把速度清零，那会让贴着对手走路的人每帧被刹停。
        /// </summary>
        internal void NudgePosition(Vec2 delta) => Position += delta;

        public void PlaceAt(Vec2 position, float height, float facing)        {
            Position = position;
            Height = height < 0f ? 0f : height;
            Facing = facing;
            SetVelocity(Vec2.Zero);
            VerticalSpeed = 0f;
        }

        // =====================================================================
        // 锁定接口（由 TargetLock 调用；本类不决定目标是谁 —— C7 单一所有者）
        // =====================================================================

        /// <summary>
        /// 写入瞄准轴。每帧由 `TargetLock` 在机体 Tick **之前**调用一次。
        /// 刻意做成 internal：外部（表现层/测试）只能读，不能直接改朝向的"权威来源"。
        /// </summary>
        internal void SetLockReference(bool hasTarget, float facing, Vec3 targetFoot = default, bool hasTargetPos = false)
        {
            _hasLockTarget = hasTarget;
            if (hasTarget) _lockFacing = MechMath.NormalizeAngle(facing);
            _hasLockTargetPos = hasTarget && hasTargetPos;
            if (_hasLockTargetPos) _lockTargetFoot = targetFoot;
        }

        // =====================================================================
        // 击坠 / 复活（阶段 2 只服务锁定的"目标死亡自动切换"；伤害与复活循环在阶段 3）
        // =====================================================================

        /// <summary>
        /// 标记击坠。阶段 2 没有 HP 与 Cost 结算，所以这里只做"停止行动 + 不再被锁"。
        /// 真正的击坠动作、爆炸、Cost 扣除由判定系统/回合管理接（`C7`：别在这里写结算）。
        /// </summary>
        public void MarkDefeated()
        {
            Alive = false;
            State = FighterState.Down;
            StateFrame = 0;
            Move = null;
            DownFrames = 0;
            HitstunFrames = 0;
            HitstopFrames = 0;
            Invulnerable = true;
            InGuardRecoil = false;
            SetVelocity(Vec2.Zero);
            VerticalSpeed = 0f;
            Height = 0f;
            _buffer.Clear();
            _hasLockTarget = false;
            _hasLockTargetPos = false;
        }

        /// <summary>复活（阶段 2 只用于测试与调试面板）。</summary>
        public void Revive(Vec2 position, float facing)
        {
            Alive = true;
            PlaceAt(position, 0f, facing);
            State = FighterState.Idle;
            StateFrame = 0;
            Move = null;
            HitstunFrames = 0;
            DownFrames = 0;
            Invulnerable = false;
            InGuardRecoil = false;
            Boost.Fill();
            _buffer.Clear();
            _hasLockTarget = false;
            _hasLockTargetPos = false;
            _boostDashEndedAt = int.MinValue / 2;
            _landStartedAt = int.MinValue;
            _landStunFrames = 0;
            _backDashStreak = 0;
            _dashFacing = facing;
            _dashReferenceAxis = facing;
            _dashDir = StepDir.Forward;
            _dashGroup = DashGroup.Ground;
            _cooldownUntilTick.Clear();
            for (int i = 0; i < _moves.Rows.Count; i++)
            {
                MoveRow r = _moves.Rows[i];
                if (r.Ammo >= 0)
                {
                    _ammoLeft[r.Id] = r.Ammo;
                    _reloadFrames[r.Id] = 0;
                }
            }
        }

        // =====================================================================
        // 确定性哈希（G2-1 / G2-16 的断言基础）
        // =====================================================================

        /// <summary>把本机体全部模拟状态混进哈希；不含任何表现量。</summary>
        internal ulong HashInto(ulong h)
        {
            h = SimHash.Mix(h, ElapsedFrames);
            h = SimHash.Mix(h, (int)State);
            h = SimHash.Mix(h, StateFrame);
            h = SimHash.Mix(h, HitstopFrames);
            h = SimHash.Mix(h, HitstunFrames);
            h = SimHash.Mix(h, DownFrames);
            h = SimHash.Mix(h, Invulnerable ? 1 : 0);
            h = SimHash.Mix(h, InGuardRecoil ? 1 : 0);
            h = SimHash.MixFloat(h, Position.X);
            h = SimHash.MixFloat(h, Position.Y);
            h = SimHash.MixFloat(h, Height);
            h = SimHash.MixFloat(h, Facing);
            h = SimHash.MixFloat(h, Velocity.X);
            h = SimHash.MixFloat(h, Velocity.Y);
            h = SimHash.MixFloat(h, VerticalSpeed);
            h = SimHash.MixFloat(h, Boost.Current);
            h = SimHash.Mix(h, Boost.Overheated ? 1 : 0);
            h = SimHash.Mix(h, HitsLanded);
            h = SimHash.Mix(h, DamageDealt);
            h = SimHash.Mix(h, Blocks);
            h = SimHash.Mix(h, ConsecutiveDodges);
            h = SimHash.Mix(h, HitToBoostCancels);
            h = SimHash.Mix(h, HitToStepCancels);
            h = SimHash.Mix(h, RainbowCount);
            h = SimHash.Mix(h, IsRainbowStep ? 1 : 0);
            if (IsRainbowStep)
            {
                h = SimHash.Mix(h, _queuedMelee ? 1 : 0);
                if (_queuedMelee)
                {
                    h = SimHash.MixFloat(h, _queuedStick.X);
                    h = SimHash.MixFloat(h, _queuedStick.Y);
                }
            }
            if (Move != null) h = Move.HashContacts(h);
            h = SimHash.Mix(h, Move == null ? -1 : Move.Frame);

            // BD 的方向量也要进哈希：位移沿 `_dashFacing` 而不是 `Facing`，
            // 漏掉它会出现"位置不同但哈希相同"的假一致（G2-1 的对拍就失去意义）。
            h = SimHash.Mix(h, (int)_dashDir);
            h = SimHash.Mix(h, (int)_dashGroup);
            h = SimHash.MixFloat(h, _dashFacing);
            h = SimHash.MixFloat(h, _dashReferenceAxis);
            h = SimHash.Mix(h, _backDashStreak);

            // 锁定参考也进哈希：否则"锁定改了朝向 → 位置变了"的双跑对拍会对不上（G2-1）
            h = SimHash.Mix(h, _hasLockTarget ? 1 : 0);
            h = SimHash.MixFloat(h, _lockFacing);
            h = SimHash.Mix(h, _hasLockTargetPos ? 1 : 0);
            h = SimHash.MixFloat(h, _lockTargetFoot.X);
            h = SimHash.MixFloat(h, _lockTargetFoot.Y);
            h = SimHash.MixFloat(h, _lockTargetFoot.Z);
            h = SimHash.Mix(h, Alive ? 1 : 0);
            h = SimHash.Mix(h, Team);

            for (int i = 0; i < _moves.Rows.Count; i++)
            {
                MoveRow r = _moves.Rows[i];
                if (r.Ammo >= 0)
                {
                    h = SimHash.Mix(h, AmmoOf(r.Id));
                    h = SimHash.Mix(h, ReloadProgressOf(r.Id));
                }
                if (r.Cooldown > 0)
                {
                    int until = _cooldownUntilTick.TryGetValue(r.Id, out int u) ? u : 0;
                    h = SimHash.Mix(h, until);
                }
            }
            return h;
        }
    }

    /// <summary>确定性哈希工具：只做整数混合，不依赖字符串、字典顺序或浮点打印。</summary>
    public static class SimHash
    {
        public const ulong Seed = 1469598103934665603UL;

        public static ulong Mix(ulong h, int v)
        {
            unchecked
            {
                h ^= (uint)v;
                h *= 1099511628211UL;
                h ^= h >> 32;
                return h;
            }
        }

        public static ulong MixFloat(ulong h, float v) => Mix(h, BitConverter.SingleToInt32Bits(v));

        public static ulong MixBool(ulong h, bool v) => Mix(h, v ? 1 : 0);
    }
}
