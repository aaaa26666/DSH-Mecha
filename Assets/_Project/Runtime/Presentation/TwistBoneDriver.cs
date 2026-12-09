using System;
using UnityEngine;

namespace DSH.Presentation
{
    /// <summary>
    /// 四肢近端 Twist 扭转骨驱动（纯表现层，不回写模拟层 C1）。
    ///
    /// 原理：当大臂 / 大腿绕骨骼纵轴（Blender FBX 导出后的本地 +Y）大幅旋转时，
    /// 对挂在其下的近端 Twist 子骨施加反向 counterWeight（默认 0.5）扭转，
    /// 让肩/髋到肘/膝的轴向旋转平滑过渡，避免"拧麻花"穿帮。
    /// </summary>
    [AddComponentMenu("DSH/Twist Bone Driver")]
    public sealed class TwistBoneDriver : MonoBehaviour
    {
        [Serializable]
        public struct TwistBinding
        {
            public Transform parentBone;
            public Transform twistBone;
            [Range(0f, 1f)] public float counterWeight;
        }

        private static readonly string[] DefaultTwistNames =
        {
            "LeftUpArmTwist",
            "RightUpArmTwist",
            "LeftThighTwist",
            "RightThighTwist",
        };

        [SerializeField] private TwistBinding[] bindings = Array.Empty<TwistBinding>();

        private Quaternion[] _restParentLocalRot;
        private Quaternion[] _restTwistLocalRot;

        private void Awake()
        {
            if (bindings == null || bindings.Length == 0) AutoBind();
            CacheRestPose();
        }

        /// <summary>按默认命名自动查找并绑定 4 根四肢 Twist 骨。</summary>
        public void AutoBind(float defaultCounterWeight = 0.5f)
        {
            Transform[] all = GetComponentsInChildren<Transform>(true);
            var list = new System.Collections.Generic.List<TwistBinding>(DefaultTwistNames.Length);
            foreach (string twistName in DefaultTwistNames)
            {
                foreach (Transform t in all)
                {
                    if (t.name == twistName && t.parent != null)
                    {
                        list.Add(new TwistBinding
                        {
                            parentBone = t.parent,
                            twistBone = t,
                            counterWeight = defaultCounterWeight,
                        });
                        break;
                    }
                }
            }
            bindings = list.ToArray();
        }

        private void CacheRestPose()
        {
            int n = bindings != null ? bindings.Length : 0;
            _restParentLocalRot = new Quaternion[n];
            _restTwistLocalRot = new Quaternion[n];
            for (int i = 0; i < n; i++)
            {
                _restParentLocalRot[i] = bindings[i].parentBone != null ? bindings[i].parentBone.localRotation : Quaternion.identity;
                _restTwistLocalRot[i] = bindings[i].twistBone != null ? bindings[i].twistBone.localRotation : Quaternion.identity;
            }
        }

        private void LateUpdate()
        {
            if (bindings == null || _restParentLocalRot == null) return;
            for (int i = 0; i < bindings.Length; i++)
            {
                TwistBinding b = bindings[i];
                if (b.parentBone == null || b.twistBone == null || b.counterWeight <= 0f) continue;

                // 计算父骨相对静止姿态的增量旋转，并分解出绕本地纵轴 (+Y) 的轴向扭转分量
                Quaternion delta = Quaternion.Inverse(_restParentLocalRot[i]) * b.parentBone.localRotation;
                Quaternion twist = ExtractTwistY(delta);
                Quaternion counter = Quaternion.Slerp(Quaternion.identity, Quaternion.Inverse(twist), b.counterWeight);
                b.twistBone.localRotation = _restTwistLocalRot[i] * counter;
            }
        }

        private static Quaternion ExtractTwistY(Quaternion q)
        {
            // Swing-Twist 分解（轴 = (0, 1, 0)）：仅保留 y 与 w 分量并归一化
            float y = q.y;
            float w = q.w;
            float mag = Mathf.Sqrt(y * y + w * w);
            if (mag < 1e-5f) return Quaternion.identity;
            return new Quaternion(0f, y / mag, 0f, w / mag);
        }
    }
}
