# 数值与手感锚点索引

这份文档**只列索引与置信度**，不记字段级/结构级的标定细节 —— 那部分留在项目私有的标定笔记里，不入库
（原作的动画结构、镜头配置字段、逻辑参数表不在公开仓库里，也给不了）。

---

## 1. 锚点从哪来

| 类别 | 来源 | 可信度口径 |
| --- | --- | --- |
| 操作规则、气槽回数、硬直时长 | **公开资料**：本家 wiki、玩家实测推特、官方手册（链接见下表） | 逐条标置信度：**实测** / **目测** / **推定** |
| 操作节奏（按键按住时长、连按间隔分布） | **自录录像统计**（本项目自己录、自己跑统计脚本） | 统计口径可复现，样本量写在文档里 |
| 曲线形态、转向率、镜头构型 | **自录实测标定**（在自家游戏里逐帧量出来的形状与比例） | 只采用**比例与形状**；绝对单位未定的项不硬套 |

**采集纪律（写死在这里）**：每条锚点必须标来源与置信度，实测 / 目测 / 推定分开写。
把推定当实测写进来，后面所有平衡结论都会建立在一个假锚点上。

---

## 2. 当前采用的锚点（数值都在 `SimConfig` 里，可一处改）

| 项 | 采用值 | 置信度 | 代码位置 |
| --- | --- | --- | --- |
| 气槽量纲 | 100 制 | 已定 | `SimConfig.MaxBoost` |
| 单次 BD 消耗 | 100 ÷ 8 / ÷7 / ÷6（按机体 Cost） | 高（实测回数折算） | `SimConfig.BaseBoostDashCost` |
| 单次 Step 消耗 | BD × 1.2 | 中高 | `SimConfig.StepCostRatio` |
| 按住 BD 至过热 | ≈4.3 s（258F） | 高 | `SimConfig.BoostHoldDrainPerSecond` |
| 长按跳跃至过热 | ≈2.5 s（150F） | 高 | `SimConfig.JumpHoldDrainPerSecond` |
| 着地硬直 | 26F / 28F / 过热 42F | 高（实测） | `SimConfig.LandingStunFrames` |
| BD 后 12F 不能 Step | 12F | 中（单一来源） | `SimConfig.BoostDashNoStepFrames` |
| BD 速度曲线 | 段内前 55/60 帧恒定上限，最后 5 帧回落到 base = 上限 × 4/6 | 形状高、绝对值未定 | `BoostDashSegmentFrames` / `BoostDashSpeedDropFrames` / `BoostDashBaseSpeedRatio` |
| BD 转向率 | 60°/帧 | 高 | `SimConfig.BoostTurnDegreesPerFrame` |
| BD 三段 | 起手 10F / 巡航循环 30–50F / 收尾 **24F** | 高（收尾段已落地为 `FighterState.DashEnd`） | `SimConfig.BoostDashEndFrames` |
| 后向 BD 惩罚 | 速度 ×0.90；消耗 ×(8/7)ᴺ 连续幂 | 中 | `BackBoostSpeedScale` / `BackBoostPenaltyStep` |
| 双击方向窗口 | 10F | 高（自录录像连按间隔峰值 9–10F） | `SimConfig.DoubleTapWindowFrames` |
| 输入缓冲窗口 | 8F | 高（对准 10F 的操作间隔） | `SimConfig.InputBufferFrames` |
| 镜头构型 | 近身 46.13° 陡俯视 → 远距 16.4° 平视；俯视/仰视对称两套 | 值高、语义部分推定 | `CameraReference` / `CameraFeel` |
| 震屏 | 十档，**刻意非单调**（最重不在最大档） | 值高 | `CameraReference.ShakeSize` 等 |

**未解项（不要拿来当锚点）**：速度绝对单位、`次转向率` 的用途、部分镜头配置字段的语义。
这些在 `SimConfig` / `CameraFeel` 里都标了 `[待填]` 或"推定"，属上机拍板项。

---

## 3. 公开资料链接（本家操作规格）

- <https://www.dragonicfighter.net/entry/2019/10/02/083306> —— 基本操作基礎仕様（BD 回数、硬直、双层计费）
- <http://gdexvs.game-cmr.com/g-versus/data/idou/> —— 移动 / 战斗知识（地面结束滑行动作、过热惩罚）
- <https://w.atwiki.jp/exvs2ob/> —— 机体性能表（机动性 = BD 回数 + 燃费）

这些是**公开 wiki**，不是原作素材；本项目只借数值与体感参照，不使用任何原作资源（见 `PROCESS.md` `C13`）。

---

## 4. 为什么细节不入库

1. **著作权**：原作的动画结构、镜头配置、逻辑参数表是原作的内容，不是本项目的资产。
2. **可维护性**：锚点进仓库就会有人当真值改；真值必须和"来源与置信度"一起看，否则会被单独摘出来当结论。
3. **可替换性**：本项目的美术与动画全是自制（`C15` 共用骨架），锚点只用来定**手感**，不复制任何资源。

需要查具体字段时，看本地私有笔记；这里只留"用了什么值、可不可信"。
