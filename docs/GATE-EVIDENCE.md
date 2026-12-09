# 门槛证据记录

每条门槛只记「怎么验的」和「原始输出」，不写评估性描述。
本文件由实测生成，不是手写结论。

---

## 环境基线

| 项 | 值 | 采集方式 |
| --- | --- | --- |
| Unity | 6000.3.30f1 (revision `2fdaaa454674`) | `ProjectSettings/ProjectVersion.txt` |
| Unity.exe | `E:\Unity\Editors\6000.3.30f1\Editor\Unity.exe` | 安装后实测启动 |
| FileVersion | 6000.3.30.3136170 | 文件属性 |
| 安装包校验 | 4,207,776,656 字节 · MD5 `1DBE3B1A29EDC96EB4433C9EEE7A9889` | 与 Unity 发布清单比对，一致 |
| 工程版本 | Unity 6000.3.30f1 | 首次打开后 Unity 回写 |
| URP | 17.3.0 | `Packages/manifest.json` |
| Input System | 1.20.1 | 同上 |
| Test Framework | 1.6.0 | 同上 |
| 许可证 | Unity Personal，授权成功 | headless 启动 exit 0 |
| 缓存重定向 | `%LOCALAPPDATA%\Unity` 与 `LocalLow\Unity` 已做目录联接至 `E:\Unity\Caches` | `Get-Item .LinkType = Junction` |

> 为什么重定向缓存：安装时 C 盘仅剩 3.2GB，而 GI Cache / 着色器缓存 / 包缓存默认都在 C 盘。

---

## G1-1 · Simulation 层不引用 UnityEngine（编译期硬失败）

**要求**：不是靠纪律，是引用即编译失败。

**做法**：`DSH.Simulation.asmdef` 设 `"noEngineReferences": true`；然后往该层写入一个探针文件：

```csharp
using UnityEngine;
namespace DSH.Simulation {
    public class __BoundaryProbe { public Vector3 v = Vector3.zero; }
}
```

**结果**：

```
Assets\_Project\Runtime\Simulation\__BoundaryProbe.cs(8,16):
error CS0246: The type or namespace name 'Vector3' could not be found
(are you missing a using directive or an assembly reference?)
unity exit=1
```

**结论**：通过。探针已删除，删除后重新编译 0 错误。

---

## G2-11 / G2-1（前置）· 逻辑帧率与渲染帧率解耦

**要求**：同一段时间，不同渲染帧率下跑出的逻辑帧数一致，且长时间不漂移。

**实测**（`Assets/_Project/Tests/EditMode/FrameClockTests.cs`，6 个用例）：

| 用例 | 断言 | 结果 |
| --- | --- | --- |
| 30fps × 10s | Tick == 600 且 DroppedTicks == 0 | 通过 |
| 60fps × 10s | Tick == 600 且 DroppedTicks == 0 | 通过 |
| 144fps × 10s | Tick == 600 且 DroppedTicks == 0 | 通过 |
| 240fps × 10s | Tick == 600 且 DroppedTicks == 0 | 通过 |
| 144fps × 60s | Tick == 3600（不累积漂移） | 通过 |
| 20fps × 5s | Tick == 300 | 通过 |

**卡顿钳制**：`Sync(2.0)` 返回 5 帧、`DroppedTicks == 115` —— 通过。

> 144 × (1/144 × 60) 在浮点里是 59.99999999999999，所以帧号换算带 `1e-9` 帧容差。
> 没有这个容差，144fps 下每秒少算一格，整套帧数据会慢 1.7%。

---

## §5.1 · 帧数据 CSV 校验规则

**实测**（`MovesCsvTests.cs`，11 个用例，全通过）：

| 规则 | 用例 | 结果 |
| --- | --- | --- |
| 合法表解析、帧数合计正确 | `ParsesValidTable`（6+10+11 = 27 帧） | 通过 |
| 相位是帧号的纯函数 | `PhaseIsPureFunctionOfFrame`（0–5 発生 / 6–15 持続 / 16–26 後摇 / 27 done） | 通过 |
| 判定只在持続帧存在 | `HitboxOnlyExistsInsideActiveFrames` | 通过 |
| `hitbox_to` 越过持続帧末帧 | `HitboxBeyondActiveIsRejected` → 报行号 2 | 通过 |
| `cancel_from` 早于持続帧结束 | `CancelBeforeActiveEndsIsRejected` | 通过 |
| 重复 id | `DuplicateIdIsRejected` | 通过 |
| 缺必需列 | `MissingRequiredColumnIsRejected` | 通过 |
| 非整数帧（8.5） | `NonIntegerFrameIsRejected` | 通过 |
| 引号内逗号 | `QuotedFieldMayContainComma` | 通过 |
| 注释行忽略 | `CommentLinesAreIgnored` | 通过 |
| 空文件 | `EmptyTextIsRejected` | 通过 |

---

