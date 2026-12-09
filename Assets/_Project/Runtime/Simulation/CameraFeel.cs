using System;

namespace DSH.Simulation
{
    /// <summary>
    /// 本家镜头参数的**原始值**（标定导出的序列化结构字段值，来源见 项目私有标定文档（不入库））。
    ///
    /// 为什么单独放一个类：这些数字是"读出来的"不是"算出来的"，一旦和 SimConfig 的默认值
    /// 各写一份，迟早会漂。所有镜头默认值都从这里引用，改锚点只改一处。
    ///
    /// 纪律（同 项目私有标定文档）：
    ///   **字段值**高置信度（资源包里直接读出来的）；
    ///   **字段语义**是推定（哪些值喂给哪一步），推定处一律在 项目私有标定文档 标"置信度"。
    ///
    /// 数据结构（本家镜头配置，2732 字段）：
    ///   **Near / Far 两套机位** × **正常 / 仰视 / 俯视 三种视角** = 6 个 `(Up, Back, Side)` 构型。
    ///   我方的解算就是在这 6 点之间按 (两机分离, 目标高差) 做双线性插值。
    /// </summary>
    public static class CameraReference
    {
        // ===== Near 构型（近身锁定）=====

        /// <summary>Near.NormalPosition 的高度分量。</summary>
        public const float NearNormalOffsetUp = 5.96f;

        /// <summary>Near.NormalPosition 的水平后退量。</summary>
        public const float NearNormalOffsetBack = 4.93f;

        /// <summary>Near.NormalAimPointPosition：注视点在相机下方这么远。</summary>
        public const float NearAimOffsetDown = 5.13f;

        /// <summary>Near.MaxLookUpHeight：目标高出自己多少就开始切仰视构型。</summary>
        public const float NearMaxLookUpHeight = 3f;

        // ===== Far 构型（远距锁定）=====

        /// <summary>Far.NormalPosition 的高度分量（比 Near 低得多）。</summary>
        public const float FarNormalOffsetUp = 2.69f;

        /// <summary>Far.NormalPosition 的水平后退量（比 Near 更远）。</summary>
        public const float FarNormalOffsetBack = 6.32f;

        /// <summary>Far.MaxLookUpHeight：远距时仰视阈值放大 10 倍（3 → 30）。</summary>
        public const float FarMaxLookUpHeight = 30f;

        // ===== 六套机位构型（本家 Position 原值，逻辑轴序见 CameraRig 注释）=====

        /// <summary>Near · 正常：本家 (0, 5.960, −4.930)。</summary>
        public static readonly CameraRig NearNormal = new CameraRig(5.96f, 4.93f, 0f);

        /// <summary>Near · 俯视：本家 (1.000, 7.170, −2.170) —— 相机更高、更近、右偏 1。</summary>
        public static readonly CameraRig NearLookDown = new CameraRig(7.17f, 2.17f, 1f);

        /// <summary>Near · 仰视：本家 (−1.000, −4.380, −3.000) —— 相机压到地面以下、左偏 1。</summary>
        public static readonly CameraRig NearLookUp = new CameraRig(-4.38f, 3f, -1f);

        /// <summary>Far · 正常：本家 (0, 2.690, −6.320)。</summary>
        public static readonly CameraRig FarNormal = new CameraRig(2.69f, 6.32f, 0f);

        /// <summary>Far · 俯视：本家 (1.000, 5.170, −4.830)。</summary>
        public static readonly CameraRig FarLookDown = new CameraRig(5.17f, 4.83f, 1f);

        /// <summary>Far · 仰视：本家 (0, 0.000, −5.000)。</summary>
        public static readonly CameraRig FarLookUp = new CameraRig(0f, 5f, 0f);

        // ===== 全局 =====

        /// <summary>相机基础响应速度（本家 MoveSpeed）。</summary>
        public const float MoveSpeed = 20f;

        /// <summary>镜头水平旋转上限（度/秒）：转满一圈 0.33 秒。</summary>
        public const float RotateSpeed = 1080f;

        /// <summary>Z 轴（滚转）回正时长（秒）。</summary>
        public const float ZRotateRevertDuration = 2f;

        /// <summary>冲刺结束到开始回正的延迟（秒）—— 冲刺后那一瞬间的镜头惯性。</summary>
        public const float DashEndZRotateRevertDelay = 0.165f;

        /// <summary>Near 的滚转上限（度）：本家 Near.ZRotate.MaxAngle = 10。</summary>
        public const float NearRollMaxDegrees = 10f;

