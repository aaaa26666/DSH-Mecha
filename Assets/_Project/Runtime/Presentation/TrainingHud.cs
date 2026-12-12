using UnityEngine;
using UnityEngine.InputSystem;
using DSH.Simulation;

namespace DSH.Presentation
{
    /// <summary>
    /// 训练 HUD（阶段 2 交付物）：帧数据进度、判定状态、按键缓冲、气槽。
    ///
    /// 干净运行开关（§5.5）：F1 一键隐藏全部数值，只留画面。
    /// `G2-2` / `G2-3` / `G2-6` 的主观部分**必须**在干净运行下判断 —— 开着数值表判断等于没判断。
    ///
    /// 这里读 Input System 只是为了一个调试热键，不参与 S3 操作规格（手柄操作不依赖它）。
    /// 文本用英文，避免 IMGUI 默认字体缺中文字形导致方块。
    /// </summary>
    [AddComponentMenu("DSH/Training HUD")]
    public sealed class TrainingHud : MonoBehaviour
    {
        [SerializeField] private SimulationDriver driver;

        [SerializeField, Tooltip("是否显示数值 HUD（F1 切换）。干净运行时必须关掉。")]
        private bool showNumbers = true;

        [SerializeField, Tooltip("是否显示底部街霸6风格帧数表（F3 切换；F1 干净运行会一并隐藏）。")]
        private bool showFrameMeter = true;

        [SerializeField] private int fontSize = 14;

        private const int MeterCapacity = 60;

        private enum FrameCellKind : byte
        {
            Idle = 0,
            Startup,
            Active,
            Recovery,
            RecoveryCancel,
            Stun,
            Guard,
            BoostDash,
            DashEnd,
            RainbowStep,
            StepInvuln,
            Step,
            Hitstop,
            Airborne,
        }

        private readonly FrameCellKind[] _p1Cells = new FrameCellKind[MeterCapacity];
        private readonly FrameCellKind[] _p2Cells = new FrameCellKind[MeterCapacity];
        private int _meterCount;
        private int _meterCursor;
        private bool _meterFrozen = true;
        private int _lastRecordedTick = -1;
        private string _lastMoveSummary = "-";
        private int _lastAdvantage;

        private GUIStyle _style;
        private GUIStyle _meterHeaderStyle;
        private GUIStyle _meterTinyStyle;
        private Texture2D _pixel;
        private LockOnCamera _camera;

        public bool CleanRun => !showNumbers;

        private void OnDestroy()
        {
            if (_pixel != null) Destroy(_pixel);
        }

        private void Update()
        {
            Keyboard kb = Keyboard.current;
            if (kb != null && kb.f2Key.wasPressedThisFrame && driver != null && driver.Dummy != null)
                driver.CycleDummyMode();
            if (kb != null && kb.f3Key.wasPressedThisFrame)
                showFrameMeter = !showFrameMeter;
            if (kb != null && kb.f1Key.wasPressedThisFrame)
            {
                showNumbers = !showNumbers;
                Debug.Log("[DSH] 干净运行： " + (!showNumbers ? "ON（数值 HUD 已隐藏）" : "OFF（数值 HUD 显示）"));
            }
        }

        private void LateUpdate()
        {
            if (driver == null || !driver.Ready) return;
            if (driver.Tick == _lastRecordedTick) return;

            int deltaTicks = _lastRecordedTick < 0 ? 1 : Mathf.Clamp(driver.Tick - _lastRecordedTick, 1, 8);
            _lastRecordedTick = driver.Tick;

            FighterSim p1 = driver.Player;
            FighterSim p2 = ResolveMeterOpponent();
            FrameCellKind c1 = ClassifyFighter(p1);
            FrameCellKind c2 = ClassifyFighter(p2);

            bool activeNow = c1 != FrameCellKind.Idle || c2 != FrameCellKind.Idle;
            if (activeNow)
            {
                if (_meterFrozen)
                {
                    ClearFrameMeter();
                    _meterFrozen = false;
                }

                for (int i = 0; i < deltaTicks; i++)
                {
                    _p1Cells[_meterCursor] = c1;
                    _p2Cells[_meterCursor] = c2;
                    _meterCursor = (_meterCursor + 1) % MeterCapacity;
                    if (_meterCount < MeterCapacity) _meterCount++;
                }

                if (p1 != null && p1.Move != null)
                {
                    MoveRow r = p1.Move.Row;
                    _lastMoveSummary = r.Id.ToUpperInvariant()
                        + "  S:" + r.Startup + " A:" + r.Active + " R:" + r.Recovery
                        + " (Total " + r.TotalFrames + "F, Cancel:" + r.CancelFrom + "F)";
                }

                int p1Rem = RemainingBusyFrames(p1);
                int p2Rem = RemainingBusyFrames(p2);
                if (p1Rem > 0 || p2Rem > 0) _lastAdvantage = p2Rem - p1Rem;
            }
            else if (!_meterFrozen)
            {
                _meterFrozen = true;
            }
        }

