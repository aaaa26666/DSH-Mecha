# AGENTS.md — Project DSH-Mecha AI 协作速查手册

> 面向所有 AI 协作者的最小必读入口。完整门禁条文见 [docs/PROCESS.md](docs/PROCESS.md)；遇到冲突时优先级：**用户当次明确指令 > `docs/PROCESS.md` > 本文件**。

---

## 1. 项目定位与环境
- **类型**：3D 第三人称锁定 2v2 对战（EXVS Like 操作质感，机娘题材，1 人业余自用，PC 单平台）。
- **引擎**：Unity `6000.3.30f1` + URP `17.3.0` + Input System `1.20.1`（禁用旧 Input Manager）。
- **纯 .NET 测试层**：.NET SDK `10.0.x`（`LangVersion=9.0` 与 Unity 6 对齐），直接编译 `Assets` 下同一批模拟层源码。

## 2. 架构铁律（硬红线，不可妥协）
| 编号 | 规则 | 验证方式 |
| :--- | :--- | :--- |
| **C1** | `Assets/_Project/Runtime/Simulation/` 禁止引用 `UnityEngine`（`noEngineReferences = true`） | 编译期报错 + `scripts/check-gates.ps1` |
| **C2** | 模拟层只按 **60Hz 整数逻辑帧**推进，禁止 `float dt` / `deltaTime` | `scripts/check-gates.ps1` + `DeterminismTests` |
| **C3** | 模拟层数学统一经 `MechMath`，禁止 `Mathf.` 或裸 `Math.`（`MechMath.cs` 本体除外） | `scripts/check-gates.ps1` |
| **C4** | 状态由帧号纯函数推导；Animator 只做表现，不做逻辑状态机 | 代码审查 |
| **C5** | 参数集中单一数据源（`SimConfig` / `moves.csv` → 只读 `FrameDataAsset`），禁止散落魔法数字与手改 SO | `MovesCsvTests` |
| **C6/C7** | Cost 单一 6 点制（内部 6000 毫点），Cost/复活/伤害结算唯一权威 | 写入点审查 |
| **C16** | **逻辑改动与数值改动分开提交** | `.\run-tests.ps1 -CheckSession` |

## 3. 常用命令
```powershell
.\run-tests.ps1                  # 静态门禁 (C1/C2/C3/§5.7) + 纯 .NET fast 测试 (~2s)
.\run-tests.ps1 -UpdateMeasure   # 改完 SimConfig/moves.csv 后免开 Unity 重写 docs/MEASURE.md
.\run-tests.ps1 -CheckSession    # 收工一键体检（fast 测试 + 门禁 + git/C16/镜像备份状态）
.\run-tests.ps1 -Layer unity     # Unity EditMode 测试（自动预检 Temp/UnityLockfile）
.\backup.ps1                     # 同步分支 + tag + LFS 到本地异盘裸仓镜像
```

## 4. 操作纪律（P1–P10 核心）
1. **先证据再结论（P1/P6）**：改手感前跑基线、改后跑对照；代码改动必须附真实编译与测试输出。
2. **断言同步且禁放水（P3/P7）**：断言与实现同步写；绝不为让测试变绿而放宽断言、改基线或跳过用例。
3. **不擅自加依赖（P5/C13）**：公开仓库对所有人可见，引入第三方包或素材前须确认用途与许可；严禁提交 `docs/REF-*.md`、密钥、大视频（`docs/captures/*.mp4`）。
4. **明确人机边界（§7）**：AI 负责代码骨架、测试、实测脚本与文档维护；**手感数值拍板、玩法“好不好玩”、美术方向与朝向看图确认（`GM-7`）必须由人决定**。
5. **收工三件事（P9/§5.6）**：工程可编译运行 → 更新 [README.md](README.md)“下一步三行” → 按 `C16` 做一次干净的状态提交（不留半成品过夜）。

## 5. 核心文档索引（单一事实源）
- [docs/PROCESS.md](docs/PROCESS.md)：阶段门槛（`G0`–`G6`/`GM`）、全局约束（`C1`–`C16`）、未决问题（`Q31+`）、§10 单行变更索引。
- [docs/WORKLOG.md](docs/WORKLOG.md)：最近批次改动记录（结论 / 实测 / 改动清单 / 刻意未做）；早期记录归档于 `docs/worklogs/`。
- [docs/GATE-EVIDENCE.md](docs/GATE-EVIDENCE.md)：门槛实测原始证据。
- [docs/MEASURE.md](docs/MEASURE.md)：**生成物**（`MeasureReport`），勿手改，用 `.\run-tests.ps1 -UpdateMeasure` 或 Unity 菜单更新。
- [docs/REFERENCES.md](docs/REFERENCES.md)：数值锚点与置信度索引（私有来源细节不入库）。
