using System;
using System.Collections.Generic;

namespace DSH.Simulation
{
    /// <summary>招式运镜的触发策略（表现层只读模拟层状态推导，遵循 C1 / C4）。</summary>
    public enum MoveCameraTrigger
    {
        None = 0,
        /// <summary>格斗锁定突进阶段触发（微拉近 + FOV 扩张增强迫近速度感）。</summary>
        OnRush,
        /// <summary>出招起手即触发。</summary>
        OnStart,
        /// <summary>命中确认后才切入运镜（空挥或打防被弹开时不劫持镜头）。</summary>
        OnHit,
        /// <summary>两段式终结技：从前段命中派生起手即切近景蓄力，本段命中后爆发拉远 + FOV 冲出。</summary>
        OnChainedStartAndHit,
        /// <summary>不改机位，仅在弹丸发射瞬间给一次短促 FOV 脉冲（主射等远程立回招式）。</summary>
        FovPulseOnProjectile,
    }

    /// <summary>当前招式运镜所处阶段（供 HUD 调试与单测断言）。</summary>
    public enum MoveCameraStage
    {
        None = 0,
        Rush,
        Active,
        Charge,
        Impact,
        FovOnly,
    }

    /// <summary>
    /// 单招的运镜配置（EXVS 实战克制风：水平偏角控制在 ±45° 以内，保留战场余光；
    /// 距离硬底 ≥ 2.5m 满足 §5.4 规则）。
    /// </summary>
    public readonly struct MoveCameraPreset
    {
        public readonly string MoveId;
        public readonly MoveCameraTrigger Trigger;
        public readonly bool OverridePose;

        public readonly float YawOffsetDeg;
        public readonly float YawEndOffsetDeg;
        public readonly float PitchDeg;
        public readonly float Distance;
        public readonly float LookAtWeight;
        public readonly float LookHeightOffset;
        public readonly float FovDeltaDeg;

        public readonly float BlendInSeconds;
        public readonly float BlendOutSeconds;

        // 第二阶段（OnChainedStartAndHit 命中爆发用）
        public readonly float ImpactYawOffsetDeg;
        public readonly float ImpactPitchDeg;
        public readonly float ImpactDistance;
        public readonly float ImpactLookAtWeight;
        public readonly float ImpactFovDeltaDeg;

        public MoveCameraPreset(
            string moveId,
            MoveCameraTrigger trigger,
            bool overridePose,
            float yawOffsetDeg,
            float yawEndOffsetDeg,
            float pitchDeg,
            float distance,
            float lookAtWeight,
            float lookHeightOffset,
            float fovDeltaDeg,
            float blendInSeconds,
            float blendOutSeconds,
            float impactYawOffsetDeg = 0f,
            float impactPitchDeg = 10f,
            float impactDistance = 5.2f,
            float impactLookAtWeight = 0.5f,
            float impactFovDeltaDeg = 6f)
        {
            MoveId = moveId;
            Trigger = trigger;
            OverridePose = overridePose;
            YawOffsetDeg = yawOffsetDeg;
            YawEndOffsetDeg = yawEndOffsetDeg;
            PitchDeg = pitchDeg;
            Distance = distance;
            LookAtWeight = lookAtWeight;
            LookHeightOffset = lookHeightOffset;
            FovDeltaDeg = fovDeltaDeg;
            BlendInSeconds = blendInSeconds;
            BlendOutSeconds = blendOutSeconds;
            ImpactYawOffsetDeg = impactYawOffsetDeg;
            ImpactPitchDeg = impactPitchDeg;
            ImpactDistance = impactDistance;
            ImpactLookAtWeight = impactLookAtWeight;
            ImpactFovDeltaDeg = impactFovDeltaDeg;
        }
    }

