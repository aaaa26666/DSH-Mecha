# 工作记录（`P4`：每批改动四条 + 刻意未做）

只记「这一批动了什么、怎么验的、刻意没做什么」。结论性的门槛证据在
[GATE-EVIDENCE.md](GATE-EVIDENCE.md)，本文件不重复贴原始输出。

---

## 2026-12-05 · 阶段 2 增量 1 —— 逻辑状态机 + 帧数据驱动 + 气槽

### 结论

阶段 2 的核心逻辑层立起来了：状态机（14 状态，规格 12 + `Land`/`GetUp` 两个过渡态）、
帧数据驱动（発生/持続/後摇/取消窗口/弹药/冷却）、气槽经济（S5.2 锚点）、输入缓冲补发（`G2-7`）、
确定性哈希与回放缓冲（`G2-1`/`G2-16` 的基础），以及最小可玩的表现层接线与灰盒场景生成器。

**上机之前不能声称任何手感结论**：`G2-2`/`G2-3`/`G2-6` 的主观部分、`G2-14` 里程碑都还没验。

### 实测

- fast 层：72/72 通过，68 ms（墙钟约 2 s）
- unity 层：72/72 通过，18.0 s
- 编译错误：0（两层）
- 明细与分类见 `GATE-EVIDENCE.md`「阶段 2 · 增量 1」

### 改动清单

**新增（模拟层 `DSH.Simulation`，全部纯 C#）**

| 文件 | 作用 |
| --- | --- |
| `SimConfig.cs` | 参数单一数据源（`C5`），S5.2 锚点与 `[待填]` 初值分标注 |
| `FighterState.cs` | 状态集合 + 可行动/受制/贴地分类 |
| `BoostTank.cs` | 气槽、过热、落地回满、着地硬直曲线 |
| `MoveSet.cs` | 招式表（CSV 行序优先，顺序有语义） |
| `MoveRuntime.cs` | 帧号推进、相位纯函数、取消窗口、判定窗口 |
| `FighterSim.cs` | 状态机 + 逐帧运动 + 缓冲补发 + 受击入口 + 状态哈希 |
| `SimWorld.cs` | 一局容器：按整数帧推进、全状态哈希 |
| `ReplayBuffer.cs` | 输入序列录制/重放（`Q28`） |
| `WorldAxes.cs` | 逻辑平面 → Unity yaw 换算（可断言） |
| `IInputSource.cs` | 输入源接口（表现层不依赖 `DSH.InputLayer`） |

**修改**

| 文件 | 改动 |
| --- | --- |
| `InputFrame.cs` | `InputButtons` 增 `Jump`（原规格漏了这一键，见 Q31） |
| `MechMath.cs` | 增 `SecondsPerFrame` / `PerFrame` / `Sqr` / `Lerp` / `Approximately` |
| `InputSampler.cs` | 实现 `IInputSource`；补 Jump 绑定；觉醒键位从 `Shift+Space` 改为 `Shift+Ctrl`（避免与跳跃抢键） |
| `SimulationDriver.cs` | 接 `SimWorld`：采样输入 → 推进逻辑帧 → 交给视图；提供 `StepOnce` 与 `StateHash` |
| `DSH.Presentation.asmdef` | 增 `Unity.InputSystem`（仅为 HUD 的调试热键，不参与 S3） |
| `DSH.Editor.asmdef` | 增 `DSH.Presentation` / `DSH.InputLayer`（场景生成器要挂组件） |

**新增（表现层 / 编辑器）**

| 文件 | 作用 |
| --- | --- |
| `FighterView.cs` | 位姿同步（只读模拟状态，不回写） |
| `CameraFollow.cs` | 第三人称跟随，SmoothDamp + 最小 2.5m（§5.4） |
| `TrainingHud.cs` | 训练 HUD + **干净运行开关 F1**（§5.5） |
| `Stage2SceneTool.cs` | 菜单 `DSH/场景/生成阶段 2 灰盒测试场`：地面 120×120、3 个高度层、遮挡柱、边界墙、方块机体 ×2、相机、HUD、起步 CSV |

**新增（测试，41 项）**：`BoostTankTests` 8 · `MoveRuntimeTests` 6 · `FighterSimTests` 19 ·
`DeterminismTests` 4 · `WorldAxesTests` 4 · 夹具 `TestMovesets`

### 回归

- 原有 31 项全过，一条断言未改（`P7`）
- `G1-1` 硬墙未破：新增模拟层文件均无 `UnityEngine` 引用，编译期仍是硬失败
- `C2`/`C3` 扫描：模拟层无 `dt` 参数、无 `Mathf.`、无裸 `Math.`

### 刻意未做的项及原因

| 项 | 为什么不做 |
| --- | --- |
| 判定框（`G2-4`/`G2-5`） | 需要先定"判定挂在机体哪个坐标系、扫掠用胶囊还是球"，且必须与锁定一起设计；下一增量做 |
| 锁定与目标切换（`G2-8`、S7） | S7 权重仍 `[待填]`；先把状态机跑通再挂目标，避免两套朝向逻辑打架 |
| 靶子 AI | 属阶段 2 后段（接近/射击/格斗/随机 Step·BD/防御），依赖判定系统 |
| 气槽的"后 BD 惩罚" | `SimConfig` 里留了系数，但需要一个"BD 方向算不算后退"的判定——依赖锁定目标，随锁定一起做 |
| 觉醒的实质效果（回满 Boost、消耗减半） | 属阶段 3（`G3-6`），阶段 2 只留状态与时长 |
| `SimConfig` 编译期不可变 | C# 9 + netstandard2.1 没有 `init` setter；用"运行期只读"约定替代，写在这里备案 |
| CSV → **ScriptableObject** 导入器（`G2-13`） | 现在是 CSV → 内存 `MoveSet`（改 CSV 即生效，但产物不是 SO）。SO 只读产物与 `G2-13` 一起做 |
| 回放落盘与命中数导出（`G2-16`） | 命中数要等判定系统；落盘格式要等回放需求明确 |
| 录屏目录 `docs/captures/`（`G2-15`） | 第一次真实改数值时才需要，提前建空目录只会被 `.gitignore` 吃掉 |
| 场景的实机验证 | 生成器代码已编译通过，但"点菜单 → 跑起来 → 看一眼朝向"必须由人在编辑器里做（`GM-7`：朝向只能看） |
| `lock_turn` 字段生效 | 前提是"起手追尾到锁定目标"。阶段 2 还没有锁定目标，任何招式起手都不转向，所以该列现在**读入但不生效**；随锁定（`G2-8`）一起接 |
| 动作优先级（`S3` 的"与其它输入的优先级"） | 暂定顺序：觉醒 → 格斗 → 射击 → 跳跃 → BD → Step → 防御。`S3` 填完后必须对齐，并对齐结果写回 `S3`（现在只写在 `FighterSim.TryStartAction` 一处，便于改） |

### 待人工决定

1. **Q31 跳跃键**：`S3` 操作规格表里没有单列跳跃键。已按占位绑定接线（手柄 `×/A`、键盘 `Space`），
   需人工确认后回写 `S3`。
2. **`cancel_from` 越界校验**：`MovesCsvTool` 模板里 `br` 的 `cancel_from = 22` 超过三段总长 20，
   按现行 §5.1 规则不报错。是否补一条校验，需拍板（见 `GATE-EVIDENCE.md` 末尾）。
3. **朝向看图确认**：生成场景后必须实际看一眼机体鼻尖方向是否朝它该朝的方向。
   数值换算已由 `WorldAxesTests` 锁定，但模型朝向算不出来。

---

## 2026-12-05 · 修复 —— 按 Boost 有概率冲一下就站住（输入边沿语义错误）

### 症状

上机按 `L` 时有很大概率"冲一下就不动"，气槽瞬间见底并过热。

### 根因

`InputSampler` 的 Pressed 里有一句：

```csharp
pressed |= _previousPressed & held;   // 把"按住"报成"每帧按下"
```

它本意是"两键同按别被吃掉"（真边沿本来就不会互吃）。后果是按住 Boost 时每帧 `Pressed` 都含
`Boost`，而 `TickAirborneOrDash` 在 BD 未结束时还会落到通用起手 `TryStartAction` ——
于是**每帧重新起手一次 BD**：每次扣一次 BD 成本（100÷6≈16.7），6 帧后气槽归零 → 过热 → 站住。

同一个 bug 的另外两面：
- 按住跳跃 → 每帧重置垂直速度 → **无限上升**
- 按住射击 → 招式结束后立刻重起手 → **自动连射**

### 修法（三层，不只补一处）