        /// <summary>Far 的滚转上限（度）：本家 Far.ZRotate.MaxAngle = 5（远距时更克制）。</summary>
        public const float FarRollMaxDegrees = 5f;

        /// <summary>换锁过渡时长（秒）：本家 镜头配置.SwitchDuration。</summary>
        public const float SwitchDuration = 0.66f;

        /// <summary>进入该相机模式的过渡时长（秒）。</summary>
        public const float EnterTransitionDuration = 1f;

        // ===== 跟随阻尼（Near / Far 六套 MoveOffset 这四项一字不差）=====

        public const float FollowDampingHorizontal = 0.05f;
        public const float FollowDampingVertical = 0.02f;
        public const float TowardDampingHorizontal = 0.1f;
        public const float TowardDampingVertical = 0f;

        /// <summary>自身运动惯性插值速度（本家 MotionLerpSpeed）。</summary>
        public const float MotionLerpSpeed = 20f;

        /// <summary>目标运动插值速度（本家 TargetMotionSpeed）。</summary>
        public const float TargetMotionSpeed = 20f;

        /// <summary>自身/目标运动模糊幅度（本家 SelfMotion/TargetMotion.MotionSize = 1）。</summary>
        public const float MotionSize = 1f;

        // ===== 按移动状态切档的响应速度（Near/Far 正常视角，MoveSpeed 列）=====

        public const float ResponseIdle = 3f;
        public const float ResponseLow = 1f;
        public const float ResponseMid = 10f;
        public const float ResponseHigh = 20f;

        // ===== Z 方向 =====

        /// <summary>Idle / LowSpeed / Fly 的纵深响应。</summary>
        public const float ZSpeedDefault = 10f;

        /// <summary>MidSpeed 的纵深响应（本家反而降到 2.0）。</summary>
        public const float ZSpeedMid = 2f;

        /// <summary>Near 的 Rise 镜头上抬量（ZOffset）。</summary>
        public const float NearRiseZOffset = 10f;

        /// <summary>Near 的 Fall 镜头上抬量（与 Rise 同向同量）。</summary>
        public const float NearFallZOffset = 10f;

        /// <summary>Far 的 Rise 镜头上抬量。</summary>
        public const float FarRiseZOffset = 10f;

        /// <summary>Far 的 Fall 镜头上抬量 —— **15，比 Rise 多一半**：远距下落时抬得更狠。</summary>
        public const float FarFallZOffset = 15f;

        // ===== FreeCameraSetting =====

        /// <summary>自由相机水平旋转速度（度/秒）。</summary>
        public const float FreeRotateSpeed = 990f;

        /// <summary>俯仰转镜速度（度/秒）：只有水平的三分之一，纵向明显更慢。</summary>
        public const float FreePitchRotateSpeed = 360f;

        /// <summary>看去/看下的最大角度（度）。</summary>
        public const float FreeMaxLookAngle = 30f;

        // ===== ShakeEffectSetting（**10 档**，L1..L10）=====
        //
        // 形状不是单调的：L7(1.0) 是位移最大的一档，L8(0.02 / 0.066s) 是最轻最短的，
        // L3/L4 的 0.4 居中，L5/L6 更小但更久。这是一套"按事件分档"的表，不是"强度递增"的旋钮。

        public static readonly float[] ShakeSize =
            { 0.05f, 0.1f, 0.4f, 0.4f, 0.2f, 0.2f, 1f, 0.02f, 0.3f, 0.1f };

        public static readonly float[] ShakeZSize =
            { 0f, 0.1f, 0.1f, 0.1f, 0.1f, 0.1f, 0.1f, 0.1f, 0.1f, 0.1f };

        public static readonly float[] ShakeDuration =
            { 0.132f, 0.2f, 0.3f, 0.4f, 0.5f, 0.6f, 0.3f, 0.066f, 0.3f, 0.033f };

        // ===== BattleExCameraSetting（敌人特写）=====

        public const float EnemyLookAtDelay = 0.231f;
        public const float EnemyLookAtDuration = 0.15f;
        public const float EnemyLookAtStayDuration = 0.2f;
        public const float EnemyLookAtDistance = 3.5f;
        public const float EnemyMoveDuration = 0.2f;

        // ===== 派生量（由 Position 反算，不含主观取值）=====

        /// <summary>
        /// 相机俯角（度）≈ 50.44° —— 由 Near.NormalPosition 的 (高, 后) 反算，**相对机体脚底**。
        /// 比"平视跟随"陡得多：本家是**高机位俯视**，机身落在画面中下部，前方地面进画。
        /// </summary>
        public static readonly float NearPitchDegrees =
            MechMath.RadiansToDegrees(MechMath.Atan2(NearNormalOffsetUp, NearNormalOffsetBack));

