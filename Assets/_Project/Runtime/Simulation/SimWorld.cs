using System.Collections.Generic;

namespace DSH.Simulation
{
    /// <summary>
    /// 一局模拟的容器：按整数逻辑帧推进（C2），并给出全状态哈希（G2-1 / G2-16 的断言基础）。
    ///
    /// 锁定（`S7` / `G2-8`）在这里接线，但**默认不启用**：
    ///   `EnableLockOn()` 之后，每台机体各有一颗 `TargetLock`，在机体 Tick **之前**跑，
    ///   把瞄准轴写进机体。默认关闭是为了让"只测状态机"的既有断言不被锁定扰动 ——
    ///   这不是"以后记得开"的临时开关，而是**显式接线**：场景/AI/测试谁需要锁定谁自己开。
    ///
    /// 各机体推进后统一检测扫掠接触，再通过受击入口结算同帧命中。
    /// </summary>
    public sealed class SimWorld
    {
        private readonly SimConfig _cfg;
        private readonly List<FighterSim> _fighters = new List<FighterSim>();
        private readonly List<TargetLock> _locks = new List<TargetLock>();

        private readonly List<Vec3> _previousFeet = new List<Vec3>();
        private readonly List<bool> _frozen = new List<bool>();
        private readonly List<(int attacker, int victim, MoveRow row, Vec2 direction, bool blocked)> _contacts =
            new List<(int, int, MoveRow, Vec2, bool)>();
        private readonly List<ProjectileSim> _projectiles = new List<ProjectileSim>();
        private readonly List<ProjectileEvent> _projectileEvents = new List<ProjectileEvent>();
        private int _nextProjectileId;

        public int Tick { get; private set; }

        public SimWorld(SimConfig cfg) => _cfg = cfg;

        public SimConfig Config => _cfg;

        public IReadOnlyList<FighterSim> Fighters => _fighters;

        /// <summary>当前场上所有存活的独立飞行弹丸（表现层只读同步位置与朝向）。</summary>
        public IReadOnlyList<ProjectileSim> Projectiles => _projectiles;

        /// <summary>最近一个逻辑帧内发生的弹丸事件（生成/命中/格挡/消散，供表现层触发 VFX）。</summary>
        public IReadOnlyList<ProjectileEvent> LastProjectileEvents => _projectileEvents;

        /// <summary>锁定是否已接线。</summary>
        public bool LockEnabled => _locks.Count > 0;

        public FighterSim AddFighter(MoveSet moves, int characterMilliCost, Vec2 position, float facing, int team = -1)
        {
            var f = new FighterSim(_cfg, moves, characterMilliCost, team);
            f.PlaceAt(position, 0f, facing);
            _fighters.Add(f);
            _previousFeet.Add(Vec3.Zero);
            _frozen.Add(false);
            return f;
        }

        /// <summary>
        /// 接线锁定系统。可重复调用（后加的机体补齐），重复调用不会重置已有锁定状态。
        /// </summary>
        public void EnableLockOn()
        {
            while (_locks.Count < _fighters.Count) _locks.Add(new TargetLock(_cfg));
        }

        /// <summary>取某台机体的锁定状态；未接线或下标越界返回 null。</summary>
        public TargetLock LockOf(int index) =>
            index >= 0 && index < _locks.Count ? _locks[index] : null;

        /// <summary>复位（重开一局）：清锁定并按当前位置重新上锁。</summary>
        public void ResetLocks()
        {
            for (int i = 0; i < _locks.Count; i++) _locks[i].Reset();
        }

