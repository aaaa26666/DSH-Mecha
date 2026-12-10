using System.Collections.Generic;
using UnityEngine;
using DSH.Simulation;

namespace DSH.Presentation
{
    /// <summary>
    /// 表现层驱动：把渲染帧时间喂给 FrameClock，按整数逻辑帧推进 SimWorld（C2 / G2-11）。
    ///
    /// 边界：这一层允许用 UnityEngine，模拟层不允许（C1）。这里只做四件事 ——
    /// 采样输入、**提供锁定观测（相机位置 / 遮挡）**、推进模拟、把结果交给视图。
    /// 判定与结算一律不写（C7）。
    ///
    /// 锁定接线（`S7` / `G2-8`）：
    ///   规则全在模拟层（`TargetLock`）。这里只干两件"表现层才有"的事：
    ///     ① 告诉它相机在哪（§5.4 的射线起点是相机，不是角色）；
    ///     ② 给它一个遮挡查询（灰盒用纯数学 AABB，正式场景可换成物理射线）。
    ///   遮挡查询两条路都留着：`lockObstacles` 优先（确定性），为空才用 `occlusionMask` 的物理射线。
    /// </summary>
    [AddComponentMenu("DSH/Simulation Driver")]
    public sealed class SimulationDriver : MonoBehaviour
    {
        [Header("数据")]
        [SerializeField, Tooltip("帧数据 CSV（§5.1）。不挂则机体没有招式，会报错。")]
        private TextAsset movesCsv;

        [SerializeField] private FrameDataAsset importedMoves;

        [SerializeField, Tooltip("玩家（0 号机体）专属帧数据 CSV（如 hibiki/moves.csv）；未挂时回退使用 movesCsv。")]
        private TextAsset playerMovesCsv;

        [SerializeField] private FrameDataAsset playerImportedMoves;

        [SerializeField, Tooltip("机体 Cost（毫点刻度）：1500 / 2000 / 2500 / 3000")]
        private int characterMilliCost = 2000;

        [SerializeField, Min(0), Tooltip("靶子数量（阶段 2 用 2 台验证 G2-8 的锁定切换）")]
        private int dummyCount = 1;

        [SerializeField, Tooltip("首个靶机的训练动作，可在 Play 中切换。")]
        private DummyMode dummyMode;

        [SerializeField, Tooltip("从训练场第 0 帧记录所有机体输入。")]
        private bool recordReplay = true;
        public DummyMode CurrentDummyMode => dummyMode;

        public void CycleDummyMode()
        {
            dummyMode = dummyMode == DummyMode.Evasion ? DummyMode.Stationary : dummyMode + 1;
        }

        public TrainingReplay Replay { get; private set; }

        [Header("输入")]
        [SerializeField, Tooltip("实现 IInputSource 的组件（通常就是同物体上的 InputSampler）")]
        private MonoBehaviour playerInputSource;

        [Header("时间")]
        [SerializeField, Min(1), Tooltip("单次同步最多补几帧，防卡顿后一次性追帧")]
        private int maxTicksPerSync = 5;

        [SerializeField, Tooltip("关闭后不推进逻辑帧（暂停/单步调试）")]
        private bool running = true;

        [Header("锁定与相机（S7 / §5.4）")]
        [SerializeField, Tooltip("是否接线锁定系统。关掉 = 退回阶段 2 增量 1 的行为（无锁定）")]
        private bool enableLockOn = true;

        [SerializeField, Tooltip("相机→目标射线的起点（§5.4）；不填则用玩家胸口")]
        private Transform cameraTransform;

        [SerializeField, Tooltip("灰盒障碍盒（纯数学遮挡，确定性最好）。由场景生成器填好。")]
        private BoxCollider[] lockObstacles;

        [SerializeField, Tooltip("没有灰盒障碍盒时改用物理射线（LayerMask = 0 表示不做遮挡判定）")]
        private LayerMask occlusionMask;

        private FrameClock _clock = new FrameClock();
        private SimWorld _world;
        private FighterSim _player;
        private IInputSource _source = new NullInputSource();
        private InputFrame[] _frameInputs;
        private ILockOcclusionProbe _occlusion;
        private Vec3[] _prevFoot;
        private float[] _prevFacing;

        public SimWorld World => _world;
        public FighterSim Player => _player;

        /// <summary>第一个靶子（阶段 2 增量 1 的既有引用，保留兼容）。</summary>
        public FighterSim Dummy => FighterAt(1);

        public FrameClock Clock => _clock;
        public bool Running { get => running; set => running = value; }
        public int Tick => _world == null ? 0 : _world.Tick;
        public bool Ready => _world != null && _player != null;

