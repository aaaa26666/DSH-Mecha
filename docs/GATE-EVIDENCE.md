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
| 编译错误 | 0（dotnet 层 0；Unity 侧用 Roslyn 手工编 Runtime+Editor 31 文件 = 0 error） |
| EditMode 测试 | **124 / 124 通过**（fast 层实测；Unity 层待编辑器关闭后复测） |
| 分类 | FrameClock 9 · MovesCsv 11 · CostPool 6 · InputBuffer 5 · BoostTank 8 · MoveRuntime 6 · FighterSim 31 · Determinism 4 · WorldAxes 4 · InputEdgeQuantizer 7 · **TargetLock 17 · LockGeometry 8 · LockCameraSolver 8** |
| 耗时 | fast 层 84 ms（墙钟约 2 s）／ Unity 层上一轮实测 18.0 s（72 项时） |
| 复现命令 | `run-tests.ps1 -Layer fast` / `run-tests.ps1 -Layer unity` |

> 两轮上机修复（输入边沿语义错误、S5.2 回气与长按升空）共新增 14 项断言：
> `InputEdgeQuantizer` 7 + `FighterSim` 回归与气槽 7。Unity 层 86 项复测要等编辑器关闭（工程锁）。
> 增量 2 再增 33 项（`TargetLock` 17 / `LockGeometry` 8 / `LockCameraSolver` 8），Unity 层 124 项同样待解锁复测。

---

## 尚未验证（不要当成已过）

| 门槛 | 为什么还没验 |
| --- | --- |
| `G1-2` 模拟层无 float dt | 已扫：`dt`/`deltaTime` 只在注释里，无参数无字段。整体门仍要等收到阶段 2 再扫一次 |
| `G1-3` 数学走抽象层 | 新增模拟层代码已按要求走 `MechMath`；全仓裸 `float` 运算的最终审计仍在阶段门做 |
| `G2-2` 回避射击 ≥3 次 | 需要靶子会射击（AI 未开工）+ 干净运行录屏 |
| `G2-3` 主观节奏 | 客观连段计数已可由断言支撑，主观部分要上机 |
| `G2-4` / `G2-5` 判定几何 | 判定系统还没写 |
| `G2-6` 干净运行自评 | 干净运行开关已实现（F1），尚未实机录屏 |
| `G2-8` 锁定切换 | **断言部分已过**（2 目标循环无空锁 / 死亡自动切 / 遮挡宽限）；"无卡顿 + 平滑"要上机录屏，权重数值仍 `[待填]` |
| `G2-9` 气槽次数对照 S6 | 锚点关系已断言，最终数值仍 `[待填]` |
| `G2-12` 手柄全操作 | 占位绑定已接线，未实机对照 S3 |
| `G2-13` CSV → SO 导入器 | 目前是 CSV → `MoveSet`（运行期直读）；SO 只读产物未做 |
| `G2-14` 首个可玩里程碑 | 场景生成器已就位，未实机跑通、无录屏 |
| `G2-15` 改前改后录屏 | `docs/captures/` 尚未建立 |
| `GM-*` 美术产线 | 未开工 |