        /// <summary>
        /// 推进一逻辑帧。inputs 按机体下标一一对应；长度不足的机体收到空输入。
        /// lockContext 携带"观察者位置 + 遮挡查询"（§5.4 的相机→目标射线）；不给则不做遮挡判定。
        /// </summary>
        public void Step(IReadOnlyList<InputFrame> inputs, LockContext lockContext = default)
        {
            for (int i = 0; i < _fighters.Count; i++)
            {
                InputFrame frame = inputs != null && i < inputs.Count ? inputs[i] : InputFrame.Empty(Tick);

                // 锁定先跑：机体本帧的输入映射要用本帧的瞄准轴（否则转向永远慢一帧）
                if (i < _locks.Count) _locks[i].Tick(_fighters, frame, i, lockContext);

                FighterSim fighter = _fighters[i];
                _previousFeet[i] = Vec3.FromPlanar(fighter.Position, fighter.Height);
                _frozen[i] = fighter.HitstopFrames > 0;
                fighter.Tick(frame);
            }
            // 全员输入已结算，再切断本帧起步前指向闪避者的追踪。
            for (int i = 0; i < _fighters.Count; i++)
            {
                FighterSim source = _fighters[i];
                if (source.State != FighterState.Attack || source.Move == null) continue;
                int target = LockOf(i)?.TargetIndex ?? -1;
                if (target >= 0 && _fighters[target].State == FighterState.Step && _fighters[target].StateFrame == 1)
                    source.Move.CutTracking(_previousFeet[target]);
            }
            _projectileEvents.Clear();
            SeparateOverlaps();
            TrackIncomingShots();
            SpawnProjectiles();
            TickProjectiles();
            ResolveContacts();
            FinishDodges();
            Tick++;
        }

        /// <summary>
        /// 机体互斥：两台机体的水平距离小于 `SimConfig.MinFighterSeparation` 时把重叠解开
        /// （单帧上限 `MaxSeparationPerFrame`）；高度差超过 `SeparationHeightTolerance` 视为不同层，不处理。
        ///
        /// 为什么必须有这一层：没有它，两个方块可以站在**同一个点**上。那不只是穿模 ——
        /// 锁定瞄准轴取 `Atan2(目标 − 自己)`，重合时这个方向只剩浮点残差、每帧在 0 与 π 之间翻，
        /// 于是两台机体被 `FaceTowardsLock` 拖着**一直旋转**（修复前实测：120 帧累计 46.55 rad ≈ 7.4 圈）。
        ///
        /// 四条刻意的约束：
        ///   1. **只动位置**（`NudgePosition`）—— 不清速度、不改朝向。推挤是"实体不可重叠"，不是"被撞开"；
        ///   2. **谁侵入谁退** —— 只在双方都往对方挤（或被击飞叠在一起）时才各退一半，
        ///      否则"顶着对手走"会把守方当箱子推着满场跑；
        ///   3. **不做瞬移** —— 每帧最多 0.25m，嵌入靠几帧解开，观感是"挤开"而不是"弹开"；
        ///   4. **完全重合时用按下标的确定方向** —— 方向在本体上无定义，但结果必须可复现（`G2-1`）。
        /// </summary>
        private void SeparateOverlaps()
        {
            float min = _cfg.MinFighterSeparation;
            if (min <= 0f || _fighters.Count < 2) return;
            float maxPush = _cfg.MaxSeparationPerFrame;

            for (int i = 0; i < _fighters.Count; i++)
            {
                FighterSim a = _fighters[i];
                if (!a.Alive) continue;

                for (int j = i + 1; j < _fighters.Count; j++)
                {
                    FighterSim b = _fighters[j];
                    if (!b.Alive) continue;

                    // 高度差太大说明两人不在同一层（灰盒 3 个高度层）：水平投影重合也不该互推。
                    if (MechMath.Abs(a.Height - b.Height) > _cfg.SeparationHeightTolerance) continue;

                    // 高速位移（BD / Step / 收尾滑行）**不与敌方互斥**：那是"贴着敌机飞过去"的动作。
                    //
                    // 互斥在这里会变成灾难：BD 每帧 22/60 = 0.367m，而推挤每帧最多 0.25m ——
                    // 追不上就深度嵌入，位置每帧剧烈变化又把瞄准轴带着转，最后变成
                    // **绕着敌机快速公转**（修复前实测：60 帧绕了 22.07 rad ≈ 3.5 圈）。
                    // 高速时允许穿过；穿过之后瞄准轴有退化保护兜底（`LockFacingMinDistance`），不会抖。
                    if (IgnoresSeparation(a) || IgnoresSeparation(b)) continue;

                    Vec2 delta = b.Position - a.Position;
                    float distance = delta.Length;
                    if (distance >= min) continue;

                    Vec2 direction = distance > 1e-4f ? delta / distance : FallbackDirection(i, j);

                    // 预算必须追得上本帧的接近量：否则"我推你赶"会留下永久嵌入，
                    // 嵌入越深、方向变化越猛，观感就从"挤开"变成"抖"。平时按 `MaxSeparationPerFrame`，
                    // 被高速机体撞上时自动放宽到能抵消这一帧的接近速度。
                    float approach = MechMath.Abs(Vec2.Dot(a.Velocity - b.Velocity, direction)) /
                                     MechMath.LogicFrameRate;
                    float budget = MechMath.Max(maxPush, approach * 1.1f);
                    float push = MechMath.Min(min - distance, budget);

                    // 谁在往里挤，谁退。都不挤（比如被击飞落到一起）就各退一半。
                    // 只推"侵入方"是要保证"顶着对手走"不会把对方一路推走 ——
                    // 贴身逼近在格斗里是常态，若推挤把攻方与守方各推一半，守方就会被当成箱子推着满场跑。
                    bool aIntrudes = Vec2.Dot(a.Velocity, direction) > 0f;
                    bool bIntrudes = Vec2.Dot(b.Velocity, direction) < 0f;
                    if (aIntrudes && !bIntrudes)
                    {
                        a.NudgePosition(direction * -push);
                    }
                    else if (bIntrudes && !aIntrudes)
                    {
                        b.NudgePosition(direction * push);
                    }
                    else
                    {
                        a.NudgePosition(direction * (-push * 0.5f));
                        b.NudgePosition(direction * (push * 0.5f));
                    }
                }
            }
        }