## C6 / §3 阶段 3 · Cost 单一刻度与 COST OVER

**实测**（`TeamCostPoolTests.cs`，6 个用例，全通过）：

- 池总量 6000 毫点 = 6 点（单一刻度，`C6`）
- `Spend` 超出余量时只扣到 0，不出现负值
- 余量足够 → 满耐久复活
- 余量不足 → `1000 × 1000 ÷ 2500 = 400`（COST OVER 折算）
- 向上取整：`1000 × 1001 ÷ 2500 = 400.4 → 401`
- 池空 → 不能复活；余量 1 毫点 → 至少复活 1 HP

---

## G2-7 · 输入缓冲

**实测**（`InputBufferTests.cs`，5 个用例，全通过）：

- 窗口内（8 帧）可消费
- 超窗口（9 帧）过期，且缓冲被清空
- 方向一并缓冲（Step 不会退回正面）
- 同帧多次按下合并为一次补发
- 一次按下只能补发一次

---

## G1-6 · 双层测试工程

**要求**：模拟层脱离 Unity 也能跑测试（秒级反馈），引擎侧集成另有覆盖。

**做法**：

- `Tests/PureDotnet/DSH.Simulation.Tests.csproj` — 纯 .NET 工程，`Compile Include` 直接指向
  `Assets/_Project/Runtime/Simulation/**/*.cs` 与 `Assets/_Project/Tests/EditMode/**/*.cs`
  —— 编译的是**同一批源文件，不是副本**，改一处两边同时生效。
- `LangVersion` 钉在 **9.0**，与 Unity 6 对齐。否则 dotnet 能用新语法编过、Unity 却拒绝，这道门就失去意义。
- Unity 侧 `DSH.Tests.EditMode.asmdef` 保持原样跑同一批 `.cs`。

**环境**：.NET SDK 10.0.404（自包含 ZIP 解压至 `E:\dotnet\sdk10`，未装系统级，不占 C 盘）；运行时 10.0.15。

**结果**：

```
已通过! - 失败: 0，通过: 31，已跳过: 0，总计: 31，持续时间: 29 ms
- DSH.Simulation.Tests.dll (net10.0)
dotnet exit=0
```

**耗时对照**（同一批 31 个用例）：

| 层 | 墙钟（实测） |
| --- | --- |
| `dotnet test --no-build`（fast） | 2.41 s / 1.99 s / 1.76 s（三次） |
| Unity `-runTests`，Library 已预热 | **13.8 s** |
| Unity `-runTests`，冷启动或重导入后 | 约 60–180 s |

> 差距主要在 fast 层稳定在 2 秒级，而 Unity 层即使预热也要十几秒、冷启动可能两三分钟。
> 日常改动用 fast，阶段门与引擎侧集成用 unity。

**结论**：通过。日常改动用 fast 层，阶段门与引擎集成用 unity 层，入口见 `run-tests.ps1`。

---

## 基线提交可复现性（克隆验证）

**要求**：仓库里的内容足以从零重建，不依赖工作区残留物。
`.gitignore` 若漏掉必需文件（尤其 `.meta`），只有这一步能暴露。

**做法**：`git clone` 到干净目录，在克隆里分别用两层跑测试，再用 Unity 打开。

**结果**：

| 检查 | 结果 |
| --- | --- |
| 基线提交 | `de34dc3` — 115 files changed, 10315 insertions |
| 工作区 | 干净（0 处未提交） |
| 克隆后文件数 | 115（与提交一致，无缺失） |
| 克隆内 `dotnet test`（fast 层） | **31 / 31 通过**，32 ms |
| 克隆内 Unity 打开 | exit 0，Library 正常生成 1839 MB |
| 编译错误 `error CS` | **0** |
| 资产/引用问题（Missing Prefab / Could not load asset / 无 meta） | **0** |
| 克隆内 Unity EditMode 测试 | **31 / 31 通过** |

**结论**：通过。基线提交可独立重建，`P9`（三个月后仅凭仓库接上）在这一层成立。

---

## 备份可恢复性（镜像仓验证）

**背景**：本机**没有远程仓**，所以备份走另一块物理盘的裸仓镜像。
工程在 E 盘（磁盘 2），镜像在磁盘 0——一块盘挂掉不会两个都没。

| 检查 | 结果 |
| --- | --- |
| 镜像位置 | `G:\DS项目汇总\_backup\DSH-Mecha.git`（裸仓，磁盘 0） |
| 远程名 | `backup`（`remote.pushDefault = backup`） |
| 裸仓 HEAD | 已指向 `refs/heads/main`（默认的 master 已修正） |
| push 分支 / 标签 | OK |
| push LFS 对象 | OK，1 个对象上传 |
| HEAD 一致性 | 本地 == 镜像 `main`（`backup.ps1` 每次校验） |
| 从镜像克隆 | 115 文件，与提交一致 |
| 克隆内 fast 层测试 | **31 / 31 通过**，31 ms |
| 克隆内 LFS 对象 | 已恢复（`URP.png` 可读） |