    /// <summary>招式运镜的一次纯数学解算结果（逻辑坐标系 Vec3，Z 为高度）。</summary>
    public readonly struct MoveCameraPlan
    {
        public readonly bool Active;
        public readonly bool HasPoseOverride;
        public readonly MoveCameraStage Stage;
        public readonly Vec3 Position;
        public readonly Vec3 LookAt;
        public readonly float YawOffsetDeg;
        public readonly float Distance;
        public readonly float RollDeg;
        public readonly float FovDeltaDeg;
        public readonly float BlendInSeconds;
        public readonly float BlendOutSeconds;

        public static MoveCameraPlan Inactive => new MoveCameraPlan(
            false, false, MoveCameraStage.None, Vec3.Zero, Vec3.Zero, 0f, 0f, 0f, 0.08f, 0.14f);

        public MoveCameraPlan(
            bool active,
            bool hasPoseOverride,
            MoveCameraStage stage,
            Vec3 position,
            Vec3 lookAt,
            float yawOffsetDeg,
            float distance,
            float fovDeltaDeg,
            float blendInSeconds,
            float blendOutSeconds,
            float rollDeg = 0f)
        {
            Active = active;
            HasPoseOverride = hasPoseOverride;
            Stage = stage;
            Position = position;
            LookAt = lookAt;
            YawOffsetDeg = yawOffsetDeg;
            Distance = distance;
            RollDeg = rollDeg;
            FovDeltaDeg = fovDeltaDeg;
            BlendInSeconds = blendInSeconds;
            BlendOutSeconds = blendOutSeconds;
        }
    }

    /// <summary>
    /// 招式运镜纯数学解算器（C1 / C2 / C3 / C4 合规，可在纯 .NET fast 层完整单测）。
    ///
    /// 设计原则（EXVS 实战克制风）：
    ///   1. 水平偏角严格克制在 ±45° 以内，不切正脸大特写、不破坏周边战场视野；
    ///   2. 普通格斗段（N1 / N2）严格“命中才切镜头”，空挥与打防弹开绝不劫持镜头；
    ///   3. 终结段（N3）采用两段式演出：从 N2 命中派生起手即切近景聚焦蓄力，命中瞬间拉远 + FOV 冲出；
    ///   4. 主射（hibiki_main）不改机位，仅在弹丸生成瞬间给短促 FOV 脉冲；
    ///   5. 任何 BD / Step 取消、受击、打防弹开、收招结束时立刻返回 Inactive，交由表现层干净平滑退回锁定镜头。
    /// </summary>
    public static class MoveCameraSolver
    {
        public const float MinFloorClearance = 0.85f;
        public const float HardMinDistance = 2.5f;
        public const float MaxRestrainedYawDeg = 45f;

        /// <summary>格斗锁定突进阶段的通用运镜配置。</summary>
        public static readonly MoveCameraPreset MeleeRushPreset = new MoveCameraPreset(
            moveId: "__melee_rush",
            trigger: MoveCameraTrigger.OnRush,
            overridePose: true,
            yawOffsetDeg: 0f,
            yawEndOffsetDeg: 0f,
            pitchDeg: 13f,
            distance: 4.9f,
            lookAtWeight: 0.42f,
            lookHeightOffset: 0.1f,
            fovDeltaDeg: 3.0f,
            blendInSeconds: 0.08f,
            blendOutSeconds: 0.14f);

