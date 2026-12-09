using NUnit.Framework;
using DSH.Simulation;

namespace DSH.Tests.EditMode
{
    /// <summary>
    /// 镜头手感数学（项目私有标定文档（不入库） 的本家标定锚点）。
    ///
    /// 这些断言的作用是**把"手感"钉成可复跑的规则**：
    /// 谁把 Near 的 46° 改成平视、把 Far 的构型删成"继续拉近"、把滚转上限调成 30°、
    /// 把十档震动表压成递增，fast 层两秒内就会红 —— 不用等上机才发现"镜头变飘了"。
    /// </summary>
    public class CameraFeelTests
    {
        [TestCase(0f)]
        [TestCase(1.57f)]
        [TestCase(3.14159f)]
        public void SwitchingLockKeepsAimAlignedWithTheMovingBoom(float angle)
        {
            Vec2 planned = new Vec2(-6f, 1f);
            Vec2 aim = new Vec2(12f, 0f);
            Vec2 actual = planned.Rotate(angle) * 0.8f;
            Vec2 result = CameraFeel.AimAlongOrbit(aim, planned, actual);
            Assert.Less((result - aim.Rotate(angle)).Length, 0.001f);
            Assert.Less(Vec2.Dot(actual, result), 0f);
        }

        private static SimConfig Config() => TestMovesets.Config();

        // ===== 六套机位构型：本家原值必须原样躺在常量里 =====

        [Test]
        public void SixRigsMatchTheReverseEngineeredPositions()
        {
            // Near（近身锁定）：Normal / 俯视 / 仰视
            AssertRig(CameraReference.NearNormal, 5.96f, 4.93f, 0f, "Near.NormalPosition");
            AssertRig(CameraReference.NearLookDown, 7.17f, 2.17f, 1f, "Near.LookDownPosition");
            AssertRig(CameraReference.NearLookUp, -4.38f, 3f, -1f, "Near.LookUpPosition");

            // Far（远距锁定）：注意它是**更低更远**，不是"接着往回拉"
            AssertRig(CameraReference.FarNormal, 2.69f, 6.32f, 0f, "Far.NormalPosition");
            AssertRig(CameraReference.FarLookDown, 5.17f, 4.83f, 1f, "Far.LookDownPosition");
            AssertRig(CameraReference.FarLookUp, 0f, 5f, 0f, "Far.LookUpPosition");
        }

        private static void AssertRig(CameraRig rig, float up, float back, float side, string source)
        {
            Assert.AreEqual(up, rig.Up, 1e-3f, source + " 的 Up");
            Assert.AreEqual(back, rig.Back, 1e-3f, source + " 的 Back");
            Assert.AreEqual(side, rig.Side, 1e-3f, source + " 的 Side");
        }

        [Test]
        public void NearIsSteepAndFarIsFlat()
        {
            SimConfig cfg = Config();

            float nearPitch = CameraFeel.ArmFor(0f, 0f, cfg).PitchDegrees;
            float farPitch = CameraFeel.ArmFor(200f, 0f, cfg).PitchDegrees;

            Assert.Greater(nearPitch, 20f, "近身实机校准适度俯视（31.6°），不是平视");
            Assert.LessOrEqual(nearPitch, 35f, "近身俯角封顶，避免 46° 顶视把角色压成蚂蚁");
            Assert.Less(farPitch, 20f, "远距压平至越肩平视，保证远处视野");
            Assert.Greater(nearPitch, farPitch, "距离越近越俯：这是两套构型存在的意义");
        }

        [Test]
        public void FarRigIsLowerAndFurtherBackThanNear()
        {
            SimConfig cfg = Config();

            // 比较**原始构型**：最终解算在贴脸时会额外拉远，那层会盖住构型本身的高低远近关系
            CameraArm near = CameraFeel.RawArm(CameraReference.NearNormal, cfg);
            CameraArm far = CameraFeel.RawArm(CameraReference.FarNormal, cfg);

            Assert.Less(far.Vertical, near.Vertical, "远距机位更低（2.69 − 0.83 < 5.96 − 0.83）");
            Assert.Greater(far.Horizontal, near.Horizontal, "远距后退更多（6.32 > 4.93）—— 不是继续往前压");
        }

