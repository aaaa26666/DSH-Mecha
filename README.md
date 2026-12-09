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

**跑测试与门禁（推荐日常用 fast 层）**

```powershell
.\run-tests.ps1                     # 纯 .NET 测试 + C1/C2/C3 静态门禁，约 2 秒
.\run-tests.ps1 -UpdateMeasure      # 纯 .NET 重算并覆盖 docs/MEASURE.md（免开 Unity）
.\run-tests.ps1 -CheckSession       # 收工一键体检（fast 测试 + 门禁 + git/备份状态）
.\run-tests.ps1 -Layer unity        # Unity Test Framework（自动预检 Temp/UnityLockfile）
.\run-tests.ps1 -Layer all          # 两层都跑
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
| `DSH/训练/保存本局回放` | Play 中保存从第 0 帧开始的训练输入与遮挡记录（.dshr） |
| `DSH/训练/复算回放并导出统计` | 在同配置训练场读取文件，校验终帧哈希后导出各机体命中、伤害和格挡 CSV |
| `DSH/帧数据/生成 CSV 模板` | 写出带表头与 3 行示例的 `moves.csv`，并自校验 |
| `DSH/帧数据/校验 CSV...` | 校验指定 CSV，失败时逐条报行号与列名 |
| `DSH/场景/生成阶段 2 灰盒测试场` | 一键生成 `Assets/Scenes/Stage2_Blockout.unity`：地面 120×120、3 个高度层、遮挡柱、方块机体（1 玩家 + **2 靶子**）、**锁定相机 + 锁定指示框**、训练 HUD、起步 `moves.csv` |
| `DSH/训练/重写 docs/MEASURE.md` | 重算标准对局的逐帧实测表并覆盖 `docs/MEASURE.md`（场景定义在 `MeasureReport`，改了手感数值就跑一次） |
| `DSH/训练/预览 docs/MEASURE.md` | 同一份内容只打到 Console，不落盘 |

CSV 规则见 `docs/PROCESS.md` §5.1：越界即失败并报行号，**不静默修正**。

**生成测试场后要人看四件事**：
1. 机体鼻尖（朝向指示块）是否朝他该朝的方向 —— 朝向算不出来，只能看（`GM-7` 同理）。
2. 按 `Tab` 能否在两个靶子之间切换，锁定框是否跟得住（`G2-8` 的人工部分）。
3. `sim_driver` 上的 `movesCsv` 是否已指向 `Assets/_Project/Data/framedata/a/moves.csv`。
4. **镜头手感**：相机是否在机体**后上方俯视**（能看到脚下的地面）、机身是否落在画面中下部，而不是平视看背；
   两机拉开 30m 后画面是否**变平**（Near → Far 构型）。另外专看一条：**侧移 BD → 松手 → 落地**，
   镜头滚转应当"顺势摆正"，不是"卡一下、然后突然开始转"。完整十二条见 项目私有标定文档（不入库） §11；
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
| 首台靶机行为 | — | `F2` 循环切换静止、射击、防御、格斗、回避。另一台靶机可用于切锁 |
| **实时帧数表** | — | `F3` 开关底部《街霸 6》风格 60F 双轨帧数表（随 `F1` 干净运行一并隐藏） |
| **干净运行开关** | — | `F1`（隐藏全部数值 HUD；手感验收必须在干净运行下判断，§5.5） |

---

## 当前进度

| 阶段 | 状态 |
| --- | --- |
| 0 玩法定义 | 未开始（文档模板待写） |
| 1 架构骨架 | 达标：分层、`G1-1` 编译期验证、`G1-6` 双层测试、git 仓库（main + LFS + SmartMerge）、GitHub Actions CI 与静态门禁扫描均已落地 |
| 2 垂直切片 | 程序侧全部收口（252/252 fast 测试全绿）：EXVS2IB 镜头手感、渲染插值去抖、空中 3D 主射与 Zunda 连射、悬停耗气防御、`G2-6` 干净运行光效与 SF6 帧数表已落地。 |
| 3 2v2 规则与 AI | 准备开跑（下一步从 `G3-1`–`G3-3` Cost/复活唯一权威与 `G0-1` 边界断言、觉醒系统 `G3-6`/`G3-10` 起步）。 |
| M 美术产线 | 进行中：`GM-1`（双骨架重定向不破形）与 `GM-3`（次级物理隔离）已有断言并通过；Hibiki 已进场景，动捕素材彻底移除，动画链路改走"原生剪辑 + 姿态门禁通过的 UniMate 动作" |

**下一步三行**（`P9` / §5.6 收工纪律）

1. **当前进度**　Hibiki 主射链路已跑通（fast 层 `299/299` 通过；Unity 层待补跑）：独立飞行弹丸 + 60°/s 诱导 + 3 发常时回弹、`air_stop` 足止滞空、BD→Step 取消与空中 Step 滞空、触地即着地。近战仍是占位（`bs`），阶段 3（`G3`）依旧待开跑。
2. **下一步顺序**　① 在 Stage2 训练场实测音击波：3 发打空 → 90F 回弹节奏、诱导是否跟得上 Step、足止悬停高度是否像本家，参见[左脚跨步待机](docs/captures/hibiki-idle/hibiki_idle_review.jpg)核对脚底接地；② 关编辑器补跑 `.\run-tests.ps1 -Layer unity`，重点看新增的 `HibikiIdleSolesStayOnTheGround` 与 `GM-2`/`GM-7`；③ 再进 `G3-1/2/3` 队池 Cost 与复活结算。
3. **验证入口**　日常改动跑 `.\run-tests.ps1`；关闭 Unity 编辑器后补跑 `.\run-tests.ps1 -Layer unity` 刷新 [docs/GATE-EVIDENCE.md](docs/GATE-EVIDENCE.md)。动画相关问题先用 `DSH/美术/8~14` 菜单出诊断数据与姿态图，别靠猜。

更细的改动清单与刻意未做项见 [docs/WORKLOG.md](docs/WORKLOG.md)。

---

## 目录补充

```
AGENTS.md             AI 协作者入口规范（分层铁律 / 常用命令 / 提交与收工清单）
.github/workflows/    GitHub Actions CI（push/PR 自动跑 fast 测试 + C1/C2/C3 门禁）
Tests/PureDotnet/     DSH.Simulation.Tests.csproj   纯 .NET 测试工程（编译 Assets 下同一批源文件）
run-tests.ps1         双层测试 / 静态门禁 / 纯 .NET 重写 MEASURE / 收工体检统一入口
docs/PROCESS.md       过程约束（门禁条文，编号即引用）
docs/GATE-EVIDENCE.md 门槛证据（只贴实测输出）
docs/WORKLOG.md       工作记录（仅留最近批次；早期记录归档于 docs/worklogs/）
docs/REFERENCES.md    数值与手感锚点索引（公开来源 + 自录实测统计；逐条标置信度，私有细节不入库）
docs/MEASURE.md       标准对局的逐帧实测表（**生成物**：MeasureReport + 菜单/CLI 重写 + 漂移守卫）
docs/captures/        录屏留档：命名/清单/回看纪律。视频不入库（.gitignore 排除），只把结论写回文档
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
