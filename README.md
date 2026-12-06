# Project DSH-Mecha

3D 第三人称锁定 2v2 对战（EXVS Like 操作质感，机娘题材）。
流程约束见 [docs/PROCESS.md](docs/PROCESS.md)，门槛证据见 [docs/GATE-EVIDENCE.md](docs/GATE-EVIDENCE.md)。

---

## 环境

| 项 | 值 |
| --- | --- |
| Unity | 6000.3.30f1 |
| 引擎路径 | `E:\Unity\Editors\6000.3.30f1\Editor\Unity.exe` |
| 工程路径 | `E:\Unity\Projects\DSH-Mecha` |
| 渲染管线 | URP 17.3.0 |
| 输入 | Input System 1.20.1（禁止旧 Input Manager） |
| 测试 | Test Framework 1.6.0 |
| 缓存 | `%LOCALAPPDATA%\Unity` → `E:\Unity\Caches\LocalAppDataUnity`（目录联接） |

---

## 分层（不许破）

```
Assets/_Project/
  Runtime/
    Simulation/     DSH.Simulation      noEngineReferences = true   ← 纯 C#，禁止引用 UnityEngine
    Presentation/   DSH.Presentation    引用 Simulation，可用引擎
    InputLayer/     DSH.InputLayer      引用 Simulation + Unity.InputSystem
  Editor/           DSH.Editor          仅编辑器，引用 Simulation
  Tests/EditMode/   DSH.Tests.EditMode  引用 Simulation + TestRunner
```

**输入的接法**：`DSH.Simulation.IInputSource` 是接口，`InputSampler` 实现它，
表现层用 `GetComponent<IInputSource>()` 拿 —— 所以 `DSH.Presentation` 不需要引用 `DSH.InputLayer`。

**`DSH.Simulation` 为什么必须纯 C#**

- 逻辑与表现分离（`C1`）：物理、动画、VFX、相机都不参与命中判定
- 整数帧时间（`C2`）：模拟层不接受 `float dt`
- 未来接联机回滚时不用重写（`adr/0001`）

**验证方式**：往 Simulation 层写 `using UnityEngine;` 会得到
`error CS0246: The type or namespace name 'Vector3' could not be found`。
这不是纪律，是编译期硬失败。证据见 `docs/GATE-EVIDENCE.md` 的 G1-1。

---

## 常用命令

**跑测试（推荐日常用 fast 层）**

```powershell
.\run-tests.ps1            # 纯 .NET，约 2 秒
.\run-tests.ps1 -Layer unity   # Unity Test Framework，约 1–3 分钟
.\run-tests.ps1 -Layer all     # 两层都跑
```

两层编译的是 `Assets` 下**同一批源文件**，不是副本。语言版本钉 C# 9 与 Unity 6 对齐，
所以 dotnet 能过、Unity 过不了的语法问题会在 fast 层立刻暴露。

**只编译检查（Unity）**

```powershell
& "E:\Unity\Editors\6000.3.30f1\Editor\Unity.exe" `
  -batchmode -quit -nographics `
  -projectPath "E:\Unity\Projects\DSH-Mecha" `
  -logFile "E:\Unity\compile.log"
