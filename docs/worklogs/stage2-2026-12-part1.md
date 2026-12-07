# 工作记录归档：阶段 2（2026-12-05 ~ 2026-12-06 前期）

> 从 [docs/WORKLOG.md](../WORKLOG.md) 归档的早期记录（增量 1 ~ 镜头落地顿挫定位，共 24 批）。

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
---

## 2026-12-06 · 锁定规则修正 —— 禁止自动切锁（唯一例外：目标死亡）

### 结论

原实现有**三条**自动切锁路径，全部是系统替玩家做的决定：

| 路径 | 原行为 | 现在 |
| --- | --- | --- |
| 相机→目标射线被完全遮挡超 8 帧 | 判丢失 → 切下一个目标 | **保持锁定**（只记录遮挡帧数） |
| 目标跑出 `LockMaxDistance`（150m） | 判不可选 → 切下一个 | **保持锁定** |
| 目标死亡 | 切到下一个活目标 | **保留**（唯一允许的自动切锁） |

根因是判据混用：`IsSelectable` 同时承担"候选筛选"和"已锁目标是否还算数"两件事，
于是候选条件（距离、遮挡）反过来变成了脱锁条件。现在拆成两个函数：

- `IsSelectable`：候选筛选（存活 / 非队友 / **在锁定距离内**）—— 只用于"自动选一个"和"玩家切换"
- `IsStillLockable`：已锁目标是否还算数（**只看存活与阵营**，不查距离、不查遮挡）

**为什么遮挡那条必须废掉，而不是调宽限帧数**：锁定的语义是"玩家的意图指向谁"，
不是"玩家此刻看不看得见谁"。躲在柱子后面时目标被系统悄悄换掉，等于玩家瞄的是 A、锁定是 B，
下一发打出去是 B —— 这不是"聪明的锁定"，是系统改指令。

`LockOcclusionGraceFrames` 已删除（不再有"宽限"这个概念）。遮挡仍然逐帧统计进
`TargetLock.OccludedStreak`，但**只作观测**：HUD 上标的是 `occluded …F(info)`，
不参与任何切换判据。将来做"被遮挡时锁定框变暗/变虚"的视觉提示时，这个数就是现成的。

### 实测

- fast 层：**184/184 通过**，约 140 ms
- 关键用例：
  - `NothingButDeathChangesTheTargetOnItsOwn` —— 一路开遮挡 + 中途把另一个目标贴到脸上（4m）+ 把当前目标挪到 40m，
    连跑 200 帧，**逐帧**断言 `TargetIndex` 不变；最后目标死亡，才切到存活的那个，`LossCount == 1`
  - `FullyOccludedTargetKeepsTheLockForever` —— 连续遮挡 180 帧（3 秒），锁定一动不动，`LossCount == 0`
  - `TargetRunningBeyondMaxDistanceKeepsTheLock` —— 目标搬到 3 倍锁定距离外，仍然锁着
  - `DeadTargetIsReplacedImmediately` / `LosingTheOnlyTargetClearsTheLock` —— 死亡路径保留原样
- 表现层 / Editor：`dotnet build` 各 0 error
- Unity 层：未复测（编辑器工程锁）

### 改动清单

| 文件 | 改动 |
| --- | --- |
| `Simulation/TargetLock.cs` | 判据拆分 `IsSelectable` / `IsStillLockable`；`Tick` 里删除"遮挡超宽限 → keep = false"；遮挡只统计不切换；类注释重写（规则 3 改为"自动切锁只有一条"） |
| `Simulation/SimConfig.cs` | 删除 `LockOcclusionGraceFrames`，原位置留一段注释说明为什么故意没有这个参数（防止以后有人"顺手加回来"） |
| `Presentation/TrainingHud.cs` | 锁定行改为 `switch(manual) / auto(death only) / occluded F(info)`，把三种计数的语义写在脸上 |
| `Tests/EditMode/TargetLockTests.cs` | 遮挡用例改写成"遮挡不脱锁"；新增 3 条（超距离不脱锁 / 200 帧无输入目标不变 / 遮挡 3 秒不动） |
| `docs/PROCESS.md` | §5.4「锁定遮挡」行改写并新增「自动切锁」行；`S7` 行同步；`Q32` 关闭（不是收紧判据，是条文本身错）；变更记录 v2.8 |

### 刻意未做

| 项 | 为什么不做 |
| --- | --- |
| 被遮挡时的视觉提示（锁定框变暗/虚化） | 数据已经在了（`OccludedStreak`），但那是 UI 设计，等 `G2-8` 上机看指示框再定 |
| "目标跑远时自动切回近的" | 这仍然是自动切锁。玩家按一下切换键就解决了，不需要系统代劳 |
| 队友锁定（2v2 时切队友） | 本作是敌方锁定；队友不可锁这条没变（`Team` 判定仍在） |
| 目标死亡时的过渡动画（拉近/淡出） | 需要过渡系统，阶段 3 与 `DeadCameraSetting`（`EnterTransition 0.033`）一起做 |

### 待人工决定

1. **目标死亡后切给谁**：现在是"夹角正 + 近"综合分最高（`LockAngleWeight 0.6` / `LockDistanceWeight 0.4`）。
   另一种常见做法是"切给离死者最近的那个"或"切给正在攻击我的那个"。上机打 2 靶子时看哪种更顺手。
2. **被完全遮挡要不要给玩家一点提示**：按现在的规则，躲在柱子后面锁定不会断，
   但玩家也可能**看不见自己锁的是谁**。建议上机后看是否需要"锁定框在遮挡时变虚"这类弱提示
   （纯视觉，不改锁定逻辑）。

---

## 2026-12-06 · 空中 BD 改为保高（垂直方向不积分）

### 结论

原实现用"轻重力"让 BD 飘着走：`BoostDashGravityScale = 0.6` + 起手 `BoostDashLiftSpeed = 5`。
后果是**空中 BD 一边喷一边缓慢掉高度** —— 从 20m 起手，30 帧（0.5 秒）就掉了约 1.9m；
喷得越久掉得越多，观感是"喷了但没托住"。

这不是调参问题。喷射悬浮的语义就是**推力抵消重力**，抵消到 60% 等于没抵消。
所以在 `FighterSim.Integrate` 里把 BD 段单独拎出来：

```
if (dashing)
{
    VerticalSpeed = 0f;
    if (Height < BoostDashHoverHeight) Height = BoostDashHoverHeight;  // 贴地喷 → 顶起
    if (Height > CeilingHeight) Height = CeilingHeight;
    return;   // 不做垂直积分
}
```

| 情形 | 改前 | 改后 |
| --- | --- | --- |
| 空中 BD（20m 起手） | 每帧掉一点，30 帧掉 1.9m | **高度不变** |
| 下落中按 BD | 继续掉（只是慢一点） | **立刻止住**（垂直速度清 0） |
| 地面 BD 起手 | 给 +5 m/s 初速，飘上去 | 直接抬到悬浮高度 0.35m 并保持 |
| 松手（进 `dash_end`） | 开始掉 | 开始掉（**不变**） |

