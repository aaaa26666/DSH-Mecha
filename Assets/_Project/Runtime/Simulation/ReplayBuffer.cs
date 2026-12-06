using System.Collections.Generic;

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
}