        [Test]
        public void PitchAndArmAreBothMonotonicAcrossTheBlend()
        {
            SimConfig cfg = Config();
            float previousPitch = float.MaxValue;
            float previousArm = float.MaxValue;

            for (float separation = cfg.LockCameraReferenceSeparation;
                 separation <= cfg.CameraRigFarSeparation; separation += 0.5f)
            {
                CameraArm arm = CameraFeel.ArmFor(separation, 0f, cfg);
                Assert.LessOrEqual(arm.PitchDegrees, previousPitch + 1e-4f,
                    "仰角必须单调下降（陡俯视 → 平视），否则中间会抖一下");
                Assert.LessOrEqual(arm.Distance, previousArm + 1e-4f,
                    "臂长必须单调收缩：插值若在 (Up, Back) 分量上做，模长会先降后升");
                previousPitch = arm.PitchDegrees;
                previousArm = arm.Distance;
            }
        }

        // ===== 构型插值 =====

        [Test]
        public void RigBlendReachesFarAtTheConfiguredSeparation()
        {
            SimConfig cfg = Config();

            Assert.AreEqual(0f, CameraFeel.RigBlend(0f, cfg), 1e-4f, "贴脸时纯 Near");
            Assert.AreEqual(0f, CameraFeel.RigBlend(cfg.LockCameraReferenceSeparation, cfg), 1e-4f,
                "基准分离仍是纯 Near");
            Assert.AreEqual(1f, CameraFeel.RigBlend(cfg.CameraRigFarSeparation, cfg), 1e-4f,
                "到 CameraRigFarSeparation 完全切到 Far");
            Assert.AreEqual(1f, CameraFeel.RigBlend(500f, cfg), 1e-4f, "再远也不越过 Far");
        }

        [Test]
        public void RigBlendIsMonotonic()
        {
            SimConfig cfg = Config();
            float previous = -1f;

            for (float separation = 0f; separation <= 120f; separation += 2f)
            {
                float blend = CameraFeel.RigBlend(separation, cfg);
                Assert.GreaterOrEqual(blend, previous - 1e-5f, "分离变大时混合比不许回退");
                previous = blend;
            }
        }

        // ===== 仰视 / 俯视构型 =====

        [Test]
        public void TargetBelowSwitchesToLookDownRig()
        {
            SimConfig cfg = Config();

            // 目标比自己低 3m（正好是 Near 的 MaxLookUpHeight）→ 完全切到俯视构型
            float lookBlend = CameraFeel.LookBlend(-cfg.CameraMaxLookUpHeightNear, 0f, cfg);
            Assert.AreEqual(-1f, lookBlend, 1e-4f, "目标在下方给负值（俯视构型）");

            CameraArm raw = CameraFeel.RawArmFor(cfg.LockCameraReferenceSeparation, -100f, cfg);
            CameraArm expected = CameraFeel.RawArm(CameraReference.NearLookDown, cfg);

            Assert.AreEqual(expected.Vertical, raw.Vertical, 1e-3f, "俯视时机位抬到本家的 7.17 − 0.83");
            Assert.AreEqual(expected.Horizontal, raw.Horizontal, 1e-3f, "俯视时后退压到 2.17");
            Assert.AreEqual(1f, raw.Side, 1e-3f, "俯视构型带 +1 侧移（避开机身挡视线）");
        }

        [Test]
        public void TargetAboveSwitchesToLookUpRigButNeverUnderground()
        {
            SimConfig cfg = Config();

            CameraArm raw = CameraFeel.RawArmFor(cfg.LockCameraReferenceSeparation, 100f, cfg);
            CameraArm expected = CameraFeel.RawArm(CameraReference.NearLookUp, cfg);
            Assert.AreEqual(expected.Vertical, raw.Vertical, 1e-3f,
                "仰视构型要把机位压到本家的 −4.38");

            // 但最终解算出来的相机不许真的钻到地面以下
            CameraArm resolved = CameraFeel.ArmFor(cfg.LockCameraReferenceSeparation, 100f, cfg);
            float cameraHeight = cfg.LockCameraAnchorHeight + resolved.Vertical;
            Assert.GreaterOrEqual(cameraHeight, cfg.CameraMinHeightAboveGround - 1e-3f,
                "仰视可以压低，但不能穿地");
        }

        [Test]
        public void FarRigNeedsTenTimesMoreHeightBeforeSwitchingView()
        {
            SimConfig cfg = Config();
            float nearLook = MechMath.Abs(CameraFeel.LookBlend(-3f, 0f, cfg));
            float farLook = MechMath.Abs(CameraFeel.LookBlend(-3f, 1f, cfg));

            Assert.AreEqual(1f, nearLook, 1e-3f, "近身时 3m 高差就切满视角构型");
            Assert.Less(farLook, 0.15f, "远距时同样的 3m 高差几乎不切（本家 MaxLookUpHeight 3 → 30）");
        }

        // ===== 臂与硬规则 =====

