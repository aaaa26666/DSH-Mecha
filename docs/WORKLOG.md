# 工作记录（`P4`：每批改动四条 + 刻意未做）

只记「这一批动了什么、怎么验的、刻意没做什么」。结论性的门槛证据在
[GATE-EVIDENCE.md](GATE-EVIDENCE.md)，本文件不重复贴原始输出。

**归档政策**：本文件仅保留最近 5–10 批改动；更早记录按阶段归档至 `docs/worklogs/`。
- 早期记录（2026-12-05 ~ 2026-12-06 阶段 2 前期 24 批）：[worklogs/stage2-2026-12-part1.md](worklogs/stage2-2026-12-part1.md)

---

## 2026-12-12 · 横格三连弧线绕枪、虹 Step 取消与空中自由升降

### 结论

把立花响的横向格斗（横格）与空中机动补齐，并给格斗加了一条不消耗无敌帧的取消路径。

1. **方向路由**：推左/右出横格（`hibiki_s1`），不推方向出 N 格（`hibiki_n1`）。解析不到对应变体时回退第一条 Melee ——
   灰盒单格斗机体不会被这条路由打破。
2. **弧线绕枪突进**：`rush_curve_deg > 0` 的招式在突进前中段保持新月侧切（`s1` 为 42°），
   临近刹停圈（`rush_stop + MeleeCurveBlendDistance`）平滑回正切入对手怀里。
   实测这条弧能绕开正面音击波弹道而直线 `N1` 会被打中 —— 这是横格存在的意义。
3. **虹 Step**：招式起手/突进/命中/取消窗口内双击同向即可取消成 Step，**不带无敌帧**（`Invulnerable = !rainbow`），
   可缓冲一次派生且受 `RainbowMeleeOpenFrame = 3` 限制。输入归属当前招式，不跨招残留 —— 否则下一招会莫名其妙自己闪出去。
4. **空中自由升降**：Jump/Fall 内摇杆按 `AirSteerSpeed` 巡航、`AirSteerAcceleration` 转向；
   BD 继承的超速先自然衰减，**摇杆不能把冲量续满**（否则一次 BD 等于无限滑翔）；松开方向仍走原来的 `DampAirInertia`。
5. **侧向运镜**：`MoveCameraSolver` 新增 `RollDeg` 与 `SideKickPlan`，横格按 `SideSign` 镜像偏角；
   顿帧里 `Move.Frame` 停止推进，冲击镜头改用**剩余顿帧**作为时间轴，否则命中瞬间镜头是死的。

### 实测

- 静态门禁：`[gates] PASS (C1/C2/C3/privacy, 30 simulation files scanned)`
- fast 层：**357 / 357 通过**（本轮由 324 增至 357，新增 33 条）
- Unity 层：**未跑**（编辑器占用），横格动画槽位与 `HibikiIdleSolesStayOnTheGround` 待补
- 关键断言（`HibikiSideMeleeTests` 共 20 组）：
  - `HibikiSideMeleeMovesCsvMatchesAgreedSpec`：三段 10/4/26、12/5/29、15/5/32，合计 185 伤害
  - `DirectionalInputRoutesLeftAndRightToSideMeleeAndNeutralToN1`：推左/右进 `s1`，不推进 `n1`
  - `NoCurvedOpenerFallsBackToStandardMelee`：未配置横格的角色回退第一条 Melee
  - `LeftAndRightCurvedRushProduceSymmetricLateralArcAndHitTarget`：左右弧线镜像且都能命中
  - `CurvedSideMeleeRushEvadesHeadOnSonicWaveWhileStraightN1GetsHit`：弧线绕弹、直线被打
  - `FullSideMeleeComboChainsS1S2S3For185DamageAndInheritsSideSign`：连段继承 `SideSign`
  - `WhiffedSideMeleeLocksOutCancelsAndHitSupportsBoostAndStepCancel`：空挥锁定、命中可 BD/Step 取消
  - `AirborneSideMeleeDivesIn3DArcAndHitsGroundedTarget`：空中横格 3D 俯冲可命中地面目标
  - `SideMeleeCameraMirrorsYawBySideSignAndComboHashIsDeterministic`：运镜镜像 + 连段哈希确定性
  - `RainbowCutsIncomingRushOnceAndDoesNotTurnIntoInvulnerability`：虹 Step 只切一次诱导且**不是无敌**
  - `RainbowCannotBeTriggeredByHoldAloneOrWithEmptyTank`：长按不算双击，空槽不能虹
  - `ExpiredTapCannotCancelAndWhiffRecoveryRemainsLocked`：过期输入失效、空挥收招不解锁
- 空中升降（`FighterSimTests` 新增 4 条）：
  - `JumpSteersImmediatelyAndDiagonalsRespectCruiseSpeed`：起跳立即受控，斜向不超巡航速度
  - `FallCanReverseWithoutChangingAltitudeOrLandingFrame`：下落中可反向且不改高度与落地帧
  - `AirSteeringBendsInheritedDashWithoutSustainingDashSpeed`：BD 继承速度会被掰弯但不会被续满

### 改动清单

| 文件 | 改动 |
| --- | --- |
| `Simulation/MovesCsv.cs` | 新增 `rush_curve_deg`（0..85，越界按列名报错）与 `HasRushCurve` |
| `Simulation/MoveSet.cs` | 新增 `TryGetFirstMelee(preferCurved)`：按弧线/直线偏好取起手，缺失时回退 |
| `Simulation/MoveRuntime.cs` | 新增 `SideSign` / `RushStartFacing` / 虹输入缓冲（`ReadRainbowInput`）/ `CutTracking`；哈希补入上述状态 |
| `Simulation/FighterSim.cs` | 方向路由、弧线突进解算、虹 Step（`_rainbow`、`_queuedMelee`）、`UpdateAirSteering` |
| `Simulation/SimConfig.cs` | 新增 `AirSteerSpeed` / `AirSteerAcceleration` / `RainbowMeleeOpenFrame` / `MeleeCurveBlendDistance` / `MeleeCurveTrackingRate` |
| `Simulation/MoveCameraSolver.cs` | 新增 `RollDeg`、`SideKickPlan`、横格三套预设、按 `SideSign` 镜像偏角 |
| `Simulation/SimWorld.cs` | 追踪切断点与突进路径对接 |
| `Data/framedata/hibiki/*` | 新增 `hibiki_s1/s2/s3` 三段横格帧数据与 `rush_curve_deg` 列 |
| `Presentation/FighterView.cs` | 空中转身、横格镜像姿态与刀光、虹 Step 视觉分支 |
| `Presentation/LockOnCamera.cs` | 横格换侧滤波 0.028s、取消时带走旧机位、S3 终结震屏、终机位二次碰撞检查 |
| `Presentation/FighterAnimatorBridge.cs` | 横格动画槽位解析 |
| `Editor/Gm1AnimationPipelineTool.cs` | 菜单「DSH/美术/10. 导入并接入 Hibiki 横格动画与帧数据」，前置拦截 Play 模式 |
| `Art/Animations/Hibiki/anim_hibiki_side_melee.fbx` | 新增横格三段动作（LFS，2.5MB） |
| `Tools/blender/*.py` | 新增横格与跳跃生成脚本，调整自由下落脚本参数 |
| `Tests/EditMode/HibikiSideMeleeTests.cs` | 新增 20 组（方向路由、弧线、绕弹、连段、空挥、虹、运镜、哈希） |

