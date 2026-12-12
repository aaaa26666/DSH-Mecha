"""
生成立花响横格踢技三连动画 `anim_hibiki_side_melee.fbx`。

包含剪辑（60fps，严格对齐 Assets/_Project/Data/framedata/hibiki/moves.csv）：
  - `act_hibiki_s1` / `act_hibiki_s1_l`（40F，10/4/26）：旋身低扫（压沉支撑腿重心 + 翻胯送髋水平横鞭扫堂踢）
  - `act_hibiki_s2` / `act_hibiki_s2_l`（46F，12/5/29）：腾空二连踢（借势跃起前导点踢 → 空中拧腰翻胯 → 高位侧倾重横鞭踢）
  - `act_hibiki_s3` / `act_hibiki_s3_l`（52F，15/5/32）：360° 旋风脚（深蹲蓄势 → Hips 单点驱动 360° 腾空大旋风横扫轰飞 → 落地武斗收势）

规范对齐：
  - 注意 PoseBone 局部旋转是相对父骨的增量旋转：全身 360° 旋转仅写在 `Hips` 一处，子骨只写相对协调扭转（≤15°/节），杜绝腰腹拧麻花。
  - 左右双侧剪辑通过矢状面反射矩阵 `M = diag(-1, 1, 1)` 共轭变换 `M @ R_world @ M` 严格几何镜像生成。
  - 携带 `0_TPose` 与蒙皮 `_anim_carrier` 锚点网格，`FBX_SCALE_ALL` 导出。

用法：
  blender --background --python Tools/blender/generate_hibiki_side_melee.py
"""

import math
import os
import bpy
import mathutils

PROJECT_ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
HIBIKI_BLEND = os.path.join(PROJECT_ROOT, "Assets", "_Project", "Art", "Characters", "Hibiki", "chr_hibiki_work.blend")
HIBIKI_FBX = os.path.join(PROJECT_ROOT, "Assets", "_Project", "Art", "Characters", "Hibiki", "chr_hibiki.fbx")
OUT_FBX = os.path.join(PROJECT_ROOT, "Assets", "_Project", "Art", "Animations", "Hibiki", "anim_hibiki_side_melee.fbx")
PREVIEW_DIR = os.path.join(PROJECT_ROOT, "docs", "captures", "anim-poses", "hibiki-side-melee")

FPS = 60
START_FRAME = 1

MIRROR_MAT = mathutils.Matrix((
    (-1.0, 0.0, 0.0),
    (0.0,  1.0, 0.0),
    (0.0,  0.0, 1.0),
))


def clamp01(t):
    return 0.0 if t < 0.0 else (1.0 if t > 1.0 else t)


def ease_in_out(t):
    t = clamp01(t)
    return t * t * (3.0 - 2.0 * t)


def ease_out_cubic(t):
    t = clamp01(t)
    u = 1.0 - t
    return 1.0 - u * u * u


def lerp(a, b, t):
    return a + (b - a) * t


def eval_keyframes(frame_idx, keys):
    if frame_idx <= keys[0][0]:
        return keys[0][1]
    for i in range(len(keys) - 1):
        f0, v0, _ = keys[i]
        f1, v1, ease_fn = keys[i + 1]
        if frame_idx <= f1:
            span = max(1e-5, float(f1 - f0))
            raw_t = (frame_idx - f0) / span
            t = ease_fn(raw_t) if ease_fn is not None else clamp01(raw_t)
            return lerp(v0, v1, t)
    return keys[-1][1]


def mirror_bone_name(name):
    if name.startswith("Left"):
        return "Right" + name[4:]
    if name.startswith("Right"):
        return "Left" + name[5:]
    for prefix_l, prefix_r in (("Cape_L_", "Cape_R_"), ("Hair_L_", "Hair_R_"), ("Skirt_L_", "Skirt_R_")):
        if name.startswith(prefix_l):
            return prefix_r + name[len(prefix_l):]
        if name.startswith(prefix_r):
            return prefix_l + name[len(prefix_r):]
    if name.endswith("_L"):
        return name[:-2] + "_R"
    if name.endswith("_R"):
        return name[:-2] + "_L"
    return name


def set_bone_rel_world_rot(arm_obj, bone_name, rx=0.0, ry=0.0, rz=0.0, mirror=False):
    """
    以角色 T-Pose 世界方向 (-Y 前, +X 左, +Z 上) 描述该骨骼**相对于父骨**的增量旋转，
    并转换到骨骼自身局部四元数。Euler 顺序 'XYZ' => R = Rz * Ry * Rx。
    """
    target_name = mirror_bone_name(bone_name) if mirror else bone_name
    pbone = arm_obj.pose.bones.get(target_name)
    if pbone is None:
        return

    r_world = mathutils.Euler(
        (math.radians(rx), math.radians(ry), math.radians(rz)),
        'XYZ'
    ).to_matrix()

    if mirror:
        r_world = MIRROR_MAT @ r_world @ MIRROR_MAT

    bone_rest_world_3 = (arm_obj.matrix_world @ pbone.bone.matrix_local).to_3x3().normalized()
    r_local = bone_rest_world_3.inverted() @ r_world @ bone_rest_world_3
    pbone.rotation_mode = 'QUATERNION'
    pbone.rotation_quaternion = r_local.to_quaternion()


