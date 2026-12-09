using System;
using System.Collections.Generic;
using UnityEngine;

namespace DSH.Presentation
{
    /// <summary>
    /// 披风 / 发束 / 裙摆次级骨骼物理驱动（纯表现层，严格遵循 C1 与 GM-3 / C14）：
    ///   - 采用临界阻尼（SmoothDamp，ζ = 1.0）追踪目标风向/重力方向，彻底消除欠阻尼 Verlet 产生的"果冻 Q 弹"回弹。
    ///   - 从根骨到末端平滑递增响应滞后（根部先动、末端跟波），自然形成有重量的丝带/披风波浪。
    ///   - 零 PhysX Collider、零 Rigidbody、零 Unity Cloth 模拟、零模拟层回写。
    /// </summary>
    [AddComponentMenu("DSH/Secondary Spring Bone Driver")]
    public sealed class SecondarySpringBoneDriver : MonoBehaviour
    {
        [Serializable]
        public sealed class SpringChain
        {
            public string name;
            public Transform[] bones = Array.Empty<Transform>();
            [Range(0.02f, 0.40f), Tooltip("根骨跟随平滑时间（秒）：越小跟得越紧，越大越柔顺")]
            public float rootSmoothTime = 0.08f;
            [Range(0.04f, 0.50f), Tooltip("末端骨跟随平滑时间（秒）：大于根骨即可产生从根到梢的波浪滞后")]
            public float tipSmoothTime = 0.20f;
            [Range(0f, 1.5f), Tooltip("重力下垂权重")]
            public float gravityWeight = 0.28f;
            [Range(0f, 1.5f), Tooltip("移动风阻权重（BD/跑动时向后拉直的幅度）")]
            public float windWeight = 0.65f;
            [Range(5f, 70f), Tooltip("根骨最大偏转角（度）")]
            public float rootMaxAngleDegrees = 34f;
            [Range(5f, 70f), Tooltip("末端骨相对父骨最大偏转角（度）")]
            public float tipMaxAngleDegrees = 20f;
            public float leafLength = 0.14f;
            public bool collideBodySpheres = false;
        }

        [SerializeField] private SpringChain[] chains = Array.Empty<SpringChain>();
        [SerializeField, Tooltip("待机微风幅值（轻微呼吸飘动，不晃飞）")]
        private float ambientWindAmplitude = 0.10f;

        private struct NodeState
        {
            public Quaternion restLocalRot;
            public Vector3 localAxis;
            public float length;
            public Vector3 currDir;
            public Vector3 dirVelocity;
        }

        private NodeState[][] _states;
        private Transform _chest;
        private Transform _hips;
        private Vector3 _prevRootPos;
        private bool _initialized;

        public SpringChain[] Chains => chains;

        private void Awake()
        {
            if (chains == null || chains.Length == 0) AutoBindDefaultChains();
        }

        private void Start()
        {
            InitializeRuntimeState();
        }

        /// <summary>按标准命名前缀自动发现并绑定披风 / 发束 / 裙摆 7 条次级骨链。</summary>
        public void AutoBindDefaultChains()
        {
            var found = new List<SpringChain>();
            Transform[] all = GetComponentsInChildren<Transform>(true);

            // 披风：根部解锁 34° 带动整条丝带摆动，末端 20° 临界阻尼跟波（无 Q 弹）
            TryAddChain(found, all, "Cape_L", 5, rootSmooth: 0.08f, tipSmooth: 0.21f, grav: 0.26f, wind: 0.72f, rootMaxAngle: 34f, tipMaxAngle: 20f, leafLen: 0.18f, collide: true);
            TryAddChain(found, all, "Cape_R", 5, rootSmooth: 0.08f, tipSmooth: 0.21f, grav: 0.26f, wind: 0.72f, rootMaxAngle: 34f, tipMaxAngle: 20f, leafLen: 0.18f, collide: true);

            // 发束：轻快紧凑，防穿模
            TryAddChain(found, all, "Hair_L", 2, rootSmooth: 0.06f, tipSmooth: 0.12f, grav: 0.15f, wind: 0.35f, rootMaxAngle: 16f, tipMaxAngle: 14f, leafLen: 0.08f, collide: false);
            TryAddChain(found, all, "Hair_R", 2, rootSmooth: 0.06f, tipSmooth: 0.12f, grav: 0.15f, wind: 0.35f, rootMaxAngle: 16f, tipMaxAngle: 14f, leafLen: 0.08f, collide: false);
            TryAddChain(found, all, "Hair_Back", 2, rootSmooth: 0.06f, tipSmooth: 0.14f, grav: 0.18f, wind: 0.40f, rootMaxAngle: 18f, tipMaxAngle: 16f, leafLen: 0.09f, collide: false);

            // 侧腰裙翼：有分量、不穿大腿
            TryAddChain(found, all, "Skirt_L", 2, rootSmooth: 0.07f, tipSmooth: 0.14f, grav: 0.20f, wind: 0.38f, rootMaxAngle: 20f, tipMaxAngle: 15f, leafLen: 0.12f, collide: true);
            TryAddChain(found, all, "Skirt_R", 2, rootSmooth: 0.07f, tipSmooth: 0.14f, grav: 0.20f, wind: 0.38f, rootMaxAngle: 20f, tipMaxAngle: 15f, leafLen: 0.12f, collide: true);

            chains = found.ToArray();
        }