        /// <summary>
        /// 注视点锚高度（米，脚底起算）= 5.96 − 5.13 = <b>0.83</b>。
        /// 含义：本家的注视点**钉在自己身上**（比胸口还低一点），不跟着目标跑。
        /// </summary>
        public const float NearAnchorHeight = NearNormalOffsetUp - NearAimOffsetDown;

        /// <summary>
        /// 相机臂的仰角（度）≈ 46.13° —— 以**注视点锚**为原点反算：atan2(5.13, 4.93)。
        /// 注意垂直分量取的是 AimOffsetDown（相机在锚上方 5.13），不是 0.83 那个锚高。
        /// </summary>
        public static readonly float NearArmPitchDegrees =
            MechMath.RadiansToDegrees(MechMath.Atan2(NearAimOffsetDown, NearNormalOffsetBack));

        /// <summary>Near 构型绕锚点的臂长（米）= √(4.93² + 5.13²) ≈ 7.11。</summary>
        public static readonly float NearArmLength =
            MechMath.Sqrt(NearNormalOffsetBack * NearNormalOffsetBack +
                           NearAimOffsetDown * NearAimOffsetDown);
    }

    /// <summary>
    /// 一套相机机位构型（相对机体脚底）。
    ///
    /// 轴序：`Up` = 高度（+ = 抬高）、`Back` = 沿"远离目标"方向的后退量、`Side` = 侧向偏移（相机右向为正）。
    /// 本家的 `NormalPosition` / `LookUpPosition` / `LookDownPosition` 就是这个三元组。
    /// **注视点不在这个结构里**：Near / Far 的 `AimPointPosition` 语义不一致（Near 向下 5.13、Far 向上 7.0，
    /// 后者在我们 2m 机体下会让相机仰视天空），所以注视点统一走 `SimConfig.LockCameraAnchorHeight`。
    /// 这条偏离在 项目私有标定文档 里单独标注。
    /// </summary>
    public readonly struct CameraRig
    {
        public readonly float Up;
        public readonly float Back;
        public readonly float Side;

        public CameraRig(float up, float back, float side)
        {
            Up = up;
            Back = back;
            Side = side;
        }

        public override string ToString() =>
            "rig(up " + Up.ToString("0.##") + ", back " + Back.ToString("0.##")
            + ", side " + Side.ToString("0.##") + ")";
    }

    /// <summary>
    /// 镜头移动档位。本家按"当前移动状态"切 MoveSpeed，这里把状态降成速度分档 ——
    /// 同样的意图，但不需要表现层去问状态机（镜头不该知道 Idle/BD 这些语义）。
    /// </summary>
    public enum CameraMoveTier
    {
        Idle = 0,
        Low = 1,
        Mid = 2,
        High = 3,
    }

    /// <summary>一条震动指令的形状（本家 _L1.._L10）。</summary>
    public readonly struct CameraShakeSpec
    {
        public readonly float Size;
        public readonly float ZSize;
        public readonly float Duration;

        public CameraShakeSpec(float size, float zSize, float duration)
        {
            Size = size;
            ZSize = zSize;
            Duration = duration;
        }

        public bool IsEmpty => Duration <= 0f || (Size <= 0f && ZSize <= 0f);
    }

    /// <summary>
    /// 构型 → 相机臂。**存的是"长度 + 仰角"而不是"水平 + 垂直"**：
    ///
    /// 从 Near(46.1°) 过渡到 Far(16.4°) 时，如果线性插值 `(Back, RelUp)` 两个分量，
    /// 中间点的模长会比两端都短（两个不同方向的向量做线性插值，模长是凸的）——
    /// 观感上就是"两机拉开的过程中相机先凑近一下再退回去"。幅度只有 9cm 看不出来，
    /// 但没有理由留一个几何上就不干净的插值。长度与角度各自单调，插出来就是干净的。
    /// </summary>
    public readonly struct CameraArm
    {
        /// <summary>斜距（锚到相机）。§5.4 的 2.5m 硬规则作用在这个量上。</summary>
        public readonly float Distance;

        /// <summary>仰角（度）：从注视点锚往相机方向抬起。正值 = 相机在锚上方。</summary>
        public readonly float PitchDegrees;

        /// <summary>侧向偏移（相机右向为正）：本家俯视 +1 / 仰视 −1。</summary>
        public readonly float Side;

        public CameraArm(float distance, float pitchDegrees, float side)
        {
            Distance = distance;
            PitchDegrees = pitchDegrees;
            Side = side;
        }

        /// <summary>沿"远离目标"方向的水平后退量。</summary>
        public float Horizontal
            => Distance * MechMath.Cos(MechMath.DegreesToRadians(PitchDegrees));

        /// <summary>相对注视点锚的垂直抬升量。</summary>
        public float Vertical
            => Distance * MechMath.Sin(MechMath.DegreesToRadians(PitchDegrees));

        public static CameraArm Blend(CameraArm a, CameraArm b, float t)
        {
            float k = MechMath.Clamp(t, 0f, 1f);
            return new CameraArm(
                a.Distance + (b.Distance - a.Distance) * k,
                a.PitchDegrees + (b.PitchDegrees - a.PitchDegrees) * k,
                a.Side + (b.Side - a.Side) * k);
        }
    }