### 刻意未做

- **虹 Step 只做了"取消"没做"派生"**：本家里虹 Step 后能直出特定武装，现在统一走普通起手。
  等确认手感再决定要不要加专用表，否则等于凭空多一套规则。
- **弧线只在横格上生效**：N 格保持直线，没给 N 格加绕枪分支 —— 那是横格的区分度，混了就没意义。
- **空中转向没有"极限转弯半径"**：现在超速时只按 `AirSteerAcceleration / speed` 限转，
  没做速度越高转向越钝的显式建模；实测若仍像"空中陀螺"再加。
- **虹 Step 的运镜退出时间**（0.055s）是拍的，没做逐帧对照；等上机看。
- **Unity 层测试没跑**（编辑器占用），横格动画是否真的进控制器尚未实机验证。
- **未提交 `docs/captures/anim-poses/` 与 `.codely-cli/`**：前者可随时重生成，后者含本地索引库，均按 `.gitignore` 排除。

---

## 2026-12-10 · 通用空中自由下落动作、全身 Hurtbox/Hitbox 统一判定与近战拉齐

### 结论

1. **通用空中自由下落动作（`act_common_fall`）**：编写可复现的 Blender 5.3 脚本 `Tools/blender/generate_common_fall.py`，基于 `chr_hibiki_work.blend` 生成 60fps 1.0s 循环 `anim_common_fall.fbx`（优雅戒备非对称剪影，含蒙皮 `_anim_carrier`、`0_TPose` 基准与 `apply_scale_options='FBX_SCALE_ALL'` 解决 `hipsY=2.29m` 悬浮错位问题），并接入 `Gm1AnimationPipelineTool` 与防悬浮体检。
2. **立花响格斗三连与跳跃表现**：接入 `hibiki_n1/n2/n3` 锁定高速突进、空挥不可取消与 `MoveCameraSolver`，同步接入跳跃动画与喷口特效。
3. **全身 Hurtbox 与统一 Hitbox 判定**：新增纯 C# `Capsule3` / `HurtboxBuilder`（覆盖 2.00m 全身与倒地压低受击框），近战、即时远程与飞行弹丸全部统一由 `AttackHitbox × Hurtbox` 3D 胶囊相交判定；`AimAxisFor` 对所有 `lock_turn` 招式（含近战）启用 3D 目标胸口指向，修复空中俯冲主格打不中地面目标。新增 `HitboxDebugVisualizer`（Scene Gizmos + Play `F4` 半透明胶囊实时显示）。
4. **近战判定拉齐再播动画**：`InRush` 近身刹车前先把攻方高度向目标拉齐；近战 Hitbox 命中瞬间由 `SimWorld.AlignMeleePairOnHit` 拉齐敌我高度、正对朝向与贴身间距（`MeleeAlignDistance = 1.45m`），并修正 `FighterAnimatorBridge` 在 Hitstop 顿帧前先切入受击第 0 帧。

### 实测

- 静态门禁：`[gates] PASS (C1/C2/C3/privacy, 30 simulation files scanned)`
- fast 层：**324 / 324 通过**（含新增 `HitboxVolumeTests` 10 条、`HibikiMeleeTests` 空中俯冲与命中拉齐断言）
- Unity 层：**待补跑**（编辑器占用中）

### 刻意未做

- **未修改 `Gravity = 45f` 物理基线**：确认"快落地像吸到地上"实为旧版 `anim_common_fall.fbx` 缺 `FBX_SCALE_ALL` 导致 `hipsY=2.29m → 0.78m` 瞬间落差，已回退试探性 `MaxFallSpeed` 改动，不污染模拟层既有手感。

---

## 2026-12-09 · 立花响主射：独立飞行弹丸、常时回弹与 Step/着地手感修正

### 结论

把 EXVS 本家「足止主射 + 飞行弹丸 + 诱导」这条链路在模拟层补齐，并顺手修掉三处与实机不符的手感。

1. **主射不再是身前即时扫掠**。`proj_speed > 0` 的招式在 `MovePhase.Active` 首帧生成 `ProjectileSim`，
   之后按 `proj_homing` 逐帧限角转向（60°/s）追踪锁定目标；目标 Step 或阵亡即**永久**切诱导（不是重新锁定）。
   测距用球心对线段的相对位移扫掠（`CombatSweep.SegmentHitsSphere`），36 m/s 也不会穿模。
2. **常时逐发回弹**。`reload > 0` 的招式每逻辑帧累加，到点回 1 发；满弹停表。
   遍历走 `_moves.Rows` 固定顺序而不是 `Dictionary`，否则迭代顺序会让双跑对拍随机失败。
3. **弹药状态进哈希**。`HashInto` 补入每招弹数、回弹进度与冷却截止帧 —— 之前弹药变化不进哈希，
   "打空与没打空"在确定性对拍里是同一个哈希，等于漏检。
4. **Step 三处修正**：BD 推进中可直接 Step 取消（BD→Step 开 0.00，原 12F 禁 Step 只保护非 BD 态）；
   起手强制面向锁定目标再位移（原先机身扭着侧滑，看着像背身滑步）；空中 Step 位移与硬直全程滞空，收招切 `Fall`。
5. **着地时机**：触地立即进着地硬直，不再在地面拖完剩余 DashEnd 滑行再吃第二次硬直。

### 实测

- 静态门禁：`[gates] PASS (C1/C2/C3/privacy, 28 simulation files scanned)`
- fast 层：**299 / 299 通过**（本轮由 288 增至 299，新增 11 条）
- Unity 层：**未跑**（需关闭编辑器；`AnimationSourceGuardTests.HibikiIdleSolesStayOnTheGround` 属 EditMode，下次收工补跑）
- 关键断言：
  - `HibikiMovesCsvMatchesAgreedDesignSpec`：11/4/27 = 42F、射程 12m、半径 0.9m、伤害 60、大硬直 26F
  - `OptionalReloadAndAirStopColumnsParseAndDefaultCleanly`：可选列缺省为 0/false，负数按列名报错
  - `StepForcesFacingTowardLockedTargetBeforeMoving`：Step 起手 `Facing == LockFacing`，位移仍按摇杆方向
  - `AirStepMovesHorizontallyAndHoversDuringRecoveryThenFalls`：全程高度不变，收招切 `Fall` 后重力接管
  - `BoostDashCanBeCancelledDirectlyIntoStep`：BD 中双击方向直接进 Step 且带无敌
  - `GroundDashEndLandsImmediatelyOnTouchdown`：`0 < frames < 16`（远短于空中 48F 收尾段）

### 改动清单