        /// <summary>两人站在同一个点上时方向未定义 —— 按机体下标给一个确定的方向（同一输入必得同一结果）。</summary>
        private static Vec2 FallbackDirection(int i, int j) =>
            ((i + j) & 1) == 0 ? new Vec2(1f, 0f) : new Vec2(0f, 1f);

        /// <summary>高速位移：这三种状态配"贴着对手飞过去"，不吃机体互斥。</summary>
        private static bool IgnoresSeparation(FighterSim fighter) =>
            fighter.State == FighterState.BoostDash ||
            fighter.State == FighterState.Step ||
            fighter.State == FighterState.DashEnd;

        private void TrackIncomingShots()
        {
            for (int i = 0; i < _fighters.Count; i++)
            {
                FighterSim source = _fighters[i];
                MoveRuntime shot = source.Move;
                if (source.State != FighterState.Attack || shot == null || shot.Row.Type != MoveType.Ranged) continue;
                if (shot.Frame == 0 && LockOf(i)?.HasTarget == true)
                {
                    int j = LockOf(i).TargetIndex;
                    FighterSim target = _fighters[j];
                    Vec3 aimAxis = AimAxisFor(i, source, shot.Row, Vec2.FromAngle(source.Facing));
                    Capsule3 attackBox = BuildAttackHitbox(source, shot.Row, aimAxis);
                    Capsule3 targetHurt = HurtboxBuilder.ForFighter(target, _cfg);
                    if (CombatSweep.AttackHitboxHitsHurtbox(attackBox, aimAxis, targetHurt, targetHurt))
                        shot.ThreatenedFighter = j;
                }
                if (shot.ThreatenedFighter >= 0)
                {
                    FighterState state = _fighters[shot.ThreatenedFighter].State;
                    if (state == FighterState.Step || state == FighterState.BoostDash) shot.SawEvasion = true;
                }
            }
        }

