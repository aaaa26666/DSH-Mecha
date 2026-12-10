using System.Collections.Generic;

namespace DSH.Simulation
{
    /// <summary>
    /// 每帧喂给锁定系统的**外部观测**：观察者位置（通常是相机）与遮挡查询。
    ///
    /// 为什么要外部喂：§5.4 的判定是「相机→目标射线」，相机在表现层；
    /// 但"射线被挡多久算丢失"是规则，属模拟层。所以规则留在这里，观测从外面传进来。
    /// 传 null 探针 = 不做遮挡判定（单测只验切换逻辑时的常规姿势）。
    /// </summary>
    public readonly struct LockContext
    {
        public readonly Vec3 Observer;
        public readonly ILockOcclusionProbe Occlusion;

        public LockContext(Vec3 observer, ILockOcclusionProbe occlusion)
        {
            Observer = observer;
            Occlusion = occlusion;
        }

        /// <summary>无观察者、无遮挡：只跑选择与切换逻辑。</summary>
        public static LockContext None => new LockContext(Vec3.Zero, null);
    }

    /// <summary>
    /// 锁定系统（`S7` / `G2-8`）—— 一台机体一颗，纯 C#，不认引擎。
    ///
    /// 已定的**结构**（数值是 `[待填]`，放 SimConfig）：
    ///   1. 强制锁定：只要场上还有可选目标，就一定有锁定目标，不存在"空锁"状态。
    ///   2. 切换优先级：视线夹角 + 距离加权；带方向输入时走锥形定向切换。
    ///   3. **自动切锁只有一条**：当前目标**死亡** → 切到仍存活的敌方。
    ///      遮挡、超距离、看不见 —— 一律**保持锁定**，不许自己跑掉（2026-12-06 修正，见 §10）。
    ///   4. 切回延迟：一次切换后若干帧内忽略再次切换，防连按切花。
    ///
    /// 为什么把"遮挡即丢失"删掉：那是把**视觉判断**塞进了锁定规则。
    /// 锁定的语义是"玩家的意图指向谁"，不是"玩家此刻看不看得见谁"。
    /// 被柱子挡住时自动跳到另一个人身上，等于系统替玩家改了目标 —— 本作不做这件事。
    /// 遮挡仍然统计（`OccludedStreak`），只是**只用于观测**：HUD、录像分析、以后的视觉提示。
    ///
    /// 刻意不做的事：
    ///   - 不写 FighterSim 的状态，只通过 SetLockReference 告诉它"瞄准轴在哪个方向"。
    ///   - 不做"平滑"——平滑是相机的事；逻辑层瞬切，否则会出现"看着目标却打不到"。
    ///   - 不排序用 List.Sort（不稳定）；候选顺序影响切换结果，必须是确定性的（`G2-1`）。
    /// </summary>
    public sealed class TargetLock
    {
        private readonly SimConfig _cfg;

        private int _targetIndex = -1;
        private int _cooldown;
        private int _occludedStreak;
        private int _switchCount;
        private int _lossCount;
        private float _lockFacing;

        public TargetLock(SimConfig cfg)
        {
            _cfg = cfg;
        }

        /// <summary>当前锁定目标在 world.Fighters 里的下标；-1 = 没有目标（场上只剩自己）。</summary>
        public int TargetIndex => _targetIndex;

        public bool HasTarget => _targetIndex >= 0;

        /// <summary>玩家主动切换的次数（`G2-8` 的程序计数，也上 HUD）。</summary>
        public int SwitchCount => _switchCount;

        /// <summary>
        /// 自动切换的次数。**只可能是"目标死亡"这一种原因** ——
        /// 遮挡与超距离都不再触发自动切换（见类注释 3）。
        /// </summary>
        public int LossCount => _lossCount;

        /// <summary>瞄准轴（自身 → 目标，弧度）。没有目标时等于机体朝向，由调用方决定怎么用。</summary>
        public float LockFacing => _lockFacing;

        /// <summary>
        /// 当前目标被完全遮挡的连续帧数。**纯观测量**：不上 HUD 判据、不参与切换。
        /// </summary>
        public int OccludedStreak => _occludedStreak;