| 文件 | 改动 |
| --- | --- |
| `Simulation/MovesCsv.cs` | 新增 `reload` / `air_stop` / `proj_speed` / `proj_homing` 可选列；缺列时 `Get()` 返回空串而非抛 KeyNotFound |
| `Simulation/ProjectileSim.cs` | 新增：弹丸实体（位置、方向、已飞行距离、射程、诱导切断标志） |
| `Simulation/SimWorld.cs` | 新增 `Projectiles` / `LastProjectileEvents`；`SpawnProjectiles` + `TickProjectiles`（诱导→推进→扫掠→射程消散） |
| `Simulation/FighterSim.cs` | `TickReloads`；`AirStop` 分支；`Revive` 复位弹药与冷却；`HashInto` 补弹药状态；Step 朝向与滞空 |
| `Simulation/MoveRuntime.cs` | `CanCancelToMove(MoveRow)` 支持 `melee` / `special` 类别标签；`SpawnedProjectile` 一次性标志进哈希 |
| `Simulation/BoostDash.cs` | `ResetsBodyTurn` 纳入 `Step` |
| `Simulation/CancelRules.cs` | 新增 `BD → Step` 0.00 条目 |
| `Simulation/CombatSweep.cs` / `MechMath.cs` | `SegmentHitsSphere` 与 `Acos`（规避裸 `Math.`） |
| `Data/framedata/hibiki/*` | 新增音击波帧数据（csv + 序列化 asset） |
| `Presentation/ProjectileVfxManager.cs` | 新增：弹体拖尾与命中闪光，只读事件流 |
| `Presentation/SimulationDriver.cs` | 玩家专属帧数据槽；`OnProjectileEvent` 派发；自动挂 VFX 管理器 |
| `Presentation/FighterView.cs` | Step 朝向同步吸附；有 Animator 时关闭落地下蹲缩放；弹丸类不再画旧激光柱 |
| `Presentation/FighterAnimatorBridge.cs` | `act_hibiki_idle` / `_main_ground` / `_main_air` 槽位解析 |
| `Editor/Gm1AnimationPipelineTool.cs` | 菜单「DSH/美术/8. 导入并接入 Hibiki 专属主射动画与帧数据」 |
| `Tests/EditMode/HibikiMainShootTests.cs` | 新增 5 组断言（帧数据、回弹、空中足止、取消边界、双跑哈希） |
| `Tests/EditMode/AnimationSourceGuardTests.cs` | 新增 `HibikiIdleSolesStayOnTheGround`（8 点采样 ±0.025m） |

### 刻意未做

- **未加"主射命中即停"的攻方硬直**：独立弹丸命中时攻方往往早已取消进其他动作，此时冻结攻方会莫名其妙卡住；
  真机里交战后摇是另一套规则，等 `G3` 有对战录像再定。
- **未做弹丸互撞/被击落**：本家也只有部分武装可击落弹丸，先把单向弹道跑通。
- **诱导只按固定角速度限转**，没做"接近目标时角度收敛加快"；等实机手感对齐再加。
- **Unity 层测试没跑**（编辑器占用），`HibikiIdleSolesStayOnTheGround` 尚未经过实机验证。
- **未提交 `docs/captures/anim-poses/` 与 `.codely-cli/`**：前者是随时可重生成的诊断产物，后者含 632MB 本地索引库，均按 `.gitignore` 排除。

---

## 2026-12-08 · BD/走路朝向跟随（临界阻尼 + 转身侧倾）

### 结论

需求经六轮澄清定稿。每轮的理解偏差都记下来，避免后人重踩：

| 轮次 | 我的实现 | 用户指出的问题 |
| --- | --- | --- |
| 1 | 横滚侧倾（roll） | **不是侧倾，是身体转向侧面** |
| 2 | 单次转身 76.5°，松手即回正 | 前-左-后是连续过程 |
| 3 | 每次 BD 叠 90° + 吸附 | **不是累积台阶，是平滑转身；朝永远朝输入** |
| 4 | 平滑跟随 + BD 后保持 | **转向生硬；走路也要跟输入** |
| 5 | 度/秒限速跟随 + 走路跟随 | **还是硬** |
| 6（本批） | **临界阻尼 + 转身侧倾** | — |

最终语义：

1. **BD 时朝向永远朝输入方向**，平滑跟随。
2. **BD 结束后保持当前朝向**，直到用武装或下一次 BD / 走路改变。
3. **走路也跟随输入方向**。

### 「还是硬」的两个真根因（本批）

上一版把「生硬」当成速率问题，只调了快慢 —— 那是错的。真正的两个原因：

**① 定速限幅（linear clamp）两端速度突变**

`FollowTurnTowards` 是"每帧最多转 N 度"。它在离目标远时以**恒定角速度**直线逼近，
到位那一帧**骤然停住**：起步瞬间满速、到位瞬间归零。两端都不连续，观感就是"喀"一下。
调速率只能改"喀"的时长，改不掉那两处突变。

改为**临界阻尼**（`CriticalDampTurn`）：起步从 0 角速度加速、接近目标自然减速、不过冲。
实测角速度曲线：`449.8 → 902.6 → 652.0 → 377.9 → 198.3 → 98.3 → 47.0 → 21.9 → 10.0 → 0`
—— 加速段与减速段都真实存在。

**② 只转 yaw 像绕脚底原地旋转的转盘**

即使速度曲线平滑，纯 yaw 旋转也没有重心 —— 机体像转盘一样硬转。这是"硬"的主因，比速率影响更大。
真人与机体转身会先把重心压向转身方向，所以新增**转身侧倾（banking）**：
侧倾角 = 当前角速度 / 满速阈值 × 上限（14°）。用角速度而非目标差值，
天然做到"起步渐入、到位渐出"，不需要额外曲线。

### 另一个必须处理的坑：指数尾巴

临界阻尼的收敛是**指数尾巴** —— 永远逼近但到不了。实测响应 0.13s 时，前 12 帧已转掉 146°，
可 146°→180° 要再爬 40+ 帧。那 40 帧观感是"最后一点卡住不动"。

修法：加 `snapEpsilonDegrees = 0.5°` 吸附（残余角小于阈值时直接对齐并清角速度）。
收尾帧数从 60 帧降到 36 帧，且 0.5° 在视觉上已对齐，吸附看不出来。

### 实测

- 静态门禁：`[gates] PASS (C1/C2/C3/privacy, 27 simulation files scanned)`
- fast 层：**288 / 288 通过**
- Unity 层：**299 / 299 通过**
- 关键断言：
  - `CriticalDampStartsFromZeroVelocityNotFullSpeed`：首帧只转 7.5°（过去是满速 60°）
  - `CriticalDampDeceleratesNearTargetWithoutOvershoot`：必须有减速段、不得过冲
  - `CriticalDampHalfTurnTakesAboutQuarterSecondToThirdSecond`：0.3s < 半圈 < 0.9s
  - `CriticalDampCrossesSeamTheShortWay`：跨 ±180 走短边
  - `TurnBankFollowsAngularVelocityBothWays`：侧倾跟角速度同号，停住归零
  - `WalkFacingFollowsVelocityDirection`：走路转到速度方向
  - `HeldFacingStaysPutAcrossManyIdleFrames` / `NextDashOverridesHeldFacing`：保持语义
- 逐帧出图（`docs/captures/anim-poses/bd-turn/`，16 张，含加速与减速段）：

  | 帧 | 朝向° | 角速度°/s | 侧倾° |
  | --- | --- | --- | --- |
  | 0 | 7.5 | 449.8 | 14.0 |
  | 4 | 63.8 | 902.6 | 14.0 |
  | 8 | 114.6 | 652.0 | 14.0 |
  | 12 | 146.2 | 377.9 | 12.6 |
  | 16 | 163.4 | 198.3 | 6.6 |
  | 20 | 172.1 | 98.3 | 3.3 |
  | 28 | 178.3 | 21.9 | 0.7 |
  | 36 | 180.0 | 0.0 | 0.0 |

  已看图确认 64°/146° 两帧都带侧倾，转身有重心感。

### 改动清单

