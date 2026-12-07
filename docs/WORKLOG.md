# 工作记录（`P4`：每批改动四条 + 刻意未做）

只记「这一批动了什么、怎么验的、刻意没做什么」。结论性的门槛证据在
[GATE-EVIDENCE.md](GATE-EVIDENCE.md)，本文件不重复贴原始输出。

**归档政策**：本文件仅保留最近 5–10 批改动；更早记录按阶段归档至 `docs/worklogs/`。
- 早期记录（2026-12-05 ~ 2026-12-06 阶段 2 前期 24 批）：[worklogs/stage2-2026-12-part1.md](worklogs/stage2-2026-12-part1.md)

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
