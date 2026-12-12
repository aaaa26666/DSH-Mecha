"""Bake the 10-frame launch and 42-frame propulsion cycle at 60 Hz.
Run with blender -b -P Tools/blender/generate_hibiki_jump.py.
"""
import math
import sys
from pathlib import Path

import bpy

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_common_fall as air

OUTPUT = Path(air.OUT_FBX).parents[1] / "Hibiki" / "anim_hibiki_jump.fbx"
LAUNCH = 10
PERIOD = 42


def climb(rig, phase):
    # Lead with the left knee. The elbows and ankles lag the chest.
    core = math.sin(phase)
    limb = math.sin(phase - 0.75)
    tip = math.sin(phase - 1.35)
    rotate = air.set_bone_world_rot
    rotate(rig, "Hips", 4 + core, -2, -8)
    rotate(rig, "Spine", 3 + core, 1, 1)
    rotate(rig, "Spine1", 2, 0, 1)
    rotate(rig, "Chest", 3 + core, 1, 1)
    rotate(rig, "Neck", -6 - core, 0, 3)
    rotate(rig, "Head", -5 - 1.5 * core, 0, 2)
    rotate(rig, "LeftUpLeg", -51 - 4 * limb, -11, -2)
    rotate(rig, "LeftLeg", 66 + 4 * limb, 3)
    rotate(rig, "LeftFoot", 20 + 3 * tip)
    rotate(rig, "RightUpLeg", 7 + 2 * limb, 7, 3)
    rotate(rig, "RightLeg", 15 + 3 * limb)
    rotate(rig, "RightFoot", 14 + 2 * tip)
    rotate(rig, "LeftShoulder", 0, -2, -5)
    rotate(rig, "LeftArm", 10, 51 - 4 * limb, -8)
    rotate(rig, "LeftForeArm", 9, -5, -42 - 4 * tip)
    rotate(rig, "LeftHand", -6, -10, 6)
    rotate(rig, "RightShoulder", 0, 2, 4)
    rotate(rig, "RightArm", 7, -53 + 3 * limb, -19)
    rotate(rig, "RightForeArm", 8, 8, 24 + 3 * tip)
    rotate(rig, "RightHand", -4, 12, -6)
    for side in ("L", "R"):
        for index in range(1, 6):
            rotate(rig, f"Cape_{side}_0{index}", -2 + 1.5 * math.sin(phase - index * 0.55))


def launch(rig, frame):
    # Extend through the rear leg before the arms sweep back.
    climb(rig, 0)
    crouch = {
        "Hips": (0, 0, -3), "Spine": (6, 0, 0), "Spine1": (0, 0, 0),
        "Chest": (2, 0, -8), "Neck": (-3, 0, 4), "Head": (-4, 0, 7),
        "LeftUpLeg": (-50, -14, 0), "LeftLeg": (54, 6, 0), "LeftFoot": (-4, 8, 0),
        "RightUpLeg": (1, 12, 0), "RightLeg": (37, -5, 0), "RightFoot": (-38, -7, 0),
        "LeftArm": (6, 40, -38), "LeftForeArm": (12, -17, -50),
        "RightArm": (6, -60, -6), "RightForeArm": (10, 14, 60),
    }
    for name, angles in crouch.items():
        bone = rig.pose.bones[name]
        target = bone.rotation_quaternion.copy()
        start = air.world_euler_to_bone_local_quat(rig, bone, *angles)
        delay = 2 if name.endswith(("Arm", "Foot")) else 0
        t = max(0, frame - delay) / (LAUNCH - delay)
        bone.rotation_quaternion = start.slerp(target, t * t * (3 - 2 * t))


def main():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=air.HIBIKI_FBX)
    rig = bpy.data.objects["chr_hibiki_rig"]
    rig.animation_data_create()
    scene = bpy.context.scene
    scene.render.fps = air.FPS
    scene.frame_start, scene.frame_end = 1, PERIOD + 1
    for action in list(bpy.data.actions):
        bpy.data.actions.remove(action)

    def new_action(name):
        action = bpy.data.actions.new(name)
        action.use_fake_user = True
        air.bind_action_with_slot(rig, action)
        air.reset_all_pose_bones(rig)
        return action

    rest = new_action("0_TPose")
    air.keyframe_all_pose_bones(rig, 1)
    air.keyframe_all_pose_bones(rig, 2)
    new_action("act_hibiki_jump_start")
    for frame in range(LAUNCH + 1):
        launch(rig, frame)
        air.keyframe_all_pose_bones(rig, frame + 1)
    new_action("act_hibiki_jump_loop")
    for frame in range(PERIOD + 1):
        climb(rig, math.tau * frame / PERIOD)
        air.keyframe_all_pose_bones(rig, frame + 1)
    air.export_actions(rig, rest, str(OUTPUT))


if __name__ == "__main__":
    main()