        private void FinishDodges()
        {
            foreach (FighterSim source in _fighters)
            {
                MoveRuntime shot = source.Move;
                if (source.State != FighterState.Attack || shot == null || shot.ThreatenedFighter < 0 ||
                    shot.Frame != shot.Row.HitboxTo) continue;
                int j = shot.ThreatenedFighter;
                FighterSim target = _fighters[j];
                target.ConsecutiveDodges = target.Alive && shot.SawEvasion && !shot.AlreadyTouched(j)
                    ? target.ConsecutiveDodges + 1 : 0;
                shot.ThreatenedFighter = -1;
            }
        }

        private void SpawnProjectiles()
        {
            const float MuzzleForwardOffset = 0.55f;
            for (int i = 0; i < _fighters.Count; i++)
            {
                FighterSim source = _fighters[i];
                MoveRuntime move = source.Move;
                if (_frozen[i] || !source.Alive || source.State != FighterState.Attack ||
                    move == null || !move.Row.IsProjectile || !move.HasHitbox ||
                    move.Phase != MovePhase.Active || move.SpawnedProjectile)
                    continue;

                move.SpawnedProjectile = true;
                MoveRow row = move.Row;
                Vec2 forward = Vec2.FromAngle(source.Facing);
                Vec3 aimAxis = AimAxisFor(i, source, row, forward);
                Vec3 origin = Vec3.FromPlanar(source.Position, source.Height + row.HitboxHeight) + aimAxis * MuzzleForwardOffset;
                int targetIndex = LockOf(i)?.HasTarget == true ? LockOf(i).TargetIndex : -1;

                var proj = new ProjectileSim(++_nextProjectileId, i, source.Team, targetIndex, row, origin, aimAxis, row.HitboxReach);
                if (move.TrackingCut) proj.CutHoming();
                _projectiles.Add(proj);
                _projectileEvents.Add(new ProjectileEvent(
                    ProjectileEventKind.Spawned, proj.Id, i, targetIndex, row.Id, origin, aimAxis, row.HitboxRadius));
            }
        }

