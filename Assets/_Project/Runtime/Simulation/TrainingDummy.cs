namespace DSH.Simulation
{
    public enum DummyMode { Stationary, Shoot, Guard, Melee, Evasion }

    public static class TrainingDummy
    {
        /// <summary>开火/动作周期（逻辑帧）。`docs/MEASURE.md` 的实测表按这个节奏出枪，改成一处两边同步。</summary>
        public const int FirePeriodFrames = 90;

        public static InputFrame Sample(DummyMode mode, int tick, FighterSim dummy, FighterSim player)
        {
            if (!dummy.Alive || !player.Alive) return InputFrame.Empty(tick);
            int phase = tick % FirePeriodFrames;
            InputButtons press = InputButtons.None;
            InputButtons held = InputButtons.None;
            sbyte x = 0, y = 0;
            switch (mode)
            {
                case DummyMode.Shoot:
                    if (phase == 0) press = InputButtons.Shoot;
                    break;
                case DummyMode.Melee:
                    if ((player.Position - dummy.Position).Length > 2.5f) y = 1;
                    else if (dummy.State == FighterState.Idle || dummy.State == FighterState.Walk) press = InputButtons.Melee;
                    break;
                case DummyMode.Guard:
                    held = InputButtons.Guard;
                    if (dummy.State != FighterState.Guard) press = held;
                    break;
                case DummyMode.Evasion:
                    // Same seed per fire cycle on replay. Double tap or BD to either side.
                    uint choice = unchecked((uint)(tick / FirePeriodFrames + 1) * 2654435761u);
                    if (phase == 0 || phase == 3) x = (sbyte)((choice & 0x80000000u) == 0 ? -1 : 1);
                    if (phase == 0 && (choice & 0x40000000u) != 0) press = InputButtons.Boost;
                    break;
            }
            return new InputFrame(tick, held | press, press, InputButtons.None, x, y);
        }
    }
}