def set_hips_world_offset(arm_obj, dx=0.0, dy=0.0, dz=0.0, mirror=False):
    pbone = arm_obj.pose.bones.get("Hips")
    if pbone is None:
        return
    if mirror:
        dx = -dx
    world_vec = mathutils.Vector((dx, dy, dz))
    bone_rest_world_3 = (arm_obj.matrix_world @ pbone.bone.matrix_local).to_3x3().normalized()
    pbone.location = bone_rest_world_3.inverted() @ world_vec


def apply_martial_arms(arm_obj, guard_tight=1.0, counter_swing=0.0, mirror=False):
    """
    紧凑武道格斗抱架 + 鞭腿反扭矩曲肘后摆（彻底消除水平 T-Pose 平举）：
      - 左臂（前护架）：大臂下沉贴肋 (ry=+64°)、前收 (rz=-44°)，前臂深屈肘 (rz=-106°) 护住下颌。
      - 右臂（平衡臂）：蓄力期同样高护胸前；踢击爆发期 (counter_swing=1) 向右后下方曲肘有力甩切平衡扭矩。
    """
    # 左臂：紧凑护颌抱架
    set_bone_rel_world_rot(arm_obj, "LeftShoulder", rx=0.0, ry=6.0, rz=-10.0 * guard_tight, mirror=mirror)
    set_bone_rel_world_rot(
        arm_obj, "LeftArm",
        rx=24.0,
        ry=64.0 - 8.0 * counter_swing,
        rz=-44.0 - 10.0 * counter_swing,
        mirror=mirror,
    )
    set_bone_rel_world_rot(
        arm_obj, "LeftForeArm",
        rx=16.0,
        ry=-18.0,
        rz=-104.0 * guard_tight,
        mirror=mirror,
    )
    set_bone_rel_world_rot(arm_obj, "LeftHand", rx=-10.0, ry=-8.0, rz=12.0, mirror=mirror)

    # 右臂：从紧凑前抱架 (counter_swing=0) 切换到右后下方曲肘反甩 (counter_swing=1)
    r_arm_ry = lerp(-64.0, -52.0, counter_swing)   # 始终保持大臂下沉 52°~64°，绝不水平 T-Pose！
    r_arm_rz = lerp(42.0, -46.0, counter_swing)    # +42° 前抱胸 -> -46° 向右后方甩切
    r_fore_rz = lerp(102.0, 58.0, counter_swing)   # 保持 58°~102° 自然曲肘发力感，不僵硬直伸
    set_bone_rel_world_rot(arm_obj, "RightShoulder", rx=0.0, ry=-6.0, rz=10.0 * (1.0 - counter_swing), mirror=mirror)
    set_bone_rel_world_rot(arm_obj, "RightArm", rx=20.0, ry=r_arm_ry, rz=r_arm_rz, mirror=mirror)
    set_bone_rel_world_rot(arm_obj, "RightForeArm", rx=14.0, ry=16.0, rz=r_fore_rz, mirror=mirror)
    set_bone_rel_world_rot(arm_obj, "RightHand", rx=-8.0, ry=8.0, rz=-10.0, mirror=mirror)


def apply_cape_and_skirt(arm_obj, lift_deg, spin_rate, r_leg_lift, l_leg_lift, phase_rad, mirror=False):
    for side, sign in (("L", 1.0), ("R", -1.0)):
        for idx in range(1, 6):
            bname = f"Cape_{side}_0{idx}"
            lag = phase_rad - 0.35 * idx
            # 注意披风是级联链，每节只给小角度增量（5°~9°），5 节累加即为自然舒展弧线
            seg_lift = (lift_deg / 4.5) + 1.2 * math.sin(lag)
            seg_flare = sign * (-2.2) - spin_rate * 2.8
            set_bone_rel_world_rot(arm_obj, bname, rx=seg_lift, ry=seg_flare, rz=spin_rate * 2.0, mirror=mirror)

    # 裙甲随抬腿自动上掀防穿模
    set_bone_rel_world_rot(arm_obj, "Skirt_R_01", rx=-15.0 * r_leg_lift, ry=-32.0 * r_leg_lift, rz=0.0, mirror=mirror)
    set_bone_rel_world_rot(arm_obj, "Skirt_R_02", rx=-8.0 * r_leg_lift, ry=-12.0 * r_leg_lift, rz=0.0, mirror=mirror)
    set_bone_rel_world_rot(arm_obj, "Skirt_L_01", rx=-15.0 * l_leg_lift, ry=32.0 * l_leg_lift, rz=0.0, mirror=mirror)
    set_bone_rel_world_rot(arm_obj, "Skirt_L_02", rx=-8.0 * l_leg_lift, ry=12.0 * l_leg_lift, rz=0.0, mirror=mirror)