        private void TickProjectiles()
        {
            if (_projectiles.Count == 0) return;

            for (int pIdx = 0; pIdx < _projectiles.Count; pIdx++)
            {
                ProjectileSim proj = _projectiles[pIdx];
                if (!proj.Active) continue;

                // 1. 诱导与 Step 切诱导（目标一旦 Step，永久切断本枚弹丸诱导）
                if (!proj.HomingCut && proj.Row.ProjHoming > SimConfig.Epsilon &&
                    proj.TargetIndex >= 0 && proj.TargetIndex < _fighters.Count)
                {
                    FighterSim tgt = _fighters[proj.TargetIndex];
                    if (!tgt.Alive || (tgt.State == FighterState.Step && tgt.StateFrame == 1))
                    {
                        proj.CutHoming();
                    }
                    else
                    {
                        Vec3 tgtChest = Vec3.FromPlanar(tgt.Position, tgt.Height + _cfg.ChestHeight);
                        Vec3 toTarget = tgtChest - proj.Position;
                        if (toTarget.SqrLength > 1e-4f)
                        {
                            Vec3 desired = toTarget.Normalized;
                            if (Vec3.Dot(proj.Direction, desired) > 0f)
                            {
                                float maxRad = MechMath.DegreesToRadians(MechMath.PerFrame(proj.Row.ProjHoming));
                                proj.SteerTowards(desired, maxRad);
                            }
                        }
                    }
                }

                // 2. 推进本逻辑帧位移（不超过剩余最大射程）
                float stepDist = MechMath.PerFrame(proj.Row.ProjSpeed);
                float remaining = proj.MaxRange - proj.DistanceTraveled;
                float moveDist = MechMath.Min(stepDist, remaining);
                proj.Advance(moveDist);

                // 3. 连续扫掠碰撞检测：弹丸 Hitbox 胶囊 × 目标全身 Hurtbox 胶囊（防高速穿模）
                Capsule3 projHitbox = ProjectileHitbox(proj);
                for (int j = 0; j < _fighters.Count; j++)
                {
                    FighterSim target = _fighters[j];
                    if (j == proj.OwnerIndex || !target.Alive || target.Invulnerable ||
                        (proj.Team >= 0 && proj.Team == target.Team))
                        continue;

                    Capsule3 prevHurt = HurtboxBuilder.ForPreviousFrame(_previousFeet[j], target.State, _cfg);
                    Capsule3 currHurt = HurtboxBuilder.ForFighter(target, _cfg);
                    if (!CombatSweep.ProjectileHitboxHitsHurtbox(projHitbox, prevHurt, currHurt)) continue;

                    Vec2 incomingFrom = proj.PreviousPosition.Planar - target.Position;
                    bool blocked = target.State == FighterState.Guard &&
                        Vec2.Dot(Vec2.FromAngle(target.Facing), incomingFrom) >= 0f;

                    FighterSim owner = _fighters[proj.OwnerIndex];
                    if (blocked)
                    {
                        target.Blocks++;
                    }
                    else
                    {
                        owner.HitsLanded++;
                        owner.DamageDealt += proj.Row.Damage;
                        Vec2 knockDir = proj.Direction.Planar.SqrLength > 1e-6f
                            ? proj.Direction.Planar.Normalized
                            : Vec2.FromAngle(owner.Facing);
                        target.ReceiveAttack(proj.Row, knockDir);
                    }

                    // 独立飞行弹丸命中只冻结受击方（攻方可能早已取消进其他动作）
                    if (target.HitstopFrames < proj.Row.Hitstop) target.ApplyHitstop(proj.Row.Hitstop);

                    _projectileEvents.Add(new ProjectileEvent(
                        blocked ? ProjectileEventKind.Blocked : ProjectileEventKind.Hit,
                        proj.Id, proj.OwnerIndex, j, proj.Row.Id, proj.Position, proj.Direction, proj.Row.HitboxRadius));
                    proj.Deactivate();
                    break;
                }

                // 4. 飞满最大射程自动消散
                if (proj.Active && proj.DistanceTraveled >= proj.MaxRange - SimConfig.Epsilon)
                {
                    _projectileEvents.Add(new ProjectileEvent(
                        ProjectileEventKind.Expired,
                        proj.Id, proj.OwnerIndex, -1, proj.Row.Id, proj.Position, proj.Direction, proj.Row.HitboxRadius));
                    proj.Deactivate();
                }
            }

            // 保序清理已失效弹丸（避免每帧分配新集合）
            int write = 0;
            for (int i = 0; i < _projectiles.Count; i++)
            {
                if (_projectiles[i].Active) _projectiles[write++] = _projectiles[i];
            }
            if (write < _projectiles.Count)
                _projectiles.RemoveRange(write, _projectiles.Count - write);
        }