**结论**：通过。

> ⚠️ **边界**：这套方案只防**硬盘故障与仓库损坏**，不防整机丢失 / 被盗 / 火灾。
> 要防那些必须有一份异地副本（私有仓或外部硬盘）。目前没有——这是已知残留风险。

---

## 阶段 2 · 增量 1 · 逻辑状态机 + 帧数据驱动 + 气槽

**范围**：`FighterState` / `FighterSim` / `MoveRuntime` / `MoveSet` / `BoostTank` / `SimConfig` / `SimWorld` / `ReplayBuffer` / `WorldAxes` + 表现层接线（`SimulationDriver` / `FighterView` / `CameraFollow` / `TrainingHud`）+ 场景生成器。
**未含**：判定框（`G2-4`/`G2-5`）、锁定（`G2-8`）、靶子 AI、录屏证据（`G2-2`/`G2-3`/`G2-6`/`G2-15`）。

**实测（两层跑同一批源文件）**

```
已通过! - 失败: 0，通过: 91，已跳过: 0，总计: 91，持续时间: 75 ms
- DSH.Simulation.Tests.dll (net10.0)
dotnet exit=0
```

```
=== Unity EditMode tests (unity) ===
total=72 passed=72 failed=0 result=Passed
PASS in 18.0s
```

`error CS` 计数：**0**（`run-tests.ps1` 的编译错误检查段无输出）。

**分类（91）**

| 用例组 | 数量 | 覆盖的门槛 |
| --- | --- | --- |
| FrameClock | 9 | `G2-11` 逻辑/渲染帧率解耦 |
| MovesCsv | 11 | §5.1 CSV 校验规则 |
| TeamCostPool | 6 | `C6` 单一刻度 + COST OVER |
| InputBuffer | 5 | `G2-7` 缓冲窗口三条边界 |
| BoostTank | 8 | `S5.2`/`S6` 气槽锚点（÷6 ÷7 ÷8、×1.2、258F/150F 过热、落地全满、硬直曲线 26/28/42） |
| MoveRuntime | 6 | `C4` 相位纯函数、判定只在持続帧、取消窗口 |
| FighterSim | 31 | 状态机、BD/Step/Jump/Land、两条取消路线（`G2-3` 客观部分）、缓冲补发与着地硬直期冻结、hitstop 冻结、BD 离地/持续喷射/12F 硬直 |
| Determinism | 4 | `G2-1`（逻辑层逐位一致）与 `G2-16`（回放复现）的基础 |
| WorldAxes | 4 | 逻辑平面 → Unity 朝向换算（`GM-7` 的数值侧） |
| InputEdgeQuantizer | 7 | 按住 ≠ 每帧按下（输入边沿语义） |

**逐条门槛归属**

| 门槛 | 本增量做到了什么 | 还差什么 |
| --- | --- | --- |
| `G2-1` | 同一逻辑帧序列两次跑，逐帧状态哈希与位置逐位相同 | 跨 30/60/144/240fps 的整链验证要叠表现层驱动 + 录屏 |
| `G2-3` | 两条取消路线（後摇 BD 取消 / 後摇 Step 取消）由断言锁定 | 主观节奏判断要在干净运行下做 |
| `G2-7` | 硬直中按下不丢、结束即补发、超窗口过期，三条各有断言 | 无 |
| `G2-11` | 仍由 FrameClock 原有的 6 项覆盖 | 无 |
| `G2-16` | 录制→重放，末帧哈希逐位一致 | 命中数/伤害导出（判定系统未接）、回放落盘 |
| `C2` | 模拟层扫描：`dt` / `deltaTime` 仅出现在注释，无参数、无字段 | 无 |
| `C3` | 新增代码无 `Mathf.`、无裸 `Math.`；每秒→每帧统一走 `MechMath.PerFrame` | 无 |
| `G1-1` | 未被破坏：新增 11 个模拟层文件全部无 `UnityEngine` 引用，编译期仍是硬墙 | 无 |

**发现的问题（未擅自改规格）**

`MovesCsvTool.TemplateRows` 的 `br` 行：`startup 8 / active 1 / recovery 11` → 总长 20，但 `cancel_from = 22`。
按 §5.1 现有硬规则这不报错（规则没约束 `cancel_from ≤ 总长`），但语义上取消窗口永远打不开。
场景生成器写出的起步 CSV 用的是语义自洽的一份（`br: 8/3/12, cancel_from 11`；`bs: 10/4/18, cancel_from 14`）。
是否给 §5.1 补一条"`cancel_from` 不得超过三段总长"的校验，需人工拍板。

---

## 阶段 2 · 增量 2 · 锁定系统 + 锁定相机（`S7` / `G2-8` / §5.4）