        /// <summary>玩家（0 号）的锁定状态；未接线时 null。</summary>
        public TargetLock PlayerLock => _world == null ? null : _world.LockOf(0);

        public IReadOnlyList<FighterSim> Fighters => _world == null ? null : _world.Fighters;

        public FighterSim FighterAt(int index)
        {
            if (_world == null || index < 0 || index >= _world.Fighters.Count) return null;
            return _world.Fighters[index];
        }

        public event System.Action<ProjectileEvent> OnProjectileEvent;

        private void Awake()
        {
            Build();
            if (GetComponent<ProjectileVfxManager>() == null)
                gameObject.AddComponent<ProjectileVfxManager>();
            if (GetComponent<HitboxDebugVisualizer>() == null)
                gameObject.AddComponent<HitboxDebugVisualizer>();
        }

        private void Build()
        {
            _clock = new FrameClock { MaxTicksPerSync = maxTicksPerSync < 1 ? 1 : maxTicksPerSync };

            _world = CreateTrainingWorld();
            _player = _world.Fighters[0];
            if (recordReplay) Replay = new TrainingReplay(_world.Fighters.Count);

            _occlusion = BuildOcclusionProbe();
            _frameInputs = new InputFrame[_world.Fighters.Count];
            _prevFoot = new Vec3[_world.Fighters.Count];
            _prevFacing = new float[_world.Fighters.Count];
            SnapshotFighterPoses();

            _source = playerInputSource as IInputSource;
            if (_source == null) _source = GetComponent<IInputSource>();
            if (_source == null)
            {
                Debug.LogWarning("[DSH] 没有找到 IInputSource：玩家不会动。挂一个 InputSampler 到同一物体上。");
                _source = new NullInputSource();
            }
        }

        public SimWorld ReplayFromStart()
        {
            if (Replay == null) return null;
            SimWorld world = CreateTrainingWorld();
            Replay.Play(world);
            return world;
        }

        public SimWorld ReadTrainingReplay(System.IO.BinaryReader reader)
        {
            SimWorld world = CreateTrainingWorld();
            TrainingReplay.PlayFile(reader, world);
            return world;
        }

        private SimWorld CreateTrainingWorld()
        {
            var cfg = new SimConfig();
            MoveSet commonSet = BuildMoveset();
            MoveSet playerSet = HasPlayerOverrideMoves()
                ? BuildMovesetFrom(playerImportedMoves, playerMovesCsv)
                : commonSet;

            var world = new SimWorld(cfg);
            world.AddFighter(playerSet, characterMilliCost, Vec2.Zero, 0f, 0);

            // 靶子沿 +X 排开：12m / 20m / 28m（灰盒里都在正前，够测切换）
            for (int i = 0; i < Mathf.Max(0, dummyCount); i++)
                world.AddFighter(commonSet, characterMilliCost, new Vec2(12f + 8f * i, 0f), Mathf.PI, 1);

            if (enableLockOn) world.EnableLockOn();
            return world;
        }

        /// <summary>
        /// 遮挡查询的选路：灰盒盒体优先（纯数学、确定性、回放不需要额外数据）；
        /// 没有盒体但有 LayerMask 才走物理射线（属**外部输入**，回放要一并录，见 `Q28`）。
        /// </summary>
        private ILockOcclusionProbe BuildOcclusionProbe()
        {
            if (lockObstacles != null && lockObstacles.Length > 0)
            {
                var boxes = new List<LockObstacleBox>(lockObstacles.Length);
                foreach (BoxCollider col in lockObstacles)
                {
                    if (col == null) continue;
                    // BoxCollider 的轴序是 Unity 的 (x, y=up, z=forward)，逻辑层是 (x, y=forward, z=up)
                    Bounds b = col.bounds;
                    boxes.Add(LockObstacleBox.FromCenterSize(
                        b.center.x, b.center.z, b.size.x, b.size.z, b.center.y, b.size.y));
                }
                if (boxes.Count > 0) return new BoxOcclusionProbe(boxes);
            }

            if (occlusionMask.value != 0) return new PhysicsOcclusionProbe(occlusionMask);
            return null;
        }

        private bool HasPlayerOverrideMoves() => playerImportedMoves != null || playerMovesCsv != null;

        private MoveSet BuildMoveset() => BuildMovesetFrom(importedMoves, movesCsv);