        private static readonly Dictionary<string, MoveCameraPreset> DefaultPresets =
            new Dictionary<string, MoveCameraPreset>(StringComparer.OrdinalIgnoreCase)
            {
                // 主射（音击波）：远程立回不改机位，仅出弹瞬间轻推 FOV 脉冲
                ["hibiki_main"] = new MoveCameraPreset(
                    moveId: "hibiki_main",
                    trigger: MoveCameraTrigger.FovPulseOnProjectile,
                    overridePose: false,
                    yawOffsetDeg: 0f,
                    yawEndOffsetDeg: 0f,
                    pitchDeg: 0f,
                    distance: 0f,
                    lookAtWeight: 0f,
                    lookHeightOffset: 0f,
                    fovDeltaDeg: 2.5f,
                    blendInSeconds: 0.03f,
                    blendOutSeconds: 0.12f),

                // N1 左拳：命中后轻度左侧偏角收紧构图
                ["hibiki_n1"] = new MoveCameraPreset(
                    moveId: "hibiki_n1",
                    trigger: MoveCameraTrigger.OnHit,
                    overridePose: true,
                    yawOffsetDeg: -18f,
                    yawEndOffsetDeg: -22f,
                    pitchDeg: 12f,
                    distance: 4.6f,
                    lookAtWeight: 0.45f,
                    lookHeightOffset: 0.05f,
                    fovDeltaDeg: -2.0f,
                    blendInSeconds: 0.06f,
                    blendOutSeconds: 0.14f),

                // N2 360°回旋踢：命中后低角克制侧扫，顺旋转方向从 +30° 轻扫到 +42°
                ["hibiki_n2"] = new MoveCameraPreset(
                    moveId: "hibiki_n2",
                    trigger: MoveCameraTrigger.OnHit,
                    overridePose: true,
                    yawOffsetDeg: 30f,
                    yawEndOffsetDeg: 42f,
                    pitchDeg: 5f,
                    distance: 4.4f,
                    lookAtWeight: 0.48f,
                    lookHeightOffset: 0.0f,
                    fovDeltaDeg: -2.5f,
                    blendInSeconds: 0.06f,
                    blendOutSeconds: 0.14f),

                // N3 右蓄力重拳：两段式高潮
                //   蓄力段（N2 命中派生起手即入镜）：近景聚焦蓄力（+34°，3.8m，FOV -4.5°）
                //   爆发段（N3 命中瞬间）：稍微拉远追吹飞（+28°，5.4m，FOV +6.5°）
                ["hibiki_n3"] = new MoveCameraPreset(
                    moveId: "hibiki_n3",
                    trigger: MoveCameraTrigger.OnChainedStartAndHit,
                    overridePose: true,
                    yawOffsetDeg: 34f,
                    yawEndOffsetDeg: 38f,
                    pitchDeg: 6f,
                    distance: 3.8f,
                    lookAtWeight: 0.28f,
                    lookHeightOffset: 0.08f,
                    fovDeltaDeg: -4.5f,
                    blendInSeconds: 0.06f,
                    blendOutSeconds: 0.18f,
                    impactYawOffsetDeg: 28f,
                    impactPitchDeg: 10f,
                    impactDistance: 5.4f,
                    impactLookAtWeight: 0.55f,
                    impactFovDeltaDeg: 6.5f),

                // 横格各段的命中构图。派生从前段结束机位起步，沿同一条锁定轴换侧。
                ["hibiki_s1"] = new MoveCameraPreset(
                    "hibiki_s1", MoveCameraTrigger.OnHit, true,
                    yawOffsetDeg: 32f, yawEndOffsetDeg: 44f, pitchDeg: -3f, distance: 3.85f,
                    lookAtWeight: 0.44f, lookHeightOffset: -0.16f, fovDeltaDeg: -2f,
                    blendInSeconds: 0.045f, blendOutSeconds: 0.10f),
                ["hibiki_s2"] = new MoveCameraPreset(
                    "hibiki_s2", MoveCameraTrigger.OnChainedStartAndHit, true,
                    yawOffsetDeg: -28f, yawEndOffsetDeg: -43f, pitchDeg: 3f, distance: 4.05f,
                    lookAtWeight: 0.48f, lookHeightOffset: 0.08f, fovDeltaDeg: 2f,
                    blendInSeconds: 0.04f, blendOutSeconds: 0.10f),
                ["hibiki_s3"] = new MoveCameraPreset(
                    "hibiki_s3", MoveCameraTrigger.OnChainedStartAndHit, true,
                    yawOffsetDeg: -43f, yawEndOffsetDeg: 34f, pitchDeg: -4f, distance: 3.5f,
                    lookAtWeight: 0.36f, lookHeightOffset: 0.10f, fovDeltaDeg: -5f,
                    blendInSeconds: 0.034f, blendOutSeconds: 0.13f,
                    impactYawOffsetDeg: 45f, impactPitchDeg: 16f, impactDistance: 6.1f,
                    impactLookAtWeight: 0.55f, impactFovDeltaDeg: 9f),
            };

