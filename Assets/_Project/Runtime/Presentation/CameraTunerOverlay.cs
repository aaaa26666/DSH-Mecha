using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using DSH.Simulation;

namespace DSH.Presentation
{
    /// <summary>
    /// 游戏内可视化镜头微调器（纯表现层调试面板，F4 显示/隐藏）。
    ///
    /// - 全中文界面 + 每项带角标说明调节方向与视觉效果，使用系统雅黑字体避免 IMGUI 方块字。
    /// - 实时修改当前运行期 SimConfig 与 LockOnCamera.BaseFov，立刻生效。
    /// - 支持「重置默认」与「复制参数到剪贴板」，方便把调顺手的参数直接固化回 SimConfig.cs。
    /// </summary>
    [AddComponentMenu("DSH/Camera Tuner Overlay")]
    public sealed class CameraTunerOverlay : MonoBehaviour
    {
        [SerializeField] private SimulationDriver driver;
        [SerializeField] private LockOnCamera lockCamera;
        [SerializeField] private bool panelOpen = true;

        private struct Snapshot
        {
            public float baseFov;
            public float distanceScale;
            public float maxNormalPitch;
            public float anchorHeight;
            public float nearSep;
            public float farSep;
            public float nearPullMax;
            public float nearLookWeight;
            public float minDistance;
            public float yawTurnSpeed;
            public float lateralLagMax;
            public float fovKickBoost;
            public float fovKickStep;
            public float landVerticalDamp;
        }

        private Snapshot _initial;
        private bool _snapshotCaptured;
        private Vector2 _scroll;
        private float _copiedNoticeTimer;

        private Font _cjkFont;
        private Texture2D _bgTex;
        private Texture2D _cardTex;
        private Texture2D _btnTex;
        private GUIStyle _windowStyle;
        private GUIStyle _titleStyle;
        private GUIStyle _sectionStyle;
        private GUIStyle _labelStyle;
        private GUIStyle _valueStyle;
        private GUIStyle _captionStyle;
        private GUIStyle _statusStyle;
        private GUIStyle _buttonStyle;
        private GUIStyle _pillStyle;
        private bool _stylesReady;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void EnsureInstanceInPlayMode()
        {
            if (FindFirstObjectByType<CameraTunerOverlay>() != null) return;
            var existingDriver = FindFirstObjectByType<SimulationDriver>();
            if (existingDriver == null) return;
            var overlay = existingDriver.gameObject.AddComponent<CameraTunerOverlay>();
            overlay.driver = existingDriver;
            overlay.lockCamera = FindFirstObjectByType<LockOnCamera>();
        }

        private void OnDestroy()
        {
            if (_bgTex != null) Destroy(_bgTex);
            if (_cardTex != null) Destroy(_cardTex);
            if (_btnTex != null) Destroy(_btnTex);
            if (_cjkFont != null) Destroy(_cjkFont);
        }

        private void Update()
        {
            Keyboard kb = Keyboard.current;
            if (kb != null && kb.f4Key.wasPressedThisFrame)
                panelOpen = !panelOpen;

            if (_copiedNoticeTimer > 0f)
                _copiedNoticeTimer = Mathf.Max(0f, _copiedNoticeTimer - Time.unscaledDeltaTime);

            ResolveRefs();
            CaptureInitialIfNeeded();
        }

        private void ResolveRefs()
        {
            if (driver == null) driver = FindFirstObjectByType<SimulationDriver>();
            if (lockCamera == null) lockCamera = FindFirstObjectByType<LockOnCamera>();
        }

        private void CaptureInitialIfNeeded()
        {
            if (_snapshotCaptured || driver == null || !driver.Ready || lockCamera == null) return;
            SimConfig cfg = driver.World.Config;
            _initial = new Snapshot
            {
                baseFov = lockCamera.BaseFov,
                distanceScale = cfg.CameraDistanceScale,
                maxNormalPitch = cfg.CameraMaxNormalPitchDegrees,
                anchorHeight = cfg.LockCameraAnchorHeight,
                nearSep = cfg.LockCameraReferenceSeparation,
                farSep = cfg.CameraRigFarSeparation,
                nearPullMax = cfg.LockCameraNearPullMax,
                nearLookWeight = cfg.LockCameraLookAtTargetWeight,
                minDistance = cfg.LockCameraMinDistance,
                yawTurnSpeed = cfg.CameraYawTurnDegreesPerSecond,
                lateralLagMax = cfg.CameraLateralLagMax,
                fovKickBoost = cfg.CameraFovKickBoost,
                fovKickStep = cfg.CameraFovKickStep,
                landVerticalDamp = cfg.CameraLandingVerticalDamping,
            };
            _snapshotCaptured = true;
        }

