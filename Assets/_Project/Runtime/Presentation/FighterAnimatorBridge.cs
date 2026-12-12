using UnityEngine;
using DSH.Simulation;

namespace DSH.Presentation
{
    /// <summary>
    /// 帧数据驱动的表现层动画桥（严格遵循 C4 与 GM-2）：
    ///   - Animator 只做骨骼姿态采样与视觉过渡，不做任何逻辑状态机（Controller 内 0 条状态连线）。
    ///   - 播放哪个动作完全由 FighterSim.State / MoveRuntime 纯只读推导，绝不回写模拟层（C1）。
    ///   - 命中停顿（HitstopFrames > 0）期间冻结 Animator.speed = 0，放大打击顿帧质感。
    /// </summary>
    [AddComponentMenu("DSH/Fighter Animator Bridge")]
    public sealed class FighterAnimatorBridge : MonoBehaviour
    {
        public const string ClipIdle = "act_common_idle";
        public const string ClipWalk = "act_common_walk";
        public const string ClipRun = "act_common_run";
        public const string ClipBoost = "act_common_boost";
        public const string ClipStep = "act_common_step";
        public const string ClipJump = "act_common_jump";
        public const string ClipFall = "act_common_fall";
        public const string ClipLand = "act_common_land";
        public const string ClipHit = "act_common_hit";
        public const string ClipHitstun = "act_common_hitstun";
        public const string ClipDown = "act_common_down";
        public const string ClipGetUp = "act_common_getup";
        public const string ClipGuard = "act_common_guard";
        public const string ClipAwaken = "act_common_awaken";
        public const string ClipShoot = "act_br_shoot";
        public const string ClipSlash = "act_bs_slash";
        public const string ClipHibikiMainGround = "act_hibiki_main_ground";
        public const string ClipHibikiMainAir = "act_hibiki_main_air";
        public const string ClipHibikiMeleeRush = "act_hibiki_melee_rush";
        public const string ClipHibikiN1 = "act_hibiki_n1";
        public const string ClipHibikiN2 = "act_hibiki_n2";
        public const string ClipHibikiN3 = "act_hibiki_n3";
        public const string ClipHibikiS1 = "act_hibiki_s1";
        public const string ClipHibikiS2 = "act_hibiki_s2";
        public const string ClipHibikiS3 = "act_hibiki_s3";
        public const string ClipHibikiS1Left = "act_hibiki_s1_l";
        public const string ClipHibikiS2Left = "act_hibiki_s2_l";
        public const string ClipHibikiS3Left = "act_hibiki_s3_l";
        public const string ClipHibikiIdle = "act_hibiki_idle";
        public const string ClipHibikiJumpStart = "act_hibiki_jump_start";
        public const string ClipHibikiJumpLoop = "act_hibiki_jump_loop";

        [SerializeField] private FighterView fighterView;
        [SerializeField] private Animator animator;
        [SerializeField, Tooltip("可选：角色专属待机剪辑名（留空时，若当前 Avatar 属于 Hibiki 且控制器含 act_hibiki_idle 则自动使用）")]
        private string idleClipOverride = "";
        [SerializeField, Tooltip("水平速度超过该阈值（m/s）时 Walk 状态切为 Run 表现动画")]
        private float runSpeedThreshold = 5.5f;
        [SerializeField, Range(0.01f, 0.25f)]
        private float defaultCrossFadeSeconds = 0.08f;

        private int _currentStateHash;
        private MoveRuntime _lastMoveInstance;
        private bool _lastMoveInRush;
        private int _lastHurtTick = -1;
        private const int LaunchFrames = 10;
        private static readonly int JumpStartHash = Animator.StringToHash(ClipHibikiJumpStart);
        private static readonly int JumpLoopHash = Animator.StringToHash(ClipHibikiJumpLoop);
        private static readonly int FallHash = Animator.StringToHash(ClipFall);
        private int _lastJumpStateFrame = -1;
        private bool _airRelaunch;
        private bool _wasAirborne;

        private void Awake()
        {
            ResolveComponents();
            if (animator != null)
            {
                animator.applyRootMotion = false;
            }
        }

        public void Bind(FighterView view, Animator targetAnimator)
        {
            fighterView = view;
            animator = targetAnimator;
            _currentStateHash = 0;
            _lastJumpStateFrame = -1;
            _wasAirborne = false;
            if (animator != null) animator.applyRootMotion = false;
        }

        private void ResolveComponents()
        {
            if (fighterView == null) fighterView = GetComponentInParent<FighterView>();
            if (animator == null) animator = GetComponentInChildren<Animator>();
        }

        private void Update()
        {
            ResolveComponents();
            if (fighterView == null || animator == null || animator.runtimeAnimatorController == null) return;

            FighterSim sim = fighterView.Sim;
            if (sim == null) return;

            // 先完成状态切换（确保命中拉齐瞬间受击方立刻切入受击/倒地第 0 帧），再按 Hitstop 冻结顿帧
            string desiredClip = ResolveClipName(sim, out float blendSeconds, out bool forceRestart);
            _wasAirborne = !sim.Grounded;
            int targetHash = Animator.StringToHash(desiredClip);

            if (forceRestart || targetHash != _currentStateHash)
            {
                _currentStateHash = targetHash;
                float effectiveBlend = sim.HitstopFrames > 0 ? 0f : blendSeconds;
                animator.CrossFadeInFixedTime(targetHash, effectiveBlend, 0, 0f);
                if (sim.HitstopFrames > 0) animator.Update(0f);
            }

            // Hitstop 顿帧冻结：逻辑层停顿期间同步锁住骨骼采样，恢复后继续
            if (sim.HitstopFrames > 0)
            {
                if (animator.speed != 0f) animator.speed = 0f;
                return;
            }
            if (animator.speed != 1f) animator.speed = 1f;
        }

