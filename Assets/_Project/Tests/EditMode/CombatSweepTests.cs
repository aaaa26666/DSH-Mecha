using NUnit.Framework;
using DSH.Simulation;

namespace DSH.Tests.EditMode
{
    public class CombatSweepTests
    {
        private static MoveSet SceneMoves()
        {
            var dir = new System.IO.DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (dir != null)
            {
                string path = System.IO.Path.Combine(dir.FullName, "Assets/_Project/Data/framedata/a/moves.csv");
                if (System.IO.File.Exists(path))
                {
                    var parsed = MovesCsv.Parse(System.IO.File.ReadAllText(path));
                    Assert.IsTrue(parsed.Ok);
                    return new MoveSet(parsed.Rows);
                }
                dir = dir.Parent;
            }
            throw new System.IO.FileNotFoundException("Stage2 moves.csv");
        }

        private static SimWorld Duel(float x, float y, out FighterSim player, out FighterSim target)
        {
            var world = new SimWorld(TestMovesets.Config());
            var moves = SceneMoves();
            player = world.AddFighter(moves, 2000, Vec2.Zero, 0f);
            target = world.AddFighter(moves, 2000, new Vec2(x, y), 3.14159f);
            return world;
        }

        [TestCase(2.5f, 0f, 1)]
        [TestCase(0f, 0.1f, 1)]
        [TestCase(0f, 3f, 0)]
        [TestCase(-0.4f, 0f, 0)]
        [TestCase(5f, 0f, 0)]
        public void MeleePoseMatrix(float x, float y, int expected)
        {
            var world = Duel(x, y, out var player, out _);
            world.Step(new[] { TestMovesets.Frame(0, InputButtons.Melee) });
            for (int i = 0; i < 60; i++)
            {
                int before = player.HitsLanded;
                world.Step(null);
                if (player.HitsLanded != before)
                {
                    Assert.AreEqual(MovePhase.Active, player.Move.Phase);
                    Assert.IsTrue(player.Move.HasHitbox);
                }
            }
            Assert.AreEqual(expected, player.HitsLanded);
            Assert.AreEqual(expected * 90, player.DamageDealt);
        }

#if UNITY_EDITOR
        [Test]
        public void CsvImportUpdatesAssetAndRejectsInvalidHitbox()
        {
            const string parent = "Assets/_Project/Data/framedata";
            string folder = "test_" + System.Guid.NewGuid().ToString("N");
            UnityEditor.AssetDatabase.CreateFolder(parent, folder);
            string path = parent + "/" + folder + "/moves.csv";
            string assetPath = System.IO.Path.ChangeExtension(path, ".asset");
            try
            {
                void Import(string csv)
                {
                    System.IO.File.WriteAllText(path, csv);
                    UnityEditor.AssetDatabase.ImportAsset(path, UnityEditor.ImportAssetOptions.ForceUpdate |
                        UnityEditor.ImportAssetOptions.ForceSynchronousImport);
                }
                Import(TestMovesets.Csv);
                var asset = UnityEditor.AssetDatabase.LoadAssetAtPath<DSH.Presentation.FrameDataAsset>(assetPath);
                Assert.IsNotNull(asset);
                Import(TestMovesets.Csv.Replace(",60,4,14,", ",75,4,14,"));
                Assert.AreEqual(75, asset.CreateMoveSet().Rows[0].Damage);
                UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Error,
                    new System.Text.RegularExpressions.Regex("moves.csv: .*2.*hitbox_to"));
                Import(TestMovesets.Csv.Replace("8,10,18,", "8,99,18,"));
                Assert.AreEqual(75, asset.CreateMoveSet().Rows[0].Damage);
            }
            finally
            {
                UnityEditor.AssetDatabase.DeleteAsset(parent + "/" + folder);
            }
        }
#endif
        [TestCase(30)]
        [TestCase(60)]
        [TestCase(144)]
        [TestCase(240)]
        public void RenderClockMatchesReferenceDuelAtEveryTick(int fps)
        {
            var reference = Duel(10f, 0f, out _, out _);
            var live = Duel(10f, 0f, out _, out _);
            live.EnableLockOn();
            reference.EnableLockOn();
            var clock = new FrameClock();
            for (int render = 0; render < fps * 5; render++)
            {
                int steps = clock.Sync(1.0 / fps);
                for (int i = 0; i < steps; i++)
                {
                    int tick = clock.Tick;
                    var frames = new[] { TestMovesets.Frame(tick, tick % 90 == 0 ? InputButtons.Shoot : InputButtons.None) };
                    live.Step(frames);
                    reference.Step(frames);
                    Assert.AreEqual(reference.StateHash(), live.StateHash());
                    clock.Advance();
                }
            }
            Assert.AreEqual(300, live.Tick);
            Assert.Greater(live.Fighters[0].HitsLanded, 0);
        }