def eval_s1_low_sweep(arm_obj, f, mirror=False):
    """
    act_hibiki_s1（40F，Startup=10, Active=4 [10..13], Recovery=26）：旋身低扫
      - 真正翻胯扫堂鞭腿：支撑左腿深蹲压沉重心，骨盆大幅左旋 (+74°) + 侧翻胯 (+34°)，
        右大腿轴向内翻使膝盖/脚背朝向左侧横扫面，上半身反向侧后倾拉出凌厉武术对角线。
    """
    hips_dz = eval_keyframes(f, [
        (0,  -0.04, None),
        (7,  -0.20, ease_in_out),
        (10, -0.22, ease_out_cubic),
        (13, -0.20, ease_in_out),
        (26, -0.08, ease_in_out),
        (40, -0.02, ease_in_out),
    ])
    hips_dy = eval_keyframes(f, [
        (0,   0.00, None),
        (7,   0.06, ease_in_out),
        (11, -0.10, ease_out_cubic),
        (26, -0.03, ease_in_out),
        (40,  0.00, ease_in_out),
    ])
    set_hips_world_offset(arm_obj, dx=0.0, dy=hips_dy, dz=hips_dz, mirror=mirror)

    # 骨盆：右拧蓄势 (-38°) -> 猛烈左旋送髋 (+74°) + 翻胯侧倾 (+34°)
    hips_yaw = eval_keyframes(f, [
        (0,  -12.0, None),
        (7,  -40.0, ease_in_out),
        (10,  72.0, ease_out_cubic),
        (13,  80.0, ease_out_cubic),
        (23,  34.0, ease_in_out),
        (40,  -8.0, ease_in_out),
    ])
    hips_roll = eval_keyframes(f, [
        (0,   0.0, None),
        (7, -10.0, ease_in_out),
        (10, 34.0, ease_out_cubic),
        (13, 36.0, ease_in_out),
        (24, 10.0, ease_in_out),
        (40,  0.0, ease_in_out),
    ])
    hips_pitch = eval_keyframes(f, [
        (0,   4.0, None),
        (7,  14.0, ease_in_out),
        (10, -14.0, ease_out_cubic),
        (13, -16.0, ease_in_out),
        (25,   4.0, ease_in_out),
        (40,   3.0, ease_in_out),
    ])
    set_bone_rel_world_rot(arm_obj, "Hips", rx=hips_pitch, ry=hips_roll, rz=hips_yaw, mirror=mirror)

    # 脊柱与胸腔：相对骨盆做协调反向回拧（每节 ≤ 12°），让胸肩与视线锁向目标且腰腹平滑不塌陷
    counter_yaw = eval_keyframes(f, [(0, 4.0, None), (7, 12.0, ease_in_out), (10, -14.0, ease_out_cubic), (13, -16.0, ease_in_out), (25, -8.0, ease_in_out), (40, 3.0, ease_in_out)])
    spine_lean = eval_keyframes(f, [(0, 4.0, None), (7, 8.0, ease_in_out), (10, -6.0, ease_out_cubic), (14, -6.0, ease_in_out), (40, 3.0, ease_in_out)])
    set_bone_rel_world_rot(arm_obj, "Spine",  rx=spine_lean, ry=4.0 if 9 <= f <= 16 else 0.0, rz=counter_yaw * 0.7, mirror=mirror)
    set_bone_rel_world_rot(arm_obj, "Spine1", rx=spine_lean, ry=3.0 if 9 <= f <= 16 else 0.0, rz=counter_yaw * 0.9, mirror=mirror)
    set_bone_rel_world_rot(arm_obj, "Chest",  rx=spine_lean * 0.8, ry=0.0, rz=counter_yaw * 1.1, mirror=mirror)
    set_bone_rel_world_rot(arm_obj, "Neck",   rx=6.0, ry=-hips_roll * 0.25, rz=counter_yaw * 0.8, mirror=mirror)
    set_bone_rel_world_rot(arm_obj, "Head",   rx=6.0, ry=-hips_roll * 0.25, rz=counter_yaw * 0.9, mirror=mirror)

    # 左支撑腿：明显深屈膝扎根压低重心，并抵消 Hips 左旋与翻胯保持脚掌稳抓地面
    l_hip_rx = eval_keyframes(f, [(0, -18.0, None), (7, -44.0, ease_in_out), (11, -48.0, ease_out_cubic), (24, -30.0, ease_in_out), (40, -14.0, ease_in_out)])
    l_hip_ry = eval_keyframes(f, [(0, -8.0, None), (7, -12.0, ease_in_out), (11, -34.0, ease_out_cubic), (24, -16.0, ease_in_out), (40, -8.0, ease_in_out)])
    l_knee_rx = eval_keyframes(f, [(0, 28.0, None), (7, 68.0, ease_in_out), (11, 72.0, ease_out_cubic), (24, 46.0, ease_in_out), (40, 22.0, ease_in_out)])
    set_bone_rel_world_rot(arm_obj, "LeftUpLeg", rx=l_hip_rx, ry=l_hip_ry, rz=-16.0, mirror=mirror)
    set_bone_rel_world_rot(arm_obj, "LeftLeg", rx=l_knee_rx, ry=0.0, rz=0.0, mirror=mirror)
    set_bone_rel_world_rot(arm_obj, "LeftFoot", rx=-16.0, ry=8.0, rz=0.0, mirror=mirror)

    # 右扫堂鞭腿：配合已左旋 +74° 和侧翻 +34° 的骨盆，大腿绕 X 抬起 + 绕 Y/Z 翻胯使膝盖与脚背水平横切！
    r_hip_rx = eval_keyframes(f, [
        (0, -12.0, None),
        (7, -54.0, ease_in_out),
        (10, -43.0, ease_out_cubic),
        (13, -39.0, ease_in_out),
        (24, -32.0, ease_in_out),
        (40, -10.0, ease_in_out),
    ])
    r_hip_ry = eval_keyframes(f, [
        (0,   8.0, None),
        (7,  28.0, ease_in_out),
        (10, 18.0, ease_out_cubic),
        (13,  8.0, ease_in_out),
        (24, 12.0, ease_in_out),
        (40,  8.0, ease_in_out),
    ])
    # 关键：翻胯内旋 +58° 让大腿正面/膝盖转向横扫水平面，而非朝天正踢！
    r_hip_rz = eval_keyframes(f, [
        (0,   0.0, None),
        (7, -18.0, ease_in_out),
        (10, -56.0, ease_out_cubic),
        (13, -62.0, ease_in_out),
        (24, -18.0, ease_in_out),
        (40,  0.0, ease_in_out),
    ])
    r_knee_rx = eval_keyframes(f, [
        (0,  20.0, None),
        (7,  94.0, ease_in_out),
        (10, 10.0, ease_out_cubic),
        (13,  8.0, ease_in_out),
        (23, 58.0, ease_in_out),
        (40, 18.0, ease_in_out),
    ])
    set_bone_rel_world_rot(arm_obj, "RightUpLeg", rx=r_hip_rx, ry=r_hip_ry, rz=r_hip_rz, mirror=mirror)
    set_bone_rel_world_rot(arm_obj, "RightLeg", rx=r_knee_rx, ry=0.0, rz=0.0, mirror=mirror)
    set_bone_rel_world_rot(arm_obj, "RightFoot", rx=36.0 if 9 <= f <= 18 else 8.0, ry=0.0, rz=0.0, mirror=mirror)

    swing_w = eval_keyframes(f, [(0, 0.0, None), (7, 0.0, ease_in_out), (10, 1.0, ease_out_cubic), (15, 0.9, ease_in_out), (32, 0.15, ease_in_out), (40, 0.0, ease_in_out)])
    apply_martial_arms(arm_obj, guard_tight=1.0, counter_swing=swing_w, mirror=mirror)
    apply_cape_and_skirt(arm_obj, lift_deg=18.0 + 12.0 * swing_w, spin_rate=swing_w * 0.8, r_leg_lift=swing_w * 0.8, l_leg_lift=0.3, phase_rad=f * 0.2, mirror=mirror)