        [Test]
        public void NearArmAngleMatchesTheReverseEngineeredPitch()
        {
            SimConfig cfg = Config();
            cfg.LockCameraAnchorHeight = CameraReference.NearAnchorHeight;
            CameraArm arm = CameraFeel.RawArm(CameraReference.NearNormal, cfg);

            Assert.AreEqual(CameraReference.NearArmPitchDegrees, arm.PitchDegrees, 1e-2f,
                "Near 构型的仰角必须等于本家 (5.96−5.13, 4.93) 反算的 46.13°");
            Assert.AreEqual(CameraReference.NearArmLength, arm.Distance, 1e-2f,
                "臂长必须等于 √(4.93² + 5.13²) = 7.11");
        }

        [Test]
        public void NearPullIsCapped()
        {
            SimConfig cfg = Config();

            // 贴脸拉远必须封顶：不封顶时 BD 冲向目标会把镜头一路推开 4.5 米（"飞出去"），
            // 越过目标后又立刻收回（"突然回正"）。
            CameraArm pointBlank = CameraFeel.ArmFor(0f, 0f, cfg);
            CameraArm reference = CameraFeel.ArmFor(cfg.LockCameraReferenceSeparation, 0f, cfg);

            float extra = pointBlank.Distance - reference.Distance;
            Assert.Greater(extra, 0f, "贴脸时确实要比基准远（两人都要在画面里）");
            Assert.LessOrEqual(extra, cfg.LockCameraNearPullMax + 1e-3f,
                "但拉远的增量不许超过 LockCameraNearPullMax");
            Assert.Less(pointBlank.Distance, cfg.LockCameraMaxDistance - 0.5f,
                "贴脸的臂长应该明显低于最大值，而不是顶到上限");
        }

        [Test]
        public void MinimumDistanceIsNeverBroken()
        {
            SimConfig cfg = Config();
            for (float separation = 0f; separation <= 120f; separation += 1f)
            {
                CameraArm arm = CameraFeel.ArmFor(separation, 0f, cfg);
                Assert.GreaterOrEqual(arm.Distance, cfg.LockCameraMinDistance - 1e-3f,
                    "§5.4：最小 2.5m 是硬规则，任何构型组合都不许破");
                Assert.LessOrEqual(arm.Distance, cfg.LockCameraMaxDistance + 1e-3f);
            }
        }

        // ===== 阻尼 =====

        [Test]
        public void VerticalFollowIsTighterThanHorizontal()
        {
            SimConfig cfg = Config();
            float horizontal = 1f / cfg.CameraResponseHigh; // 本家 20 → 0.05s

            Assert.Less(cfg.CameraFollowDampingVertical, horizontal,
                "纵向阻尼 0.02 小于横向 0.05 = 跟得更紧：跳起来镜头不该追着往上飘");

            // 注视点垂直：本家是 0（零延迟），我们偏离成 0.05 —— 但必须**仍然快于水平 0.1**
            Assert.Greater(cfg.CameraLookAtDampingVertical, 0f,
                "不能是 0：本项目有 BD 悬浮高度，落地时零延迟的注视点会砸镜头");
            Assert.Less(cfg.CameraLookAtDampingVertical, cfg.CameraLookAtDampingHorizontal,
                "但要明显快于水平（本家性质：纵向比横向跟得紧）");
        }

        [Test]
        public void HighSpeedTierTracksTighterThanIdle()
        {
            SimConfig cfg = Config();

            float idle = CameraFeel.PositionSmoothTime(CameraMoveTier.Idle, cfg);
            float high = CameraFeel.PositionSmoothTime(CameraMoveTier.High, cfg);

            Assert.Less(high, idle, "速度越快镜头跟得越紧（本家 MoveSpeed 3.0 → 20.0）");
            Assert.AreEqual(1f / 20f, high, 1e-4f, "高速档 = 本家 20 → 0.05s");
            Assert.AreEqual(1f / 3f, idle, 1e-4f, "静止档 = 本家 3 → 0.333s");
        }

        [Test]
        public void LowSpeedTierIsMoreInertThanIdle()
        {
            SimConfig cfg = Config();
            // 本家 LowSpeedOffset.MoveSpeed = 1.0，比 Idle 的 3.0 更惰性 —— 反直觉但照抄
            Assert.Greater(CameraFeel.PositionSmoothTime(CameraMoveTier.Low, cfg),
                CameraFeel.PositionSmoothTime(CameraMoveTier.Idle, cfg),
                "低速小幅移动不该带动镜头：本家低速档确实比静止档更松");
        }

