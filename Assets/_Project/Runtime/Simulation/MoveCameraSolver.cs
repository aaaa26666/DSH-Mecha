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
            float blendOutSeconds)
        {
            Active = active;
            HasPoseOverride = hasPoseOverride;
            Stage = stage;
            Position = position;
            LookAt = lookAt;
            YawOffsetDeg = yawOffsetDeg;
            Distance = distance;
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

            // 格斗锁定突进期：使用克制的迫近运镜
            if (move.InRush && move.Row.Type == MoveType.Melee)
            {
                return BuildPosePlan(
                    MeleeRushPreset,
                    MoveCameraStage.Rush,
                    playerFoot,
                    playerFacing,
                    targetFoot,
                    MeleeRushPreset.YawOffsetDeg,
                    MeleeRushPreset.PitchDeg,
                    MeleeRushPreset.Distance,
                    MeleeRushPreset.LookAtWeight,
                    MeleeRushPreset.FovDeltaDeg,
                    cfg);
            }

            if (!TryGetPreset(move.Row.Id, out MoveCameraPreset preset))
                return MoveCameraPlan.Inactive;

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
                    float yaw = MechMath.Lerp(preset.YawOffsetDeg, preset.YawEndOffsetDeg, t);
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
                    float yaw = MechMath.Lerp(preset.YawOffsetDeg, preset.YawEndOffsetDeg, t);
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
                            preset.ImpactYawOffsetDeg,
                            preset.ImpactPitchDeg,
                            preset.ImpactDistance,
                            preset.ImpactLookAtWeight,
                            preset.ImpactFovDeltaDeg,
                            cfg);
                    }

                    // 阶段一：从 N2 命中派生进来且尚在前摇/持续蓄力期 → 起手即切近景聚焦
                    if (chainedFromHit && move.Frame < move.Row.Startup + move.Row.Active)
                    {
                        float chargeLen = MechMath.Max(1f, move.Row.Startup);
                        float t = MechMath.Clamp((float)move.Frame / chargeLen, 0f, 1f);
                        float yaw = MechMath.Lerp(preset.YawOffsetDeg, preset.YawEndOffsetDeg, t);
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
            SimConfig cfg)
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
                          + up * preset.LookHeightOffset;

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
                blendOutSeconds: preset.BlendOutSeconds);
        }
    }
}
