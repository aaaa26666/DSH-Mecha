using System.Collections.Generic;

namespace DSH.Simulation
{
    /// <summary>取消目标：CSV 的 cancel_to 列解析结果。</summary>
    public enum CancelKind
    {
        None = 0,
        BoostDash,
        Step,
        Jump,
        Guard,
        Move,
    }

    /// <summary>
    /// 一个招式的**运行时**：帧号 + 取消窗口 + 相位推导。
    ///
    /// C4 的落地方式：相位不是字段，是 `MoveRow.PhaseAt(frame)` 的纯函数结果。
    /// 这里只持有"走到第几帧"，不持有"现在处于什么相位"。
    /// </summary>
    public sealed class MoveRuntime
    {
        private readonly HashSet<string> _cancelTargets;

        internal int ThreatenedFighter = -1;
        internal bool SawEvasion;
        internal bool LandedHit;
        internal bool LandedBlock;
        internal bool SpawnedProjectile;

        // 虹 Step 输入属于本招，不能跨招式或受击残留。按住时刷新首推，回中后计时。
        private Vec2 _firstTap;
        private int _neutralFrames;
        internal Vec2 RainbowInput;
        internal bool FollowRainbow;
        internal Vec2 FollowStick;
        public bool AllowsRainbow => Row.Type == MoveType.Melee && Row.CancelFrom >= 0 &&
            _cancelTargets.Contains("step") && !LandedBlock &&
            (InRush || Phase == MovePhase.Startup || Phase == MovePhase.Active || LandedHit || CancelWindowOpen);

        internal void ReadRainbowInput(Vec2 stick, int window)
        {
            if (!AllowsRainbow) return;
            if (stick.SqrLength == 0f)
            {
                if (_firstTap.SqrLength > 0f && ++_neutralFrames >= window) _firstTap = Vec2.Zero;
                return;
            }
            if (_neutralFrames > 0 && stick.X == _firstTap.X && stick.Y == _firstTap.Y)
                RainbowInput = stick;
            _firstTap = stick;
            _neutralFrames = 0;
        }

        // 只冻结已出手的这一招，新招重新取锁定目标。
        public bool TrackingCut { get; private set; }
        internal Vec3 CutFoot { get; private set; }
        internal void CutTracking(Vec3 foot)
        {
            if (TrackingCut) return;
            TrackingCut = true;
            CutFoot = foot;
        }

        /// <summary>本招式是否已命中对手（只读，供表现层招式运镜判定“命中才切镜头”）。</summary>
        public bool HasLandedHit => LandedHit;

        /// <summary>本招式是否已被对手防御（只读，被防弹开时禁止切入运镜）。</summary>
        public bool HasLandedBlock => LandedBlock;

        /// <summary>本招式是否已发射飞行弹丸（只读，供表现层触发开火 FOV 脉冲与轻后坐力震屏）。</summary>
        public bool HasSpawnedProjectile => SpawnedProjectile;

        /// <summary>是否处于格斗起手锁定突进子阶段（突进中不出 Hitbox，贴近或跑满距离后才切入出招第 0 帧）。</summary>
        public bool InRush { get; private set; }

        /// <summary>格斗突进已累计飞行距离（米）。</summary>
        public float RushTraveled { get; private set; }

        /// <summary>
        /// 横向起手方向符号：-1 = 向左绕枪，+1 = 向右绕枪，0 = 中立直线。
        /// 横格后续连段派生（S1 → S2 → S3）自动继承起手段的 SideSign，供运镜与表现层镜像使用。
        /// </summary>
        public int SideSign { get; }
        internal float RushStartFacing { get; }

        private readonly List<int> _contacts = new List<int>();
        internal bool AlreadyTouched(int index) => _contacts.Contains(index);
        internal void RecordContact(int index) => _contacts.Add(index);

