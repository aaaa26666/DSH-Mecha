"""
生成通用空中自由下落动画 `anim_common_fall.fbx`（剪辑名 `act_common_fall`）。

设计规格：
  - 气质：动漫机娘·优雅戒备型（EXVS 经典：左腿微曲略抬、右腿自然下垂微曲作着陆基准，
    双臂微展半曲蓄势，骨盆/胸腔轻微 S 形舒展与半侧身，头部微收盯前方目标）。
  - 周期：60fps，60 帧（1.00s）无缝循环（frame 1 == frame 61，导出帧范围 1..61）。
  - 层级：与 `chr_hibiki.fbx` 完全同构（`chr_hibiki_rig` + `_anim_carrier` 锚点网格），
    供 Unity `Gm1AnimationPipelineTool.ConfigureSameRigAnimationFbx` 直接 CopyFromOther 复用 `hibikiAvatar`。
  - 同步渲染 2x2 多视角（斜后背 3/4 主视角、正背面、正侧面、正面）关键帧预览图供看图验收。

用法：
  blender --background --python Tools/blender/generate_common_fall.py
"""

import math
import sys
import os
import bpy
import mathutils

PROJECT_ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
HIBIKI_BLEND = os.path.join(PROJECT_ROOT, "Assets", "_Project", "Art", "Characters", "Hibiki", "chr_hibiki_work.blend")
HIBIKI_FBX = os.path.join(PROJECT_ROOT, "Assets", "_Project", "Art", "Characters", "Hibiki", "chr_hibiki.fbx")
OUT_FBX = os.path.join(PROJECT_ROOT, "Assets", "_Project", "Art", "Animations", "Common", "anim_common_fall.fbx")
PREVIEW_DIR = os.path.join(PROJECT_ROOT, "docs", "captures", "anim-poses", "fall-design")

FPS = 60
START_FRAME = 1
LOOP_FRAMES = 60
END_FRAME = START_FRAME + LOOP_FRAMES  # 1..61 (frame 61 == frame 1)
CLIP_NAME = "act_common_fall"


def world_euler_to_bone_local_quat(arm_obj, pbone, rot_x_deg=0.0, rot_y_deg=0.0, rot_z_deg=0.0):
    """
    将角色世界空间（Blender: -Y 前, +Y 后, +X 左, -X 右, +Z 上）的 XYZ 欧拉旋转
    转换为该骨骼在 rest 空间中的局部四元数，避免手猜局部轴向。
    """
    r_world = mathutils.Euler(
        (math.radians(rot_x_deg), math.radians(rot_y_deg), math.radians(rot_z_deg)),
        'XYZ'
    ).to_matrix()

    bone_rest_world_3 = (arm_obj.matrix_world @ pbone.bone.matrix_local).to_3x3().normalized()
    r_local = bone_rest_world_3.inverted() @ r_world @ bone_rest_world_3
    return r_local.to_quaternion()


def set_bone_world_rot(arm_obj, bone_name, rx=0.0, ry=0.0, rz=0.0):
    pbone = arm_obj.pose.bones.get(bone_name)
    if pbone is None:
        return
    pbone.rotation_mode = 'QUATERNION'
    pbone.rotation_quaternion = world_euler_to_bone_local_quat(arm_obj, pbone, rx, ry, rz)


