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

CSV 规则见 `docs/PROCESS.md` §5.1：越界即失败并报行号，**不静默修正**。

---

## 当前进度

| 阶段 | 状态 |
| --- | --- |
| 0 玩法定义 | 未开始（文档模板待写） |
| 1 架构骨架 | 基本达标：分层、`G1-1` 编译期验证、`G1-6` 双层测试、git 仓库（main + LFS + SmartMerge）均已完成；待 CI |
| 2 垂直切片 | 未开始 |
| M 美术产线 | 未开始 |

**下一步**：写逻辑状态机与帧数据驱动器（阶段 2 核心），随后接入判定系统。

---

## 目录补充

```
Tests/PureDotnet/     DSH.Simulation.Tests.csproj   纯 .NET 测试工程（编译 Assets 下同一批源文件）
run-tests.ps1         两层测试统一入口
```

---

## 版本控制

**已初始化**（`main` 分支、git-lfs 3.7.1、SmartMerge 驱动已配）。**尚未产生首个提交。**

已就位的规则：

- `.gitignore` 排除 `Library/` `Temp/` `obj/` `Logs/` `UserSettings/`、Unity 在根目录自动生成的
  `*.csproj` / `*.slnx`，以及 `Tests/PureDotnet/bin|obj`。
  ⚠️ 手写的 `Tests/PureDotnet/DSH.Simulation.Tests.csproj` **是纳入版本控制的**，别误删。
- `.gitattributes`：Unity YAML（`.unity` `.prefab` `.asset` `.anim` `.mat` `.controller`）
  走 `unityyamlmerge`，避免场景被整份覆盖；贴图/模型/音频/视频/压缩包走 **LFS**。
- `core.autocrlf=false` + `core.eol=lf`（仓库内局部设置），避免 Windows 上整仓 CRLF 反复变动。

**SmartMerge 驱动**（已配；换机器或重装 Unity 后要重配一次）：

```powershell
git config merge.unityyamlmerge.name "Unity SmartMerge"
git config merge.unityyamlmerge.driver '"E:/Unity/Editors/6000.3.30f1/Editor/Data/Tools/UnityYAMLMerge.exe" merge -p %O %A %B %A'
```

**备份（无远程仓时的方案）**

没有远程仓，所以备份走**另一块物理盘的裸仓镜像**：
工程在 E 盘（磁盘 2），镜像在 G 盘（磁盘 0）——一块盘挂掉不会两个都没。

```powershell
.\backup.ps1          # 推分支 + 标签 + LFS 对象，并校验本地与镜像 HEAD 一致
```

镜像位置：`G:\DS项目汇总\_backup\DSH-Mecha.git`　远程名：`backup`（`remote.pushDefault = backup`，所以裸 `git push` 也走它）

> ⚠️ **诚实说明**：这只防硬盘故障和仓库损坏，**不防整机丢失/被盗/火灾**。
> 要防那些需要一份异地副本（私有仓或外部硬盘）。目前没有。

**提交前钩子（替代 CI 的第一道关）**

已启用 `core.hooksPath = .githooks`，提交前自动跑 fast 层（约 2 秒）：

```
[pre-commit] fast tests ...
[pre-commit] PASS
```

测试红了就提交不上去。绕过：`git commit --no-verify`（不建议）。

**接真正的远程仓（将来有了再做）**

```powershell
git remote add origin <远程地址>
git config remote.pushDefault origin
git push -u origin main
git lfs push --all origin
```

**阶段门打 tag**：`gate-G1`、`gate-G2`、`gate-GM`……

---

## 别做的事

- 不要在 `DSH.Simulation` 里 `using UnityEngine` —— 编译不过，这是设计
- 不要用 Animator 状态机做逻辑（`C4`）
- 不要在模拟层传 `float dt`（`C2`）
- 不要把 Cost 写成两套刻度（`C6`）
- 不要为了让测试变绿改断言或跳过用例（`P7`）