        [Test]
        public void ThreeIncomingShotsAreEvadedByActualSteps()
        {
            var world = Duel(10f, 0f, out var player, out var dummy);
            world.EnableLockOn();
            for (int i = 0; i < 210; i++)
            {
                int phase = i % 90;
                sbyte side = (sbyte)((phase == 3 || phase == 6) ? (i / 90 % 2 == 0 ? 1 : -1) : 0);
                dummy.AimAtLock(); // 靶机是 AI：没有摇杆，瞄准要显式收朝向（`SimulationDriver` 里每帧做同一件事）
                world.Step(new[] { TestMovesets.Frame(i, moveX: side), TrainingDummy.Sample(DummyMode.Shoot, i, dummy, player) });
            }
            Assert.AreEqual(0, dummy.HitsLanded);
            Assert.AreEqual(3, player.ConsecutiveDodges);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ThreeHitsCanBeCancelledOnEachRoute(bool boost)
        {
            var world = Duel(9f, 0f, out var player, out var target);
            world.EnableLockOn();
            var previous = FighterState.Idle;
            int cancels = 0;
            for (int tick = 0; tick < 600 && cancels < 3; tick++)
            {
                InputButtons button = InputButtons.None;
                sbyte side = 0, advance = 0;
                if (player.State == FighterState.Idle || player.State == FighterState.Walk)
                {
                    Vec2 line = target.Position - player.Position;
                    // 弹道按**机身朝向**算，所以"能不能打中"要看 `Facing`，不是瞄准轴。
                    // 静止时不再自动转向（见 PROCESS v4.3），所以没对准就先走一步让机身转过来。
                    bool aimed = Vec2.Dot(line.Normalized, Vec2.FromAngle(player.Facing)) > 0.999f;
                    if (line.Length > 12f || !aimed) advance = 1;
                    else button = InputButtons.Shoot;
                }
                if (player.CancelWindowOpen)
                {
                    if (boost) button = InputButtons.Boost;
                    else if ((player.Move.Frame - player.Move.Row.CancelFrom) % 2 == 0)
                        side = (sbyte)(cancels % 2 == 0 ? 1 : -1);
                }
                previous = player.State;
                world.Step(new[] { TestMovesets.Frame(tick, button, button, side, advance) });
                if (previous == FighterState.Attack && player.State == (boost ? FighterState.BoostDash : FighterState.Step))
                    cancels++;
            }
            Assert.AreEqual(3, cancels);
            Assert.AreEqual(3, player.HitsLanded);
            Assert.AreEqual(3, boost ? player.HitToBoostCancels : player.HitToStepCancels);
        }

        [Test]
        public void RecordedDuelReplaysTwiceWithIdenticalHitsAndDamage()
        {
            var world = Duel(10f, 0f, out var player, out var dummy);
            world.EnableLockOn();
            var obstacles = new BoxOcclusionProbe(new[] { new LockObstacleBox(5f, 0f, 1f, 1f, 0f, 5f) });
            var context = new LockContext(Vec3.Zero, obstacles);
            var replay = new TrainingReplay(2);
            for (int i = 0; i < 250; i++)
            {
                var frames = new[] { TestMovesets.Idle(i), TrainingDummy.Sample(DummyMode.Shoot, i, dummy, player) };
                replay.RecordStep(world, frames, context);
            }
            Assert.AreEqual(3, dummy.HitsLanded);
            Assert.AreEqual(180, dummy.DamageDealt);
            for (int i = 0; i < 2; i++)
            {
                var copy = Duel(10f, 0f, out _, out _);
                copy.EnableLockOn();
                replay.Play(copy);
                Assert.AreEqual(world.StateHash(), copy.StateHash());
                Assert.AreEqual(TrainingReplay.MetricsCsv(world), TrainingReplay.MetricsCsv(copy));
            }
        }

        [Test]
        public void SavedReplayRestoresBothTracksAndRejectsDifferentStartingPositions()
        {
            var world = Duel(10f, 0f, out var player, out var dummy);
            world.EnableLockOn();
            var replay = new TrainingReplay(2);
            var cover = new BoxOcclusionProbe(new[] { new LockObstacleBox(5f, 0f, 1f, 1f, 0f, 5f) });
            for (int i = 0; i < 250; i++)
            {
                var inputs = new[] { TestMovesets.Idle(i), TrainingDummy.Sample(DummyMode.Shoot, i, dummy, player) };
                replay.RecordStep(world, inputs, new LockContext(Vec3.Zero, i % 2 == 0 ? cover : null));
            }
            using var bytes = new System.IO.MemoryStream();
            using var writer = new System.IO.BinaryWriter(bytes);
            replay.Write(writer, world);
            using var reader = new System.IO.BinaryReader(bytes);
            for (int i = 0; i < 2; i++)
            {
                bytes.Position = 0;
                var copy = Duel(10f, 0f, out _, out _);
                copy.EnableLockOn();
                TrainingReplay.PlayFile(reader, copy);
                Assert.AreEqual(world.StateHash(), copy.StateHash());
                Assert.AreEqual(TrainingReplay.MetricsCsv(world), TrainingReplay.MetricsCsv(copy));
            }
            bytes.Position = 0;
            var changed = Duel(40f, 0f, out _, out _);
            changed.EnableLockOn();
            Assert.Throws<System.IO.InvalidDataException>(() => TrainingReplay.PlayFile(reader, changed));
        }

        [Test]
        public void FastMovingTargetCrossesAttackBetweenSamples()
        {
            var world = Duel(2f, -4f, out var attacker, out var target);
            world.Config.WalkSpeed = 480f;
            world.Step(new[] { TestMovesets.Frame(0, InputButtons.Melee) });
            while (attacker.Move.Frame < attacker.Move.Row.HitboxFrom - 1) world.Step(null);
            target.PlaceAt(new Vec2(2f, -4f), 0f, 1.5707963f);
            world.Step(new[] { TestMovesets.Idle(world.Tick), TestMovesets.Frame(world.Tick, moveY: 1) });
            Assert.Greater(target.Position.Y, 3f);
            Assert.AreEqual(1, attacker.HitsLanded);
        }

        [Test]
        public void FacingGuardBlocksShotAndNoDamageAccumulatesDuringHitstop()
        {
            var world = Duel(10f, 0f, out var player, out var target);
            for (int i = 0; i < 40; i++)
                world.Step(new[] { TestMovesets.Frame(i, i == 0 ? InputButtons.Shoot : InputButtons.None),
                    TrainingDummy.Sample(DummyMode.Guard, i, target, player) });
            Assert.AreEqual(1, target.Blocks);
            Assert.AreEqual(0, player.DamageDealt);
        }
    }
}