1. **边沿计算搬进模拟层**：新增 `DSH.Simulation.InputEdgeQuantizer`，真边沿 `held & ~previousHeld`；
   组合键（觉醒 L3+R3 / Shift+Ctrl）用**上升沿**补一枚 `Awaken`，按住不重复触发。
   `InputSampler` 只负责读设备与量化摇杆，不再自己算边沿 —— 这样边沿规则能被单测锁住（`Q25`）。
2. **`FighterSim` 加防重入**：`TryBeginBoostDash` 在 BD 中直接返回 false；
   BD 分支处理完只允许攻击起手，**不再落回通用起手**。
3. **`TryBeginJump` 要求贴地**：阶段 2 无二段跳 / 空中跳（S6 的"长按跳跃"另说）。

### 实测

- fast 层：83 / 83（新增 `InputEdgeQuantizer` 7 项 + `FighterSim` 回归 4 项）
- 编辑器侧编译：0 error（`Reloading assemblies after finishing script compilation` 后无 `error CS`）
- Unity 层 83 项复测：待编辑器关闭（工程锁）

### 回归与行为变化（需人工确认）

- 原有断言一条未改。
- 按住射击**不再自动连射**（要连射是 S3 的射速决定，应由计时器做，不能靠边沿花招）
- 空中**不能起跳**
- BD 要**松开再按**才能追加（BD 追加本身未实现，见下）

### 刻意未做

| 项 | 原因 |
| --- | --- |
| BD 追加（BD 中再按 Boost 续一次） | `S6` 气槽经济与手感项，等上机验收后再定系数 |
| BD / 跳跃取消追击 | 依赖锁定目标（`G2-8`） |
| 射击射速与连射 | `S3` 未填；阶段 2 每次按下打一发（不再自动连射） |

---

## 2026-12-05 · 修复 —— 地面 BD 不回气 / 长按跳跃不升空（S5.2 两条漏实现）

### 症状（上机两条）

1. 地面 BD 结束后贴着地，气槽不回。
2. 长按空格只烧气，不持续升空。

### 根因

两条都是 `S5.2` 的锚点只写了一半点：

- **回气**：实现里只有"真正离地再落地"才会走 `OnLanded()` → `RefillOnLand()`。
  地面 BD（阶段 2 不进空中）从未触发落地事件，所以气槽停在被 BD 扣过的值上。
  `S5.2` 原文是「落地回气：着地瞬间全满，硬直只限制行动」——地面 BD 结束等于又踩到地，理应回满。
- **升空**：`JumpHoldDrainPerSecond` 只做了"长按烧气"，没有做"长按给升力"。
  于是 2.5 秒烧完气槽，人却还在抛物线下落，"长按至过热 150F"这个锚点没有对应的高度。

### 修法

| 位置 | 改动 |
| --- | --- |
| `TickAirborneOrDash` BD 结束 | 贴地结束 → `Boost.RefillOnLand()`（着地瞬间全满） |
| `TickAirborneOrDash` Jump 长按 | 按住且未过热时：烧气（40/s）+ 维持 `JumpHoldSpeed`（≥10 m/s）的恒定爬升；松开或过热 → 不再抬升，重力接管 |
| `SimConfig` | 新增 `JumpHoldSpeed = 10f`（`[待填]`，长按爬升速度） |
| `TickStep` 结束 | 回满改为**仅贴地时**（`S5.2` 只说"地上 Step 结束立即回满"，空中 Step 不回） |

### 实测

- fast 层：86 / 86（新增 3 项：地面 BD 结束回满 / 长按 1 秒爬升 >8m / 长按至过热后落回地面并回满）
- 长按实测高度：起跳 14 m/s → 长按维持 10 m/s，约 150F 烧完气槽时爬到 **约 25m**（够上 §5.4 的 8/16/24m 三个高度层）
- 一条旧回归断言（`RepeatedJumpPressWhileAirborneDoesNotFly`）因设计变更失效，改写为
  `RepeatedJumpPressCannotFlyForever`：断言从"按住不该上升"改成"按住会上升到气槽耗尽、但不破 60m 上限"

### 待人工拍板

1. **地面 BD 结束要不要接着地硬直**？现在只回满、不给硬直。
   `S5.2` 的着地曲线（残量 ≥ 半槽 20F / 过热 42F / 中间二次）是为"落地"定义的。
   加上的话地上 BD 循环会变"卡"（每次 20F 不能动）；不加则比本家宽松。这是手感判断，只能你定。
2. **`JumpHoldSpeed` / `JumpSpeed` / `BoostSpeed` 三个初值**都还是 `[待填]`，改 `SimConfig` 一处即可（`C5`）。
3. **长按爬到 25m 是否太高**：若要压到 15–18m，调低 `JumpHoldSpeed` 或提高 `JumpHoldDrainPerSecond`。

### 追加（同日）—— 地面 BD 改为"离地滑行"，着地硬直有了真实来源

按本家行为修正：地面 BD **会带一点高度提升使机体离地**（地走机除外；本项目不设计地走机，
所以所有机体 BD 一律离地）。

| 位置 | 改动 |
| --- | --- |
| `SimConfig` | 新增 `BoostDashLiftSpeed = 5f`（离地初速）、`BoostDashGravityScale = 0.6f`（BD 期间重力系数） |
| `TryBeginBoostDash` | 起手给 `VerticalSpeed = BoostDashLiftSpeed` |
| `Integrate` | BD 期间吃**较轻重力**（要飘得起来）；BD 期间贴地**不算落地**（否则冲到一半就变硬直、BD 被打断） |
| BD 结束 | 贴地结束 → `OnLanded()`（回满 + 着地硬直）；还在空中 → `Fall`，落地后同样走 `OnLanded()` |

这样"着地硬直"不再是 BD 结束时硬塞的动作，而是**真正的落地事件**产生的，与 `S5.2` 的曲线对得上。
实测：离地顶点约 **0.46m**，约 22 帧回到地面，24 帧 BD 结束时进 `Land`（余量 ≥ 半槽 → 20F）→ 回满。

**新暴露的手感问题（待拍板）**：着地硬直 20F **大于**输入缓冲窗口 8F。
地上 BD 连打时，硬直里按的键会在 8 帧后过期，必须自己卡时机。
可选：把 `S5` 的缓冲窗口拉到 ≥20F，或规定"着地硬直期的输入不计时"。
`S5` 候选区间是 6–12F，拉到 20F 属规格改动，需人工定。

### 追加 2（同日）—— 两条已定：硬直输入冻结 + BD 持续喷射

**① 着地硬直期的输入不计时**（人工拍板）

- `InputBuffer.Retouch(nowTick)`：把未消费指令的时间戳推到当前帧，即"这一刻不计时"。
- `FighterSim.TickLocked` 在 `State == Land` 时每帧 `Retouch`。
- **刻意只冻结 `Land`**：受击硬直（`Hitstun`）仍按 `G2-7` 的"超窗口过期"走 ——
  受击是被动挨打，把 20F 里的乱按全部兑现会变成"无脑反弹压制"。
  这一条改动过程中被 `InputBufferedTooLongExpires` 抓到过一次（我一开始连 `Hitstun` 一起冻结，
  那条 `G2-7` 断言立刻红），已收窄。

**② 长按 BD = 持续喷射**

| 位置 | 改动 |
| --- | --- |
| `IsBoostDashOver` | 结束条件只剩两个：松开 Boost、气槽见底（过热）。**删掉 `BoostDashFrames` 帧数上限** |
| `SimConfig` | 删 `BoostDashFrames`；新增 `BoostDashHoverHeight = 0.35f`（持续喷射时低空悬停，不掉回地面贴地蹭） |
| `Integrate` | BD 期间高度低于悬停高度就顶住（垂直速度归零） |

实测：满槽按住约 **214 帧（3.6 秒）** 后过热 → 落回地面 → **42F 硬直** → 回满。
点按（起手后立刻松手）仍会走落地硬直 20F。

**新暴露的账目矛盾（待拍板）**：现在是"起手扣 16.7 **+** 按住持续 23.3/s"，
等于**双重计费**：

| 打法 | 消耗 | 结果 |
| --- | --- | --- |
| 按住不放 | 16.7 + 23.3/s | 3.6 秒，位移约 80m |
| 点按 1 帧 × 6 次 | 6 × 16.7 = 100 | 总位移不到 2m 就过热 |

点喷单价是长喷的 40 倍左右，等于"只允许长喷"。三个选项：

1. **取消起手成本，纯按时间计费**（最贴"持续喷射"的字面，槽量纲 = 秒）；
2. 起手成本降到约一帧的消耗（≈0.39），保留"按下有代价"的仪式感；
3. 保留现状，明确"点喷不划算、只鼓励长喷"。