        private void ResolveContacts()
        {
            _contacts.Clear();
            for (int i = 0; i < _fighters.Count; i++)
            {
                FighterSim source = _fighters[i];
                MoveRuntime move = source.Move;
                if (_frozen[i] || !source.Alive || source.State != FighterState.Attack ||
                    move == null || move.Row.IsProjectile || !move.HasHitbox || move.Phase != MovePhase.Active) continue;

                MoveRow row = move.Row;
                Vec2 forward = Vec2.FromAngle(source.Facing);
                Vec3 aimAxis = AimAxisFor(i, source, row, forward);
                Capsule3 attackHitbox = BuildAttackHitbox(source, row, aimAxis);
                for (int j = 0; j < _fighters.Count; j++)
                {
                    FighterSim target = _fighters[j];
                    if (i == j || !target.Alive || target.Invulnerable || move.AlreadyTouched(j) ||
                        (source.Team >= 0 && source.Team == target.Team)) continue;

                    Capsule3 prevHurt = HurtboxBuilder.ForPreviousFrame(_previousFeet[j], target.State, _cfg);
                    Capsule3 currHurt = HurtboxBuilder.ForFighter(target, _cfg);
                    if (!CombatSweep.AttackHitboxHitsHurtbox(attackHitbox, aimAxis, prevHurt, currHurt)) continue;

                    bool blocked = target.State == FighterState.Guard &&
                        Vec2.Dot(Vec2.FromAngle(target.Facing), source.Position - target.Position) >= 0f;
                    if (blocked) move.LandedBlock = true;
                    else move.LandedHit = true;
                    move.RecordContact(j);
                    _contacts.Add((i, j, row, forward, blocked));
                }
            }

            // Detect every contact before interrupting either side, so trades survive roster order.
            foreach (var contact in _contacts)
            {
                FighterSim source = _fighters[contact.attacker];
                FighterSim target = _fighters[contact.victim];
                MoveRow row = contact.row;
                if (contact.blocked)
                {
                    target.Blocks++;
                    // 格斗打在对方防御上：攻方被弹开并进入不可取消的特殊硬直（盾弾かれ）
                    if (row.Type == MoveType.Melee)
                        source.ApplyGuardRecoil(-contact.direction);
                }
                else
                {
                    Vec2 hitDir = contact.direction;
                    if (row.Type == MoveType.Melee)
                        hitDir = AlignMeleePairOnHit(source, target, row, hitDir);
                    source.HitsLanded++;
                    source.DamageDealt += row.Damage;
                    target.ReceiveAttack(row, hitDir);
                }
                if (source.HitstopFrames < row.Hitstop) source.ApplyHitstop(row.Hitstop);
                if (target.HitstopFrames < row.Hitstop) target.ApplyHitstop(row.Hitstop);
            }
        }

        /// <summary>
        /// 判定射线方向：带 lock_turn 的锁定招式水平沿机体当前朝向（起手或突进刹停时已执行起手追尾），
        /// 垂直俯仰角 3D 指向锁定目标胸口（解决空中主射或空中俯冲格斗从地面目标头顶挥空，同时保留前摇期被横向绕枪的空间）。
        /// </summary>
        private Vec3 AimAxisFor(int attackerIndex, FighterSim source, MoveRow row, Vec2 forward)
        {
            if (row.LockTurn)
            {
                TargetLock lk = LockOf(attackerIndex);
                if (lk != null && lk.HasTarget && lk.TargetIndex >= 0 && lk.TargetIndex < _fighters.Count)
                {
                    FighterSim locked = _fighters[lk.TargetIndex];
                    if (locked.Alive)
                    {
                        Vec3 foot = source.Move.TrackingCut ? source.Move.CutFoot : Vec3.FromPlanar(locked.Position, locked.Height);
                        float planarDist = (foot.Planar - source.Position).Length;
                        float dz = foot.Z + _cfg.ChestHeight - (source.Height + row.HitboxHeight);
                        if (planarDist > 1e-4f || MechMath.Abs(dz) > 1e-4f)
                        {
                            Vec3 aimed = Vec3.FromPlanar(forward * MechMath.Max(planarDist, 1e-3f), dz);
                            if (aimed.SqrLength > 1e-6f) return aimed.Normalized;
                        }
                    }
                }
            }
            return Vec3.FromPlanar(forward, 0f);
        }

        /// <summary>查询指定机体的全身受击框（Hurtbox 胶囊，只读供表现层调试显示与测试验证）。</summary>
        public Capsule3 HurtboxOf(int index) => HurtboxBuilder.ForFighter(_fighters[index], _cfg);

