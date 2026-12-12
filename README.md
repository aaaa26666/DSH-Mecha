# Project DSH-Mecha

> 3D 第三人称锁定 2v2 机娘对战动作游戏原型（EXVS Like 操作质感 · Unity 6 · 纯 C# 确定性模拟层）

---

## 项目简介

**DSH-Mecha** 是一个面向 PC 单平台的 3D 高速锁定对战原型，围绕 **EXVS Like 机动与立回手感** 进行自底向上的工程与表现搭建，当前以 **立花响（Hibiki）** 作为首台实装测试机体。

### 核心特性

- **EXVS Like 高速机动与取消体系**
  - 各向 Boost Dash（8 向输入量化 + 空中保高悬浮）、空中蹬踏（续跳）、Step（无敌帧 + 永久切诱导 + 空中滞空）、BD→Step 直接取消、Zunda 连射与悬停耗气防御。
  - **空中自由升降**：`Jump` / `Fall` 期间摇杆按 6 m/s 巡航、36 m/s² 加速度转向；BD 继承的超速自然衰减、不可用摇杆续满，松开方向回归惯性衰减。
  - **虹 Step**：招式起手 / 突进 / 命中 / 取消窗口内双击同向即可取消成 Step（**不消耗无敌帧**），可缓冲一次派生，位移 3F 后可重新起格。
  - 完整气槽经济与着地硬直：残量 ≥ 50% 恒定 20F，低于 50% 按二次曲线递增至过热 42F，触地即进入着地并回满气槽。
- **武装与全身 Hitbox / Hurtbox 统一判定**
  - **立花响主射（音击波）**：足止滞空发射独立飞行弹丸（36 m/s、60°/s 诱导、3 发常时逐发回弹，目标 Step 或阵亡永久切诱导）。
  - **立花响主格斗（拳脚三连 N1→N2→N3）**：锁定三维高速俯冲突进、空挥不可取消惩罚、撞盾弹开硬直、命中瞬间敌我高度/朝向/贴身间距拉齐。
  - **立花响横格（侧切三连 S1→S2→S3）**：推左/右方向起手，42° 弧线绕枪侧切突进可绕开正面弹道，连段继承绕枪侧向并镜像运镜，合计 185 伤害（`s3` 强顿帧 + 强制倒地）。
  - **统一几何碰撞**：为全部模型建立覆盖 2.00m 全身的 3D 胶囊 `Hurtbox`（倒地自动压低贴地），所有近战、远程与飞行弹丸统一走 `Attack/Projectile Hitbox × Hurtbox` 连续扫掠判定，Play 中按 **`F4`** 实时显示。
- **锁定镜头与表现层**
  - Near / Far 双构型锁定相机、招式特写镜头求解、临界阻尼转身 + 重心侧倾、渲染插值去抖。
  - 严格 `C4` 零连线 Animator（骨骼动画纯作表现，不做逻辑状态机），支持立花响与异构第二骨架 `Probe`（1.92m）双骨架 Humanoid 重定向、次级物理驱动与 Blender 可复现动画脚本。
- **确定性双层架构（面向未来联机回滚）**
  - `DSH.Simulation` 强制 `noEngineReferences = true`（零 `UnityEngine` 引用），按 **60Hz 整数逻辑帧** 与统一 `MechMath` 推进，全状态可哈希对拍。
  - 纯 .NET 10 fast 测试层与 Unity EditMode 共用同一批 `Assets` 源码，约 **0.3 秒** 即可跑完 357 条确定性与玩法断言。

---

## 工程结构