| 文件 | 改动 |
| --- | --- |
| `Simulation/BoostDash.cs` | 新增 `CriticalDampTurn`（含吸附阈值）与 `RemainingAngleDegrees`；保留 `FollowTurnTowards` 供测试对照 |
| `Presentation/FighterView.cs` | 新增 `boostDashTurnResponseSeconds = 0.13`、`walkTurnResponseSeconds = 0.11`、`maxTurnBankDegrees = 14`、`turnBankFullSpeedDegPerSec = 420`、`_turnVelocity`；四情形改走阻尼；保持分支清角速度；旋转叠 `roll + turnBank` |
| `Tests/EditMode/BoostDashLateralTests.cs` | 共 27 条（新增阻尼 6 条 + banking 1 条） |
| `Editor/GmBoostDashPoseShooter.cs` | 改为逐帧推进（60 帧内每 4 帧一张），输出角速度与侧倾列 |

### 刻意未做

| 项 | 为什么不做 |
| --- | --- |
| 用缓动曲线（ease-in-out）代替阻尼 | 缓动需要预先知道总转角，而目标是每帧变化的（玩家摇杆），阻尼更适合持续跟随 |
| 侧倾做进动画剪辑 | 那是美术侧；现在用 Transform 侧倾，能立刻上机验证手感 |
| Step 也跟随输入 | `TryBeginStep` 不记录方向，要改模拟层 |

### 待人工决定

1. **响应时间 0.13s（BD）/ 0.11s（走路）是否合适**：要更跟手就往 0.09 调，更缓就 0.18。
2. **侧倾 14° 是否够**：现在满速阈值 420°/s。
3. **防御是否回正**：现在 Attack/Guard/Awaken 都回正。
4. **转身时是否切侧向/背向动画剪辑**：现在只转 Transform。

---

## 2026-12-08 · 角色状态机动画调试：Root Transform 语义修正、动捕彻底移除、UniMate 姿态门禁

### 结论

上机反馈"状态机动画不对"的真实原因有四层，逐层定位后全部修掉：

1. **`down` 倒地永远躺不下去（`GM-1` 失败的根因）**。`anim_common_locomotion.fbx` 的 `RootT.y` 曲线本身是健康的
   （`down` 从 0.990 降到 0.169，即 0.82m 的下沉），但导入配置 `keepOriginalPositionY = true` 会用**绑定高度顶掉
   动画的绝对 Y 值**，这条曲线被整段丢弃 —— 实测 `headY` 恒在 0.96~0.98（绑定髋高 0.977），头最低只到 1.11m。
   四组合对照实验（A 基线 / B lockY+feet / C keepY=false / D lockY+keepY）结论：
   **B = `lockRootHeightY=true` + `heightFromFeet=true`**（得分 5/5），`down` 头顶压到 0.275m，站立髋高与绑定差仅 0.010m。
   C 组合（只改 `keepOriginalPositionY=false`）会让整具身体下沉 0.9m（脚穿地 0.82m），单独用不可行。
2. **动捕素材彻底移除**。按用户明确要求删除 `Assets/_Project/Art/Animations/Mixamo/`（14 个 `X_Bot_*.fbx`）与
   `.gitignore` 中对应条目，并新增 `AnimationSourceGuardTests` 把"不得回流"变成编译期可执行断言（此前只有注释与 gitignore）。
3. **UniMate 动作集大部分不可用**。6 条剪辑里有 5 条躯干被压扁（`idle` 72%、`run` 72%、`fall` 42%，
   `jump` / `boost` 出现**负值**即头低于髋部），只有 `walk` 合格。这类坏姿态光看曲线看不出来，必须量姿态。
4. **新增姿态门禁 `UniMatePoseGate`**：判据必须在**目标骨架**（`chr_hibiki`）上取 —— UniMate 自有骨架绑定头高只有
   0.6m，按它算 `idle` 是"通过"的，但实际播在 1.417m 的 Hibiki 上。改用"躯干长度不得低于绑定的 80%"作为主判据
   （不受腿/手臂姿势影响），配合站立类 90~115%、空中类 60~250% 与防下沉检查。不通过就自动回退原生剪辑，**绝不静默采用**。

### 实测

- 静态门禁：`.\run-tests.ps1` → `[gates] PASS (C1/C2/C3/privacy, 27 simulation files scanned)`
- fast 层：**253 / 253 通过**
- Unity EditMode 层：**264 / 264 通过**（此前 `AllFourteenLocomotionClipsRetargetToSecondSkeletonWithoutDeformation` 因 `down` headY=1.296 > 1.15 失败，修正后通过）
- `docs/MEASURE.md` 漂移守卫：`-UpdateMeasure` 确认无漂移
- 姿态出图：120 张（10 条剪辑 × 6 帧 × 2 套骨架），118/120 唯一哈希 —— 证明逐帧姿态确实不同
- 门禁输出：UniMate 接入 **1 / 6** 条（仅 `walk`），其余 5 条明确拒绝并回退

### 改动清单

| 文件 | 改动 |
| --- | --- |
| `Editor/Gm1AnimationPipelineTool.cs` | Root Transform 改为 `lockRootHeightY=true` + `heightFromFeet=true`（两处：原生与 UniMate）；`LoadAllCommonClips` 接入 `UniMatePoseGate`；接入计数日志改为真实采纳数 |
| `Editor/UniMatePoseGate.cs` | 新增。姿态门禁：目标骨架上量躯干长度 / 站立比 / 下沉，返回拒绝理由 |
| `Editor/GmAnimationDiagnostics.cs` | 新增。逐剪辑×双骨架多时刻高度采样 |
| `Editor/GmAnimationPoseShooter.cs` | 新增。CPU 骨架投影出图（batchmode 无 GPU 蒙皮，`cam.Render()` 会返回同图） |
| `Editor/GmAnimationMotionAudit.cs` | 新增。动作幅度审计 + 槽位来源清单 |
| `Editor/GmRetargetAttribution.cs` | 新增。自有骨架 vs 目标骨架归因对照 |
| `Editor/GmClipCurveAudit.cs` | 新增。`RootT`/`RootQ` 肌肉曲线原始审计 |
| `Editor/GmRootTransformSemantics.cs` | 新增。四组合对照实验 + 自动写回最佳组合 |
| `Editor/GmLocomotionNativeAudit.cs` / `GmUnimateRootMotionExperiment.cs` / `GmUnimateRootMotionRevert.cs` | 新增。探索期工具（实验已回退到基线） |
| `Tests/EditMode/AnimationSourceGuardTests.cs` | 新增 4 条：动捕不得回流 / 剪辑来源限于 Common / C4 零转移线 / Bridge 常量与状态槽一致 |
| `.gitignore` | 移除 Mixamo 忽略条目（素材已删除） |
| `Assets/_Project/Art/Animations/Mixamo/` | **删除**（14 个 `X_Bot_*.fbx` + meta） |

### 刻意未做

| 项 | 为什么不做 |
| --- | --- |
| 用导入开关"修好" UniMate 的 5 条坏剪辑 | 已证伪：躯干 42%~负值属于素材本身姿态错误，任何 Root Transform 组合都救不回来。已把它们挡在状态机外 |
| 重新生成 UniMate 动作 | 需要用户的 `unimate_motion_generate` 额度与素材方向判断，属人工决策 |
| 把手感参数（`S6`/`S7`）一并调 | 动画链路刚修好，手感必须在此基线上重新上机看，不在同一批做 |
| 补 G2 六段录屏 | 需人上机验证，程序摆不出来 |

### 待人工决定

