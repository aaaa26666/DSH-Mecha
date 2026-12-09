namespace DSH.Simulation
{
    /// <summary>独立飞行弹丸生命周期事件（仅用于表现层只读触发特效，不参与逻辑判定 —— C1）。</summary>
    public enum ProjectileEventKind
    {
        Spawned,
        Hit,
        Blocked,
        Expired,
    }

    public readonly struct ProjectileEvent
    {
        public readonly ProjectileEventKind Kind;
        public readonly int ProjectileId;
        public readonly int OwnerIndex;
        public readonly int TargetIndex;
        public readonly string MoveId;
        public readonly Vec3 Position;
        public readonly Vec3 Direction;
        public readonly float Radius;

        public ProjectileEvent(
            ProjectileEventKind kind,
            int projectileId,
            int ownerIndex,
            int targetIndex,
            string moveId,
            Vec3 position,
            Vec3 direction,
            float radius)
        {
            Kind = kind;
            ProjectileId = projectileId;
            OwnerIndex = ownerIndex;
            TargetIndex = targetIndex;
            MoveId = moveId;
            Position = position;
            Direction = direction;
            Radius = radius;
        }
    }

    /// <summary>
    /// 模拟层独立飞行弹丸实体（纯 C#、60Hz 整数帧、全走 MechMath —— C1/C2/C3）。
    ///
    /// 核心行为（EXVS 对战手感）：
    ///   1. 招式判定首帧生成后脱离施法者独立存在（施法者立刻 BD/Step/格斗取消不影响弹丸飞行）。
    ///   2. 支持 3D 诱导转向（按 proj_homing °/s 每逻辑帧平滑朝锁定目标胸口修正，飞过目标后不倒车绕背）。
    ///   3. Step 切诱导：目标一旦进入 Step 状态，立即永久切断本弹丸诱导（HomingCut = true），改沿当前矢量直飞。
    ///   4. 飞满最大射程（HitboxReach）自动消散。
    /// </summary>
    public sealed class ProjectileSim
    {
        public readonly int Id;
        public readonly int OwnerIndex;
        public readonly int Team;
        public readonly int TargetIndex;
        public readonly MoveRow Row;
        public readonly float MaxRange;

        public Vec3 PreviousPosition { get; private set; }
        public Vec3 Position { get; private set; }
        public Vec3 Direction { get; private set; }
        public float DistanceTraveled { get; private set; }
        public int AgeFrames { get; private set; }
        public bool HomingCut { get; private set; }
        public bool Active { get; private set; } = true;

        public float Progress => MaxRange > SimConfig.Epsilon
            ? MechMath.Clamp(DistanceTraveled / MaxRange, 0f, 1f)
            : 1f;

        public ProjectileSim(
            int id,
            int ownerIndex,
            int team,
            int targetIndex,
            MoveRow row,
            Vec3 origin,
            Vec3 direction,
            float maxRange)
        {
            Id = id;
            OwnerIndex = ownerIndex;
            Team = team;
            TargetIndex = targetIndex;
            Row = row;
            MaxRange = maxRange > SimConfig.Epsilon ? maxRange : 0.1f;

            PreviousPosition = origin;
            Position = origin;
            Direction = direction.SqrLength > 1e-6f ? direction.Normalized : new Vec3(1f, 0f, 0f);
        }

        internal void CutHoming() => HomingCut = true;

        internal void Deactivate() => Active = false;

        /// <summary>三维球面转向（纯 MechMath，无万向锁、无裸 Math）。</summary>
        internal void SteerTowards(Vec3 desiredUnit, float maxRadians)
        {
            if (maxRadians <= 0f) return;
            float dot = MechMath.Clamp(Vec3.Dot(Direction, desiredUnit), -1f, 1f);
            float angle = MechMath.Acos(dot);
            if (angle <= 1e-5f) return;

            if (angle <= maxRadians)
            {
                Direction = desiredUnit;
                return;
            }

            Vec3 ortho = desiredUnit - Direction * dot;
            float orthoLen = ortho.Length;
            if (orthoLen <= 1e-6f) return;
            Vec3 orthoUnit = ortho / orthoLen;

            float c = MechMath.Cos(maxRadians);
            float s = MechMath.Sin(maxRadians);
            Direction = (Direction * c + orthoUnit * s).Normalized;
        }

        internal void Advance(float stepMeters)
        {
            PreviousPosition = Position;
            Position = Position + Direction * stepMeters;
            DistanceTraveled += stepMeters;
            AgeFrames++;
        }

        internal ulong HashInto(ulong h)
        {
            h = SimHash.Mix(h, Id);
            h = SimHash.Mix(h, OwnerIndex);
            h = SimHash.Mix(h, Team);
            h = SimHash.Mix(h, TargetIndex);
            h = SimHash.Mix(h, AgeFrames);
            h = SimHash.MixBool(h, HomingCut);
            h = SimHash.MixBool(h, Active);
            h = SimHash.MixFloat(h, Position.X);
            h = SimHash.MixFloat(h, Position.Y);
            h = SimHash.MixFloat(h, Position.Z);
            h = SimHash.MixFloat(h, Direction.X);
            h = SimHash.MixFloat(h, Direction.Y);
            h = SimHash.MixFloat(h, Direction.Z);
            h = SimHash.MixFloat(h, DistanceTraveled);
            return h;
        }
    }
}