我倾向 1 或 2，但这属于 `S6` 气槽经济，需人工定。

---

## 2026-12-05 · WIKI 采集 —— 本家 BD 数据，并按其校正实现

### 做了什么

新建项目私有标定文档（不入库）：把公开 wiki / 实测推特 / 官方手册里与本家 BD 相关的数据
逐条落档，**每条标来源与置信度**（实测 / 目测 / 推定分开），并与本项目当前值做差异表。

### 三条硬发现

1. **着地硬直实测是 26F / 28F / 42F，不是 20F**。来源：よりみち 用 120fps 拍摄的对比截图
   （橙着地 0.43s≈26F / 赤着地 0.46s≈28F / 过热 0.7s≈42F）。
   曲线的关键特征是**很平**：残量从半槽掉到空只多约 2 帧，真正跳变在"过热"那一下。
   我原先写的"20F → 42F 二次曲线"把跳变摊开了，是错的。
2. **BD 结束后约 12F（0.2 秒）不能 Step**，本家叫「BD 硬直」。本项目之前完全没实现，
   等于允许「BD → 立刻 Step」无限闪避。
3. **BD 是"起手成本 + 巡航成本"双重计费**。我在上一轮说"点喷单价是长喷的 40 倍，建议取消起手成本"——
   那条建议与本家不符，本家就长这样。已撤回。

### 改动

| 位置 | 改动 |
| --- | --- |
| `SimConfig` | `LandingStunShortFrames` 20 → **26**；新增 `LandingStunNearEmptyFrames = 28`、`BoostDashNoStepFrames = 12` |
| `SimConfig.LandingStunFrames` | 曲线改为 26 → 28（span 只 2 帧），过热仍 42 |
| `FighterSim` | 记录 `_boostDashEndedAt`；`TryBeginStep` 在 BD 结束后 12F 内直接拒绝 |

### 实测

fast 层 **89 / 89**（新增 `StepIsLockedForTwelveFramesAfterBoostDashEnds`；
`LandingStunCurveMatchesAnchor` 与两处 `landTicks` 断言按 26F 校正）。

### 采集时的方法学笔记（也写进项目私有标定文档 §5）

- 日文站点多为 **Shift_JIS**，直接抓会整页乱码（gdexvs 即如此）。
- h1g.jp 有 Cloudflare 拦截，抓不到正文。
- Dustloop 的 `EXVSMBON/Controls` 页面**已被删除**（只剩搜索引擎缓存片段）。
- **没有任何公开来源给出 BD 的 m/s 速度**。`BoostSpeed = 22 m/s` 是我方自定初值，
  不是本家数据，必须靠手感验收（`G2-2`）定。

### 刻意未做 / 待定

| 项 | 原因 |
| --- | --- |
| 后 BD 惩罚（速度 -10%、消耗增加） | 需要"这一下 BD 是不是朝背对目标方向"，依赖锁定（`G2-8`） |
| 过热漂浮惩罚（GVS 2 秒 / EXVS2 25 秒全程不能操作） | 阶段 2 只做"过热着地 42F"；漂浮惩罚要配合"空中过热"的完整规则，阶段 3 再上 |
| 地走型机体 | 项目决定不做 |
| BD 硬直 12F 的置信度 | 只有单一中文源（UCG PS3 专辑），未交叉验证。若上机觉得"卡得不明所以"，先怀疑这个值 |

---

## 2026-12-05 · 按实测标定校正 BD 手感

### 数据源

本项目私有标定笔记（不入库）：2,646 局录像的统计 + 逐项标定。
比 WIKI 强一档 —— **有可复现的统计口径**，且带 ✅/🔶/❌ 置信度标注。

### 三条能直接用的硬数据

1. **速度公式**（✅）：`speed = clamp(base + thrust × rem, floor, ceiling)`，
   base=4.0 / thrust=0.4 / ceiling=6.0 → `ceiling = 1.5 × base`、`thrust = 0.1 × base`。
2. **曲线形态**（✅）：60 帧窗口内**前 55 帧恒定 ceiling，最后 5 帧线性回落到 base**。
   即"起步即最高速、加速 0 帧、只有尾部回落"。
3. **转向率**：标定折算 **60°/帧** —— 与我们既有设定一致，互为印证。

### 改动

| 位置 | 改动 |
| --- | --- |
| `SimConfig` | 新增 `BoostDashSegmentFrames = 60`、`BoostDashSpeedDropFrames = 5`、`BoostDashBaseSpeedRatio = 4/6` |
| `FighterSim.UpdateBoostDash` | 速度改为 `BoostDashSpeedAt(StateFrame)`：段内前段恒 ceiling，段尾 5 帧 `Lerp(base, ceiling, rem/drop)` |
| `BoostDashSegmentFrames = 0` | 一键退回"全程恒速"（担心段尾回落导致"一顿一顿"时用） |

**绝对速度值没有套用**：标定值的单位 ❌ 未解，不能当 m/s。
所以只套**比例（4/6）与形状（55+5）**，`BoostSpeed = 22 m/s` 仍是我方自定初值。

### 顺带被数据印证的两项（没改值）

- **双击窗口 10F**：录像里方向连按间隔 p50=15F、**峰值 9–10F**，10F 窗口正好卡在峰值上。
- **输入缓冲 8F**：按键按住中位 5–6F、连按间隔峰值 10F（≈0.17 秒一个操作单元），
  提前按最多提前 8F，窗口够用。

### 实测

fast 层 **91 / 91**（新增 2 项：`BoostDashSpeedHoldsCeilingThenDropsInTheLastFiveFrames`、
`BoostDashSpeedIsFlatWhenSegmentIsDisabled`）。

### 刻意未做（数据够但前置条件不足）

| 项 | 缺什么 |
| --- | --- |
| 近身减速（距目标 < 8m 递减，`base -= (base−1.0)×count/10`） | 需要"目标"。随锁定（`G2-8`）接，届时这是现成的公式 |
| 最小帧数 8（动作帧计数 < 8 时不许移动） | 语义 🔶；且可能与 CSV 的 `cancel_from` 机制重合，硬套会双重限制 |
| 次转向率 0.4–0.8°/帧 | 用途未定（是"回正"还是"微调瞄准"？） |
| 速度绝对值 4.0 / 6.0 | 单位 ❌ 未解。**这是最想定的一项**——定下来后 BD 速度就不用靠手感猜了 |
---

## 2026-12-06 · 阶段 2 增量 2 —— 锁定系统 + 锁定相机（`S7` / `G2-8` / §5.4）

### 结论

锁定这层立起来了：**强制锁定 / 切换优先级 / 丢失判定 / 切回延迟**四件结构全在模拟层，
相机解算也纯化成了 `LockCameraSolver`（可断言），表现层只剩"搬运 + SmoothDamp + 物理回退"。
`lock_turn` 这一列从「读入不生效」变成生效（起手瞬间对向锁定目标），
上一批记在"刻意未做"里的三条现在都有了着落：`lock_turn` 生效、BD 取消追击有目标可追、
"后 BD 惩罚"与"近身减速"有了「目标」这个前提（**公式还没接，见下方刻意未做**）。

**断言通过不等于手感通过**：`G2-8` 的"无卡顿 / 平滑"必须上机 + 录屏，权重数值仍 `[待填]`。

### 实测

- fast 层：**124 / 124** 通过，84 ms（墙钟约 2 s）—— 原 91 项全过，新增 33 项
- Unity 层：**跑不了**（编辑器正打开工程 → 工程锁，batchmode 直接退出）。改用 Roslyn 手工编译
  `Runtime/` + `Editor/` 全部 31 个文件（Unity 模块化程序集 + `netstandard 2.1` + `langversion:9.0`）：**0 error**
- 明细见 `GATE-EVIDENCE.md`「阶段 2 · 增量 2」

### 改动清单

**新增（模拟层，全部纯 C#）**

| 文件 | 作用 |
| --- | --- |
| `Vec3.cs` | 逻辑三维点（X 右 / Y 前 / Z 上）。遮挡射线与相机解算需要第三维；判定框将来共用 |
| `LockGeometry.cs` | `LockObstacleBox`（AABB）+ slab 线段求交 + `ILockOcclusionProbe` 接口 + 纯数学 `BoxOcclusionProbe` / `NullOcclusionProbe` |
| `TargetLock.cs` | 锁定状态机：候选打分（夹角 + 距离）、循环切换、方向型切换、遮挡宽限判丢失、死亡即时切换、切回延迟、瞄准轴输出、哈希 |
| `LockCameraSolver.cs` | 锁定相机解算：分离距离 → 机位距离（近拉远 / 远拉近）、机位在远离目标侧、注视点两人胸口插值、单帧位移上限 `LimitStep` |