def eval_fall_pose(arm_obj, phase_rad):
    """
    根据循环相位 phase_rad ∈ [0, 2π) 评估整具骨架姿态。
    使用平滑正弦波 + 末端相位滞后（6–8 帧 ≈ 0.63–0.84 rad）模拟稳定下落中的气流托举感。
    """
    # 躯干主呼吸/风压节拍
    s_core = math.sin(phase_rad)
    # 肢体末端滞后约 7 帧 (7/60 * 2π ≈ 0.733 rad)
    s_limb = math.sin(phase_rad - 0.733)
    # 披风/手腕滞后约 11 帧
    s_tip = math.sin(phase_rad - 1.15)

    # 1. 骨盆（Hips）：微后倾、微右转半侧身、轻微向支撑侧偏倾；不改 Hips.location 保持与原生绑定髋高严格对齐
    # 角色世界轴：+X 前倾 / -X 后仰；+Y 向左倾 / -Y 向右倾；+Z 向左转 / -Z 向右转
    set_bone_world_rot(
        arm_obj, "Hips",
        rx=-2.0 - 1.1 * s_core,
        ry=-3.0 + 1.0 * s_core,
        rz=-8.0 + 1.2 * s_core,
    )
    hips_pb = arm_obj.pose.bones.get("Hips")
    if hips_pb is not None:
        hips_pb.location = mathutils.Vector((0.0, 0.0, 0.0))

    # 2. 脊柱与胸腔（Spine / Spine1 / Chest）：轻度后仰舒展并反向回正双肩朝向
    set_bone_world_rot(arm_obj, "Spine",  rx=-1.0 - 0.5 * s_core, ry=1.0,  rz=2.5)
    set_bone_world_rot(arm_obj, "Spine1", rx=-1.5 - 0.7 * s_core, ry=1.0,  rz=2.5)
    set_bone_world_rot(arm_obj, "Chest",  rx=-1.5 - 0.9 * s_core, ry=1.0,  rz=2.5 - 0.8 * s_core)

    # 3. 颈与头（Neck / Head）：前收抵消胸腔后仰，视线稳盯前方略向下
    set_bone_world_rot(arm_obj, "Neck", rx=3.5 + 1.2 * s_core, ry=0.0, rz=2.0)
    set_bone_world_rot(arm_obj, "Head", rx=5.5 + 1.5 * s_core, ry=-1.5, rz=1.5)

    # 4. 左腿（曲膝抬起侧，视觉轻盈与弹性来源——明确拉开与右腿的高低剪影差）
    # UpLeg 沿 -Z：-X 向前抬腿（屈髋），-Y 向左外展
    # Leg 沿 -Z：+X 小腿向后弯（屈膝）
    # Foot：+X 脚尖向下绷（跖屈）
    set_bone_world_rot(
        arm_obj, "LeftUpLeg",
        rx=-42.0 - 4.0 * s_limb,
        ry=-11.0 - 1.5 * s_limb,
        rz=-6.0,
    )
    set_bone_world_rot(
        arm_obj, "LeftLeg",
        rx=66.0 + 5.0 * s_limb,
        ry=0.0,
        rz=0.0,
    )
    set_bone_world_rot(
        arm_obj, "LeftFoot",
        rx=13.0 + 2.5 * s_tip,
        ry=0.0,
        rz=0.0,
    )

    # 5. 右腿（自然下垂基准侧，膝微曲不锁死，触地顺接 Land）
    # UpLeg 沿 -Z：+X 向后微伸，+Y 向右微外展
    set_bone_world_rot(
        arm_obj, "RightUpLeg",
        rx=5.0 + 2.0 * s_limb,
        ry=8.0 + 1.2 * s_limb,
        rz=4.0,
    )
    set_bone_world_rot(
        arm_obj, "RightLeg",
        rx=17.0 + 2.5 * s_limb,
        ry=0.0,
        rz=0.0,
    )
    set_bone_world_rot(
        arm_obj, "RightFoot",
        rx=10.0 + 2.0 * s_tip,
        ry=0.0,
        rz=0.0,
    )

    # 6. 左臂（前侧戒备/平衡：外展打开轮廓，半曲蓄势，背面剪影清晰可见）
    # LeftArm T-Pose 沿 +X：+Y 向下垂（36° = 外展 54°），-Z 向前摆，+X 轻微内旋
    set_bone_world_rot(arm_obj, "LeftShoulder", rx=0.0, ry=-3.0 - 1.5 * s_core, rz=-5.0)
    set_bone_world_rot(
        arm_obj, "LeftArm",
        rx=12.0,
        ry=36.0 - 4.0 * s_limb,
        rz=-14.0 - 2.5 * s_limb,
    )
    # LeftForeArm 沿 +X：-Z 向前内侧屈肘
    set_bone_world_rot(
        arm_obj, "LeftForeArm",
        rx=16.0,
        ry=-8.0,
        rz=-40.0 - 3.5 * s_tip,
    )
    # LeftHand：手腕受风压轻抬微舒展
    set_bone_world_rot(
        arm_obj, "LeftHand",
        rx=-8.0,
        ry=-14.0 - 4.0 * s_tip,
        rz=8.0,
    )

    # 7. 右臂（后侧舒展/平衡：更舒展的外展角度，与左臂形成斜向气流平衡）
    # RightArm T-Pose 沿 -X：-Y 向下垂（-36° = 外展 54°），-Z 向后摆
    set_bone_world_rot(arm_obj, "RightShoulder", rx=0.0, ry=3.0 + 1.5 * s_core, rz=5.0)
    set_bone_world_rot(
        arm_obj, "RightArm",
        rx=8.0,
        ry=-36.0 + 4.5 * s_limb,
        rz=-12.0 + 2.5 * s_limb,
    )
    # RightForeArm 沿 -X：+Z 向前内侧屈肘
    set_bone_world_rot(
        arm_obj, "RightForeArm",
        rx=12.0,
        ry=8.0,
        rz=30.0 + 3.5 * s_tip,
    )
    # RightHand：手腕自然托风微翘
    set_bone_world_rot(
        arm_obj, "RightHand",
        rx=-6.0,
        ry=14.0 + 4.0 * s_tip,
        rz=-6.0,
    )

    # 8. 披风（Cape_L_01..05 / Cape_R_01..05）：下落上升气流轻托向后上方飘扬
    # 披风骨沿 -Z/+Y 下垂：绕 +X 正转使其向 +Y/+Z（后上方）扬起
    for side, sign in (("L", 1.0), ("R", -1.0)):
        for idx in range(1, 6):
            bname = f"Cape_{side}_0{idx}"
            lag = phase_rad - 0.55 * idx
            wave = math.sin(lag)
            lift = 8.0 - 0.8 * idx + 2.0 * wave
            flare = sign * (-2.5 + 1.2 * math.cos(lag))
            set_bone_world_rot(arm_obj, bname, rx=lift, ry=flare, rz=0.0)


