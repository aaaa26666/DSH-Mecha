using DSH.Simulation;

namespace DSH.Tests.EditMode
{
    /// <summary>
    /// 阶段 2 测试共用夹具：招式表直接走 CSV 解析（顺带覆盖 CSV → MoveSet 这条路），
    /// 不手搓 MoveRow 的 23 个参数位置。
    /// </summary>
    public static class TestMovesets
    {
        public const string Csv =
            "id,name_zh,type,startup,active,recovery,cancel_from,cancel_to," +
            "hitbox_from,hitbox_to,hitbox_reach,hitbox_radius,hitbox_height," +
            "damage,hitstop,stun,down,knockback,ammo,cooldown,boost_cost,boost_burst,lock_turn\n" +
            "br,标准BR,ranged,8,3,12,11,bd;step,8,10,18,0.6,1.4,60,4,14,0,0,20,0,0,0,1\n" +
            "bs,标准格斗,melee,10,4,18,14,bd;step;jump,10,13,2.5,0.8,1.2,90,6,20,0,0,-1,0,0,0,1\n";

        public static MoveSet Standard()
        {
            MovesParseResult parsed = MovesCsv.Parse(Csv);
            if (!parsed.Ok)
            {
                string message = "";
                foreach (CsvError e in parsed.Errors) message += e + " | ";
                throw new System.InvalidOperationException("测试用 CSV 自身不合法: " + message);
            }
            return new MoveSet(parsed.Rows);
        }

        public static SimConfig Config()
        {
            var cfg = new SimConfig
            {
                WalkSpeed = 6f,
                BoostSpeed = 22f,
                StepSpeed = 30f,
                JumpSpeed = 14f,
                Gravity = 45f,
                StepFrames = 16,
                StepInvulnerableFrames = 10,
                GroundStepRecoveryFrames = 8,
                DefaultDownFrames = 40,
                GetUpInvulnerableFrames = 20,
            };
            return cfg;
        }

        /// <summary>造输入帧的小工具。</summary>
        public static InputFrame Frame(
            int tick,
            InputButtons pressed = InputButtons.None,
            InputButtons held = InputButtons.None,
            sbyte moveX = 0,
            sbyte moveY = 0) =>
            new InputFrame(tick, held, pressed, InputButtons.None, moveX, moveY);

        public static InputFrame Idle(int tick) => InputFrame.Empty(tick);
    }
}