    /// <summary>
    /// 镜头手感的**纯数学**（可断言）。
    ///
    /// 为什么放模拟层目录：和 `LockCameraSolver` / `FrameClock` 同一个理由 ——
    /// 「阻尼多少秒」「俯角几度」「震动多久」这些能写成纯函数，就该能在 2 秒的 fast 层被钉死；
    /// 只能留在表现层的话，它们就只剩"我上机看着还行"这一种证据。
    ///
    /// 全部公式来自 项目私有标定文档（不入库） 的本家标定锚点：
    ///   Near 46.13° / Far 16.4°（两套机位插值）、锚高 0.83、
    ///   三视角构型（正常/仰视/俯视）、水平阻尼 0.05s / 垂直 0.02s、
    ///   滚转 Near 10° / Far 5°、回正 2s 且延迟 0.165s、震动 10 档。
    /// </summary>
    public static class CameraFeel
    {
        /// <summary>平面速度 → 档位。分界值可调，默认按本项目的 Walk/Boost/Step 标定。</summary>
        public static CameraMoveTier TierFor(float planarSpeed, SimConfig cfg)
        {
            float s = MechMath.Abs(planarSpeed);

            if (s < cfg.CameraTierLowSpeed) return CameraMoveTier.Idle;
            if (s < cfg.CameraTierMidSpeed) return CameraMoveTier.Low;
            if (s < cfg.CameraTierHighSpeed) return CameraMoveTier.Mid;
            return CameraMoveTier.High;
        }

        /// <summary>档位 → 响应速度（本家 MoveSpeed 口径：越大跟得越紧）。</summary>
        public static float ResponseSpeed(CameraMoveTier tier, SimConfig cfg)
        {
            switch (tier)
            {
                case CameraMoveTier.Idle: return cfg.CameraResponseIdle;
                case CameraMoveTier.Low: return cfg.CameraResponseLow;
                case CameraMoveTier.Mid: return cfg.CameraResponseMid;
                default: return cfg.CameraResponseHigh;
            }
        }

        /// <summary>
        /// 响应速度 → `SmoothDamp` 平滑时间（秒）。
        /// 两者互为倒数在本家自洽：基础响应 20 ↔ 水平阻尼 0.05s。所以 1/response 不是拍脑袋。
        /// </summary>
        public static float PositionSmoothTime(CameraMoveTier tier, SimConfig cfg)
            => 1f / MechMath.Max(0.01f, ResponseSpeed(tier, cfg));

        /// <summary>平面速度直接算平滑时间（表现层每帧只需要这一句）。</summary>
        public static float PositionSmoothTimeForSpeed(float planarSpeed, SimConfig cfg)
            => PositionSmoothTime(TierFor(planarSpeed, cfg), cfg);

        /// <summary>
        /// 按机体状态选择垂直跟随阻尼：着地硬直期间用更柔和的 `CameraLandingVerticalDamping`，
        /// 让角色在画面内自然下沉而不带相机点头（EXVS2IB 过热着地实测）。
        /// </summary>
        public static float VerticalFollowDampingFor(FighterState state, SimConfig cfg)
            => state == FighterState.Land
                ? MechMath.Max(cfg.CameraFollowDampingVertical, cfg.CameraLandingVerticalDamping)
                : cfg.CameraFollowDampingVertical;