        public void Reset()
        {
            _targetIndex = -1;
            _cooldown = 0;
            _occludedStreak = 0;
            _switchCount = 0;
            _lossCount = 0;
            _lockFacing = 0f;
        }

        /// <summary>
        /// 推进一帧。必须在机体 Tick **之前**调用 —— 机体要用本帧的瞄准轴来映射输入。
        /// </summary>
        public void Tick(IReadOnlyList<FighterSim> fighters, InputFrame input, int selfIndex, LockContext ctx)
        {
            if (fighters == null || selfIndex < 0 || selfIndex >= fighters.Count)
            {
                ClearReference(fighters, selfIndex);
                return;
            }

            FighterSim self = fighters[selfIndex];
            if (!self.Alive)
            {
                _targetIndex = -1;
                ClearReference(fighters, selfIndex);
                return;
            }

            if (_cooldown > 0) _cooldown--;

            // ---- ① 当前目标是否还算数：**只有死亡（或不再是敌方）才会失去锁定** ----
            bool keep = IsStillLockable(fighters, selfIndex, _targetIndex);

            if (keep && ctx.Occlusion != null)
            {
                // 遮挡只做观测，**不触发切换**：看不见 ≠ 失去锁定
                FighterSim target = fighters[_targetIndex];
                Vec3 from = ctx.Observer;
                Vec3 to = Vec3.FromPlanar(target.Position, target.Height + _cfg.ChestHeight);
                if (ctx.Occlusion.IsBlocked(from, to)) _occludedStreak++;
                else _occludedStreak = 0;
            }
            else
            {
                _occludedStreak = 0;
            }

            if (!keep)
            {
                // 唯一走到这里的正常原因是"原目标死亡"（或开局还没有目标、目标下标失效）
                int previous = _targetIndex;
                _targetIndex = PickBest(fighters, selfIndex, exclude: previous);
                _occludedStreak = 0;
                if (previous >= 0) _lossCount++;
            }

            // ---- ② 玩家主动切换（切回延迟内忽略，防连按切花）----
            if (input.WasPressed(InputButtons.LockSwitch) && _cooldown <= 0)
            {
                int switched = input.HasDirection
                    ? PickByDirection(fighters, selfIndex, input.MoveX, input.MoveY)
                    : PickNext(fighters, selfIndex);

                if (switched >= 0 && switched != _targetIndex)
                {
                    _targetIndex = switched;
                    _switchCount++;
                }
                _cooldown = _cfg.LockSwitchCooldownFrames;
                _occludedStreak = 0;
            }

            // ---- ③ 把瞄准轴写给机体 ----
            if (_targetIndex >= 0 && _targetIndex < fighters.Count)
            {
                FighterSim target = fighters[_targetIndex];
                Vec2 delta = target.Position - self.Position;

                // 目标贴在自己身上时这个方向**没有意义**：`Atan2` 的输入只剩浮点残差，
                // 结果每帧在 0 与 π 之间翻，机体会被 `FaceTowardsLock` 拖着一直转。
                // 这时保持上一帧的瞄准轴（开局就重叠则停在初始值），而不是重算一个噪声方向。
                // 正常的"贴近"由 `SimWorld.SeparateOverlaps` 保证不会退化到这一步。
                if (delta.SqrLength > _cfg.LockFacingMinDistance * _cfg.LockFacingMinDistance)
                    _lockFacing = MechMath.Atan2(delta.Y, delta.X);

                self.SetLockReference(true, _lockFacing, Vec3.FromPlanar(target.Position, target.Height), true);
            }
            else
            {
                self.SetLockReference(false, self.Facing);
            }
        }

        private void ClearReference(IReadOnlyList<FighterSim> fighters, int selfIndex)
        {
            if (fighters == null || selfIndex < 0 || selfIndex >= fighters.Count) return;
            FighterSim self = fighters[selfIndex];
            if (self != null) self.SetLockReference(false, self.Facing);
        }

        // =====================================================================
        // 候选与打分
        // =====================================================================

