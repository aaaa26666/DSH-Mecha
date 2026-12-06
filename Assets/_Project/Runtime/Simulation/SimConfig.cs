using System;

namespace DSH.Simulation
{
    /// <summary>
    /// 模拟层参数的单一数据源（C5）。纯 C#：ScriptableObject 只能在引擎层，
    /// 由表现层把 SO 里的值灌进这里，模拟层自己不认引擎（C1）。
    ///
    /// 数值来源标注：
    ///   S5.2   = docs/PROCESS.md §5.2 的本家锚点（可偏离，但偏离必须按 C12 留改前/改后实测）
    ///   [待填] = 需人工给最终值，这里只是能跑起来的初值，不是定案
    ///
    /// 运行期只读：只在装配时写一次。
    /// 刻意未做：编译期不可变（C# 9 + netstandard2.1 没有 init-only setter，见变更记录）。
    /// </summary>
    public sealed class SimConfig
    {
        /// <summary>浮点比较容差。气槽按 100 制分 6–8 次扣完，不留容差会出现"差了 4e-6 就用不了"。</summary>
        public const float Epsilon = 1e-4f;

        // ===== 时间 =====
        /// <summary>逻辑帧率，固定 60Hz（C2）。</summary>
        public int LogicFrameRate = MechMath.LogicFrameRate;

        // ===== 输入（S5 候选区间）=====
        /// <summary>输入缓冲窗口（帧）。S5.2 锚点 8F（≈133ms），候选 6–12F。</summary>
        public int InputBufferFrames = 8;

        /// <summary>双击方向窗口（帧）。S5.2 候选 8–12F。</summary>
        public int DoubleTapWindowFrames = 10;

        // ===== 地面 / 空中移动（[待填] 初值，单位 m/s 与 m/s²）=====
        public float WalkSpeed = 6f;
        public float BoostSpeed = 22f;
        public float StepSpeed = 30f;

        /// <summary>起跳瞬间的垂直初速（m/s）。[待填]</summary>
        public float JumpSpeed = 14f;

        /// <summary>
        /// 长按跳跃维持的恒定垂直速度（m/s）。S5.2：长按至过热 ≈2.5 秒（150F），
        /// 这 2.5 秒必须是"持续升空"，不是只烧气不爬升。
        /// 松开或过热后不再抬升，重力接管。[待填]
        /// </summary>
        public float JumpHoldSpeed = 10f;

        /// <summary>
        /// 空中蹬踏（空中跳）一次的气槽成本。**只要气槽有余量，空中任何时刻按跳都能再抬一次**
        /// （`PROCESS.md` §10 v2.5），
        /// 所以限流完全落在这条成本上 —— 数值太小就是"免费无限飞"，太大就是"按了跟没按一样"。
        /// 参考量级：一次 BD = 满槽 ÷ 6 ≈ 16.7，长按 2.5 秒烧空全槽。初值取 8（满槽约 12 次）。
        /// [待填] —— 属手感项，上机连点几次再定。
        /// </summary>
        public float AirJumpCost = 8f;

        public float Gravity = 45f;

        /// <summary>BD 转向率（度/帧）。S5.2 锚点：60°/帧，180° 掉头 3 帧。</summary>
        public float BoostTurnDegreesPerFrame = 60f;

        /// <summary>
        /// BD 起手的垂直初速（m/s）：地面 BD 会**离地**滑行一小段（本家除地走机外都这样）。
        /// 这样"着地硬直"才有真实来源 —— 它来自落地事件，而不是 BD 结束时硬加。[待填]
        /// </summary>
        public float BoostDashLiftSpeed = 5f;

        /// <summary>
        /// BD 期间的重力系数。小于 1 才能"飘"得起来；取 1 会立刻掉回地面、
        /// 变成贴地蹭（观感上就是没有离地）。[待填]
        /// </summary>
        public float BoostDashGravityScale = 0.6f;

        /// <summary>
        /// BD 期间的悬停高度（米）：按住就持续喷射，所以不能掉回地面变成"贴地蹭"。
        /// 低于这个高度就顶住，看起来是低空悬浮推进。[待填]
        /// </summary>
        public float BoostDashHoverHeight = 0.35f;