        /// <summary>
        /// 横移速度 → 相机侧向弹性滞后目标量（米，相机右向为正）。
        /// 方向与横移速度**相反**：向右 BD 时相机略滞后在左侧，自机顺势推出到画面中偏右（+7%），
        /// 锁定目标微偏左，减速后平滑回正。
        /// </summary>
        public static float LateralLagTarget(float lateralSpeed, SimConfig cfg)
        {
            float cap = MechMath.Max(0f, cfg.CameraLateralLagMax);
            if (cap <= 0f) return 0f;

            float reference = MechMath.Max(1f, cfg.BoostSpeed);
            float t = MechMath.Clamp(lateralSpeed / reference, -1f, 1f);
            return -t * cap;
        }

        // =====================================================================
        // 构型：Near ↔ Far × 正常 ↔ 仰视/俯视
        // =====================================================================

        /// <summary>
        /// 两机分离 → Near/Far 构型混合比（0 = 近身构型，1 = 远距构型）。
        /// 本家没给切换阈值，这里用我方推定的 `CameraRigFarSeparation`（见 项目私有标定文档 待定项）。
        /// </summary>
        public static float RigBlend(float separation, SimConfig cfg)
        {
            float near = cfg.LockCameraReferenceSeparation;
            float far = MechMath.Max(near + 0.01f, cfg.CameraRigFarSeparation);
            return MechMath.Clamp((separation - near) / (far - near), 0f, 1f);
        }

        /// <summary>
        /// 目标高差 → 仰视/俯视混合比（−1 = 目标远在下方 → 俯视构型；+1 = 远在上方 → 仰视构型）。
        /// 分母是本家的 `MaxLookUpHeight`：Near 3、Far 30（远距时阈值放大 10 倍），随构型插值。
        /// </summary>
        public static float LookBlend(float heightDelta, float rigBlend, SimConfig cfg)
        {
            float maxLook = MechMath.Lerp(cfg.CameraMaxLookUpHeightNear, cfg.CameraMaxLookUpHeightFar, rigBlend);
            if (maxLook <= 1e-3f) return 0f;
            return MechMath.Clamp(heightDelta / maxLook, -1f, 1f);
        }

        /// <summary>
        /// 解出一套机位：先按高差在"正常 / 俯视 / 仰视"之间插值，再按分离距离在 Near/Far 之间插值。
        ///
        /// 顺序不能反：本家的仰视/俯视是**每套 Near/Far 各自的一组** Position，
        /// 所以必须先在同一套里选视角，再跨套插值。
        /// 插值在"长度 + 仰角"空间做（见 `CameraArm` 的注释），所以两条都是单调的。
        /// </summary>
        public static CameraArm RawArmFor(float separation, float heightDelta, SimConfig cfg)
        {
            float rigBlend = RigBlend(separation, cfg);
            float lookBlend = LookBlend(heightDelta, rigBlend, cfg);

            CameraArm near = ComposeArm(
                CameraReference.NearNormal, CameraReference.NearLookDown, CameraReference.NearLookUp,
                lookBlend, cfg);
            if (cfg.CameraMaxNormalPitchDegrees > 0f && lookBlend >= 0f && near.PitchDegrees > cfg.CameraMaxNormalPitchDegrees)
            {
                near = new CameraArm(near.Distance, cfg.CameraMaxNormalPitchDegrees, near.Side);
            }
            CameraArm far = ComposeArm(
                CameraReference.FarNormal, CameraReference.FarLookDown, CameraReference.FarLookUp,
                lookBlend, cfg);

            return CameraArm.Blend(near, far, rigBlend);
        }

        /// <summary>
        /// 完整的臂解算 = 原始构型 + 三条后处理：
        ///   ① 贴脸拉远（本家没有这一条，是我方 §5.4 的要求：两人都要在画面里）；
        ///   ② 斜距钳在 [MinDistance, MaxDistance]（2.5m 硬规则的作用点）；
        ///   ③ 相机不许穿地（仰视构型的 Up 是负的，压到地面以下会被地面挡住）。
        /// </summary>
        public static CameraArm ArmFor(float separation, float heightDelta, SimConfig cfg)
            => Resolve(RawArmFor(separation, heightDelta, cfg), separation, heightDelta, cfg);

        /// <summary>单套构型 → 臂（不做任何后处理）。</summary>
        public static CameraArm RawArm(CameraRig rig, SimConfig cfg)
        {
            float relUp = rig.Up - cfg.LockCameraAnchorHeight;
            float back = MechMath.Max(0.05f, rig.Back);

            return new CameraArm(
                MechMath.Sqrt(back * back + relUp * relUp),
                MechMath.RadiansToDegrees(MechMath.Atan2(relUp, back)),
                rig.Side);
        }

        /// <summary>后处理：臂长缩放、贴脸拉远、正常视角俯角封顶、斜距钳制、穿地保护。</summary>
        public static CameraArm Resolve(CameraArm raw, float separation, SimConfig cfg)
            => Resolve(raw, separation, 0f, cfg);