        private static void TryAddChain(
            List<SpringChain> target,
            Transform[] all,
            string prefix,
            int maxCount,
            float rootSmooth,
            float tipSmooth,
            float grav,
            float wind,
            float rootMaxAngle,
            float tipMaxAngle,
            float leafLen,
            bool collide)
        {
            var list = new List<Transform>(maxCount);
            for (int idx = 1; idx <= maxCount; idx++)
            {
                string boneName = $"{prefix}_{idx:00}";
                Transform match = null;
                foreach (Transform t in all)
                {
                    if (t.name == boneName)
                    {
                        match = t;
                        break;
                    }
                }
                if (match != null) list.Add(match);
            }

            if (list.Count == 0) return;
            target.Add(new SpringChain
            {
                name = prefix,
                bones = list.ToArray(),
                rootSmoothTime = rootSmooth,
                tipSmoothTime = tipSmooth,
                gravityWeight = grav,
                windWeight = wind,
                rootMaxAngleDegrees = rootMaxAngle,
                tipMaxAngleDegrees = tipMaxAngle,
                leafLength = leafLen,
                collideBodySpheres = collide,
            });
        }

        private void InitializeRuntimeState()
        {
            if (chains == null || chains.Length == 0) AutoBindDefaultChains();

            foreach (Transform t in GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "Chest") _chest = t;
                else if (t.name == "Hips") _hips = t;
            }

            _states = new NodeState[chains.Length][];
            for (int c = 0; c < chains.Length; c++)
            {
                Transform[] bones = chains[c].bones;
                _states[c] = new NodeState[bones.Length];
                for (int i = 0; i < bones.Length; i++)
                {
                    Transform b = bones[i];
                    if (b == null) continue;

                    Vector3 localAxis = Vector3.up;
                    float len = chains[c].leafLength;
                    if (i + 1 < bones.Length && bones[i + 1] != null)
                    {
                        Vector3 toNextWorld = bones[i + 1].position - b.position;
                        float worldLen = toNextWorld.magnitude;
                        if (worldLen > 1e-4f)
                        {
                            len = worldLen;
                            localAxis = (Quaternion.Inverse(b.rotation) * toNextWorld).normalized;
                        }
                    }

                    Vector3 initDir = (b.rotation * localAxis).normalized;
                    _states[c][i] = new NodeState
                    {
                        restLocalRot = b.localRotation,
                        localAxis = localAxis,
                        length = len,
                        currDir = initDir,
                        dirVelocity = Vector3.zero,
                    };
                }
            }

            _prevRootPos = transform.position;
            _initialized = true;
        }

