using NUnit.Framework;
using DSH.Simulation;

namespace DSH.Tests.EditMode
{
    /// <summary>
    /// 对应 §5.1 硬规则：越界即失败并报行号，不静默修正。
    /// </summary>
    public class MovesCsvTests
    {
        private const string Header =
            "id,name_zh,type,startup,active,recovery,cancel_from,cancel_to," +
            "hitbox_from,hitbox_to,hitbox_reach,hitbox_radius,hitbox_height," +
            "damage,hitstop,stun,down,knockback,ammo,cooldown,boost_cost,boost_burst,lock_turn,notes";

        private static string Csv(params string[] rows) => Header + "\n" + string.Join("\n", rows);

        private const string ValidBr = "br,光束步枪,ranged,8,1,11,22,bd;step,8,8,12.0,1.0,1.3,90,1,0,0,4.0,-1,0,0,0,0,备注";
        private const string ValidBs = "bs,光束军刀,melee,6,10,11,18,bd;step,6,15,2.2,1.15,2.35,180,3,22,0,9.0,-1,0,24,0,1,格斗";

        [Test]
        public void ParsesValidTable()
        {
            var r = MovesCsv.Parse(Csv(ValidBr, ValidBs));

            Assert.IsTrue(r.Ok, "合法表应无错误，实际：" + string.Join(" | ", r.Errors));
            Assert.AreEqual(2, r.Rows.Count);

            var bs = r.Rows.Find(x => x.Id == "bs");
            Assert.AreEqual(27, bs.TotalFrames, "6+10+11 = 27 帧");
            Assert.AreEqual(MoveType.Melee, bs.Type);
            Assert.IsTrue(bs.LockTurn);
        }

        [Test]
        public void PhaseIsPureFunctionOfFrame()
        {
            var r = MovesCsv.Parse(Csv(ValidBs));
            var bs = r.Rows[0];

            Assert.AreEqual(MovePhase.Startup, bs.PhaseAt(0));
            Assert.AreEqual(MovePhase.Startup, bs.PhaseAt(5));
            Assert.AreEqual(MovePhase.Active, bs.PhaseAt(6), "第 6 帧进入持続");
            Assert.AreEqual(MovePhase.Active, bs.PhaseAt(15));
            Assert.AreEqual(MovePhase.Recovery, bs.PhaseAt(16));
            Assert.AreEqual(MovePhase.Recovery, bs.PhaseAt(26));
            Assert.AreEqual(MovePhase.Done, bs.PhaseAt(27));
        }

        [Test]
        public void HitboxOnlyExistsInsideActiveFrames()
        {
            var r = MovesCsv.Parse(Csv(ValidBs));
            var bs = r.Rows[0];

            Assert.IsFalse(bs.HasHitboxAt(5), "発生帧不得有判定");
            Assert.IsTrue(bs.HasHitboxAt(6));
            Assert.IsTrue(bs.HasHitboxAt(15));
            Assert.IsFalse(bs.HasHitboxAt(16), "後摇帧不得有判定");
        }

        [Test]
        public void HitboxBeyondActiveIsRejected()
        {
            // hitbox_to = 20 越过 6+10-1 = 15
            string bad = "bs,刀,melee,6,10,11,18,bd,6,20,2.2,1.15,2.35,180,3,22,0,9.0,-1,0,24,0,1,";
            var r = MovesCsv.Parse(Csv(bad));

            Assert.IsFalse(r.Ok);
            Assert.That(r.Errors.Exists(e => e.Column == "hitbox_to" && e.Message.Contains("越过")), Is.True);
            Assert.AreEqual(2, r.Errors.Find(e => e.Column == "hitbox_to").Line, "应报数据行行号");
        }

        [Test]
        public void CancelBeforeActiveEndsIsRejected()
        {
            // cancel_from = 10 早于 6+10 = 16
            string bad = "bs,刀,melee,6,10,11,10,bd,6,15,2.2,1.15,2.35,180,3,22,0,9.0,-1,0,24,0,1,";
            var r = MovesCsv.Parse(Csv(bad));

            Assert.IsFalse(r.Ok);
            Assert.That(r.Errors.Exists(e => e.Column == "cancel_from"), Is.True);
        }