def keyframe_all_pose_bones(arm_obj, frame):
    for pbone in arm_obj.pose.bones:
        pbone.rotation_mode = 'QUATERNION'
        pbone.keyframe_insert(data_path="location", frame=frame)
        pbone.keyframe_insert(data_path="rotation_quaternion", frame=frame)
        pbone.keyframe_insert(data_path="scale", frame=frame)


def render_preview_views(arm_obj):
    os.makedirs(PREVIEW_DIR, exist_ok=True)
    scene = bpy.context.scene
    scene.render.engine = 'CYCLES'
    scene.cycles.samples = 6
    scene.cycles.use_denoising = False
    scene.render.resolution_x = 540
    scene.render.resolution_y = 680
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = 'PNG'

    # 纯净浅灰蓝背景，突出机娘轮廓
    if scene.world is None:
        scene.world = bpy.data.worlds.new("PreviewWorld")
    scene.world.use_nodes = True
    bg = scene.world.node_tree.nodes.get("Background")
    if bg:
        bg.inputs[0].default_value = (0.16, 0.19, 0.24, 1.0)
        bg.inputs[1].default_value = 1.1

    # 三点灯光
    def add_light(name, loc, energy, color=(1.0, 1.0, 1.0)):
        ldata = bpy.data.lights.new(name=name, type='AREA')
        ldata.energy = energy
        ldata.size = 2.5
        ldata.color = color
        lobj = bpy.data.objects.new(name=name, object_data=ldata)
        scene.collection.objects.link(lobj)
        lobj.location = loc
        direction = mathutils.Vector((0.0, 0.0, 0.95)) - lobj.location
        lobj.rotation_euler = direction.to_track_quat('-Z', 'Y').to_euler()
        return lobj

    lights = [
        add_light("KeyLight", (1.8, 2.2, 2.6), 180.0, (1.0, 0.98, 0.95)),
        add_light("FillLight", (-2.2, -1.6, 1.8), 110.0, (0.85, 0.92, 1.0)),
        add_light("RimLight", (0.0, -2.5, 2.4), 140.0, (0.95, 0.98, 1.0)),
    ]

    cam_data = bpy.data.cameras.new("PreviewCam")
    cam_data.lens = 50.0
    cam_obj = bpy.data.objects.new("PreviewCam", cam_data)
    scene.collection.objects.link(cam_obj)
    scene.camera = cam_obj

    target = mathutils.Vector((0.0, 0.0, 0.92))
    # 4 个验收视角：1) EXVS 实机斜后背俯视 2) 正背面 3) 右侧面（看 S 曲线与膝角） 4) 正面
    views = [
        ("01_exvs_back_34",  (0.75,  2.45, 1.48)),
        ("02_back",          (0.00,  2.55, 1.05)),
        ("03_side_left",     (2.55,  0.00, 1.00)),
        ("04_front_34",      (-0.90, -2.40, 1.12)),
    ]

    scene.frame_set(START_FRAME)
    bpy.context.view_layer.update()

    rendered_paths = []
    for tag, loc in views:
        cam_obj.location = mathutils.Vector(loc)
        direction = target - cam_obj.location
        cam_obj.rotation_euler = direction.to_track_quat('-Z', 'Y').to_euler()
        out_path = os.path.join(PREVIEW_DIR, f"fall_{tag}.png")
        scene.render.filepath = out_path
        bpy.ops.render.render(write_still=True)
        rendered_paths.append(out_path)

    # 额外拍一帧 25%（气流托升）的斜后背图对比循环动态
    scene.frame_set(START_FRAME + 15)
    bpy.context.view_layer.update()
    cam_obj.location = mathutils.Vector(views[0][1])
    cam_obj.rotation_euler = (target - cam_obj.location).to_track_quat('-Z', 'Y').to_euler()
    scene.render.filepath = os.path.join(PREVIEW_DIR, "fall_05_exvs_back_34_f16.png")
    bpy.ops.render.render(write_still=True)

    # 清理预览相机与灯光，不污染 FBX 导出
    bpy.data.objects.remove(cam_obj, do_unlink=True)
    for lobj in lights:
        bpy.data.objects.remove(lobj, do_unlink=True)

    return rendered_paths