| 模块 | 路径 | 职责 |
| --- | --- | --- |
| **模拟层** | `Assets/_Project/Runtime/Simulation/` | 纯 C#（禁止 `UnityEngine`）、60Hz 状态机、气槽、帧数据、Hitbox/Hurtbox 判定、弹丸与相机求解 |
| **表现层** | `Assets/_Project/Runtime/Presentation/` | 角色渲染与插值、零连线动画桥、锁定相机、弹丸/跳跃 VFX、SF6 风格帧数表与 `F4` Hitbox 可视化 |
| **输入层** | `Assets/_Project/Runtime/InputLayer/` | 基于 Unity Input System 的输入采样，通过 `IInputSource` 接口解耦表现层 |
| **编辑器与测试** | `Assets/_Project/Editor/` · `Tests/` | 场景与动画一键产线、姿态体检与出图器、纯 .NET + Unity 双层自动化测试 |
| **资产脚本** | `Tools/blender/` | 可复现的 Blender 动画生成与多视角验收脚本 |

---

## 快速开始

### 环境要求
- **Unity**：`6000.3.30f1`（URP `17.3.0` + Input System `1.20.1`，禁用旧 Input Manager）
- **.NET SDK**：`10.0.x`（用于纯 .NET fast 测试与静态门禁）

### 常用命令
```powershell
.\run-tests.ps1                 # 静态门禁 (C1/C2/C3/隐私) + 纯 .NET fast 测试 (~0.3s)
.\run-tests.ps1 -UpdateMeasure  # 重算并更新 docs/MEASURE.md（免开 Unity）
.\run-tests.ps1 -CheckSession   # 收工一键体检（测试 + 门禁 + git/C16/备份状态）
.\run-tests.ps1 -Layer unity    # Unity EditMode 测试（需先关闭 Unity 编辑器）
.\backup.ps1                    # 同步分支、标签与 LFS 对象至本地异盘镜像
```

### 训练场操作（`Stage2_Blockout.unity`）

| 动作 | 手柄 | 键盘 |
| --- | --- | --- |
| 移动 | 左摇杆 / 十字键 | `WASD` |
| 射击 / 格斗 | □ / △（X / Y） | `J` / `K` |
| 跳跃 / Boost（BD） | × / RB（A / RT） | `Space` / `L` |
| 防御 / 切锁 / 觉醒 | LB / ○ / L3+R3 | `U` / `Tab` / `Shift+Ctrl` |
| 训练辅助开关 | — | `F1` 干净运行 · `F2` 切换靶机行为 · `F3` 帧数表 · `F4` Hitbox 可视化 |

---

## 更新日志（Changelog）

### 2026-12-12 · 横格三连弧线绕枪、虹 Step 取消与空中自由升降
- **横格三连（侧切格斗）**：新增 `hibiki_s1`→`s2`→`s3` 三段横格（10/4/26、12/5/29、15/5/32，合计 185 伤害），`s3` 带 8F 强顿帧与强制倒地吹飞。帧数据新增 `rush_curve_deg` 列（0..85°，越界按列名报错），用于标记弧线绕枪突进招。
- **方向路由**：推左/右出横格、不推方向出 N 格；解析不到对应变体时回退第一条 Melee，单格斗灰盒机体不受影响。
- **弧线绕枪突进**：前中段保持新月侧切（`s1` 为 42°）绕开正面弹道，临近刹停圈（`rush_stop + 1.4m`）平滑回正切入对手怀里；前段从起手朝向逐步转入实时追踪，避免锁定过早抵消侧切。单测验证弧线可绕开正面音击波而直线 `N1` 会被命中。
- **虹 Step 取消**：招式起手 / 突进 / 命中 / 取消窗口内双击同向可取消成 Step，**不带无敌帧**，可缓冲一次派生且受 `RainbowMeleeOpenFrame = 3` 限制；输入归属当前招式，不跨招残留。
- **空中自由升降**：`Jump` / `Fall` 内摇杆按 `AirSteerSpeed = 6 m/s` 巡航、`AirSteerAcceleration = 36 m/s²` 转向；BD 继承超速先自然衰减，摇杆不能把冲量续满；松开方向仍走原惯性衰减。
- **侧向运镜**：`MoveCameraSolver` 新增 `RollDeg` 与 `SideKickPlan`，横格按绕枪方向镜像偏角；顿帧期间改用剩余顿帧推进冲击镜头；`LockOnCamera` 横格换侧滤波缩至 0.028s，取消时带走旧机位避免镜头滞留。
- **确定性与守护**：`HashContacts` 补入绕枪侧向、首推/回中帧数、虹输入与追踪切断点；新增 `HibikiSideMeleeTests` 20 组断言（方向路由、左右对称弧线、绕弹、连段继承、空挥锁定、虹取消与断裂、运镜镜像、哈希确定性）与 4 组空中升降断言。
- **测试规模**：fast 层提升至 **357 / 357 通过**。