**`dash_end` 刻意没跟着改**：收尾段是"推力衰减后的滑行"，本家也是滑行完才落地。
让它也保高的话，地面 BD 的着地硬直会整体延后 0.4 秒 + 落地时间，那是另一处手感改动，
不该被这次需求顺手带走（既有 26F/硬直断言也依赖这个时机）。

### 实测

- fast 层：**188/188 通过**（新增 4 条）
- 新增用例：
  - `AirBoostDashHoldsItsAltitude` —— 20m 起手，30 帧后仍 20m，垂直速度恒 0
  - `PressingBoostWhileFallingStopsTheDropImmediately` —— 先自由下落 20 帧（垂直速度 < −1），按 BD 后归零、高度不再变化
  - `GroundBoostDashLiftsOffToTheHoverHeight` —— 地面起手离地 0.35m 并保持（不会掉回地面蹭）
  - `AltitudeIsHeldOnlyWhileDashing` —— 松手后高度确实开始下降（保高只属于 BD，不许顺延成悬停）
- 既有 184 项一条断言未改仍全绿：`DashEndCannotStepWithinTheBoostDashCooldown` /
  `BackwardDashRunsSlowerThanForwardDash` 等用了"把机体放空中"的用例都不受影响
- 表现层 / Editor：`dotnet build` 各 0 error
- Unity 层：未复测（编辑器工程锁）

### 改动清单

| 文件 | 改动 |
| --- | --- |
| `Simulation/FighterSim.cs` | `Integrate` 新增 BD 分支（垂直不积分 + 悬浮高度下限 + 天花板钳制，提前 return）；`TryBeginBoostDash` 改为"地面起手抬到悬浮高度 + 垂直速度清零" |
| `Simulation/SimConfig.cs` | 删除 `BoostDashLiftSpeed` / `BoostDashGravityScale`；`BoostDashHoverHeight` 注释改为"地面起手离地高度 + 贴地下限"，并留一段说明为什么故意没有"重力系数" |
| `Tests/EditMode/BoostDashTests.cs` | 新增「悬浮保高」四条 |
| `docs/PROCESS.md` | §5.2 新增「BD 垂直行为」一行；变更记录 v2.9 |

### 刻意未做

| 项 | 为什么不做 |
| --- | --- |
| `dash_end` 也保高 | 会整体延后地面 BD 的着地硬直 0.4 秒 + 落地时间，属另一处手感改动；本家收尾段也是滑行后落地 |
| 过热后"边喷边掉" | 过热时 BD 直接结束转 `Fall`（推力熄灭），不复用 BD 状态 |
| BD 中按跳的垂直行为 | 现有逻辑是"切到 `Jump` 并从当前高度上升"，保高改动不影响它（BD 中按跳仍是离开 BD 的出口） |
| 空中 BD 的上升可能（按某键往上喷） | 需求只要"不下落"；要能上升是另一个机制（本家是跳跃键） |

### 待人工决定

1. **悬浮高度 0.35m 够不够**：地面 BD 离地 0.35m 在灰盒里看起来是"贴地滑"，正式机体（2m）上可能需要更高。
   调 `SimConfig.BoostDashHoverHeight` 一处即可，有测试钉住"起手到它、且全程保持"。
2. **空中 BD 要不要允许缓慢上升**：现在是严格的"水平推进 + 高度不变"。
   若上机觉得"空中 BD 应该能微调高度"，那要新增一个垂直输入（例如推上/下时给 ±2 m/s），
   而不是恢复重力系数。

---

## 2026-12-06 · BD→跳 取消继承横向惯性

### 结论

原实现在 BD 中按跳时把水平速度清零，代码注释的理由是：

> Jump 态没人再改 Velocity，留着 BD 的 22 m/s 会一直横着飘。

**这个理由是成立的，但解法错了。** 清零的代价是 BD→跳 变成"原地拔高"：
玩家喷了一下再按跳，机体在水平方向**钉住**，BD 的冲量白给。本家的 BD→跳 是带着冲量飞出去的。

正确解法是**留着 + 衰减**：

| | 改前 | 改后 |
| --- | --- | --- |
| BD→跳 瞬间 | 水平速度 → 0 | 水平速度 **全保留**（方向不变） |
| 之后 | ——（没有之后） | 按 20 m/s² 线性衰减，22 m/s 约 **1.1 秒**滑完 |
| 体感 | 原地拔高 | 带着 BD 的横向冲量滑出去，然后自然停住 |

两个新参数：`AirBoostDashInheritScale`（继承比例，默认 1 = 全继承）、
`AirInertiaDeceleration`（衰减率，默认 20 m/s²）。衰减在 `FighterSim.DampAirInertia`，
只在 `Jump` / `Fall` 生效 —— `dash_end` / `Step` 各有自己的速度处理，不该被这条再削一遍。

**为什么不能"留着不衰减"**：Jump 态确实没有任何代码改 `Velocity`，留着就是无限滑翔，
等于把一次 BD 变成无限位移。所以"继承"与"衰减"必须一起做，单独任何一半都不成立。

### 实测

- fast 层：**192/192 通过**（新增 4 条，改 1 条旧断言）
- 新增用例：
  - `JumpCancelFromBoostDashKeepsLateralInertia` —— 跳取消后速度仍是 BD 的速度（±0.5），方向不变
  - `InheritedInertiaDecaysToZero` —— 逐帧断言"只减不增"，且在 30–130 帧之间归零（1.1 秒的上下界）
  - `InheritedInertiaActuallyCarriesTheFighter` —— 30 帧内位移 > 5m（证明真的在往前飞，不是原地拔高）
  - `GroundJumpStartsWithNoInertia` —— 地面起跳仍是 0 速度（这条改动不许波及地面跳）
- 改写的旧断言：`JumpDuringBoostDashTurnsLiftIntoAirJump` 原本断言"水平速度清零"，
  现在改为断言"继承 BD 速度"—— 这是**行为变更**，不是测试迁就实现
- 表现层 / Editor：`dotnet build` 各 0 error
- Unity 层：未复测（编辑器工程锁）

### 改动清单

| 文件 | 改动 |
| --- | --- |
| `Simulation/FighterSim.cs` | BD 分支按跳改为继承速度（不再清零）；新增 `DampAirInertia` 并在 `Jump` / `Fall` 每帧调用 |
| `Simulation/SimConfig.cs` | 新增 `AirInertiaDeceleration = 20`、`AirBoostDashInheritScale = 1` |
| `Tests/EditMode/BoostDashTests.cs` | 新增「跳取消继承惯性」四条 |
| `Tests/EditMode/FighterSimTests.cs` | `JumpDuringBoostDashTurnsLiftIntoAirJump` 的断言从"清零"改为"继承" |
| `docs/PROCESS.md` | §5.2 新增「BD→跳 取消」一行；变更记录 v3.0 |

### 刻意未做

| 项 | 为什么不做 |
| --- | --- |
| 空中方向控制（推摇杆改横向方向） | 现在空中除惯性外没有主动位移控制。加它是**另一个需求**（空中微调），会把"惯性"和"操控"两套速度混在一起，得先定谁优先 |
| 惯性按方向输入保留/抵消 | 同上。等空中控制真做了再定"推反向是否加速刹车" |
| `Step` 后的空中惯性 | Step 有自己的速度处理（`StepSpeed` 30 m/s），本次不碰 |
| 继承比例按机体区分 | 参数留了 `AirBoostDashInheritScale`，但现阶段所有机体同一套 |