        [Test]
        public void TierBoundariesAreOrdered()
        {
            SimConfig cfg = Config();
            Assert.Less(cfg.CameraTierLowSpeed, cfg.CameraTierMidSpeed);
            Assert.Less(cfg.CameraTierMidSpeed, cfg.CameraTierHighSpeed);

            Assert.AreEqual(CameraMoveTier.Idle, CameraFeel.TierFor(0f, cfg));
            Assert.AreEqual(CameraMoveTier.Low, CameraFeel.TierFor(cfg.CameraTierLowSpeed + 0.1f, cfg));
            Assert.AreEqual(CameraMoveTier.Mid, CameraFeel.TierFor(cfg.CameraTierMidSpeed + 0.1f, cfg));
            Assert.AreEqual(CameraMoveTier.High, CameraFeel.TierFor(cfg.CameraTierHighSpeed + 0.1f, cfg));
        }

        // ===== 落地时的垂直跳变 =====

        /// <summary>
        /// **落地那一刻的垂直偏移必须缓出**。
        ///
        /// 时间线：BD 保高 → 松手进 DashEnd 开始下落（VerticalSpeed 到 −5.6 m/s 左右）
        /// → 落地瞬间 `OnLanded` 把 VerticalSpeed 清零。
        /// 于是 `VerticalOffsetFor` 从 **0.56m 一帧归零**，而垂直阻尼只有 0.02s ——
        /// 相机在不到两帧内往下砸近一米。这就是"BD 落地时突然回正"。
        /// </summary>
        [Test]
        public void RiseOffsetFadesOutInsteadOfSnapping()
        {
            SimConfig cfg = Config();
            float dt = 1f / MechMath.LogicFrameRate;

            // 落地前：以 −5.6 m/s 下落时的抬升量
            float falling = CameraFeel.VerticalOffsetFor(-5.6f, 0f, cfg);
            Assert.Greater(falling, 0.4f, "前提：下落时确实有可观的抬升量");

            // 落地：原始目标瞬间变 0，但平滑值一帧只能走一小段
            float smoothed = CameraFeel.DampTowards(falling, 0f, dt, cfg.CameraRiseOffsetSmoothTime);
            float dropOneFrame = falling - smoothed;

            Assert.Less(dropOneFrame, falling * 0.2f,
                "一帧最多降掉两成 —— 否则是砸下去，不是缓缓落座");
            Assert.Greater(smoothed, 0f, "不会直接归零");

            // 大约 0.18s 之后基本归位
            float later = falling;
            for (int i = 0; i < 11; i++) later = CameraFeel.DampTowards(later, 0f, dt, cfg.CameraRiseOffsetSmoothTime);
            Assert.Less(later, falling * 0.4f, "11 帧（0.18s）后应已淡出大半");
        }

        // ===== 极坐标跟随 =====

        /// <summary>
        /// **绕弧走，不穿过极点**。这是移植同源项目极坐标跟随的全部理由。
        ///
        /// 场景：相机在玩家前方（+Z 10m），目标突然转到背后 —— 理想机位翻到 (−Z 10m)。
        /// 直角插值会让相机沿直线穿过玩家（半径一路掉到 0）；极坐标是绕圆弧，半径基本不变。
        /// </summary>
        [Test]
        public void OrbitStepDoesNotCutThroughThePivot()
        {
            var start = new Vec2(0f, 10f);    // 正前方 10m
            var goal = new Vec2(0f, -10f);    // 正后方 10m（180° 翻转）

            Vec2 step = CameraFeel.OrbitStep(start, goal, 0.3f, 1f);

            Assert.Greater(step.Length, 9.5f,
                "绕弧走时半径不该塌到中心（直角插值这一步会剩 4m，中途会穿过玩家）");
            Assert.Less(step.Length, 10.5f, "半径也不该被放大");
            Assert.Less(step.Y, 10f, "确实朝目标方向转了");
        }

        [Test]
        public void OrbitStepRespectsTheYawSpeedLimit()
        {
            var start = new Vec2(0f, 10f);   // 方位角 0°（正前）
            var goal = new Vec2(10f, 0f);    // 方位角 +90°
            float perFrameDeg = 150f / 60f;  // 150°/s 在一帧里转过的**度数** = 2.5°
            float maxTurn = MechMath.DegreesToRadians(perFrameDeg);

            Vec2 step = CameraFeel.OrbitStep(start, goal, 1f, maxTurn);
            float yaw = MechMath.RadiansToDegrees(MechMath.Atan2(step.X, step.Y));

            Assert.AreEqual(perFrameDeg, yaw, 0.05f,
                "k = 1（本该一步到位）时仍要被角速度上限卡住：一帧最多转 2.5°");
        }