1. **`walk` 之外 5 条 UniMate 动作是否重做**：现在状态机跑的是"原生剪辑 + walk 用 UniMate"的混合状态，可正常玩；
   要统一成"全部 UniMate"需先让模型那边产出姿态正确的动作。
2. **`GM-7` 朝向看图确认**：姿态图已出（`docs/captures/anim-poses/`），朝向是否正确仍由人判断。

---

## 2026-12-07 · 阶段 2 收尾：EXVS2IB 镜头手感校准、空中 Zunda、悬停防御与 SF6 帧数表

### 结论

基于 EXVS2IB 实机录像（205s 连续对战逐帧光流 + 4fps 关键拍拆解）与上机试玩反馈，完成阶段 2 最后一轮手感与训练场收口，准备进入阶段 3（`G3`）：

1. **相机与表现层去抖**（`G2-8` / §5.4）：按实测将主玩法滚转归 `0°`、FOV 冲击压至 `1.2°/0.6°`、水平转向限速定为 `240°/s`（防近身左右 BD 甩飞锁定目标），新增纯平行横向弹性滞后（`0.55m`）与着地硬直柔化垂直阻尼（`0.14s`）；接入 `FrameClock.Alpha` 渲染层插值彻底消除 60Hz 逻辑帧与高刷渲染帧之间的锯齿抖动。
2. **`G2-6` 干净运行辨识度 + SF6 风格帧数表**：在纯表现层补齐主射 3D 光束残影、近战刀光、命中橙金爆闪、防御光盾与弹胀高光、受击红闪、BD/Step 喷口光焰及 `CameraShake` 档位联动；在 [TrainingHud.cs](../Assets/_Project/Runtime/Presentation/TrainingHud.cs) 内置 `F3` 开关的 60F 双轨实时帧数表（随 `F1` 干净运行一并隐藏）。
3. **空中主射 3D 瞄准、惯性保留与 Zunda 连射**：`moves.csv` 主射 `br` 开启 `lock_turn = 1`；`CombatSweep` 升级三维轴向扫掠，锁定远程沿枪口→目标胸口 3D 判定；空中主射保留横向惯性且前摇/持续帧悬停不直坠；`CancelTable` 将 `BD → Shoot` 从 `0.35`（21F）放开到 `0.05`（3F），打通 `BR ↔ BD` Zunda 连射。
4. **EXVS 悬停耗气防御**：防御期间维持高度静止、持续消耗气槽（`25/s`），支持 BD / Step / 主射 / 格斗（及觉醒）取消，过热时强制破盾坠地吃过热硬直。

### 实测

- 静态门禁：`.\run-tests.ps1` → `[gates] PASS (C1/C2/C3/privacy, 27 simulation files scanned)`
- fast 层单元测试：**252 / 252 通过**（较上一批 `244` 新增 8 条：相机滚转/转向/横向滞后/落地阻尼、主射强转、空中主射 3D 命中、Zunda 取消与空中惯性、防御保高耗气与过热落地）
- `docs/MEASURE.md` 漂移守卫：`.\run-tests.ps1 -UpdateMeasure` 确认最新无漂移

### 改动清单

| 文件 | 改动 |
| --- | --- |
| `Simulation/CameraFeel.cs` | 新增 `LateralLagTarget`、`VerticalFollowDampingFor` |
| `Simulation/CombatSweep.cs` / `Simulation/SimWorld.cs` | 新增 3D 轴向 `Connects` 与 `AimAxisFor` 锁定远程俯仰判定 |
| `Simulation/CancelRules.cs` | `BoostDash → Shoot` 取消窗口由 `0.35` 调至 `0.05`（3F） |
| `Simulation/FighterSim.cs` | 空中主射惯性保留与悬停；新增 `TickGuard` / `TryBeginGuard` 悬停耗气防御、BD/Step/武装取消与过热破盾落地 |
| `Simulation/SimConfig.cs` | 更新相机手感参数（0° 滚转、240°/s 转向、1.2°/0.6° FOV、横向滞后与落地阻尼）及 `GuardDrainPerSecond` |
| `Data/framedata/a/moves.csv`（及自动重导 `moves.asset`） | 主射 `br` 的 `lock_turn` 由 `0` 改为 `1` |
| `Presentation/SimulationDriver.cs` / `LockOnCamera.cs` / `FighterView.cs` | 接入 `FrameClock.Alpha` 渲染插值、无反馈横向滞后、车身前倾/侧倾/着地下蹲、`G2-6` 干净运行光束/刀光/盾牌/爆闪与震屏联动 |
| `Presentation/TrainingHud.cs` | 新增 `F3` 开关的《街霸 6》风格 60F 双轨帧数表（含自动定格与实时帧差） |
| `Tests/EditMode/{CameraFeel,BoostDash,TargetLock,FighterSim}Tests.cs` | 同步并新增 8 条回归断言 |

### 刻意未做

| 项 | 为什么不做 |
| --- | --- |
| 在本批补跑 Unity EditMode 批处理 | 编辑器实例正开着占用 `Temp/UnityLockfile`，留待切阶段关编辑器时补跑刷新 `GATE-EVIDENCE.md` |
| 提前在 G2 塞入 2v2 Cost 结算与觉醒效果 | 归属阶段 3（`G3`），本批收口后再按 `G3-1..G3-10` 逐项推进 |

---

## 2026-12-06 · 阶段 2 收口：Unity 层解锁复测 + 实测表变成生成物

### 结论

阶段 2 剩下的活分两类：**程序侧还能推进的**、**必须人上机的**。这一批把程序侧推到能推的尽头，
同时补掉一个"只有产物、没有脚本"的交付物缺口。

1. **Unity 层三条待验清零**（`G2-10` / `G2-12` / `G2-13`）。上一轮 batch 退出 1 的原因是**编辑器开着工程**
   （工程锁），不是测试挂了 —— 关掉编辑器重跑，**234 / 234 全过**，`error CS` = 0。
2. **`docs/MEASURE.md` 补上生成器**。那张逐帧表是探针一次性跑出来的，仓库里没有脚本能重算它，
   而 `PROCESS.md` 阶段 2 交付物写的是「脚本生成的逐帧实测输出」。本轮把场景定义搬进模拟层
   （`MeasureReport`），配编辑器菜单 + 4 条守卫断言。
3. **`docs/captures/` 建起来**（录屏清单 / 命名 / 回看纪律）。视频待录，但"要录哪 6 段、怎么命名、
   回看后写回哪里"先钉死 —— 否则录完就是散在桌面的六个文件。

### 实测

- fast 层：**232 / 232 通过**（+4，全部是 `MeasureReportTests`）
- Unity EditMode 批处理：**234 / 234 通过**，`error CS` 0，测试本体 0.57 s
  （两层差 2 条 = 只在 `UNITY_EDITOR` 下编译的用例：`TrainingDeviceTests` 与 `CsvImportUpdatesAssetAndRejectsInvalidHitbox`）
- `MeasureReport` 的输出与仓库里现有的 `docs/MEASURE.md` **逐字一致** —— 说明上一轮那张表确实是按
  "双方 Cost 2000 / 间距 10m / 靶机每 90F 一枪 / 250 帧"跑出来的，不是手编的
- 阶段门自评扫描（`§5.9` 分层格）：`Simulation/` 里 `UnityEngine` 代码 0 处（唯一命中是注释）、
  `dt`/`deltaTime` 只在注释、`Mathf.` 0 处、裸 `Math.` 只剩 `MechMath.cs` 本体 ——
  原本 `FrameClock` 有两处 `Math.Floor`，这次一并归口（改完两层仍全绿）

