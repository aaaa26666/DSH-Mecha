using System.Collections.Generic;
using System.Text;

namespace DSH.Simulation
{
    /// <summary>一行逐帧快照（`docs/MEASURE.md` 第一张表的行）。</summary>
    public readonly struct MeasureRow
    {
        public readonly int Tick;
        public readonly int MoveFrame;
        public readonly FighterState State;
        public readonly int Hitstop;
        public readonly int Hits;
        public readonly int Damage;

        internal MeasureRow(int tick, int moveFrame, FighterState state, int hitstop, int hits, int damage)
        {
            Tick = tick;
            MoveFrame = moveFrame;
            State = state;
            Hitstop = hitstop;
            Hits = hits;
            Damage = damage;
        }
    }

    /// <summary>
    /// `docs/MEASURE.md` 的生成器（阶段 2 交付物「脚本生成的逐帧实测输出」/ `G2-9` / `G2-15`）。
    ///
    /// **为什么放在模拟层**：同一份内容有两个消费者 —— 编辑器菜单（写文件）与 fast 层测试（漂移守卫）。
    /// 放进 `Editor/` 则 fast 层看不见，放进测试则编辑器调不到。这里只用整数推进与字符串拼接，
    /// 不碰引擎，`G1-1` 的编译期硬墙照样成立。
    ///
    /// **它不是"文档排版工具"**：它定义的是一段可复现的场景（双方 Cost、间距、靶机开火节奏），
    /// 输出只是这段场景的渲染。场景本身改动就要重跑，重跑就要重写文档 —— 这是 `G2-15`
    /// 「每个手感数值改动都留下改前/改后实测输出」的落地方式。
    /// 守卫断言见 `Tests/EditMode/MeasureReportTests.cs`。
    /// </summary>
    public static class MeasureReport
    {
        /// <summary>场景跑多少个逻辑帧（够靶机开 3 枪 + 每枪的后摇与硬直走完）。</summary>
        public const int ScenarioFrames = 250;

        /// <summary>双方 Cost（毫点制，2000 = 2 点）。</summary>
        public const int CharacterMilliCost = 2000;

        /// <summary>起始间距（米）。靶机在 +X 侧，面朝玩家。</summary>
        public const float StartSeparationMeters = 10f;

        private static readonly int[] CostTiers = { 1500, 2000, 2500, 3000 };

        /// <summary>
        /// 跑一遍标准对局，返回「状态变化时」的快照。
        /// 判据是 (状态, 命中停顿余帧, 命中数, 伤害) 四元组变化 —— 靶机招式帧不参与，
        /// 否则每一帧都会出一行。
        /// </summary>
        public static IReadOnlyList<MeasureRow> Scenario(SimConfig cfg, MoveSet moves)
        {
            var world = new SimWorld(cfg);
            FighterSim player = world.AddFighter(moves, CharacterMilliCost, Vec2.Zero, 0f);
            FighterSim dummy = world.AddFighter(moves, CharacterMilliCost,
                new Vec2(StartSeparationMeters, 0f), (float)System.Math.PI);

            var rows = new List<MeasureRow>();
            var last = new MeasureRow(-1, -1, (FighterState)(-1), -1, -1, -1);

            for (int tick = 0; tick < ScenarioFrames; tick++)
            {
                world.Step(new[]
                {
                    InputFrame.Empty(tick),
                    TrainingDummy.Sample(DummyMode.Shoot, tick, dummy, player),
                });

                var row = new MeasureRow(tick, dummy.Move == null ? 0 : dummy.Move.Frame,
                    player.State, player.HitstopFrames, dummy.HitsLanded, dummy.DamageDealt);
                if (row.State == last.State && row.Hitstop == last.Hitstop &&
                    row.Hits == last.Hits && row.Damage == last.Damage) continue;

                rows.Add(row);
                last = row;
            }
            return rows;
        }

        /// <summary>整份 `docs/MEASURE.md` 的正文（含结尾换行）。</summary>
        public static string Render(SimConfig cfg, MoveSet moves)
        {
            var sb = new StringBuilder();
            sb.Append("# G2 训练场逻辑实测\n\n");
            sb.Append("场景使用 Stage2 的 moves.csv，双方 Cost ").Append(CharacterMilliCost)
              .Append("，相距 ").Append(StartSeparationMeters.ToString("0"))
              .Append(" 米。玩家静止，靶机每 ").Append(TrainingDummy.FirePeriodFrames)
              .Append(" 个逻辑帧开一枪。下表在状态变化时取帧末快照，招式从第 0 帧计时。\n\n");
            sb.Append("| 输入帧 | 靶机招式帧 | 玩家状态 | 玩家命中停顿余帧 | 靶机累计命中 | 累计伤害 |\n");
            sb.Append("| ---: | ---: | --- | ---: | ---: | ---: |\n");
            foreach (MeasureRow row in Scenario(cfg, moves))
            {
                sb.Append("| ").Append(row.Tick)
                  .Append(" | ").Append(row.MoveFrame)
                  .Append(" | ").Append(row.State)
                  .Append(" | ").Append(row.Hitstop)
                  .Append(" | ").Append(row.Hits)
                  .Append(" | ").Append(row.Damage)
                  .Append(" |\n");
            }

            sb.Append("\n## 气槽与落地硬直\n\n");
            sb.Append("单独计起手消耗，连续扣费直到过热。实战长按 BD 另计巡航消耗。\n\n");
            sb.Append("| Cost | 满槽 BD 起手次数 | 满槽 Step 起手次数 |\n");
            sb.Append("| ---: | ---: | ---: |\n");
            foreach (int cost in CostTiers)
            {
                sb.Append("| ").Append(cost)
                  .Append(" | ").Append(BoostUses(cfg, cost, boost: true))
                  .Append(" | ").Append(BoostUses(cfg, cost, boost: false))
                  .Append(" |\n");
            }

            sb.Append("\n落地剩余 ").Append(PercentOfHalf(cfg)).Append(" 气槽时硬直 ")
              .Append(cfg.LandingStunFrames(cfg.MaxBoost * 0.5f, false)).Append(" 帧，剩余 ")
              .Append(PercentOfQuarter(cfg)).Append(" 时 ")
              .Append(cfg.LandingStunFrames(cfg.MaxBoost * 0.25f, false)).Append(" 帧，过热时 ")
              .Append(cfg.LandingStunFrames(cfg.MaxBoost, true)).Append(" 帧。\n");
            return sb.ToString();
        }

        /// <summary>满槽能起手几次（连续扣费直到付不起）。</summary>
        public static int BoostUses(SimConfig cfg, int characterMilliCost, bool boost)
        {
            var tank = new BoostTank(cfg, characterMilliCost);
            float cost = boost ? tank.BoostDashCost : tank.StepCost;
            int count = 0;
            while (tank.TrySpend(cost)) count++;
            return count;
        }

        private static string PercentOfHalf(SimConfig cfg) => Percent(cfg.MaxBoost * 0.5f, cfg);
        private static string PercentOfQuarter(SimConfig cfg) => Percent(cfg.MaxBoost * 0.25f, cfg);

        private static string Percent(float boost, SimConfig cfg) =>
            (boost / cfg.MaxBoost * 100f).ToString("0") + "%";
    }
}