        [Test]
        public void OrbitStepConvergesToTheGoal()
        {
            var start = new Vec2(3f, 7f);
            var goal = new Vec2(-4f, 2f);

            Vec2 value = start;
            float before = (value - goal).Length;
            for (int i = 0; i < 200; i++) value = CameraFeel.OrbitStep(value, goal, 0.3f, 10f);

            Assert.Less((value - goal).Length, 0.05f, "反复迭代应当收敛到目标偏移");
            Assert.Less((value - goal).Length, before);
        }

        // ===== 注视点权重 =====

        [Test]
        public void LookAtWeightGrowsWithSeparation()
        {
            SimConfig cfg = Config();

            float near = CameraFeel.LookAtWeightForSeparation(0f, cfg);
            float mid = CameraFeel.LookAtWeightForSeparation(cfg.LockCameraLookAtNearSeparation, cfg);
            float far = CameraFeel.LookAtWeightForSeparation(cfg.LockCameraLookAtFarSeparation, cfg);
            float beyond = CameraFeel.LookAtWeightForSeparation(200f, cfg);

            Assert.AreEqual(cfg.LockCameraLookAtTargetWeight, near, 1e-4f, "贴脸时用近战权重");
            Assert.AreEqual(cfg.LockCameraLookAtTargetWeight, mid, 1e-4f, "近战分界点上仍是近战权重");
            Assert.AreEqual(cfg.LockCameraLookAtMaxWeight, far, 1e-4f, "远战分界点交给目标");
            Assert.AreEqual(far, beyond, 1e-4f, "再远也封顶，不许超过 1");
            Assert.Greater(far, near, "远战必须比近战更看目标，否则目标会掉出画面");
            Assert.LessOrEqual(cfg.LockCameraLookAtMaxWeight, 1f);

            float between = CameraFeel.LookAtWeightForSeparation(
                (cfg.LockCameraLookAtNearSeparation + cfg.LockCameraLookAtFarSeparation) * 0.5f, cfg);
            Assert.Greater(between, near, "两分界之间必须是渐变的");
            Assert.Less(between, far);
        }

        // ===== 滚转 =====

        [Test]
        public void RollCapStaysInsideOneDegree()
        {
            SimConfig cfg = Config();

            // 2026-12-07 EXVS2IB 完整实战录像（50 帧跑道/地平线逐帧核验）：
            // 主玩法战斗中相机地平线严格 0° 不滚转，动感交给机身侧倾姿态与横向弹性滞后。
            Assert.AreEqual(0f, cfg.CameraRollMaxDegreesNear, 1e-4f, "主玩法近身滚转保持 0°");
            Assert.AreEqual(0f, cfg.CameraRollMaxDegreesFar, 1e-4f, "主玩法远距滚转保持 0°");

            Assert.AreEqual(cfg.CameraRollMaxDegreesNear, CameraFeel.RollMaxFor(0f, cfg), 1e-4f);
            Assert.AreEqual(cfg.CameraRollMaxDegreesFar, CameraFeel.RollMaxFor(1f, cfg), 1e-4f);
        }

        [Test]
        public void YawTurnSpeedStaysWithinEXVSComfortBand()
        {
            SimConfig cfg = Config();

            // 6m 近距全速横向 BD（22 m/s）需要 ~210°/s 才不丢目标；上限 360°/s 防切锁瞬甩
            Assert.GreaterOrEqual(cfg.CameraYawTurnDegreesPerSecond, 210f,
                "低于 210°/s 在近距左右 BD 时会把锁定目标甩出画面外");
            Assert.LessOrEqual(cfg.CameraYawTurnDegreesPerSecond, 360f,
                "超过 360°/s 会在 180° 切锁时过快甩镜");
        }

        [Test]
        public void LateralLagTrailsBehindDashDirectionAndClampsToMax()
        {
            SimConfig cfg = Config();

            float rightDash = CameraFeel.LateralLagTarget(cfg.BoostSpeed, cfg);
            float leftDash = CameraFeel.LateralLagTarget(-cfg.BoostSpeed, cfg);
            float overSpeed = CameraFeel.LateralLagTarget(cfg.BoostSpeed * 3f, cfg);

            Assert.AreEqual(-cfg.CameraLateralLagMax, rightDash, 1e-4f,
                "向右 BD 时相机应滞后在左侧（负值），把自机推出到画面中偏右");
            Assert.AreEqual(cfg.CameraLateralLagMax, leftDash, 1e-4f, "左右对称");
            Assert.AreEqual(-cfg.CameraLateralLagMax, overSpeed, 1e-4f, "超速时必须钳在上限内");
            Assert.AreEqual(0f, CameraFeel.LateralLagTarget(0f, cfg), 1e-4f, "无横移无滞后");
        }

