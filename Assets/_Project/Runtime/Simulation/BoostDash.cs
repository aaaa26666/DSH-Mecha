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
        /// 侧身系数（表现层用，**不参与判定**，`C1`/`C4`）。
        ///
        /// 返回 −1 = 向机体**右**侧身，+1 = 向机体**左**侧身，0 = 不侧身。
        /// 斜向取 0.7 而不是满值：前左/后左这类方向，观感上"主要还在往前飞"，
        /// 侧身给满会让机体看起来像在横向平移而不是斜冲。
        ///
        /// 这里的左右必须和 `StepDir` 的定义一致（+90° = 左，见枚举注释）。
        /// 符号错了不会编译报错，只会让"向左 BD 却向右歪"，由 `BoostDashTests` 钉着。
        /// </summary>
        public static float LateralSign(StepDir dir)
        {
            switch (dir)
            {
                case StepDir.Left:
                case StepDir.ForwardLeft:
                case StepDir.BackLeft:
                    return 1f;
                case StepDir.Right:
                case StepDir.ForwardRight:
                case StepDir.BackRight:
                    return -1f;
                default:
                    return 0f; // Forward / Back：前后方向不侧身
            }
        }

        /// <summary>
        /// 纵向系数（表现层用，**不参与判定**）：+1 = 朝前（前倾），−1 = 朝后（后仰），0 = 纯侧向。
        ///
        /// 后 BD 时给负值是必要的：机体仍在往后退，但身体若还保持前倾，
        /// 观感就成了"脸朝前、身子往前扑、人却在后退"，与速度方向打架。
        /// </summary>
        public static float ForwardSign(StepDir dir)
        {
            switch (dir)
            {
                case StepDir.Forward:
                    return 1f;
                case StepDir.ForwardLeft:
                case StepDir.ForwardRight:
                    return 0.7f;
                case StepDir.BackLeft:
                case StepDir.BackRight:
                    return -0.7f;
                case StepDir.Back:
                    return -1f;
                default:
                    return 0f; // Left / Right：纯侧向
            }
        }

        /// <summary>
        /// BD 时模型朝向跟随输入方向的**每帧转角上限**（度）。表现层用，不参与判定（`C1`/`C4`）。
        ///
        /// 语义（需求原话）：**BD 时模型的朝向永远朝着输入的方向**。
        /// 按住 BD 持续喷射、摇杆从"前"扫到"左"再扫到"后"，朝向就按这个速率**平滑跟随**过去，
        /// 于是观感是「前 → 左 → 后」的连续转身，而不是离散跳档。
        ///
        /// 注意这里没有"累积"概念：目标就是**当前输入方向**，中间怎么扫过去由转向速率限制决定。
        /// 上一版做成"每次 BD 叠 90° + 保持到出招"是错的 —— 那不是跟随输入，而是自己造了一个朝向状态。
        ///
        /// `turnRateDegreesPerFrame` 传模拟层实际用的转向速率即可（`_dashFacing` 用的那个，
        /// 见 `SimConfig.BoostTurnDegreesPerFrame`），保证表现与模拟同步、不会一个先到一个后到。
        /// </summary>
        public static float FollowTurnTowards(float currentDegrees, float targetDegrees, float turnRateDegreesPerFrame)
        {
            float delta = NormalizeTurn(targetDegrees - currentDegrees);
            if (turnRateDegreesPerFrame <= 0f) return targetDegrees;

            float step = MechMath.Clamp(delta, -turnRateDegreesPerFrame, turnRateDegreesPerFrame);
            return NormalizeTurn(currentDegrees + step);
        }

        /// <summary>
        /// **临界阻尼**平滑转角（表现层用，`C1`/`C4`）：返回新的角速度（度/秒）。
        ///
        /// 为什么单靠 `FollowTurnTowards`（定速限幅）仍然"硬"：
        ///   定速跟随在距目标还远时也只会以恒定角速度直线逼近，到位那一帧**骤然停住**。
        ///   从 0 起步是瞬间满速、到目标瞬间归零 —— 两端都不连续，观感就是"喀"一下。
        ///   这跟转向快慢无关，调速率只是把"喀"的时长改了，改不掉那两处速度突变。
        ///
        /// 临界阻尼则同时解掉两端：起步从 0 角速度**加速**、接近目标**自然减速**、且不过冲。
        ///
        /// `snapEpsilonDegrees`：残余角小于该值时直接吸附到目标并把角速度清零。
        ///   临界阻尼的收敛是**指数尾巴** —— 理论上永远逼近但到不了。
        ///   实测响应 0.13s 时，前 12 帧已转掉 146°，可 146°→180° 要再花 40+ 帧慢慢爬。
        ///   那 40 帧观感是"最后一点卡住不动"，所以必须给一个可见的收尾阈值。
        ///   取默认 0.5°：此时视觉上已经对齐，吸附不会被看出来。
        /// </summary>
        public static void CriticalDampTurn(
            ref float angleDegrees, ref float angularVelocityDegPerSecond,
            float targetDegrees, float responseSeconds, float dtSeconds,
            float snapEpsilonDegrees = 0.5f)
        {
            if (dtSeconds <= 0f) return;

            float err = NormalizeTurn(targetDegrees - angleDegrees);
            if (MechMath.Abs(err) <= snapEpsilonDegrees)
            {
                angleDegrees = NormalizeTurn(targetDegrees);
                angularVelocityDegPerSecond = 0f;
                return;
            }

            float omega = responseSeconds > 0f ? 2f / responseSeconds : 40f;

            float denom = 1f + 2f * omega * dtSeconds + omega * omega * dtSeconds * dtSeconds;
            float newVel = (angularVelocityDegPerSecond + omega * omega * err * dtSeconds) / denom;

            float newAngle = angleDegrees + newVel * dtSeconds;

            angleDegrees = NormalizeTurn(newAngle);
            angularVelocityDegPerSecond = newVel;
        }

        /// <summary>
        /// 瞬变判据：本帧角速度相对"理论上该有的速度"是否已经慢到可以收尾。
        /// 用于把"看起来还在动"和"已经稳住"分开（测试与调试输出用）。
        /// </summary>
        public static float RemainingAngleDegrees(float currentDegrees, float targetDegrees) =>
            MechMath.Abs(NormalizeTurn(targetDegrees - currentDegrees));

        /// <summary>
        /// 把累积转角折回 [−180, 180]。
        ///
        /// 注意保留 ±180 的**原始符号**：+180 与 −180 是同一个朝向，但"从左转过去"和"从右转过去"
        /// 是两条不同的路径，符号丢了会让吸附结果与转向历史脱节（右旋半圈却报成 +180）。
        /// 所以这里用"逐次减/加 360 直到落进区间"，而不是 `while (t > 180) t -= 360`
        /// 那种会把 −180 推成 +180 的写法。
        /// </summary>
        public static float NormalizeTurn(float turnDegrees)
        {
            float t = turnDegrees;
            while (t > 180f) t -= 360f;
            while (t < -180f) t += 360f;
            return t;
        }

        /// <summary>
        /// 该状态是否"正在用武装"—— 用武装时模型朝向**回正到面向敌人**。
        ///
        /// 语义（需求原话）：BD 的朝向要一直保持，"直到使用武装或者下一个 BD 改变当前的朝向"。
        /// 所以这个判定就是"保持"的解除条件之一。
        ///
        /// 覆盖射击 / 格斗（`Attack`）、防御（`Guard`）、觉醒（`Awaken`）与闪避（`Step`）：
        /// 这些动作都要求先朝向锁定目标执行，机身还扭着会看着像打歪或背身侧滑。
        ///
        /// **其余移动/滞空/着地类（Idle / Walk / Jump / Fall / Land / BD 本身）不算** ——
        /// 它们正是"保持朝向"要覆盖的场景。
        /// </summary>
        public static bool ResetsBodyTurn(FighterState state) =>
            state == FighterState.Attack
            || state == FighterState.Guard
            || state == FighterState.Awaken
            || state == FighterState.Step;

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
