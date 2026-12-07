using System.Collections.Generic;
using System.IO;

namespace DSH.Simulation
{
    /// <summary>
    /// 输入序列回放（`Q28` / `G2-16`）：只存输入，不存视频。
    /// 模拟层确定性成立，所以"同一输入序列 → 同一结果"是可断言的。
    ///
    /// 现状（阶段 2 增量 1）：单机体的录制与重放。
    /// 尚未做：多机体对齐录制、命中数导出、回放文件落盘（见变更记录里的刻意未做项）。
    /// </summary>
    public sealed class ReplayBuffer
    {
        private readonly List<InputFrame> _frames = new List<InputFrame>();
        private int _cursor;

        public int Length => _frames.Count;
        public int Cursor => _cursor;
        public bool Finished => _cursor >= _frames.Count;

        public IReadOnlyList<InputFrame> Frames => _frames;

        public void Record(InputFrame frame) => _frames.Add(frame);

        /// <summary>按帧序取下一帧；播完返回 false。</summary>
        public bool TryPlayBack(out InputFrame frame)
        {
            if (_cursor >= _frames.Count)
            {
                frame = default;
                return false;
            }
            frame = _frames[_cursor];
            _cursor++;
            return true;
        }

        public void Rewind() => _cursor = 0;

        public void Clear()
        {
            _frames.Clear();
            _cursor = 0;
        }
    }
    /// <summary>Per-fighter input tracks for a training run. Replay starts from the same roster and configuration.</summary>
    public sealed class TrainingReplay
    {
        private readonly ReplayBuffer[] _tracks;
        private readonly InputFrame[] _playback;
        private sealed class OcclusionTrack : ILockOcclusionProbe
        {
            internal readonly List<bool> Samples = new List<bool>();
            internal ILockOcclusionProbe Source;
            internal int Cursor;

            public bool IsBlocked(Vec3 from, Vec3 to)
            {
                if (Source == null)
                {
                    if (Cursor >= Samples.Count) throw new InvalidDataException("Missing replay occlusion sample.");
                    return Samples[Cursor++];
                }
                bool result = Source.IsBlocked(from, to);
                Samples.Add(result);
                return result;
            }
        }

        private readonly OcclusionTrack _occlusion = new OcclusionTrack();
        private readonly List<bool> _usesOcclusion = new List<bool>();
        public int Length => _tracks.Length == 0 ? 0 : _tracks[0].Length;

        public TrainingReplay(int fighterCount)
        {
            _tracks = new ReplayBuffer[fighterCount];
            _playback = new InputFrame[fighterCount];
            for (int i = 0; i < fighterCount; i++) _tracks[i] = new ReplayBuffer();
        }

        public void RecordStep(SimWorld world, IReadOnlyList<InputFrame> inputs, LockContext context = default)
        {
            if (world.Fighters.Count != _tracks.Length || inputs.Count != _tracks.Length) throw new System.ArgumentException("Roster size changed.");
            if (world.Tick != Length) throw new System.InvalidOperationException("Missing replay tick.");
            for (int i = 0; i < inputs.Count; i++) _tracks[i].Record(inputs[i]);
            _usesOcclusion.Add(context.Occlusion != null);
            _occlusion.Source = context.Occlusion;
            world.Step(inputs, context.Occlusion == null ? context : new LockContext(context.Observer, _occlusion));
            _occlusion.Source = null;
        }

        public void Play(SimWorld freshWorld)
        {
            if (freshWorld.Tick != 0 || freshWorld.Fighters.Count != _tracks.Length)
                throw new System.ArgumentException("Replay requires the original starting roster at tick zero.");
            _occlusion.Cursor = 0;
            for (int tick = 0; tick < Length; tick++)
            {
                for (int i = 0; i < _tracks.Length; i++) _playback[i] = _tracks[i].Frames[tick];
                freshWorld.Step(_playback, _usesOcclusion[tick] ? new LockContext(Vec3.Zero, _occlusion) : default);
            }
        }

        // DSHR version 1. Store the actual input edges (including buffered taps)
        // and the physics probe answers that influenced the recorded lock state.
        public void Write(BinaryWriter writer, SimWorld world)
        {
            if (world.Tick != Length || world.Fighters.Count != _tracks.Length)
                throw new System.InvalidOperationException("Recording and world do not match.");
            writer.Write(0x52485344);
            writer.Write(1);
            writer.Write(_tracks.Length);
            writer.Write(Length);
            writer.Write(world.StateHash());
            for (int tick = 0; tick < Length; tick++)
            {
                writer.Write(_usesOcclusion[tick]);
                foreach (ReplayBuffer track in _tracks)
                {
                    InputFrame f = track.Frames[tick];
                    writer.Write(f.Tick);
                    writer.Write((int)f.Held);
                    writer.Write((int)f.Pressed);
                    writer.Write((int)f.Released);
                    writer.Write(f.MoveX);
                    writer.Write(f.MoveY);
                }
            }
            writer.Write(_occlusion.Samples.Count);
            foreach (bool answer in _occlusion.Samples) writer.Write(answer);
        }

        public static void PlayFile(BinaryReader reader, SimWorld world)
        {
            if (reader.ReadInt32() != 0x52485344 || reader.ReadInt32() != 1)
                throw new InvalidDataException("Unsupported training replay.");
            int fighters = reader.ReadInt32();
            int ticks = reader.ReadInt32();
            ulong expected = reader.ReadUInt64();
            if (fighters < 1 || fighters != world.Fighters.Count || world.Tick != 0 || ticks < 0)
                throw new InvalidDataException("Training replay requires the original starting roster.");
            var replay = new TrainingReplay(fighters);
            for (int tick = 0; tick < ticks; tick++)
            {
                replay._usesOcclusion.Add(reader.ReadBoolean());
                foreach (ReplayBuffer track in replay._tracks)
                {
                    track.Record(new InputFrame(reader.ReadInt32(), (InputButtons)reader.ReadInt32(),
                        (InputButtons)reader.ReadInt32(), (InputButtons)reader.ReadInt32(),
                        reader.ReadSByte(), reader.ReadSByte()));
                }
            }
            int answers = reader.ReadInt32();
            if (answers < 0 || answers > (long)ticks * fighters)
                throw new InvalidDataException("Invalid occlusion sample count.");
            for (int i = 0; i < answers; i++) replay._occlusion.Samples.Add(reader.ReadBoolean());
            replay.Play(world);
            if (replay._occlusion.Cursor != answers || world.StateHash() != expected)
                throw new InvalidDataException("Training replay diverged. Check the scene and move data.");
        }

        public static string MetricsCsv(SimWorld world)
        {
            var csv = new System.Text.StringBuilder("tick,fighter,hits,damage,blocks\n");
            for (int i = 0; i < world.Fighters.Count; i++)
            {
                FighterSim f = world.Fighters[i];
                csv.Append(world.Tick).Append(',').Append(i).Append(',').Append(f.HitsLanded)
                    .Append(',').Append(f.DamageDealt).Append(',').Append(f.Blocks).Append('\n');
            }
            return csv.ToString();
        }
    }

}
