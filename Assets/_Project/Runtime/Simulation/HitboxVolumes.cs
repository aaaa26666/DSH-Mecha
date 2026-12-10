namespace DSH.Simulation
{
    /// <summary>
    /// 模拟层 3D 胶囊体（纯 C#，遵循 C1/C3）。
    /// 线段 Start → End 加上球帽半径 Radius，用于统一表达：
    ///   - 机体全身受击框（Hurtbox：脚踝球心 → 头顶球心）
    ///   - 近战/即时远程攻击框（Attack Hitbox：出招起点 → 终点）
    ///   - 飞行弹丸连续扫掠攻击框（Projectile Hitbox：上一帧位置 → 当前帧位置）
    /// </summary>
    public readonly struct Capsule3
    {
        public readonly Vec3 Start;
        public readonly Vec3 End;
        public readonly float Radius;

        public Capsule3(Vec3 start, Vec3 end, float radius)
        {
            Start = start;
            End = end;
            Radius = radius < 0f ? 0f : radius;
        }

        public Vec3 Center => (Start + End) * 0.5f;
        public float SegmentLength => (End - Start).Length;
    }

    /// <summary>
    /// 根据机体位置与当前状态构造确定性的全身 Hurtbox 胶囊（单一数据源：SimConfig，遵循 C5）。
    /// </summary>
    public static class HurtboxBuilder
    {
        public static Capsule3 ForFighter(Vec2 planarPos, float height, FighterState state, SimConfig cfg)
        {
            if (state == FighterState.Down)
            {
                float r = cfg.DownHurtboxRadius;
                float lo = height + cfg.DownHurtboxBottomHeight;
                float hi = height + cfg.DownHurtboxTopHeight;
                if (hi < lo) hi = lo;
                return new Capsule3(
                    Vec3.FromPlanar(planarPos, lo),
                    Vec3.FromPlanar(planarPos, hi),
                    r);
            }

            float radius = cfg.HurtRadius;
            float bottom = height + cfg.HurtboxBottomHeight;
            float top = height + cfg.HurtboxTopHeight;
            if (top < bottom) top = bottom;
            return new Capsule3(
                Vec3.FromPlanar(planarPos, bottom),
                Vec3.FromPlanar(planarPos, top),
                radius);
        }

        public static Capsule3 ForFighter(FighterSim fighter, SimConfig cfg) =>
            ForFighter(fighter.Position, fighter.Height, fighter.State, cfg);

        public static Capsule3 ForPreviousFrame(Vec3 prevFoot, FighterState state, SimConfig cfg) =>
            ForFighter(prevFoot.Planar, prevFoot.Z, state, cfg);
    }
}