**范围**：`TargetLock` / `LockContext` / `LockGeometry`（AABB 线段求交 + 遮挡接口）/ `Vec3` / `LockCameraSolver`（模拟层，纯 C#）；
`FighterSim` 增加瞄准轴与击坠标志、`lock_turn` 生效；`SimWorld.EnableLockOn` 接线；
表现层 `LockOnCamera` / `LockIndicator` / `PhysicsOcclusionProbe`、`SimulationDriver` 锁定接线、`FighterView` 多机体、`TrainingHud` 锁定行；场景生成器改为 1 玩家 + 2 靶子。
**未含**：判定框（`G2-4`/`G2-5`）、靶子 AI、`G2-8` 的人工验收与录屏（`G2-15`）。

**实测（fast 层）**

```
已通过! - 失败: 0，通过: 124，已跳过: 0，总计: 124，持续时间: 84 ms
- DSH.Simulation.Tests.dll (net10.0)
dotnet exit=0
```

**Unity 层（编译验证）**

`run-tests.ps1 -Layer unity` 因**工程锁**（编辑器正打开 `Stage2_Blockout`）无法启动：
Unity 在读工程后立刻 `Application will terminate with return code 1`，日志无 `error CS` 段。

改用 Roslyn 手工编译 `Runtime/` + `Editor/` 全部 31 个源文件（引用 Unity 模块化程序集 + `Unity.InputSystem.dll`，`-nostdlib+` + `netstandard 2.1`、`-langversion:9.0`）：

```
csc Runtime+Editor ... exit=0    （0 error，0 warning）
```

> 这一步只证明**类型与语法**能过 Unity 侧同一套 API；Unity Test Framework 的 124 项复测仍要等编辑器关闭（同增量 1 的 86 项）。

**分类（新增 33 项，总数 124）**

| 用例组 | 数量 | 覆盖的门槛 |
| --- | --- | --- |
| `TargetLock` | 17 | `G2-8` 断言部分：强制锁定 / 两目标循环切换 / 切回延迟 / 方向型切换 / 死亡自动切换 / 遮挡丢失与宽限 / 局部遮挡不丢 / 朝向收敛 / `lock_turn` 起手追尾 / 移动坐标系相对瞄准轴 / 锁定参与后的逐帧哈希一致 |
| `LockGeometry` | 8 | §5.4 遮挡几何：穿柱判遮挡、擦边不判、从顶上飞过不判、端点/零长线段在盒内、无盒体/空探针不判 |
| `LockCameraSolver` | 8 | §5.4 相机三规则：最小 2.5m 硬钳、近拉远/远拉近且单调、机位在远离目标侧、注视点在两人胸口之间、单帧位移上限、重叠时解仍确定 |

**逐条门槛归属**

| 门槛 | 本增量做到了什么 | 还差什么 |
| --- | --- | --- |
| `G2-8` | 强制锁定、2 目标循环切换无空锁、切回延迟、方向型切换、目标死亡立即切、完全遮挡超宽限才切、局部遮挡不切 —— 全部由断言锁定 | **"无卡顿 / 平滑"必须上机 + 录屏**；相机碰撞回退只能肉眼看 |
| `S7` | 结构定案：权重 = 夹角 + 距离（`LockAngleWeight` / `LockDistanceWeight`）、丢失 = 遮挡宽限、切回延迟 = 帧数 | **权重数值仍 `[待填]`**，要上机调 |
| §5.4 相机 | 距离维护 / 最小 2.5m / 单帧位移上限三项由解算断言锁定 | SmoothDamp 与物理回退的实际观感要在引擎里看 |
| `lock_turn` | 从「读入不生效」变为生效：起手瞬间把机体对向锁定目标 | 手感是否"追尾过头"要上机 |
| `C1` | 锁定规则全在模拟层；遮挡只经 `ILockOcclusionProbe` 接口注入，物理射线是**可选实现**（灰盒默认走纯数学 AABB） | 无 |
| `G2-1` | 锁定状态（目标下标 / 冷却 / 遮挡计数 / 切换次数 / 瞄准轴）进哈希，两世界逐帧对拍一致 | 无 |

**发现的问题（未擅自改规格）**

1. **§5.4 的"完全遮挡"其实是"射线命中即判丢失"**。按条文实现，柱子擦到射线一点点也算丢失；
   几何意义上的"完全遮挡"要更严（比如射线管体 / 目标屏幕面积）。已按条文实现并写成断言，
   若上机觉得切得太勤，改 `LockOcclusionGraceFrames` 或改判定为管体求交 —— 属规格改动，待拍板。
2. **锁定时是否允许背对目标**。当前 `LockHoldsFacing = true`：锁定期间机体始终朝目标，
   摇杆相对瞄准轴（推"后"= 朝远离对手的方向退）。本家的"背对射击 / 背对 BD"是否能由此表达，
   要上机确认；一条参数能切回"朝向随移动转"。
