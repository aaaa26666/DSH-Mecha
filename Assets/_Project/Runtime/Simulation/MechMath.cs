using System;

namespace DSH.Simulation
{
    /// <summary>
    /// 逻辑层唯一的数学入口（C3）。
    /// 现在底层是 float；将来接联机回滚时，整体换成定点数实现，业务代码不需要改。
    /// 模拟层内不允许直接出现 Mathf / 裸浮点运算 —— 只允许经过这里。
    /// </summary>
    public static class MechMath
    {
        public const int LogicFrameRate = 60;

        public static float Clamp(float v, float min, float max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }

        public static int ClampInt(int v, int min, int max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }

        public static float Min(float a, float b) => a < b ? a : b;
        public static float Max(float a, float b) => a > b ? a : b;
        public static float Abs(float v) => v < 0f ? -v : v;
        public static float Sign(float v) => v < 0f ? -1f : (v > 0f ? 1f : 0f);

        public static float Sqrt(float v) => (float)Math.Sqrt(v);
        public static float Sin(float rad) => (float)Math.Sin(rad);
        public static float Cos(float rad) => (float)Math.Cos(rad);
        public static float Atan2(float y, float x) => (float)Math.Atan2(y, x);

        public const float DegToRad = 0.017453292519943295f;
        public const float RadToDeg = 57.29577951308232f;

        public static float DegreesToRadians(float deg) => deg * DegToRad;
        public static float RadiansToDegrees(float rad) => rad * RadToDeg;

        /// <summary>把角度规范到 [-π, π]。</summary>
        public static float NormalizeAngle(float rad)
        {
            const float TwoPi = 6.28318530718f;
            const float Pi = 3.14159265359f;
            while (rad > Pi) rad -= TwoPi;
            while (rad < -Pi) rad += TwoPi;
            return rad;
        }

        /// <summary>角度差的最短路径（-π..π）。</summary>
        public static float DeltaAngle(float from, float to) => NormalizeAngle(to - from);

        /// <summary>朝目标角度按每帧最大转角逼近（BD 转向率用）。</summary>
        public static float TurnTowards(float current, float target, float maxStepRad)
        {
            float d = DeltaAngle(current, target);
            float step = Clamp(d, -maxStepRad, maxStepRad);
            return NormalizeAngle(current + step);
        }
    }
}