def build_anim_carrier(arm_obj):
    """
    创建与 anim_common_locomotion.fbx / anim_hibiki_main.fbx 100% 同构的 _anim_carrier 蒙皮锚点网格：
      - parent = chr_hibiki_rig
      - vertex_groups = ['Root'] (weight = 1.0)
      - modifiers = [('ARMATURE', chr_hibiki_rig)]
    确保导出的 FBX 携带完整蒙皮 BindPose 与完全一致的节点层级（RootNode -> chr_hibiki_rig -> Root -> Hips），
    杜绝 Unity Humanoid CopyFromOther + heightFromFeet 求解时产生 +1.4m 悬浮错位。
    """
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


def reset_all_pose_bones(arm_obj):
    for pbone in arm_obj.pose.bones:
        pbone.rotation_mode = 'QUATERNION'
        pbone.location = mathutils.Vector((0.0, 0.0, 0.0))
        pbone.rotation_quaternion = mathutils.Quaternion((1.0, 0.0, 0.0, 0.0))
        pbone.rotation_euler = mathutils.Euler((0.0, 0.0, 0.0), 'XYZ')
        pbone.scale = mathutils.Vector((1.0, 1.0, 1.0))


def main():
    if "--from-fbx" not in sys.argv and os.path.isfile(HIBIKI_BLEND) and os.path.getsize(HIBIKI_BLEND) > 1024:
        bpy.ops.wm.open_mainfile(filepath=HIBIKI_BLEND)
    else:
        bpy.ops.wm.read_factory_settings(use_empty=True)
        bpy.ops.import_scene.fbx(filepath=HIBIKI_FBX)

    # 清理母版 .blend 中可能已有的旧 actions，防止无关动作混入导出
    for old_act in list(bpy.data.actions):
        bpy.data.actions.remove(old_act)

    arm_obj = None
    other_objs = []
    for o in list(bpy.data.objects):
        if o.type == 'ARMATURE' and o.name == 'chr_hibiki_rig':
            arm_obj = o
        else:
            other_objs.append(o)

    if arm_obj is None:
        raise RuntimeError("Armature 'chr_hibiki_rig' not found")

    scene = bpy.context.scene
    scene.render.fps = FPS
    scene.frame_start = START_FRAME
    scene.frame_end = END_FRAME

    if arm_obj.animation_data is None:
        arm_obj.animation_data_create()
    arm_obj.animation_data.use_nla = False
    for track in list(arm_obj.animation_data.nla_tracks):
        arm_obj.animation_data.nla_tracks.remove(track)

    # 1. 创建 0_TPose 辅助基准动作（与 anim_hibiki_main.fbx 同构，Gm1AnimationPipelineTool 自动跳过 0_TPose）
    tpose_action = bpy.data.actions.new(name="0_TPose")
    tpose_action.use_fake_user = True
    bind_action_with_slot(arm_obj, tpose_action)
    reset_all_pose_bones(arm_obj)
    keyframe_all_pose_bones(arm_obj, 1)
    keyframe_all_pose_bones(arm_obj, 2)

    # 2. 创建 act_common_fall 主循环动作
    fall_action = bpy.data.actions.new(name=CLIP_NAME)
    fall_action.use_fake_user = True
    bind_action_with_slot(arm_obj, fall_action)
    reset_all_pose_bones(arm_obj)

    step = 3
    for offset in range(0, LOOP_FRAMES + 1, step):
        frame = START_FRAME + offset
        phase = (offset / float(LOOP_FRAMES)) * 2.0 * math.pi
        eval_fall_pose(arm_obj, phase)
        keyframe_all_pose_bones(arm_obj, frame)

    # 先用带网格的 Hibiki 渲染多视角预览图
    if "--no-preview" not in sys.argv:
        render_preview_views(arm_obj)
    export_actions(arm_obj, tpose_action, OUT_FBX)