        private void EnsureStyles()
        {
            if (_stylesReady) return;

            _cjkFont = Font.CreateDynamicFontFromOSFont(
                new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "PingFang SC", "Noto Sans CJK SC", "Arial" },
                13);

            _bgTex = MakeSolidTex(new Color(0.08f, 0.10f, 0.14f, 0.88f));
            _cardTex = MakeSolidTex(new Color(0.14f, 0.17f, 0.23f, 0.90f));
            _btnTex = MakeSolidTex(new Color(0.22f, 0.34f, 0.52f, 0.95f));

            _windowStyle = new GUIStyle(GUI.skin.box)
            {
                normal = { background = _bgTex },
                padding = new RectOffset(12, 12, 10, 10),
            };
            _titleStyle = new GUIStyle(GUI.skin.label)
            {
                font = _cjkFont,
                fontSize = 15,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(0.95f, 0.97f, 1f) },
            };
            _sectionStyle = new GUIStyle(GUI.skin.label)
            {
                font = _cjkFont,
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(0.48f, 0.82f, 1f) },
                margin = new RectOffset(0, 0, 8, 2),
            };
            _labelStyle = new GUIStyle(GUI.skin.label)
            {
                font = _cjkFont,
                fontSize = 13,
                normal = { textColor = Color.white },
            };
            _valueStyle = new GUIStyle(GUI.skin.label)
            {
                font = _cjkFont,
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleRight,
                normal = { textColor = new Color(1f, 0.86f, 0.42f) },
            };
            _captionStyle = new GUIStyle(GUI.skin.label)
            {
                font = _cjkFont,
                fontSize = 11,
                wordWrap = true,
                normal = { textColor = new Color(0.70f, 0.76f, 0.84f) },
                margin = new RectOffset(0, 0, 0, 6),
            };
            _statusStyle = new GUIStyle(GUI.skin.box)
            {
                font = _cjkFont,
                fontSize = 12,
                alignment = TextAnchor.MiddleLeft,
                wordWrap = true,
                normal = { background = _cardTex, textColor = new Color(0.84f, 0.95f, 0.86f) },
                padding = new RectOffset(8, 8, 5, 5),
            };
            _buttonStyle = new GUIStyle(GUI.skin.button)
            {
                font = _cjkFont,
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                normal = { background = _btnTex, textColor = Color.white },
                hover = { background = _btnTex, textColor = new Color(1f, 0.92f, 0.55f) },
                padding = new RectOffset(8, 8, 5, 5),
            };
            _pillStyle = new GUIStyle(_buttonStyle)
            {
                fontSize = 12,
                alignment = TextAnchor.MiddleCenter,
            };

            _stylesReady = true;
        }

        private static Texture2D MakeSolidTex(Color color)
        {
            var t = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            t.SetPixel(0, 0, color);
            t.Apply();
            return t;
        }

        private void OnGUI()
        {
            ResolveRefs();
            CaptureInitialIfNeeded();
            if (driver == null || !driver.Ready || lockCamera == null) return;

            EnsureStyles();

            if (!panelOpen)
            {
                Rect pill = new Rect(Screen.width - 178f, 12f, 166f, 30f);
                if (GUI.Button(pill, "镜头微调器 (F4 展开)", _pillStyle))
                    panelOpen = true;
                return;
            }

            float width = Mathf.Min(390f, Screen.width - 24f);
            float height = Mathf.Min(Screen.height - 28f, 760f);
            Rect area = new Rect(Screen.width - width - 12f, 12f, width, height);

            GUILayout.BeginArea(area, _windowStyle);

            // 顶部标题栏
            GUILayout.BeginHorizontal();
            GUILayout.Label("镜头实时微调器（F4 开关）", _titleStyle);
            if (GUILayout.Button("收起", _buttonStyle, GUILayout.Width(52f)))
                panelOpen = false;
            GUILayout.EndHorizontal();

            // 实时状态读数
            SimConfig cfg = driver.World.Config;
            float camHeight = lockCamera.transform.position.y;
            string statusText =
                $"实时读数：斜距 {lockCamera.CurrentDistance:0.00}m ｜ 俯角 {lockCamera.CurrentPitchDegrees:0.0}° ｜ 机位高 {camHeight:0.00}m\n"
                + $"构型混合(Near→Far) {lockCamera.CurrentRigBlend * 100f:0}% ｜ 当前FOV {lockCamera.EffectiveFov:0.0}°";
            GUILayout.Box(statusText, _statusStyle);

            GUILayout.Space(4f);
            _scroll = GUILayout.BeginScrollView(_scroll);

            // ─── 一、构图与视角 ───
            GUILayout.Label("一、构图与机位（直接决定角色大小与俯仰角）", _sectionStyle);

            lockCamera.BaseFov = DrawSlider(
                "基础视野 FOV", lockCamera.BaseFov, 25f, 75f, "°",
                "注：调大视野更广、角色变小且透视更强；调小画面拉近、角色占屏更大（本家约 42°–45°）。");

            cfg.CameraDistanceScale = DrawSlider(
                "臂长缩放比例", cfg.CameraDistanceScale, 0.40f, 1.30f, "x",
                "注：调大镜头整体拉远、人物变小；调小镜头贴近、人物占屏更大（当前默认 0.75x）。");

            cfg.CameraMaxNormalPitchDegrees = DrawSlider(
                "近身俯角上限", cfg.CameraMaxNormalPitchDegrees, 10f, 46f, "°",
                "注：调大近距离更偏头顶俯拍；调小更偏平视越肩（本家近距截图约 25°–27°）。");

            cfg.LockCameraAnchorHeight = DrawSlider(
                "注视点锚高度", cfg.LockCameraAnchorHeight, 0.50f, 1.80f, "m",
                "注：调大人物在画面中下移更贴底边气槽、敌机上移；调小人物更居中偏上（默认 1.15m）。");

            cfg.LockCameraReferenceSeparation = DrawSlider(
                "近身构型上限距离", cfg.LockCameraReferenceSeparation, 1f, 15f, "m",
                "注：两机小于此距离时完全保持近身俯角构型；调小可让中近距更早过渡为平视。");

            cfg.CameraRigFarSeparation = DrawSlider(
                "远距平视切换距离", cfg.CameraRigFarSeparation, Mathf.Max(cfg.LockCameraReferenceSeparation + 1f, 6f), 40f, "m",
                "注：两机大于此距离后完全进入远距平视机位；调小会让平时射击更偏低平越肩。");

            // ─── 二、近身拉远与锁定构图 ───
            GUILayout.Label("二、贴脸保护与锁定权重", _sectionStyle);

            cfg.LockCameraNearPullMax = DrawSlider(
                "贴脸额外拉远上限", cfg.LockCameraNearPullMax, 0f, 3.0f, "m",
                "注：调大在近身格斗时镜头额外后退更多方便双方入画；调至 0 则贴脸不额外拉远。");

            cfg.LockCameraLookAtTargetWeight = DrawSlider(
                "近战注视目标权重", cfg.LockCameraLookAtTargetWeight, 0f, 0.60f, "",
                "注：调大近身时镜头更偏向敌机；调小镜头更死盯自机背后（默认 0.12）。");

            cfg.LockCameraMinDistance = DrawSlider(
                "最小斜距底线", cfg.LockCameraMinDistance, 2.5f, 5.0f, "m",
                "注：硬保护底线，防止墙角或贴脸把相机顶穿角色身体（规范最低 2.5m）。");

            // ─── 三、动态手感与加速反馈 ───
            GUILayout.Label("三、转镜与加速手感", _sectionStyle);

            cfg.CameraYawTurnDegreesPerSecond = DrawSlider(
                "水平转向限速", cfg.CameraYawTurnDegreesPerSecond, 90f, 720f, "°/s",
                "注：调大绕背或切锁时镜头追得更快；调小转镜更沉稳不易甩晕（默认 240°/s）。");

            cfg.CameraLateralLagMax = DrawSlider(
                "横向弹性滞后", cfg.CameraLateralLagMax, 0f, 1.50f, "m",
                "注：调大横向 BD/Step 时角色甩向画面一侧的动态感更强；设为 0 则始终锁死在画面中轴。");

            cfg.CameraFovKickBoost = DrawSlider(
                "BD 冲刺 FOV 冲击", cfg.CameraFovKickBoost, 0f, 6.0f, "°",
                "注：调大推进加速瞬间视野外扩、速度感更冲；设为 0 则全程定焦更稳。");

            cfg.CameraFovKickStep = DrawSlider(
                "Step 闪避 FOV 冲击", cfg.CameraFovKickStep, 0f, 4.0f, "°",
                "注：调大闪避起步瞬间视野轻微张开增强节奏感；设为 0 则无变化。");

            cfg.CameraLandingVerticalDamping = DrawSlider(
                "落地垂直柔化", cfg.CameraLandingVerticalDamping, 0.02f, 0.30f, "s",
                "注：调大着地瞬间镜头下压更缓和、消除顿挫感；调小则紧贴高度变化。");

            GUILayout.EndScrollView();

            GUILayout.Space(6f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("重置默认", _buttonStyle, GUILayout.Width(86f)))
                ResetToInitial();

            if (GUILayout.Button("复制参数到剪贴板", _buttonStyle))
            {
                CopyCurrentPresetToClipboard();
                _copiedNoticeTimer = 2.5f;
            }
            GUILayout.EndHorizontal();

            if (_copiedNoticeTimer > 0f)
                GUILayout.Label("已复制到剪贴板！直接粘贴发给我即可固化进 SimConfig。", _captionStyle);

            GUILayout.EndArea();
        }

        private float DrawSlider(string label, float value, float min, float max, string unit, string caption)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, _labelStyle);
            string formatted = string.IsNullOrEmpty(unit) ? $"{value:0.00}" : $"{value:0.00}{unit}";
            GUILayout.Label(formatted, _valueStyle, GUILayout.Width(76f));
            GUILayout.EndHorizontal();

            float next = GUILayout.HorizontalSlider(value, min, max);
            GUILayout.Label(caption, _captionStyle);
            return next;
        }

        private void ResetToInitial()
        {
            if (!_snapshotCaptured || driver == null || !driver.Ready || lockCamera == null) return;
            SimConfig cfg = driver.World.Config;
            lockCamera.BaseFov = _initial.baseFov;
            cfg.CameraDistanceScale = _initial.distanceScale;
            cfg.CameraMaxNormalPitchDegrees = _initial.maxNormalPitch;
            cfg.LockCameraAnchorHeight = _initial.anchorHeight;
            cfg.LockCameraReferenceSeparation = _initial.nearSep;
            cfg.CameraRigFarSeparation = _initial.farSep;
            cfg.LockCameraNearPullMax = _initial.nearPullMax;
            cfg.LockCameraLookAtTargetWeight = _initial.nearLookWeight;
            cfg.LockCameraMinDistance = _initial.minDistance;
            cfg.CameraYawTurnDegreesPerSecond = _initial.yawTurnSpeed;
            cfg.CameraLateralLagMax = _initial.lateralLagMax;
            cfg.CameraFovKickBoost = _initial.fovKickBoost;
            cfg.CameraFovKickStep = _initial.fovKickStep;
            cfg.CameraLandingVerticalDamping = _initial.landVerticalDamp;
        }

        private void CopyCurrentPresetToClipboard()
        {
            if (driver == null || !driver.Ready || lockCamera == null) return;
            SimConfig cfg = driver.World.Config;
            var sb = new StringBuilder();
            sb.AppendLine("// DSH-Mecha 镜头实机微调参数（游戏内微调器导出）");
            sb.AppendLine($"MainCamera.fieldOfView = {lockCamera.BaseFov:0.0}f;");
            sb.AppendLine($"CameraDistanceScale = {cfg.CameraDistanceScale:0.00}f;");
            sb.AppendLine($"CameraMaxNormalPitchDegrees = {cfg.CameraMaxNormalPitchDegrees:0.0}f;");
            sb.AppendLine($"LockCameraAnchorHeight = {cfg.LockCameraAnchorHeight:0.00}f;");
            sb.AppendLine($"LockCameraReferenceSeparation = {cfg.LockCameraReferenceSeparation:0.0}f;");
            sb.AppendLine($"CameraRigFarSeparation = {cfg.CameraRigFarSeparation:0.0}f;");
            sb.AppendLine($"LockCameraNearPullMax = {cfg.LockCameraNearPullMax:0.00}f;");
            sb.AppendLine($"LockCameraLookAtTargetWeight = {cfg.LockCameraLookAtTargetWeight:0.00}f;");
            sb.AppendLine($"LockCameraMinDistance = {cfg.LockCameraMinDistance:0.00}f;");
            sb.AppendLine($"CameraYawTurnDegreesPerSecond = {cfg.CameraYawTurnDegreesPerSecond:0.0}f;");
            sb.AppendLine($"CameraLateralLagMax = {cfg.CameraLateralLagMax:0.00}f;");
            sb.AppendLine($"CameraFovKickBoost = {cfg.CameraFovKickBoost:0.00}f;");
            sb.AppendLine($"CameraFovKickStep = {cfg.CameraFovKickStep:0.00}f;");
            sb.AppendLine($"CameraLandingVerticalDamping = {cfg.CameraLandingVerticalDamping:0.00}f;");
            GUIUtility.systemCopyBuffer = sb.ToString();
            Debug.Log("[DSH-CameraTuner] 已复制当前镜头参数到剪贴板：\n" + sb);
        }
    }
}