        private static MoveSet BuildMovesetFrom(FrameDataAsset imported, TextAsset csv)
        {
            if (imported != null) return imported.CreateMoveSet();
            if (csv == null)
            {
                Debug.LogError("[DSH] 未挂帧数据 CSV。用 `DSH/帧数据/生成 CSV 模板` 造一份，拖进这个字段。");
                return new MoveSet(null);
            }

            MovesParseResult result = MovesCsv.Parse(csv.text);
            if (!result.Ok)
            {
                foreach (CsvError e in result.Errors) Debug.LogError("[DSH] 帧数据错误 " + e);
                return new MoveSet(null);
            }
            return new MoveSet(result.Rows);
        }

#if UNITY_EDITOR
        public void SetPlayerFrameData(TextAsset csv, FrameDataAsset imported)
        {
            playerMovesCsv = csv;
            playerImportedMoves = imported;
        }
#endif

        private void Update()
        {
            if (!running || !Ready) return;

            int steps = _clock.Sync(Time.deltaTime);
            for (int i = 0; i < steps; i++) AdvanceOneTick();
        }

        private void AdvanceOneTick()
        {
            SnapshotFighterPoses();
            for (int f = 0; f < _frameInputs.Length; f++)
                _frameInputs[f] = InputFrame.Empty(_world.Tick);

            if (_frameInputs.Length > 0) _frameInputs[0] = _source.Sample(_world.Tick);

            if (Dummy != null)
            {
                _frameInputs[1] = TrainingDummy.Sample(dummyMode, _world.Tick, Dummy, _player);
                // AI 没有摇杆：瞄准要显式收朝向，否则靶机背对玩家也照常开枪（侧移一步就全空）
                Dummy.AimAtLock();
            }
            var context = BuildLockContext();
            if (Replay != null) Replay.RecordStep(_world, _frameInputs, context);
            else _world.Step(_frameInputs, context);
            DispatchProjectileEvents();
            _clock.Advance();
        }

        private void DispatchProjectileEvents()
        {
            if (OnProjectileEvent == null || _world == null) return;
            IReadOnlyList<ProjectileEvent> events = _world.LastProjectileEvents;
            for (int i = 0; i < events.Count; i++)
                OnProjectileEvent.Invoke(events[i]);
        }

        /// <summary>单步推进一帧（调试用；判定与帧数据对拍时用得到）。</summary>
        public void StepOnce()
        {
            if (!Ready) return;
            AdvanceOneTick();
            if (!running) SnapshotFighterPoses();
        }

        /// <summary>渲染层插值后的脚底逻辑坐标（纯表现，不改模拟层 C1/C2）。</summary>
        public Vec3 InterpolatedFoot(int index)
        {
            FighterSim f = FighterAt(index);
            if (f == null) return default;
            Vec3 curr = new Vec3(f.Position.X, f.Position.Y, f.Height);
            if (!running || _prevFoot == null || index >= _prevFoot.Length) return curr;
            return Vec3.Lerp(_prevFoot[index], curr, _clock.Alpha);
        }

        /// <summary>渲染层插值后的机体朝向弧度（最短角插值，纯表现）。</summary>
        public float InterpolatedFacing(int index)
        {
            FighterSim f = FighterAt(index);
            if (f == null) return 0f;
            if (!running || _prevFacing == null || index >= _prevFacing.Length) return f.Facing;
            float prev = _prevFacing[index];
            return prev + MechMath.DeltaAngle(prev, f.Facing) * _clock.Alpha;
        }

        private void SnapshotFighterPoses()
        {
            if (_world == null || _prevFoot == null) return;
            int count = Mathf.Min(_prevFoot.Length, _world.Fighters.Count);
            for (int i = 0; i < count; i++)
            {
                FighterSim f = _world.Fighters[i];
                _prevFoot[i] = new Vec3(f.Position.X, f.Position.Y, f.Height);
                _prevFacing[i] = f.Facing;
            }
        }

        private LockContext BuildLockContext()
        {
            if (!enableLockOn || _occlusion == null)
            {
                // 仍然把观察者传进去（相机跟随时不会用到），但明确不判遮挡
                return new LockContext(ObserverPosition(), null);
            }
            return new LockContext(ObserverPosition(), _occlusion);
        }

        /// <summary>射线起点：相机（§5.4）；没有相机就退到玩家胸口。</summary>
        private Vec3 ObserverPosition()
        {
            Vector3 p = cameraTransform != null
                ? cameraTransform.position
                : new Vector3(_player.Position.X, _player.Height + 1.2f, _player.Position.Y);
            return ToLogic(p);
        }

        public ulong StateHash() => _world == null ? 0UL : _world.StateHash();

        // =====================================================================
        // 坐标搬运：Unity (x, y=up, z=forward) ↔ 逻辑 (x, y=forward, z=up)
        // =====================================================================

        public static Vec3 ToLogic(Vector3 v) => new Vec3(v.x, v.z, v.y);

        public static Vector3 ToUnity(Vec3 v) => new Vector3(v.X, v.Z, v.Y);
    }
}