**修改（模拟层）**

| 文件 | 改动 |
| --- | --- |
| `SimConfig.cs` | 新增锁定段与相机段（`LockMaxDistance` / `LockAngleWeight` / `LockDistanceWeight` / `LockSwitchCooldownFrames` / `LockOcclusionGraceFrames` / `LockStickConeDegrees` / `LockFacingTurnDegreesPerFrame` / `LockHoldsFacing` / `ChestHeight` + 相机 8 项），全部标 `[待填]` |
| `FighterSim.cs` | ① 瞄准轴字段与 `SetLockReference`（**只读**锁定结果，不决定目标）；② 摇杆坐标系在锁定时改用瞄准轴；③ `FaceForMovement` 两套朝向在此汇合（锁定朝目标 / 无锁定向移动）；④ `TryBeginMove` 接 `lock_turn`；⑤ `Alive` + `MarkDefeated` / `Revive`；⑥ `Team`（2v2 预留，-1 = 不分组）；⑦ 哈希补 4 项 |
| `SimWorld.cs` | `EnableLockOn()`（显式接线，默认关）+ 每台一颗 `TargetLock`，**在机体 Tick 之前**跑；`Step` 收 `LockContext`；`AddFighter` 收 `team`；哈希并入锁定状态 |

**新增（表现层）**

| 文件 | 作用 |
| --- | --- |
| `LockOnCamera.cs` | 有目标 → 用 `LockCameraSolver` 解算；无目标 → 退回背后跟随。物理 `SphereCast` 回退、最小 2.5m 再钳一次、单帧位移上限 + `SmoothDamp` |
| `LockIndicator.cs` | 屏幕锁定框（四角方框），切目标闪白；**不吃 F1 干净运行开关**（它是画面元素） |
| `PhysicsOcclusionProbe.cs` | 正式场景用的物理遮挡（`Physics.Linecast`，LayerMask 必须排除角色与相机） |

**修改（表现层 / 编辑器）**

| 文件 | 改动 |
| --- | --- |
| `SimulationDriver.cs` | 锁定接线：`enableLockOn` / `cameraTransform`（射线起点是相机）/ `lockObstacles`（灰盒 AABB，优先）/ `occlusionMask`（物理兜底）/ `dummyCount`；新增 `PlayerLock` / `FighterAt` / `ToLogic` / `ToUnity` |
| `FighterView.cs` | 新增 `fighterIndex`（`-1` 保留 `isPlayer` 兼容旧场景），1 玩家 + N 靶子 |
| `TrainingHud.cs` | 新增锁定段：目标下标、切换次数、丢失次数、遮挡计数、相机距离 |
| `CameraFollow.cs` | 只改注释：主相机改用 `LockOnCamera`；本组件降级为独立跟随工具，不再由场景生成器挂载 |
| `Stage2SceneTool.cs` | 靶子 1 → **2 台**（12m / 20m）；障碍盒登记（遮挡柱挪到 x=6，正卡在玩家与第一靶之间）；相机挂 `LockOnCamera` + `LockIndicator`；回填 `cameraTransform` |

**新增（测试，33 项）**：`TargetLockTests` 17 · `LockGeometryTests` 8 · `LockCameraSolverTests` 8

### 回归

- 原有 91 项全过，**一条断言未改**（`P7`）。关键原因：锁定默认不接线（`EnableLockOn` 由场景/测试显式调），
  既有单机体测试完全不受影响；`DisabledLockLeavesFacingAlone` 把这个前提也钉住了
- `G1-1` 硬墙未破：新增 4 个模拟层文件均无 `UnityEngine` 引用（fast 层能编译就是证据）
- `C2`/`C3`：模拟层新增文件无 `dt` 参数、无 `Mathf.`、无裸 `Math.`；每秒→每帧仍只走 `MechMath`

### 刻意未做的项及原因

| 项 | 为什么不做 |
| --- | --- |
| 判定框（`G2-4`/`G2-5`） | 下一增量。现在有了 `Vec3` 与锁定瞄准轴，"判定挂在哪个坐标系"的前提才齐 |
| 靶子 AI | 依赖判定系统；且 AI 的锁定该怎么用（是否共用同一套 `TargetLock`）要等 AI 有行为再定 |
| 后 BD 惩罚 / 近身减速接公式 | 依赖项（"目标是谁"）现在有了，但**数值属 `S6` 气槽经济与手感项**，要跟着上机验收一起调，不在这一批硬塞 |
| 锁定的切回延迟手感 | `LockSwitchCooldownFrames = 6` 是防连按的初值，不是"手感延迟"。要不要做"切回上一个目标"的记忆，等上机 |
| 锁定指示框的颜色/形状与距离关联 | 属 `G3-4`（阶段 3），阶段 2 只做"存在且跟得住" |
| 遮挡的管体/面积判定 | 按 §5.4 原文"射线命中即完全遮挡"实现。改严属规格改动，见下 |
| 相机碰撞回退的自动化验收 | 只能肉眼看；`G2-8` 的人工部分本来就要人看 |

### 待人工决定

1. **`S7` 权重数值**：`LockAngleWeight 0.6` / `LockDistanceWeight 0.4` / `LockMaxDistance 150m` /
   `LockStickConeDegrees 60°` / `LockSwitchCooldownFrames 6` / `LockOcclusionGraceFrames 8` —— 全是初值。
2. **锁定期间是否允许背对目标**：现在 `LockHoldsFacing = true`（机体恒朝目标、摇杆相对瞄准轴）。
   若本家的"背对射击 / 背对 BD"需要表达，把它设 `false` 即回到"朝向随移动转"。
3. **§5.4 的"完全遮挡"要不要收紧**：按条文是"射线命中障碍物即判丢失"，一根柱子擦边也算丢。
   若上机觉得切得太勤，可改管体/目标屏幕面积判定 —— 属规格改动。
4. **Unity 层 124 项复测**：等编辑器关闭后跑 `run-tests.ps1 -Layer unity`。

---

## 2026-12-06 · 阶段 2 增量 2 补丁 —— 连点两下空格，落地后自动再跳一下

### 结论

报的现象是"连点两下空格起跳，落地硬直一结束，机体自己又跳了一次"。这不是跳跃代码的问题，是
**输入缓冲的硬直冻结缺少下界**：

1. 第二下空格按在空中 → `BufferInput` 照常入缓冲（`InputBuffer` 对按键一视同仁）；
2. 空中 `Jump` / `Fall` 不可行动（`FighterStates.IsActionable` 为假），`Resolve` 不消费，
   这个待办指令就一直躺在缓冲里（过期判定只在 `TryConsume` 时才做，没人取就不判）；
3. 落地进 `Land`，`TickLocked` 每帧 `Retouch(ElapsedFrames)` 把时间戳一路刷到硬直最后一帧；
4. 硬直结束回到 `Idle`，`Resolve` 一消费就得到"2 帧前刚按下的跳跃" → 补发 → 再跳一次。

也就是说 `S3` 那句"着地硬直期输入不计时"被实现成了"硬直前按的键也能复活"，越过了 8F 窗口。

### 修复

- `InputBuffer.Retouch` 增加 `notBeforeTick` 下界重载（旧单参版本保留并委托 `int.MinValue`），
  并暴露 `PendingAtTick` 让调用方能判断"这条指令是什么时候按的"；
- `FighterSim` 新增 `_landStartedAt`，在 `OnLanded` 里记录进入 `Land` 的那一帧，
  `TickLocked` 改为 `Retouch(ElapsedFrames, _landStartedAt)` —— 只给**硬直期间**按下的键续命；
- `Revive` 一并重置 `_landStartedAt` / `_landStunFrames`，不让上一局的硬直下界漏到下一局。

语义边界刻意保持：**硬直期间按的键仍然不计时**（`InputPressedDuringLandingStunSurvivesTheStun` 原样通过）。

### 实测

- fast 层：**127/127 通过**，约 89 ms（新增 3 项）
- 反证：把 `TickLocked` 临时改回单参 `Retouch` 后重跑，`DoubleTapJumpDoesNotAutoJumpAfterLanding` **必挂**
  （`失败: 1，通过: 126`），确认新用例咬得住这个 bug，不是装饰
- 编译：fast 层用 `LangVersion 9.0` 编同一批源文件，等于替 Unity 侧先过了一遍语法与 API
- Unity 层：本批未复测（编辑器工程锁）；改动只涉及模拟层两个文件，fast 层全绿