### 待人工决定

1. **衰减率 20 m/s² 合不合适**：22 m/s 滑 1.1 秒。数值偏大 → 跳起来像"急刹"，偏小 → 跳一次飞太远（影响立回距离）。
   调整 `SimConfig.AirInertiaDeceleration` 一处，测试会给上下界。
2. **要不要让"推反向"能更快刹住**：本家是有的（反向输入加速抵消惯性）。这需要先有空中方向控制，
   属下一批。

---

## 2026-12-06 · BD 距离校正（点喷 3.3m → 13.1m）

### 结论

拿到星之翼的移动时序标定（`移动手感参数报告.md`，**全部动画 30fps**）：

| 动作 | 时长 | 标定帧数 | 换算到本项目 60Hz |
| --- | --- | --- | --- |
| `dash_start` | 0.3333s | 10f @30fps | **20F** |
| `dash_loop` | 1.0s / 1.6667s | 30f / 50f @30fps | 60F / 100F |
| `dash_end` | 0.8s | 24f @30fps | **48F** |

拿这张表一比，当前实现有两处错，**都不是调参能救的**：

1. **帧率换算错误**：`BoostDashEndFrames = 24` —— 把 **30fps 的 24 帧**当成 **60fps 的 24 帧**用了。
   收尾段实际只有 0.4 秒，短了一半。正确值是 **48**。
2. **缺起手段**：短按 Boost 一帧就跳进收尾段，"喷出去"的主体（0.333 秒满速）整段被省掉。
   标定的 `dash_start` 10f@30fps 不是装饰，它是位移的主体。

两条叠起来，点喷只有 **3.3m** —— 玩家感受就是"喷了一下没动"。

### 实测（三个距离，改前 → 改后）

| 场景 | 改前 | 改后 | 说明 |
| --- | --- | --- | --- |
| **点一下 Boost**（短按就松） | **3.3m** | **13.1m** | 起手 20F × 22 m/s + 收尾 48F 衰减 |
| 按住 1 秒（60F） | 24.6m | **27.9m** | 收尾段变长带来的增加 |
| 满槽按住到过热 | 75m | **78.1m** | 主战区 120m 的 65% |

**场地比例校验**：点喷 13.1m ÷ 120m = **10.9%**。
本家资料里"一次 boost 用尽的移动距离"是 **6–14 单位**（NEXT PLUS 机体ブースト能力一覧），
按同尺度折算就是 5–12% 场地 —— 改后落在区间内，改前只有 2.7%，明显偏短。
这条比例校验比"我觉得近了"可靠，所以把它写成了测试断言。

### 改了什么

| 位置 | 改动 |
| --- | --- |
| `SimConfig.BoostDashStartFrames`（新） | **20**：起手段帧数，短按不能提前结束 |
| `SimConfig.BoostDashEndFrames` | **24 → 48**（30fps 的 0.8s 在 60Hz 下的帧数） |
| `FighterSim.IsBoostDashOver` | 增加起手段保护：`StateFrame < BoostDashStartFrames` 时不结束；**过热例外**（推力熄灭必须立刻停） |
| `Tests/EditMode/BoostDashTests.cs` | 新增三条距离断言（点喷 / 按住 1 秒 / 满槽）+ 起手段不可截断；8 条既有用例补 `HoldThroughDashStartup`（松手前先过完起手段） |

### 实测（测试层）

- fast 层：**196/196 通过**（+4）
- `AQuickTapCoversAboutThirteenMeters` —— 断言 10–18m（改前 3.3m 在这个区间外，会红）
- `HoldingForOneSecondCoversAboutTwentySevenMeters` —— 24–33m
- `AFullTankCarriesAcrossMostOfTheArena` —— 70–95m
- `DashStartupCannotBeCutShort` —— 起手段内逐帧断言仍在 `BoostDash`
- 表现层 / Editor：`dotnet build` 各 0 error
- Unity 层：未复测（编辑器工程锁）

### 刻意未做

| 项 | 为什么不做 |
| --- | --- |
| `dash_loop` 两档（30f / 50f） | 标定里机体按机动性分档，本项目现在是单机体，先统一 60F（= 30fps 的 30f）。多机体时作为机体参数再加 |
| 提高 `BoostSpeed`（22 → ?） | 距离不足的根因是时长不是速度。先修时长，速度保持不动 —— 一次只改一个变量才看得清手感变化 |
| 收尾段起点速度改成 BD 全速 | 标定逻辑是"段尾回落到 base（×4/6），`dash_end` 从 base 衰减到 0"，照抄 |
| `dodge`（25f@30fps = 50F）与 `StepFrames = 16` 的对齐 | 属 Step 手感，不是本次需求；记在这里避免下次又忘 |

### 待人工决定

1. **13.1m 的点喷够不够**：这是"起手 0.333s + 滑行 0.8s"的直译。若上机觉得还要更远，
   优先调 `BoostDashStartFrames`（20 → 24/28），而不是动 `BoostSpeed` —— 后者会连带影响 BD 巡航与满槽距离。
2. **起手段内不能取消合不合适**：现在 20F 内松手也停不下来（本家起手动画同理）。若上机觉得"点喷后想立刻接射击很别扭"，
   那是取消表的事（BD→射击 openAt 0.35，正好落在起手段之后），不是起手段长度的问题。

---

## 2026-12-06 · 气槽按本家复刻规格重做

### 结论

对标 `气槽-本家复刻.md`（本家 EXVS2IB 复刻规格，逐档实测验证过）。查出三处错误，**全都是"把次级量当成主量"**：

| # | 原实现 | 本家 | 性质 |
| --- | --- | --- | --- |
| ① | 着地硬直最短 **26F**，半槽到空只多约 2F | 青着地（≥半槽）**20F**，二次函数 `round(20+22t²)` | **26F 其实是 25% 残量的值**，被当成了最小值 |
| ② | BD 巡航速率统一 **23.3/s**（= 100 ÷ 4.3s） | 按 Cost 分档 `(100 − 起手) ÷ (4.3×60 − 12F)` | 没扣起手成本、也没扣不收费的 12 帧 |
| ③ | 起跳**不扣费**，长按速率 **40/s** | 起跳先扣 **4**，长按 `(100−4) ÷ 2.5s = 38.4/s` | 少了一段固定成本，速率因此偏高 |

第 ① 条影响最大：落地惩罚整体偏重（每次落地多 6 帧硬直），而且**形状**完全不对 —— 本家是"半槽以上一动不动，越接近空涨得越快"，旧实现是"半槽就开始涨，但只涨 2 帧"。

### 实测（跑引擎，不是纸面推导）

```
BD 次数     1500=6  2000=6  2500=7  3000=8        本家=6/6/7/8 ✓
Step 次数   2000=5  3000=6                          本家公式=5/6.67（wiki 说"5 回固定"，按公式走）
长按 BD     258F    rate=20.325/s                   本家=258F ✓
长按跳跃    150F    rate=38.400/s                   本家=150F ✓
着地硬直    100%=20 50%=20 40%=21 30%=24 25%=26
            20%=28 10%=34 5%=38 0%=42              本家全表 ✓
```

