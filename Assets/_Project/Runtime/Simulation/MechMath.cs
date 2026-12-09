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

        /// <summary>一逻辑帧的秒数。模拟层唯一的"时间换算"入口（C2：不接受外部传 dt）。</summary>
        public const float SecondsPerFrame = 1f / LogicFrameRate;

        /// <summary>把「每秒多少」换成「每帧多少」。模拟层不允许出现裸 ÷60。</summary>
        public static float PerFrame(float perSecond) => perSecond * SecondsPerFrame;

        public static float Sqr(float v) => v * v;

        public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp(t, 0f, 1f);

        /// <summary>浮点近似比较（容差统一走这里，不在业务里各写一套）。</summary>
        public static bool Approximately(float a, float b, float epsilon) => Abs(a - b) <= epsilon;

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

        /// <summary>
        /// 向下取整（double 版）：`FrameClock` 的纳秒累加器要用。
        /// 放这里是为了让"模拟层不散写 `Math.`"这条（`C3`）能被一条搜索验证，不留例外。
        /// </summary>
        public static double Floor(double v) => Math.Floor(v);

        /// <summary>幂（后 BD 的递增成本要用）。</summary>
        public static float Pow(float v, int exponent)
        {
            float r = 1f;
            for (int i = 0; i < exponent; i++) r *= v;
            return r;
        }

        /// <summary>
        /// 四舍五入到整数（方向扇区归类用）。
        /// 刻意不用 `Math.Round`：它是银行家舍入，`.5` 会往偶数靠，扇区边界上会出现"方向抖一下"的怪现象。
        /// </summary>
        public static int Round(float v) => (int)(v < 0f ? v - 0.5f : v + 0.5f);

        /// <summary>反正弦（输入先钳到 [−1, 1]：浮点误差会让 1.0000001 直接变 NaN）。</summary>
        public static float Asin(float v) => (float)Math.Asin(Clamp(v, -1f, 1f));

        /// <summary>反余弦（输入先钳到 [−1, 1]，用于三维诱导转向角计算）。</summary>
        public static float Acos(float v) => (float)Math.Acos(Clamp(v, -1f, 1f));

        /// <summary>自然指数。做指数逼近（`1 − e^(−dt/τ)`）时用，比线性限速少一次速度突变。</summary>
        public static float Exp(float v) => (float)Math.Exp(v);

        public const float Pi = 3.14159265358979323846f;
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