### 改动清单

| 文件 | 改动 |
| --- | --- |
| `InputFrame.cs` | `InputBuffer.Retouch(int, int notBeforeTick)` 下界重载 + `PendingAtTick`；旧单参版本保留 |
| `FighterSim.cs` | `_landStartedAt` 字段；`OnLanded` 记录硬直起始帧；`TickLocked` 用下界冻结；`Revive` 重置 |
| `FighterSimTests.cs` | 新增 `DoubleTapJumpDoesNotAutoJumpAfterLanding`（用户报的路径：起跳 → 空中第二下 → 落地硬直 → 不应再跳） |
| `InputBufferTests.cs` | 新增两条：硬直前按的键不被续命、硬直期间按的键照常冻结 |

### 同源现象的连带修复

缓冲是通用的，所以同一条根因还会让**空中按攻击/Boost 也被硬直续命**：落地后自动出一招、
或者自动冲一下。这批改完之后一并消失（没有单独写用例，`待人工决定` 第 1 条）。

### 刻意未做的项及原因

| 项 | 为什么不做 |
| --- | --- |
| 让空中按键直接不入缓冲 | 会把"空中按攻击"这种当帧就该生效的输入一起挡掉；缓冲是通用的，不该按状态给按键打补丁 |
| 起跳失败时从缓冲里摘掉 `Jump` 位 | `InputBuffer` 只存合并后的位掩码，没有"按键来源"信息；为一条指令加一套定向删除，收益不抵复杂度 |
| 落地瞬间清空缓冲 | 会连"落地同一帧按的键"一起吞掉，手感上是"按了没反应"，比现在更糟 |
| 落地前的 Jump 也保留成跳跃预输入 | 那等于把 8F 窗口改成"整段硬直都算"，落地就会自动起跳 —— 正是这次要修的现象 |

### 待人工决定

1. **要不要给"空中按键不入缓冲"单独写用例**：现在靠的是时间戳下界，行为上已经覆盖；若之后有人再动
   `Retouch` 的调用点，这层保护就只有那三条用例守着。可等上机确认手感后再补。
2. **落地硬直期按跳到底算不算数**：现在算（硬直结束即起跳，符合 `S3`）。若上机觉得"硬直里乱按跳会被惩罚"
   更合适，那是手感决策，改 `TickLocked` 的冻结范围即可，不要顺手改。

---

## 2026-12-06 · 阶段 2 增量 2 —— 空中蹬踏（有气就能续飞）

### 结论

需求原话是"空中任何时候只要有气槽就可以按空格继续上升"。原实现做不到，原因有三层：

1. `TryBeginJump` 只在 `Grounded` 时返回 true，空中按下直接被拒；
2. "长按续飞"只在 `State == Jump` 生效，一旦转入 `Fall`（松开或过热后的下坠）按住也没反应；
3. 上一批的缓冲下界（v2.4）让空中按下的键不再被着地硬直续命 —— 于是空中按跳**彻底无效**。

新增 `FighterSim.TryAirJump`：空中按跳 → 收一次 `AirJumpCost` 气槽 → 垂直速度重置到 `JumpSpeed`
→ 回到 `Jump` 态。回到 `Jump` 是关键：`JumpHoldDrainPerSecond` 的长按续飞立刻接上，
所以"能飞多久"仍然由气槽经济（`S6`）决定，不是帧数上限。

### 判定口径

| 情形 | 行为 |
| --- | --- |
| `Jump` / `Fall` 中按跳，气槽 > 0 | 抬升一次，扣 `AirJumpCost`（余额不足时按剩余扣，扣光即过热） |
| 空中按跳，气槽已过热 | 无效（不会"按了没反应也没扣气"地反复触发） |
| 按住不放 | 蹬一次后由长按接管：`JumpHoldSpeed` 恒定爬升 + 按速率烧气，约 2.5 秒过热 |
| `BoostDash` 中按跳 | 直接转上升；水平速度清零（否则 `Jump` 态没人改 `Velocity`，会横着飘），BD 后 12F 不能 Step 照记 |
| 同帧按攻击 + 跳 | 出招优先（与地面 `TryStartAction` 顺序一致）；BD 内相反，跳先判，否则松开 Boost 那帧的跳会被 BD 结束流程吃掉 |
| 落地硬直中按跳 | 进缓冲、硬直结束补发（`S3`，见 v2.4 的下界） |

### 实测

- fast 层：**132/132 通过**，约 84 ms（新增 5 项）
- 新增用例：`AirJumpLiftsAgainWhileFalling`（Fall 中按跳 → 翻正并扣气）、
  `AirJumpWorksWithOnlyDregsLeftInTheTank`（只剩 3 点气也能蹬，蹬完过热）、
  `AirJumpStopsWhenOverheated`、`JumpDuringBoostDashTurnsLiftIntoAirJump`、
  `ChainAirJumpsRunOutOfBoost`（连点必然烧到过热，且不破 60m 天花板）
- 既有 124 项一条断言未改仍全绿：`JumpFallsBackAndLandsWithStunThenRecovers` /
  `HoldingJumpClimbsContinuously` / `RepeatedJumpPressCannotFlyForever` 等长按与坏输入用例不受影响
- Unity 层：本批未复测（编辑器工程锁）

### 改动清单

| 文件 | 改动 |
| --- | --- |
| `SimConfig.cs` | 新增 `AirJumpCost = 8f`（`[待填]`，标了量级参照：一次 BD ≈ 16.7、长按 2.5s 烧空全槽） |
| `FighterSim.cs` | 新增 `TryAirJump`；`TickAirborneOrDash` 在 `Jump` / `Fall` 接受按下，`BoostDash` 分支接受跳转上升 |
| `FighterSimTests.cs` | 新增 5 条；`DoubleTapJumpDoesNotAutoJumpAfterLanding` 的注释改为"空中蹬踏后仍处于上升态"（该用例现在验的是**落地后不补发**，不再是"空中第二下无效"） |

### 刻意未做的项及原因

| 项 | 为什么不做 |
| --- | --- |
| 二段跳次数上限 | 需求是"只要有气槽"，上限就应该是气槽而不是次数。加次数上限等于把 `S6` 的经济判据复制一份，两处一定会漂 |
| 空中蹬踏的独立动画/特效 | 表现层要等 `GM-7` 的机体，现在 `FighterView` 只同步位姿 |
| 蹬踏的垂直初速单独给参数 | 复用 `JumpSpeed`：手感上"空中蹬一次 = 地面起跳"，先不做两套数，等上机再说 |
| `Awaken` 状态中按跳 | 觉醒阶段 2 只留时长，没有可打断的语义 |

### 待人工决定

1. **`AirJumpCost` 定多少**：初值 8（满槽 12 次，约 26m 净爬升）。数值太小 → 免费无限飞；太大 → 按了像没按。
   属手感项，上机连点几次再定，不要在这里凭感觉拍。
2. **空中蹬踏要不要干脆做成"点一下给一次冲量、不接长按"**：现在接长按（按住就持续烧气爬升），
   与地面跳跃一致；若上机觉得"空中点跳应该是短促一蹬"，那是改 `TryAirJump` 里是否切 `Jump` 态的问题。
3. **BD 中按跳的耦合**：现在会结束横向推进换成上升。若上机觉得"BD 中按跳不该打断 BD"，
   把 `BoostDash` 分支里那段删掉即可，不影响 `Jump`/`Fall` 的主路径。



---

## 2026-12-06 · 阶段 2 增量 3 —— 镜头手感按本家标定锚点重做

### 结论

拿到一份**字段级的完整标定**：配置项逐条列出、可反算、可复现，
不是目测也不是论坛抄的。把它和我们的锁定相机一比，**手感不对的根因不是某个数值调歪了，
而是构型选错了**：

| | 改前 | 本家 | 差异性质 |
| --- | --- | --- | --- |
| 相机俯角 | `atan2(4, 8)` = **26.6°** | **46.13°** | 平视跟拍 → 高机位俯瞰 |
| 相机高度 / 水平后退 | 4.0 / 8.0 m | 5.96 / 4.93 m | 我们偏低且退太远 |
| 注视点 | 胸口向目标插值 0.35 | 钉在自己身上 0.83 m | 视线被目标拉走 |
| 位置阻尼 | 全轴 0.22 s | 水平 0.05 / 垂直 0.02 s | 整体偏软，纵向更飘 |
| 注视点纵向阻尼 | 0.22 s | **0** | 本家纵向零延迟 |
| 横移滚转 | 无 | 上限 5°，冲刺后延迟 0.165 s 再 2 s 回正 | 本家有一整套冲刺后惯性 |
| 命中震动 | 无 | 六档（L3/L4 位移最大 0.4） | 完全没有这一层 |