        [Test]
        public void LandingStunUsesSofterVerticalDampingThanNormalFollow()
        {
            SimConfig cfg = Config();

            float normal = CameraFeel.VerticalFollowDampingFor(FighterState.Idle, cfg);
            float landing = CameraFeel.VerticalFollowDampingFor(FighterState.Land, cfg);

            Assert.AreEqual(cfg.CameraFollowDampingVertical, normal, 1e-4f);
            Assert.Greater(landing, normal * 3f,
                "着地硬直期垂直阻尼必须明显柔和于常态，防止落地时相机跟着点头");
        }

        [Test]
        public void FovKickStaysSubtleAndRecoversSmoothly()
        {
            SimConfig cfg = Config();
            Assert.Greater(cfg.CameraFovKickBoost, 0f, "保留轻微 BD 点火加速反馈");
            Assert.Greater(cfg.CameraFovKickStep, 0f, "保留 Step 闪避节奏感反馈");
            Assert.LessOrEqual(cfg.CameraFovKickBoost, 2f, "BD 缩放克制，避免呼吸灯式变焦");
            Assert.LessOrEqual(cfg.CameraFovKickStep, 2.5f, "Step 冲击克制，避免画面剧烈拉伸");
            Assert.Greater(cfg.CameraFovKickTime, 0f);
            Assert.Less(cfg.CameraFovKickTime, 0.2f, "冲击要跟得上，不能拖成慢变焦");

            // 上升快、回落慢：单一时常数会让松手时画面"猛地一缩"
            Assert.Greater(cfg.CameraFovKickFallTime, cfg.CameraFovKickTime * 1.5f,
                "回落必须明显慢于上升，否则就是上机反馈的'又突然回正'");
        }

        [Test]
        public void FocusTravelKeepsSomeLag()
        {
            SimConfig cfg = Config();

            // 100% 硬跟 = 相机毫无滞后缓冲，BD 22 m/s 下画面速度感炸开（"飞出去"）。
            // 但也不能太低，否则又回到"走路时相机掉队 6 米"的老毛病。
            Assert.Greater(cfg.CameraFocusTravelScale, 0.6f, "跟太少就回到'相机掉队'");
            Assert.Less(cfg.CameraFocusTravelScale, 1f, "跟太死就没有惯性缓冲");

            // 单帧上限必须覆盖 BD 速度（22 m/s = 0.37 m/帧），否则正常冲刺就会被截断
            Assert.Greater(cfg.CameraFocusTravelMaxPerFrame, 22f / 60f * 1.2f,
                "上限至少要比 BD 一帧的位移留出余量，不然正常冲刺都在被限速");
        }

        [Test]
        public void RollNeverExceedsTheCapOfItsRig()
        {
            SimConfig cfg = Config();
            foreach (float blend in new[] { 0f, 0.5f, 1f })
            {
                float cap = CameraFeel.RollMaxFor(blend, cfg);
                foreach (float speed in new[] { -100f, -24f, 0f, 24f, 100f })
                {
                    float roll = CameraFeel.RollDegreesFor(speed, blend, cfg);
                    Assert.LessOrEqual(MechMath.Abs(roll), cap + 1e-4f,
                        "滚转不许超过当前构型的上限");
                }
            }
            Assert.AreEqual(0f, CameraFeel.RollDegreesFor(0f, 0f, cfg), 1e-4f, "不横移就不滚");
        }

        [Test]
        public void RollHoldsDuringTheDelayThenRevertsInDuration()
        {
            SimConfig cfg = Config();
            const float start = 9.8f;
            float duration = cfg.CameraRollRevertDuration;

            float held = CameraFeel.RollRevertAt(start, cfg.CameraRollRevertDelay * 0.5f, cfg);
            Assert.AreEqual(start, held, 1e-4f, "延迟期内保持姿态：这一段就是冲刺后的镜头惯性");

            float mid = CameraFeel.RollRevertAt(start, cfg.CameraRollRevertDelay + duration * 0.5f, cfg);
            Assert.Less(mid, start);
            Assert.Greater(mid, 0f);

            float done = CameraFeel.RollRevertAt(start, cfg.CameraRollRevertDelay + duration, cfg);
            Assert.AreEqual(0f, done, 1e-4f, "延迟 + 时长之后必须完全回正");
        }