        public static bool TryGetPreset(string moveId, out MoveCameraPreset preset)
        {
            if (string.IsNullOrEmpty(moveId))
            {
                preset = default;
                return false;
            }
            return DefaultPresets.TryGetValue(moveId, out preset);
        }

        /// <summary>
        /// 按当前玩家与目标状态纯函数解算招式运镜目标。
        /// </summary>
        /// <param name="enabled">全局招式运镜开关（F5）。</param>
        /// <param name="player">玩家模拟器（只读）。</param>
        /// <param name="playerFoot">插值后的玩家脚底逻辑坐标。</param>
        /// <param name="playerFacing">插值后的玩家朝向（弧度）。</param>
        /// <param name="targetFoot">插值后的锁定目标脚底逻辑坐标。</param>
        /// <param name="chainedFromHit">本招是否是从前一段已命中招式直接派生而来（用于 N2→N3 起手聚焦）。</param>
        /// <param name="cfg">全局配置。</param>
        public static MoveCameraPlan Evaluate(
            bool enabled,
            FighterSim player,
            Vec3 playerFoot,
            float playerFacing,
            Vec3 targetFoot,
            bool chainedFromHit,
            SimConfig cfg)
        {
            if (!enabled || player == null) return MoveCameraPlan.Inactive;

            // 任何非攻击态、打防弹开硬直、或无当前招式，立刻退出运镜
            if (player.State != FighterState.Attack || player.InGuardRecoil || player.Move == null)
                return MoveCameraPlan.Inactive;

            MoveRuntime move = player.Move;
            if (move.HasLandedBlock) return MoveCameraPlan.Inactive;

            if (move.SideSign != 0 && (move.Row.Id == "hibiki_s1" || move.Row.Id == "hibiki_s2" || move.Row.Id == "hibiki_s3"))
                return SideKickPlan(player, playerFoot, playerFacing, targetFoot, chainedFromHit, cfg);

            // 其余格斗仍使用通用突进镜头。
            if (move.InRush && move.Row.Type == MoveType.Melee)
            {
                float rushYaw = (move.Row.HasRushCurve && move.SideSign != 0)
                    ? move.SideSign * 12f
                    : MeleeRushPreset.YawOffsetDeg;
                return BuildPosePlan(
                    MeleeRushPreset,
                    MoveCameraStage.Rush,
                    playerFoot,
                    playerFacing,
                    targetFoot,
                    rushYaw,
                    MeleeRushPreset.PitchDeg,
                    MeleeRushPreset.Distance,
                    MeleeRushPreset.LookAtWeight,
                    MeleeRushPreset.FovDeltaDeg,
                    cfg);
            }

            if (!TryGetPreset(move.Row.Id, out MoveCameraPreset preset))
                return MoveCameraPlan.Inactive;

            // 横格连段根据起手绕枪方向（SideSign = -1 左 / +1 右）自动镜像水平运镜偏角
            float yawMirror = move.SideSign < 0 ? -1f : 1f;

            switch (preset.Trigger)
            {
                case MoveCameraTrigger.FovPulseOnProjectile:
                {
                    if (!move.HasSpawnedProjectile) return MoveCameraPlan.Inactive;
                    // 弹丸发射后持续 10 帧线性衰减，不改机位
                    int sinceSpawn = move.Frame - move.Row.Startup;
                    if (sinceSpawn < 0 || sinceSpawn > 10) return MoveCameraPlan.Inactive;
                    float decay = 1f - (sinceSpawn / 10f);
                    return new MoveCameraPlan(
                        active: true,
                        hasPoseOverride: false,
                        stage: MoveCameraStage.FovOnly,
                        position: Vec3.Zero,
                        lookAt: Vec3.Zero,
                        yawOffsetDeg: 0f,
                        distance: 0f,
                        fovDeltaDeg: preset.FovDeltaDeg * decay,
                        blendInSeconds: preset.BlendInSeconds,
                        blendOutSeconds: preset.BlendOutSeconds);
                }

                case MoveCameraTrigger.OnStart:
                {
                    float t = move.Row.TotalFrames > 1
                        ? MechMath.Clamp((float)move.Frame / (move.Row.TotalFrames - 1), 0f, 1f)
                        : 0f;
                    float yaw = yawMirror * MechMath.Lerp(preset.YawOffsetDeg, preset.YawEndOffsetDeg, t);
                    return BuildPosePlan(
                        preset,
                        MoveCameraStage.Active,
                        playerFoot,
                        playerFacing,
                        targetFoot,
                        yaw,
                        preset.PitchDeg,
                        preset.Distance,
                        preset.LookAtWeight,
                        preset.FovDeltaDeg,
                        cfg);
                }

                case MoveCameraTrigger.OnHit:
                {
                    if (!move.HasLandedHit) return MoveCameraPlan.Inactive;
                    float denom = MechMath.Max(1f, move.Row.TotalFrames - move.Row.Startup);
                    float t = MechMath.Clamp((float)(move.Frame - move.Row.Startup) / denom, 0f, 1f);
                    float yaw = yawMirror * MechMath.Lerp(preset.YawOffsetDeg, preset.YawEndOffsetDeg, t);
                    return BuildPosePlan(
                        preset,
                        MoveCameraStage.Active,
                        playerFoot,
                        playerFacing,
                        targetFoot,
                        yaw,
                        preset.PitchDeg,
                        preset.Distance,
                        preset.LookAtWeight,
                        preset.FovDeltaDeg,
                        cfg);
                }

                case MoveCameraTrigger.OnChainedStartAndHit:
                {
                    // 阶段二：本段已命中 → 爆发拉远 + FOV 冲出
                    if (move.HasLandedHit)
                    {
                        return BuildPosePlan(
                            preset,
                            MoveCameraStage.Impact,
                            playerFoot,
                            playerFacing,
                            targetFoot,
                            yawMirror * preset.ImpactYawOffsetDeg,
                            preset.ImpactPitchDeg,
                            preset.ImpactDistance,
                            preset.ImpactLookAtWeight,
                            preset.ImpactFovDeltaDeg,
                            cfg);
                    }

                    // 阶段一：从前段命中派生进来且尚在前摇/持续蓄力期 → 起手即切近景聚焦
                    if (chainedFromHit && move.Frame < move.Row.Startup + move.Row.Active)
                    {
                        float chargeLen = MechMath.Max(1f, move.Row.Startup);
                        float t = MechMath.Clamp((float)move.Frame / chargeLen, 0f, 1f);
                        float yaw = yawMirror * MechMath.Lerp(preset.YawOffsetDeg, preset.YawEndOffsetDeg, t);
                        return BuildPosePlan(
                            preset,
                            MoveCameraStage.Charge,
                            playerFoot,
                            playerFacing,
                            targetFoot,
                            yaw,
                            preset.PitchDeg,
                            preset.Distance,
                            preset.LookAtWeight,
                            preset.FovDeltaDeg,
                            cfg);
                    }

                    return MoveCameraPlan.Inactive;
                }

                default:
                    return MoveCameraPlan.Inactive;
            }
        }