着地硬直这一列是逐个残量点验的，不是抽查两个点 —— 因为这条曲线的价值就在**形状**，只验端点会被"平曲线"蒙混过去（旧实现半槽 26F、空 28F，两端看起来也"差不多对"）。

### 改动清单

| 文件 | 改动 |
| --- | --- |
| `Simulation/SimConfig.cs` | 着地硬直：删 `LandingStunShortFrames(26)` / `LandingStunNearEmptyFrames(28)`，改 `LandingStunMinFrames = 20` + `LandingStunCurveSpanFrames = 22`；`LandingStunFrames` 重写为二次函数（含 0 残量按过热口径）；气槽：删 `BoostHoldDrainPerSecond(23.3)`，新增 `BoostSustainPerSecond(cost)` / `JumpCost = 4` / `BoostSustainTotalSeconds = 4.3` / `BoostDashMinFrames = 12` / `JumpHoldTotalSeconds = 2.5`；`JumpHoldDrainPerSecond` 改为属性 `(100−4)÷2.5`；`AirJumpCost` 8 → 4.8 |
| `Simulation/BoostTank.cs` | 新增 `BoostDashSustainPerSecond`（构造时按本机 Cost 算） |
| `Simulation/FighterSim.cs` | BD 巡航：**前 12F 不收费** + 用本机分档速率；起跳扣 `JumpCost`（余额不足按剩余扣） |
| `Tests/EditMode/BoostTankTests.cs` | 重写两条 + 新增四条：BD 巡航总时长 258F、各 Cost 档总时长一致、起跳+长按 150F、着地硬直**逐档全表**、硬直单调性 |
| `Tests/EditMode/FighterSimTests.cs` | 两处旧值（26F / 24F 起）改为按 `LandingStunMinFrames` 断言 |
| `Tests/EditMode/BoostDashTests.cs` | 同上（着地硬直下界） |
| `docs/PROCESS.md` | §5.2 气槽表：补起跳/续跳成本、BD 巡航分档说明；着地硬直行改为二次函数 + 逐档表；变更记录 v3.2 |

### 刻意未做

| 项 | 为什么不做 |
| --- | --- |
| 受身回 2 成气 | 本项目没有独立受身操作（`C` 规则里没有受身输入），先不接 |
| 后 BD 消耗惩罚 -10% | 我们现在是**成本 ×8/7 递增**（本家"满槽 8 回变 7 回"的等效），复刻文档里写的 "-10% 左右" 是另一种近似。两套不要混用，等上机定 |
| 过热滞空惩罚（15 秒起逐级递减） | 本家是"过热后在空中滞留即缩短可操作时间"，本项目只做了"过热不能推进"。要做得有"过热计时器"，属阶段 3 |
| 盾消耗（0.4/帧、格挡回复 3.2） | 本项目没有盾。等防御系统真做的时候一起接 |
| 地面 trickle 回气 0.42/帧 | 那是给"没走着地流程的零星消耗"兜底的。我们没有那种路径（回气只发生在着地瞬间与地上 Step 结束），加了反而变成"慢慢爬" |
| Step 次数"5 回固定" | 公式给 Cost 3000 算 6 次（stepCost 15），wiki 说 5 回固定。两者冲突，按公式走并在 §5.2 标注差异 |

### 待人工决定

1. **着地硬直 20F 是不是太短**：本家青着地就是 20F（0.33 秒）。若上机觉得"满血落地几乎没有惩罚、落地感很轻"，
   那是 `LandingStunMinFrames` 一个字段的事 —— 但**先别动**，先确认是不是因为旧值 26F 让你习惯了更重的落地。
2. **Cost 3000 的 Step 是 5 次还是 6 次**：公式（BD × 1.2 = 15 → 6.67 次，实测 6）与 wiki（5 回固定）冲突。
   本家实测数据我们只有 Cost 2000（5 次）与 2500（5 次），3000 没测过。

---

## 2026-12-06 · 镜头滚转回正改为缓起缓停（治"BD 落地后回正突兀"）

### 结论

上机反馈："镜头在 BD 结束落地后回正得太突兀"。

根因不在回正**时长**，而在回正**曲线两端的速度**。旧实现是：

```
延迟期（0.165s）：完全不动
之后：按"剩余角度 ÷ 剩余时间"线性回正
```

两处一阶突变，都能被眼睛抓到：

1. **延迟结束那一帧**：速度从 0 直接跳到满速 —— 观感是"镜头先卡住、然后突然开始转"。
2. **到点那一帧**：速度从满速直接掉到 0 —— 观感是"转着转着咔一下停住"。
   更糟的是 `active >= duration` 时直接 `return 0f`：跨过终点那帧 roll 从一个非零值**瞬跳**到 0。

改用 **smoothstep `t²(3−2t)`**，两端导数都是 0：起步从 0 平滑加速、落位平滑减速。

同时把**跟随**也换了：

| | 旧 | 新 |
| --- | --- | --- |
| 冲刺中跟随 | 限速逼近（90°/s） | **指数逼近**（时间常数 0.08s） |
| 结束回正 | 延迟 + 线性 | 延迟 + **smoothstep** |

限速逼近的问题是"启动瞬间速度从 0 跳到满速"，那是突兀的另一半 ——
侧移 BD 一上手，镜头就"啪"一下歪过去。指数逼近的速度与距离成正比，起手自然、落位不过冲。

回正还改成**幂等**（`RollRevertAt(冲刺结束那一刻的角度, 距结束多久)`）：
不依赖上一帧、不累积误差，掉帧也不会改变回正进度。旧实现是逐帧 `MoveTowards` 累积，帧时长抖动会让回正曲线跟着抖。

### 实测

- fast 层：**200/200 通过**（+2）
- 新增：
  - `RollRevertStartsAndEndsGently` —— 延迟刚结束时应仍 > 98% 起始角（缓起）、中点正好 50%、接近终点应 < 1%（缓停）
  - `RollRevertIsIdempotent` —— 同一时刻算两次结果完全相同；时间推进时单调下降
  - `RollFollowIsSmoothAndNeverOvershoots`（改写）—— 一帧走不完目标、但第一帧要走掉一成以上、120 帧内收敛且**不过冲**
- 表现层 / Editor：`dotnet build` 各 0 error
- Unity 层：未复测（编辑器工程锁）

### 改动清单

| 文件 | 改动 |
| --- | --- |
| `Simulation/CameraFeel.cs` | `RollFollowStep` 改为指数逼近；`RollRevertStep` → **`RollRevertAt`**（幂等 + smoothstep） |
| `Simulation/MechMath.cs` | 新增 `Exp` |
| `Simulation/SimConfig.cs` | `CameraRollFollowDegreesPerSecond(90)` → **`CameraRollFollowTime = 0.08f`**（时间常数，比"每秒多少度"更好调） |
| `Presentation/LockOnCamera.cs` | 记录 `_rollAtDashEnd`（冲刺结束那一刻的姿态），回正改为按"距结束多久"直接求值 |
| `Tests/EditMode/CameraFeelTests.cs` | 三条用例改写/新增（见上） |

### 刻意未做

