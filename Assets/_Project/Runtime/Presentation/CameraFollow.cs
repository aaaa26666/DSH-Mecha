using UnityEngine;

namespace DSH.Presentation
{
    /// <summary>
    /// 第三人称跟随相机。按 §5.4 的相机规则：SmoothDamp 维护距离、最小 2.5m、位置连续不弹跳。
    ///
    /// 现状（阶段 2 增量 2）：**主相机用的是 `LockOnCamera`** —— 锁定时它自己解算机位，
    /// 无锁定时内部退回的正是这里这套"背后跟随"的公式。本组件保留为独立工具（例如观战视角、
    /// 或只想跟一个物体而不接模拟层时用），场景生成器不再挂它。
    /// </summary>
    [AddComponentMenu("DSH/Camera Follow")]
    public sealed class CameraFollow : MonoBehaviour
    {
        [SerializeField] private Transform target;

        [SerializeField, Min(2.5f), Tooltip("S8：最小 2.5m，禁止贴脸弹跳")]
        private float distance = 8f;

        [SerializeField, Min(0f)] private float height = 4f;

        [SerializeField, Min(0f), Tooltip("SmoothDamp 平滑时间（秒）")]
        private float smoothTime = 0.22f;

        [SerializeField, Tooltip("看向点的抬高量，避免只看到地面")]
        private float lookAtHeight = 1.2f;

        private Vector3 _velocity;

        public void SetTarget(Transform t) => target = t;

        private void LateUpdate()
        {
            if (target == null) return;

            float d = Mathf.Max(distance, 2.5f);
            Vector3 desired = target.position - target.forward * d + Vector3.up * height;

            transform.position = Vector3.SmoothDamp(transform.position, desired, ref _velocity, smoothTime);
            transform.LookAt(target.position + Vector3.up * lookAtHeight);
        }
    }
}
