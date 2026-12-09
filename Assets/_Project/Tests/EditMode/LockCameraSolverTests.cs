using NUnit.Framework;
using DSH.Simulation;

namespace DSH.Tests.EditMode
{
    /// <summary>
    /// 锁定相机解算（§5.4：SmoothDamp 维护距离、最小 2.5m、位置连续不弹跳）。
    ///
    /// 这里验的是**解算**：期望机位、注视点、距离钳制、单帧位移上限。
    /// SmoothDamp 本身与相机碰撞回退在表现层（`LockOnCamera`），只能上机看（`G2-8` 的人工验收部分）。
    /// </summary>
    public class LockCameraSolverTests
    {
        private static SimConfig Config() => TestMovesets.Config();

        [Test]
        public void DistanceIsNeverBelowTheS8Minimum()
        {
            SimConfig cfg = Config();
            var players = new[]
            {
                new Vec3(0f, 0f, 0f),
                new Vec3(0f, 0f, 0f),
            };
            var targets = new[]
            {
                new Vec3(0.01f, 0f, 0f),   // 几乎贴脸
                new Vec3(0f, 0f, 0f),      // 完全重合
            };

            for (int i = 0; i < players.Length; i++)
            {
                LockCameraPlan plan = LockCameraSolver.Solve(players[i], 0f, targets[i], cfg);
                Assert.GreaterOrEqual(plan.Distance, 2.5f, "§5.4：最小 2.5m 是硬规则，贴脸也不许破");
                Assert.LessOrEqual(plan.Distance, cfg.LockCameraMaxDistance + 1e-3f);
            }
        }

        [Test]
        public void CloserSeparationPullsTheCameraFurtherBack()
        {
            SimConfig cfg = Config();

            float near = LockCameraSolver.DistanceForSeparation(2f, cfg);
            float mid = LockCameraSolver.DistanceForSeparation(cfg.LockCameraReferenceSeparation, cfg);
            float far = LockCameraSolver.DistanceForSeparation(40f, cfg);

            Assert.Greater(near, mid, "两机贴脸时相机要拉远，两人都在画面里");
            Assert.GreaterOrEqual(mid, far, "两机离远时相机拉近，目标不出画");
        }

        [Test]
        public void DistanceIsMonotonicOverSeparation()
        {
            SimConfig cfg = Config();
            float previous = float.MaxValue;

            for (float separation = 0f; separation <= 80f; separation += 2f)
            {
                float distance = LockCameraSolver.DistanceForSeparation(separation, cfg);
                Assert.LessOrEqual(distance, previous + 1e-3f, "分离变大时距离不许变大（单调不增）");
                previous = distance;
            }
        }

        [Test]
        public void CameraStandsOnTheSideAwayFromTheTarget()
        {
            SimConfig cfg = Config();
            var player = new Vec3(0f, 0f, 0f);
            var target = new Vec3(12f, 0f, 0f); // 目标在玩家 +X 方向

            LockCameraPlan plan = LockCameraSolver.Solve(player, 0f, target, cfg);

            Assert.Less(plan.Position.X, player.X, "相机应在玩家的 -X 侧（远离目标），否则看到的是机背正面贴脸");
            Assert.Greater(plan.Position.Z, 2f, "相机要抬起来（LockCameraHeight）");
        }

        [Test]
        public void LookAtSitsBetweenBothChests()
        {
            SimConfig cfg = Config();
            var player = new Vec3(0f, 0f, 0f);
            var target = new Vec3(12f, 0f, 0f);

            LockCameraPlan plan = LockCameraSolver.Solve(player, 0f, target, cfg);

            Assert.Greater(plan.LookAt.X, player.X, "注视点要比自己更靠近目标");
            Assert.Less(plan.LookAt.X, target.X, "注视点不能越过目标");

            // 高度严格落在自机注视锚点与目标胸口之间
            float low = MechMath.Min(cfg.LockCameraAnchorHeight, cfg.ChestHeight);
            float high = MechMath.Max(cfg.LockCameraAnchorHeight, cfg.ChestHeight);
            Assert.GreaterOrEqual(plan.LookAt.Z, low - 1e-3f, "注视点不低于两者下界");
            Assert.LessOrEqual(plan.LookAt.Z, high + 1e-3f, "注视点不高于两者上界");
        }

        private static SimConfig RawReferenceConfig()
        {
            SimConfig cfg = Config();
            cfg.CameraDistanceScale = 1f;
            cfg.CameraMaxNormalPitchDegrees = 0f;
            cfg.LockCameraAnchorHeight = CameraReference.NearAnchorHeight;
            return cfg;
        }