| 项 | 为什么不做 |
| --- | --- |
| 缩短回正时长（2s → 更短） | 2 秒是标定值（`ZRotateRevertDuration`）。先修曲线形状，别同时动两个变量 —— 否则分不清"变舒服"是因为平滑还是因为变快 |
| 落地瞬间强制归零 | 那是最突兀的做法（roll 直接跳 0）。落地是"站稳"，不是"姿态重置" |
| 落地后单独用更短的回正时长 | 会让 duration 在落地那一刻突变，进度 t 跟着跳，反而制造新的不连续。要做应该用"落地时重新锚定角度"，是另一套逻辑 |

### 待人工决定

1. **0.08s 的跟随时间常数**：约 3 帧走完六成。偏小 → 侧倾跟得太急，还是有点"啪"；偏大 → 侧移时镜头软绵绵跟不上。
   调 `SimConfig.CameraRollFollowTime` 一处。
2. **回正 2 秒是否偏长**：如果修完平滑后仍觉得"落地后镜头还歪着走一段"，那才是时长问题，
   调 `CameraRollRevertDuration`（建议 1.2–1.5，别低于 1.0，否则惯性感没了）。

---

## 2026-12-06 · 滚转回正时长改到与滑行段等长（治"落地后镜头还歪着走一段"）

### 结论

上一条修的是曲线形状（两端平滑），这一条修的是**时长**——两个问题不是同一个。

先算清楚时间线。地面 BD 的完整过程是：

```
冲刺中（roll 跟随到 10°） → 松手 → dash_end 滑行段 48F = 0.8s → 落地 → 着地硬直 20F
```

而滚转回正是**从冲刺结束那一刻开始计时**的（`_dashEndedAt` 在 BD→DashEnd 时记录）。于是：

| | 回正时长 2.0s（本家值） | 回正时长 0.8s（改后） |
| --- | --- | --- |
| 滑行段结束时已回正 | 24% | **89%** |
| **落地那一刻的残留** | **7.6°** | **1.1°** |
| 落地后还要走多久 | **1.365 秒** | 0.165 秒 |

7.6° 在 65° FOV 下是肉眼可见的倾斜，而且要在落地后继续走 1.3 秒 —— 这就是"还歪着走一段"。

**改法**：`CameraRollRevertDuration` 从本家的 2.0 改成 **0.8**，与滑行段长度（`BoostDashEndFrames = 48F`）等长。
这是个有依据的取值，不是拍脑袋：回正窗口对齐滑行段，滑行结束时自然收尾，落地即正。

空中松手（不落地）时总时长变成 0.965s（延迟 0.165 + 回正 0.8），
比起原来的 2.165s 更利索，但因为曲线是 smoothstep，**不会显得急刹**。

### 实测

- fast 层：**201/201 通过**（+1）
- 新增 `RollIsNearlySettledByTheTimeDashEndFinishes`：
  按 `BoostDashEndFrames / 60` 算出落地时刻，断言那一刻残留 < 15% 起始角（即 < 1.5°），
  且再 0.2 秒后彻底归零。**这条断言把"落地时不能还歪着"钉住了** —— 以后谁把 duration 调回 2.0，它立刻红。
- 改写 `RollHoldsDuringTheDelayThenRevertsInDuration`：中点改用 `delay + duration × 0.5`（原来的 `delay + 1f` 在 0.8s 时长下已经越过终点，会误判）
- 表现层 / Editor：`dotnet build` 各 0 error
- Unity 层：未复测（编辑器工程锁）

### 改动清单

| 文件 | 改动 |
| --- | --- |
| `Simulation/SimConfig.cs` | `CameraRollRevertDuration` 2.0 → **0.8**，注释写明"与滑行段等长"的推导与偏离本家的理由 |
| `Tests/EditMode/CameraFeelTests.cs` | 新增 `RollIsNearlySettledByTheTimeDashEndFinishes`；改写上一条的中点取法 |

### 刻意未做

| 项 | 为什么不做 |
| --- | --- |
| 落地后单独加速回正（时间流速倍率） | 能让落地后更快，但会引入"落地那一刻速度突然变大"的新不连续。**先把时长对齐滑行段**，问题就基本消失了，不值得加一层机制 |
| 落地瞬间强制 `roll = 0` | 最突兀的做法，roll 会直接跳变 |
| 把延迟 0.165s 也去掉 | 那是本家的 `DashEndZRotateRevertDelay`，是"冲刺后的惯性"来源，去掉会变成"松手立刻回正" |
| 空中 BD 也缩短到 0.8s 以外 | 空中松手后总时长现在 0.965s，已经够利索；再短就失去惯性感 |

### 待人工决定

1. **0.8s 够不够快**：落地残留 1.1°，理论上看不出来。若仍觉得"落地后还有一点点歪"，可以降到 0.6
   —— 但注意 `RollIsNearlySettledByTheTimeDashEndFinishes` 的上界也会跟着变，不是无脑调。
2. **空中松手 0.965s 是快了还是慢了**：这是"BD 结束后镜头回正"的惯性感。觉得"回得太快、没有余韵"就往 1.0–1.2 加，
   但**不能超过 `BoostDashEndFrames / 60`（0.8s）太多**，否则落地又歪了 —— 这两个诉求是同一个参数在拉扯，
   真要分开就得做"落地后加速"那一层（见上表刻意未做）。

---

## 2026-12-06 · 对照同源项目 AuroraCircuit 的镜头实现（滚转量级差 16 倍）

### 结论