        // ===== BD 速度曲线（本机标定确认，见 项目私有标定文档（不入库） §6）=====
        //
        // 本家公式（标定 ✅）：speed = clamp(base + thrust × rem, floor, ceiling)
        //   base=4.0、thrust=0.4、ceiling=6.0 → ceiling = 1.5 × base、thrust = 0.1 × base
        //   rem 从 60 递减 → 前 55 帧恒在 ceiling，最后 5 帧线性回落到 base
        // 即：**起步瞬间就顶到最高速，加速过程 0 帧，只有尾部回落**。
        // 绝对速度值没有公开单位，所以这里只套**比例与形状**，绝对值仍用我方 BoostSpeed。

        /// <summary>一个推进段的帧数（本家帧窗口上界 60）。设为 0 = 不分段，全程恒速。</summary>
        public int BoostDashSegmentFrames = 60;

        /// <summary>段尾回落帧数（本家最后 5 帧）。</summary>
        public int BoostDashSpeedDropFrames = 5;

        /// <summary>回落到的最低速相对上限的比例（本家 base/ceiling = 4.0/6.0）。</summary>
        public float BoostDashBaseSpeedRatio = 4f / 6f;

        /// <summary>
        /// BD 收尾滑行段（`FighterState.DashEnd`）的帧数。
        /// 本家 `dash_end` 实测 **0.8s = 24F**（项目私有标定文档（不入库） §3，动画资源直读）。
        /// 这一段里水平速度从 `BoostDashBaseSpeedRatio × BoostSpeed` 线性衰减到 0，
        /// **能被再喷 BD / 接射击格斗取消**，但前 `BoostDashNoStepFrames` 帧不能 Step。
        /// 设为 0 = 关闭收尾段（松手即回 Idle/Fall，回到旧行为）。
        /// </summary>
        public int BoostDashEndFrames = 24;

        /// <summary>行走转向率（度/帧）。[待填]</summary>
        public float WalkTurnDegreesPerFrame = 24f;

        // ===== 各状态持续帧数 =====
        /// <summary>Step 位移帧数。[待填]</summary>
        public int StepFrames = 16;

        /// <summary>Step 无敌帧（本家 Step 有无敌）。[待填]</summary>
        public int StepInvulnerableFrames = 10;

        /// <summary>地面 Step 的收招硬直（S5.2：地面 Step 不花气，花硬直）。[待填]</summary>
        public int GroundStepRecoveryFrames = 8;

        /// <summary>倒地时长缺省值（招式 down=0 时用）。[待填]</summary>
        public int DefaultDownFrames = 40;

        /// <summary>起身无敌帧。[待填]</summary>
        public int GetUpInvulnerableFrames = 20;

        /// <summary>觉醒持续帧数（阶段 3 接觉醒槽后再定）。[待填]</summary>
        public int AwakenFrames = 480;

        // ===== 气槽（S6：100 制）=====
        /// <summary>满槽量纲。S5.2：100 制，便于按比例表达"几次 BD"。</summary>
        public float MaxBoost = 100f;

        /// <summary>按住 BD 的消耗速率（槽/秒）。S5.2：按住至过热 ≈4.3 秒（258F），100 ÷ 4.3 ≈ 23.3。</summary>
        public float BoostHoldDrainPerSecond = 23.3f;

        /// <summary>长按跳跃的消耗速率（槽/秒）。S5.2：≈2.5 秒（150F）至过热，100 ÷ 2.5 = 40。</summary>
        public float JumpHoldDrainPerSecond = 40f;

        /// <summary>过热后的回气速率（槽/秒）。[待填]</summary>
        public float OverheatRecoverPerSecond = 20f;

