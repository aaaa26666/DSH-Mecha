using System.IO;
using System.Linq;
using NUnit.Framework;
using DSH.Simulation;

namespace DSH.Tests.EditMode
{
    /// <summary>
    /// `docs/MEASURE.md` 的漂移守卫（`G2-9` / `G2-15`）。
    ///
    /// 这份表是**生成物**，不是手写结论。改了手感数值、改了帧数据、改了靶机节奏，
    /// 这里就会红 —— 红的意思不是"改坏了"，而是"该重算实测输出并写进文档"。
    /// 重算入口：Unity 菜单 `DSH/训练/重写 docs/MEASURE.md`。
    /// </summary>
    public class MeasureReportTests
    {
        private static string ProjectRoot()
        {
            var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Assets/_Project/Data/framedata/a/moves.csv")) &&
                    File.Exists(Path.Combine(dir.FullName, "docs/MEASURE.md"))) return dir.FullName;
                dir = dir.Parent;
            }
            throw new FileNotFoundException("找不到工程根（含 Assets/_Project/Data/framedata/a/moves.csv）");
        }

        private static MoveSet SceneMoves()
        {
            string path = Path.Combine(ProjectRoot(), "Assets/_Project/Data/framedata/a/moves.csv");
            MovesParseResult parsed = MovesCsv.Parse(File.ReadAllText(path));
            Assert.IsTrue(parsed.Ok, "场景帧数据本身不合法：" + path);
            return new MoveSet(parsed.Rows);
        }

        private static string Normalize(string text) => text.Replace("\r\n", "\n").TrimEnd();

        [Test]
        public void MeasureTableMatchesTheGenerator()
        {
            string generated = Normalize(MeasureReport.Render(new SimConfig(), SceneMoves()));
            string path = Path.Combine(ProjectRoot(), "docs/MEASURE.md");
            string committed = Normalize(File.ReadAllText(path));
            if (generated == committed) return;

            string dump = Path.Combine(ProjectRoot(), "Logs/MEASURE.generated.md");
            Directory.CreateDirectory(Path.GetDirectoryName(dump));
            File.WriteAllText(dump, generated);
            Assert.Fail("docs/MEASURE.md 与生成器输出不一致。生成结果已写到 " + dump
                        + " —— 确认数值改动是想要的之后，用它覆盖 docs/MEASURE.md"
                        + "（或跑 Unity 菜单 DSH/训练/重写 docs/MEASURE.md）。");
        }

        [Test]
        public void TheScenarioLandsThreeShotsOnTheRecordedFrames()
        {
            var world = new SimWorld(new SimConfig());
            MoveSet moves = SceneMoves();
            FighterSim player = world.AddFighter(moves, MeasureReport.CharacterMilliCost, Vec2.Zero, 0f);
            FighterSim dummy = world.AddFighter(moves, MeasureReport.CharacterMilliCost,
                new Vec2(MeasureReport.StartSeparationMeters, 0f), (float)System.Math.PI);

            var hitTicks = new System.Collections.Generic.List<int>();
            int previous = 0;
            for (int tick = 0; tick < MeasureReport.ScenarioFrames; tick++)
            {
                world.Step(new[]
                {
                    InputFrame.Empty(tick),
                    TrainingDummy.Sample(DummyMode.Shoot, tick, dummy, player),
                });
                if (dummy.HitsLanded > previous)
                {
                    hitTicks.Add(tick);
                    Assert.AreEqual(FighterState.Hitstun, player.State, "命中当场必须进受击硬直");
                    Assert.Greater(player.HitstopFrames, 0, "命中必须带停顿");
                    previous = dummy.HitsLanded;
                }
            }

            CollectionAssert.AreEqual(new[] { 8, 98, 188 }, hitTicks,
                "靶机每 90F 一枪、起手 8F：命中帧应为 8 / 98 / 188");
            Assert.AreEqual(3, dummy.HitsLanded);
            Assert.AreEqual(180, dummy.DamageDealt);
            Assert.AreEqual(0, player.HitsLanded, "玩家全程静止，不该有命中");
        }

        [Test]
        public void BoostUseTableMatchesTheAnchorFractions()
        {
            var cfg = new SimConfig();
            Assert.AreEqual(6, MeasureReport.BoostUses(cfg, 1500, true));
            Assert.AreEqual(6, MeasureReport.BoostUses(cfg, 2000, true));
            Assert.AreEqual(7, MeasureReport.BoostUses(cfg, 2500, true));
            Assert.AreEqual(8, MeasureReport.BoostUses(cfg, 3000, true));
            Assert.AreEqual(5, MeasureReport.BoostUses(cfg, 1500, false));
            Assert.AreEqual(5, MeasureReport.BoostUses(cfg, 2000, false));
            Assert.AreEqual(5, MeasureReport.BoostUses(cfg, 2500, false));
            Assert.AreEqual(6, MeasureReport.BoostUses(cfg, 3000, false));
        }

        [Test]
        public void LandingStunSentenceUsesTheSameNumbersAsTheCurve()
        {
            var cfg = new SimConfig();
            string report = MeasureReport.Render(cfg, SceneMoves());
            StringAssert.Contains("硬直 " + cfg.LandingStunFrames(cfg.MaxBoost * 0.5f, false) + " 帧", report);
            StringAssert.Contains("剩余 25% 时 " + cfg.LandingStunFrames(cfg.MaxBoost * 0.25f, false) + " 帧", report);
            StringAssert.Contains("过热时 " + cfg.LandingStunFrames(cfg.MaxBoost, true) + " 帧", report);
        }
    }
}
