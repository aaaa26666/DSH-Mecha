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
        /// 空中蹬踏（空中跳）一次的气槽成本。**只要气槽有余量，空中任何时刻按跳都能再抬一次**。
        ///
        /// 本家复刻值 **4.8**（= `INERTIA_JUMP_COST`）：地面起跳扣 4，空中续跳扣 4.8
        /// —— 续跳略贵，因为它是"抵消当前下坠 + 再抬一次"，不是从零起跳。
        /// 这个数决定"空中能蹬几次"：约 100 ÷ 4.8 ≈ 20 次，实际受长按爬升的巡航消耗先截断。
        /// </summary>
        public float AirJumpCost = 4.8f;

        public float Gravity = 45f;

        /// <summary>自由升降时的水平巡航速度（m/s）和方向输入加速度（m/s²）。</summary>
        public float AirSteerSpeed = 6f;
        public float AirSteerAcceleration = 36f;

        /// <summary>
        /// 空中水平惯性衰减（m/s²）：BD 取消成跳时把 BD 的横向速度带进 `Jump` / `Fall`，
        /// 之后每帧按这个减速度衰减到 0。
        ///
        /// 取 20：BD 的 22 m/s 约 **1.1 秒**滑完 —— 这一段"飞出去"就是 BD→跳 的手感来源。
        /// 取太大会变成"原地拔高"（清零），取太小会变成"空中滑翔机"（一次 BD = 无限位移）。
        /// [待填] 属手感项。
        /// </summary>
        public float AirInertiaDeceleration = 20f;

        /// <summary>
        /// BD 取消成跳时继承的横向速度比例（1 = 全继承，0 = 清零）。
        /// 本家 BD→跳 是把冲量留着的，所以默认全继承；这里留参数只是为了"某个机体冲量小一点"这类特例。
        /// </summary>
        public float AirBoostDashInheritScale = 1f;

        /// <summary>BD 转向率（度/帧）。S5.2 锚点：60°/帧，180° 掉头 3 帧。</summary>
        public float BoostTurnDegreesPerFrame = 60f;

        /// <summary>
        /// BD 期间的**悬浮高度**（米）。两个作用：
        ///   ① 地面 BD 起手时把机体抬到这里（本家地面 BD 会离地，地走机除外，本项目不做地走机）；
        ///   ② 空中 BD 期间若高度低于它（贴地喷），顶在这里，不至于"贴地蹭"。
        ///
        /// 空中 BD **保持发起那一刻的高度**：BD 期间垂直方向不做积分（见 `FighterSim.Integrate`），
        /// 所以从 30m 起手就停在 30m，不会一边喷一边往下掉。[待填]
        /// </summary>
        public float BoostDashHoverHeight = 0.35f;

        // 注：这里**故意没有**"BD 期间重力系数 / 起手垂直初速"两个参数（2026-12-06 删除）。
        // 上一版用 gravityScale = 0.6 让 BD "飘着落"，结果是空中 BD 一边喷一边掉高度，
        // 观感上像"喷了个寂寞"。现在是硬规则：**BD 期间垂直速度为 0、高度不变**，
        // 没有可调的余地 —— 想要"边喷边掉"要用另一个状态去做，不要把这个系数加回来。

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
        /// BD **起手段**的帧数：这段时间里松手也**不会立刻结束**。
        ///
        /// 为什么要它：没有起手段时，点一下 Boost（一帧就松）会直接跳进收尾段，
        /// 一次 BD 只走 **3.2m** —— 玩家感受就是"喷了一下没动"。
        /// 标定数据里 `dash_start` 是 **10f @30fps = 0.333s**，换算到本项目 60Hz 就是 **20F**。
        /// 这一段是"喷出去"的主体，不能省。
        /// </summary>
        public int BoostDashStartFrames = 20;

        /// <summary>
        /// BD 收尾滑行段（`FighterState.DashEnd`）的帧数。
        /// 标定 `dash_end` = **24f @30fps = 0.8s**；本项目 60Hz → **48F**。
        ///
        /// ⚠ 这里曾经写成 24：把 30fps 的 24 帧直接当成 60fps 的 24 帧用了，
        /// 收尾段只有 0.4 秒（少一半），是"BD 距离太短"的第二个来源。
        /// **帧数在不同帧率之间不能直接抄，必须按秒换算。**
        /// 这一段里水平速度从 `BoostDashBaseSpeedRatio × BoostSpeed` 线性衰减到 0，
        /// **能被再喷 BD / 接射击格斗取消**，但前 `BoostDashNoStepFrames` 帧不能 Step。
        /// 设为 0 = 关闭收尾段（松手即回 Idle/Fall，回到旧行为）。
        /// </summary>
        public int BoostDashEndFrames = 48;

        /// <summary>行走转向率（度/帧）。[待填]</summary>
        public float WalkTurnDegreesPerFrame = 24f;

        // ===== 各状态持续帧数 =====
        /// <summary>Step 位移帧数。[待填]</summary>
        public int StepFrames = 16;

        /// <summary>虹 Step 后可重新起格的最短位移帧数。普通 Step 仍查 CancelRules。</summary>
        public int RainbowMeleeOpenFrame = 3;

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

        // ===== 气槽（S6：100 制，按本家复刻规格）=====
        /// <summary>满槽量纲。百分比制 0–100，便于按比例表达"几次 BD"。</summary>
        public float MaxBoost = 100f;

        /// <summary>
        /// BD 起跳的**固定成本**（点按那一刻先扣）。
        /// 本家：起跳先扣 4，然后按住的部分走 `JumpHoldDrainPerSecond` 消耗剩下的 96。
        /// 余额不足时按剩余扣（"有气就能跳"），扣光即过热。
        /// </summary>
        public float JumpCost = 4f;

        /// <summary>
        /// BD 巡航的**总时长**（秒）：按住到过热 ≈4.3 秒。全机共通，不是每机的参数。
        /// 实际速率由 `BoostSustainPerSecond` 从"扣除起手成本后剩下的量 ÷ 剩余时长"反推 ——
        /// 所以不同 Cost 的机体按住总时长一致，但每秒速率不同（起手成本大的机体巡航稍快）。
        /// </summary>
        public float BoostSustainTotalSeconds = 4.3f;

        /// <summary>
        /// BD 起手后**不收巡航费**的帧数。本家 12F。
        /// 从 4.3 秒的总时长里要扣掉这一段，否则实际按住时长会短于 4.3 秒。
        /// </summary>
        public int BoostDashMinFrames = 12;

        /// <summary>
        /// 长按跳跃的**总时长**（秒）：≈2.5 秒至过热，全机共通。
        /// 速率由 `JumpHoldDrainPerSecond` 从（满槽 − 起跳成本）÷ 总时长反推。
        /// </summary>
        public float JumpHoldTotalSeconds = 2.5f;

        /// <summary>
        /// 长按跳跃的消耗速率（槽/秒）= (满槽 − 起跳成本) ÷ 2.5 秒 = **38.4**。
        /// 起跳已经先扣了 `JumpCost`，所以这里只用剩下的部分算速率 ——
        /// 否则"起跳 4 + 按住 2.5 秒"会比本家提前过热。
        /// </summary>
        public float JumpHoldDrainPerSecond => (MaxBoost - JumpCost) / MechMath.Max(0.01f, JumpHoldTotalSeconds);

        /// <summary>
        /// 按住 BD 的巡航速率（槽/秒），**按机体 Cost 分档**：
        /// `(满槽 − 该机 BD 起手成本) ÷ (4.3×60 − 12 帧)`，再换算成每秒。
        ///   Cost 2000：起手 16.67 → **20.3/s**
        ///   Cost 3000：起手 12.50 → **21.3/s**
        /// 统一取 23.3 是错的：那是"满槽 ÷ 4.3"，没扣起手成本、也没扣不收费的 12 帧。
        /// </summary>
        public float BoostSustainPerSecond(int characterMilliCost)
        {
            float bdCost = BaseBoostDashCost(characterMilliCost);
            float frames = BoostSustainTotalSeconds * MechMath.LogicFrameRate - BoostDashMinFrames;
            if (frames <= 1f) return 0f;
            return (MaxBoost - bdCost) / frames * MechMath.LogicFrameRate;
        }

        /// <summary>过热后的回气速率（槽/秒）。[待填]</summary>
        public float OverheatRecoverPerSecond = 20f;

        /// <summary>防御（举盾）期间持续消耗气槽的速率（槽/秒）：25/s ≈ 满槽维持 4 秒至过热。</summary>
        public float GuardDrainPerSecond = 25f;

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

        // ===== 着地硬直（本家复刻：二次函数，半槽以上恒定最短）=====
        //
        // 公式：hot 或残量 0 → 42F；残量 ≥ 半槽 → 20F；否则 round(20 + 22·t²)，t = (0.5 − ratio) / 0.5
        //
        // 实测锚点（本家逐档验证，与公式完全吻合）：
        //   100% → 20F ｜ 50% → 20F ｜ 40% → 21F ｜ 30% → 24F ｜ 25% → 26F ｜ 20% → 28F ｜ 10% → 34F ｜ 5% → 38F ｜ 0% → 42F
        //
        // ⚠ 早先实现把这套读错了两处：① 最小值取了 26（那其实是 **25% 残量**的值）；
        //    ② 曲线用"半槽到空 span 2F"，导致残量 30% 只多 1 帧。两处都会让落地惩罚整体偏重且形状不对。

        /// <summary>青着地（残量 ≥ 半槽）的硬直：恒定 **20F**，是整条曲线的最短值。</summary>
        public int LandingStunMinFrames = 20;

        /// <summary>二次曲线的跨度：t 从 0 到 1，硬直从 20F 涨到 42F（`20 + 22·t²`）。</summary>
        public float LandingStunCurveSpanFrames = 22f;

        /// <summary>
        /// 过热着地硬直。本家实测 ≈0.7s ≈ <b>42F</b>（也是公式在 t=1 时的值，自洽）。
        /// 注意：这是**着地硬直**；本家另有「过热后在空中滞留即逐级缩短可操作时间」的漂浮惩罚，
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

        // 注：这里**故意没有**"遮挡宽限帧数"。§5.4 原写的「完全遮挡超过宽限 → 判丢失 → 切下一目标」
        // 已在 2026-12-06 废除：遮挡不再触发自动切锁（唯一允许的自动切锁是目标死亡）。
        // 遮挡仍然逐帧统计（`TargetLock.OccludedStreak`），但只作观测用。
        // 不要为了"让锁定更聪明"把这个参数加回来 —— 那是系统替玩家改目标。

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

        /// <summary>机体全身受击胶囊（Hurtbox）半径（米，覆盖 2.00m 机娘/Probe/灰盒躯干宽度）。</summary>
        public float HurtRadius = 0.5f;

        /// <summary>常规站立/空中受击胶囊底球心高度（米；0.48 - 0.50 ≈ 脚底贴地，覆盖双腿）。</summary>
        public float HurtboxBottomHeight = 0.48f;

        /// <summary>常规站立/空中受击胶囊顶球心高度（米；1.52 + 0.50 = 2.02m，覆盖至头顶）。</summary>
        public float HurtboxTopHeight = 1.52f;

        /// <summary>倒地（Down）状态受击胶囊底球心高度（米）。</summary>
        public float DownHurtboxBottomHeight = 0.30f;

        /// <summary>倒地（Down）状态受击胶囊顶球心高度（米）。</summary>
        public float DownHurtboxTopHeight = 0.42f;

        /// <summary>倒地（Down）状态受击胶囊半径（米）。</summary>
        public float DownHurtboxRadius = 0.40f;

        /// <summary>格斗撞盾（被 Guard 防御）后攻方进入的不可取消特殊硬直帧数（60Hz）。</summary>
        public int MeleeGuardRecoilFrames = 24;

        /// <summary>近战命中时敌我水平拉齐基准距离（米，> 0 生效，贴合拳脚接触距离避免穿模或悬空挥空）。</summary>
        public float MeleeAlignDistance = 1.45f;

        /// <summary>弧线突进的收正距离（相对刹停圈，米）。</summary>
        public float MeleeCurveBlendDistance = 1.4f;

        /// <summary>突进进度到实时追踪权重的倍率，达到 1 后完全使用当前目标方位。</summary>
        public float MeleeCurveTrackingRate = 1.65f;

        /// <summary>格斗撞盾（被 Guard 防御）后攻方被向后弹开的初速（m/s）。</summary>
        public float MeleeGuardRecoilSpeed = 6.0f;

        /// <summary>
        /// 两台机体水平方向的最小间距（米）。小于它就互相推开（`SimWorld.SeparateOverlaps`）。
        ///
        /// 依据：灰盒机体宽 1m + 受击球半径 0.5m，两球相切是 1.0m；留 0.2m 余量，免得"擦身"时
        /// 每帧在边界上推一下又放开（那种抖动比重叠更难看）。正式机体（2m 高、肩宽约 1.4m）时上调。
        /// </summary>
        public float MinFighterSeparation = 1.2f;

        /// <summary>
        /// 单帧最多把重叠双方推开多少米。**不做瞬移**：一次推到 0 会让贴脸变成"弹开"，
        /// 0.25m/帧 = 15 m/s，肉眼是"挤开"，同时保证 1.2m 的嵌入 5 帧内解开。
        /// </summary>
        public float MaxSeparationPerFrame = 0.25f;

        /// <summary>
        /// 机体互斥的垂直容差（米）：高度差超过它就不做水平推挤。
        /// 灰盒有 3 个高度层，一个在 16m 的台子上、一个在脚下 0m，水平投影可能重合 ——
        /// 那不是"站进同一个点"，不该互相推。
        /// </summary>
        public float SeparationHeightTolerance = 2f;

        /// <summary>
        /// 瞄准轴退化的判定距离（米）：目标与本体的水平距离小于它时，`Atan2(目标 − 自己)` 没有意义
        /// （重合时 `Atan2(0, 0)` 会让方向每帧在 0 与 π 之间翻，机体于是永远在转）。
        /// 小于它时**保持上一帧的瞄准轴不动**，见 `TargetLock.Tick`。
        /// </summary>
        public float LockFacingMinDistance = 0.2f;

        /// <summary>目标胸口高度（米）。</summary>

        public float ChestHeight = 1.2f;

        // ----- 相机（§5.4：SmoothDamp 维护距离、最小 2.5m、位置连续不弹跳）-----
        //
        // 构型不再由"一个俯角 + 一条基础距离"描述，而是由**本家六套机位**（Near/Far × 正常/仰视/俯视）
        // 按 (两机分离, 目标高差) 双线性插值得到 —— 那六个 (Up, Back, Side) 是三线性组，
        // 塞进一个个标量字段只会让它们对不上。原值在 `CameraReference`。

        /// <summary>锁定相机的最小斜距（§5.4 硬规则，不可低于）。</summary>
        public float LockCameraMinDistance = 2.50f;

        /// <summary>锁定相机的最大斜距（两机贴脸时拉远到的上限）。</summary>
        public float LockCameraMaxDistance = 14f;

        /// <summary>
        /// 基准分离距离（米）：<b>两个作用</b>——① 小于它开始"贴脸拉远"；② Near → Far 构型插值的起点。
        /// 实机微调定档：6.0m。
        /// </summary>
        public float LockCameraReferenceSeparation = 6.0f;

        /// <summary>
        /// 近身贴脸时的拉远系数：每近 1m 把臂长加长多少米。
        /// </summary>
        public float LockCameraNearPullPerMeter = 0.15f;

        /// <summary>
        /// 贴脸拉远的**上限**（米）：实机微调定档 1.25m。
        /// </summary>
        public float LockCameraNearPullMax = 1.25f;

        /// <summary>
        /// 臂长缩放系数：实机微调定档 0.57x（贴合本家近中距占屏比例）。
        /// </summary>
        public float CameraDistanceScale = 0.57f;

        /// <summary>
        /// 平地正常视角的俯角上限（度）：实机微调定档 31.6°。
        /// 目标位于脚下时（LookDown）仍可按高差继续下压。
        /// </summary>
        public float CameraMaxNormalPitchDegrees = 31.6f;

        /// <summary>
        /// 完全切到 Far 构型的分离距离（米）：实机微调定档 10.5m。
        /// </summary>
        public float CameraRigFarSeparation = 10.5f;

        /// <summary>
        /// 注视点锚高度（米，脚底起算）：实机微调定档 1.55m，让角色稳落画面下方气槽上方、敌机居中偏上。
        /// </summary>
        public float LockCameraAnchorHeight = 1.55f;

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

        /// <summary>近战时的注视点目标权重（0 = 只看自己）：实机微调定档 0.33。</summary>
        public float LockCameraLookAtTargetWeight = 0.33f;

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

        /// <summary>
        /// **随驾驶员平移**的跟随比例（0..1）。
        ///
        /// 1 = 相机严格贴着驾驶员走（AuroraCircuit 的做法，那边机体是几 m/s）；
        /// 0 = 完全靠平滑跟随（旧行为，低速档会落后 6 米）。
        ///
        /// 本项目 BD 是 **22 m/s**，取 1 会让画面速度感爆表（"镜头飞出去"）——
        /// 相机没有任何滞后缓冲，背景变成一条飞掠的直线。取 **0.85**：
        /// 大部分位移硬跟（不再掉队），留 15% 由极坐标在后续帧补齐，形成轻微惯性。
        /// </summary>
        public float CameraFocusTravelScale = 0.85f;

        /// <summary>
        /// 随驾驶员平移的**单帧上限**（米/帧）。防掉帧/瞬移时相机一次跳太远。
        /// 0.5 m/帧 = 30 m/s，刚好覆盖 BD 的 22 m/s 并留余量；超出部分交给极坐标去追。
        /// </summary>
        public float CameraFocusTravelMaxPerFrame = 0.5f;

        /// <summary>
        /// 相机绕注视点**转动的角速度上限**（度/秒）。
        ///
        /// 22 m/s 全速横向 BD 在 6–10 m 中近距绕目标的角速度可达 126–210°/s；
        /// 低于此值会把锁定目标甩出画面外。取 240°/s（与本家 SwitchDuration = 0.66s
        /// 对应 180° 约 270°/s 同量级）：贴身横 BD 绝不丢目标，180° 切锁仍平滑约 0.75s。
        /// </summary>
        public float CameraYawTurnDegreesPerSecond = 289.6f;

        /// <summary>垂直跟随阻尼（秒）。本家 FollowDampingTimeVertical = 0.02：纵向比横向更快（不晃）。</summary>
        public float CameraFollowDampingVertical = CameraReference.FollowDampingVertical;

        /// <summary>
        /// 着地硬直期（`FighterState.Land`）的垂直跟随阻尼（秒）。
        /// EXVS2IB 过热着地实测（`146–148s`）：角色在画面内自然下沉约 7%，但相机高度几乎不跟着点头，
        /// 锁定目标稳钉在上中区。用更柔和的阻尼承接落地重量感，避免相机下砸。
        /// </summary>
        public float CameraLandingVerticalDamping = 0.09f;

        /// <summary>
        /// 横向 BD/Step 时的最大弹性侧向滞后量（米）。
        /// 克制取 0.55m：既给横向 BD 提供轻微的画面内自机/目标反向错位，又不把目标推向屏幕边缘。
        /// </summary>
        public float CameraLateralLagMax = 0.17f;

        /// <summary>横向弹性滞后的指数平滑时间常数（秒）：进入平滑、松手约 0.35–0.45s 回正。</summary>
        public float CameraLateralLagSmoothTime = 0.16f;

        /// <summary>注视点水平阻尼（秒）。本家 TowardDampingTimeHorizontal = 0.1。</summary>
        public float CameraLookAtDampingHorizontal = CameraReference.TowardDampingHorizontal;

        /// <summary>
        /// 注视点垂直阻尼（秒）。
        ///
        /// **刻意偏离本家的 0.0**：本家把注视点钉在自己身上、而且没有 BD 悬浮高度，
        /// 所以"落地时注视点不会跳"。我们自加了 `BoostDashHoverHeight = 0.35`：
        /// 落地那一帧玩家高度从 0.35 掉到 0，**零延迟的注视点会跟着砸 0.31m**（按近战权重算），
        /// 而相机位置那边有 0.02s 阻尼 —— 两者不同步，观感就是"落地时画面猛地一顿"。
        ///
        /// 取 **0.07s**：落地视线更柔和，仍明显快于水平（0.1s），保住"纵向比横向跟得紧"的本家性质。
        /// </summary>
        public float CameraLookAtDampingVertical = 0.07f;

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
        /// 滚转上限（度）· **Near 构型**。
        ///
        /// 2026-12-07 EXVS2IB 完整实战录像（50 帧跑道/地平线逐帧核验）确认：
        /// **主玩法战斗中相机地平线严格保持 0° 不滚转**（连空中翻滚与全速横向 BD 亦然），
        /// 动感全部由机身 20–30° 侧倾姿态、尾流与横向滞后承担。此处归零，保留管线供演出复用。
        /// </summary>
        public float CameraRollMaxDegreesNear = 0f;

        /// <summary>滚转上限（度）· **Far 构型**：主玩法同样保持 0° 水平。</summary>
        public float CameraRollMaxDegreesFar = 0f;

        /// <summary>
        /// BD 起手的 **FOV 冲击**（度）：冲刺的"加速感"用极克制的点火脉冲表达。
        /// EXVS2IB 光流实测 BD 期间画面缩放仅 `p50=0.4%/s, p95=1.9%/s`，故从 2.5° 压至 1.2°（约 +1.8%），
        /// 避免反复 BD 出现呼吸灯式缩放。
        /// </summary>
        public float CameraFovKickBoost = 0.44f;

        /// <summary>Step 的 FOV 冲击（度）：实机微调定档 1.27°。</summary>
        public float CameraFovKickStep = 1.27f;

        /// <summary>FOV 冲击的**上升**时间常数（秒）。同源项目用 1/22 ≈ 0.045s，跟上要快。</summary>
        public float CameraFovKickTime = 0.045f;

        /// <summary>
        /// FOV 冲击的**回落**时间常数（秒）。
        ///
        /// 刻意比上升慢 3 倍多（0.15 vs 0.045）：升得快才有"点火"的冲击力，
        /// 降得快就是画面"猛地一缩"—— 那正是上机反馈里的"然后又突然回正"。
        /// 同源项目不分升降（单一时常数），是因为它的 FOV 变化只有 1.4~3.6°、幅度小；
        /// 我们的量级相近，但 65° 基础上的 2.5° 在回缩时更显眼，所以拆成两条曲线。
        /// </summary>
        public float CameraFovKickFallTime = 0.15f;

        /// <summary>
        /// 滚转回正时长（秒）。
        ///
        /// **刻意偏离本家的 2.0**：回正从"冲刺结束"开始计时，而地面 BD 的落地要等滑行段
        /// （`BoostDashEndFrames = 48F = 0.8s`）走完。取 2.0 时，落地那一刻只回正了 24%，
        /// 还剩 76% 的倾斜要在落地后继续走 1.3 秒 —— 上机反馈的"落地后镜头还歪着走一段"就是它。
        ///
        /// 取 **0.8s 与滑行段等长**：滑行结束时已回正 89%，落地那一刻只剩约 1°，尾部自然收掉。
        /// 空中松手（不落地）时总时长 0.965s，仍保有"冲刺后的惯性"，不会显得急刹。
        /// </summary>
        public float CameraRollRevertDuration = 0.8f;

        /// <summary>冲刺结束到开始回正的延迟（秒）。本家 DashEndZRotateRevertDelay = 0.165。</summary>
        public float CameraRollRevertDelay = CameraReference.DashEndZRotateRevertDelay;

        /// <summary>
        /// 滚转跟随的**时间常数**（秒）：冲刺中横移时，镜头滚转以指数逼近目标角。
        /// 0.08 秒意味着"约 3 帧走完六成"，看起来是机身顺势侧倾，不是"啪一下歪过去"。
        /// （旧实现用 90°/s 的限速逼近，启动瞬间速度从 0 跳到满速，是突兀的另一半来源。）
        /// </summary>
        public float CameraRollFollowTime = 0.08f;

        /// <summary>
        /// 每 (m/s) 垂直速度带来的额外镜头上抬量（米）。
        /// 本家 `ZOffset` 单位未定（Rise 10 / Fall 10，Far 的 Fall 是 15），
        /// 所以这里按比例缩放；下落的额外倍数在 `CameraFeel.VerticalOffsetFor` 里按 Far 的 15/10 插值。
        /// </summary>
        public float CameraRiseOffsetPerMeterPerSecond = 0.1f;

        /// <summary>
        /// Rise/Fall 垂直偏移的**时间平滑**（秒）。
        ///
        /// 落地那一刻 `VerticalSpeed` 被清零（`OnLanded`），`VerticalOffsetFor` 会从
        /// 0.5~1.2m **一帧归零**；而垂直阻尼是 0.02s（本家"纵向零延迟"），
        /// 于是相机在不到两帧内往下砸一米 —— 上机反馈的"BD 落地时突然回正"就是这个。
        ///
        /// 取 0.18s：约 11 帧淡出，落地时是"缓缓落座"而不是"砸下来"。
        /// 起跳时的抬升也走同一条曲线，所以起飞同样更柔和（不会一窜）。
        /// </summary>
        public float CameraRiseOffsetSmoothTime = 0.18f;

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
        /// 着地硬直（本家复刻）。三种情形：
        ///   ① 过热 **或** 残量为 0 → 42F
        ///   ② 残量 ≥ 半槽 → **20F**（恒定为最短，不是"越多越短"）
        ///   ③ 否则 → `round(20 + 22·t²)`，其中 `t = (0.5 − ratio) / 0.5`
        ///
        /// 曲线是**二次函数**不是反比例：半槽附近几乎不变（50%→20F、40%→21F），
        /// 越接近空增长越快（10%→34F、5%→38F），过热那一下直接跳到 42F。
        /// 逐档锚点见上方的表（100/50/40/30/25/20/10/5/0 → 20/20/21/24/26/28/34/38/42）。
        ///
        /// 调用时机必须**在回满之前**：`OnLanded` 先用着地前残量算长度，再 `RefillOnLand()`。
        /// </summary>
        public int LandingStunFrames(float remainingBoost, bool overheated)
        {
            if (overheated) return OverheatPenaltyFrames;
            if (remainingBoost <= Epsilon) return OverheatPenaltyFrames; // 气见底按过热处理（本家同口径）

            float ratio = remainingBoost / MaxBoost;
            if (ratio >= 0.5f) return LandingStunMinFrames;

            float t = (0.5f - ratio) / 0.5f;
            float frames = LandingStunMinFrames + LandingStunCurveSpanFrames * t * t;
            return (int)(frames + 0.5f); // 四舍五入：25% 残量必须落到 26F，截断会少 1 帧
        }
    }
}
