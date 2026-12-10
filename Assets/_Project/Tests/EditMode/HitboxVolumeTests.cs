using NUnit.Framework;
using DSH.Simulation;

namespace DSH.Tests.EditMode
{
    public class HitboxVolumeTests
    {
        private static MoveSet CustomMeleeMoveSet(float hitboxHeight, float reach = 2.5f, float radius = 0.25f)
        {
            string csv =
                "id,name_zh,type,startup,active,recovery,cancel_from,cancel_to,hitbox_from,hitbox_to,hitbox_reach,hitbox_radius,hitbox_height,damage,hitstop,stun,down,knockback,ammo,cooldown,boost_cost,boost_burst,lock_turn,notes\n" +
                $"low_high,测试挥击,melee,4,3,10,7,bd,4,6,{reach:F2},{radius:F2},{hitboxHeight:F2},50,4,15,0,1.0,-1,0,0,0,0,测试高度受击框\n";
            MovesParseResult parsed = MovesCsv.Parse(csv);
            Assert.IsTrue(parsed.Ok, string.Join(" | ", parsed.Errors));
            return new MoveSet(parsed.Rows);
        }

        private static MoveSet CustomProjectileMoveSet(float hitboxHeight, float radius = 0.20f)
        {
            string csv =
                "id,name_zh,type,startup,active,recovery,cancel_from,cancel_to,hitbox_from,hitbox_to,hitbox_reach,hitbox_radius,hitbox_height,damage,hitstop,stun,down,knockback,ammo,cooldown,reload,boost_cost,boost_burst,lock_turn,air_stop,proj_speed,proj_homing,notes\n" +
                $"proj_test,测试弹丸,ranged,3,3,12,8,bd,3,5,15.0,{radius:F2},{hitboxHeight:F2},40,2,12,0,1.0,5,0,60,0,0,0,1,30.0,0.0,水平弹丸\n";
            MovesParseResult parsed = MovesCsv.Parse(csv);
            Assert.IsTrue(parsed.Ok, string.Join(" | ", parsed.Errors));
            return new MoveSet(parsed.Rows);
        }

        [Test]
        public void StandingHurtboxCoversFull2MeterCharacterFromFeetToHead()
        {
            SimConfig cfg = TestMovesets.Config();
            var world = new SimWorld(cfg);
            world.AddFighter(CustomMeleeMoveSet(1.2f), 2000, Vec2.Zero, 0f, 0);

            Capsule3 hurt = world.HurtboxOf(0);
            float bottomEnvelope = hurt.Start.Z - hurt.Radius;
            float topEnvelope = hurt.End.Z + hurt.Radius;

            Assert.LessOrEqual(bottomEnvelope, 0.05f, "站立受击框底部应贴近地面覆盖脚部");
            Assert.GreaterOrEqual(topEnvelope, 1.95f, "站立受击框顶部应覆盖 2.00m 角色头部");
            Assert.AreEqual(cfg.HurtRadius, hurt.Radius, 1e-4f);
        }

        [TestCase(0.25f, 1, TestName = "LowLegStrikeHitsFullBodyHurtbox")]
        [TestCase(1.90f, 1, TestName = "HighHeadStrikeHitsFullBodyHurtbox")]
        [TestCase(2.90f, 0, TestName = "OverHeadStrikeMissesHurtbox")]
        public void MeleeAttackHitsStrictlyByAttackHitboxVsFullBodyHurtbox(float attackHeight, int expectedHits)
        {
            var world = new SimWorld(TestMovesets.Config());
            MoveSet moves = CustomMeleeMoveSet(attackHeight);
            FighterSim attacker = world.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
            world.AddFighter(moves, 2000, new Vec2(1.8f, 0f), MechMath.Pi, 1);

            world.Step(new[] { TestMovesets.Frame(0, pressed: InputButtons.Melee), InputFrame.Empty(0) });
            for (int t = 1; t <= 20; t++)
                world.Step(new[] { InputFrame.Empty(t), InputFrame.Empty(t) });

            Assert.AreEqual(expectedHits, attacker.HitsLanded);
        }

        [Test]
        public void DownStateCompressesHurtboxSoHighHorizontalAttackWhiffs()
        {
            SimConfig cfg = TestMovesets.Config();
            Capsule3 downHurt = HurtboxBuilder.ForFighter(new Vec2(1.8f, 0f), 0f, FighterState.Down, cfg);
            float downTop = downHurt.End.Z + downHurt.Radius;
            Assert.Less(downTop, 1.0f, "倒地状态受击框顶部应明显压低贴地");

            // 高度 1.6m 的水平攻击框（半径 0.25m → 最低点 1.35m）不应击中倒地受击框
            var highAttack = new Capsule3(new Vec3(0f, 0f, 1.6f), new Vec3(2.5f, 0f, 1.6f), 0.25f);
            bool hit = CombatSweep.AttackHitboxHitsHurtbox(highAttack, new Vec3(1f, 0f, 0f), downHurt, downHurt);
            Assert.IsFalse(hit, "高位水平攻击框应从倒地受击框上方掠过不命中");
        }

        [TestCase(0.25f, 1, TestName = "ProjectileHitsLegs")]
        [TestCase(1.20f, 1, TestName = "ProjectileHitsChest")]
        [TestCase(1.90f, 1, TestName = "ProjectileHitsHead")]
        [TestCase(2.70f, 0, TestName = "ProjectileAboveHeadMisses")]
        public void ProjectileHitsTargetStrictlyByCapsuleHitboxVsHurtbox(float muzzleHeight, int expectedHits)
        {
            var world = new SimWorld(TestMovesets.Config());
            MoveSet moves = CustomProjectileMoveSet(muzzleHeight);
            FighterSim shooter = world.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
            world.AddFighter(moves, 2000, new Vec2(6.0f, 0f), MechMath.Pi, 1);

            world.Step(new[] { TestMovesets.Frame(0, pressed: InputButtons.Shoot), InputFrame.Empty(0) });
            for (int t = 1; t <= 40; t++)
                world.Step(new[] { InputFrame.Empty(t), InputFrame.Empty(t) });

            Assert.AreEqual(expectedHits, shooter.HitsLanded);
        }

        [Test]
        public void ActiveAttackHitboxOnlyExistsDuringActiveHitboxWindow()
        {
            var world = new SimWorld(TestMovesets.Config());
            MoveSet moves = CustomMeleeMoveSet(1.2f);
            FighterSim attacker = world.AddFighter(moves, 2000, Vec2.Zero, 0f, 0);
            world.AddFighter(moves, 2000, new Vec2(10f, 0f), MechMath.Pi, 1);

            world.Step(new[] { TestMovesets.Frame(0, pressed: InputButtons.Melee), InputFrame.Empty(0) });

            int activeBoxFrames = 0;
            for (int t = 1; t <= 20; t++)
            {
                world.Step(new[] { InputFrame.Empty(t), InputFrame.Empty(t) });
                bool hasBox = world.TryGetActiveAttackHitbox(0, out Capsule3 box);
                if (hasBox)
                {
                    activeBoxFrames++;
                    Assert.AreEqual(MovePhase.Active, attacker.Move.Phase);
                    Assert.Greater(box.Radius, 0f);
                    Assert.Greater(box.SegmentLength, 0f);
                }
            }

            Assert.AreEqual(3, activeBoxFrames, "攻击 Hitbox 应且仅应在 Active 的 3 个判定帧存在");
        }
    }
}
