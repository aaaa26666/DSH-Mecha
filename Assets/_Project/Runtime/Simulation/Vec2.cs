namespace DSH.Simulation
{
    /// <summary>
    /// 逻辑层二维向量。刻意不用 UnityEngine.Vector2/3 —— 模拟层不允许引用引擎（C1）。
    /// </summary>
    public readonly struct Vec2
    {
        public readonly float X;
        public readonly float Y;

        public Vec2(float x, float y)
        {
            X = x;
            Y = y;
        }

        public static Vec2 Zero => new Vec2(0f, 0f);

        public static Vec2 operator +(Vec2 a, Vec2 b) => new Vec2(a.X + b.X, a.Y + b.Y);
        public static Vec2 operator -(Vec2 a, Vec2 b) => new Vec2(a.X - b.X, a.Y - b.Y);
        public static Vec2 operator -(Vec2 a) => new Vec2(-a.X, -a.Y);
        public static Vec2 operator *(Vec2 a, float k) => new Vec2(a.X * k, a.Y * k);
        public static Vec2 operator *(float k, Vec2 a) => new Vec2(a.X * k, a.Y * k);
        public static Vec2 operator /(Vec2 a, float k) => new Vec2(a.X / k, a.Y / k);

        public float Length => MechMath.Sqrt(X * X + Y * Y);
        public float SqrLength => X * X + Y * Y;

        public Vec2 Normalized
        {
            get
            {
                float len = Length;
                return len <= 1e-6f ? Zero : new Vec2(X / len, Y / len);
            }
        }

        public static float Dot(Vec2 a, Vec2 b) => a.X * b.X + a.Y * b.Y;

        /// <summary>绕原点旋转（逻辑层角度，弧度）。</summary>
        public Vec2 Rotate(float rad)
        {
            float c = MechMath.Cos(rad);
            float s = MechMath.Sin(rad);
            return new Vec2(X * c - Y * s, X * s + Y * c);
        }

        public static Vec2 FromAngle(float rad) => new Vec2(MechMath.Cos(rad), MechMath.Sin(rad));

        /// <summary>线段到点的最短距离（扫掠判定用，见 G2-5）。</summary>
        public static float SegmentDistance(Vec2 a, Vec2 b, Vec2 p)
        {
            Vec2 ab = b - a;
            float len2 = ab.SqrLength;
            if (len2 <= 1e-9f) return (p - a).Length;
            float t = MechMath.Clamp(Vec2.Dot(p - a, ab) / len2, 0f, 1f);
            Vec2 closest = a + ab * t;
            return (p - closest).Length;
        }

        public override string ToString() => "(" + X.ToString("0.###") + ", " + Y.ToString("0.###") + ")";
    }
}
