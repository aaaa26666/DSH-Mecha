namespace DSH.Simulation
{
    /// <summary>
    /// 逻辑层三维点/向量。轴序与 `WorldAxes` 的平面约定一致，**不是** Unity 的轴序：
    ///   X = 向右（同 Unity X）
    ///   Y = 向前（同 Unity Z）
    ///   Z = 向上（同 Unity Y）
    ///
    /// 到 Unity 的换算是 (X, Z, Y) —— 只在表现层做，模拟层这里一行引擎代码都没有（C1）。
    /// 阶段 2 只为两件事需要第三维：锁定遮挡射线、锁定相机解算。判定框（`G2-4`/`G2-5`）接进来时共用这里。
    /// </summary>
    public readonly struct Vec3
    {
        public readonly float X;
        public readonly float Y;
        public readonly float Z;

        public Vec3(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        /// <summary>平面点 + 高度（脚底起算）→ 三维点。高度即 Z。</summary>
        public static Vec3 FromPlanar(Vec2 planar, float height) => new Vec3(planar.X, planar.Y, height);

        public static Vec3 Zero => new Vec3(0f, 0f, 0f);

        public Vec2 Planar => new Vec2(X, Y);

        public static Vec3 operator +(Vec3 a, Vec3 b) => new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vec3 operator -(Vec3 a, Vec3 b) => new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vec3 operator -(Vec3 a) => new Vec3(-a.X, -a.Y, -a.Z);
        public static Vec3 operator *(Vec3 a, float k) => new Vec3(a.X * k, a.Y * k, a.Z * k);
        public static Vec3 operator *(float k, Vec3 a) => new Vec3(a.X * k, a.Y * k, a.Z * k);
        public static Vec3 operator /(Vec3 a, float k) => new Vec3(a.X / k, a.Y / k, a.Z / k);

        public static float Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        public float SqrLength => X * X + Y * Y + Z * Z;
        public float Length => MechMath.Sqrt(SqrLength);

        public Vec3 Normalized
        {
            get
            {
                float len = Length;
                return len <= 1e-6f ? Zero : new Vec3(X / len, Y / len, Z / len);
            }
        }

        /// <summary>平面距离（忽略高度）：锁定优先级用平面距离，避免"飞高了就被判远"。</summary>
        public static float PlanarDistance(Vec3 a, Vec3 b)
        {
            float dx = a.X - b.X;
            float dy = a.Y - b.Y;
            return MechMath.Sqrt(dx * dx + dy * dy);
        }

        public static Vec3 Lerp(Vec3 a, Vec3 b, float t)
        {
            float k = MechMath.Clamp(t, 0f, 1f);
            return new Vec3(a.X + (b.X - a.X) * k, a.Y + (b.Y - a.Y) * k, a.Z + (b.Z - a.Z) * k);
        }

        public override string ToString() =>
            "(" + X.ToString("0.##") + ", " + Y.ToString("0.##") + ", " + Z.ToString("0.##") + ")";
    }
}