        public static CameraArm Resolve(CameraArm raw, float separation, float heightDelta, SimConfig cfg)
        {
            float nearPull = separation < cfg.LockCameraReferenceSeparation
                ? (cfg.LockCameraReferenceSeparation - separation) * cfg.LockCameraNearPullPerMeter
                : 0f;

            // 贴脸拉远要封顶：不封顶的话 BD 冲向目标会把镜头一路推开 4 米以上（"飞出去"），
            // 越过目标后又立刻收回（"突然回正"）。上限见 SimConfig 的说明。
            float pullCap = MechMath.Max(0f, cfg.LockCameraNearPullMax);
            if (nearPull > pullCap) nearPull = pullCap;

            float scale = cfg.CameraDistanceScale > 0.05f ? cfg.CameraDistanceScale : 1f;
            float distance = MechMath.Clamp(raw.Distance * scale + nearPull,
                cfg.LockCameraMinDistance, cfg.LockCameraMaxDistance);

            // 高度 = 锚高 + distance × sin(pitch) ≥ CameraMinHeightAboveGround
            //   → sin(pitch) ≥ (最小离地 − 锚高) / distance
            float pitch = raw.PitchDegrees;
            float minSin = (cfg.CameraMinHeightAboveGround - cfg.LockCameraAnchorHeight)
                           / MechMath.Max(1e-3f, distance);
            if (minSin > -1f && minSin < 1f)
            {
                float minPitch = MechMath.RadiansToDegrees(MechMath.Asin(minSin));
                if (pitch < minPitch) pitch = minPitch;
            }

            return new CameraArm(distance, pitch, raw.Side);
        }

        private static CameraArm ComposeArm(CameraRig normal, CameraRig lookDown, CameraRig lookUp,
            float lookBlend, SimConfig cfg)
        {
            CameraArm n = RawArm(normal, cfg);

            if (lookBlend >= 0f)
            {
                // 目标在上方 → 相机往下压（本家 Near.LookUp 的 Up 是 −4.38，压到地面以下）
                return CameraArm.Blend(n, RawArm(lookUp, cfg), lookBlend);
            }

            // 目标在下方 → 相机往上抬、往前压（本家 Near.LookDown = (1.0, 7.17, −2.17)）
            return CameraArm.Blend(n, RawArm(lookDown, cfg), -lookBlend);
        }

        // =====================================================================
        // 跟随：极坐标
        // =====================================================================

        /// <summary>
        /// **极坐标跟随的一步**：把相机相对锚点的水平偏移 `curRel` 朝 `desRel` 逼近，
        /// 拆成"方位角"与"半径"两个量分别处理 —— 方位角指数逼近后再被 `maxTurnRadians` 卡住。
        ///
        /// 为什么不用直角插值（直接 lerp 两个点）：切目标、或者对手从身边绕到背后时，
        /// "远离目标"的方向会**翻转 180°**，直角插值会让相机沿一条直线**穿过玩家身体**
        /// （半径一路掉到 0 再涨回来）。极坐标是绕弧走，半径基本不变，构图不塌。
        /// 这条差别在 `OrbitStepDoesNotCutThroughThePivot` 里被钉住了。
        ///
        /// 坐标口径：`Vec2` 的 (X, Y) 对应水平面上的两个轴，与 Unity 的 (x, z) 一一对应。
        /// </summary>
        public static Vec2 OrbitStep(Vec2 curRel, Vec2 desRel, float k, float maxTurnRadians)
        {
            float kk = MechMath.Clamp(k, 0f, 1f);

            float curYaw = MechMath.Atan2(curRel.X, curRel.Y);
            float desYaw = MechMath.Atan2(desRel.X, desRel.Y);
            float delta = MechMath.DeltaAngle(curYaw, desYaw);

            float turn = MechMath.Clamp(delta * kk, -maxTurnRadians, maxTurnRadians);
            float yaw = curYaw + turn;

            float radius = MechMath.Lerp(curRel.Length, desRel.Length, kk);

            return new Vec2(radius * MechMath.Sin(yaw), radius * MechMath.Cos(yaw));
        }

        /// <summary>把目标方向从期望悬臂的坐标系转到实际悬臂，保留构型的侧移角。</summary>
        public static Vec2 AimAlongOrbit(Vec2 aim, Vec2 plannedArm, Vec2 actualArm)
        {
            if (actualArm.SqrLength < 1e-8f || plannedArm.SqrLength < 1e-8f) return aim;
            float yaw = MechMath.Atan2(actualArm.Y, actualArm.X) - MechMath.Atan2(plannedArm.Y, plannedArm.X);
            return aim.Rotate(yaw);
        }