        [Test]
        public void DefaultRigReproducesTheReverseEngineeredNearConfiguration()
        {
            SimConfig cfg = RawReferenceConfig();

            // 分离 = 基准分离 → 纯 Near 构型，斜距 = 本家臂长 √(4.93² + 5.13²)
            var player = new Vec3(0f, 0f, 0f);
            var target = new Vec3(0f, cfg.LockCameraReferenceSeparation, 0f);

            LockCameraPlan plan = LockCameraSolver.Solve(player, 0f, target, cfg);

            // 本家 Near.NormalPosition = (0, 5.96, −4.93)，逻辑轴序是 (X, 前, 高)
            Assert.AreEqual(CameraReference.NearNormalOffsetUp, plan.Position.Z, 0.02f,
                "相机高度必须复现本家的 5.96");
            Assert.AreEqual(-CameraReference.NearNormalOffsetBack, plan.Position.Y, 0.02f,
                "相机后退量必须复现本家的 −4.93（在玩家背后）");
            Assert.AreEqual(0f, plan.Position.X, 1e-3f, "正对时不该有横向偏移");

            Assert.AreEqual(CameraReference.NearArmLength, plan.Distance, 0.02f,
                "两机处于基准分离时，臂长等于本家原值 7.11");
        }

        [Test]
        public void FarRigReproducesTheReverseEngineeredFarConfiguration()
        {
            SimConfig cfg = RawReferenceConfig();

            // 分离 ≥ CameraRigFarSeparation → 纯 Far 构型
            var player = new Vec3(0f, 0f, 0f);
            var target = new Vec3(0f, cfg.CameraRigFarSeparation + 20f, 0f);

            LockCameraPlan plan = LockCameraSolver.Solve(player, 0f, target, cfg);

            // 本家 Far.NormalPosition = (0, 2.690, −6.320)：**更低、更远**
            Assert.AreEqual(CameraReference.FarNormalOffsetUp, plan.Position.Z, 0.02f,
                "远距机位高度必须复现本家的 2.69（比 Near 低一半）");
            Assert.AreEqual(-CameraReference.FarNormalOffsetBack, plan.Position.Y, 0.02f,
                "远距后退量必须复现本家的 −6.32（比 Near 更远）");
        }

        [Test]
        public void CameraCrossesFromNearToFarSmoothly()
        {
            SimConfig cfg = Config();
            var player = new Vec3(0f, 0f, 0f);

            float previousZ = float.MaxValue;
            float previousDepth = float.MinValue;

            // 从基准分离往后看：这一段只有"构型从 Near 过渡到 Far"，没有贴脸拉远干扰。
            // （贴脸拉远是另一套机制，它会让相机在 0→基准分离之间先退后进，见 NearPullPerMeter。）
            for (float separation = cfg.LockCameraReferenceSeparation;
                 separation <= 80f; separation += 2f)
            {
                var target = new Vec3(0f, separation, 0f);
                LockCameraPlan plan = LockCameraSolver.Solve(player, 0f, target, cfg);

                // 高度一路降低（陡俯视 → 平视），后退一路加大（近身构型 → 远距构型）
                Assert.LessOrEqual(plan.Position.Z, previousZ + 1e-3f, "高度应单调不增（越远越平）");
                Assert.GreaterOrEqual(-plan.Position.Y, previousDepth - 1e-3f, "后退应单调不减");
                previousZ = plan.Position.Z;
                previousDepth = -plan.Position.Y;
            }
        }

        [Test]
        public void TargetBelowLiftsTheCameraIntoLookDownRig()
        {
            SimConfig cfg = RawReferenceConfig();
            var player = new Vec3(0f, 0f, 10f);   // 玩家在高处
            var target = new Vec3(0f, cfg.LockCameraReferenceSeparation, 0f); // 目标在地面

            LockCameraPlan plan = LockCameraSolver.Solve(player, 0f, target, cfg);

            // 目标在自己下方 → 俯视构型：机位更高、后退更近（本家 Near.LookDownPosition = (1.0, 7.17, −2.17)）
            Assert.AreEqual(10f + CameraReference.NearLookDown.Up, plan.Position.Z, 0.02f,
                "目标在下方时机位要抬到本家 LookDownPosition 的高度");
            Assert.AreEqual(1f, plan.Position.X, 0.02f, "俯视构型带 +1 的侧移（避开机身挡视线）");
        }

        [Test]
        public void TargetAbovePushesTheCameraDownButNotUnderground()
        {
            SimConfig cfg = Config();
            var player = new Vec3(0f, 0f, 0f);
            var target = new Vec3(0f, cfg.LockCameraReferenceSeparation, 30f); // 目标在上方 30m

            LockCameraPlan plan = LockCameraSolver.Solve(player, 0f, target, cfg);

            Assert.Less(plan.Position.Z, 2f, "目标在上方时机位必须压下来，否则看不到对手");
            Assert.GreaterOrEqual(plan.Position.Z, cfg.CameraMinHeightAboveGround - 1e-3f,
                "压到最低离地高度为止，不许穿地");
        }