        private string ResolveClipName(FighterSim sim, out float blendSeconds, out bool forceRestart)
        {
            blendSeconds = defaultCrossFadeSeconds;
            forceRestart = false;

            if (sim.State != FighterState.Attack)
            {
                _lastMoveInstance = null;
                _lastMoveInRush = false;
            }
            if (sim.State != FighterState.Jump)
            {
                _lastJumpStateFrame = -1;
            }

            switch (sim.State)
            {
                case FighterState.Idle:
                    return ResolveIdleClipName();

                case FighterState.Walk:
                    return sim.Velocity.Length >= runSpeedThreshold ? ClipRun : ClipWalk;

                case FighterState.Boost:
                case FighterState.BoostDash:
                case FighterState.DashEnd:
                    blendSeconds = 0.06f;
                    return ClipBoost;

                case FighterState.Step:
                    blendSeconds = 0.04f;
                    return ClipStep;

                case FighterState.Jump:
                    if (IsHibikiAvatar() && HasAnimatorState(ClipHibikiJumpStart) && HasAnimatorState(ClipHibikiJumpLoop))
                    {
                        bool reJump = _lastJumpStateFrame >= 0 && sim.StateFrame < _lastJumpStateFrame;
                        // 空中续跳直接接爬升，避免重播地面跨步与绷脚。
                        if (_lastJumpStateFrame < 0 || reJump)
                            _airRelaunch = reJump || _wasAirborne;
                        _lastJumpStateFrame = sim.StateFrame;
                        if (_airRelaunch)
                        {
                            blendSeconds = 5 * MechMath.SecondsPerFrame;
                            forceRestart = reJump;
                            return ClipHibikiJumpLoop;
                        }
                        if (sim.StateFrame < LaunchFrames)
                        {
                            blendSeconds = 0.04f;
                            return ClipHibikiJumpStart;
                        }
                        blendSeconds = 0.05f;
                        return ClipHibikiJumpLoop;
                    }
                    blendSeconds = 0.05f;
                    return ClipJump;

                case FighterState.Fall:
                    if (_currentStateHash == JumpStartHash || _currentStateHash == JumpLoopHash)
                        blendSeconds = 8 * MechMath.SecondsPerFrame;
                    return ClipFall;

                case FighterState.Land:
                    blendSeconds = _currentStateHash == FallHash ? 4 * MechMath.SecondsPerFrame : 0.04f;
                    return ClipLand;

                case FighterState.Guard:
                    blendSeconds = 0.05f;
                    return ClipGuard;

                case FighterState.Hitstun:
                    blendSeconds = 0.03f;
                    if (sim.StateFrame <= 1 && _lastHurtTick != sim.StateFrame)
                    {
                        forceRestart = _currentStateHash == Animator.StringToHash(ClipHitstun);
                    }
                    _lastHurtTick = sim.StateFrame;
                    return ClipHitstun;

                case FighterState.Down:
                    blendSeconds = 0.05f;
                    return ClipDown;

                case FighterState.GetUp:
                    blendSeconds = 0.06f;
                    return ClipGetUp;

                case FighterState.Awaken:
                    blendSeconds = 0.05f;
                    return ClipAwaken;

                case FighterState.Attack:
                    blendSeconds = 0.04f;
                    MoveRuntime move = sim.Move;
                    if (move != null && move != _lastMoveInstance)
                    {
                        // 连续取消（如 Zunda 连射或格斗三连派生）时每次新起手都从动画第 0 帧重新切入
                        forceRestart = true;
                        _lastMoveInstance = move;
                        _lastMoveInRush = false;
                    }
                    if (move != null && move.InRush)
                    {
                        _lastMoveInRush = true;
                        return ClipHibikiMeleeRush;
                    }
                    if (_lastMoveInRush)
                    {
                        forceRestart = true;
                        _lastMoveInRush = false;
                    }
                    if (move != null)
                    {
                        switch (move.Row.Id)
                        {
                            case "hibiki_main": return sim.Grounded ? ClipHibikiMainGround : ClipHibikiMainAir;
                            case "hibiki_n1": return ClipHibikiN1;
                            case "hibiki_n2": return ClipHibikiN2;
                            case "hibiki_n3": return ClipHibikiN3;
                            case "hibiki_s1":
                                return (move.SideSign < 0 && HasAnimatorState(ClipHibikiS1Left)) ? ClipHibikiS1Left : ClipHibikiS1;
                            case "hibiki_s2":
                                return (move.SideSign < 0 && HasAnimatorState(ClipHibikiS2Left)) ? ClipHibikiS2Left : ClipHibikiS2;
                            case "hibiki_s3":
                                return (move.SideSign < 0 && HasAnimatorState(ClipHibikiS3Left)) ? ClipHibikiS3Left : ClipHibikiS3;
                        }
                    }
                    bool isMelee = move != null && move.Row.Type == MoveType.Melee;
                    return isMelee ? ClipSlash : ClipShoot;

                default:
                    return ResolveIdleClipName();
            }
        }

        private string ResolveIdleClipName()
        {
            if (!string.IsNullOrEmpty(idleClipOverride) && HasAnimatorState(idleClipOverride))
                return idleClipOverride;

            if (IsHibikiAvatar() && HasAnimatorState(ClipHibikiIdle))
            {
                return ClipHibikiIdle;
            }

            return ClipIdle;
        }

        private bool IsHibikiAvatar()
        {
            return animator != null && animator.avatar != null &&
                   animator.avatar.name.IndexOf("hibiki", System.StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private bool HasAnimatorState(string stateName)
        {
            if (animator == null) return false;
            return animator.HasState(0, Animator.StringToHash(stateName));
        }
    }
}