def eval_s2_aerial_double_kick(arm_obj, f, mirror=False):
    """
    act_hibiki_s2（46F，Startup=12, Active=5 [12..16], Recovery=29）：腾空二连踢
      - 0..6F：跃起左腿快提点踢；
      - 7..11F：凌空剪刀换腿拧胯；
      - 12..16F（Active 5F）：骨盆大幅翻胯 (+44° 侧倾 + 78° 左旋)，上身潇洒斜后倾平衡，
        右腿在胸口高度水平鞭抽而出，膝盖与脚背水平横切！
    """
    hips_dz = eval_keyframes(f, [
        (0,  -0.06, None),
        (3,  -0.12, ease_in_out),
        (7,   0.14, ease_out_cubic),
        (13,  0.22, ease_out_cubic),
        (18,  0.18, ease_in_out),
        (31, -0.10, ease_in_out),
        (46, -0.02, ease_in_out),
    ])
    hips_dy = eval_keyframes(f, [
        (0,   0.00, None),
        (12, -0.10, ease_out_cubic),
        (32, -0.02, ease_in_out),
        (46,  0.00, ease_in_out),
    ])
    set_hips_world_offset(arm_obj, dx=0.0, dy=hips_dy, dz=hips_dz, mirror=mirror)

    hips_yaw = eval_keyframes(f, [
        (0,    6.0, None),
        (6,  -46.0, ease_out_cubic),  # 第一踢：左腿前导点踢
        (9,  -24.0, ease_in_out),     # 空中剪刀拧腰
        (12,  76.0, ease_out_cubic),  # 第二踢爆发：大幅送髋
        (16,  84.0, ease_in_out),
        (31,  22.0, ease_in_out),
        (46,  -6.0, ease_in_out),
    ])
    hips_roll = eval_keyframes(f, [
        (0,   0.0, None),
        (6, -24.0, ease_out_cubic),
        (12, 42.0, ease_out_cubic),   # 强力翻胯侧倾，形成潇洒腾空侧踢斜线！
        (16, 44.0, ease_in_out),
        (31,  6.0, ease_in_out),
        (46,  0.0, ease_in_out),
    ])
    hips_pitch = eval_keyframes(f, [
        (0,   6.0, None),
        (6, -12.0, ease_out_cubic),
        (12, -18.0, ease_out_cubic),
        (17, -16.0, ease_in_out),
        (31,   8.0, ease_in_out),
        (46,   3.0, ease_in_out),
    ])
    set_bone_rel_world_rot(arm_obj, "Hips", rx=hips_pitch, ry=hips_roll, rz=hips_yaw, mirror=mirror)

    counter_yaw = eval_keyframes(f, [(0, 0.0, None), (6, 12.0, ease_out_cubic), (12, -15.0, ease_out_cubic), (16, -16.0, ease_in_out), (32, -5.0, ease_in_out), (46, 2.0, ease_in_out)])
    set_bone_rel_world_rot(arm_obj, "Spine",  rx=-4.0 if 10 <= f <= 18 else 3.0, ry=5.0 if 10 <= f <= 18 else 0.0, rz=counter_yaw * 0.7, mirror=mirror)
    set_bone_rel_world_rot(arm_obj, "Spine1", rx=-4.0 if 10 <= f <= 18 else 3.0, ry=4.0 if 10 <= f <= 18 else 0.0, rz=counter_yaw * 0.9, mirror=mirror)
    set_bone_rel_world_rot(arm_obj, "Chest",  rx=-3.0 if 10 <= f <= 18 else 2.0, ry=0.0, rz=counter_yaw * 1.1, mirror=mirror)
    set_bone_rel_world_rot(arm_obj, "Neck",   rx=8.0, ry=-hips_roll * 0.30, rz=counter_yaw * 0.8, mirror=mirror)
    set_bone_rel_world_rot(arm_obj, "Head",   rx=8.0, ry=-hips_roll * 0.30, rz=counter_yaw * 0.9, mirror=mirror)

    # 左腿：第 6F 前导踢，第 12..18F 空中深屈膝收紧作剪刀交错腿，突显右主踢腿修长剪影
    l_hip_rx = eval_keyframes(f, [(0, -16.0, None), (3, -58.0, ease_in_out), (6, -74.0, ease_out_cubic), (12, -48.0, ease_in_out), (17, -44.0, ease_in_out), (31, -28.0, ease_in_out), (46, -12.0, ease_in_out)])
    l_knee_rx = eval_keyframes(f, [(0, 26.0, None), (3, 82.0, ease_in_out), (6, 12.0, ease_out_cubic), (12, 96.0, ease_in_out), (17, 88.0, ease_in_out), (31, 44.0, ease_in_out), (46, 20.0, ease_in_out)])
    set_bone_rel_world_rot(arm_obj, "LeftUpLeg", rx=l_hip_rx, ry=-18.0, rz=lerp(24.0, -10.0, ease_in_out((f - 6) / 6)), mirror=mirror)
    set_bone_rel_world_rot(arm_obj, "LeftLeg", rx=l_knee_rx, ry=0.0, rz=0.0, mirror=mirror)
    set_bone_rel_world_rot(arm_obj, "LeftFoot", rx=26.0 if f < 24 else -8.0, ry=0.0, rz=0.0, mirror=mirror)

    # 右主踢腿：翻胯高位横鞭踢（膝盖朝侧方水平横切）
    r_hip_rx = eval_keyframes(f, [(0, -12.0, None), (6, -32.0, ease_in_out), (9, -68.0, ease_in_out), (12, -61.0, ease_out_cubic), (16, -57.0, ease_in_out), (28, -34.0, ease_in_out), (46, -10.0, ease_in_out)])
    r_hip_ry = eval_keyframes(f, [(0, 8.0, None), (9, 26.0, ease_in_out), (12, 22.0, ease_out_cubic), (16, 12.0, ease_in_out), (30, 8.0, ease_in_out), (46, 8.0, ease_in_out)])
    r_hip_rz = eval_keyframes(f, [(0, 0.0, None), (9, -16.0, ease_in_out), (12, -60.0, ease_out_cubic), (16, -64.0, ease_in_out), (30, -14.0, ease_in_out), (46, 0.0, ease_in_out)])
    r_knee_rx = eval_keyframes(f, [(0, 20.0, None), (6, 48.0, ease_in_out), (9, 98.0, ease_in_out), (12, 8.0, ease_out_cubic), (16, 8.0, ease_in_out), (28, 56.0, ease_in_out), (46, 18.0, ease_in_out)])
    set_bone_rel_world_rot(arm_obj, "RightUpLeg", rx=r_hip_rx, ry=r_hip_ry, rz=r_hip_rz, mirror=mirror)
    set_bone_rel_world_rot(arm_obj, "RightLeg", rx=r_knee_rx, ry=0.0, rz=0.0, mirror=mirror)
    set_bone_rel_world_rot(arm_obj, "RightFoot", rx=36.0 if 10 <= f <= 22 else 10.0, ry=0.0, rz=0.0, mirror=mirror)

    swing_w = eval_keyframes(f, [(0, 0.0, None), (6, 0.25, ease_in_out), (9, 0.0, ease_in_out), (12, 1.0, ease_out_cubic), (18, 0.9, ease_in_out), (34, 0.15, ease_in_out), (46, 0.0, ease_in_out)])
    apply_martial_arms(arm_obj, guard_tight=1.0, counter_swing=swing_w, mirror=mirror)
    apply_cape_and_skirt(arm_obj, lift_deg=24.0 + 12.0 * swing_w, spin_rate=swing_w * 0.9, r_leg_lift=swing_w, l_leg_lift=0.6 if f < 10 else 0.35, phase_rad=f * 0.24, mirror=mirror)


