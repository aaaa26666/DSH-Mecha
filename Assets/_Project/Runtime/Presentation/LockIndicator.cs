using UnityEngine;
using DSH.Simulation;

namespace DSH.Presentation
{
    /// <summary>
    /// 锁定指示框（`G2-8` 的人工验收要看这个；也是 `G3-4`「锁定指示与距离关联」的雏形）。
    ///
    /// 三条刻意设计：
    ///   1. 它是**画面元素**，不吃 F1 的干净运行开关 —— 判断"有没有丢锁"必须看得见，
    ///      而干净运行禁的是数值表，不是画面（同本家）。
    ///   2. 切目标时闪一下（读 `TargetLock.SwitchCount` 的变化），否则 4 帧内切完你根本看不出来。
    ///   3. 目标在相机背后（screenPos.z &lt; 0）不画 —— 否则会在屏幕上画出镜像鬼影。
    /// </summary>
    [AddComponentMenu("DSH/Lock Indicator")]
    public sealed class LockIndicator : MonoBehaviour
    {
        [SerializeField] private SimulationDriver driver;

        [SerializeField, Tooltip("留空则用 Camera.main")]
        private Camera targetCamera;

        [SerializeField, Min(8f)] private float boxSize = 46f;
        [SerializeField, Min(1f)] private float thickness = 2f;
        [SerializeField, Range(0.1f, 0.5f), Tooltip("四个角的线段占边长比例")]
        private float cornerRatio = 0.32f;

        [SerializeField] private Color lockColor = new Color(1f, 0.82f, 0.25f, 0.95f);
        [SerializeField] private Color switchFlashColor = new Color(1f, 1f, 1f, 1f);
        [SerializeField, Min(0f), Tooltip("切换后的高亮时长（秒）")]
        private float flashSeconds = 0.12f;

        private Texture2D _pixel;
        private int _lastSwitchCount = -1;
        private int _lastTarget = -1;
        private float _flashUntil;

        /// <summary>当前是否有框在画（HUD 断言/调试用）。</summary>
        public bool Visible { get; private set; }

        private void OnGUI()
        {
            Visible = false;

            if (driver == null || !driver.Ready) return;

            TargetLock lockState = driver.PlayerLock;
            if (lockState == null || !lockState.HasTarget) return;

            if (lockState.SwitchCount != _lastSwitchCount || lockState.TargetIndex != _lastTarget)
            {
                _lastSwitchCount = lockState.SwitchCount;
                _lastTarget = lockState.TargetIndex;
                _flashUntil = Time.unscaledTime + flashSeconds;
            }

            Camera cam = targetCamera != null ? targetCamera : Camera.main;
            if (cam == null) return;

            FighterSim target = driver.FighterAt(lockState.TargetIndex);
            if (target == null) return;

            SimConfig cfg = driver.World.Config;
            Vector3 chest = new Vector3(target.Position.X, target.Height + cfg.ChestHeight, target.Position.Y);
            Vector3 screenPos = cam.WorldToScreenPoint(chest);
            if (screenPos.z <= 0f) return; // 在相机背后，不画（否则出现镜像鬼影）

            float guiY = Screen.height - screenPos.y;
            var center = new Vector2(screenPos.x, guiY);
            Color color = Time.unscaledTime < _flashUntil ? switchFlashColor : lockColor;

            DrawCornerBox(center, boxSize, thickness, cornerRatio, color);
            Visible = true;
        }

        private void DrawCornerBox(Vector2 center, float size, float thick, float cornerRatio, Color color)
        {
            float half = size * 0.5f;
            float len = size * cornerRatio;

            float left = center.x - half;
            float right = center.x + half;
            float top = center.y - half;
            float bottom = center.y + half;

            Color saved = GUI.color;
            GUI.color = color;

            // 四个角，每个角两笔
            Bar(left, top, len, thick);                       // 左上 —
            Bar(left, top, thick, len);                       // 左上 |
            Bar(right - len, top, len, thick);                // 右上 —
            Bar(right - thick, top, thick, len);              // 右上 |
            Bar(left, bottom - thick, len, thick);            // 左下 —
            Bar(left, bottom - len, thick, len);              // 左下 |
            Bar(right - len, bottom - thick, len, thick);     // 右下 —
            Bar(right - thick, bottom - len, thick, len);     // 右下 |

            GUI.color = saved;
        }

        private void Bar(float x, float y, float w, float h) =>
            GUI.DrawTexture(new Rect(x, y, w, h), Pixel);

        private Texture2D Pixel
        {
            get
            {
                if (_pixel != null) return _pixel;
                _pixel = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                _pixel.SetPixel(0, 0, Color.white);
                _pixel.Apply();
                _pixel.hideFlags = HideFlags.HideAndDontSave;
                return _pixel;
            }
        }

        private void OnDestroy()
        {
            if (_pixel != null) Destroy(_pixel);
        }
    }
}
