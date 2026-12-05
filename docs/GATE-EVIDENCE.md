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

## 汇总

| 项 | 值 |
| --- | --- |
| 编译错误 | 0（Unity 与 dotnet 两侧均 0） |
| EditMode 测试 | 31 / 31 通过（两层跑同一批源文件） |
| 分类 | FrameClock 9 · MovesCsv 11 · CostPool 6 · InputBuffer 5 |
| 耗时 | dotnet 约 2 s ／ Unity 约 60–180 s |
| 复现命令 | `run-tests.ps1 -Layer fast` / `run-tests.ps1 -Layer unity` |

---

## 尚未验证（不要当成已过）

| 门槛 | 为什么还没验 |
| --- | --- |
| `G1-2` 模拟层无 float dt | `FrameClock` 已就位且签名不带 dt，但要等阶段 2 状态机接入后才能整体扫一遍 |
| `G1-3` 数学走抽象层 | `MechMath` 已建，尚无业务代码可扫 |
| `G2-4` / `G2-5` 判定几何 | 判定系统还没写 |
| `GM-*` 美术产线 | 未开工 |