def export_actions(arm_obj, tpose_action, output_path):
    scene = bpy.context.scene

    # 移除所有非骨架对象（身体/披风/辅助球等），换上与 anim_common_locomotion.fbx 同构的蒙皮 _anim_carrier
    for o in list(bpy.data.objects):
        if o != arm_obj:
            bpy.data.objects.remove(o, do_unlink=True)
    carrier = build_anim_carrier(arm_obj)

    # 导出前切回 0_TPose 第 1 帧，确保蒙皮 BindPose 100% 为原始 Rest Pose，且 Slotted Action 导出器能沿着 arm_obj 遍历全部 actions
    bind_action_with_slot(arm_obj, tpose_action)
    reset_all_pose_bones(arm_obj)
    scene.frame_set(1)
    bpy.context.view_layer.update()

    # 选中 Armature + _anim_carrier 导出 FBX
    bpy.ops.object.select_all(action='DESELECT')
    arm_obj.select_set(True)
    carrier.select_set(True)
    bpy.context.view_layer.objects.active = arm_obj

    os.makedirs(os.path.dirname(output_path), exist_ok=True)
    bpy.ops.export_scene.fbx(
        filepath=output_path,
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
    print(f"[DSH] Exported animation FBX: {output_path}")


if __name__ == "__main__":
    main()