3. **切换权重全是初值**。`LockAngleWeight 0.6 / LockDistanceWeight 0.4 / LockMaxDistance 150m`
   都没经过手感验证，S7 仍是 `[待填]`。

---

## 汇总


| 项 | 值 |
| --- | --- |
| 编译错误 | 0（dotnet 层 0；Unity 层批处理日志 `error CS` 计数 0） |
| EditMode 测试 | **239 / 239 通过**（fast 层，含机体互斥 7 条）；Unity 层最近一次批处理 **234 / 234**，互斥用例加入后**待复测**（编辑器持有 `Temp/UnityLockfile`） |
| 分类 | FrameClock 9 · MovesCsv 11 · CostPool 6 · InputBuffer 7 · BoostTank 10 · MoveRuntime 6 · FighterSim 37 · Determinism 4 · WorldAxes 4 · InputEdgeQuantizer 7 · TargetLock 19 · LockGeometry 8 · LockCameraSolver 15 · CameraFeel 38 · BoostDash 31 · CombatSweep 17 · MeasureReport 4 · **BodySeparation 7** · TrainingDevice 1 |
| 耗时 | fast 层 134 ms（墙钟约 2 s）／ Unity 层测试本体 0.57 s（Library 预热后；批处理整轮另含启动与资源导入） |
| 复现命令 | `run-tests.ps1 -Layer fast` / `run-tests.ps1 -Layer unity` |

> 两轮上机修复（输入边沿语义错误、S5.2 回气与长按升空）共新增 14 项断言：
> `InputEdgeQuantizer` 7 + `FighterSim` 回归与气槽 7。Unity 层 86 项复测要等编辑器关闭（工程锁）。
> 增量 2 再增 33 项（`TargetLock` 17 / `LockGeometry` 8 / `LockCameraSolver` 8），Unity 层 124 项同样待解锁复测。
> **以上两处"待解锁复测"已在 2026-12-06 收口复测中清掉**（见文末，两层全量 234 / 232 全绿）。

---

## 尚未验证（不要当成已过）

| 门槛 | 为什么还没验 |
| --- | --- |
| `G1-2` 模拟层无 float dt | **已过（阶段 2 收口扫描）**：`Simulation/` 全目录搜 `deltaTime\|\bdt\b` → 4 处，**全在注释里**，无参数、无字段 |
| `G1-3` 数学走抽象层 | **已过（阶段 2 收口扫描）**：`Mathf.` **0 处**；裸 `Math.` 只剩 `MechMath.cs` 本体（新增 `Floor(double)` 就是为消掉 `FrameClock` 的例外） |
| `G2-2` 回避射击 ≥3 次 | 客观部分已由断言覆盖（`ThreeIncomingShotsAreEvadedByActualSteps`：靶机 3 枪、`ConsecutiveDodges == 3`、命中 0）；**干净运行录屏未做** |
| `G2-3` 主观节奏 | 客观连段计数已可由断言支撑（`ThreeHitsCanBeCancelledOnEachRoute` ×2），主观部分要上机 |
| `G2-4` / `G2-5` 判定几何 | **判定系统已落地**（`CombatSweep` 扫掠 + `SimWorld.ResolveContacts`），17 项断言过（前/侧/后/贴脸/超距矩阵、高速穿越不穿模、格挡、hitstop 期间不累伤）；剩下的是上机看手感 |
| `G2-6` 干净运行自评 | 干净运行开关已实现（F1），尚未实机录屏 |
| `G2-8` 锁定切换 | **断言部分已过**（2 目标循环无空锁 / 死亡自动切 / 遮挡不脱锁）；"无卡顿 + 平滑"要上机录屏，权重数值仍 `[待填]` |
| `G2-9` 气槽次数对照 S6 | 次数与硬直曲线已由断言锁定，且 [MEASURE.md](MEASURE.md) 现在是**生成物**（`MeasureReport` + 漂移守卫）；最终手感数值仍 `[待填]` |
| `G2-12` 手柄全操作 | **Unity 侧已过**（`TrainingDeviceTests`：虚拟手柄 7 个核心动作 + 键鼠兜底，本轮批处理执行通过）；实体手柄对照 `S3` 仍待人 |
| `G2-13` CSV → SO 导入器 | **已过**（`CsvImportUpdatesAssetAndRejectsInvalidHitbox` 在 Unity 批处理下执行：改 CSV → 资产跟着变；`hitbox_to` 越界 → 报 `moves.csv: …行 2…hitbox_to`，资产保持旧值） |
| `G2-14` 首个可玩里程碑 | 场景生成器已就位，未实机跑通、无录屏 |
| `G2-15` 改前改后录屏 | 目录与命名/清单已建立（[captures/README.md](captures/README.md)）；**6 段录屏本身待录** |
| `GM-*` 美术产线 | **部分已过（2026-12-08）**：`GM-1` 由 `Gm1HumanoidRetargetTests` 三条断言覆盖（双骨架 Avatar / 14 项剪辑 + C4 零转移 / 重定向不破形），Unity 层全绿；`GM-3` 由 `Gm3SecondaryPhysicsIsolationTests` 覆盖（7 条次级骨链 + 零 PhysX/Rigidbody/Cloth）。`GM-2`/`GM-4`/`GM-5`/`GM-6`/`GM-7` 仍未验 |