        /// <summary>
        /// 后 BD 次数惩罚系数（第 n 次 ×(8/7)ⁿ 递增）。S5.2 锚点 8/7。
        ///
        /// **已接线**（本批）：连续后向 BD 的第 n 次起手成本 = 基础成本 × `Pow(该系数, n)`，
        /// 于是满槽 8 回会变成 7 回 —— 与本家「后 BD 少 1 回」的实测一致。
        /// 非后向 BD 或落地即清零 streak（惩罚只惩罚"一直往后退"）。
        /// </summary>
        public float BackBoostPenaltyStep = 8f / 7f;

        /// <summary>后 BD 速度衰减。S5.2 锚点 ×0.90。</summary>
        public float BackBoostSpeedScale = 0.90f;

        /// <summary>Step 消耗相对 BD 的倍率。S5.2：Step ≈ BD × 1.2，满槽约 5 次。</summary>
        public float StepCostRatio = 1.2f;

        // ===== 着地硬直（本家实测，见 项目私有标定文档（不入库） §2）=====
        /// <summary>
        /// 残量充足时的着地硬直（「橙着地」）。本家实测 ≈0.43s ≈ <b>26F</b>。
        /// 注：早先按「≥半槽 20F」估的值已被实测推翻。
        /// </summary>
        public int LandingStunShortFrames = 26;

        /// <summary>残量接近空时的着地硬直（「赤着地」）。本家实测 ≈0.46s ≈ <b>28F</b>。</summary>
        public int LandingStunNearEmptyFrames = 28;

        /// <summary>
        /// 过热着地硬直。本家实测 ≈0.7s ≈ <b>42F</b>。
        /// 注意：这是**着地硬直**；本家另有「过热状态下在空中飘 2 秒（GVS）/ 25 秒（EXVS2）即完全不能操作」的漂浮惩罚，
        /// 本项目阶段 2 不做。
        /// </summary>
        public int OverheatPenaltyFrames = 42;

        /// <summary>
        /// BD 结束后多少帧内不能 Step（「BD 硬直」）。本家约 0.2 秒 → <b>12F</b>。
        /// 主要作用是防「BD → 立刻 Step」无限闪避；空中 BD 结束时这条才真正生效。
        /// 置信度中等（单一中文源），见 项目私有标定文档（不入库） §2。
        /// </summary>
        public int BoostDashNoStepFrames = 12;

        // ===== 锁定与相机（S7 / S8 §5.4）=====
        //
        // S7 的**权重数值**仍是 [待填]：这里给的是"能跑起来、可被断言"的初值，
        // 不是定案。结构（强制锁定 / 切换 / 丢失 / 切回延迟）已定，见 docs/PROCESS.md §5.4 与 S7 行。

        /// <summary>锁定候选的最大距离（米）。超出视为不可锁（场地主战区 120m 时够用）。[待填]</summary>
        public float LockMaxDistance = 150f;

        /// <summary>切换优先级：视线夹角权重。夹角越正（越接近正前）越优先。[待填]</summary>
        public float LockAngleWeight = 0.6f;

        /// <summary>切换优先级：距离权重。越近越优先。[待填]</summary>
        public float LockDistanceWeight = 0.4f;

        /// <summary>
        /// 切回延迟（帧）：一次切换后多少帧内忽略再次切换键。
        /// 目的不是"手感延迟"，而是防连按把目标切花（S7 的"切回延迟"）。[待填]
        /// </summary>
        public int LockSwitchCooldownFrames = 6;

        /// <summary>
        /// 锁定丢失判定：相机→目标射线被完全遮挡多少帧后判丢失并切下一目标（§5.4）。
        /// 一帧就切会把"走过柱子"变成"疯狂换锁"。[待填]
        /// </summary>
        public int LockOcclusionGraceFrames = 8;

        /// <summary>方向型切换的锥形半角（度）：该锥内取夹角最接近的候选。[待填]</summary>
        public float LockStickConeDegrees = 60f;

        /// <summary>
        /// 锁定时机体朝向锁目标的收敛速度（度/帧）。不是瞬转 —— 瞬转看起来是"抽搐"。
        /// 只有招式 `lock_turn = 1` 的起手才允许瞬转（那是本家的"起手追尾"）。[待填]
        /// </summary>
        public float LockFacingTurnDegreesPerFrame = 30f;