        // 横格镜头以逻辑帧为时间轴。顿帧中 Move.Frame 停止，改用剩余顿帧推进冲击镜头。
        private static float Ease(float t)
        {
            t = MechMath.Clamp(t, 0f, 1f);
            return t * t * (3f - 2f * t);
        }

        private static MoveCameraPlan SideKickPlan(FighterSim player, Vec3 foot, float facing,
            Vec3 target, bool chained, SimConfig cfg)
        {
            MoveRuntime move = player.Move;
            MoveRow row = move.Row;
            MoveCameraPreset preset = DefaultPresets[row.Id];
            float side = move.SideSign;
            MoveCameraPlan Shot(MoveCameraStage stage, float yaw, float pitch, float distance,
                float weight, float height, float fov, float bank) =>
                BuildPosePlan(preset, stage, foot, facing, target, side * yaw, pitch, distance,
                    weight, fov, cfg, side * bank, height);

            if (move.InRush)
            {
                // 扫向外侧，近身压低；按剩余距离收敛，短距离起手也不会跳机位。
                float gap = Vec3.PlanarDistance(foot, target);
                float t = Ease(1f - (gap - row.RushStop) / MechMath.Max(0.01f, row.RushRange - row.RushStop));
                return Shot(MoveCameraStage.Rush, MechMath.Lerp(9f, 25f, t), MechMath.Lerp(14f, 5f, t),
                    MechMath.Lerp(5.4f, 4.55f, t), 0.40f, 0f, 6f, MechMath.Lerp(2f, 5f, t));
            }

            bool first = row.Id == "hibiki_s1";
            bool second = row.Id == "hibiki_s2";
            if (!move.HasLandedHit)
            {
                // 仅延续已有突进或命中派生；贴身无突进空挥保持锁定构图。
                if ((first ? move.RushTraveled <= 0f : !chained) || move.Frame > row.HitboxTo)
                    return MoveCameraPlan.Inactive;
                float t = Ease(move.Frame / MechMath.Max(1f, row.Startup));
                if (first)
                    return Shot(MoveCameraStage.Rush, MechMath.Lerp(25f, preset.YawOffsetDeg, t),
                        MechMath.Lerp(5f, preset.PitchDeg, t), MechMath.Lerp(4.55f, preset.Distance, t),
                        MechMath.Lerp(0.40f, preset.LookAtWeight, t), preset.LookHeightOffset * t,
                        MechMath.Lerp(6f, preset.FovDeltaDeg, t), MechMath.Lerp(5f, 3f, t));

                MoveCameraPreset prev = DefaultPresets[second ? "hibiki_s1" : "hibiki_s2"];
                float arc = 4f * t * (1f - t);
                return Shot(MoveCameraStage.Charge,
                    MechMath.Lerp(prev.YawEndOffsetDeg, second ? preset.YawOffsetDeg : preset.YawEndOffsetDeg, t),
                    MechMath.Lerp(second ? 1f : 12f, preset.PitchDeg, t) + arc * (second ? 7f : 4f),
                    MechMath.Lerp(prev.Distance, preset.Distance, t) + arc * 0.32f,
                    MechMath.Lerp(prev.LookAtWeight, preset.LookAtWeight, t),
                    MechMath.Lerp(prev.LookHeightOffset, preset.LookHeightOffset, t) - (second ? 0f : arc * 0.12f),
                    MechMath.Lerp(prev.FovDeltaDeg, preset.FovDeltaDeg, t),
                    MechMath.Lerp(second ? 1f : -1f, second ? -5f : 5f, t));
            }

            float hit = Ease(1f - player.HitstopFrames / MechMath.Max(1f, row.Hitstop));
            if (first || second)
            {
                float t = 0.6f * hit + 0.4f * Ease((move.Frame - row.Startup) /
                    MechMath.Max(1f, row.CancelFrom - row.Startup));
                return Shot(MoveCameraStage.Active, MechMath.Lerp(preset.YawOffsetDeg, preset.YawEndOffsetDeg, t),
                    MechMath.Lerp(preset.PitchDeg, second ? 12f : 1f, t), preset.Distance,
                    preset.LookAtWeight, preset.LookHeightOffset, preset.FovDeltaDeg,
                    MechMath.Lerp(second ? -5f : 3f, second ? -1f : 1f, t));
            }

            // 旋风脚在顿帧内拉开，随后沿击飞方向留白，回收倾角和视野脉冲。
            float settle = Ease((move.Frame - row.Startup) / 18f);
            return Shot(MoveCameraStage.Impact,
                MechMath.Lerp(preset.YawEndOffsetDeg, preset.ImpactYawOffsetDeg, hit) - 22f * settle,
                MechMath.Lerp(preset.PitchDeg, preset.ImpactPitchDeg, hit) - 5f * settle,
                MechMath.Lerp(preset.Distance, preset.ImpactDistance, hit) - 0.6f * settle,
                MechMath.Lerp(preset.LookAtWeight, preset.ImpactLookAtWeight, hit), preset.LookHeightOffset,
                preset.ImpactFovDeltaDeg * (1f - settle), MechMath.Lerp(5f, -3f, hit) * (1f - settle));
        }