def eval_s3_tornado_kick(arm_obj, f, mirror=False):
    """
    act_hibiki_s3（52F，Startup=15, Active=5 [15..19], Recovery=32）：360° 旋风脚终结技
      - 铁律：360° 整周旋转**只赋在 Hips 一处**，所有子骨（脊柱、四肢、披风）自动继承 Hips 的全周旋转，
        脊柱相对 Hips 的总扭转严格控制在 ≤ 30°（每节 ≤ 10°），彻底根治腰腹拧麻花！
    """
    hips_dz = eval_keyframes(f, [
        (0,  -0.04, None),
        (5,  -0.18, ease_in_out),
        (11,  0.20, ease_out_cubic),
        (16,  0.25, ease_in_out),
        (22,  0.15, ease_in_out),
        (34, -0.12, ease_in_out),
        (52, -0.02, ease_in_out),
    ])
    hips_dy = eval_keyframes(f, [
        (0,   0.00, None),
        (5,   0.06, ease_in_out),
        (16, -0.10, ease_out_cubic),
        (35, -0.02, ease_in_out),
        (52,  0.00, ease_in_out),
    ])
    set_hips_world_offset(arm_obj, dx=0.0, dy=hips_dy, dz=hips_dz, mirror=mirror)

    # Hips 单点承担 360° 大旋风：第 15..19F 旋至 360° + 76° = 436°（即朝向正面左旋送髋 76°，右腿正好贴正面横扫而出！）
    spin_yaw = eval_keyframes(f, [
        (0,   -12.0, None),
        (5,   -48.0, ease_in_out),
        (10,  165.0, ease_in_out),
        (15,  434.0, ease_out_cubic),  # 360° + 74°：整圈旋完并完全翻胯正对目标踢出！
        (19,  446.0, ease_out_cubic),  # 360° + 86°：强顿帧定格扇区
        (34,  384.0, ease_in_out),
        (52,  352.0, ease_in_out),     # 等价 -8° 自然回归正对格斗架势
    ])
    # 注意：Hips 用 'XYZ' (Rz * Ry * Rx)，先在机体自身坐标系做好侧翻胯 (ry=+44°) 与微后仰 (rx=-16°)，再由 Rz(spin_yaw) 带着整具倾斜身体旋转 360°！
    local_hip_roll = eval_keyframes(f, [(0, 0.0, None), (5, -12.0, ease_in_out), (15, 44.0, ease_out_cubic), (19, 46.0, ease_in_out), (34, 6.0, ease_in_out), (52, 0.0, ease_in_out)])
    local_hip_pitch = eval_keyframes(f, [(0, 6.0, None), (5, 16.0, ease_in_out), (15, -18.0, ease_out_cubic), (19, -20.0, ease_in_out), (34, 10.0, ease_in_out), (52, 3.0, ease_in_out)])
    set_bone_rel_world_rot(arm_obj, "Hips", rx=local_hip_pitch, ry=local_hip_roll, rz=spin_yaw, mirror=mirror)

    # 脊柱与头部：**仅写相对 Hips 的小角度增量（每节 ≤ 10°，总扭转 ≤ 30°）**！绝不再加 spin_yaw！
    rel_twist = eval_keyframes(f, [(0, 3.0, None), (5, 8.0, ease_in_out), (10, 10.0, ease_in_out), (15, -10.0, ease_out_cubic), (19, -11.0, ease_in_out), (35, -4.0, ease_in_out), (52, 2.0, ease_in_out)])
    set_bone_rel_world_rot(arm_obj, "Spine",  rx=-4.0 if 13 <= f <= 21 else 3.0, ry=4.0 if 13 <= f <= 21 else 0.0, rz=rel_twist * 0.8, mirror=mirror)
    set_bone_rel_world_rot(arm_obj, "Spine1", rx=-4.0 if 13 <= f <= 21 else 3.0, ry=4.0 if 13 <= f <= 21 else 0.0, rz=rel_twist * 1.0, mirror=mirror)
    set_bone_rel_world_rot(arm_obj, "Chest",  rx=-3.0 if 13 <= f <= 21 else 2.0, ry=0.0, rz=rel_twist * 1.1, mirror=mirror)
    set_bone_rel_world_rot(arm_obj, "Neck",   rx=8.0, ry=-local_hip_roll * 0.28, rz=rel_twist * 0.9, mirror=mirror)
    set_bone_rel_world_rot(arm_obj, "Head",   rx=8.0, ry=-local_hip_roll * 0.28, rz=rel_twist * 1.0, mirror=mirror)

    # 左支撑/领旋腿（相对 Hips 局部姿态，不加 spin_yaw！）
    l_hip_rx = eval_keyframes(f, [(0, -16.0, None), (5, -42.0, ease_in_out), (10, -68.0, ease_out_cubic), (16, -50.0, ease_in_out), (34, -34.0, ease_in_out), (52, -14.0, ease_in_out)])
    l_knee_rx = eval_keyframes(f, [(0, 26.0, None), (5, 64.0, ease_in_out), (10, 96.0, ease_in_out), (16, 94.0, ease_in_out), (34, 54.0, ease_in_out), (52, 22.0, ease_in_out)])
    set_bone_rel_world_rot(arm_obj, "LeftUpLeg", rx=l_hip_rx, ry=-18.0, rz=-12.0, mirror=mirror)
    set_bone_rel_world_rot(arm_obj, "LeftLeg", rx=l_knee_rx, ry=0.0, rz=0.0, mirror=mirror)
    set_bone_rel_world_rot(arm_obj, "LeftFoot", rx=26.0 if f < 30 else -10.0, ry=0.0, rz=0.0, mirror=mirror)

    # 右旋风重踢腿（相对 Hips 局部姿态：配合 Hips 434°=74° 送髋 + 44° 侧翻，右腿向正前方目标打出霸道大开合水平横鞭踢！）
    r_hip_rx = eval_keyframes(f, [(0, -12.0, None), (5, -32.0, ease_in_out), (11, -74.0, ease_in_out), (15, -63.0, ease_out_cubic), (19, -59.0, ease_in_out), (33, -34.0, ease_in_out), (52, -10.0, ease_in_out)])
    r_hip_ry = eval_keyframes(f, [(0, 8.0, None), (11, 26.0, ease_in_out), (15, 22.0, ease_out_cubic), (19, 14.0, ease_in_out), (34, 8.0, ease_in_out), (52, 8.0, ease_in_out)])
    r_hip_rz = eval_keyframes(f, [(0, 0.0, None), (11, -14.0, ease_in_out), (15, -62.0, ease_out_cubic), (19, -66.0, ease_in_out), (34, -14.0, ease_in_out), (52, 0.0, ease_in_out)])
    r_knee_rx = eval_keyframes(f, [(0, 20.0, None), (11, 102.0, ease_in_out), (15, 7.0, ease_out_cubic), (19, 7.0, ease_in_out), (33, 56.0, ease_in_out), (52, 18.0, ease_in_out)])
    set_bone_rel_world_rot(arm_obj, "RightUpLeg", rx=r_hip_rx, ry=r_hip_ry, rz=r_hip_rz, mirror=mirror)
    set_bone_rel_world_rot(arm_obj, "RightLeg", rx=r_knee_rx, ry=0.0, rz=0.0, mirror=mirror)
    set_bone_rel_world_rot(arm_obj, "RightFoot", rx=38.0 if 13 <= f <= 24 else 10.0, ry=0.0, rz=0.0, mirror=mirror)

    swing_w = eval_keyframes(f, [(0, 0.0, None), (9, 0.0, ease_in_out), (15, 1.0, ease_out_cubic), (21, 0.92, ease_in_out), (38, 0.15, ease_in_out), (52, 0.0, ease_in_out)])
    apply_martial_arms(arm_obj, guard_tight=1.0, counter_swing=swing_w, mirror=mirror)
    apply_cape_and_skirt(arm_obj, lift_deg=28.0 + 12.0 * swing_w, spin_rate=1.0 if 6 <= f <= 22 else 0.2, r_leg_lift=swing_w, l_leg_lift=0.45, phase_rad=f * 0.28, mirror=mirror)


