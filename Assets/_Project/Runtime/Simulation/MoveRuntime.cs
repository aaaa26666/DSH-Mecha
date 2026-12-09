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
        internal bool SpawnedProjectile;

        private readonly List<int> _contacts = new List<int>();
        internal bool AlreadyTouched(int index) => _contacts.Contains(index);
        internal void RecordContact(int index) => _contacts.Add(index);

        internal ulong HashContacts(ulong hash)
        {
            hash = SimHash.Mix(hash, ThreatenedFighter);
            hash = SimHash.Mix(hash, SawEvasion ? 1 : 0);
            hash = SimHash.Mix(hash, LandedHit ? 1 : 0);
            hash = SimHash.Mix(hash, SpawnedProjectile ? 1 : 0);
            hash = SimHash.Mix(hash, _contacts.Count);
            foreach (int index in _contacts) hash = SimHash.Mix(hash, index);
            return hash;
        }

        public readonly MoveRow Row;

        /// <summary>招式内帧号，0 起：0..startup-1 発生 / startup..startup+active-1 持続 / 之后 後摇。</summary>
        public int Frame { get; private set; }

        public MoveRuntime(MoveRow row)
        {
            Row = row;
            Frame = 0;
            _cancelTargets = ParseCancelTargets(row.CancelTo);
        }

        public MovePhase Phase => Row.PhaseAt(Frame);

        public bool IsFinished => Frame >= Row.TotalFrames;

        /// <summary>本帧是否有判定（只在持続帧内，且 CSV 的 hitbox 窗口覆盖本帧）。</summary>
        public bool HasHitbox => Row.HasHitboxAt(Frame);

        /// <summary>本帧是否已进入取消窗口（cancel_from = -1 表示整招不可取消）。</summary>
        public bool CancelWindowOpen => Row.CancelFrom >= 0 && Frame >= Row.CancelFrom;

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
