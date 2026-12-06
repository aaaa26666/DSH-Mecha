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
    /// 判定（G2-4/G2-5）仍不在这里：它读这里的状态，只通过受击入口写（C7）。
    /// </summary>
    public sealed class SimWorld
    {
        private readonly SimConfig _cfg;
        private readonly List<FighterSim> _fighters = new List<FighterSim>();
        private readonly List<TargetLock> _locks = new List<TargetLock>();

        public int Tick { get; private set; }

        public SimWorld(SimConfig cfg) => _cfg = cfg;

        public SimConfig Config => _cfg;

        public IReadOnlyList<FighterSim> Fighters => _fighters;

        /// <summary>锁定是否已接线。</summary>
        public bool LockEnabled => _locks.Count > 0;

        public FighterSim AddFighter(MoveSet moves, int characterMilliCost, Vec2 position, float facing, int team = -1)
        {
            var f = new FighterSim(_cfg, moves, characterMilliCost, team);
            f.PlaceAt(position, 0f, facing);
            _fighters.Add(f);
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

                _fighters[i].Tick(frame);
            }
            Tick++;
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
            return h;
        }
    }
}
