namespace DSH.Simulation
{
    /// <summary>
    /// BD 的八个方向（本家 `P1/P2S/*` 九个方向组 × `FStep/BStep/LStep/RStep` 四个 Step 方向的逻辑侧）。
    ///
    /// **正值 = 左**，这是本坐标系的结论而不是习惯：`Vec2.FromAngle` 与 `WorldDirection` 里
    /// `right = (forward.Y, −forward.X)`，所以「相对瞄准轴 +90°」落在右手边对应的另一侧，
    /// 即 +90° 是**左**。方向错了不会编译报错，只会让"后 BD 惩罚"打到侧向 —— 有断言钉着（`BoostDashTests`）。
    /// </summary>
    public enum StepDir
    {
        Forward = 0,
        ForwardLeft = 1,
        Left = 2,
        BackLeft = 3,
        Back = 4,
        BackRight = 5,
        Right = 6,
        ForwardRight = 7,
    }

    /// <summary>
    /// 动画方向组（本家 动画控制器 里 9 个动作组前缀，每组恰好 66 个动作）。
    ///
    /// **逻辑层只用它选动画 / 统计，不参与判定**（`C4`：Animator 只做表现）。
    /// 之所以要在模拟层算出这个名字，是因为阶段 M 的动画清单要按这 9 组命名
    /// （`FStep.START` / `BStep.START` / `LStep.START` / `RStep.START` 各一套 START/LOOP），
    /// 表现层不该自己再猜一遍"现在是地面偏左还是空中偏左"。
    /// </summary>
    public enum DashGroup
    {
        /// <summary>P1 —— 地面基准。</summary>
        Ground = 0,

        /// <summary>P1L —— 地面偏左。</summary>
        GroundLeft = 1,

        /// <summary>P1R —— 地面偏右。</summary>
        GroundRight = 2,

        /// <summary>P2S —— 空中（S = Sky）。</summary>
        Air = 3,

        /// <summary>P2SL —— 空中偏左。</summary>
        AirLeft = 4,

        /// <summary>P2SR —— 空中偏右。</summary>
        AirRight = 5,

        /// <summary>P3SD —— 冲刺中（D = Dash）。</summary>
        Dash = 6,

        /// <summary>P3SDL —— 冲刺偏左。</summary>
        DashLeft = 7,

        /// <summary>PNW —— 无输入（N = None）：冲刺中松开方向，保持朝向直冲。</summary>
        NoInput = 8,
    }

    /// <summary>
    /// 方向量化（本家客户端 `QuantizeTo8` + `ResolveGroup` 的逻辑侧重建）。
    ///
    /// 输入层已经把摇杆量化成 sbyte 三态，所以 8 向在这里是**相对瞄准轴**的扇区归类，
    /// 不是再吸附一次坐标 —— 但扇区必须相对瞄准轴算：锁定时"推后"是"朝远离对手的方向退"
    /// （`WorldDirection` 已按瞄准轴取基），所以方向组也跟着瞄准轴走。
    /// </summary>
    public static class BoostDashQuantizer
    {
        private const float SectorRad = 0.78539816339f; // 45°

        /// <summary>
        /// 把摇杆方向归类到 8 向之一，并给出**世界角**（供 BD 位移方向使用）。
        /// `referenceFacing` 是基轴：有锁定目标时传瞄准轴，否则传机体朝向。
        /// </summary>
        public static StepDir Quantize(Vec2 stick, float referenceFacing, out float worldAngle, out Vec2 worldDir)
        {
            Vec2 forward = Vec2.FromAngle(referenceFacing);
            Vec2 right = new Vec2(forward.Y, -forward.X);
            Vec2 dir = (forward * stick.Y + right * stick.X).Normalized;

            if (dir.SqrLength <= 0f)
            {
                // 无方向输入：朝基轴本身（本家「未输入方向时朝当前面向冲刺」）
                worldAngle = referenceFacing;
                worldDir = forward;
                return StepDir.Forward;
            }

            worldDir = dir;
            worldAngle = MechMath.Atan2(dir.Y, dir.X);

            float delta = MechMath.DeltaAngle(referenceFacing, worldAngle);
            int sector = MechMath.Round(delta / SectorRad); // −4..+4
            if (sector < 0) sector += 8;                   // 0..7，正方向 = 左
            if (sector >= 8) sector -= 8;
            return (StepDir)sector;
        }

        /// <summary>该方向是否算「后」（后向 BD 要吃速度与消耗两重惩罚，见 项目私有标定文档 §4）。</summary>
        public static bool IsBackward(StepDir dir) => dir == StepDir.Back;

        /// <summary>该方向是否偏左（后左/左/前左）。左右二分只用于选方向组，不参与惩罚。</summary>
        public static bool IsLeftward(StepDir dir) =>
            dir == StepDir.Left || dir == StepDir.BackLeft || dir == StepDir.ForwardLeft;

        /// <summary>该方向是否偏右。</summary>
        public static bool IsRightward(StepDir dir) =>
            dir == StepDir.Right || dir == StepDir.BackRight || dir == StepDir.ForwardRight;

        /// <summary>
        /// 选动画方向组（本家 `ResolveGroup` 原样搬过来，9 组一一对应）。
        /// 前后由 Step 方向本身表达，所以只做左右二分 + 无输入三态。
        /// </summary>
        public static DashGroup ResolveGroup(bool grounded, bool dashing, bool hasInput, StepDir dir)
        {
            if (dashing && !hasInput) return DashGroup.NoInput;      // PNW
            if (!hasInput) return grounded ? DashGroup.Ground : DashGroup.Air; // P1 / P2S

            if (dashing) return IsLeftward(dir) ? DashGroup.DashLeft : DashGroup.Dash; // P3SDL / P3SD

            if (!grounded) return IsLeftward(dir) ? DashGroup.AirLeft
                               : IsRightward(dir) ? DashGroup.AirRight
                               : DashGroup.Air;                      // P2SL / P2SR / P2S

            return IsLeftward(dir) ? DashGroup.GroundLeft
                 : IsRightward(dir) ? DashGroup.GroundRight
                 : DashGroup.Ground;                                     // P1L / P1R / P1
        }
    }
}