## 2026-12-06 · G2 训练场复核

| 验收项 | 本次证据 | 待验部分 |
| --- | --- | --- |
| G2-1、G2-11 | 30/60/144/240 fps 各驱动 5 秒，每次推进均与参考对局哈希一致，均为 300 个逻辑帧 | 真机渲染节奏 |
| G2-2、G2-3 | 连续回避 3 枪，靶机命中 0 次。射击命中接 BD、接 Step 各连续成功 3 次 | 关 HUD 后的跟手感和取消节奏 |
| G2-4、G2-5、G2-7 | 前、侧、后、贴脸、超距矩阵和高速穿越扫掠用例通过，缓冲边界回归通过 | — |
| G2-6、G2-8、G2-14、G2-15 | 场景提供五种靶机行为、干净运行和双靶切锁 | 画面辨识、镜头平滑、首个可玩里程碑与至少 20 秒录像 |
| G2-9 | 各 Cost 起手次数及着地硬直见 [MEASURE.md](MEASURE.md) | 最终手感签收 |
| G2-10、G2-13 | 纯逻辑 228 通过、0 失败、0 跳过，报告 `Logs/G2-fast.xml`。按 Unity 工程参数编译五个程序集成功 | 批处理启动退出 1，无 XML；CSV → SO 的编辑器集成用例待执行 |
| G2-12 | 手柄和键盘可同时连接；已编译虚拟设备覆盖用例 | Unity 执行与实体手柄验收 |
| G2-16 | 训练场默认记录。含遮挡的双机体输入序列写入文件格式，读取两次均复现终帧哈希与 CSV。改变初始位置触发校验失败 | 编辑器菜单操作待实测 |

常规 VSTest 入口在此环境等待 testhost 连接超时。本次纯逻辑报告由 NUnit 在进程内直接执行同一测试程序集生成。Unity 批处理单列；`run-tests.ps1` 现在会对超时、空报告或未全数通过的报告返回失败。

---

## 2026-12-06 · 阶段 2 收口复测（两层全量 + 实测表生成器）

**触发**：上一轮 Unity 批处理因**工程锁**（编辑器开着 `Stage2_Blockout`）退出 1、无 XML，
`G2-10` / `G2-12` / `G2-13` 因此停在"断言写了但没在引擎里执行过"。本轮关掉编辑器重跑，
并补上 `docs/MEASURE.md` 一直缺的**生成器**。

**实测（fast 层）**

```
已通过! - 失败: 0，通过: 232，已跳过: 0，总计: 232，持续时间: 134 ms
- DSH.Simulation.Tests.dll (net10.0)
```

**实测（Unity EditMode 批处理，`run-tests.ps1 -Layer unity`）**

```
Unity Passed, passed=234, failed=0.          ← 加入 MeasureReport 之后（本轮第一次）
Logs/EditMode-b55ded66442a4641a899f39176bf83b1/results.xml
Unity Passed, passed=234, failed=0.          ← Math 归口到 MechMath 之后的复核
Logs/EditMode-83ee8a3d51874e56ad56f9a608523c0d/results.xml
<test-run testcasecount="234" result="Passed" total="234" passed="234" failed="0"
          skipped="0" duration="0.5704" start-time="2026-12-06 15:06:41Z" end-time="2026-12-06 15:06:42Z">
```

日志 `error CS` 计数：**0**。

**按 fixture 的分布（从 results.xml 直接取，不是手数）**

| fixture | 用例 | fixture | 用例 |
| --- | ---: | --- | ---: |
| CameraFeelTests | 38 | MovesCsvTests | 11 |
| FighterSimTests | 37 | BoostTankTests | 10 |
| BoostDashTests | 31 | FrameClockTests | 9 |
| TargetLockTests | 19 | LockGeometryTests | 8 |
| CombatSweepTests | 17 | InputBufferTests | 7 |
| LockCameraSolverTests | 15 | InputEdgeQuantizerTests | 7 |
| MoveRuntimeTests | 6 | TeamCostPoolTests | 6 |
| DeterminismTests | 4 | WorldAxesTests | 4 |
| **MeasureReportTests（新）** | 4 | TrainingDeviceTests | 1 |

**本轮清掉的三条待验**

