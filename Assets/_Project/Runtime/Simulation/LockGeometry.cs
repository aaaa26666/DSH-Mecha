using System;
using System.Collections.Generic;

namespace DSH.Simulation
{
    /// <summary>
    /// 一个轴对齐障碍盒（灰盒场地的柱/墙/高度层）。轴序同 `Vec3`：X 右、Y 前、Z 上。
    /// 只用 AABB 是因为 §5.4 的灰盒场地全是方块；正式场景若上斜墙，再扩成有向盒或三角面。
    /// </summary>
    public readonly struct LockObstacleBox
    {
        public readonly float CenterX;
        public readonly float CenterY;
        public readonly float HalfX;
        public readonly float HalfY;
        public readonly float Bottom;
        public readonly float Top;

        public LockObstacleBox(float centerX, float centerY, float halfX, float halfY, float bottom, float top)
        {
            CenterX = centerX;
            CenterY = centerY;
            HalfX = halfX < 0f ? 0f : halfX;
            HalfY = halfY < 0f ? 0f : halfY;
            Bottom = bottom;
            Top = top < bottom ? bottom : top;
        }

        /// <summary>
        /// 从「中心 + 三轴尺寸」造盒子 —— Unity 里 Cubem 的 transform 就是这套参数，
        /// 表现层搬运时不用自己算 half 与 bottom。
        /// </summary>
        public static LockObstacleBox FromCenterSize(float centerX, float centerY, float sizeX, float sizeY, float centerUp, float sizeUp)
        {
            float halfX = MechMath.Abs(sizeX) * 0.5f;
            float halfY = MechMath.Abs(sizeY) * 0.5f;
            float halfUp = MechMath.Abs(sizeUp) * 0.5f;
            return new LockObstacleBox(centerX, centerY, halfX, halfY, centerUp - halfUp, centerUp + halfUp);
        }

        public float MinX => CenterX - HalfX;
        public float MaxX => CenterX + HalfX;
        public float MinY => CenterY - HalfY;
        public float MaxY => CenterY + HalfY;
    }

    /// <summary>
    /// 遮挡查询：从 a 到 b 的线段是否被挡住。
    ///
    /// 为什么是接口而不是直接写物理射线（C1 / §5.4）：
    ///   "哪条射线、多久算丢失"是**规则**，属模拟层；
    ///   "线段撞没撞到几何"是**查询**，可以换实现（纯数学盒体 / Unity 物理 / 将来服务端 BVH）。
    ///   规则留在模拟层，才能在 fast 层被断言，且不把 UnityEngine 拖进模拟层。
    ///
    /// 确定性提醒：真实物理射线属**外部输入**，回放时必须与输入帧一起录（`Q28`）。
    /// 默认实现是纯数学 AABB，天生确定，回放不需要额外数据。
    /// </summary>
    public interface ILockOcclusionProbe
    {
        bool IsBlocked(Vec3 from, Vec3 to);
    }

    /// <summary>无遮挡（灰盒以外的场合、或单测里只想验切换逻辑时用）。</summary>
    public sealed class NullOcclusionProbe : ILockOcclusionProbe
    {
        public static readonly NullOcclusionProbe Instance = new NullOcclusionProbe();

        public bool IsBlocked(Vec3 from, Vec3 to) => false;
    }

    /// <summary>
    /// 纯数学遮挡：线段与一组 AABB 求交（slab 法）。零分配、可断言、确定性。
    /// 灰盒场地把柱/墙/高度层登记进来即可，不依赖 Unity 物理。
    /// </summary>
    public sealed class BoxOcclusionProbe : ILockOcclusionProbe
    {
        private readonly List<LockObstacleBox> _boxes;

        public BoxOcclusionProbe(IEnumerable<LockObstacleBox> boxes)
        {
            _boxes = new List<LockObstacleBox>();
            if (boxes != null)
                foreach (LockObstacleBox b in boxes) _boxes.Add(b);
        }

        public int Count => _boxes.Count;

        public void Add(LockObstacleBox box) => _boxes.Add(box);

        public void Clear() => _boxes.Clear();

        public bool IsBlocked(Vec3 from, Vec3 to)
        {
            for (int i = 0; i < _boxes.Count; i++)
            {
                if (SegmentIntersectsBox(from, to, _boxes[i])) return true;
            }
            return false;
        }

        /// <summary>
        /// 线段与 AABB 是否相交（slab 法）。返回的 t 是首个进入面上的参数（0..1）。
        /// </summary>
        public static bool SegmentIntersectsBox(Vec3 from, Vec3 to, LockObstacleBox box) =>
            SegmentIntersectsBox(from, to, box, out _);

        public static bool SegmentIntersectsBox(Vec3 from, Vec3 to, LockObstacleBox box, out float tEnter)
        {
            const float eps = 1e-6f;
            float tmin = 0f;
            float tmax = 1f;

            if (!Slab(from.X, to.X - from.X, box.MinX, box.MaxX, ref tmin, ref tmax, eps)) { tEnter = 0f; return false; }
            if (!Slab(from.Y, to.Y - from.Y, box.MinY, box.MaxY, ref tmin, ref tmax, eps)) { tEnter = 0f; return false; }
            if (!Slab(from.Z, to.Z - from.Z, box.Bottom, box.Top, ref tmin, ref tmax, eps)) { tEnter = 0f; return false; }

            tEnter = tmin;
            return true;
        }

        private static bool Slab(float origin, float dir, float min, float max, ref float tmin, ref float tmax, float eps)
        {
            if (MechMath.Abs(dir) < eps)
            {
                // 与该轴平行：起点必须已经在该轴的区间内，否则整条线段都在盒子这一侧之外
                return origin >= min - eps && origin <= max + eps;
            }

            float t1 = (min - origin) / dir;
            float t2 = (max - origin) / dir;
            if (t1 > t2)
            {
                float tmp = t1;
                t1 = t2;
                t2 = tmp;
            }

            if (t1 > tmin) tmin = t1;
            if (t2 < tmax) tmax = t2;
            return tmin <= tmax;
        }
    }
}
