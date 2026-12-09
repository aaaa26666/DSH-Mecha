namespace DSH.Simulation
{
    public static class CombatSweep
    {
        // Transform the hurt sphere trajectory into attack space. The attack spans
        // the muzzle-to-tip segment with a round tip and a flat rear cutoff.
        public static bool Connects(Vec3 from, Vec3 to, Vec2 forward, float reach, float radius)
            => Connects(from, to, Vec3.FromPlanar(forward, 0f), reach, radius);

        /// <summary>三维轴向扫掠判定：近战/无锁走水平轴，锁定远程走指向目标胸口的 3D 瞄准轴。</summary>
        public static bool Connects(Vec3 from, Vec3 to, Vec3 axis, float reach, float radius)
        {
            float x0 = Vec3.Dot(from, axis);
            float x1 = Vec3.Dot(to, axis);
            if (x0 < 0f && x1 < 0f) return false;
            if (x0 < 0f) from = Vec3.Lerp(from, to, -x0 / (x1 - x0));
            if (x1 < 0f) to = Vec3.Lerp(to, from, -x1 / (x0 - x1));

            Vec3 delta = to - from;
            float dx = Vec3.Dot(delta, axis);
            // Squared distance is quadratic on either side of the tip plane.
            float split = dx == 0f ? 0f : MechMath.Clamp((reach - Vec3.Dot(from, axis)) / dx, 0f, 1f);
            Vec3 mid = from + delta * split;
            Vec3 a = from - axis * MechMath.Clamp(Vec3.Dot(from, axis), 0f, reach);
            Vec3 b = mid - axis * MechMath.Clamp(Vec3.Dot(mid, axis), 0f, reach);
            Vec3 c = to - axis * MechMath.Clamp(Vec3.Dot(to, axis), 0f, reach);
            return NearOrigin(a, b, radius) || NearOrigin(b, c, radius);
        }

        /// <summary>相对位移线段 (from → to) 是否进入原点周围 radius 球内（用于独立飞行弹丸连续防穿模碰撞）。</summary>
        public static bool SegmentHitsSphere(Vec3 from, Vec3 to, float radius) => NearOrigin(from, to, radius);

        private static bool NearOrigin(Vec3 from, Vec3 to, float radius)
        {
            Vec3 v = to - from;
            float t = v.SqrLength > 0f ? MechMath.Clamp(-Vec3.Dot(from, v) / v.SqrLength, 0f, 1f) : 0f;
            return (from + v * t).SqrLength <= radius * radius;
        }
    }
}