        /// <summary>
        /// 锁定时是否把机体朝向压在瞄准轴上（移动不转身，输入相对瞄准坐标系）。
        /// true = 本家常见形态（锁定期间始终面向目标）；false = 退回"朝向随移动转"。
        /// 两种都能跑，属手感判断，**待上机拍板**。
        /// </summary>
        public bool LockHoldsFacing = true;

        /// <summary>目标胸口高度（米）：遮挡射线与相机注视点都打这里，不打脚底。</summary>
        public float ChestHeight = 1.2f;

        // ----- 相机（§5.4：SmoothDamp 维护距离、最小 2.5m、位置连续不弹跳）-----
        //
        // 构型不再由"一个俯角 + 一条基础距离"描述，而是由**本家六套机位**（Near/Far × 正常/仰视/俯视）
        // 按 (两机分离, 目标高差) 双线性插值得到 —— 那六个 (Up, Back, Side) 是三线性组，
        // 塞进一个个标量字段只会让它们对不上。原值在 `CameraReference`。

        /// <summary>锁定相机的最小斜距（§5.4 硬规则，不可低于）。</summary>
        public float LockCameraMinDistance = 2.5f;

        /// <summary>锁定相机的最大斜距（两机贴脸时拉远到的上限）。</summary>
        public float LockCameraMaxDistance = 14f;

        /// <summary>
        /// 基准分离距离（米）：<b>两个作用</b>——① 小于它开始"贴脸拉远"；② Near → Far 构型插值的起点。
        /// </summary>
        public float LockCameraReferenceSeparation = 10f;

        /// <summary>
        /// 近身贴脸时的拉远系数：每近 1m 把臂长加长多少米。
        /// 本家**没有这一条**（它的 Near 构型是固定 offset），是我方 §5.4"两人都要在画面里"的要求。
        /// </summary>
        public float LockCameraNearPullPerMeter = 0.45f;

        /// <summary>
        /// 完全切到 Far 构型的分离距离（米）。本家没给切换阈值（只给了 `Near.Distance = 0.001` /
        /// `Far.Distance = 40` 两个含义不明的值），这个数是我方推定的。
        /// </summary>
        public float CameraRigFarSeparation = 32f;

        /// <summary>
        /// 注视点锚高度（米，脚底起算）。本家 5.96 − 5.13 = <b>0.83</b>：
        /// 注视点钉在自己身上、比胸口还低一点，不跟着目标跑。
        /// （Near/Far 各有一套 `AimPointPosition`，Far 的向上 7.0 语义与 Near 冲突，
        ///   见 项目私有标定文档「未采用的本家值」—— 所以锚高统一走这一个字段。）
        /// </summary>
        public float LockCameraAnchorHeight = CameraReference.NearAnchorHeight;

        /// <summary>相机最低离地高度（米）：仰视构型想把机位压到地面以下时，压到这里为止。</summary>
        public float CameraMinHeightAboveGround = 0.6f;

        /// <summary>Near 构型的仰视阈值（米）：目标高出自己这么多就切到仰视构型。本家 3。</summary>
        public float CameraMaxLookUpHeightNear = CameraReference.NearMaxLookUpHeight;

        /// <summary>Far 构型的仰视阈值：本家 **30**（远距时放大 10 倍，不会因为一点高差就换构型）。</summary>
        public float CameraMaxLookUpHeightFar = CameraReference.FarMaxLookUpHeight;

        /// <summary>近战分离（米）：小于它时注视点基本钉在自己身上（本家形态）。</summary>
        public float LockCameraLookAtNearSeparation = 6f;

        /// <summary>远战分离（米）：大于它时注视点完全交给目标，保证目标不出画。</summary>
        public float LockCameraLookAtFarSeparation = 30f;

        /// <summary>近战时的注视点目标权重（0 = 只看自己）。取 0.12 而非 0：机身别正压画面中心。</summary>
        public float LockCameraLookAtTargetWeight = 0.12f;

        /// <summary>远战时的注视点目标权重（1 = 只看目标）。</summary>
        public float LockCameraLookAtMaxWeight = 0.75f;