```

**查找编译错误**

```powershell
Select-String -Path "E:\Unity\compile.log" -Pattern "error CS"
```

**dotnet SDK 位置**：`E:\dotnet\sdk10\dotnet.exe`（自包含 ZIP 解压，未装系统级，已加入用户 PATH）

---

## 编辑器内菜单

| 菜单 | 作用 |
| --- | --- |
| `DSH/帧数据/生成 CSV 模板` | 写出带表头与 3 行示例的 `moves.csv`，并自校验 |
| `DSH/帧数据/校验 CSV...` | 校验指定 CSV，失败时逐条报行号与列名 |
| `DSH/场景/生成阶段 2 灰盒测试场` | 一键生成 `Assets/Scenes/Stage2_Blockout.unity`：地面 120×120、3 个高度层、遮挡柱、方块机体（1 玩家 + **2 靶子**）、**锁定相机 + 锁定指示框**、训练 HUD、起步 `moves.csv` |

CSV 规则见 `docs/PROCESS.md` §5.1：越界即失败并报行号，**不静默修正**。

**生成测试场后要人看四件事**：
1. 机体鼻尖（朝向指示块）是否朝他该朝的方向 —— 朝向算不出来，只能看（`GM-7` 同理）。
2. 按 `Tab` 能否在两个靶子之间切换，锁定框是否跟得住（`G2-8` 的人工部分）。
3. `sim_driver` 上的 `movesCsv` 是否已指向 `Assets/_Project/Data/framedata/a/moves.csv`。
4. **镜头手感**：相机是否在机体**后上方俯视**（能看到脚下的地面）、机身是否落在画面中下部，而不是平视看背；
   两机拉开 30m 后画面是否**变平**（Near → Far 构型）。完整十二条见 项目私有标定文档（不入库） §11；
   滚转角的正负与俯视/仰视的侧移方向**只能看图定**。

**操作（占位绑定，最终以 `S3` 为准；`Q31` 待定跳跃键）**

| 动作 | 手柄 | 键鼠兜底 |
| --- | --- | --- |
| 射击 | □ / X | `J` |
| 格斗 | △ / Y | `K` |
| 跳跃 | × / A | `Space` |
| Boost（BD） | RB / RT | `L`（**各向**：推摇杆决定飞行方向；锁定时也照摇杆飞，不被拉回目标） |
| 防御 | LB / LT | `U` |
| 锁定切换 | ○ / B | `Tab` |
| 觉醒 | L3+R3 | `Shift+Ctrl` |
| 移动 | 左摇杆 / 十字键 | `WASD` |
| **干净运行开关** | — | `F1`（隐藏全部数值 HUD；手感验收必须在干净运行下判断，§5.5） |

---

## 当前进度

| 阶段 | 状态 |
| --- | --- |
| 0 玩法定义 | 未开始（文档模板待写） |
| 1 架构骨架 | 基本达标：分层、`G1-1` 编译期验证、`G1-6` 双层测试、git 仓库（main + LFS + SmartMerge）均已完成；待 CI |
| 2 垂直切片 | **进行中**：模拟层核心已落地（状态机 15 态 / 帧数据驱动 / 气槽经济 / 输入缓冲补发 / 回放缓冲 / 确定性哈希）+ **锁定与锁定相机**（`S7` 结构 / `G2-8` 断言部分）+ **镜头手感按本家六套机位重做**（Near/Far × 正常/仰视/俯视、分轴阻尼、分档滚转、十档震屏，见 项目私有标定文档（不入库））+ **各向 BD 与取消表**（9 方向组 / 位移方向与朝向解耦 / `dash_end` 24F 收尾段 / 后向双惩罚 / 12 条取消规则单一数据源，见 项目私有标定文档（不入库））+ 表现层接线 + 灰盒场景生成器（1 玩家 + 2 靶子）；测试 **182 项全绿**（fast 95 ms；Unity 层待解锁复测） |
| M 美术产线 | 未开始 |

**下一步三行**（`P9` / §5.6 收工纪律）

1. **当前在做什么**：BD 已改成**各向 BD**（位移方向跟摇杆、机体朝向跟锁定，两者不再合并）+ **`dash_end` 24F 收尾段** + **14 条取消规则集中成一张表**（BD→射击 35%、BD→格斗 50%、Step→BD 立刻）。**下一步是上机验 BD 手感**（项目私有标定文档 §7 五条），确认后再开判定框系统（`G2-4`/`G2-5`）。
2. **卡在哪**：观感结论**全部待上机**（BD 取消窗口的三个百分比、收尾段 24F 的滑行感、后向惩罚轻重、镜头十二条）。其余老账：`S7` 权重数值 `[待填]`、`Q32` 遮挡严格度、`Q33` 锁定期是否背对目标。
3. **下一步第一件事**：跑 `DSH/场景/生成阶段 2 灰盒测试场` → **按 `F1` 关 HUD** → 先用手柄把三件事各做十遍：**侧移 BD**（推左/右喷，看是不是往侧边飞而不是朝目标冲）、**BD 起手接射击**（喷一下立刻按射击，看在哪个时间点开始接得上）、**BD 松手后的滑行**（看 24F 收尾段是"顺"还是"飘"）。

更细的改动清单与刻意未做项见 [docs/WORKLOG.md](docs/WORKLOG.md)。

---

## 目录补充

```
Tests/PureDotnet/     DSH.Simulation.Tests.csproj   纯 .NET 测试工程（编译 Assets 下同一批源文件）
run-tests.ps1         两层测试统一入口
docs/PROCESS.md       过程约束（门禁条文，编号即引用）
docs/GATE-EVIDENCE.md 门槛证据（只贴实测输出）
docs/WORKLOG.md       工作记录（每批改动的清单 / 回归 / 刻意未做项）
docs/REFERENCES.md    数值与手感锚点索引（公开来源 + 自录实测统计；逐条标置信度，私有细节不入库）
```

---

## 版本控制

**已初始化并已建公开仓**：`main` 分支、git-lfs 3.7.1、SmartMerge 驱动已配。
远程 `origin` = **<https://github.com/aaaa26666/DSH-Mecha>**（public，2026-12-06 建）。

已就位的规则：

- `.gitignore` 排除 `Library/` `Temp/` `obj/` `Logs/` `UserSettings/`、Unity 在根目录自动生成的
  `*.csproj` / `*.slnx`，以及 `Tests/PureDotnet/bin|obj`。
  ⚠️ 手写的 `Tests/PureDotnet/DSH.Simulation.Tests.csproj` **是纳入版本控制的**，别误删。
- `.gitattributes`：Unity YAML（`.unity` `.prefab` `.asset` `.anim` `.mat` `.controller`）
  走 `unityyamlmerge`，避免场景被整份覆盖；贴图/模型/音频/视频/压缩包走 **LFS**。
- `core.autocrlf=false` + `core.eol=lf`（仓库内局部设置），避免 Windows 上整仓 CRLF 反复变动。
- **仓库是公开的**：第三方素材入库前必须先核许可（`C13`）；不提交密钥、账号、`.env`。

**SmartMerge 驱动**（已配；换机器或重装 Unity 后要重配一次）：

```powershell
git config merge.unityyamlmerge.name "Unity SmartMerge"
git config merge.unityyamlmerge.driver '"E:/Unity/Editors/6000.3.30f1/Editor/Data/Tools/UnityYAMLMerge.exe" merge -p %O %A %B %A'
```

**推送**

```powershell
git push              # 推 origin（GitHub 公开仓）。remote.pushDefault = origin
```

**本地镜像（防盘故障的第二份）**

工程在 E 盘（磁盘 2），镜像在 G 盘（磁盘 0）——一块盘挂掉不会两个都没。

```powershell
.\backup.ps1          # 推分支 + 标签 + LFS 对象到 backup，并校验本地与镜像 HEAD 一致
```

镜像位置：`G:\DS项目汇总\_backup\DSH-Mecha.git`　远程名：`backup`（脚本里**显式** `git push backup --all`，所以不受 `pushDefault` 影响）

> 备份缺口的变化：以前"只防盘故障、不防整机丢失"。现在 GitHub 上有公开副本，
> 整机丢失也能从远端恢复 —— 代价是**代码与文档对所有人可见**。

**提交前钩子（替代 CI 的第一道关）**

已启用 `core.hooksPath = .githooks`，提交前自动跑 fast 层（约 2 秒）：

```
[pre-commit] fast tests ...
[pre-commit] PASS
```

测试红了就提交不上去。绕过：`git commit --no-verify`（不建议）。

**阶段门打 tag**：`gate-G1`、`gate-G2`、`gate-GM`……

---

## 别做的事

- 不要在 `DSH.Simulation` 里 `using UnityEngine` —— 编译不过，这是设计
- 不要用 Animator 状态机做逻辑（`C4`）
- 不要在模拟层传 `float dt`（`C2`）
- 不要把 Cost 写成两套刻度（`C6`）
- 不要为了让测试变绿改断言或跳过用例（`P7`）