def reset_all_pose_bones(arm_obj):
    for pbone in arm_obj.pose.bones:
        pbone.rotation_mode = 'QUATERNION'
        pbone.location = mathutils.Vector((0.0, 0.0, 0.0))
        pbone.rotation_quaternion = mathutils.Quaternion((1.0, 0.0, 0.0, 0.0))
        pbone.rotation_euler = mathutils.Euler((0.0, 0.0, 0.0), 'XYZ')
        pbone.scale = mathutils.Vector((1.0, 1.0, 1.0))


def keyframe_all_pose_bones(arm_obj, frame):
    for pbone in arm_obj.pose.bones:
        pbone.rotation_mode = 'QUATERNION'
        pbone.keyframe_insert(data_path="location", frame=frame)
        pbone.keyframe_insert(data_path="rotation_quaternion", frame=frame)


def bind_action_with_slot(arm_obj, action):
    arm_obj.animation_data.action = action
    if hasattr(action, "slots") and hasattr(arm_obj.animation_data, "action_slot"):
        slot = None
        for s in action.slots:
            if s.name_display == arm_obj.name or arm_obj.name in s.name:
                slot = s
                break
        if slot is None:
            if len(action.slots) == 0:
                slot = action.slots.new(id_type='OBJECT', name=arm_obj.name)
            else:
                slot = action.slots[0]
        arm_obj.animation_data.action_slot = slot


