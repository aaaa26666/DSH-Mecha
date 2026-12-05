namespace DSH.Simulation
{
    /// <summary>
    /// 团队共享 Cost 池（C6：全项目只用一套刻度）。
    ///
    /// 刻度定义：内部以「毫点」整数存储。
    ///   1 点 = 1000 毫点；团队池 6 点 = 6000 毫点。
    ///   角色 Cost：1500 / 2000 / 2500 / 3000 毫点（即 1.5 / 2 / 2.5 / 3 点）。
    /// 用整数是为了避免 100 − 5×(100/7) 这类浮点边界少算一次的问题。
    /// </summary>
    public sealed class TeamCostPool
    {
        /// <summary>团队池总量：6000 毫点 = 6 点。</summary>
        public const int TotalMilliCost = 6000;

        public int Remaining { get; private set; }
        public int Total { get; }
        public bool IsEmpty => Remaining <= 0;

        public TeamCostPool() : this(TotalMilliCost) { }

        public TeamCostPool(int totalMilli)
        {
            Total = totalMilli < 0 ? 0 : totalMilli;
            Remaining = Total;
        }

        /// <summary>扣除角色 Cost。返回实际扣除量（不足时扣到 0 为止）。</summary>
        public int Spend(int milliCost)
        {
            if (milliCost <= 0) return 0;
            int actual = milliCost > Remaining ? Remaining : milliCost;
            Remaining -= actual;
            return actual;
        }

        /// <summary>
        /// COST OVER 规则：余量够时满耐久复活；
        /// 余量 &gt; 0 但低于角色 Cost 时，续命耐久 = 满耐久 × 剩余 ÷ 角色Cost，向上取整到 1。
        /// </summary>
        public int ReviveHealth(int maxHealth, int characterMilliCost)
        {
            if (characterMilliCost <= 0) return maxHealth;
            if (Remaining >= characterMilliCost) return maxHealth;
            if (Remaining <= 0) return 0;

            // 向上取整，最少 1
            long hp = ((long)maxHealth * Remaining + characterMilliCost - 1) / characterMilliCost;
            if (hp < 1) hp = 1;
            return (int)hp;
        }

        public void Reset() => Remaining = Total;
    }
}
