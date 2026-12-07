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

        [SerializeField] private int fontSize = 14;

        private GUIStyle _style;
        private LockOnCamera _camera;

        public bool CleanRun => !showNumbers;

        private void Update()
        {
            Keyboard kb = Keyboard.current;
            if (kb != null && kb.f2Key.wasPressedThisFrame && driver != null && driver.Dummy != null)
                driver.CycleDummyMode();
            if (kb != null && kb.f1Key.wasPressedThisFrame)
            {
                showNumbers = !showNumbers;
                Debug.Log("[DSH] 干净运行： " + (!showNumbers ? "ON（数值 HUD 已隐藏）" : "OFF（数值 HUD 显示）"));
            }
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
                                 + "   hit > Step " + p.HitToStepCancels);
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