def bake_clip_action(arm_obj, clip_name, total_frames, eval_fn, mirror=False):
    action = bpy.data.actions.new(name=clip_name)
    action.use_fake_user = True
    bind_action_with_slot(arm_obj, action)
    reset_all_pose_bones(arm_obj)

    prev_quats = {}
    for offset in range(0, total_frames + 1):
        frame = START_FRAME + offset
        eval_fn(arm_obj, offset, mirror=mirror)
        for pbone in arm_obj.pose.bones:
            q = pbone.rotation_quaternion.copy()
            prev = prev_quats.get(pbone.name)
            if prev is not None and prev.dot(q) < 0.0:
                pbone.rotation_quaternion = -q
            prev_quats[pbone.name] = pbone.rotation_quaternion.copy()
        keyframe_all_pose_bones(arm_obj, frame)

    return action


def render_hit_previews(arm_obj, actions_to_preview):
    os.makedirs(PREVIEW_DIR, exist_ok=True)
    scene = bpy.context.scene
    scene.render.engine = 'BLENDER_EEVEE'
    scene.render.resolution_x = 600
    scene.render.resolution_y = 680
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = 'PNG'

    if scene.world is None:
        scene.world = bpy.data.worlds.new("PreviewWorld")
    bg = scene.world.node_tree.nodes.get("Background") if scene.world.node_tree else None
    if bg:
        bg.inputs[0].default_value = (0.15, 0.18, 0.23, 1.0)
        bg.inputs[1].default_value = 1.15

    def add_light(name, loc, energy, color=(1.0, 1.0, 1.0)):
        ldata = bpy.data.lights.new(name=name, type='AREA')
        ldata.energy = energy
        ldata.size = 2.6
        ldata.color = color
        lobj = bpy.data.objects.new(name=name, object_data=ldata)
        scene.collection.objects.link(lobj)
        lobj.location = loc
        direction = mathutils.Vector((0.0, 0.0, 0.95)) - lobj.location
        lobj.rotation_euler = direction.to_track_quat('-Z', 'Y').to_euler()
        return lobj

    lights = [
        add_light("KeyLight", (1.9, 2.1, 2.6), 190.0, (1.0, 0.98, 0.95)),
        add_light("FillLight", (-2.2, -1.8, 1.9), 120.0, (0.85, 0.92, 1.0)),
        add_light("RimLight", (0.0, -2.6, 2.4), 150.0, (0.95, 0.98, 1.0)),
    ]

    cam_data = bpy.data.cameras.new("PreviewCam")
    cam_data.lens = 36.0
    cam_obj = bpy.data.objects.new("PreviewCam", cam_data)
    scene.collection.objects.link(cam_obj)
    scene.camera = cam_obj

    target = mathutils.Vector((0.0, -0.24, 0.86))
    views = [
        ("exvs_back_34", (1.65, 2.35, 1.58)),
        ("front_34", (-2.30, -1.45, 1.24)),
    ]

    rendered = []
    for tag_prefix, action, hit_frame in actions_to_preview:
        bind_action_with_slot(arm_obj, action)
        scene.frame_set(START_FRAME + hit_frame)
        bpy.context.view_layer.update()
        for vname, loc in views:
            cam_obj.location = mathutils.Vector(loc)
            cam_obj.rotation_euler = (target - cam_obj.location).to_track_quat('-Z', 'Y').to_euler()
            out_path = os.path.join(PREVIEW_DIR, f"{tag_prefix}_f{hit_frame:02d}_{vname}.png")
            scene.render.filepath = out_path
            bpy.ops.render.render(write_still=True)
            rendered.append(out_path)

    bpy.data.objects.remove(cam_obj, do_unlink=True)
    for lobj in lights:
        bpy.data.objects.remove(lobj, do_unlink=True)
    return rendered