### 改动清单

| 文件 | 改动 |
| --- | --- |
| `Simulation/MeasureReport.cs` | 新增。标准对局定义 + 三段渲染（逐帧快照 / 气槽次数 / 落地硬直句） |
| `Simulation/TrainingDummy.cs` | 把 `90` 提成 `FirePeriodFrames` 常量 —— 开火周期与实测表共用一处，避免文案与实现各说一套 |
| `Editor/MeasureReportTool.cs` | 新增。菜单 `DSH/训练/重写 docs/MEASURE.md`、`DSH/训练/预览 docs/MEASURE.md` |
| `Tests/EditMode/MeasureReportTests.cs` | 新增 4 条：漂移守卫 + 命中帧复核 + 气槽表 + 硬直句与曲线同源 |
| `Simulation/MechMath.cs` | 新增 `Floor(double)` —— 消掉 `FrameClock` 里两处裸 `Math.Floor`，让 `C3` 不留例外 |
| `Simulation/FrameClock.cs` | 两处 `Math.Floor` → `MechMath.Floor`（行为不变，纯归口） |
| `docs/captures/README.md` | 新增。命名规则、6 段必录清单、回看后写回哪里 |
| `docs/GATE-EVIDENCE.md` | 汇总改两层实测；待验表里 `G2-4/5`、`G2-12`、`G2-13`、`G2-15` 改写；新增收口复测一节（含 fixture 分布） |
| `docs/PROCESS.md` | 阶段 2 状态行 + 变更记录 v4.0 |
| `README.md` | 菜单表补两条、进度表与"下一步三行"同步、录屏目录说明 |

### 刻意未做

| 项 | 为什么不做 |
| --- | --- |
| 给 `MeasureReport` 加"多机体 / 多场景"参数 | 现在只有一条标准对局。加参数会让"哪张表对应哪个场景"说不清；真要第二条场景就再开一个函数 |
| 把 `MEASURE.md` 接进 pre-commit | 提交前重算会改写工作区，与"提交信息写状态"的纪律打架；现在走"守卫红了 → 人重算" |
| 替人写录屏清单里的结论 | 那是主观判断（`G2-2`/`G2-3`/`G2-6`），程序摆不出来 |
| 在钩子里跑 Unity 层 | 无 CI；Unity 批处理整轮几十秒到几分钟，日常由 pre-commit 的 fast 层把关 |

### 待人工决定

1. **`G2-2` / `G2-3` / `G2-6` 的主观部分**：干净运行（`F1`）下各录一段，清单见 [captures/README.md](captures/README.md)。
   这三条任一不成立，不进阶段 3。
2. **`G2-12` 实体手柄**：虚拟设备覆盖的是绑定表；摇杆死区与扳机行程只能实机看。
3. **`S7` 权重与 `S6` 最终数值**：仍 `[待填]`。调完跑一次 `DSH/训练/重写 docs/MEASURE.md`，
   漂移守卫会告诉你文档该更新了。

---

## 2026-12-06 · 缺陷修复：贴脸重叠导致两台机体一直旋转

### 现象

上机反馈：**玩家机体贴近敌方机体时两者重叠，然后两台机体一直在旋转**。

### 结论：这是两个缺陷叠在一起，不是一个

| # | 缺陷 | 表现 |
| --- | --- | --- |
| ① | **模拟层没有机体间间距** | 两个方块可以站在**同一个点**上（不是"擦身"，是重叠） |
| ② | **瞄准轴在重合时失去定义** | 锁定取 `Atan2(目标 − 自己)`；两者重合时这个方向只剩浮点残差，每帧在 `0` 与 `π` 之间翻，`FaceTowardsLock` 于是每帧朝反方向转 → **永远在转** |

①是"能贴上去"的原因，②是"贴上之后转个不停"的原因。只修①不够（击飞叠在一起、出生点重合仍会退化），
只修②也不够（重叠本身是穿模）。两条一起修。

实测（修复前，120 帧）：

```
[body] 推进 120 帧的最坏间距=7.15e-07 m        ← 完全重合
[body] 120 帧累计转角 玩家=46.551 rad          ← ≈ 7.4 圈
```

### 修法

**① `SimWorld.SeparateOverlaps()`**（每帧在机体 Tick 之后、命中判定之前）

- **只动位置**（新增 `FighterSim.NudgePosition`）：不清速度、不改朝向 —— 推挤是"实体不可重叠"，不是"被撞开"。
  用 `PlaceAt` 会顺手清速度，贴着对手走路的人会每帧被刹停。
- **谁侵入谁退**：速度朝对方的那一方后退；双方都往对方挤（或被击飞叠在一起）才各退一半。
  这一条是必要的 —— 若一律各推一半，"顶着对手走"会把守方当箱子推着满场跑（实测见用例
  `WalkingIntoAStandingEnemyDoesNotShoveThem`）。
- **不做瞬移**：单帧上限 `MaxSeparationPerFrame = 0.25m`（15 m/s），1.2m 的嵌入 5 帧解开，观感是"挤开"。
- **完全重合时按下标给确定方向**（`FallbackDirection`）：方向在本体上无定义，但结果必须可复现（`G2-1`）。
- **高度差 > `SeparationHeightTolerance`（2m）不处理**：灰盒有 3 个高度层，一个在 16m 台子上、
  一个在脚下 0m，水平投影重合不是重叠 —— 不加这条，楼上楼下会互相推。

**② `TargetLock` 的退化保护**

目标水平距离 < `LockFacingMinDistance = 0.2m` 时**保持上一帧的瞄准轴**，不重算 —— 首次就重叠则停在初始值。
修好①之后这一步在实战里基本走不到，但它是"方向无定义"这件事的兜底：出生点重合、被击飞叠在一起、
未来 4 机混战挤成一团，都会走到这里。

**新增三个参数**：`MinFighterSeparation = 1.2`（灰盒机体宽 1m + 受击球半径 0.5m，两球相切 1.0m 加 0.2m 余量）、
`MaxSeparationPerFrame = 0.25`、`SeparationHeightTolerance = 2`、`LockFacingMinDistance = 0.2`。

### 实测

```
[body] 推进 120 帧的最坏间距=1.2 m（最小间距 1.2，修复前 7.15e-07）
[body] 120 帧累计转角 玩家=0 rad 靶机=0 rad（修复前 46.551）
```

- fast 层：**239 / 239 通过**（+7，全部是 `BodySeparationTests`）
- 七条用例盯的是**关系**不是数值：重叠必须被推开、推进去不许穿透、贴上去不许转、顶人不许推着守方走、
  不同层不许互推、推挤不许产生速度、退化时瞄准轴必须收敛后保持
- 既有用例一条未改仍全绿 —— 包括 `CombatSweepTests` 那组"贴脸/背后/超距"位置矩阵（它们原本就在 1.2m 以内，
  现在实际几何变成 1.2m 边界，断言仍成立，语义从"允许重叠"变成"贴着打"）
- **Unity 层本轮没复测**：批处理启动时工程被编辑器占用（Unity Hub 启动的 GUI 实例持有 `Temp/UnityLockfile`），
  报 `Application will terminate with return code 1`、日志无 `error CS`。这是环境锁，不是测试挂 —— 等编辑器关闭后补跑。

### 改动清单