        // =====================================================================
        // 注视点
        // =====================================================================

        /// <summary>
        /// 注视点权重（在"自己身上的锚点"与"目标胸口"之间的插值量）。
        ///
        /// 本家的 Near.AimPoint 是**固定**在自己身上的（权重 0），这样机身永远落在画面同一位置；
        /// 但纯 0 在两机远离时会让目标掉出画面。所以这里按分离距离从近战权重升到远战权重：
        /// 近战看自己周围（本家形态），远战把目标拉进画（我方必需，否则看不见对手）。
        /// </summary>
        public static float LookAtWeightForSeparation(float separation, SimConfig cfg)
        {
            float near = MechMath.Max(0f, cfg.LockCameraLookAtNearSeparation);
            float far = MechMath.Max(near + 0.01f, cfg.LockCameraLookAtFarSeparation);
            float t = MechMath.Clamp((separation - near) / (far - near), 0f, 1f);
            return MechMath.Lerp(cfg.LockCameraLookAtTargetWeight, cfg.LockCameraLookAtMaxWeight, t);
        }

        // =====================================================================
        // 滚转
        // =====================================================================

        /// <summary>当前构型下的滚转上限（度）：本家 Near 10 / Far 5，按构型插值。</summary>
        public static float RollMaxFor(float rigBlend, SimConfig cfg)
            => MechMath.Lerp(cfg.CameraRollMaxDegreesNear, cfg.CameraRollMaxDegreesFar,
                MechMath.Clamp(rigBlend, 0f, 1f));

        /// <summary>
        /// 横移速度 → 目标滚转角（度）。本家只给了上限，没给映射曲线；
        /// 这里按"横移速度 / 高速分界"线性取，方向符号**待看图确认**。
        /// </summary>
        public static float RollDegreesFor(float lateralSpeed, float rigBlend, SimConfig cfg)
        {
            float reference = MechMath.Max(1f, cfg.CameraTierHighSpeed);
            float t = MechMath.Clamp(lateralSpeed / reference, -1f, 1f);
            return -t * RollMaxFor(rigBlend, cfg);
        }

        /// <summary>
        /// 滚转跟随（冲刺中）：**指数逼近**目标角，时间常数 `CameraRollFollowTime`。
        ///
        /// 不用"限速逼近"（每帧最多走 X 度）：限速在启动瞬间速度从 0 直接跳到满速，
        /// 观感是"镜头啪一下歪过去"。指数逼近的速度与距离成正比，起手自然、落位也不会过冲。
        /// </summary>
        public static float RollFollowStep(float current, float target, float deltaSeconds, SimConfig cfg)
        {
            if (deltaSeconds <= 0f) return current;

            float tau = MechMath.Max(0.001f, cfg.CameraRollFollowTime);
            float k = 1f - MechMath.Exp(-deltaSeconds / tau);
            return current + (target - current) * k;
        }

        /// <summary>
        /// 滚转回正（冲刺结束后）—— **幂等**：给定"冲刺结束那一刻的角度"，直接算出此刻应有的角度。
        ///
        /// 曲线用 smoothstep `t²(3−2t)`，两端导数都是 0：
        ///   - 延迟期结束时**速度从 0 平滑起步**，不是"卡住不动、然后突然开始转"
        ///   - 到点时时**速度平滑归零**，不是"转着转着咔一下停住"
        ///
        /// 旧实现是"延迟期完全不动 + 剩余时间线性回正"：两端都有一阶突变，
        /// 上机反馈的"BD 落地后回正太突兀"就是它。线性还有个隐患 ——
        /// 跨过终点那一帧直接 `return 0`，roll 会从一个非零值瞬间跳到 0。
        ///
        /// 幂等的好处：不依赖前一帧、不累积误差，掉帧也不会改变回正进度。
        /// </summary>
        public static float RollRevertAt(float rollAtDashEnd, float secondsSinceDashEnd, SimConfig cfg)
        {
            float delay = cfg.CameraRollRevertDelay;
            if (secondsSinceDashEnd <= delay) return rollAtDashEnd; // 延迟期：严格保持那一刻的姿态

            float duration = MechMath.Max(0.01f, cfg.CameraRollRevertDuration);
            float t = MechMath.Clamp((secondsSinceDashEnd - delay) / duration, 0f, 1f);

            float w = t * t * (3f - 2f * t); // smoothstep
            return rollAtDashEnd * (1f - w);
        }

