namespace DSH.Simulation
{
    /// <summary>
    /// 逻辑平面与世界坐标轴的固定映射。写成纯 C# 是为了**能被断言**（这条换算最容易错，
    /// 而错了以后看起来只是"角色朝向怪怪的"，很难查）。
    ///
    /// 约定：
    ///   逻辑平面 Vec2(X, Y)：X 向右、Y 向前。
    ///   Unity 世界：逻辑 X → 世界 X，逻辑 Y → 世界 Z，高度单独一维。
    ///   逻辑 Facing 是弧度，0 指向 +X。
    ///   Unity 的 yaw 前向是 +Z（yaw = 0 → 朝 +Z），所以 yaw = 90° − facing。
    ///
    /// 注意：这只能保证**数值换算**对；模型到底朝哪边，仍必须看图确认（同 `GM-7`）。
    /// </summary>
    public static class WorldAxes
    {
        /// <summary>逻辑朝向（弧度）→ Unity yaw（度）。</summary>
        public static float UnityYawDegrees(float facingRadians) =>
            90f - MechMath.RadiansToDegrees(facingRadians);
    }
}