        private static MoveCameraPlan BuildPosePlan(
            MoveCameraPreset preset,
            MoveCameraStage stage,
            Vec3 playerFoot,
            float playerFacing,
            Vec3 targetFoot,
            float yawOffsetDeg,
            float pitchDeg,
            float distance,
            float lookAtWeight,
            float fovDeltaDeg,
            SimConfig cfg,
            float rollDeg = 0f,
            float? lookHeight = null)
        {
            float clampedYaw = MechMath.Clamp(yawOffsetDeg, -MaxRestrainedYawDeg, MaxRestrainedYawDeg);
            float clampedDist = MechMath.Max(distance, HardMinDistance);
            float pitchRad = MechMath.DegreesToRadians(MechMath.Clamp(pitchDeg, -15f, 55f));
            float yawRad = MechMath.DegreesToRadians(clampedYaw);

            // 基准轴：远离目标的方向（玩家背后）
            Vec2 away = (playerFoot.Planar - targetFoot.Planar).Normalized;
            if (away.SqrLength <= 1e-8f) away = -Vec2.FromAngle(playerFacing);

            float cosYaw = MechMath.Cos(yawRad);
            float sinYaw = MechMath.Sin(yawRad);
            Vec2 armDir = new Vec2(
                away.X * cosYaw - away.Y * sinYaw,
                away.X * sinYaw + away.Y * cosYaw).Normalized;

            float horiz = clampedDist * MechMath.Cos(pitchRad);
            float vert = clampedDist * MechMath.Sin(pitchRad);

            Vec3 up = new Vec3(0f, 0f, 1f);
            Vec3 playerChest = playerFoot + up * cfg.ChestHeight;
            Vec3 targetChest = targetFoot + up * cfg.ChestHeight;
            Vec3 lookAt = Vec3.Lerp(playerChest, targetChest, MechMath.Clamp(lookAtWeight, 0f, 1f))
                          + up * (lookHeight ?? preset.LookHeightOffset);

            Vec3 position = playerChest
                            + Vec3.FromPlanar(armDir, 0f) * horiz
                            + up * vert;

            // 防穿地底线：不低于地面 + 0.85m
            float minZ = MinFloorClearance;
            if (position.Z < minZ) position = new Vec3(position.X, position.Y, minZ);

            return new MoveCameraPlan(
                active: true,
                hasPoseOverride: preset.OverridePose,
                stage: stage,
                position: position,
                lookAt: lookAt,
                yawOffsetDeg: clampedYaw,
                distance: clampedDist,
                fovDeltaDeg: fovDeltaDeg,
                blendInSeconds: preset.BlendInSeconds,
                blendOutSeconds: preset.BlendOutSeconds,
                rollDeg: rollDeg);
        }
    }
}