        /// <summary>
        /// **候选筛选**（只在"自动选一个目标"和"玩家切换"时用）：存活 / 非队友 / 在最大锁定距离内。
        /// 注意它**不是**"当前目标还算不算数"的判据 —— 那个是 `IsStillLockable`。
        /// 这两件事必须分开：把候选条件拿来判"已锁的目标是否有效"，就会在目标跑远时自动脱锁。
        /// </summary>
        private bool IsSelectable(IReadOnlyList<FighterSim> fighters, int selfIndex, int index)
        {
            if (index < 0 || index >= fighters.Count) return false;
            if (index == selfIndex) return false;

            FighterSim self = fighters[selfIndex];
            FighterSim target = fighters[index];
            if (target == null || !target.Alive) return false;
            if (self.Team >= 0 && target.Team >= 0 && self.Team == target.Team) return false; // 队友不可锁（2v2 预留）

            return Vec2Distance(self.Position, target.Position) <= _cfg.LockMaxDistance;
        }

        /// <summary>
        /// **已锁住的目标是否还算数**。只看：下标有效、不是自己、活着、不是队友。
        ///
        /// **刻意不检查距离、不检查遮挡**：这两条都不该让锁定自己跑掉。
        /// 目标跑出 `LockMaxDistance` 或被柱子挡住时，锁定仍然挂在他身上 ——
        /// 玩家看不见可以自己按切换键，但系统不许替他改目标。
        /// </summary>
        private bool IsStillLockable(IReadOnlyList<FighterSim> fighters, int selfIndex, int index)
        {
            if (index < 0 || index >= fighters.Count) return false;
            if (index == selfIndex) return false;

            FighterSim self = fighters[selfIndex];
            FighterSim target = fighters[index];
            if (target == null || !target.Alive) return false;
            if (self.Team >= 0 && target.Team >= 0 && self.Team == target.Team) return false;

            return true;
        }

        private static float Vec2Distance(Vec2 a, Vec2 b) => (b - a).Length;

        /// <summary>
        /// 优先级打分：视线夹角（越正越优先）+ 距离（越近越优先）。S7 权重是 `[待填]`，
        /// 这里只保证"结构正确、顺序确定"。
        ///
        /// 夹角基准用**当前瞄准轴**（已锁定时就是目标方向），而不是机体朝向 ——
        /// 否则背对目标时朝向一变，分数跟着翻，切换会跳。
        /// </summary>
        private float Score(IReadOnlyList<FighterSim> fighters, int selfIndex, int index, float aimAxis)
        {
            FighterSim self = fighters[selfIndex];
            FighterSim target = fighters[index];

            Vec2 delta = target.Position - self.Position;
            float distance = delta.Length;
            if (distance > _cfg.LockMaxDistance) return float.NegativeInfinity;

            float angle = 0f;
            if (distance > 1e-4f)
            {
                float toTarget = MechMath.Atan2(delta.Y, delta.X);
                angle = MechMath.Abs(MechMath.DeltaAngle(aimAxis, toTarget));
            }

            float angleScore = 1f - MechMath.Clamp(angle / 3.14159265f, 0f, 1f);
            float distanceScore = 1f - MechMath.Clamp(distance / _cfg.LockMaxDistance, 0f, 1f);
            return _cfg.LockAngleWeight * angleScore + _cfg.LockDistanceWeight * distanceScore;
        }

        /// <summary>
        /// 按 (分数降序, 下标升序) 取候选顺序 —— 自己写的插入排序，保证稳定与确定性。
        /// 用 List.Sort 会让同分目标的顺序随运行时变化，回放就会飘（`G2-16`）。
        /// </summary>
        private List<int> RankCandidates(IReadOnlyList<FighterSim> fighters, int selfIndex, int exclude)
        {
            float aimAxis = HasTarget ? _lockFacing : fighters[selfIndex].Facing;
            var ranked = new List<int>(fighters.Count);
            var scores = new List<float>(fighters.Count);

            for (int i = 0; i < fighters.Count; i++)
            {
                if (i == exclude) continue;
                if (!IsSelectable(fighters, selfIndex, i)) continue;

                float score = Score(fighters, selfIndex, i, aimAxis);
                if (float.IsNegativeInfinity(score)) continue;

                // 插入排序：分数高的在前；同分时下标小的在前
                int at = ranked.Count;
                for (int k = 0; k < ranked.Count; k++)
                {
                    if (score > scores[k] + 1e-6f || (MechMath.Approximately(score, scores[k], 1e-6f) && i < ranked[k]))
                    {
                        at = k;
                        break;
                    }
                }
                ranked.Insert(at, i);
                scores.Insert(at, score);
            }
            return ranked;
        }

