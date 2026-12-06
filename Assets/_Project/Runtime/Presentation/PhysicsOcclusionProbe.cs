using UnityEngine;
using DSH.Simulation;

namespace DSH.Presentation
{
    /// <summary>
    /// 物理遮挡查询（正式场景用）：从相机到目标胸口做一次 `Physics.Linecast`。
    ///
    /// 两条使用约束写在这里，免得以后踩：
    ///   1. **LayerMask 必须排除角色与相机自身**，否则射线第一下就撞到自己，锁定会一直丢。
    ///   2. 物理结果属**外部输入**：回放（`Q28`）要把它和输入帧一起录，否则同一段回放
    ///      可能因为"柱子的碰撞体没加载完"而给出不同的锁定结果。灰盒场地优先用
    ///      `BoxOcclusionProbe`（纯数学 AABB，天生确定）。
    /// </summary>
    public sealed class PhysicsOcclusionProbe : ILockOcclusionProbe
    {
        private readonly int _mask;

        public PhysicsOcclusionProbe(LayerMask mask) => _mask = mask.value;

        /// <summary>本局已经打过的射线数（HUD/性能观察用）。</summary>
        public int QueryCount { get; private set; }

        public bool IsBlocked(Vec3 from, Vec3 to)
        {
            QueryCount++;
            return Physics.Linecast(
                SimulationDriver.ToUnity(from),
                SimulationDriver.ToUnity(to),
                _mask,
                QueryTriggerInteraction.Ignore);
        }
    }
}