        private FighterSim ResolveMeterOpponent()
        {
            TargetLock lk = driver.PlayerLock;
            if (lk != null && lk.HasTarget)
            {
                FighterSim locked = driver.FighterAt(lk.TargetIndex);
                if (locked != null) return locked;
            }
            return driver.Dummy;
        }

        private void ClearFrameMeter()
        {
            for (int i = 0; i < MeterCapacity; i++)
            {
                _p1Cells[i] = FrameCellKind.Idle;
                _p2Cells[i] = FrameCellKind.Idle;
            }
            _meterCount = 0;
            _meterCursor = 0;
        }

        private static FrameCellKind ClassifyFighter(FighterSim f)
        {
            if (f == null || !f.Alive) return FrameCellKind.Idle;
            if (f.HitstopFrames > 0) return FrameCellKind.Hitstop;

            switch (f.State)
            {
                case FighterState.Attack:
                    if (f.Move == null) return FrameCellKind.Recovery;
                    if (f.Move.HasHitbox || f.Move.Phase == MovePhase.Active) return FrameCellKind.Active;
                    if (f.Move.Phase == MovePhase.Startup) return FrameCellKind.Startup;
                    return f.Move.CancelWindowOpen ? FrameCellKind.RecoveryCancel : FrameCellKind.Recovery;
                case FighterState.Hitstun:
                case FighterState.Down:
                case FighterState.Land:
                    return FrameCellKind.Stun;
                case FighterState.Guard:
                    return FrameCellKind.Guard;
                case FighterState.BoostDash:
                case FighterState.Boost:
                    return FrameCellKind.BoostDash;
                case FighterState.DashEnd:
                    return FrameCellKind.DashEnd;
                case FighterState.Step:
                    if (f.IsRainbowStep) return FrameCellKind.RainbowStep;
                    return f.Invulnerable ? FrameCellKind.StepInvuln : FrameCellKind.Step;
                case FighterState.Jump:
                case FighterState.Fall:
                    return FrameCellKind.Airborne;
                default:
                    return FrameCellKind.Idle;
            }
        }

        private static int RemainingBusyFrames(FighterSim f)
        {
            if (f == null || !f.Alive) return 0;
            int stop = f.HitstopFrames;
            if (f.State == FighterState.Attack && f.Move != null)
                return stop + Mathf.Max(0, f.Move.Row.TotalFrames - f.Move.Frame);
            if (f.State == FighterState.Hitstun) return stop + Mathf.Max(0, f.HitstunFrames);
            if (f.State == FighterState.Down) return stop + Mathf.Max(0, f.DownFrames);
            return stop;
        }

