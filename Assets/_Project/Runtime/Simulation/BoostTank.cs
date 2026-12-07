namespace DSH.Simulation
{
    /// <summary>
    /// 气槽（S6：100 制）。
    ///
    /// 规则（全部来自 S5.2 锚点，具体数值在 SimConfig 里）：
    ///   - 单次 BD 成本 = 满槽 ÷ 6（Cost 2000/1500）、÷7（2500）、÷8（3000）
    ///   - 单次 Step = BD × 1.2（满槽约 5 次）
    ///   - 按住 BD / 长按跳跃：按速率持续消耗，见底即过热
    ///   - 过热：气槽回满前不能再用 BD / Step，着地硬直 42F
    ///   - 落地瞬间全满（不是硬直结束才回）
    ///   - 空中不回复；地上 Step 结束立即回满
    ///
    /// 用 float 但比较一律带 SimConfig.Epsilon：100 ÷ 6 × 6 在浮点里不等于 100，
    /// 不留容差会出现"打满 6 次却少一次"。
    /// </summary>
    public sealed class BoostTank
    {
        private readonly SimConfig _cfg;

        public float Max { get; }
        public float Current { get; private set; }

        /// <summary>过热中：气槽回满前不能用 BD / Step。</summary>
        public bool Overheated { get; private set; }

        /// <summary>单次 BD 成本（按机体 Cost 档）。</summary>
        public float BoostDashCost { get; }

        /// <summary>单次 Step 成本。</summary>
        public float StepCost { get; }

        /// <summary>
        /// 按住 BD 的巡航速率（槽/秒），**按本机 Cost 分档**：
        /// `(满槽 − 本机 BD 起手成本) ÷ (4.3×60 − 12 帧)`。
        /// 所以不同 Cost 的机体"按住到过热"的总时长一致（≈4.3 秒），但每秒速率不同。
        /// </summary>
        public float BoostDashSustainPerSecond { get; }

        public BoostTank(SimConfig cfg, int characterMilliCost)
        {
            _cfg = cfg;
            Max = cfg.MaxBoost;
            Current = Max;
            BoostDashCost = cfg.BaseBoostDashCost(characterMilliCost);
            StepCost = cfg.StepCostFor(BoostDashCost);
            BoostDashSustainPerSecond = cfg.BoostSustainPerSecond(characterMilliCost);
        }

        public bool IsFull => Current >= Max - SimConfig.Epsilon;

        /// <summary>余量够不够付这一次的成本（过热时任何成本都付不了）。</summary>
        public bool CanAfford(float amount)
        {
            if (amount <= SimConfig.Epsilon) return true; // 免费动作不受过热影响
            if (Overheated) return false;
            return Current >= amount - SimConfig.Epsilon;
        }

        /// <summary>
        /// 扣除成本。返回 true = 扣成功；false = 付不起（余量不动）。
        /// 扣到 0 就过热。
        /// </summary>
        public bool TrySpend(float amount)
        {
            if (amount <= SimConfig.Epsilon) return true;
            if (!CanAfford(amount)) return false;

            Current -= amount;
            if (Current <= SimConfig.Epsilon) EnterOverheat();
            return true;
        }

        /// <summary>按秒速率持续消耗（按住 BD / 长按跳跃）。见底即过热，不出现负值。</summary>
        public void DrainPerSecond(float perSecond)
        {
            if (perSecond <= 0f || Overheated) return;

            float amount = MechMath.PerFrame(perSecond);
            Current -= amount;
            if (Current <= SimConfig.Epsilon) EnterOverheat();
        }

        /// <summary>过热后按速率回气；回满即解除过热（S5.2：回满前不能用）。</summary>
        public void RecoverPerSecond(float perSecond)
        {
            if (!Overheated || perSecond <= 0f) return;

            Current += MechMath.PerFrame(perSecond);
            if (Current >= Max - SimConfig.Epsilon) Fill();
        }

        /// <summary>落地：瞬间全满并解除过热（S5.2：落地回气是着地瞬间，不等到硬直结束）。</summary>
        public void RefillOnLand() => Fill();

        /// <summary>地上 Step 结束立即回满（S5.2）。</summary>
        public void RefillAfterStep() => Fill();

        public void Fill()
        {
            Current = Max;
            Overheated = false;
        }

        private void EnterOverheat()
        {
            Current = 0f;
            Overheated = true;
        }

        /// <summary>气槽比例 0..1，给 HUD / 回放导出用。</summary>
        public float Ratio => Max <= 0f ? 0f : MechMath.Clamp(Current / Max, 0f, 1f);
    }
}