        [Test]
        public void CameraArmAngleHoldsAcrossTheNearRig()
        {
            SimConfig cfg = RawReferenceConfig();

            // 在 Near 区间内（分离 ≤ 基准），高差为 0 时不切视角构型，臂角应恒等于 46.13°
            for (float separation = 0f; separation <= cfg.LockCameraReferenceSeparation; separation += 1f)
            {
                var player = new Vec3(0f, 0f, 0f);
                var target = new Vec3(0f, separation, 0f);
                LockCameraPlan plan = LockCameraSolver.Solve(player, 0f, target, cfg);

                Vec3 anchor = new Vec3(0f, 0f, cfg.LockCameraAnchorHeight);
                Vec3 toCamera = plan.Position - anchor;
                float horizontal = MechMath.Sqrt(toCamera.X * toCamera.X + toCamera.Y * toCamera.Y);
                float degrees = MechMath.RadiansToDegrees(MechMath.Atan2(toCamera.Z, horizontal));

                Assert.AreEqual(CameraReference.NearArmPitchDegrees, degrees, 0.05f,
                    "Near 区间内拉远还是拉近，相机都沿同一条 46° 线走（只有长度变）");
            }
        }

        [Test]
        public void CalibratedCloseRangeFramingMatchesExvs2IbScreenshot()
        {
            SimConfig cfg = Config();
            var player = new Vec3(0f, 0f, 0f);
            var target = new Vec3(0f, 3f, 0f);

            LockCameraPlan plan = LockCameraSolver.Solve(player, 0f, target, cfg);
            Vec3 anchor = new Vec3(0f, 0f, cfg.LockCameraAnchorHeight);
            Vec3 toCamera = plan.Position - anchor;
            float horizontal = MechMath.Sqrt(toCamera.X * toCamera.X + toCamera.Y * toCamera.Y);
            float pitchDegrees = MechMath.RadiansToDegrees(MechMath.Atan2(toCamera.Z, horizontal));

            Assert.AreEqual(31.6f, pitchDegrees, 0.1f, "近身实机校准俯角应为实机定档 31.6°");
            Assert.GreaterOrEqual(plan.Distance, 3.5f, "近身斜距不过近");
            Assert.LessOrEqual(plan.Distance, 5.0f, "近身斜距贴合实机微调定档（CameraDistanceScale=0.57）");
            Assert.Less(plan.Position.Z, 4.2f, "近身相机高度压低至 ~3.8m，不再从 6m 头顶俯拍");
        }

        [Test]
        public void RiseFallOffsetLiftsTheCamera()
        {
            SimConfig cfg = Config();
            var player = new Vec3(0f, 0f, 0f);
            var target = new Vec3(0f, 12f, 0f);

            LockCameraPlan flat = LockCameraSolver.Solve(player, 0f, target, cfg);
            LockCameraPlan lifted = LockCameraSolver.Solve(player, 0f, target, 1.4f, cfg);

            Assert.AreEqual(flat.Position.Z + 1.4f, lifted.Position.Z, 1e-3f,
                "Rise/Fall 的 ZOffset 只抬机位，不改水平后退量");
            Assert.AreEqual(flat.Position.Y, lifted.Position.Y, 1e-4f);
        }

        [Test]
        public void LimitStepCapsSwitchInstantJump()
        {
            var current = new Vec3(0f, 0f, 3f);
            var desired = new Vec3(100f, 0f, 3f); // 切目标后的理想机位在很远的地方

            Vec3 limited = LockCameraSolver.LimitStep(current, desired, 1.2f);

            Assert.AreEqual(1.2f, (limited - current).Length, 1e-3f, "单帧位移被钳在 LockCameraMaxStepPerFrame");
            Assert.AreEqual(0f, limited.Y, 1e-4f, "只缩短长度，不改方向");
        }

        [Test]
        public void LimitStepLetsSmallMovesThrough()
        {
            var current = new Vec3(0f, 0f, 3f);
            var desired = new Vec3(0.2f, 0f, 3f);

            Vec3 limited = LockCameraSolver.LimitStep(current, desired, 1.2f);
            Assert.AreEqual(desired.X, limited.X, 1e-4f, "没超上限就原样走");
        }

        [Test]
        public void OverlappingFightersStillGetADeterministicDirection()
        {
            SimConfig cfg = Config();
            var same = new Vec3(5f, 5f, 0f);

            LockCameraPlan a = LockCameraSolver.Solve(same, 0f, same, cfg);         // 朝向 +X → 相机在 -X
            LockCameraPlan b = LockCameraSolver.Solve(same, 0f, same, cfg);

            Assert.AreEqual(a.Position.X, b.Position.X, 0f, "完全重合时也必须给同一个解（确定性）");
            Assert.Less(a.Position.X, same.X, "没有连线方向时用「机体背后」兜底");
        }
    }
}