        private void OnGUI()
        {
            if (!showNumbers) return;
            if (driver == null || !driver.Ready)
            {
                GUI.Label(new Rect(10, 10, 400, 24), "DSH: driver not ready", Style);
                return;
            }

            FighterSim p = driver.Player;
            FighterSim d = driver.Dummy;

            float y = 8f;
            const float lh = 18f;

            y = Line(ref y, lh, "tick " + driver.Tick + "   fps(f) " + driver.Clock.Alpha.ToString("0.00"));
            y = Line(ref y, lh, "clean-run (F1): " + (showNumbers ? "OFF" : "ON"));
            y = Line(ref y, lh, "-- player -----------------------------");
            y = Line(ref y, lh, "state " + FighterStates.ToDisplayName(p.State) + "  f" + p.StateFrame);
            y = Line(ref y, lh, "boost " + p.Boost.Current.ToString("0.0") + " / " + p.Boost.Max.ToString("0")
                                 + (p.Boost.Overheated ? "  OVERHEAT" : ""));
            y = Line(ref y, lh, "pos (" + p.Position.X.ToString("0.00") + ", " + p.Position.Y.ToString("0.00")
                                 + ", h " + p.Height.ToString("0.00") + ")");
            y = Line(ref y, lh, "hits " + p.HitsLanded + "   damage " + p.DamageDealt + "   blocks " + p.Blocks);
            y = Line(ref y, lh, "dodge streak " + p.ConsecutiveDodges + "   hit > BD " + p.HitToBoostCancels
                                 + "   hit > Step " + p.HitToStepCancels + "   rainbow " + p.RainbowCount);
            y = Line(ref y, lh, "buffer " + (p.HasBufferedInput ? "PENDING" : "-")
                                 + "   invuln " + (p.Invulnerable ? "Y" : "N"));

            // 各向 BD（PRIV-ANCHOR §2）：方向组是**动画选动作**的依据，方向与机体朝向分开。
            // 上机验收要看的就是这两行 —— BD 往哪飞 ≠ 机体朝哪，锁定期尤其明显。
            y = Line(ref y, lh, "bd dir " + p.DashDirection
                                 + "  grp " + p.CurrentDashGroup
                                 + "  dashFacing " + MechMath.RadiansToDegrees(p.DashFacing).ToString("0")
                                 + "  facing " + MechMath.RadiansToDegrees(p.Facing).ToString("0")
                                 + "  backStreak " + p.BackDashStreak);

            if (p.Move != null)
            {
                MoveRuntime m = p.Move;
                y = Line(ref y, lh, "move " + m.Row.Id + "  frame " + m.Frame + "/" + m.Row.TotalFrames
                                     + "  [" + m.Phase + "]"
                                     + (m.HasHitbox ? "  HITBOX" : "")
                                     + (m.CancelWindowOpen ? "  CANCEL" : ""));
            }
            else
            {
                y = Line(ref y, lh, "move -");
            }

            if (p.Moves != null)
            {
                for (int i = 0; i < p.Moves.Rows.Count; i++)
                {
                    MoveRow mr = p.Moves.Rows[i];
                    if (mr.Ammo <= 0) continue;
                    string reloadInfo = mr.Reload > 0
                        ? "  reload " + p.ReloadProgressOf(mr.Id) + "/" + mr.Reload + "F"
                        : "";
                    y = Line(ref y, lh, "ammo " + mr.Id + "  " + p.AmmoOf(mr.Id) + "/" + mr.Ammo + reloadInfo);
                }
            }

            y = Line(ref y, lh, "-- dummy (F2): " + driver.CurrentDummyMode + " --");
            y = Line(ref y, lh, "state " + (d == null ? "-" : FighterStates.ToDisplayName(d.State)
                                 + "  boost " + d.Boost.Current.ToString("0.0")));

            y = Line(ref y, lh, "-- lock (G2-8) -------------------------");
            TargetLock lockState = driver.PlayerLock;
            if (lockState == null)
            {
                y = Line(ref y, lh, "lock OFF (enableLockOn = false)");
            }
            else if (!lockState.HasTarget)
            {
                y = Line(ref y, lh, "no target  (sw " + lockState.SwitchCount + "  lost " + lockState.LossCount + ")");
            }
            else
            {
                FighterSim locked = driver.FighterAt(lockState.TargetIndex);
                string who = locked == null
                    ? "?"
                    : FighterStates.ToDisplayName(locked.State) + (locked.Alive ? "" : " DEAD");
                y = Line(ref y, lh, "target #" + lockState.TargetIndex + "  " + who);
                y = Line(ref y, lh, "switch(manual) " + lockState.SwitchCount
                                     + "   auto(death only) " + lockState.LossCount
                                     + "   occluded " + lockState.OccludedStreak + "F(info)");
            }

            if (_camera == null) _camera = FindFirstObjectByType<LockOnCamera>();
            if (_camera != null)
            {
                y = Line(ref y, lh, "-- camera feel (PRIV-ANCHOR) -----------");
                y = Line(ref y, lh, "dist " + _camera.CurrentDistance.ToString("0.00") + "m"
                                     + (_camera.HasLockTarget ? "  LOCK" : "  FREE")
                                     + "   tier " + _camera.CurrentTier);
                // 上机验收用（PRIV-ANCHOR §8 第 5/6 项）：滚转应 ≤5° 且冲刺结束后延迟才回正，
                // 注视权重近战 ~0.12、远战升到 0.75。干净运行时这一整块随 F1 一起消失。
                y = Line(ref y, lh, "roll " + _camera.CurrentRoll.ToString("0.0") + "deg"
                                     + "   lookAt w " + _camera.CurrentLookAtWeight.ToString("0.00")
                                     + "   rig " + _camera.CurrentRigBlend.ToString("0.00"));
                y = Line(ref y, lh, "moveCam (F5): " + (_camera.EnableMoveCamera ? "ON" : "OFF")
                                     + "   stage " + _camera.CurrentMoveCameraStage
                                     + "   w " + _camera.MoveCameraWeight.ToString("0.00")
                                     + "   fov " + _camera.EffectiveFov.ToString("0.0"));
            }

            if (showFrameMeter) DrawFrameMeter(p, ResolveMeterOpponent());
        }

