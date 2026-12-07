# 录屏留档（`G2-15` / §5.5）

这里放**本机**录屏。视频文件不进仓库（`.gitignore` 排除 `*.mp4` `*.mov` `*.mkv`，见 `PROCESS.md` §5.7），
**只把结论写进 [WORKLOG.md](../WORKLOG.md) 与 [GATE-EVIDENCE.md](../GATE-EVIDENCE.md)**。
所以"有没有留档"由本目录的文件 + 文档里的结论两半共同构成，缺一半都算没验。

## 命名

```
YYYYMMDD-<门槛>-<主题>[-clean][-before|-after].mp4
```

| 片段 | 取值 | 说明 |
| --- | --- | --- |
| 日期 | `20261206` | 录制当天 |
| 门槛 | `G2-6` / `G2-8` / `G2-14` … | 这段要证明哪条门 |
| 主题 | `bd-landing` / `lock-switch` / `cancel-route` | 与 `WORKLOG.md` 的标题对齐，方便互查 |
| `-clean` | 可选 | 已按 `F1` 隐藏全部数值 HUD。**`G2-2`/`G2-3`/`G2-6` 主观部分必须是带 `-clean` 的** |
| `-before` / `-after` | 可选 | 一次手感改动的对照对。`G2-15` 要求成对，且改前那条必须在改之前录 |

例：`20261206-G2-15-bd-landing-before-clean.mp4` / `20261206-G2-15-bd-landing-after-clean.mp4`

## 阶段 2 必须有的录屏

| # | 文件名关键词 | 门槛 | 至少 | 回看时要能说出 |
| --- | --- | --- | --- | --- |
| 1 | `cancel-route` | `G2-3` | 20s | 射击命中后接 BD / 接 Step 各 ≥3 次，节奏是否"接得上" |
| 2 | `dodge-shots` | `G2-2` | 20s | 连续 3 枪被 Step / BD 躲开，闪避时机是否"跟手" |
| 3 | `lock-switch` | `G2-8` | 20s | `Tab` 在两个靶子之间切，锁定框有没有卡顿、脱锁、甩飞 |
| 4 | `hit-read` | `G2-6` | 20s | 逐刀能分辨 打中 / 被挡 / 空挥 / 被打（**必须 `-clean`**） |
| 5 | `bd-landing` | `G2-15` | 20s ×2 | 落地那一下镜头有没有"顿"或"突然回正"，改前改后并排看 |
| 6 | `first-playable` | `G2-14` | 30s | 方块机体跑 / BD / Step / 挥刀命中一条完整流程 |

## 录完要做的事（3 分钟）

1. 在 `WORKLOG.md` 对应条目下加一行：`录屏：20261206-G2-15-bd-landing-{before,after}-clean.mp4`，并写下回看结论（一句话，写"还是不对"也要写清是哪一段）。
2. 如果这段录屏推翻了某个数值结论，改 [MEASURE.md](../MEASURE.md) 的生成器输入（`MeasureReport`）或 `SimConfig`，重跑 `DSH/训练/重写 docs/MEASURE.md`。
3. 该条门如果因此转绿，去 `GATE-EVIDENCE.md` 补一行实测输出 —— 只有结论、没有文件名的条目，不算留档。