### 2026-12-10 · 通用空中自由下落、全身 Hitbox 判定与近战拉齐
- **通用空中自由下落动作（`act_common_fall`）**：新增 Blender 自动化动画脚本 `Tools/blender/generate_common_fall.py`，基于 `chr_hibiki_work.blend` 生成 60fps 1.0s 循环的优雅戒备下落动作 `anim_common_fall.fbx`，补齐蒙皮 `_anim_carrier`、`0_TPose` 与 `FBX_SCALE_ALL` 缩放规范，修复原导入 `hipsY` 悬浮错位问题，并增加防悬浮体检与守卫测试。
- **全身 Hurtbox 与统一 Hitbox 判定**：新增纯 C# `Capsule3` 与 `HurtboxBuilder`，为全部模型建立覆盖 2.00m 全身的受击胶囊（倒地自动压低贴地）；近战、即时远程与飞行弹丸统一走 3D 胶囊相交判定，新增 Scene Gizmos 与 Play 运行时 **`F4`** 半透明 Hitbox/Hurtbox 实时可视化。
- **立花响格斗三连与空中主格修正**：实装 N1→N2→N3 拳脚三连（锁定三维俯冲突进、空挥锁定、撞盾弹开）与招式镜头求解；`AimAxisFor` 对所有 `lock_turn` 近战招式开启 3D 指向目标胸口，修复空中主格打不到地面目标；突进刹停与近战命中时自动拉齐敌我高度、正对朝向与贴身间距，并修正顿帧前切入受击第 0 帧。
- **跳跃表现补齐**：接入立花响专属跳跃动作与喷口特效。
- **测试规模**：fast 层提升至 **324 / 324 通过**。

### 2026-12-09 · 立花响主射（音击波）、常时回弹与 Step / 着地修正
- **独立飞行弹丸与常时回弹**：`proj_speed > 0` 招式改为在 `Active` 首帧生成 `ProjectileSim` 飞行弹丸，按 `proj_homing`（60°/s）限角追踪，目标 Step 或阵亡永久切诱导；新增 `reload` 常时逐发回弹并将弹药状态纳入确定性哈希。
- **立花响专属待机与主射表现**：接入 `anim_hibiki_idle` 与 `anim_hibiki_main`（地面/空中两套），新增弹丸拖尾/命中闪光 VFX 与 `HibikiIdleSolesStayOnTheGround` 接地断言。
- **Step 与着地手感修正**：支持 BD 中直接 Step 取消；Step 起手先面向锁定目标再按摇杆位移；空中 Step 全程滞空，收招切 `Fall`；触地立即进着地硬直，不再在地面拖完剩余 `DashEnd`。

### 2026-12-08 · 临界阻尼转身、动画产线治理与姿态门禁
- **BD / 走路朝向跟随**：将定速限幅改为**临界阻尼转身 + 角速度驱动侧倾（banking）**，配合 `0.5°` 收尾吸附，消除原地转盘生硬感与指数拖尾；BD 结束后保持朝向，使用武装时回正。
- **动画来源清理与姿态门禁**：彻底移除第三方动捕素材并建立 `AnimationSourceGuardTests` 守卫；修正 Root Transform 为 `lockRootHeightY + heightFromFeet` 解决 `down` 倒地不贴地问题；新增 `UniMatePoseGate` 姿态体检与 CPU 骨架投影出图器 `GmAnimationPoseShooter`。