        private void DrawFrameMeter(FighterSim p1, FighterSim p2)
        {
            const float cellW = 11f;
            const float cellGap = 1f;
            const float rowH = 18f;
            const float labelW = 36f;
            const float pad = 10f;

            float cellsTotalW = MeterCapacity * (cellW + cellGap);
            float panelW = Mathf.Min(Screen.width - 20f, labelW + cellsTotalW + pad * 2f);
            float panelH = 106f;
            float x0 = (Screen.width - panelW) * 0.5f;
            float y0 = Screen.height - panelH - 12f;

            // 半透明深色底板
            DrawRect(new Rect(x0, y0, panelW, panelH), new Color(0.06f, 0.08f, 0.12f, 0.84f));

            // 顶行：当前帧状态 + 招式 S/A/R + 实时帧差
            string livePhase = p1.Move != null
                ? p1.Move.Row.Id.ToUpperInvariant() + " " + p1.Move.Frame + "/" + p1.Move.Row.TotalFrames
                  + " [" + p1.Move.Phase + (p1.Move.CancelWindowOpen ? "+CANCEL" : "") + (p1.Move.AllowsRainbow ? "+RAINBOW" : "") + "]"
                : (p1.IsRainbowStep ? "RAINBOW STEP" : FighterStates.ToDisplayName(p1.State)) + " f" + p1.StateFrame;

            string advStr = _lastAdvantage > 0 ? ("+" + _lastAdvantage + "F") : (_lastAdvantage + "F");
            string header = "FRAME METER (F3)   NOW: " + livePhase
                + "   |   LAST: " + _lastMoveSummary
                + "   |   ADV: " + advStr
                + (_meterFrozen ? "  [HOLD]" : "  [LIVE]");
            GUI.Label(new Rect(x0 + pad, y0 + 5f, panelW - pad * 2f, 18f), header, MeterHeaderStyle);

            // 双轨 60F 格子
            float barX = x0 + pad + labelW;
            float row1Y = y0 + 28f;
            float row2Y = row1Y + rowH + 6f;

            GUI.Label(new Rect(x0 + pad, row1Y, labelW, rowH), "P1", MeterHeaderStyle);
            GUI.Label(new Rect(x0 + pad, row2Y, labelW, rowH), "P2", MeterHeaderStyle);

            int activeIdx = _meterCount > 0 ? (_meterCursor + MeterCapacity - 1) % MeterCapacity : -1;
            float availW = panelW - pad * 2f - labelW;
            float stepW = availW / MeterCapacity;
            float drawW = Mathf.Max(2f, stepW - 1f);

            for (int i = 0; i < MeterCapacity; i++)
            {
                float cx = barX + i * stepW;
                DrawFrameCell(new Rect(cx, row1Y, drawW, rowH), _p1Cells[i], i == activeIdx && !_meterFrozen);
                DrawFrameCell(new Rect(cx, row2Y, drawW, rowH), _p2Cells[i], i == activeIdx && !_meterFrozen);

                // 每 5 帧画刻度数字
                if ((i + 1) % 5 == 0)
                {
                    GUI.Label(new Rect(cx - 4f, row2Y + rowH + 1f, 22f, 14f), (i + 1).ToString(), MeterTinyStyle);
                }
            }

            // 底部配色图例
            float legY = y0 + panelH - 19f;
            DrawLegendItem(x0 + pad, legY, ColorForCell(FrameCellKind.Startup), "Start");
            DrawLegendItem(x0 + pad + 62f, legY, ColorForCell(FrameCellKind.Active), "Active");
            DrawLegendItem(x0 + pad + 128f, legY, ColorForCell(FrameCellKind.Recovery), "Recov");
            DrawLegendItem(x0 + pad + 194f, legY, ColorForCell(FrameCellKind.RecoveryCancel), "Cancel");
            DrawLegendItem(x0 + pad + 266f, legY, ColorForCell(FrameCellKind.Stun), "Stun/Land");
            DrawLegendItem(x0 + pad + 356f, legY, ColorForCell(FrameCellKind.Guard), "Guard");
            DrawLegendItem(x0 + pad + 422f, legY, ColorForCell(FrameCellKind.BoostDash), "BD");
            DrawLegendItem(x0 + pad + 468f, legY, ColorForCell(FrameCellKind.StepInvuln), "StepInv");
            DrawLegendItem(x0 + pad + 542f, legY, ColorForCell(FrameCellKind.Hitstop), "Hitstop");
        }