        internal ulong HashContacts(ulong hash)
        {
            hash = SimHash.Mix(hash, ThreatenedFighter);
            hash = SimHash.Mix(hash, SawEvasion ? 1 : 0);
            hash = SimHash.Mix(hash, LandedHit ? 1 : 0);
            hash = SimHash.Mix(hash, LandedBlock ? 1 : 0);
            hash = SimHash.Mix(hash, SpawnedProjectile ? 1 : 0);
            hash = SimHash.Mix(hash, InRush ? 1 : 0);
            hash = SimHash.MixFloat(hash, RushTraveled);
            hash = SimHash.Mix(hash, SideSign);
            hash = SimHash.MixFloat(hash, _firstTap.X);
            hash = SimHash.MixFloat(hash, _firstTap.Y);
            hash = SimHash.Mix(hash, _neutralFrames);
            hash = SimHash.MixFloat(hash, RainbowInput.X);
            hash = SimHash.MixFloat(hash, RainbowInput.Y);
            hash = SimHash.Mix(hash, FollowRainbow ? 1 : 0);
            if (FollowRainbow)
            {
                hash = SimHash.MixFloat(hash, FollowStick.X);
                hash = SimHash.MixFloat(hash, FollowStick.Y);
            }
            hash = SimHash.Mix(hash, TrackingCut ? 1 : 0);
            if (TrackingCut)
            {
                hash = SimHash.MixFloat(hash, CutFoot.X);
                hash = SimHash.MixFloat(hash, CutFoot.Y);
                hash = SimHash.MixFloat(hash, CutFoot.Z);
            }
            if (InRush && SideSign != 0) hash = SimHash.MixFloat(hash, RushStartFacing);
            hash = SimHash.Mix(hash, _contacts.Count);
            foreach (int index in _contacts) hash = SimHash.Mix(hash, index);
            return hash;
        }

        public readonly MoveRow Row;

        /// <summary>招式内帧号，0 起：0..startup-1 発生 / startup..startup+active-1 持続 / 之后 後摇。</summary>
        public int Frame { get; private set; }

        public MoveRuntime(MoveRow row, bool startInRush = false, int sideSign = 0, float rushStartFacing = 0f)
        {
            Row = row;
            Frame = 0;
            InRush = startInRush;
            RushStartFacing = rushStartFacing;
            RushTraveled = 0f;
            SideSign = sideSign < 0 ? -1 : (sideSign > 0 ? 1 : 0);
            _cancelTargets = ParseCancelTargets(row.CancelTo);
        }

        public MovePhase Phase => InRush ? MovePhase.Startup : Row.PhaseAt(Frame);

        public bool IsFinished => !InRush && Frame >= Row.TotalFrames;

        /// <summary>本帧是否有判定（突进期无判定；只在持続帧内，且 CSV 的 hitbox 窗口覆盖本帧）。</summary>
        public bool HasHitbox => !InRush && Row.HasHitboxAt(Frame);

        /// <summary>
        /// 本帧是否已进入取消窗口（cancel_from = -1 表示整招不可取消；
        /// 若 whiff_lock = 1，则空挥未命中时整段收招完全锁死不可取消）。
        /// </summary>
        public bool CancelWindowOpen =>
            !InRush && Row.CancelFrom >= 0 && Frame >= Row.CancelFrom && (!Row.WhiffLock || LandedHit);

        internal void AdvanceRush(float meters) => RushTraveled += meters;

        internal void EndRush()
        {
            InRush = false;
            Frame = 0;
        }

        /// <summary>取消窗口是否允许取消到某一类动作。</summary>
        public bool CanCancelTo(CancelKind kind)
        {
            if (!CancelWindowOpen) return false;
            switch (kind)
            {
                case CancelKind.BoostDash: return _cancelTargets.Contains("bd");
                case CancelKind.Step: return _cancelTargets.Contains("step");
                case CancelKind.Jump: return _cancelTargets.Contains("jump");
                case CancelKind.Guard: return _cancelTargets.Contains("guard");
                default: return false;
            }
        }

        /// <summary>取消窗口是否允许取消到某个具体招式 id。</summary>
        public bool CanCancelToMove(string moveId) =>
            CancelWindowOpen && moveId != null && _cancelTargets.Contains(moveId.ToLowerInvariant());

        /// <summary>取消窗口是否允许取消到目标招式（支持具体招式 id，或类别标签 melee / special）。</summary>
        public bool CanCancelToMove(MoveRow target)
        {
            if (!CancelWindowOpen) return false;
            if (!string.IsNullOrEmpty(target.Id) && _cancelTargets.Contains(target.Id.ToLowerInvariant()))
                return true;
            if (target.Type == MoveType.Melee && _cancelTargets.Contains("melee"))
                return true;
            if (target.Type == MoveType.Special && _cancelTargets.Contains("special"))
                return true;
            return false;
        }

        /// <summary>推进一帧。</summary>
        public void Advance() => Frame++;

        private static HashSet<string> ParseCancelTargets(string cancelTo)
        {
            var set = new HashSet<string>();
            if (string.IsNullOrEmpty(cancelTo)) return set;

            string[] parts = cancelTo.Split(';');
            for (int i = 0; i < parts.Length; i++)
            {
                string t = parts[i].Trim().ToLowerInvariant();
                if (t.Length > 0) set.Add(t);
            }
            return set;
        }
    }
}