        private int PickBest(IReadOnlyList<FighterSim> fighters, int selfIndex, int exclude)
        {
            List<int> ranked = RankCandidates(fighters, selfIndex, exclude);
            if (ranked.Count > 0) return ranked[0];

            // 排除自己后没人了：允许回头选被排除的那个（"目标死了但场上还有它之外的人"不会走到这里）
            if (exclude >= 0 && IsSelectable(fighters, selfIndex, exclude)) return exclude;
            return -1;
        }

        /// <summary>无方向输入的切换：按优先级列表循环到下一个（不是"最近的"，是"下一个"）。</summary>
        private int PickNext(IReadOnlyList<FighterSim> fighters, int selfIndex)
        {
            List<int> ranked = RankCandidates(fighters, selfIndex, -1);
            if (ranked.Count == 0) return -1;
            if (ranked.Count == 1) return ranked[0];

            int at = ranked.IndexOf(_targetIndex);
            if (at < 0) return ranked[0];
            return ranked[(at + 1) % ranked.Count];
        }

        /// <summary>
        /// 方向型切换：在"瞄准轴坐标系"里把摇杆方向换算成世界方向，
        /// 取锥形（`LockStickConeDegrees`）内夹角最小的候选；锥内没人就退回按优先级切换。
        /// </summary>
        private int PickByDirection(IReadOnlyList<FighterSim> fighters, int selfIndex, sbyte moveX, sbyte moveY)
        {
            FighterSim self = fighters[selfIndex];
            float axis = HasTarget ? _lockFacing : self.Facing;

            Vec2 forward = Vec2.FromAngle(axis);
            Vec2 right = new Vec2(forward.Y, -forward.X);
            Vec2 stick = new Vec2(moveX, moveY);
            Vec2 worldDir = (forward * stick.Y + right * stick.X).Normalized;
            if (worldDir.SqrLength <= 0f) return PickNext(fighters, selfIndex);

            float wanted = MechMath.Atan2(worldDir.Y, worldDir.X);
            float cone = MechMath.DegreesToRadians(_cfg.LockStickConeDegrees);

            int best = -1;
            float bestAngle = float.MaxValue;
            float bestDistance = float.MaxValue;

            for (int i = 0; i < fighters.Count; i++)
            {
                if (i == selfIndex || !IsSelectable(fighters, selfIndex, i)) continue;

                Vec2 delta = fighters[i].Position - self.Position;
                float distance = delta.Length;
                if (distance <= 1e-4f) continue;

                float angle = MechMath.Abs(MechMath.DeltaAngle(wanted, MechMath.Atan2(delta.Y, delta.X)));
                if (angle > cone) continue;

                // 角度优先，同角度取近的；再同则取下标小的（确定性）
                if (angle < bestAngle - 1e-6f ||
                    (MechMath.Approximately(angle, bestAngle, 1e-6f) && distance < bestDistance - 1e-6f))
                {
                    best = i;
                    bestAngle = angle;
                    bestDistance = distance;
                }
            }

            return best >= 0 ? best : PickNext(fighters, selfIndex);
        }

        // =====================================================================
        // 确定性哈希
        // =====================================================================

        internal ulong HashInto(ulong h)
        {
            h = SimHash.Mix(h, _targetIndex);
            h = SimHash.Mix(h, _cooldown);
            h = SimHash.Mix(h, _occludedStreak);
            h = SimHash.Mix(h, _switchCount);
            h = SimHash.Mix(h, _lossCount);
            return h;
        }
    }
}