| 门槛 | 之前卡在哪 | 现在 |
| --- | --- | --- |
| `G2-10` | Unity 批处理退出 1、无 XML，全量报告只有 fast 层 | Unity 层 **234 / 234** 通过，报告与日志都在 |
| `G2-13` | 导入器写了，编辑器集成用例只编译未执行 | `CsvImportUpdatesAssetAndRejectsInvalidHitbox` 执行通过：改 CSV → SO 跟着变；`hitbox_to` 越界报行号且资产保持旧值 |
| `G2-12` | 虚拟设备覆盖用例只编译未执行 | `TrainingDeviceTests` 在 Unity 下执行通过（7 个核心动作 + 键鼠兜底）。**实体手柄仍待人** |

**新增：`docs/MEASURE.md` 变成生成物**

那张逐帧表之前是探针一次性跑出来的，仓库里没有生成器 —— "脚本生成的逐帧实测输出"这条交付物
只有产物、没有脚本。本轮补三件：

1. `Simulation/MeasureReport.cs`（纯 C#）：定义标准对局（双方 Cost 2000 / 间距 10m / 靶机每 90F 一枪 / 250 帧），
   输出「状态变化时的快照表 + 各 Cost 起手次数表 + 落地硬直句」。放模拟层是因为**编辑器菜单与 fast 层测试都要调它** ——
   放 `Editor/` fast 层看不见，放测试编辑器调不到。
2. `Editor/MeasureReportTool.cs`：菜单 `DSH/训练/重写 docs/MEASURE.md`、`DSH/训练/预览 docs/MEASURE.md`。
3. `Tests/EditMode/MeasureReportTests.cs`（4 项）：生成器输出必须**逐字**等于仓库里的 `docs/MEASURE.md`（漂移守卫）；
   另三条独立复核场景本身（命中帧 8 / 98 / 188、三次命中 180 伤害、气槽表 8 个格、硬直句与曲线同源）。

> 漂移守卫的意义：改了 `SimConfig` / 帧数据 / 靶机节奏，这条会红。红不是"改坏了"，
> 是"该重算实测输出"—— 这正是 `G2-15`「每个手感数值改动都留下改前/改后实测输出」的自动提醒。
> 失败时生成结果落到 `Logs/MEASURE.generated.md`，比对后覆盖即可。

**阶段门自评扫描（§5.9「分层」那一格）**

| 检查 | 搜索（`Assets/_Project/Runtime/Simulation`） | 结果 |
| --- | --- | --- |
| `G1-1` 不引用引擎 | `using UnityEngine\|UnityEngine\.` | 1 命中，是 `Vec2.cs` 的注释；**代码 0 处** |
| `G1-2` 无浮点 dt | `deltaTime\|\bdt\b` | 4 命中，**全在注释**（`CameraFeel` / `FighterSim` / `MechMath` ×2） |
| `G1-3` 数学走抽象层 | `Mathf\.\|[^a-zA-Z_.]Math\.` | `Mathf.` **0**；裸 `Math.` 9 命中，**全部在 `MechMath.cs` 本体** |

> 第三行原本不是 0：`FrameClock` 的纳秒累加器有两处直接调 `Math.Floor`（整数取整，不属于几何数学）。
> 处理方式不是"记成例外"，而是给 `MechMath` 补 `Floor(double)` 再改调它 —— 例外一登记，下次就没人记得为什么留着。
> 这样 `C3` 从"约定"变成"一条搜索就能验"的硬结论。改完 fast 层 232 / Unity 234 仍全绿。

**仍未验证（未变）**：`G2-2` / `G2-3` / `G2-6` / `G2-8` / `G2-14` 的主观与录屏部分、`G2-12` 的实体手柄、
`G2-15` 的 6 段录屏、`G2-9` 与 `S7` 的最终数值 —— 都要人上机，程序侧没有可再推进的部分。

---

## 2026-12-06 · 缺陷修复实测：贴脸重叠 → 机体自转（`C12` 改前/改后）

**现象**：玩家机体贴近敌方时两者重叠，然后两台机体一直旋转。

**归因**（两个独立缺陷）：① 模拟层没有机体间间距，两个方块能站在同一个点上；
② 锁定瞄准轴取 `Atan2(目标 − 自己)`，重合时方向只剩浮点残差、每帧在 `0` 与 `π` 之间翻，
`FaceTowardsLock` 每帧朝反方向转。

**改前**（同一场景：120 帧，玩家一路推向对手；用例 `BodySeparationTests`）

```
[body] 推进 120 帧的最坏间距=7.15e-07 m        ← 完全重合
[body] 120 帧累计转角 玩家=46.551 rad          ← ≈ 7.4 圈（靶机侧同一条门，改前数值未单独记录）
```

**改后**

```
[body] 推进 120 帧的最坏间距=1.2 m（最小间距 1.2，修复前 7.15e-07）
[body] 120 帧累计转角 玩家=0 rad 靶机=0 rad（修复前 46.551）
已通过! - 失败: 0，通过: 239，已跳过: 0，总计: 239，持续时间: 142 ms
```