        /// <summary>
        /// 单帧相机位移上限（米/帧）：切目标瞬间不允许一步跳过去（§5.4「速度不突变」）。
        /// 由表现层逐帧调用 LimitStep 生效。[待填]
        /// </summary>
        public float LockCameraMaxStepPerFrame = 1.2f;

        // ===== 镜头手感（标定锚点，见 项目私有标定文档（不入库））=====
        //
        // 这一段整体来自本家镜头配置 / `FreeCameraSetting` / `ShakeEffectSetting` 的
        // 序列化结构 导出值。**字段值高置信度，字段语义为本项目推定** —— 推定处逐条标注。

        // 注：本家还有 `FollowDampingTimeHorizontal = 0.05`，但它与 `MoveSpeed = 20` 是同一个数
        // （1/20 = 0.05）—— 高速档已经把它表达完了，所以这里不再单独存一个字段，
        // 免得出现两个"水平阻尼"互相打架。垂直方向没有这层重合，单独留字段。

        /// <summary>垂直跟随阻尼（秒）。本家 FollowDampingTimeVertical = 0.02：纵向比横向更快（不晃）。</summary>
        public float CameraFollowDampingVertical = CameraReference.FollowDampingVertical;

        /// <summary>注视点水平阻尼（秒）。本家 TowardDampingTimeHorizontal = 0.1。</summary>
        public float CameraLookAtDampingHorizontal = CameraReference.TowardDampingHorizontal;

        /// <summary>注视点垂直阻尼（秒）。本家 TowardDampingTimeVertical = 0.0：纵向零延迟。</summary>
        public float CameraLookAtDampingVertical = CameraReference.TowardDampingVertical;

        /// <summary>档位响应：静止（本家 MoveSpeed = 3.0）。数值越大跟得越紧，与 SmoothDamp 时间互为倒数。</summary>
        public float CameraResponseIdle = CameraReference.ResponseIdle;

        /// <summary>档位响应：低速（本家 1.0 —— 比静止时更惰性，低速小幅移动不该带动镜头）。</summary>
        public float CameraResponseLow = CameraReference.ResponseLow;

        /// <summary>档位响应：中速（本家 10.0）。</summary>
        public float CameraResponseMid = CameraReference.ResponseMid;

        /// <summary>
        /// 档位响应：高速（本家 20.0）。这个 20 同时就是 `FollowDampingTimeHorizontal = 0.05` 的倒数 ——
        /// 两个字段在本家指的是同一件事，所以我们只留这一处。
        /// </summary>
        public float CameraResponseHigh = CameraReference.ResponseHigh;

        /// <summary>
        /// 档位分界（平面速度 m/s）：低于它算静止。
        /// 分界值是**我方推定**（本家按"移动状态"切档，我们按速度切），标定依据是本项目的
        /// Walk 6 / Boost 22 / Step 30：让走路落在中速档（0.1s）、BD 落在高速档（0.05s）。
        /// </summary>
        public float CameraTierLowSpeed = 2f;

        /// <summary>档位分界：低于它算低速（本家 LowSpeedOffset 段，1.0 —— 最惰性的一档）。</summary>
        public float CameraTierMidSpeed = 4f;

        /// <summary>档位分界：低于它算中速（本家 MidSpeedOffset 段），之上为高速。</summary>
        public float CameraTierHighSpeed = 12f;

        /// <summary>
        /// 滚转上限（度）· <b>Near 构型</b>：本家 `Near.ZRotate.MaxAngle = 10`。
        /// 近战时横移的侧倾更明显 —— 距离越近，横移在画面上越"有一脚"。
        /// </summary>
        public float CameraRollMaxDegreesNear = CameraReference.NearRollMaxDegrees;

        /// <summary>滚转上限（度）· <b>Far 构型</b>：本家 `Far.ZRotate.MaxAngle = 5`（远距更克制）。</summary>
        public float CameraRollMaxDegreesFar = CameraReference.FarRollMaxDegrees;