| 文件 | 改动 |
| --- | --- |
| `Simulation/SimWorld.cs` | 新增 `SeparateOverlaps` / `FallbackDirection`，在 `Step` 里紧随机体 Tick 之后调用 |
| `Simulation/FighterSim.cs` | 新增 `internal NudgePosition(Vec2)` —— 只平移，不清速度不清朝向 |
| `Simulation/TargetLock.cs` | 瞄准轴增加退化保护（距离 < `LockFacingMinDistance` 时保持上一帧） |
| `Simulation/SimConfig.cs` | 新增 `MinFighterSeparation` / `MaxSeparationPerFrame` / `SeparationHeightTolerance` / `LockFacingMinDistance` |
| `Tests/EditMode/BodySeparationTests.cs` | 新增 7 条（含改前/改后实测输出） |
| `docs/PROCESS.md` | §5.2 新增「机体互斥」一行；变更记录 v4.1 |

### 刻意未做

| 项 | 为什么不做 |
| --- | --- |
| 质量 / 动量（推挤传递速度） | 格斗游戏里"被撞飞"由受击硬直与击退表达，不该由走路推挤顺手给一个速度。加动量会让贴身立回变成"碰碰车" |
| 推挤被地形挡住（灰盒没有寻路/碰撞） | 灰盒只做水平互斥；地形阻挡是阶段 4 正式场景的事 |
| 垂直方向互斥 | 本作有高度层，垂直靠 `SeparationHeightTolerance` 判定"不在同一层"，而不是把人在空中顶起来 |
| 受击时暂停推挤（hitstop 期间） | 推挤在 hitstop 里也执行是**想要**的：两人叠在一起挨刀时，谁都不该被冻在重叠状态里 |

### 待人工决定

1. **1.2m 够不够**：灰盒机体是 1m 方块。正式机娘肩宽约 1.4m 时，这个值要上调到 ~1.6m，
   否则两个机体会"肩膀重叠"。调 `SimConfig.MinFighterSeparation` 一处，7 条用例会给边界。
2. **0.25m/帧 的推开速度**：偏大 → 贴脸时像"弹开"；偏小 → 挤进去好几帧才解开（穿模可见）。
   调 `MaxSeparationPerFrame`。
3. **要不要"被推时有轻微顿感"**：现在是完全滑动的。若上机觉得"顶着对手没有重量"，正确做法是
   给推挤加一点点位置惯性，而不是改受击硬直。

---

## 2026-12-06 · 缺陷修复：贴脸 BD 绕着敌机转圈（方向基准被实时瞄准轴带着跑）

### 现象

上机反馈：**贴脸 BD 本该贴着敌方飞过去，现在却绕着快速转圈**。

### 诊断：先量轨迹，不猜

把"贴脸（1.2m）+ 按住 Boost 推前 60 帧"的逐帧状态打出来（临时诊断用例）：

```
[bd] t=0   d=1.083 dash=0.0    pos=(0.117, 0)
[bd] t=12  d=1.092 dash=120.0  pos=(1.182, -0.888)
[bd] t=24  d=1.093 dash=-14.6  pos=(0.041, -0.103)
[bd] t=36  d=1.093 dash=120.9  pos=(1.114, -0.979)
[bd] t=48  d=1.093 dash=-14.7  pos=(-0.026, -0.193)
[bd] 最坏间距=0.267   绕敌累计角=22.065 rad
```

位置在敌机周围来回跳、`dash` 角度在 `+120°` 与 `-15°` 之间反复翻 —— 这是**公转**，不是"飞过去"。

### 两个原因，主因不是推挤

| # | 原因 | 机制 |
| --- | --- | --- |
| ① | **推挤预算追不上 BD 速度** | BD 一帧 `22/60 = 0.367m`，推挤上限 `0.25m/帧` → 每帧净嵌入 0.117m，间距在 0.27↔1.2 之间反复，位置每帧剧烈变化 |
| ② | **BD 的方向基准是实时瞄准轴**（主因） | 摇杆方向相对 `_lockFacing`（自身→目标）解算。你飞 0.367m，在 0.6m 的距离上等于把目标方向转过去 ~30°/帧；`_dashFacing` 于是每帧打满 60° 去追一个**自己撑起来**的目标 —— 正反馈环 |

对拍验证②是主因：把互斥整个关掉（只留①不修）重测，绕敌累计角反而涨到 **51.386 rad（8.2 圈）**，
最坏间距 0.004m。也就是"不推挤"不是解法，**冻结方向基准**才是。

### 修法

**① 高速位移不吃机体互斥**（`SimWorld.IgnoresSeparation`）

`BoostDash` / `Step` / `DashEnd` 三种状态跳过互斥 —— 这是"贴着敌机飞过去"的**许可**：
高速段允许掠过，停下后（`Land` / `Idle` / `Walk`）互斥立刻恢复，所以上一轮修的"站着重叠"不会回来。

**② 推挤预算按本帧接近速度放宽**

```csharp
float approach = |dot(速度差, 方向)| / 60f;
float budget   = max(MaxSeparationPerFrame, approach * 1.1f);
```

BD 撞静止目标时预算自动变成 0.4m/帧，追得上；走路（0.1m/帧）仍按 0.25m 慢慢挤。
这样别的"高速贴上来"（被击飞砸在人身上）也不会留永久嵌入。

**③ BD 方向基准冻结**（主因的修法）

新增 `_dashReferenceAxis`：**起手那一刻**取瞄准轴，整个 BD 期间不再刷新；摇杆方向相对它解算。

- 推"前" = 朝起手时的目标方向一路飞 → **贴着敌机穿过去**（实测 60 帧后 x 从 0 到 21.8m，笔直）
- BD 中推左右仍相对这个固定轴转向（BDC 变向保留）
- 机体朝向（`Facing`）仍实时收向瞄准轴 —— 朝向是视觉，不再反馈到位移

**④ 起手分支里那条隐藏的坑**

`TryBeginBoostDash` 在按住 Boost 期间每帧都会被调用（然后被"方向没变"拦掉）。
所以 `_dashReferenceAxis` **只能在通过全部检查之后落定**，且"正在喷"时沿用旧轴：

```csharp
bool alreadyDashing = State == FighterState.BoostDash;
float axis = alreadyDashing ? _dashReferenceAxis : ReferenceAxis;   // 不能无条件取 ReferenceAxis
...
_dashReferenceAxis = axis;   // 扣费成功之后才写
```

无条件写在前面，等于把刚冻结的轴又刷成实时的，贴脸 BD 立刻退回自转。

### 实测

```
[bd] t=0   d=0.833 dash=0.0   pos=(0.367, 0)
[bd] t=12  d=3.567 dash=0.0   pos=(4.767, 0)
[bd] t=59  d=20.556 dash=0.0  pos=(21.756, 0)
[bd] 最坏间距=0.1   绕敌累计角=3.142 rad（= π：从正前飞到正后方，翻一次）
```

- fast 层：**242 / 242 通过**（+3）
  - `PointBlankBoostDashFliesPastInsteadOfOrbiting` —— 飞出去 > 5m 且绕敌角 < π + 0.5
  - `DashIntoTheEnemyIsSeparatedAgainOnceItEnds` —— 高速段允许掠过，停下后必须回到最小间距
  - `RepeatedBoostPressesDoNotRefreezeTheDashAxis` —— 输入源每帧报 Pressed 也不许改变飞行方向
- **Unity 层仍未复测**：编辑器实例持续占用工程（`Temp/UnityLockfile`），批处理在 licensing 段就退出。

