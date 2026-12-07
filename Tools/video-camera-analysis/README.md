# 参考录像的镜头量化

把一段对战录像量成数字：**镜头多久切一次、每个连续镜头里相机每秒动多少度**。
它不认识画面内容（谁是谁、打没打中），所以它只回答一个问题：

> 这套镜头是"稳"还是"晃"，以及晃到什么量级。

用来自查：`S7` / §5.4 的相机参数（`CameraReference`、`CameraYawTurnDegreesPerSecond`、
`CameraFocusTravelScale`）跟参考录像差多少。

## 环境

本机已装完整 ffmpeg（2026-12-07）：

| 组件 | 位置 | 版本 |
| --- | --- | --- |
| `ffmpeg.exe` | `E:\Tools\ffmpeg\bin\`（已加入用户 PATH） | 9.0.2 essentials（libx264/x265/vpx/aom、231 编码器、535 滤镜） |
| `ffprobe.exe` | 同上 | 4.0.2（见下方"已知限制"） |

抽帧、转码、截图直接用 `ffmpeg`：

```powershell
ffmpeg -loglevel error -ss 32 -i "<录像>.mp4" -frames:v 1 -vf "scale=960:-1" -y frame.png
```

**已知限制**：`ffprobe` 是 4.0.2 —— 系统 PATH 上原来那个 `ffmpeg.exe`
是某个跑分工具自带的裁剪版（`--disable-encoders`，导不出图片），
`winget install BtbN.FFmpeg.GPL` 走 GitHub 在本网络下会卡死，
gyan.dev 直连只有 11KB/s（113MB 要三小时）。所以 `ffmpeg` 取自清华镜像的
`imageio-ffmpeg` 包（gyan essentials 构建，完整可用），`ffprobe` 取自 npmmirror 的
`ffprobe-static`（该包最新只到 4.0.2）。读 h264/mp4 的元数据够用；
网络好转后跑 `winget install BtbN.FFmpeg.GPL.9.0` 可以把两者升到同一版本。

## 分析仍然走 OpenCV

因为要的是**逐帧光流**，不是单帧截图 —— `cv2.VideoCapture` 直接解码，省掉落盘。

## 安装（一次性，装到项目外的临时目录或本目录皆可）

```powershell
pip install --target .\.pylibs opencv-python-headless scenedetect-headless
```

## 运行

```powershell
$env:PYTHONPATH = ".\.pylibs"
python analyze.py --video "<录像>.mp4" --out "<输出目录>" --fov 90
```

- `--fov`：水平视场角，只用于把"像素/帧"换算成"度/秒"。不知道就用 90（多数第三人称锁定的量级），
  换算结果只用于**同类录像之间比较**，不要当绝对角速度。
- 输出 `camera_motion.json`：逐帧 `tx/ty/rot/zoom` + 切镜表。切镜帧先剔除再统计
  （切一刀在光流里是几百像素的尖峰，会把均值整个带偏）。

## 读结果

| 指标 | 含义 | 参考量级（2026-12 一段 3 分钟对战录像，1904×1072@60） |
| --- | --- | --- |
| 切镜间隔 | 剪辑节奏 | **3.4 秒/镜**（60 次切镜 / 205 秒）—— 集锦式剪辑，不能当连续对战的节奏 |
| 连续镜头内平移 | 画面整体滑动 | 中位 **0.9°/s**，p95 **7–10°/s**，最猛的单镜 **40°/s** |
| 连续镜头内旋转 | 画面转 | 中位 **0.6°/s**，p95 **6°/s** |
| 缩放 | 相机推进/拉远 | 几乎为 0（**没有** FOV 推拉，速度感靠位移与特效） |

> 结论性的读法：**参考录像在连续镜头里非常稳**（每秒个位数度），
> 猛的动作靠切镜、特效与机体自己在画面里移动来表达，而不是靠相机甩。
> 对照本项目：`CameraYawTurnDegreesPerSecond = 150` 是"绕背后 1.2 秒转完"，
> 换算约 150°/s —— 比参考录像最猛的单镜还快 3 倍以上。

## 它测不出来的

- **构图**（机体占画面多大、地平线在哪儿、目标在不在画面里）：要走人工看图。
- **角色在画面内的滑移**：光流混了角色运动与背景运动。要分离得先做目标检测。
- 主观感受（晕不晕、跟手不跟手）。