        /// <summary>滚转回正时长（秒）。本家 ZRotateRevertDuration = 2.0。</summary>
        public float CameraRollRevertDuration = CameraReference.ZRotateRevertDuration;

        /// <summary>冲刺结束到开始回正的延迟（秒）。本家 DashEndZRotateRevertDelay = 0.165。</summary>
        public float CameraRollRevertDelay = CameraReference.DashEndZRotateRevertDelay;

        /// <summary>滚转跟随速度（度/秒）。**推定值**（本家只给了上限与回正时长）：0.11 秒转满 10°。</summary>
        public float CameraRollFollowDegreesPerSecond = 90f;

        /// <summary>
        /// 每 (m/s) 垂直速度带来的额外镜头上抬量（米）。
        /// 本家 `ZOffset` 单位未定（Rise 10 / Fall 10，Far 的 Fall 是 15），
        /// 所以这里按比例缩放；下落的额外倍数在 `CameraFeel.VerticalOffsetFor` 里按 Far 的 15/10 插值。
        /// </summary>
        public float CameraRiseOffsetPerMeterPerSecond = 0.1f;

        /// <summary>换锁过渡时长（秒）：本家 `SwitchDuration = 0.66`。本阶段由 `LimitStep` 承担，未直接使用。</summary>
        public float CameraSwitchDuration = CameraReference.SwitchDuration;

        /// <summary>镜头水平旋转上限（度/秒）。本家 RotateSpeed = 1080（转满一圈 0.33 秒）。</summary>
        public float CameraRotateDegreesPerSecond = CameraReference.RotateSpeed;

        /// <summary>震动十档强度（本家 ShakeEffectSetting _L1.._L10 的 Size：L7 = 1.0 最强，L8 = 0.02 最轻）。</summary>
        public float[] CameraShakeSize = (float[])CameraReference.ShakeSize.Clone();

        /// <summary>震动十档纵深分量（本家的 ZSize）。</summary>
        public float[] CameraShakeZSize = (float[])CameraReference.ShakeZSize.Clone();

        /// <summary>震动十档时长（秒：L10 = 0.033 最短，L6 = 0.6 最长）。</summary>
        public float[] CameraShakeDuration = (float[])CameraReference.ShakeDuration.Clone();

        // ===== 场地（S8 结构；阶段 2 只用到上限）=====
        /// <summary>空中小部队上限（S8：钳制在 60m）。</summary>
        public float CeilingHeight = 60f;

        /// <summary>
        /// 单次 BD 的气槽成本。S5.2 锚点：100 ÷ 8（Cost 3000）/ ÷7（2500）/ ÷6（2000、1500）。
        /// </summary>
        public float BaseBoostDashCost(int characterMilliCost)
        {
            switch (characterMilliCost)
            {
                case 3000: return MaxBoost / 8f;
                case 2500: return MaxBoost / 7f;
                default: return MaxBoost / 6f; // 2000 / 1500
            }
        }

        /// <summary>单次 Step 的气槽成本 = BD × 1.2（S5.2）。</summary>
        public float StepCostFor(float baseBoostDashCost) => baseBoostDashCost * StepCostRatio;

        /// <summary>
        /// 着地硬直：残量 ≥ 半槽 → 26F；半槽到空按二次曲线过渡到 28F；过热 → 42F。
        ///
        /// 曲线形状来自本家实测（见 项目私有标定文档（不入库） §2）：**残量从半槽掉到空，硬直只多约 2 帧**，
        /// 真正的跳变发生在"过热"那一下。所以这里把 span 压到 2F，而不是摊到 22F。
        /// </summary>
        public int LandingStunFrames(float remainingBoost, bool overheated)
        {
            if (overheated) return OverheatPenaltyFrames;

            float half = MaxBoost * 0.5f;
            if (remainingBoost >= half - Epsilon) return LandingStunShortFrames;

            float t = 1f - MechMath.Clamp(remainingBoost / half, 0f, 1f);
            int span = LandingStunNearEmptyFrames - LandingStunShortFrames;
            return LandingStunShortFrames + (int)(span * t * t + 0.5f);
        }
    }
}
