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

        /// <summary>精确判定两个 3D 胶囊体是否相交（用于 Attack Hitbox × Fighter Hurtbox）。</summary>
        public static bool CapsulesIntersect(Capsule3 a, Capsule3 b)
        {
            float sum = a.Radius + b.Radius;
            return SegmentToSegmentSqrDistance(a.Start, a.End, b.Start, b.End) <= sum * sum;
        }

        /// <summary>
        /// 连续扫掠判定：飞行弹丸 Hitbox（上一帧→当前帧线段胶囊）与移动中的全身 Hurtbox 胶囊是否相交。
        /// 在 t = 0、0.5、1 采样受击体位置，并在相对坐标系下检查防高速穿模。
        /// </summary>
        public static bool ProjectileHitboxHitsHurtbox(Capsule3 projHitbox, Capsule3 prevHurtbox, Capsule3 currHurtbox)
        {
            if (CapsulesIntersect(projHitbox, currHurtbox) || CapsulesIntersect(projHitbox, prevHurtbox))
                return true;

            Capsule3 midHurt = new Capsule3(
                (prevHurtbox.Start + currHurtbox.Start) * 0.5f,
                (prevHurtbox.End + currHurtbox.End) * 0.5f,
                currHurtbox.Radius);
            return CapsulesIntersect(projHitbox, midHurt);
        }

        /// <summary>
        /// 攻击胶囊 Hitbox（带平尾截断，不打完全在攻方身后的目标）与目标全身 Hurtbox 胶囊的连续扫掠判定。
        /// </summary>
        public static bool AttackHitboxHitsHurtbox(Capsule3 attackHitbox, Vec3 aimAxis, Capsule3 prevHurtbox, Capsule3 currHurtbox)
        {
            // 平尾截断：若目标本帧与上帧中心都完全处于攻击起点后方，则不命中（避免背后擦到球帽）
            float rearPrev = Vec3.Dot(prevHurtbox.Center - attackHitbox.Start, aimAxis);
            float rearCurr = Vec3.Dot(currHurtbox.Center - attackHitbox.Start, aimAxis);
            if (rearPrev < 0f && rearCurr < 0f) return false;

            if (CapsulesIntersect(attackHitbox, currHurtbox) || CapsulesIntersect(attackHitbox, prevHurtbox))
                return true;

            Capsule3 midHurt = new Capsule3(
                (prevHurtbox.Start + currHurtbox.Start) * 0.5f,
                (prevHurtbox.End + currHurtbox.End) * 0.5f,
                currHurtbox.Radius);
            return CapsulesIntersect(attackHitbox, midHurt);
        }

        /// <summary>
        /// Ericson §5.1.9：两条 3D 线段 [p1, q1] 与 [p2, q2] 之间的最小平方距离（零退化除零，纯 MechMath）。
        /// </summary>
        public static float SegmentToSegmentSqrDistance(Vec3 p1, Vec3 q1, Vec3 p2, Vec3 q2)
        {
            const float Eps = 1e-6f;
            Vec3 d1 = q1 - p1;
            Vec3 d2 = q2 - p2;
            Vec3 r = p1 - p2;
            float a = Vec3.Dot(d1, d1);
            float e = Vec3.Dot(d2, d2);
            float f = Vec3.Dot(d2, r);

            float s, t;
            if (a <= Eps && e <= Eps)
            {
                return Vec3.Dot(r, r);
            }
            if (a <= Eps)
            {
                s = 0f;
                t = MechMath.Clamp(f / e, 0f, 1f);
            }
            else
            {
                float c = Vec3.Dot(d1, r);
                if (e <= Eps)
                {
                    t = 0f;
                    s = MechMath.Clamp(-c / a, 0f, 1f);
                }
                else
                {
                    float b = Vec3.Dot(d1, d2);
                    float denom = a * e - b * b;
                    s = denom > Eps ? MechMath.Clamp((b * f - c * e) / denom, 0f, 1f) : 0f;
                    t = (b * s + f) / e;
                    if (t < 0f)
                    {
                        t = 0f;
                        s = MechMath.Clamp(-c / a, 0f, 1f);
                    }
                    else if (t > 1f)
                    {
                        t = 1f;
                        s = MechMath.Clamp((b - c) / a, 0f, 1f);
                    }
                }
            }

            Vec3 c1 = p1 + d1 * s;
            Vec3 c2 = p2 + d2 * t;
            Vec3 diff = c1 - c2;
            return Vec3.Dot(diff, diff);
        }

        private static bool NearOrigin(Vec3 from, Vec3 to, float radius)
        {
            Vec3 v = to - from;
            float t = v.SqrLength > 0f ? MechMath.Clamp(-Vec3.Dot(from, v) / v.SqrLength, 0f, 1f) : 0f;
            return (from + v * t).SqrLength <= radius * radius;
        }
    }
}