        /// <summary>
        /// **落地那一刻滚转应当已经基本归正**。
        ///
        /// 地面 BD 的时间线：冲刺结束 → 滑行段 `BoostDashEndFrames` → 落地。
        /// 回正从"冲刺结束"开始计时，所以回正时长必须 ≤ 滑行段长度，
        /// 否则落地时还歪着 —— 那正是上机反馈的"落地后镜头还歪着走一段"。
        /// </summary>
        [Test]
        public void RollIsNearlySettledByTheTimeDashEndFinishes()
        {
            SimConfig cfg = Config();
            const float start = 10f; // 近身构型的满滚转

            float landingTime = cfg.BoostDashEndFrames / (float)MechMath.LogicFrameRate; // 0.8s：滑行段走完
            float residual = CameraFeel.RollRevertAt(start, landingTime, cfg);

            Assert.Less(residual, start * 0.15f,
                "滑行段走完（≈落地那一刻）时滚转应已基本归正，不该带着大角度落地");
            Assert.Greater(residual, 0f, "但也不许在落地前就转死 —— 那会显得僵");

            // 再往后 0.2 秒应该彻底归零
            Assert.AreEqual(0f, CameraFeel.RollRevertAt(start, landingTime + 0.2f, cfg), 1e-3f);
        }

        /// <summary>
        /// 回正曲线两端必须是"缓起缓停"—— 这是"落地后回正太突兀"的直接修法。
        ///
        /// 旧实现（延迟期冻结 + 剩余时间线性）有两处一阶突变：
        /// 延迟结束那一帧速度从 0 跳到满速；到点那一帧又从满速跳到 0。
        /// 现在用 smoothstep `t²(3−2t)`，两端导数都是 0。
        /// </summary>
        [Test]
        public void RollRevertStartsAndEndsGently()
        {
            SimConfig cfg = Config();
            const float start = 10f;
            float duration = cfg.CameraRollRevertDuration;
            float delay = cfg.CameraRollRevertDelay;

            // 刚过延迟：几乎还没动（缓起）
            float justStarted = CameraFeel.RollRevertAt(start, delay + 0.01f, cfg);
            Assert.Greater(justStarted, start * 0.98f,
                "延迟刚结束时应几乎还没开始转 —— 不许'卡一下然后突然动起来'");

            // 中点：走了一半左右（对称）
            float mid = CameraFeel.RollRevertAt(start, delay + duration * 0.5f, cfg);
            Assert.AreEqual(start * 0.5f, mid, start * 0.05f, "smoothstep 在中点正好过半");

            // 快到点：几乎已经归零（缓停）
            float nearEnd = CameraFeel.RollRevertAt(start, delay + duration * 0.99f, cfg);
            Assert.Less(nearEnd, start * 0.01f,
                "接近终点时应已几乎归零 —— 不许'转着转着咔一下停住'");
        }

        [Test]
        public void RollRevertIsIdempotent()
        {
            SimConfig cfg = Config();
            const float start = 8f;
            float t = cfg.CameraRollRevertDelay + cfg.CameraRollRevertDuration * 0.4f;

            // 同一时刻算两次必须一样：掉帧/重复调用不该改回正进度
            Assert.AreEqual(CameraFeel.RollRevertAt(start, t, cfg), CameraFeel.RollRevertAt(start, t, cfg), 0f);

            // 也会单调下降
            float a = CameraFeel.RollRevertAt(start, t, cfg);
            float b = CameraFeel.RollRevertAt(start, t + 0.1f, cfg);
            Assert.LessOrEqual(b, a);
        }

        [Test]
        public void RollFollowIsSmoothAndNeverOvershoots()
        {
            SimConfig cfg = Config();

            float one = CameraFeel.RollFollowStep(0f, 10f, 1f / 60f, cfg);
            Assert.Greater(one, 0f);
            Assert.Less(one, 10f, "一帧走不到目标（指数逼近，不是瞬切）");
            Assert.Greater(one, 1f, "但也不能慢得像没动：0.08s 时间常数下第一帧就该走掉一成以上");

            // 逼近但不过冲
            float value = 0f;
            for (int i = 0; i < 120; i++) value = CameraFeel.RollFollowStep(value, 10f, 1f / 60f, cfg);
            Assert.AreEqual(10f, value, 0.1f, "最终收敛到目标");
            Assert.LessOrEqual(value, 10f + 1e-3f, "指数逼近不会过冲");
        }

        // ===== Rise / Fall =====

