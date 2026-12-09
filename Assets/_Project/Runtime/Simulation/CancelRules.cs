namespace DSH.Simulation
{
    /// <summary>取消目标类别（与 `MoveRuntime.CancelKind` 分开：那个服务于 CSV 的 `cancel_to` 列，这个是给状态机之间的取消表用的）。</summary>
    public enum CancelTag
    {
        None = 0,
        BoostDash,
        Step,
        Jump,
        Guard,
        Shoot,
        Melee,
    }

    /// <summary>
    /// 一条取消规则：**从 `From` 这个动作，进行到 `OpenAt`（归一化 0..1）之后，可以被 `To` 打断**。
    ///
    /// `OpenAt` 就是本家 Animator 里那个 `exitTime`（`0.0` = 立即可切、`0.9` = 末尾才切）的逻辑等价物：
    /// 本家 189 条过渡里 `exitTime` 只有 0.9 / 1.0 / 0.0 三种取值，说明**取消窗口是粗粒度的阶段门**，
    /// 不是逐帧判定。我们照这个粒度来，不做逐帧微调。
    /// </summary>
    public readonly struct CancelRule
    {
        public readonly FighterState From;
        public readonly CancelTag To;
        public readonly float OpenAt;

        public CancelRule(FighterState from, CancelTag to, float openAt)
        {
            From = from;
            To = to;
            OpenAt = openAt;
        }
    }

    /// <summary>
    /// 取消表 —— **单一数据源**（本家客户端把取消规则放在逻辑层的 `逻辑配置` 里，
    /// Animator 只负责一个动作内部的 START→LOOP→END；我们沿用同一分工，见 项目私有标定文档）。
    ///
    /// 为什么要集中成一张表：取消规则原本散在 `TickGroundedFree` / `TickAirborneOrDash` /
    /// `TickStep` / `TryCancel` 四处各写一套判断，改一条要改四个地方，四套一定会漂。
    ///
    /// 表的边界（**刻意**）：
    ///   - 只管"从一个非自由态切去另一个动作"。`Idle/Walk/Boost/Guard` 的起手由 `TryStartAction` 负责，
    ///     那里是 `openAt = 0` 的等价物，不重复登记。
    ///   - `Attack` 的取消路线仍由 CSV 的 `cancel_from` / `cancel_to` 驱动（帧数据才是它的权威来源，
    ///     见 `PROCESS.md` §5.1），本表不覆盖它 —— 否则同一件事会有两个所有者（`C7`）。
    /// </summary>
    public static class CancelTable
    {
        /// <summary>本批落地的规则集。注释里的百分比对应"该动作自身窗口的进度"。</summary>
        private static readonly CancelRule[] Rules =
        {
            // ---- BD 中 ----
            // BD → BD：本家靠连续 BD 变向，所以起手即可再喷；方向没变时由调用方拦掉
            // （输入层按住会每帧报 Pressed，不拦就会每帧重扣一次起手成本）。
            new CancelRule(FighterState.BoostDash, CancelTag.BoostDash, 0.00f),
            // BD → 射击：EXVS Zunda（BR↔BD 连射）核心节奏，起手 3 帧（0.05×60F）即可出枪。
            new CancelRule(FighterState.BoostDash, CancelTag.Shoot,    0.05f),
            // BD → 格斗：比射击更晚，前冲接格斗要过半段。
            new CancelRule(FighterState.BoostDash, CancelTag.Melee,    0.50f),
            // BD → Step：允许在 BD 推进中直接双击方向用 Step 取消。
            new CancelRule(FighterState.BoostDash, CancelTag.Step,     0.00f),

            // ---- BD 收尾段（DashEnd）----
            // 滑行段随时能再喷（真·变向），这是 BD 连段的基础。
            new CancelRule(FighterState.DashEnd,   CancelTag.BoostDash, 0.00f),
            // 收尾段可以立刻接招（BD 起手 → 收尾 → 出枪，是常见节奏）。
            new CancelRule(FighterState.DashEnd,   CancelTag.Shoot,     0.00f),
            new CancelRule(FighterState.DashEnd,   CancelTag.Melee,     0.00f),
            // DashEnd → Step 登记在这里（openAt 0），但**真正的门槛是另一条**：
            // `BoostDashNoStepFrames`（本家实测 12F）由 `TryBeginStep` 把守。
            // 两个条件不重复：这条说"收尾段允许 Step 取消"，那条说"BD 之后 12F 内不许 Step"。
            // 只留其一都不对 —— 去掉表这条就永远取消不了，去掉 12F 那条就变成 BD→Step 无限闪避。
            new CancelRule(FighterState.DashEnd,   CancelTag.Step,      0.00f),
            new CancelRule(FighterState.DashEnd,   CancelTag.Jump,      0.00f),
            new CancelRule(FighterState.DashEnd,   CancelTag.Guard,     0.50f),

            // ---- Step 中 ----
            // Step 立刻能被 BD 取消（本家「Step BD」，是回避后反打的主路径）。
            new CancelRule(FighterState.Step,      CancelTag.BoostDash, 0.00f),
            // 出招要等位移段走完（Step 的位移占前 `StepFrames`，窗口取位移段结束）。
            new CancelRule(FighterState.Step,      CancelTag.Shoot,     0.50f),
            new CancelRule(FighterState.Step,      CancelTag.Melee,     0.50f),
            new CancelRule(FighterState.Step,      CancelTag.Jump,      0.50f),
            new CancelRule(FighterState.Step,      CancelTag.Guard,     0.50f),
        };

        /// <summary>
        /// 查一条规则。`progress` = 当前动作自身窗口的进度（0..1），窗口长度的定义在 `FighterSim` 里。
        /// </summary>
        public static bool CanCancel(FighterState from, CancelTag to, float progress)
        {
            for (int i = 0; i < Rules.Length; i++)
            {
                if (Rules[i].From != from || Rules[i].To != to) continue;
                return progress >= Rules[i].OpenAt - SimConfig.Epsilon;
            }
            return false;
        }

        /// <summary>该状态是否登记过任何取消路线（决定要不要为它消费输入缓冲）。</summary>
        public static bool HasAnyFrom(FighterState from)
        {
            for (int i = 0; i < Rules.Length; i++)
                if (Rules[i].From == from) return true;
            return false;
        }

        /// <summary>该状态通往某类目标的最早开口（没有这条规则返回 -1）。给训练 HUD / 断言读。</summary>
        public static float OpenAtFor(FighterState from, CancelTag to)
        {
            for (int i = 0; i < Rules.Length; i++)
                if (Rules[i].From == from && Rules[i].To == to) return Rules[i].OpenAt;
            return -1f;
        }

        public static int RuleCount => Rules.Length;
    }
}
