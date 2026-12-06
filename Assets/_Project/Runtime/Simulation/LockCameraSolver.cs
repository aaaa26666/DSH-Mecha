namespace DSH.Simulation
{
    /// <summary>锁定相机的一次解算结果（纯数据，表现层负责搬进 Transform）。</summary>
    public readonly struct LockCameraPlan
    {
        public readonly Vec3 Position;
        public readonly Vec3 LookAt;

        /// <summary>期望的**斜距**（相机到注视点锚，已按 §5.4 钳在 [2.5, LockCameraMaxDistance]）。</summary>
        public readonly float Distance;

        /// <summary>两机平面分离距离（HUD / 断言用）。</summary>
        public readonly float Separation;

        /// <summary>本次解算用的注视点权重（0 = 只看自己，1 = 只看目标）。</summary>
        public readonly float LookAtWeight;

        public LockCameraPlan(Vec3 position, Vec3 lookAt, float distance, float separation, float lookAtWeight)
        {
            Position = position;
            LookAt = lookAt;
            Distance = distance;
            Separation = separation;
            LookAtWeight = lookAtWeight;
        }
    }

    /// <summary>
    /// 锁定相机的**解算**（纯 C#，可断言）。表现层只做三件事：搬运、SmoothDamp、物理回退。
    ///
    /// 为什么解算放在模拟层目录里：它不含任何引擎类型，却能锁住 §5.4 那三条硬规则
    /// （SmoothDamp 维护距离 / 最小 2.5m / 位置连续不弹跳）—— 放表现层就只能靠肉眼。
    /// 与 `FrameClock` 同理：**数学可以纯化，视觉不能**。
    ///
    /// 规则：
    ///   1. 相机站在"目标 → 玩家"连线的延长线上（玩家背后），这样两人都在画面里。
    ///   2. 两机靠近 → 相机拉远（近战要看得见双方）；两机远离 → 相机拉近（目标不出画）。
    ///   3. 距离硬钳在 [2.5, LockCameraMaxDistance]，任何参数组合都不许破 2.5m。
    ///   4. 注视点是"自己身上的锚点 ←→ 目标胸口"按分离距离加权的插值。
    ///
    /// 构型（2026-12-06 起按本家完整标定数据，见 项目私有标定文档（不入库） §2）：
    ///   相机在**六套机位**之间过渡 —— Near/Far 两套 × 正常/仰视/俯视 三种视角。
    ///     近身 46.13° 陡俯视（看脚下），远距 16.4° 平视（看前方）；
    ///     目标在下方 → 俯视构型抬机位，目标在上方 → 仰视构型压机位（带 ±1 侧移躲机身）。
    ///   按 (两机平面分离, 目标高差) 双线性插值，全部在 `CameraFeel` 里，本文件只搬运。
    ///
    ///   旧实现（v2.6 之前）是"绕脚底在固定高度平移 + 一个俯角"，俯角只有 26.6° ——
    ///   平视感重、地面看不见。这是两者最大的观感差别。
    ///
    /// 六套原值全在 `CameraReference`，改锚点只改那一处；插值在"长度 + 仰角"空间做（见 `CameraArm`）。
    /// </summary>
    public static class LockCameraSolver
    {
        /// <summary>
        /// 两机分离距离 → 相机斜距（臂长）。等价于"高差为 0 时的 `ArmFor`"，留给 HUD 与断言用。
        /// 注意它**不是**简单的"近拉远、远拉近"：远距会切到本家的 Far 构型（更平、更低、更远），
        /// 见 `CameraFeel.RigBlend`。
        /// </summary>
        public static float DistanceForSeparation(float separation, SimConfig cfg)
            => CameraFeel.ArmFor(separation, 0f, cfg).Distance;

        /// <summary>
        /// 解算相机位与注视点。
        /// playerFacing 只在"两机完全重合"时用作兜底方向（那时连线没有方向可言）。
        /// </summary>
        public static LockCameraPlan Solve(Vec3 playerFoot, float playerFacing, Vec3 targetFoot, SimConfig cfg)
            => Solve(playerFoot, playerFacing, targetFoot, 0f, cfg);

        /// <summary>
        /// 带垂直额外偏移的解算（本家 Rise / Fall 的镜头上抬：上升或下落时把机位再抬一点）。
        /// `verticalOffset` 由 `CameraFeel.VerticalOffsetFor` 从垂直速度算出。
        ///
        /// 构型的选择用**两个量**：两机平面分离（Near ↔ Far）、目标高差（正常 ↔ 仰视/俯视）。
        /// 后者是本家明确给的机制（`MaxLookUpHeight` Near 3 / Far 30），不是我们发明的 ——
        /// 目标在你上方 3m 时相机就该往下压，否则空中战会看不见对手。
        /// </summary>
        public static LockCameraPlan Solve(Vec3 playerFoot, float playerFacing, Vec3 targetFoot,
            float verticalOffset, SimConfig cfg)
        {
            float separation = Vec3.PlanarDistance(playerFoot, targetFoot);
            float heightDelta = targetFoot.Z - playerFoot.Z;

            CameraArm arm = CameraFeel.ArmFor(separation, heightDelta, cfg);

            // 相机在"远离目标"的一侧（玩家背后）
            Vec2 away = (playerFoot.Planar - targetFoot.Planar).Normalized;
            if (away.SqrLength <= 1e-8f) away = -Vec2.FromAngle(playerFacing);

            // 侧向偏移（本家俯视 +1 / 仰视 −1）：退到目标的左手或右手边，避开机身正中挡视线
            Vec2 sideDir = new Vec2(-away.Y, away.X);

            Vec3 up = new Vec3(0f, 0f, 1f);
            Vec3 anchor = playerFoot + up * cfg.LockCameraAnchorHeight;
            Vec3 position = anchor
                            + Vec3.FromPlanar(away, 0f) * arm.Horizontal
                            + Vec3.FromPlanar(sideDir, 0f) * arm.Side
                            + up * (arm.Vertical + verticalOffset);

            Vec3 targetChest = targetFoot + up * cfg.ChestHeight;
            float weight = CameraFeel.LookAtWeightForSeparation(separation, cfg);
            Vec3 lookAt = Vec3.Lerp(anchor, targetChest, weight);

            return new LockCameraPlan(position, lookAt, arm.Distance, separation, weight);
        }

        /// <summary>
        /// 单帧位移上限：切目标瞬间不允许一步跳到另一侧（§5.4「速度不突变」）。
        /// 表现层每帧调用一次；超限就沿方向走到上限，不改变方向。
        /// </summary>
        public static Vec3 LimitStep(Vec3 current, Vec3 desired, float maxStep)
        {
            if (maxStep <= 0f) return desired;

            Vec3 delta = desired - current;
            float length = delta.Length;
            if (length <= maxStep || length <= 1e-6f) return desired;

            return current + delta * (maxStep / length);
        }
    }
}