        [Test]
        public void FallingLiftsHarderAtFarRange()
        {
            SimConfig cfg = Config();

            float nearRise = CameraFeel.VerticalOffsetFor(14f, 0f, cfg);
            float nearFall = CameraFeel.VerticalOffsetFor(-14f, 0f, cfg);
            float farFall = CameraFeel.VerticalOffsetFor(-14f, 1f, cfg);

            Assert.AreEqual(nearRise, nearFall, 1e-4f,
                "Near 的 Rise 与 Fall 都是 10：同向同量，下落不往下压");
            Assert.AreEqual(nearFall * 1.5f, farFall, 1e-3f,
                "Far 的 Fall 是 15、Rise 是 10 —— 远距下落多抬一半");
            Assert.AreEqual(0f, CameraFeel.VerticalOffsetFor(0f, 0f, cfg), 1e-4f, "站着不抬");
        }

        // ===== 震动：十档 =====

        [Test]
        public void ShakeTableHasTenNonMonotonicSteps()
        {
            SimConfig cfg = Config();
            Assert.AreEqual(10, cfg.CameraShakeSize.Length, "本家是 _L1.._L10 十档，不是六档");

            CameraShakeSpec l1 = CameraFeel.ShakeSpec(1, cfg);
            CameraShakeSpec l3 = CameraFeel.ShakeSpec(3, cfg);
            CameraShakeSpec l7 = CameraFeel.ShakeSpec(7, cfg);
            CameraShakeSpec l8 = CameraFeel.ShakeSpec(8, cfg);
            CameraShakeSpec l10 = CameraFeel.ShakeSpec(10, cfg);

            Assert.AreEqual(0.05f, l1.Size, 1e-4f, "L1 = 0.05 / 0.132s");
            Assert.AreEqual(0.132f, l1.Duration, 1e-3f);
            Assert.AreEqual(0.4f, l3.Size, 1e-4f, "L3 = 0.4 / 0.3s");
            Assert.AreEqual(1f, l7.Size, 1e-4f, "L7 是位移最大的一档（1.0）");
            Assert.AreEqual(0.066f, l8.Duration, 1e-3f, "L8 是最短的一档（0.066s）");
            Assert.AreEqual(0.033f, l10.Duration, 1e-3f, "L10 更短（0.033s，约 2 帧）");

            Assert.Greater(l7.Size, l3.Size, "十档不是单调的：L7 比 L3 强得多");
            Assert.Less(l8.Size, l1.Size, "L8 比 L1 还轻：这套表是按事件分档的，不是强度旋钮");

            Assert.IsTrue(CameraFeel.ShakeSpec(0, cfg).IsEmpty, "0 档 = 不震");
            Assert.IsTrue(CameraFeel.ShakeSpec(-5, cfg).IsEmpty, "负档也当不震处理");
        }

        [Test]
        public void ShakeLevelIsClampedToTheTable()
        {
            SimConfig cfg = Config();
            CameraShakeSpec over = CameraFeel.ShakeSpec(99, cfg);
            CameraShakeSpec last = CameraFeel.ShakeSpec(cfg.CameraShakeDuration.Length, cfg);

            Assert.AreEqual(last.Size, over.Size, 1e-4f, "超出档位钳到最后一档，不许越界");
            Assert.AreEqual(last.Duration, over.Duration, 1e-4f);
        }

        [Test]
        public void ShakeFalloffDecaysToZero()
        {
            Assert.AreEqual(1f, CameraFeel.ShakeFalloff(0f, 0.3f), 1e-4f, "触发瞬间是满强度");
            Assert.Greater(CameraFeel.ShakeFalloff(0.1f, 0.3f), CameraFeel.ShakeFalloff(0.2f, 0.3f),
                "单调衰减");
            Assert.AreEqual(0f, CameraFeel.ShakeFalloff(0.3f, 0.3f), 1e-4f, "到点归零");
            Assert.AreEqual(0f, CameraFeel.ShakeFalloff(1f, 0.3f), 1e-4f, "超时也是零");
            Assert.AreEqual(0f, CameraFeel.ShakeFalloff(0.1f, 0f), 1e-4f, "零时长不产生震动");
        }

        // ===== 旋转上限（本家 RotateSpeed）=====

        [Test]
        public void RotateSpeedIsOneTurnInAThirdOfASecond()
        {
            SimConfig cfg = Config();
            Assert.AreEqual(1080f, cfg.CameraRotateDegreesPerSecond, 1e-3f);
            Assert.AreEqual(1f / 3f, 360f / cfg.CameraRotateDegreesPerSecond, 1e-3f,
                "本家转满一圈只要 0.33 秒 —— 这条钉住'镜头很快'这个观感");
        }
    }
}