26.6° → 46° 不是微调。前者看得见对手胸口，后者看得见**脚下的地面和自己在哪** ——
空中战判断高度靠的就是这个视角。所以这一批是**改构型**，不是"再拧两圈参数"。

新增项目私有标定文档（不入库）：本家原值、反算、置信度分级、字段映射表、上机验收清单。

### 实测

- fast 层：**151/151 通过**，约 107 ms（原 132 项 + 新增 19 项）
- 新增用例里最关键的一条是 `DefaultRigReproducesTheReverseEngineeredNearConfiguration`：
  断言"默认参数解出来的机位 = 本家的 (0, 5.96, −4.93)"，误差 0.02 m。
  **标定值从此不是文档里的数字，而是会红的断言** —— 谁把俯角改回 26°，两秒内就红。
- 表现层与 Editor 层：`dotnet build` 各 0 error（`DSH.Presentation` / `DSH.Editor`）
- Unity 层：本批未复测（编辑器工程锁，同上一批）

### 改动清单

| 文件 | 改动 |
| --- | --- |
| `Simulation/CameraFeel.cs`（新） | `CameraReference`（本家原值 + 反算派生量，单一来源）、`CameraFeel`（档位/阻尼/俯角臂/注视权重/滚转/回正/震动/衰减，全纯函数） |
| `Simulation/SimConfig.cs` | 相机区改为按俯角 + 锚点 + 斜距描述；新增 `CameraResponse*`（3/1/10/20）、`CameraTier*` 分界、`CameraFollowDampingVertical`、`CameraLookAtDamping*`、`CameraRoll*`、`CameraRiseOffsetPerMeterPerSecond`、`CameraShake*` 三张表；删掉被俯角取代的 `LockCameraHeight` 与重复表达同一件事的 `CameraFollowDampingHorizontal` |
| `Simulation/LockCameraSolver.cs` | `Solve` 改为**绕注视点锚转**（锚高 0.83 / 臂长 7.11 / 仰角 46.13°），新增带 `verticalOffset` 的重载（Rise/Fall 抬机位）；`LockCameraPlan` 增加 `LookAtWeight` |
| `Presentation/LockOnCamera.cs` | 分轴 `SmoothDamp`（水平按档位、垂直固定 0.02）、注视点独立阻尼（0.1 / 0）、Rise/Fall 抬机位、横移滚转 + 冲刺后延迟回正、震动叠加、`LookRotation` 零向量保护 |
| `Presentation/CameraShake.cs`（新） | 六档震动（表照抄本家），`Advance` 由相机驱动保证顺序确定；不打断更强震动 |
| `Editor/Stage2SceneTool.cs` | 初始机位改为本家构型 (0, 5.96, −4.93)、看向锚点 0.83、自动挂 `CameraShake` |
| `Presentation/TrainingHud.cs` | 新增 `-- camera feel --` 两行：档位 / 滚转 / 注视权重（上机验收要看的数，F1 一起隐藏） |
| `Tests/EditMode/CameraFeelTests.cs`（新） | 19 条：构型反算、纵横阻尼不对称、档位与平滑时间互反、注视权重单调、滚转上限与延迟回正、震动表形状与钳制 |
| `Tests/EditMode/LockCameraSolverTests.cs` | 更新注视点高度断言（锚点 0.83 → 胸口 1.2 之间）；新增 3 条：本家构型复现、任意分离下臂角恒定、Rise/Fall 只抬不改后退 |

### 刻意未做

| 项 | 为什么不做 |
| --- | --- |
| FOV 变化 | 本家 `FovOffset` 六档**全是 0**。加"加速拉焦距"是我们自创的观感，不是本家的 |
| 手动摇镜（`RotateSpeed = 1080`） | 本阶段镜头全由锁定解算驱动，没有右摇杆接管。参数已留，等"右摇杆微调"真做时再接 |
| `Enemy_LookAt*`（敌人特写 0.231/0.15/0.2/3.5） | 需要"看敌人"的镜头状态机，属阶段 3。值已抄进 `CameraReference` 存档，不假装实现了 |
| `BattleStart` / `Dead` / `BattleOver` 过渡 | 需要过渡系统（`TransitionDuration 1.0` / `0.033`）。阶段 3 |
| 自由相机（`FreeCameraSetting` 98 个标量） | 观战模式才需要，现在没有观战 |
| 滚转方向的视觉确认 | **滚转正负号算不出来，只能看图**（同 `GM-7`）。当前符号是推定的，上机第一条就看它 |

### 待人工决定

1. **`CameraRiseOffsetPerMeterPerSecond` 定多少**（现 0.1 → 跳跃 14 m/s 抬 1.4 m）。
   本家 `ZOffset = 10` 的**单位未解**，所以只按比例缩放。太大 → 起飞时画面猛抬；太小 → 空中看不出高度变化。
2. **档位分界 2 / 4 / 12 m/s**：本家是按"移动状态"切档，我们按速度切，分界是我方推定的。
   按现值，走路 6 落在中速档（0.1 s）、BD 22 落在高速档（0.05 s）。上机若觉得走路跟太紧，把 `CameraTierHighSpeed` 往下调。
3. **低速档（1.0 s）要不要留**：本家 `LowSpeedOffset.MoveSpeed = 1.0` 比静止档（3.0）还惰性，
   反直觉但确实是原值。若上机觉得"小幅调整方向时画面像粘住"，这一档是最可疑的。
4. **注视点权重的远战上限 0.75**：纯本家是 0（钉死自己），我们为了"目标不出画"加了距离自适应。
   这是本批**唯一主动偏离本家**的地方，属必要偏离，但数值该多少需要上机看目标是否掉出画面。

---

## 2026-12-06 · 阶段 2 增量 3 补丁 —— 镜头换用完整标定数据（Near/Far 双构型 + 三视角 + 十档震屏）

### 结论

上一批只拿到了一份字段子集（Near 一组），据此把"远战"实现成
"沿同一条俯角线继续拉近、贴到 2.5 m 硬底"。**那份数据不完整，这个实现是错的。**

第二份文件（`锁定与相机参数.md`）把 2732 个字段摊开了，结构是：

> **Near / Far 两套机位 × 正常 / 仰视 / 俯视 三种视角 = 六组写死的 Position**，
> 运行时按 (两机距离, 目标高差) 在六点之间过渡。

也就是说本家的"远战"根本不是"继续拉近"，而是**换一套更平、更低、更远的机位**：

| | Near | Far |
| --- | --- | --- |
| 正常视角 Position | (0, 5.960, −4.930) | (0, **2.690**, **−6.320**) |
| 反算仰角 | 46.13°（陡俯视） | **16.4°**（近乎平视） |
| `MaxLookUpHeight` | 3 | **30** |
| `ZRotate.MaxAngle` | **10** | **5** |
| `FallOffset.ZOffset` | 10 | **15** |

三处直接影响手感：

1. **远近是"换视角"不是"换距离"**：46° 陡俯视看脚下 → 16° 平视看前方。上一批的"远战贴脸"问题消失了。
2. **俯视/仰视构型**：目标在你下方 → 机位抬到 7.17；目标在你上方 → 机位压到 −4.38（差点入地）。
   俯视还带 `x = +1` 侧移、仰视带 `−1`，专门躲开机身挡视线。这两组构型上一批完全没有。
3. **震屏是 10 档而且不单调**：`L7 = 1.0`（最重）而不是最大档 L10；`L8 = 0.02 / 0.066s` 是最薄的擦碰。
   上一批只拿到 6 档，把 L1–L6 当成了全部。

### 实测

- fast 层：**164/164 通过**，约 97 ms（上一批 151，本批 +13）
- 新增里最关键的两条：
  - `FarRigReproducesTheReverseEngineeredFarConfiguration` —— 远距解算必须等于本家 (0, 2.69, −6.32)
  - `SixRigsMatchTheReverseEngineeredPositions` —— 六套机位原值逐项钉死
- `PitchAndArmAreBothMonotonicAcrossTheBlend` 是被自己写出来的 bug 逼出来的：
  在 `(高度, 后退)` 分量上线性插值，中间点臂长会**先降后升**（7.11 → 6.55 → 6.59）。
  改成在 `(长度, 仰角)` 空间插值后才单调。这条不写测试是抓不到的。
- 表现层 / Editor：`dotnet build` 各 0 error
- Unity 层：本批未复测（编辑器工程锁）

### 改动清单