        private void DrawFrameCell(Rect r, FrameCellKind kind, bool isCursor)
        {
            DrawRect(r, ColorForCell(kind));
            if (kind == FrameCellKind.RecoveryCancel)
                DrawRect(new Rect(r.x, r.y, r.width, 3f), new Color(1f, 0.94f, 0.35f, 1f));
            if (isCursor)
                DrawRect(new Rect(r.x, r.y - 2f, r.width, 2f), Color.white);
        }

        private void DrawLegendItem(float x, float y, Color color, string label)
        {
            DrawRect(new Rect(x, y + 3f, 10f, 10f), color);
            GUI.Label(new Rect(x + 13f, y, 72f, 16f), label, MeterTinyStyle);
        }

        private void DrawRect(Rect rect, Color color)
        {
            if (_pixel == null)
            {
                _pixel = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                _pixel.SetPixel(0, 0, Color.white);
                _pixel.Apply();
            }
            Color prev = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, _pixel);
            GUI.color = prev;
        }

        private static Color ColorForCell(FrameCellKind kind)
        {
            switch (kind)
            {
                case FrameCellKind.Startup:        return new Color(0.17f, 0.90f, 0.63f, 0.95f); // 绿：前摇
                case FrameCellKind.Active:         return new Color(1.00f, 0.23f, 0.36f, 0.98f); // 红：持续判定
                case FrameCellKind.Recovery:       return new Color(0.23f, 0.51f, 0.96f, 0.95f); // 蓝：后摇
                case FrameCellKind.RecoveryCancel: return new Color(0.22f, 0.74f, 0.97f, 0.95f); // 青蓝+黄顶：可取消后摇
                case FrameCellKind.Stun:           return new Color(0.96f, 0.62f, 0.04f, 0.95f); // 橙：受击/倒地/着地硬直
                case FrameCellKind.Guard:          return new Color(0.66f, 0.33f, 0.97f, 0.95f); // 紫：防御
                case FrameCellKind.BoostDash:      return new Color(0.02f, 0.71f, 0.83f, 0.95f); // 青：BD
                case FrameCellKind.DashEnd:        return new Color(0.39f, 0.46f, 0.55f, 0.90f); // 灰蓝：BD 滑行收尾
                case FrameCellKind.RainbowStep:    return new Color(0.93f, 0.32f, 1f, 0.98f);
                case FrameCellKind.StepInvuln:     return new Color(0.98f, 0.98f, 1.00f, 0.98f); // 纯白：Step 无敌帧
                case FrameCellKind.Step:           return new Color(0.76f, 0.82f, 0.88f, 0.90f); // 浅灰：Step 非无敌帧
                case FrameCellKind.Hitstop:        return new Color(0.98f, 0.80f, 0.08f, 0.98f); // 亮黄：Hitstop 顿帧
                case FrameCellKind.Airborne:       return new Color(0.20f, 0.28f, 0.38f, 0.85f); // 深蓝灰：滞空/跳跃
                default:                           return new Color(0.12f, 0.16f, 0.22f, 0.78f); // 空格：静止
            }
        }

        private GUIStyle MeterHeaderStyle
        {
            get
            {
                if (_meterHeaderStyle == null)
                {
                    _meterHeaderStyle = new GUIStyle(GUI.skin.label) { fontSize = 12, fontStyle = FontStyle.Bold, richText = false };
                    _meterHeaderStyle.normal.textColor = Color.white;
                }
                return _meterHeaderStyle;
            }
        }

        private GUIStyle MeterTinyStyle
        {
            get
            {
                if (_meterTinyStyle == null)
                {
                    _meterTinyStyle = new GUIStyle(GUI.skin.label) { fontSize = 10, richText = false };
                    _meterTinyStyle.normal.textColor = new Color(0.85f, 0.90f, 0.96f, 0.95f);
                }
                return _meterTinyStyle;
            }
        }

        private float Line(ref float y, float lineHeight, string text)
        {
            GUI.Label(new Rect(10f, y, 640f, lineHeight), text, Style);
            y += lineHeight;
            return y;
        }

        private GUIStyle Style
        {
            get
            {
                if (_style == null)
                {
                    _style = new GUIStyle(GUI.skin.label) { fontSize = fontSize, richText = false };
                    _style.normal.textColor = Color.white;
                }
                return _style;
            }
        }
    }
}
