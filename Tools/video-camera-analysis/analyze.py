"""镜头行为量化：镜头切分 + 全局运动（平移 / 旋转 / 缩放）。

用途：拿一段参考录像，量出"相机每秒动多少、多久切一次镜头"，
再和自己项目的构型参数对照。它只测"画面怎么动"，不认识画面里是什么。

依赖（装到任意目录，不污染系统）：
    pip install --target <dir> opencv-python-headless scenedetect-headless

用法：
    python analyze.py --video <mp4> --out <dir> [--fov 90]

输出：
    <dir>/camera_motion.json   逐帧 tx/ty/rot/zoom + 切镜表
    控制台摘要                 剔除切镜窗后的运动分位数、按镜头的运动排名
"""

import argparse
import json
import math
import os
import sys

import cv2
import numpy as np
from scenedetect import open_video, SceneManager
from scenedetect.detectors import ContentDetector

PROC_W, PROC_H = 480, 270      # 分析分辨率；太小会让光流精度不足，太大只是变慢
CUT_PAD = 0.15                 # 切镜前后各忽略多少秒（切镜帧的光流是噪声）
CUT_THRESHOLD = 27.0           # PySceneDetect ContentDetector 阈值


def detect_scenes(path):
    video = open_video(path)
    manager = SceneManager()
    manager.add_detector(ContentDetector(threshold=CUT_THRESHOLD, min_scene_len=12))
    manager.detect_scenes(video, show_progress=False)
    return [{"start": round(s[0].get_seconds(), 2), "end": round(s[1].get_seconds(), 2),
             "dur": round(s[1].get_seconds() - s[0].get_seconds(), 2)}
            for s in manager.get_scene_list()]


def motion_series(path):
    """逐帧稀疏光流 → 部分仿射矩阵 → (平移 px, 旋转 deg, 缩放 %)。"""
    cap = cv2.VideoCapture(path)
    if not cap.isOpened():
        raise SystemExit("cannot open " + path)
    fps = cap.get(cv2.CAP_PROP_FPS) or 60.0
    lk = dict(winSize=(21, 21), maxLevel=3,
              criteria=(cv2.TERM_CRITERIA_EPS | cv2.TERM_CRITERIA_COUNT, 20, 0.03))
    rows, prev, idx = [], None, 0
    while True:
        ok, frame = cap.read()
        if not ok:
            break
        gray = cv2.cvtColor(cv2.resize(frame, (PROC_W, PROC_H)), cv2.COLOR_BGR2GRAY)
        if prev is not None:
            p0 = cv2.goodFeaturesToTrack(prev, maxCorners=300, qualityLevel=0.01,
                                         minDistance=8, blockSize=7)
            if p0 is not None and len(p0) >= 8:
                p1, st, _ = cv2.calcOpticalFlowPyrLK(prev, gray, p0, None, **lk)
                good = st.reshape(-1) == 1
                a, b = p0.reshape(-1, 2)[good], p1.reshape(-1, 2)[good]
                if len(a) >= 8:
                    m, _ = cv2.estimateAffinePartial2D(a, b, method=cv2.LMEDS)
                    if m is not None:
                        scale = math.hypot(m[0, 0], m[1, 0])
                        rows.append({
                            "t": round(idx / fps, 3),
                            "tx": round(float(m[0, 2]), 2), "ty": round(float(m[1, 2]), 2),
                            "rot": round(math.degrees(math.atan2(m[1, 0], m[0, 0])), 2),
                            "zoom": round(float((scale - 1.0) * 100.0), 3),
                            "tracked": int(len(a)),
                        })
        prev = gray
        idx += 1
    cap.release()
    return rows, fps, idx


def stat(values):
    a = np.asarray(values, dtype=float)
    if a.size == 0:
        return {}
    return {"mean": round(float(a.mean()), 3), "p50": round(float(np.percentile(a, 50)), 3),
            "p95": round(float(np.percentile(a, 95)), 3), "p99": round(float(np.percentile(a, 99)), 3),
            "max": round(float(a.max()), 3)}


def report(rows, scenes, fps, fov_deg):
    cuts = {round(s["start"] + d, 2) for s in scenes[1:]
            for d in (-CUT_PAD, -CUT_PAD / 2, 0.0, CUT_PAD / 2, CUT_PAD)}
    clean = [r for r in rows if round(r["t"], 2) not in cuts]
    px_to_deg = fov_deg / PROC_W

    trans = [math.hypot(r["tx"], r["ty"]) for r in clean]
    rot = [abs(r["rot"]) for r in clean]
    print("frames %d, cuts %d (%.1fs per shot), analyzed %d" %
          (len(rows), len(scenes) - 1, sum(s["dur"] for s in scenes) / max(1, len(scenes) - 1), len(clean)))
    print("trans %s  -> %.1f / %.1f / %.1f deg/s (mean/p95/max, %.0f deg FOV)" % (
        json.dumps(stat(trans)), stat(trans)["mean"] * px_to_deg * fps,
        stat(trans)["p95"] * px_to_deg * fps, stat(trans)["max"] * px_to_deg * fps, fov_deg))
    print("rot   %s  -> %.1f / %.1f / %.1f deg/s" % (
        json.dumps(stat(rot)), stat(rot)["mean"] * fps,
        stat(rot)["p95"] * fps, stat(rot)["max"] * fps))

    per = []
    for s in scenes:
        seg = [r for r in clean if s["start"] <= r["t"] <= s["end"]]
        if len(seg) < 10:
            continue
        per.append((float(np.mean([math.hypot(r["tx"], r["ty"]) for r in seg])),
                    float(np.mean([abs(r["rot"]) for r in seg])), s["start"], s["end"]))
    print("\nbusiest shots")
    for m, rr, a, b in sorted(per, reverse=True)[:8]:
        print("  %.2f-%.2f  %.3f px/f (%.1f deg/s)  rot %.1f deg/s" %
              (a, b, m, m * px_to_deg * fps, rr * fps))
    print("\ncalmest shots")
    for m, rr, a, b in sorted(per)[:5]:
        print("  %.2f-%.2f  %.3f px/f (%.1f deg/s)" % (a, b, m, m * px_to_deg * fps))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--video", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--fov", type=float, default=90.0, help="horizontal FOV, for px->deg")
    args = ap.parse_args()

    os.makedirs(args.out, exist_ok=True)
    scenes = detect_scenes(args.video)
    rows, fps, frames = motion_series(args.video)
    report(rows, scenes, fps, args.fov)

    path = os.path.join(args.out, "camera_motion.json")
    with open(path, "w", encoding="utf-8") as f:
        json.dump({"fps": fps, "frames": frames, "scenes": scenes, "series": rows}, f)
    print("\nSAVED " + path)


if __name__ == "__main__":
    main()