### 2026-12-07 · 阶段 2 收尾：镜头手感校准、空中 Zunda 与帧数表
- 完成锁定相机手感校准（滚转清零、转向速度、FOV 冲击、横向滞后与着地垂直阻尼）。
- 补齐空中主射 3D 瞄准、Zunda 取消惯性继承、悬停耗气防御与《街霸 6》风格底部 60F 实时帧数表（`F3`）。

### 2026-12-06 · 锁定系统、各向 BD、气槽经济与测试场
- 实装手动锁定（仅目标阵亡时自动切锁）、Near/Far 双构型锁定相机、8 向 BD 与集中式取消表 `CancelRules`、空中蹬踏、空中 BD 保高、贴脸防重叠与防绕圈修正。
- 落地 `Stage2_Blockout` 灰盒测试场一键生成器、训练回放（`.dshr`）确定性复算、自动生成的 `docs/MEASURE.md` 实测表与双层测试体系。

### 2026-12-05 · 项目初始化与核心模拟层骨架
- 搭建 Unity 6 + URP + Input System 工程与 `asmdef` 严格分层（`DSH.Simulation` 编译期隔离 `UnityEngine`）。
- 落地 60Hz 整数帧逻辑状态机、CSV 帧数据驱动导入器、气槽基础循环、Git LFS / SmartMerge 与 `pre-commit` 自动门禁。

---

## 当前进度与下一步三行

| 阶段 | 状态 |
| --- | --- |
| 阶段 1 · 架构骨架 | 达标（分层隔离、双层测试、CI、静态门禁与备份镜像） |
| 阶段 2 · 垂直切片 | 达标（机动、锁定相机、主射弹丸、N 格与横格三连、全身 Hitbox 与帧数表） |
| 阶段 M · 美术与动画产线 | 进行中（Hibiki + 第二骨架重定向、通用自由下落/待机/主射/N 格/横格/跳跃接入） |
| 阶段 3 · 2v2 规则与 AI | 待开跑（队池 Cost 6000 毫点、复活结算、觉醒与 2v2 AI） |

**下一步三行**（`P9` / §5.6 收工纪律）

1. **当前进度**　横格三连（`s1→s2→s3`，`185` 伤害）与弧线绕枪突进已落地，推左/右出横格、不推出 N 格；虹 Step 取消、空中自由升降（`AirSteerSpeed = 6m/s`）、侧向运镜镜像均已接入（fast 层 `357/357` 通过；Unity EditMode 层待关编辑器补跑）。
2. **下一步顺序**　① 关编辑器补跑 `.\run-tests.ps1 -Layer unity`，验 `HibikiIdleSolesStayOnTheGround` 与横格动画槽位；② 在 Stage2 实测横格手感：`s1` 42° 弧线是否能绕开正面音击波、`s3` 强顿帧与倒地时机、虹 Step 取消时机（`RainbowMeleeOpenFrame = 3`）是否符合本家预期；③ 进入 `G3-1/2/3` 队池 Cost 与复活结算。
3. **验证入口**　日常改动跑 `.\run-tests.ps1`；关闭 Unity 编辑器后补跑 `.\run-tests.ps1 -Layer unity` 刷新 [docs/GATE-EVIDENCE.md](docs/GATE-EVIDENCE.md)；Play 中按 `F4` 实时检视 Hitbox/Hurtbox 胶囊。

---

## 文档导航

- [AGENTS.md](AGENTS.md) — AI 协作者速查手册与架构铁律（`C1`–`C16`）
- [docs/PROCESS.md](docs/PROCESS.md) — 阶段门槛（`G0`–`G6` / `GM`）与完整工程规范
- [docs/WORKLOG.md](docs/WORKLOG.md) — 最近批次详细改动记录与刻意未做项（早期归档见 [docs/worklogs/](docs/worklogs/)）
- [docs/GATE-EVIDENCE.md](docs/GATE-EVIDENCE.md) — 阶段门槛实测原始证据
- [docs/MEASURE.md](docs/MEASURE.md) — 标准对局逐帧实测表（由脚本自动生成）
