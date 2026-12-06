namespace DSH.Simulation
{
    /// <summary>
    /// 逻辑状态机的状态集合（阶段 2 交付物：纯 C#，无 Animator 依赖 —— C4）。
    ///
    /// 规格列出的 12 个状态：Idle / Walk / Boost / BD / Step / Jump / Fall / Attack / Hitstun / Down / Guard / Awaken。
    /// 本实现在规格之上拆出四个过渡状态：
    ///   Land    —— 着地硬直（S5.2 曲线：26F / 28F / 42F）
    ///   GetUp   —— 起身（带无敌帧）
    ///   DashEnd —— BD 收尾滑行段（本家 `dash_end` 实测 0.8s = 24F，见 项目私有标定文档（不入库） §3）
    /// 理由：这几段都有独立帧数与独立可行动性，塞进 Fall / Down / Idle 会让"帧号纯函数推导状态"（C4）失真。
    /// 变更已记入 docs/PROCESS.md §10。
    /// </summary>
    public enum FighterState
    {
        Idle = 0,
        Walk = 1,
        Boost = 2,
        BoostDash = 3,
        Step = 4,
        Jump = 5,
        Fall = 6,
        Land = 7,
        Attack = 8,
        Hitstun = 9,
        Down = 10,
        GetUp = 11,
        Guard = 12,
        Awaken = 13,

        /// <summary>
        /// BD 收尾段：松手/段尾之后的滑行减速（本家「滑るようなモーション」）。
        /// 刻意独立成状态而不是"BD 结束后直接回 Idle"：本家这一段有 24F，
        /// 期间**能再喷 BD 变向、能接射击/格斗**，但 12F 内不能 Step（`BoostDashNoStepFrames`）。
        /// 把它并进 Idle 就没有窗口可言，并进 BD 又会继续算巡航消耗。
        /// </summary>
        DashEnd = 14,
    }

    public static class FighterStates
    {
        /// <summary>当前是否接受新的行动输入（可被取消/起手）。</summary>
        public static bool IsActionable(FighterState s)
        {
            switch (s)
            {
                case FighterState.Idle:
                case FighterState.Walk:
                case FighterState.Boost:
                case FighterState.Guard:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>是否在受控硬直里（输入要进缓冲，不能立刻生效）。</summary>
        public static bool IsLocked(FighterState s)
        {
            switch (s)
            {
                case FighterState.Land:
                case FighterState.Hitstun:
                case FighterState.Down:
                case FighterState.GetUp:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>是否贴地（贴地状态下不受重力）。</summary>
        public static bool IsGroundedState(FighterState s)
        {
            switch (s)
            {
                case FighterState.Idle:
                case FighterState.Walk:
                case FighterState.Boost:
                case FighterState.Land:
                case FighterState.Hitstun:
                case FighterState.Down:
                case FighterState.GetUp:
                case FighterState.Guard:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>可以走 BD 取消/Step 取消的状态（阶段 2：Attack 在 cancel_from 之后另行判定）。</summary>
        public static bool AllowsBoostCancel(FighterState s) => s == FighterState.Attack;

        /// <summary>
        /// 该状态要不要消费输入缓冲。
        ///
        /// 比 `IsActionable` 宽：`DashEnd` / `Step` 不是"自由态"，但它们是**取消窗口**，
        /// 期间按的键必须能立刻接上（这正是取消手感的来源）。漏掉这一条，
        /// 缓冲窗口里按的方向会在 DashEnd 里躺着不生效 —— 手感上就是"取消按了没反应"。
        /// </summary>
        public static bool AcceptsIntent(FighterState s) =>
            IsActionable(s) || s == FighterState.DashEnd || s == FighterState.Step;

        /// <summary>BD 的三段（起手 / 巡航 / 收尾）里，哪两段在"冲刺中"。</summary>
        public static bool IsDashLike(FighterState s) =>
            s == FighterState.BoostDash || s == FighterState.DashEnd;

        public static string ToDisplayName(FighterState s)
        {
            switch (s)
            {
                case FighterState.Idle: return "Idle";
                case FighterState.Walk: return "Walk";
                case FighterState.Boost: return "Boost";
                case FighterState.BoostDash: return "BD";
                case FighterState.Step: return "Step";
                case FighterState.Jump: return "Jump";
                case FighterState.Fall: return "Fall";
                case FighterState.Land: return "Land";
                case FighterState.Attack: return "Attack";
                case FighterState.Hitstun: return "Hitstun";
                case FighterState.Down: return "Down";
                case FighterState.GetUp: return "GetUp";
                case FighterState.Guard: return "Guard";
                case FighterState.Awaken: return "Awaken";
                case FighterState.DashEnd: return "DashEnd";
                default: return "?";
            }
        }
    }
}