**七条用例**（关系断言，不锁数值）：重叠必须被推开 / 推进去不许穿透 / 贴上去不许转 /
顶人不许把守方推着走 / 不同层不许互推 / 推挤不许产生速度 / 退化时瞄准轴收敛后保持。

**Unity 层**：本轮批处理启动时工程被编辑器实例占用（`Temp/UnityLockfile`），
日志停在 licensing 段、`Application will terminate with return code 1`、无 `error CS` ——
**环境锁，不是测试失败**。编辑器关闭后 `run-tests.ps1 -Layer unity` 补跑即可（预期 241 条）。

---

## 2026-12-06 · 缺陷修复实测：贴脸 BD 绕敌机公转（`C12` 改前/改后）

**现象**：贴脸 BD 本该贴着敌方飞过去，实际绕着敌机快速转圈。

**轨迹实测**（贴脸 1.2m，按住 Boost 推前 60 帧；临时诊断用例逐帧打印）

```
改前
[bd] t=0   d=1.083 dash=0.0    pos=(0.117, 0)
[bd] t=12  d=1.092 dash=120.0  pos=(1.182, -0.888)
[bd] t=24  d=1.093 dash=-14.6  pos=(0.041, -0.103)
[bd] t=48  d=1.093 dash=-14.7  pos=(-0.026, -0.193)
[bd] 最坏间距=0.267   绕敌累计角=22.065 rad

只关掉互斥、不冻结方向基准（用于归因）
[bd] 最坏间距=0.004   绕敌累计角=51.386 rad      ← 主因是方向基准，不是推挤

改后
[bd] t=0   d=0.833 dash=0.0    pos=(0.367, 0)
[bd] t=12  d=3.567 dash=0.0    pos=(4.767, 0)
[bd] t=59  d=20.556 dash=0.0   pos=(21.756, 0)
[bd] 最坏间距=0.1     绕敌累计角=3.142 rad      ← = π：从正前穿到正后，翻一次
```

**归因**：① 推挤预算 `0.25m/帧` 追不上 BD 的 `0.367m/帧`，深度嵌入；
② **BD 方向基准取的是实时瞄准轴** —— 每帧飞 0.367m 把目标方向转过 ~30°，`_dashFacing` 打满 60°/帧
去追一个自己撑起来的目标，形成正反馈环（主因，关掉互斥后反而更糟即为证据）。

**修法**：高速位移（`BoostDash`/`Step`/`DashEnd`）不吃互斥；推挤预算按本帧接近速度放宽；
新增 `_dashReferenceAxis` 在起手时冻结方向基准；起手分支里"正在喷"时沿用旧轴且只在扣费成功后才落定。

```
已通过! - 失败: 0，通过: 242，已跳过: 0，总计: 242，持续时间: 146 ms
```

新增 3 条：`PointBlankBoostDashFliesPastInsteadOfOrbiting` /
`DashIntoTheEnemyIsSeparatedAgainOnceItEnds` / `RepeatedBoostPressesDoNotRefreezeTheDashAxis`。

---

## 2026-12-06 · 行为变更实测：锁定不再接管静止时的机身朝向（`C12` / §5.4）

**现象**：落地时视角被强行锁到当前锁定的敌人身上。

**归因**：sim 侧落地那一帧不改朝向；来源是**落地之后** `TickGroundedFree` 顶部无条件
`FaceTowardsLock()`（"没输入也要收"），机身以 30°/帧 拧回对手；而锁定相机的机构型依赖
`playerFacing`（`LockCameraSolver.Solve(playerFoot, playerFacing, targetFoot, cfg)`），
机身一转，整块画面跟着甩过去。

**改法**：转向收进"有方向输入"分支；静止 / `Land` / `DashEnd` 保持当前朝向；出招仍由 `lock_turn` 瞬转。
AI 靶机改用新增的 `FighterSim.AimAtLock()`（`SimulationDriver` 每帧调用），否则会背对玩家开枪。

```
已通过! - 失败: 0，通过: 244，已跳过: 0，总计: 244，持续时间: 153 ms
```

| 断言 | 改前 | 改后 |
| --- | --- | --- |
| 静止 40 帧后的 `Facing` | 收到 0（面对目标） | **保持 π**（不动） |
| 有方向输入 40 帧后 | —— | 收到 ≈0（30°/帧，不是瞬转） |
| 侧移 BD → 落地 → 静置 70 帧 | 被拧回目标 | **保持落地朝向** |
| 靶机闪避判定（`ThreeIncomingShots…`） | 3 次（依赖靶机自动转身） | 3 次（靠 `AimAtLock` 显式瞄准） |

> 这是**需求变更**，不是回归：原设计写的是"静止也面对对手，否则像锁定没生效"。
> 现在优先手感（不被系统强行拽视角），PROCESS §5.4 已加「锁定与机身朝向」一行，v4.3 记录。