        /// <summary>查询指定机体当前活跃的近战/非弹丸远程攻击框（Attack Hitbox 胶囊）。</summary>
        public bool TryGetActiveAttackHitbox(int index, out Capsule3 hitbox)
        {
            hitbox = default;
            if (index < 0 || index >= _fighters.Count) return false;
            FighterSim source = _fighters[index];
            MoveRuntime move = source.Move;
            if (!source.Alive || source.State != FighterState.Attack ||
                move == null || move.Row.IsProjectile || !move.HasHitbox || move.Phase != MovePhase.Active)
                return false;

            Vec2 forward = Vec2.FromAngle(source.Facing);
            Vec3 aimAxis = AimAxisFor(index, source, move.Row, forward);
            hitbox = BuildAttackHitbox(source, move.Row, aimAxis);
            return true;
        }

        /// <summary>返回飞行弹丸本逻辑帧的扫掠攻击框（Projectile Hitbox 胶囊）。</summary>
        public static Capsule3 ProjectileHitbox(ProjectileSim proj) =>
            new Capsule3(proj.PreviousPosition, proj.Position, proj.Row.HitboxRadius);

        private static Capsule3 BuildAttackHitbox(FighterSim source, MoveRow row, Vec3 aimAxis)
        {
            Vec3 origin = Vec3.FromPlanar(source.Position, source.Height + row.HitboxHeight);
            Vec3 tip = origin + aimAxis * row.HitboxReach;
            return new Capsule3(origin, tip, row.HitboxRadius);
        }

        /// <summary>
        /// 近战命中瞬间将攻防双方拉齐（高度对齐、正对朝向、标准贴身间距），
        /// 确保后续顿帧、受击硬直与连段派生动画严丝合缝。
        /// </summary>
        private Vec2 AlignMeleePairOnHit(FighterSim source, FighterSim target, MoveRow row, Vec2 fallbackDir)
        {
            Vec2 planar = target.Position - source.Position;
            float planarDist = planar.Length;
            Vec2 dir = planarDist > 1e-4f ? planar / planarDist : fallbackDir;
            if (dir.SqrLength <= 1e-6f) dir = Vec2.FromAngle(source.Facing);

            float attackerFacing = MechMath.Atan2(dir.Y, dir.X);
            float victimFacing = MechMath.Atan2(-dir.Y, -dir.X);

            // 任一方贴地则拉齐至地面，否则双方在空中拉齐至攻方高度
            bool eitherGrounded = source.Height <= 0.05f || target.Height <= 0.05f;
            float alignedHeight = eitherGrounded ? 0f : MechMath.Clamp(source.Height, 0f, _cfg.CeilingHeight);

            // 仅当目标当前位于正常近战接触圈内时拉齐水平间距（避免帧间极高速穿越样本被强行瞬移拉回）
            float maxSnapDist = row.HitboxReach + row.HitboxRadius + _cfg.HurtRadius;
            Vec2 alignedTargetPos = (_cfg.MeleeAlignDistance > 0f && planarDist <= maxSnapDist)
                ? source.Position + dir * _cfg.MeleeAlignDistance
                : target.Position;

            source.AlignMeleePose(source.Position, alignedHeight, attackerFacing);
            target.AlignMeleePose(alignedTargetPos, alignedHeight, victimFacing);
            return dir;
        }

        /// <summary>全状态哈希。同一逻辑帧序列必须给出同一个值（G2-1）。</summary>
        public ulong StateHash()
        {
            ulong h = SimHash.Seed;
            h = SimHash.Mix(h, Tick);
            h = SimHash.Mix(h, _fighters.Count);
            for (int i = 0; i < _fighters.Count; i++)
                h = _fighters[i].HashInto(h);
            for (int i = 0; i < _locks.Count; i++)
                h = _locks[i].HashInto(h);
            h = SimHash.Mix(h, _nextProjectileId);
            h = SimHash.Mix(h, _projectiles.Count);
            for (int i = 0; i < _projectiles.Count; i++)
                h = _projectiles[i].HashInto(h);
            return h;
        }
    }
}