        [Test]
        public void DuplicateIdIsRejected()
        {
            var r = MovesCsv.Parse(Csv(ValidBs, ValidBs));

            Assert.IsFalse(r.Ok);
            Assert.That(r.Errors.Exists(e => e.Column == "id" && e.Message.Contains("重复")), Is.True);
        }

        [Test]
        public void MissingRequiredColumnIsRejected()
        {
            string headerMissingRecovery = Header.Replace(",recovery", "");
            var r = MovesCsv.Parse(headerMissingRecovery + "\n" + ValidBr);

            Assert.IsFalse(r.Ok);
            Assert.That(r.Errors.Exists(e => e.Message.Contains("表头缺少必需列")), Is.True);
        }

        [Test]
        public void NonIntegerFrameIsRejected()
        {
            string bad = "br,枪,ranged,8.5,1,11,22,bd,8,8,12.0,1.0,1.3,90,1,0,0,4.0,-1,0,0,0,0,";
            var r = MovesCsv.Parse(Csv(bad));

            Assert.IsFalse(r.Ok);
            Assert.That(r.Errors.Exists(e => e.Column == "startup" && e.Message.Contains("不是整数")), Is.True);
        }

        [Test]
        public void QuotedFieldMayContainComma()
        {
            string row = "br,枪,ranged,8,1,11,22,bd,8,8,12.0,1.0,1.3,90,1,0,0,4.0,-1,0,0,0,0,\"备注, 含逗号\"";
            var r = MovesCsv.Parse(Csv(row));

            Assert.IsTrue(r.Ok, string.Join(" | ", r.Errors));
            Assert.AreEqual(1, r.Rows.Count);
        }

        [Test]
        public void CommentLinesAreIgnored()
        {
            var r = MovesCsv.Parse(Csv("# 这是注释", ValidBr));

            Assert.IsTrue(r.Ok);
            Assert.AreEqual(1, r.Rows.Count);
        }

        [Test]
        public void EmptyTextIsRejected()
        {
            var r = MovesCsv.Parse("");
            Assert.IsFalse(r.Ok);
        }

        [Test]
        public void OptionalReloadAndAirStopColumnsParseAndDefaultCleanly()
        {
            var legacy = MovesCsv.Parse(Csv(ValidBr));
            Assert.IsTrue(legacy.Ok);
            Assert.AreEqual(0, legacy.Rows[0].Reload, "未提供 reload 列时缺省为 0");
            Assert.IsFalse(legacy.Rows[0].AirStop, "未提供 air_stop 列时缺省为 false");

            string extHeader = Header + ",reload,air_stop,proj_speed,proj_homing";
            string hibikiRow = "hibiki_main,音击波,ranged,9,4,12,13,bd;step;melee;special,9,12,12.0,0.9,1.4,60,4,26,0,2.0,3,0,0,0,1,\"音击波\",90,1,36.0,60.0";
            var parsed = MovesCsv.Parse(extHeader + "\n" + hibikiRow);
            Assert.IsTrue(parsed.Ok, string.Join(" | ", parsed.Errors));
            Assert.AreEqual(90, parsed.Rows[0].Reload);
            Assert.IsTrue(parsed.Rows[0].AirStop);
            Assert.AreEqual(36.0f, parsed.Rows[0].ProjSpeed, 1e-4f);
            Assert.AreEqual(60.0f, parsed.Rows[0].ProjHoming, 1e-4f);
            Assert.IsTrue(parsed.Rows[0].IsProjectile);

            string negativeReload = "hibiki_main,音击波,ranged,9,4,12,13,bd,9,12,12.0,0.9,1.4,60,4,26,0,2.0,3,0,0,0,1,\"音击波\",-5,1,36.0,60.0";
            var bad = MovesCsv.Parse(extHeader + "\n" + negativeReload);
            Assert.IsFalse(bad.Ok);
            Assert.IsTrue(bad.Errors.Exists(e => e.Column == "reload"));

            string negativeSpeed = "hibiki_main,音击波,ranged,9,4,12,13,bd,9,12,12.0,0.9,1.4,60,4,26,0,2.0,3,0,0,0,1,\"音击波\",90,1,-10.0,60.0";
            var badSpeed = MovesCsv.Parse(extHeader + "\n" + negativeSpeed);
            Assert.IsFalse(badSpeed.Ok);
            Assert.IsTrue(badSpeed.Errors.Exists(e => e.Column == "proj_speed"));
        }
    }
}