        private void LateUpdate()
        {
            if (!_initialized) InitializeRuntimeState();
            if (chains == null || _states == null) return;

            float dt = Mathf.Clamp(Time.deltaTime, 0.0001f, 0.0333f);
            Vector3 rootPos = transform.position;
            Vector3 rootDelta = rootPos - _prevRootPos;
            _prevRootPos = rootPos;

            if (rootDelta.sqrMagnitude > 9f)
            {
                SnapAllToCurrentPose();
                return;
            }

            // 归一化风阻方向（0..1 随速度平滑爬升，15m/s 达到满风阻，BD 22m/s 不爆冲）
            Vector3 rootVel = rootDelta / dt;
            float speed = rootVel.magnitude;
            float speedRatio = Mathf.Clamp01(speed / 15f);
            Vector3 windDir = speed > 0.25f ? (-rootVel / speed) * speedRatio : Vector3.zero;
            float time = Time.time;

            for (int c = 0; c < chains.Length; c++)
            {
                SpringChain chain = chains[c];
                Transform[] bones = chain.bones;
                NodeState[] nodes = _states[c];
                if (bones == null || nodes == null) continue;

                int count = bones.Length;
                float phase = c * 1.37f;

                for (int i = 0; i < count; i++)
                {
                    Transform bone = bones[i];
                    if (bone == null || bone.parent == null) continue;

                    NodeState st = nodes[i];
                    float frac = count > 1 ? (float)i / (count - 1) : 0f;

                    Quaternion parentRot = bone.parent.rotation;
                    Quaternion baseWorldRot = parentRot * st.restLocalRot;
                    Vector3 restDir = (baseWorldRot * st.localAxis).normalized;

                    // 待机微风沿链条做相位延迟（行波感）
                    float wavePhase = time * 2.1f + phase - frac * 1.4f;
                    Vector3 breeze = (transform.right * Mathf.Sin(wavePhase) + (-transform.forward) * Mathf.Cos(wavePhase * 0.7f))
                                     * (ambientWindAmplitude * (0.35f + 0.65f * frac));

                    // 目标方向 = 静止姿态 + 重力下垂 + 高速风阻 + 轻柔微风
                    Vector3 desired = restDir
                                      + Vector3.down * (chain.gravityWeight * (0.5f + 0.5f * frac))
                                      + windDir * (chain.windWeight * (0.65f + 0.35f * frac))
                                      + breeze;
                    if (desired.sqrMagnitude < 1e-6f) desired = restDir;
                    else desired.Normalize();

                    // 临界阻尼平滑追踪（无欠阻尼果冻回弹！根骨响应快、末端响应慢形成自然拖尾波）
                    float smoothTime = Mathf.Lerp(chain.rootSmoothTime, chain.tipSmoothTime, frac);
                    Vector3 smoothed = Vector3.SmoothDamp(st.currDir, desired, ref st.dirVelocity, smoothTime, 12f, dt);
                    if (smoothed.sqrMagnitude < 1e-6f) smoothed = restDir;
                    else smoothed.Normalize();

                    // 躯干防穿模（仅对中后段 i >= 1 生效，且球心略偏前，绝不卡死脖子处的根骨 Cape_01！）
                    if (chain.collideBodySpheres && i >= 1)
                    {
                        float scale = transform.lossyScale.y;
                        float segLen = st.length * scale;
                        Vector3 tipWorld = bone.position + smoothed * segLen;
                        tipWorld = PushOutOfOffsetSphere(tipWorld, _chest, Vector3.forward * (0.06f * scale), 0.16f * scale);
                        tipWorld = PushOutOfOffsetSphere(tipWorld, _hips, Vector3.forward * (0.04f * scale), 0.15f * scale);
                        Vector3 pushedDir = tipWorld - bone.position;
                        if (pushedDir.sqrMagnitude > 1e-6f) smoothed = pushedDir.normalized;
                    }

                    // 角度上限：根骨 34° 允许整片披风从脖子处自然摆起，末端 20° 防止折角打结
                    float maxAngle = Mathf.Lerp(chain.rootMaxAngleDegrees, chain.tipMaxAngleDegrees, frac);
                    float angle = Vector3.Angle(restDir, smoothed);
                    if (angle > maxAngle)
                    {
                        smoothed = Vector3.Slerp(restDir, smoothed, maxAngle / angle).normalized;
                    }

                    st.currDir = smoothed;
                    nodes[i] = st;

                    bone.rotation = Quaternion.FromToRotation(restDir, smoothed) * baseWorldRot;
                }
            }
        }

        private void SnapAllToCurrentPose()
        {
            for (int c = 0; c < chains.Length; c++)
            {
                Transform[] bones = chains[c].bones;
                NodeState[] nodes = _states[c];
                for (int i = 0; i < bones.Length; i++)
                {
                    if (bones[i] == null) continue;
                    NodeState st = nodes[i];
                    st.currDir = (bones[i].rotation * st.localAxis).normalized;
                    st.dirVelocity = Vector3.zero;
                    nodes[i] = st;
                }
            }
        }

        private static Vector3 PushOutOfOffsetSphere(Vector3 point, Transform centerTransform, Vector3 localOffset, float radius)
        {
            if (centerTransform == null) return point;
            Vector3 center = centerTransform.TransformPoint(localOffset);
            Vector3 diff = point - center;
            float sqr = diff.sqrMagnitude;
            if (sqr < radius * radius && sqr > 1e-8f)
            {
                return center + diff.normalized * radius;
            }
            return point;
        }
    }
}