def build_anim_carrier(arm_obj):
    mesh = bpy.data.meshes.new("_anim_carrier_mesh")
    mesh.from_pydata([(0.0, 0.0, 0.0), (0.001, 0.0, 0.0), (0.0, 0.001, 0.0)], [], [(0, 1, 2)])
    mesh.update()
    obj = bpy.data.objects.new("_anim_carrier", mesh)
    bpy.context.scene.collection.objects.link(obj)
    obj.parent = arm_obj
    vg = obj.vertex_groups.new(name="Root")
    vg.add([0, 1, 2], 1.0, 'REPLACE')
    mod = obj.modifiers.new(name="Armature", type='ARMATURE')
    mod.object = arm_obj
    return obj


def main():
    if os.path.exists(HIBIKI_BLEND):
        bpy.ops.wm.open_mainfile(filepath=HIBIKI_BLEND)
    else:
        bpy.ops.wm.read_factory_settings(use_empty=True)
        bpy.ops.import_scene.fbx(filepath=HIBIKI_FBX)

    for old_act in list(bpy.data.actions):
        bpy.data.actions.remove(old_act)

    arm_obj = None
    for o in list(bpy.data.objects):
        if o.type == 'ARMATURE' and o.name == 'chr_hibiki_rig':
            arm_obj = o
            break
    if arm_obj is None:
        raise RuntimeError("Armature 'chr_hibiki_rig' not found")

    scene = bpy.context.scene
    scene.render.fps = FPS
    scene.frame_start = START_FRAME
    scene.frame_end = START_FRAME + 52

    if arm_obj.animation_data is None:
        arm_obj.animation_data_create()
    arm_obj.animation_data.use_nla = False
    for track in list(arm_obj.animation_data.nla_tracks):
        arm_obj.animation_data.nla_tracks.remove(track)

    tpose_action = bpy.data.actions.new(name="0_TPose")
    tpose_action.use_fake_user = True
    bind_action_with_slot(arm_obj, tpose_action)
    reset_all_pose_bones(arm_obj)
    keyframe_all_pose_bones(arm_obj, 1)
    keyframe_all_pose_bones(arm_obj, 2)

    act_s1 = bake_clip_action(arm_obj, "act_hibiki_s1", 40, eval_s1_low_sweep, mirror=False)
    act_s2 = bake_clip_action(arm_obj, "act_hibiki_s2", 46, eval_s2_aerial_double_kick, mirror=False)
    act_s3 = bake_clip_action(arm_obj, "act_hibiki_s3", 52, eval_s3_tornado_kick, mirror=False)

    bake_clip_action(arm_obj, "act_hibiki_s1_l", 40, eval_s1_low_sweep, mirror=True)
    bake_clip_action(arm_obj, "act_hibiki_s2_l", 46, eval_s2_aerial_double_kick, mirror=True)
    bake_clip_action(arm_obj, "act_hibiki_s3_l", 52, eval_s3_tornado_kick, mirror=True)

    rendered = render_hit_previews(arm_obj, [
        ("s1_low_sweep", act_s1, 11),
        ("s2_double_kick", act_s2, 6),
        ("s2_double_kick", act_s2, 13),
        ("s3_tornado_kick", act_s3, 16),
    ])
    print("[DSH-SIDE-MELEE] Preview renders saved:", len(rendered))

    for o in list(bpy.data.objects):
        if o != arm_obj:
            bpy.data.objects.remove(o, do_unlink=True)
    carrier = build_anim_carrier(arm_obj)

    bind_action_with_slot(arm_obj, tpose_action)
    reset_all_pose_bones(arm_obj)
    scene.frame_set(1)
    bpy.context.view_layer.update()

    bpy.ops.object.select_all(action='DESELECT')
    arm_obj.select_set(True)
    carrier.select_set(True)
    bpy.context.view_layer.objects.active = arm_obj

    os.makedirs(os.path.dirname(OUT_FBX), exist_ok=True)
    bpy.ops.export_scene.fbx(
        filepath=OUT_FBX,
        use_selection=True,
        object_types={'ARMATURE', 'MESH'},
        apply_scale_options='FBX_SCALE_ALL',
        add_leaf_bones=False,
        bake_anim=True,
        bake_anim_use_all_bones=True,
        bake_anim_use_nla_strips=False,
        bake_anim_use_all_actions=True,
        bake_anim_force_startend_keying=True,
        bake_anim_step=1.0,
        bake_anim_simplify_factor=0.0,
        axis_forward='-Z',
        axis_up='Y',
    )
    print(f"[DSH-SIDE-MELEE] Exported FBX: {OUT_FBX}")


if __name__ == "__main__":
    main()