去读了另一个同源项目的镜头实现（`G:\DS项目汇总\EXVS\AuroraCircuit\web\`）。它的镜头分**四层**：

| 层 | 文件 | 作用 |
| --- | --- | --- |
| 跟随 | `view.js::placeChaseCamera` | 主玩法锁定跟随（**唯一影响操作的那一层**） |
| 演出 | `action-camera.js` | 招式特写（`bank` 滚转只在这一层） |
| 受击 | `steady-lens.js` | 被打时的稳定镜头（roll 被钳到 0.005 rad 以内） |
| 机动 | `mobility-fx.js` | BD / Step 的镜头反馈（**FOV 冲击 + 微小滚转**） |

**主玩法跟随镜头完全没有滚转** —— `view.js` 里搜不到任何 `rotateZ` / `angles.z` / `.roll`。

滚转只出现在三处，而且都很小：

| 位置 | 滚转量级 |
| --- | --- |
| `mobility-fx.js`（Step 时） | **0.011 rad ≈ 0.63°**（arcade 档）；`light` 档 0.17°；**`steady` 档 0** |
| `action-camera.js`（演出） | `clamp(bank·0.55, -3.5, 3.5)` → **±3.5°** |
| `steady-lens.js`（受击） | **0.005 rad ≈ 0.29°** |

而且 **默认档位就是 `steady`**（`motionStyle = "steady"`，`input.js` 与 `view.js` 两处默认值都是它）——
也就是说这个项目**开箱状态是完全没有滚转的**，只在用户主动切到 `light` / `arcade` 才有。

### 和我们的对比

| 维度 | 我们（改前） | AuroraCircuit | 差距 |
| --- | --- | --- | --- |
| BD 横移滚转 | **10°**（Near）/ 5°（Far） | **0°**（BD 根本不滚） | ∞ |
| Step 滚转 | 同 BD（10°） | **0.63°** | **16 倍** |
| 演出滚转上限 | —— | ±3.5° | —— |
| BD 的速度感来源 | **滚转** | **FOV 冲击 +1.4~3.6°** | 完全不同的手段 |
| 默认档位 | 恒定 10° | `steady` = 0，可选 light/arcade | —— |

**这就是根因**：我们按本家 `ZRotate.MaxAngle = 10` 直接取了 10° 滚转，
但那个字段的语义本来就是推定的（当初在 `REF-CAMERA.md` 里标的是"推定属镜头滚转通用上限"）。
同源项目把滚动量级压在 **1° 以内**、且默认关闭 —— 滚 10° 之后无论怎么调回正曲线，
过程都一定看得见，所以"回正突兀"和"落地后还歪着走一段"是**永远调不好**的：
问题不在回正，在于**根本不该滚那么多**。

### 本次改动

| 项 | 改前 | 改后 |
| --- | --- | --- |
| `CameraRollMaxDegreesNear` | 10 | **1.2** |
| `CameraRollMaxDegreesFar` | 5 | **0.6** |
| BD / Step 的镜头反馈 | 只有滚转 | **滚转（~1°）+ FOV 冲击** |
| 新增 `CameraFovKickBoost` | —— | **2.5°**（基础 FOV 65，约 +3.8%） |
| 新增 `CameraFovKickStep` | —— | **1.2°** |
| 新增 `CameraFovKickTime` | —— | **0.045s**（同源项目的 `1/22`） |

FOV 冲击照同源项目的形状做：BD 起手第 2 帧最强，之后按 5 帧时间常数衰减到一个较小的持续值；
松手立刻按 0.045s 回落。**加速感来自"画面整个张开"，不是"机身歪过去"** —— 后者是晕的来源。

### 实测

- fast 层：**202/202 通过**（+1，改 1 条）
- `RollCapStaysInsideOneDegree`（改写自 `RollCapIsTenNearAndFiveFar`）——
  断言近身 ≤2°、远距 ≤1.5°，并注明这是**防回归**：谁把 10° 加回来它立刻红
- `BoostFovKickIsBiggerThanStep` —— BD 冲击 > Step 冲击，且在 1–6° 的合理区间
- 表现层 / Editor：`dotnet build` 各 0 error

### 另外三个"值得抄但这次没抄"的东西

| 项 | AuroraCircuit 的做法 | 为什么值得抄 |
| --- | --- | --- |
| **极坐标跟随** | 锁定时光看 `yaw + radius`，`turn` 被 `clamp` 到 **150°/s**，而不是插值直角坐标 | 直角插值会让相机"抄近路穿过去"，极坐标是绕弧走，切锁/绕背时构图稳定得多 |
| **相机随驾驶员平移** | `camera.position.add(travel)`（`travel` = 焦点变化量），**只缓动吊臂相对驾驶员的变化** | 快速移动时相机不会整体滞后，只有 boom 的变化被平滑 —— 我们的分轴 SmoothDamp 是整体滞后 |
| **目标不出画的硬保护** | `aimLock` + `ensureTargetVisible`：把目标胸口投影到屏幕，超出 safe 区（0.84/0.80）才强制修正视线 | 我们的做法是"注视点权重随距离插值"，是软手段，远距离仍可能丢目标 |
| **镜头动态强度分档** | `steady`(0) / `light`(8%) / `arcade`(100%)，默认 steady | 把"晕不晕"交给玩家选，比自己拍一个值稳妥 |
| **俯仰硬限制** | `minBattlePitch -38°` / `maxBattlePitch +32°` / 俯冲 `-76°` | 我们的相机跟随锚点，没有俯仰上限，极端高度差时构图会翻 |

这几项都记在这里，属于下一批（不是这次需求）。**极坐标跟随**和**相机随驾驶员平移**优先级最高。

### 刻意未做

| 项 | 为什么不做 |
| --- | --- |
| 直接照抄四层镜头架构 | AuroraCircuit 有演出/特写系统（`action-camera` 32KB），我们阶段 2 还没有招式特写。等真做特写时再照搬那一层 |
| `motionStyle` 三档用户选项 | 需要设置界面。现在先把量级定对（1.2°），档位以后加 |
| 极坐标跟随 / 随驾驶员平移 | 是重写跟随逻辑，属独立一批。这次只修量级，避免一次改两个变量 |

---

## 2026-12-06 · 移植同源项目的两项跟随改进（极坐标 + 随驾驶员平移）

### 结论

按上一批的对照结论，把 AuroraCircuit 的两个跟随做法移植过来了。这两项解决的是**同一个老毛病**：
相机"整体滞后"，只是表现在两个不同场景里。

### ① 随驾驶员平移（travel）

旧实现：`SmoothDamp(当前位置 → 目标位置)`，而目标位置随驾驶员移动 —— 于是相机整体滞后。
按档位算：低速档 1.0s、走路 6 m/s → **落后约 6 米**；高速档 0.05s、BD 22 m/s → 落后 1.1 米。

新做法（照 AuroraCircuit）：把"驾驶员胸口这一帧的位移"**原样**加到相机上，不参与任何平滑：

```csharp
Vector3 travel = focusNow - _prevFocus;
transform.position += travel;
```

被平滑的只剩"**boom（吊臂）相对驾驶员的变化**"。
效果是：驾驶员怎么动，相机就怎么动；变化的只是相机与驾驶员的距离和角度。

这条对低速档（1.0s）意义最大 —— 那一档本来是为了"小幅调整时不抖"，结果变成了"走路时相机掉队"。

### ② 极坐标跟随（OrbitStep）

旧实现：直角坐标上直接插值位置。问题是**方位角接近 180° 时会抄近路**：
切目标、或者对手从身边绕到背后时，"远离目标"的方向整个翻转，
直角插值会让相机沿直线**穿过玩家身体**（半径一路掉到 0 再涨回来）。

新做法：以**注视点锚**为极点，把偏移拆成 `(方位角, 水平半径)` 分别处理：
- 方位角：指数逼近，再被 `CameraYawTurnDegreesPerSecond = 150°/s` 卡住
- 半径：指数逼近（时间常数用速度档位）
- 高度：单独指数逼近（`CameraFollowDampingVertical = 0.02s`）

方位角限速是 AuroraCircuit 的关键细节：**角速度比线速度更容易让人晕**。
150°/s 意味着转 180° 要 1.2 秒，够快但不会糊。

数学抽成了纯函数 `CameraFeel.OrbitStep(curRel, desRel, k, maxTurn)`，所以能在 fast 层钉住。

### 实测

- fast 层：**205/205 通过**（+3）
- 新增三条（都盯极坐标的**性质**，不是数值）：
  - `OrbitStepDoesNotCutThroughThePivot` —— 相机从正前 10m 翻到正后 10m 的一步，**半径必须仍 ≈10**
    （直角插值这一步会剩 4m，也就是"穿过玩家"）
  - `OrbitStepRespectsTheYawSpeedLimit` —— `k = 1`（本该一步到位）时仍被卡在 2.5°/帧
  - `OrbitStepConvergesToTheGoal` —— 反复迭代收敛到目标偏移
- 表现层 / Editor：`dotnet build` 各 0 error
- Unity 层：未复测（编辑器工程锁）

> 写这三条时踩了个自坑：`OrbitStepRespectsTheYawSpeedLimit` 第一版把 `150/60` 先当度数、
    又乘了一次弧度转换，得到 6.25° 而不是 2.5°，测试红了两次。**是测试写错，不是实现错**
    （用探针打了中间值才确认）。写进这里，免得下次又怀疑实现。

### 改动清单

| 文件 | 改动 |
| --- | --- |
| `Simulation/CameraFeel.cs` | 新增 `OrbitStep`（纯函数：方位角限速 + 半径插值） |
| `Simulation/SimConfig.cs` | 新增 `CameraYawTurnDegreesPerSecond = 150` |
| `Presentation/LockOnCamera.cs` | 新增 `_prevFocus/_focusInitialized` 做 travel 平移；`SmoothPosition` → `OrbitTowards`（调 `OrbitStep`）；删掉不再用的 `_followVelocityH/_followVelocityV` |
| `Tests/EditMode/CameraFeelTests.cs` | 新增三条极坐标断言 |

### 刻意未做

| 项 | 为什么不做 |
| --- | --- |
| 无锁定跟随也加 travel | 那是过渡状态（场上没活目标）。加了要同时重写 fallback 的平滑，属另一批；现在切回锁定时会重置基准，不会跳 |
| 绕**目标**转（AuroraCircuit 的 pivot 是 target） | 那边绕目标转是因为"锁定时要看住敌人"。我们的构型是"相机在自己背后 46° 俯视"，绕自己锚点转才对得上这套重心。**几何不同，不能照抄 pivot** |
| 极坐标里也做半径限速 | AuroraCircuit 用 `clampLength(0, 32·dt)` 事后卡一道，我们保留了 `LimitStep`（1.2m/帧）做同样的事，不重复加 |

### 待人工决定

1. **travel 会不会让远处目标的画面抖动**：相机现在严格跟着驾驶员，驾驶员微动会让整个画面平移。
   理论上驾驶员静止时不抖（速度 0），但 BD 起步/急停时画面会"啪"地跟上 —— 这正是想要的效果，
   不过要上机确认不会变成"地面纹理在滑"。
2. **150°/s 的角速度上限**：绕背 1.2 秒转完。偏快 → 甩镜头；偏慢 → 对手绕背时相机跟不上、看不见人。
   调 `CameraYawTurnDegreesPerSecond` 一处。

---

## 2026-12-06 · 收紧三处"镜头飞出去 / 突然回正"的来源

### 结论

上机反馈："镜头惯性太快了飞出去了，然后又突然回正"。

上一批移植的 travel（随驾驶员平移）是 100% 硬跟，加上新加的 FOV 冲击，一共引入了**三个**会让人觉得"飞出去"的来源。
我看不到画面，所以三个都按"肯定是往这个方向"收紧了，每个都是独立可调的一处参数：

| # | 来源 | 现象 | 修法 |
| --- | --- | --- | --- |
| ① | travel **100% 硬跟** | 相机没有任何滞后缓冲，BD 22 m/s 下背景变成一条飞掠的直线 | `CameraFocusTravelScale` = **0.85**（留 15% 由极坐标补齐）；再加单帧上限 **0.5 m/帧** 防掉帧跳动 |
| ② | FOV 冲击**回落太快** | 松手瞬间画面"猛地一缩" | 上升/回落拆成两段：升 **0.045s**（点火要脆）、降 **0.15s**（缩回要缓） |
| ③ | **贴脸拉远没封顶** | BD 冲向目标时相机被一路推开 4.5 米；越过目标后 nearPull 消失，又被拉回来 | 新增 `LockCameraNearPullMax` = **2 m** |

第 ③ 条大概最符合"飞出去 → 突然回正"这个**先后顺序**的描述：
BD 冲向目标 → `separation` 变小 → `nearPull` 让 boom 从 7.1 长到 11.6（+4.5m，0.4 秒内推开 4 米）；
穿过目标后 `separation` 变大 → nearPull 消失 → boom 立刻缩回 7.1。**一推一收，正是"飞出去又回正"。**

### 改动清单

| 文件 | 改动 |
| --- | --- |
| `Simulation/SimConfig.cs` | 新增 `CameraFocusTravelScale = 0.85` / `CameraFocusTravelMaxPerFrame = 0.5` / `CameraFovKickFallTime = 0.15` / `LockCameraNearPullMax = 2f`；`CameraFovKickTime` 注释改为"仅上升" |
| `Simulation/CameraFeel.cs` | `Resolve` 里对 `nearPull` 封顶 |
| `Presentation/LockOnCamera.cs` | travel 乘 scale + 单帧 clamp；`UpdateFov` 按上升/回落选不同时间常数 |
| `Tests/EditMode/CameraFeelTests.cs` | 新增 `FocusTravelKeepsSomeLag`、`NearPullIsCapped`；`BoostFovKickIsBiggerThanStep` 补"回落必须慢于上升" |

### 实测

- fast 层：**207/207 通过**（+2）
- `NearPullIsCapped` —— 贴脸时臂长增量 ≤ `LockCameraNearPullMax`，且不顶到 `LockCameraMaxDistance`
- `FocusTravelKeepsSomeLag` —— scale 在 0.6~1.0 之间（跟太少会回到"相机掉队 6 米"，跟太死就没有惯性）；单帧上限必须 > BD 一帧位移（0.44m）留余量
- `BoostFovKickIsBiggerThanStep` 补一条 —— 回落时间必须 > 上升 × 1.5
- 表现层 / Editor：`dotnet build` 各 0 error

### 待人工决定（三个旋钮，按现象对号入座）

| 现象 | 调哪个 | 方向 |
| --- | --- | --- |
| BD 时画面快得"飞"、晕 | `CameraFocusTravelScale` | 往下（0.85 → 0.6~0.7）；再不行就是 `CameraFovKickBoost` 也要降 |
| 松手/落地时画面"缩一下" | `CameraFovKickFallTime` | 再拉长（0.15 → 0.25） |
| 贴脸时镜头被推开、离开后又收回 | `LockCameraNearPullMax` | 往下（2 → 1.2）；或者 `LockCameraNearPullPerMeter` 一起降 |
| 绕背后镜头甩得看不清人 | `CameraYawTurnDegreesPerSecond` | 往下（150 → 100） |

**如果还不对，告诉我具体是哪一段**（"BD 期间" / "松手那一刻" / "贴脸时" / "落地时"）——
这四个阶段各自对应上面不同的旋钮，混在一起调只会越调越乱。

---

## 2026-12-06 · 定位到"BD 落地"那一刻的两处垂直跳变

### 结论

用户指明了阶段：**BD 落地时**。把这个瞬间拆成逐帧看，找到两处**同一帧发生**的垂直跳变：

| # | 跳变 | 幅度 | 为什么是跳变 |
| --- | --- | --- | --- |
| ① | `VerticalSpeed` 被 `OnLanded` 清零 → `VerticalOffsetFor` 归零 | **0.56m** | 落地前以 −5.6 m/s 下落（hover 0.35m 自由落体 0.125s），`abs(−5.6) × 0.1 = 0.56`；落地那帧直接变 0 |
| ② | `Height` 从悬浮高度钳到 0 的尾差 | ~0.05m | 小，可忽略 |

而垂直方向的跟随时**间常数只有 0.02s**（本家 `FollowDampingTimeVertical`，语义是"纵向零延迟不晃"）——
0.02s 意味着**两帧内走完 97%**。于是 0.56m 的偏移在两帧里砸下去：
在 7 米外的相机看，这是约 4.6° 的视角突变。**这就是"突然回正"**。

### 修法

**① 给 Rise/Fall 偏移加时间平滑**（`CameraRiseOffsetSmoothTime = 0.18s`）：

```csharp
float rawOffset = CameraFeel.VerticalOffsetFor(player.VerticalSpeed, rigBlend, cfg);
_riseOffset = CameraFeel.DampTowards(_riseOffset, rawOffset, dt, cfg.CameraRiseOffsetSmoothTime);
```

一帧只走 8.9%，0.56m 变成 11 帧淡出 —— 落地是"缓缓落座"，不是"砸下来"。
起跳的抬升也走同一条曲线，所以**起飞同样更柔和**（不会一窜）。

**② travel 只跟水平分量**（`travel.y = 0`）：

那一帧 `Height` 的尾差本来会被 travel 原样搬到相机上（1 帧内下移）。垂直方向统一交给
boom 的高度插值 + 上面那条平滑偏移，路径只有一条，不会两处各砸一次。

### 为什么不动 `CameraFollowDampingVertical`（0.02s）

试过这条路，否决了：把 0.02 调到 0.05 能让落地柔一点，但**跳跃 14 m/s 时相机会滞后 0.7 米**——
那是本家"纵向零延迟不晃"特意规避的。**用一个全局参数去治一个局部跳变，会引入一个更常见的问题。**
所以改成"只平滑那个会跳变的输入量"。

### 实测

- fast 层：**208/208 通过**（+1）
- 新增 `RiseOffsetFadesOutInsteadOfSnapping`：
  以 −5.6 m/s 下落时的偏移（>0.4m 作为前提断言），落地后**一帧最多降两成**、不会直接归零，
  11 帧（0.18s）后淡出大半。改回"无平滑"时这条立刻红。
- 表现层 / Editor：`dotnet build` 各 0 error

### 改动清单

| 文件 | 改动 |
| --- | --- |
| `Simulation/CameraFeel.cs` | 新增 `DampTowards`（统一的指数逼近，滚转/垂直偏移/FOV 共用同一口径） |
| `Simulation/SimConfig.cs` | 新增 `CameraRiseOffsetSmoothTime = 0.18f` |
| `Presentation/LockOnCamera.cs` | 新增 `_riseOffset` 平滑值；`VerticalOffsetFor` 的原始值先过 `DampTowards`；travel 置 `y = 0` |
| `Tests/EditMode/CameraFeelTests.cs` | 新增 `RiseOffsetFadesOutInsteadOfSnapping` |

### 待人工决定

1. **0.18s 够不够**：约 11 帧。若落地仍觉得"沉"，往上调到 0.25；若觉得"落地没重量"（太飘），降到 0.12。
2. **落地后还想要一点"砸地"的反馈**吗：现在是完全平滑的。若想要"落地感"，正确做法是加**一次性震动**
   （`CameraShake` 的 L1/L2 档，0.05~0.1 幅度 / 0.13~0.2s），而不是让相机自己砸下去 —— 那两件事在观感上完全不同。

---

## 2026-12-06 · 落地顿挫的真正来源：注视点零延迟，不是锚点太高

### 先回答假设：降低锚点不管用，还会更糟

用户怀疑"绑定的中心点（注视点锚 `LockCameraAnchorHeight = 0.83`）太高"。算了一遍三个锚点高度的实际影响：

| 锚点高 | 相对垂直 | 半径 | 俯角 | **转身 1° 的线速度** | **落地下移量** |
| --- | --- | --- | --- | --- | --- |
| **0.83**（当前） | 5.13 | 7.11 | 46.1° | **0.124 m/s** | 0.31 m |
| 0.30 | 5.66 | 7.51 | 48.9° | 0.131 m/s | 0.31 m |
| 0.00（脚底） | 5.96 | 7.73 | 50.4° | **0.135 m/s** | 0.31 m |

两列数字说明问题：

1. **落地下移量和锚点高度完全无关**（都是 0.31m）。降幅 = 玩家高度变化 × (1 − 注视权重)，锚点只是把它整体平移。
2. **锚点越低，半径越大 → 转身线速度反而更快**（0.124 → 0.135 m/s），俯角也更陡（46° → 50°）。

所以降锚点是"更突兀 + 更陡的俯视"，方向反了。锚点决定的是**构图**（俯角），不是**顿挫**。

### 那顿挫来自哪：两条垂直路径不同步

落地那一帧，垂直方向有两条独立的跟随：

| 路径 | 时间常数 | 落地后第一帧的位移 |
| --- | --- | --- |
| 相机位置的高度（`CameraFollowDampingVertical`） | **0.02s** → 一帧走 56% | 0.35m × 0.56 = **0.20m** |
| 注视点的高度（`CameraLookAtDampingVertical`） | **0.0s**（本家零延迟）→ 一帧走 100% | 0.31m × 1.00 = **0.31m** |

**相机已经降了 0.20m，视线却已经降了 0.31m** —— 视线比相机掉得更快，
于是那一帧的俯角**变小**（画面"抬头"一下），下一帧再追平。这就是那一下"顿"。

本家 `TowardDampingTimeVertical = 0` 是有前提的：它把注视点钉在自己身上、
**而且没有 BD 悬浮高度**，落地时注视点根本不跳。我们自加了 `BoostDashHoverHeight = 0.35`，
照抄那个 0 就等于把"本家不会发生的事"做成了硬跳变。

### 修法

`CameraLookAtDampingVertical`：**0 → 0.05s**。

落地那 0.31m 分摊到 5 帧左右（约 0.6°/帧），是"视线缓缓压下来"。
仍然明显快于水平的 0.1s，**"纵向比横向跟得紧"这个本家性质保住了**。

### 实测

- fast 层：**208/208 通过**
- `VerticalFollowIsTighterThanHorizontal` 改写：原来断言"注视点垂直必须是 0"，
  现在断言"必须是正数（不能零延迟）且明显小于水平 0.1"—— 这条改的是**结论**，不是迁就实现
- 表现层 / Editor：`dotnet build` 各 0 error

### 改动清单

| 文件 | 改动 |
| --- | --- |
| `Simulation/SimConfig.cs` | `CameraLookAtDampingVertical` 0 → **0.05**，注释写明"本家的 0 建立在你没有悬浮高度的前提上" |
| `Tests/EditMode/CameraFeelTests.cs` | 同步改写断言 |

### 如果还顿：下一个该动的是它

`CameraFollowDampingVertical`（相机位置的高度，**0.02s**）。
它比视线还快 2.5 倍，两条路径的速度不匹配就还是会有一点残余。

但**别急着调**：0.02s 是本家 `FollowDampingTimeVertical`，语义是"纵向零延迟不晃"，
调到 0.04 会让跳跃（14 m/s）时的相机滞后约 0.5 米 —— 那是另一个更常见的问题。
先用这次（视线 0.05s）的效果判断，再决定要不要动它。

---