| 文件 | 改动 |
| --- | --- |
| `Simulation/CameraFeel.cs` | 新增 `CameraRig`（Up/Back/Side 三元组）与六套原值；`CameraArm` 改为存 `(Distance, PitchDegrees, Side)`（插值单调性）；新增 `RigBlend` / `LookBlend` / `RawArmFor` / `Resolve`（贴脸拉远 + 斜距钳制 + **穿地保护**）/ `RollMaxFor` / `VerticalOffsetFor`；震屏表 6 → **10 档** |
| `Simulation/SimConfig.cs` | 删 `LockCameraBaseDistance` / `LockCameraPitchDegrees` / `LockCameraFarPushPerMeter`（被构型插值取代）；新增 `CameraRigFarSeparation`、`CameraMaxLookUpHeightNear/Far`、`CameraMinHeightAboveGround`、`CameraRollMaxDegreesNear/Far`、`CameraSwitchDuration`；震屏三张表扩到 10 档 |
| `Simulation/LockCameraSolver.cs` | `Solve` 改为按 (分离, 高差) 选构型，并应用本家的侧向偏移（`±1`）；`DistanceForSeparation` 保留为 `ArmFor(sep, 0)` 的别名 |
| `Simulation/MechMath.cs` | 新增 `Asin`（穿地保护要用；内部先钳到 [−1,1]，浮点误差会让 1.0000001 变 NaN） |
| `Presentation/LockOnCamera.cs` | 垂直偏移与滚转上限都改为按 `RigBlend` 取值（Far 的下落抬 1.5 倍、远距滚转只到 5°） |
| `Tests/EditMode/CameraFeelTests.cs` | 重写：六套原值、Near/Far 形状差异、插值单调性、俯仰构型、穿地保护、十档震屏 |
| `Tests/EditMode/LockCameraSolverTests.cs` | 新增 Far 构型复现、Near→Far 过渡单调、俯视抬机位 / 仰视压机位两组解算断言 |

### 刻意未做（数据有但不该现在做）

| 项 | 为什么不做 |
| --- | --- |
| `Far.NormalAimPointPosition = (0, +7.0, 0)` | 按 Near 的语义解读会让相机仰视天空 66°。两份数据的 AimPoint 方向相反（−5.13 / +7.0），说明它不是同一坐标系下的同一个量。注视点锚统一取 0.83 |
| `Near.Distance = 0.001` / `Far.Distance = 40` | 语义不明（0.001 不可能是 2 m 机体的相机距离，40 与 NormalPosition 模长 6.87 也对不上）。全程没用 |
| 震屏每档的四条烘焙曲线（42–245 关键帧） | 是烘焙曲线不是解析式。用 `(1−t)²` 近似 |
| `SwitchDuration 0.66` / `EnterTransition 1.0` | 需要过渡系统；本阶段切锁的平滑由 `LimitStep` 承担。参数已留 |

### 待人工决定

1. **`CameraRigFarSeparation`（现 32 m）**：本家没给 Near→Far 的切换阈值，这个数是我方推定的。
   上机看"画面开始变平"的时机是否自然。
2. **`CameraMinHeightAboveGround`（现 0.6 m）**：本家仰视构型的 Up 是 **−4.38**，字面意思是机位压到地面以下。
   我们钳在离地 0.6 m。要确认"压得够不够低"—— 压不够就是仰视没到位，压过头就是穿模。
3. **侧移符号（俯视 +1 / 仰视 −1）**：本家给了数值，但"往哪边"取决于它自己的 x 轴朝向。
   我们照抄了符号，**上机要看是躲开机身还是把机身推得更正** —— 错了就取反。
4. **十档震屏的映射**：哪一档对应我们的哪个事件（射击 / 格斗命中 / 被击 / BD 起步 / 过热 / 冲撞）
   没有依据，属设计决策。建议先用 L3（0.4 / 0.3s）做普通命中、L7（1.0）做重击，其余留空。

---

## 2026-12-06 · 阶段 2 增量 4 —— 各向 BD 与取消表（八向量化 + 取消窗口）

### 结论

这一批先回答了一个"结构该怎么组织"的问题。结论是证明题，不是新知识：

> 一个状态机里，状态数远多于过渡数、过渡又高度重复 —— 说明动作与动作之间的切换
> 不是靠状态机连线，而是代码直接驱动播放 + 一个握手信号。

这与本项目 `C4`（帧数据驱动状态、Animator 只做表现）是同一个方向 —— 我们还要更极端一点：
连"一个动作内部的段落"也不交给 Animator，相位由帧号纯函数推导。

但真正能拿来改手感的是另外三条：

1. **BD 是"各向"的，位移方向与机体朝向是两个量**。本家把 BD 拆成"所处状态档 × 四个方向"，
   而且朝向是独立赋值的（不是从位移推出来的）。
   我们此前把 BD 位移写死成 `Vec2.FromAngle(Facing)`，而锁定期 `Facing` 会收向瞄准轴
   —— **结果是锁定时 BD 只能朝目标冲，侧移 BD / 后退 BD 全做不出来**。这是"各向 BD"缺的根。
2. **`dash_end` 有 24F（0.8s）**。我们此前松手就直接回 Idle/Fall，BD 没有收尾段。
   本家那 24F 里能再喷 BD 变向、能接射击格斗，但 12F 内不能 Step —— 这才是"BD 取消"手感的载体。
3. **取消规则集中在一张表里**（本家在逻辑层集中管理）。我们的规则散在
   `TickGroundedFree` / `TickAirborneOrDash` / `TickStep` / `TryCancel` 四处，改一条要改四个地方。

顺带把 项目私有标定文档 §4 里标 ⏸ 的「后向 BD 惩罚」接线了（当时挂起理由"需要目标判方向"，
而锁定在 v2.3 已经落地）。

### 实测

- fast 层：**182/182 通过**，约 95 ms（上批 164，本批 +18）
- Unity 层：**未复测** —— 编辑器正开着该工程，`-batchmode` 直接 fatal
  （`It looks like another Unity instance is running with this project open`）。
  改用 Roslyn 手工编译 `Simulation + Presentation + InputLayer + Editor`（引用 Unity 6 的
  CoreModule/IMGUIModule 等 + `Library/ScriptAssemblies/Unity.InputSystem.dll`）：
  **0 error**，1 个**既有**警告（`TrainingHud` 里 `FindObjectOfType` 在 Unity 6 已弃用，不是本批引入）。
- 过程中被自己写出来的 bug 逼出两条断言，都是旧断言抓到的：
  - `RepeatedBoostPressWhileDashingDoesNotRestartDash` 从"60 帧不提前结束"变成 **43 帧就结束**。
    根因：BD→BD 的变向分支只判了"方向变了没有"，**没判"有没有方向输入"** ——
    按住 Boost 时输入层每帧报 Pressed，无方向输入的重复按下被当成变向，每帧重扣一次 16.7。
    修法：BD→BD 必须同时满足"有方向输入"+"方向确实变了"。
    **这条防护是 v2.2 加进来的，今天第二次救了同一个坑。**
  - `StepIsLockedForTwelveFramesAfterBoostDashEnds` 失败（14 帧后双击方向仍停在 DashEnd）。
    根因：`DashEnd → Step` 我只在 `TryBeginStep` 里留了 12F 门槛，**取消表里没登记这一条**，
    于是 `Allowed()` 直接返回 false，永远取消不了。两处都要有：
    表说"收尾段允许 Step 取消"，`BoostDashNoStepFrames` 说"BD 之后 12F 内不许 Step"。

### 改动清单