        // =====================================================================
        // 垂直偏移（Rise / Fall 的 ZOffset）
        // =====================================================================

        /// <summary>
        /// 指数逼近（时间常数 `tau`）：`1 − e^(−dt/τ)`。滚转、垂直偏移、FOV 都用它，
        /// 统一一处实现，免得每处各写一遍 `1 - exp(...)` 而参数口径不一致。
        /// </summary>
        public static float DampTowards(float current, float target, float deltaSeconds, float tau)
        {
            if (deltaSeconds <= 0f) return current;
            float k = 1f - MechMath.Exp(-deltaSeconds / MechMath.Max(0.001f, tau));
            return current + (target - current) * k;
        }

        /// <summary>
        /// 垂直速度 → 额外的镜头上抬量（米）。
        ///
        /// 本家 Near 的 Rise / Fall 都是 10（同向同量），**Far 的 Fall 是 15**（比 Rise 多一半）：
        /// 远距离下落时抬得更狠。单位未定，所以只按每 (m/s) 的比例缩放。
        ///
        /// ⚠ 这个量**必须再经一道时间平滑**才能用（见 `SimConfig.CameraRiseOffsetSmoothTime`）：
        /// 落地瞬间 `VerticalSpeed` 被清零，这里会从 0.5~1.2m 一帧归零 —— 相机就会"砸下去"。
        /// </summary>
        public static float VerticalOffsetFor(float verticalSpeed, float rigBlend, SimConfig cfg)
        {
            float blend = MechMath.Clamp(rigBlend, 0f, 1f);
            float fallScale = MechMath.Lerp(
                CameraReference.NearFallZOffset / CameraReference.NearRiseZOffset,
                CameraReference.FarFallZOffset / CameraReference.FarRiseZOffset,
                blend);

            float factor = verticalSpeed >= 0f
                ? cfg.CameraRiseOffsetPerMeterPerSecond
                : cfg.CameraRiseOffsetPerMeterPerSecond * fallScale;

            return MechMath.Abs(MechMath.Clamp(verticalSpeed, -60f, 60f)) * factor;
        }

        // =====================================================================
        // 震动
        // =====================================================================

        /// <summary>震动档位 → 震动形状（1..10，超出范围钳到端点，0 或负 = 无震动）。</summary>
        public static CameraShakeSpec ShakeSpec(int level, SimConfig cfg)
        {
            if (level <= 0) return new CameraShakeSpec(0f, 0f, 0f);
            return ShakeSpecFrom(level, cfg.CameraShakeSize, cfg.CameraShakeZSize, cfg.CameraShakeDuration);
        }

        /// <summary>震动档位 → 形状（直接读标定原表；表现层没拿到 SimConfig 时用这个）。</summary>
        public static CameraShakeSpec ShakeSpec(int level)
        {
            if (level <= 0) return new CameraShakeSpec(0f, 0f, 0f);
            return ShakeSpecFrom(level, CameraReference.ShakeSize, CameraReference.ShakeZSize,
                CameraReference.ShakeDuration);
        }

        private static CameraShakeSpec ShakeSpecFrom(int level, float[] sizes, float[] zSizes, float[] durations)
        {
            int count = Min3(sizes == null ? 0 : sizes.Length,
                zSizes == null ? 0 : zSizes.Length,
                durations == null ? 0 : durations.Length);
            if (count == 0) return new CameraShakeSpec(0f, 0f, 0f);

            int i = MechMath.ClampInt(level, 1, count) - 1;
            return new CameraShakeSpec(sizes[i], zSizes[i], durations[i]);
        }

        /// <summary>
        /// 震动衰减权重：1 → 0 的剩余强度。本家给了每档的四条动画曲线，但没给解析式；
        /// 这里用二次衰减（(1−t)²）—— 打击反馈要"一下就散"，线性尾音太长。**推定值**。
        /// </summary>
        public static float ShakeFalloff(float elapsed, float duration)
        {
            if (duration <= 0f) return 0f;
            float t = MechMath.Clamp(elapsed / duration, 0f, 1f);
            float remain = 1f - t;
            return remain * remain;
        }

        private static float MoveTowards(float current, float target, float maxDelta)
        {
            float delta = target - current;
            if (MechMath.Abs(delta) <= maxDelta) return target;
            return current + MechMath.Sign(delta) * maxDelta;
        }

        private static int Min3(int a, int b, int c)
        {
            int m = a < b ? a : b;
            return m < c ? m : c;
        }
    }
}