### 改动清单

| 文件 | 改动 |
| --- | --- |
| `Simulation/FighterSim.cs` | 新增 `_dashReferenceAxis` / `DashSpaceDirection`；`UpdateBoostDash` 改用冻结轴；`TryBeginBoostDash` 的 `axis` 取法与落定时机；`PlaceAt` 重置；哈希纳入 |
| `Simulation/SimWorld.cs` | `SeparateOverlaps` 跳过 `BoostDash` / `Step` / `DashEnd`；推挤预算按接近速度放宽 |
| `Tests/EditMode/BodySeparationTests.cs` | 新增 3 条（含改前/改后实测输出） |
| `docs/PROCESS.md` | §5.2 新增「BD 方向基准」一行；变更记录 v4.2 |

### 刻意未做

| 项 | 为什么不做 |
| --- | --- |
| BD 期间继续追目标（"追踪型 BD"） | 那正是这次 bug 的成因。要"自动追"就得有独立开关与单独的收敛判据，不能在方向解算里顺手做 |
| 穿过目标后自动掉头（现在按住前会掉头回来） | 掉头是"推前 = 朝目标"的直接结果，不是 bug。要"冲过去不回头"应该改摇杆语义，属规格改动 |
| 高速时也互斥（把 BD 弹开） | 那就是"撞墙"而不是"掠过"，与"各向 BD"的位移手感冲突 |
| 推挤传递速度 | 同上一批：击退由受击硬直表达，不该由走路推挤给速度 |

### 待人工决定

1. **贴脸时相机可能也在绕**：`LockCameraSolver` 的 `nearPull` 在两机极近时会把机位推开，
   如果你的"绕圈"感更多来自画面而不是机体，那是相机侧的事（改 `LockCameraNearPullMax`），不是这次的位移。
   上机时请分开判断：**机体有没有从敌机身上穿过去**（这次已修）vs **画面有没有绕着转**（相机侧）。
2. **BD 中不追目标**是否符合预期：现在目标跑开时，BD 方向不会自动修正，要你自己推摇杆。
   若要"锁定 BD 自动朝目标纠偏"，需要另加一个收敛项（并解决它和这次的公转问题不冲突）。
3. **穿过敌人后掉头回来是否可接受**：按住前冲过目标后会掉头再冲，观感是"来回穿刺"。
   要停住得靠松手或换方向 —— 这与本家"锁定 BD 朝目标"一致，但值得上机确认手感。

---

## 2026-12-06 · 需求变更：锁定不再接管"静止时的机身朝向"

### 现象与判断

上机反馈：**不要在落地时强制把角色视角锁定到当前锁定的敌人身上**。

查代码后确认 sim 侧落地那一帧**没有**改朝向（`OnLanded` 只清速度、回满气、进 `Land`；`TickLocked` 不转身）。
真正的来源是**落地之后**：`TickGroundedFree` 顶部无条件调 `FaceTowardsLock()`，注释写着"没输入也要收" ——
于是落地那一刻无论机身朝哪（BD 穿过对手、侧移落地），都会以 **30°/帧** 自动拧回对手。

而**锁定相机的机构型要用 `playerFacing`**（`LockCameraSolver.Solve(playerFoot, playerFacing, targetFoot, …)`），
机身一转，相机构图跟着转 —— 玩家看到的就是"一落地，视角被强行甩到敌人身上"。

也就是说：这不是 bug，是 v2.7 时代写死的设计（"站着不动也要面对对手，否则像锁定没生效"）。
现在按手感反馈改成**不接管静止朝向**。

### 改法

`TickGroundedFree` 里把 `FaceTowardsLock()` 从函数顶部移到"有方向输入"的分支内：

```csharp
if (intent.HasDirection)
{
    if (_hasLockTarget && _cfg.LockHoldsFacing) FaceTowardsLock();   // 只在动的时候收
    else FaceTowards(intent.Stick, _cfg.WalkTurnDegreesPerFrame);
    ...
}
else { /* Idle：保持当前朝向，不转 */ }
```

于是：**静止 / 着地硬直 / 滑行段一律保持当前朝向**；出招仍由 `lock_turn` 瞬转对准；
锁定依旧决定**输入坐标系**（推前 = 朝对手走）与射击方向，只是不再替玩家转身。

**AI 需要一个显式入口**：靶机没有摇杆，原来就是靠"静止也收"来瞄准的。新增
`FighterSim.AimAtLock()`，由 `SimulationDriver` 每个逻辑帧对靶机调用一次。
不加这条，靶机就会背对玩家开枪 —— 侧移一步就全空（实测：闪避用例从 3 次掉到 1 次）。

### 实测

- fast 层：**244 / 244 通过**
- 行为断言（新增/改写）：
  - `LockedFighterKeepsItsFacingWhileIdle` —— 静止 40 帧，朝向保持 π 不动（改前会收到 0）
  - `LockedFighterTurnsToTheTargetOnceItMoves` —— 一旦有方向输入，仍以 30°/帧 收向瞄准轴
  - `LandingDoesNotSnapTheBodyBackToTheTarget` —— 侧移 BD → 落地 → 静置 70 帧，朝向不变
  - `ThreeIncomingShotsAreEvadedByActualSteps` 补 `dummy.AimAtLock()`（AI 瞄准）
  - `ThreeHitsCanBeCancelledOnEachRoute` 的"能不能打中"判据改回**机身朝向**（弹道按 `Facing` 算），
    没对准就先走一步让机身转过来
- 既有锁定断言一条未动仍全绿（切换 / 遮挡 / 死亡自动切 / `lock_turn` 瞬转）

### 改动清单

| 文件 | 改动 |
| --- | --- |
| `Simulation/FighterSim.cs` | `TickGroundedFree` 的转向收进"有方向输入"分支；新增 `public AimAtLock()` |
| `Presentation/SimulationDriver.cs` | 靶机每帧 `AimAtLock()` |
| `Tests/EditMode/TargetLockTests.cs` | 拆分 idle 用例 + 新增落地不甩头用例 |
| `Tests/EditMode/CombatSweepTests.cs` | 闪避用例补 AI 瞄准；取消路线判据改回机身朝向 |
| `docs/PROCESS.md` | §5.4 新增「锁定与机身朝向」行；变更记录 v4.3 |

### 刻意未做

| 项 | 为什么不做 |
| --- | --- |
| 让相机不依赖 `playerFacing` | 相机构型（背后 46° 俯视、按朝向侧移躲机身）本来就要用到朝向；改它是重写 §5.4 的六机位映射，代价远大于收益 |
| 锁定期间完全不转身（连移动也不转） | 那样"推前 = 朝对手"的坐标系会立刻失效，侧移/后退 BD 全乱 |
| AI 用摇杆模拟瞄准 | 靶机只是灰盒陪练，`AimAtLock()` 一行就够；等阶段 3 做真 AI 再换 |

### 待人工决定

1. **落地后静止时"背对对手"能不能接受**：现在会保持落地朝向，如果上机觉得"锁定了却看不见对手"很别扭，
   可以退回"静止时慢速收（比如 10°/帧）"，比原来的 30°/帧 柔和，但仍会转。
2. **射击要不要自动对准**（`br` 的 `lock_turn` 目前是 0）：现在打枪要求机身先对准（靠移动转），
   若觉得"按了射击却空挥"很难受，把 `moves.csv` 里 `br` 的 `lock_turn` 改成 1 即可（起手瞬转面向目标）。