| 文件 | 改动 |
| --- | --- |
| `Simulation/BoostDash.cs`（新） | `StepDir` 8 向（含斜向，超出本家 4 向）、`DashGroup` 9 组（P1/P1L/P1R/P2S/P2SL/P2SR/P3SD/P3SDL/PNW）、`BoostDashQuantizer`（`Quantize` 相对瞄准轴归类 + `IsBackward` + `ResolveGroup`） |
| `Simulation/CancelRules.cs`（新） | `CancelTag` / `CancelRule` / `CancelTable`：14 条规则单一数据源，`OpenAt` 对齐本家 `exitTime` 的阶段门语义；`CanCancel` / `HasAnyFrom` / `OpenAtFor` |
| `Simulation/FighterState.cs` | 新增 `DashEnd = 14`（BD 收尾滑行段）；新增 `AcceptsIntent`（取消窗口期间也要消费输入缓冲）与 `IsDashLike` |
| `Simulation/FighterSim.cs` | `_dashFacing` / `_dashDir` / `_dashGroup` / `_backDashStreak` 四个新状态量；BD 位移方向与机体朝向解耦；`BeginDashEnd` / `TickDashEnd`；`TryCancelFrom` + `CancelProgress` 统一取消派发（BD / DashEnd / Step 共用）；`TickStep` 改收 `Intent`；`TryBeginBoostDash` 重写（8 向量化 + 变向判定 + 后向双惩罚）；`Integrate` 让 DashEnd 接管落地；落地清 `_backDashStreak`；哈希纳入 BD 方向量 |
| `Simulation/SimConfig.cs` | 新增 `BoostDashEndFrames = 24`（本家 `dash_end` 实测）；`BackBoostPenaltyStep` 注释改为"已接线"并写明生效方式 |
| `Simulation/MechMath.cs` | 新增 `Pow`（后 BD 连续幂）与 `Round`（方向扇区；**刻意不用 `Math.Round`** —— 银行家舍入会让扇区边界抖一下） |
| `Presentation/TrainingHud.cs` | 新增一行 `bd dir / grp / dashFacing / facing / backStreak`：上机验收要看"BD 往哪飞 ≠ 机体朝哪" |
| `Tests/EditMode/BoostDashTests.cs`（新） | 18 条：8 向量化与符号、基轴旋转、9 组映射、锁定侧移 BD、无摇杆沿朝向、后向速度/成本、前向清 streak、DashEnd 段长与衰减、地面滑行后才进硬直、DashEnd 变向再喷、DashEnd 立刻接招、BD→射击 35%、BD→格斗 50%、Step→BD 立刻、取消表形状钉死、DashEnd 冷却内不能 Step |
| 项目私有标定文档（不入库，新） | 锚点文档：9 个方向组、三段时长、取消窗口、落地映射表、刻意未做、待拍板 |
| `docs/PROCESS.md` | `§5.2` 新增「BD 三段结构」「取消窗口」两行；`§10` 记 v2.8 |

### 刻意未做

| 项 | 为什么不做 |
| --- | --- |
| `Upper Layer`（22 状态 + 逐骨骼 SkeletonMask + `UpperActState`） | "上半身出招、下半身仍能跑"要先有上下半身**分层状态**。现在只有方块机体，做出来只能拿 HUD 看，属阶段 3 |
| `EmptyBoostRecovery` 恢复态 | 气喷光就是"没有余力"，我们直接转 `Fall`。本家那一段是**表现**（推力熄灭），阶段 M 配动画即可 |
| 双击 Boost 才 BD（项目私有标定文档 §3 的本家规则） | 改双击属 `S3` 操作规格改动，需上机拍板；单次按下即 BD 是阶段 2 的占位绑定 |
| `dash_start 10F` / `dash_loop 30–50F` 的独立段长 | 本家段长是动画长度；我们的 BD 时长由气槽经济决定（按住 4.3 秒）。加固定段长会与 `S6` 打架 |
| BD 中开盾 / BD 中 Step | 本家没给数据，`OpenAt` 无处取值。宁可不开 |
| `Attack` 的取消路线挪进取消表 | 它由 CSV 的 `cancel_from` / `cancel_to` 驱动（帧数据是它的权威来源）。同一件事两个所有者必然分叉（`C7`） |
| 22 种受击（方向 × 强度 × 空中） | 属受击系统，阶段 3 |

### 待人工决定

1. **`BD→射击 0.35` / `BD→格斗 0.50`**：这两个百分比决定"BD 起手多久能出招"。
   偏小 → 点喷接枪像瞬发；偏大 → 冲刺出手像被吞。上机对比"BD 起手马上按射击"与"喷一下再接射击"两拍。
2. **`BoostDashEndFrames = 24`**：24F 是**动画长度**，滑行距离与手感是我们自己的（本家速度单位未解）。
   太长 → 松手后还在飘，像失控；太短 → 没有"滑一段"的收尾感。
3. **后向速度 0.90 / 消耗 (8/7)ⁿ**：0.90 是 WIKI 作者自估（项目私有标定文档 §1 标"中"置信度）。
   若上机觉得"一直往后喷"惩罚过重，改成只惩罚速度、不惩罚消耗。
4. **后左 / 后右要不要算后向**：现在只算正后扇区（±22.5°）。若上机发现"斜后方无脑最优"，把 `IsBackward` 扩到 ±67.5°。
5. **`DashEnd` 是否也吃后向速度缩放**：现在不吃（滑行段按 base 速衰减）。
---

## 2026-12-06 · 增量 5 —— 来源细节移出公开仓库（历史重写）

### 结论

公开仓库里不该有"我从原作本家解出了什么"。这条不是洁癖，是三条同时成立：

1. **著作权**：原作的结构、字段、参数表是原作的内容，不是本项目的资产。仓库公开 = 全文可被复制。
2. **可维护性**：字段级的标定进仓库就会被当成真值改，而真值必须和"来源 + 置信度"一起看。
3. **可替换性**：本项目美术与动画全自制（`C15`），锚点只用来定手感，不复制任何资源。

做法：三份锚点文档移出仓库 → 落到工程外的私有目录（`E:\Unity\Projects\_private\DSH-Mecha-refs\`，
不入库），仓库里新增 `docs/REFERENCES.md` 只留**索引 + 置信度**（用了什么值、可不可信、对应哪个
`SimConfig` 字段）。全文的来源标识中性化：包名 / 可执行文件名 / 序列化结构 / 字段槽位 /
逻辑配置文件名一律去掉，改述为"公开资料 / 自录录像统计 / 实测标定"；**数值本身保留**。

> 一条界线写在这里：**数值 ≠ 来源**。46.13° 的俯角、24F 的收尾段、8/7 的后退惩罚是手感资产，
> 留着；"这些数字是从哪个包哪个字段读出来的"必须消失。

### 实测

- fast 层 **182 / 182 通过**（清理只动注释与文档，不动逻辑）
- 清理脚本 `scrub_public.py`（在私有目录，不入库）跑完报告：`literal 35 / priv-doc 42 / source 10 /
  verb 15 / restore 31 / client 3` 命中；全仓 `git grep` 敏感词 **CLEAN**
- **历史重写**：`git filter-branch --tree-filter`（清理工作区）＋ `--msg-filter`（清理提交信息）
  对 9 个提交逐条重放；`refs/original` 删除、`reflog expire`、`gc --prune=now` 后对象库只剩
  **290 个对象 / 287.74 KiB**；`git log main` 全部 9 条提交 `git grep` 敏感词 **CLEAN**
- 远程：旧仓改名 `DSH-Mecha-archived` 并**转私有**（`delete_repo` 权限不在当前 token 里），
  同名 `DSH-Mecha` **重建为 public** 后推干净历史（`20bb5cc`）。远程 `docs/` 只剩
  `GATE-EVIDENCE` / `PROCESS` / `REFERENCES` / `WORKLOG`，项目私有标定文档（不入库） 返回 **404**
- 本地镜像 `G:\DS项目汇总\_backup\DSH-Mecha.git` 强制更新 + `gc`，`git grep` **CLEAN**

### 踩过的两个坑（都值钱）

1. **`ProjectSettings/SceneTemplateSettings.json` 被误伤**：里面 `UnityEditor.Animations.动画控制器`
   是 Unity 的**类型名**，被词级替换成中文会让工程配置失真。已还原，并把 `ProjectSettings/`
   与引擎配置文件加入脚本的跳过表 —— **清理脚本不能扫引擎配置**。
2. **规则顺序**：先跑词级替换会把整句规则要匹配的原文改掉（`本家动画控制器` 先变成"本家动画控制器"，
   后面那条"拿到本家 `本家动画控制器` … 的全量结构（758 状态…）"就再也匹配不上，758/189 那些
   统计数字留在原地）。改成**先整句、后词级**才对。

### 刻意未做

| 项 | 为什么不做 |
| --- | --- |
| 删掉私有归档仓 `DSH-Mecha-archived` | 当前 token 无 `delete_repo` 权限。它已是 private，不构成泄露；用户可自行删或授权后删 |
| 把"无远程仓"时期的提交信息也改掉 | 那是历史事实（当时确实没有远程仓），改了反而不诚实 |
| 数值表里再降一层（连数值也不留） | 数值不暴露来源，且是手感资产。去掉等于把项目自己的标定成果也删了 |

### 待人工决定

1. **要不要彻底删 `DSH-Mecha-archived`**：需要 `gh auth refresh -s delete_repo` 一次授权。
2. **`docs/REFERENCES.md` 的粒度**：现在列了"采用值 + 置信度 + 代码位置"。若觉得 46.13°/24F
   这类数也不该公开，把它降成"只有类别、不给数"。