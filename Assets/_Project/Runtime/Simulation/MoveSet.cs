using System.Collections.Generic;

namespace DSH.Simulation
{
    /// <summary>
    /// 一个角色的招式表。构造之后只读（C5：运行期只读）。
    ///
    /// 顺序有语义：同类型有多条时取**先出现**的那条（CSV 行序），
    /// 不用 Dictionary 迭代顺序决定行为——那会让同一份 CSV 在不同运行时而行为不同。
    /// </summary>
    public sealed class MoveSet
    {
        private readonly List<MoveRow> _ordered;
        private readonly Dictionary<string, MoveRow> _byId;

        public MoveSet(IEnumerable<MoveRow> rows)
        {
            _ordered = new List<MoveRow>();
            _byId = new Dictionary<string, MoveRow>();

            if (rows == null) return;
            foreach (MoveRow row in rows)
            {
                if (string.IsNullOrEmpty(row.Id)) continue;
                if (_byId.ContainsKey(row.Id)) continue; // 重复 id 由 CSV 层报错，这里只做防御
                _byId.Add(row.Id, row);
                _ordered.Add(row);
            }
        }

        public int Count => _ordered.Count;

        public bool TryGet(string id, out MoveRow row)
        {
            if (id != null && _byId.TryGetValue(id, out row)) return true;
            row = default;
            return false;
        }

        /// <summary>取第一条指定类型的招式（CSV 行序优先）。</summary>
        public bool TryGetFirst(MoveType type, out MoveRow row)
        {
            for (int i = 0; i < _ordered.Count; i++)
            {
                if (_ordered[i].Type == type)
                {
                    row = _ordered[i];
                    return true;
                }
            }
            row = default;
            return false;
        }

        /// <summary>
        /// 按横向输入偏好选取格斗起手招式（CSV 行序优先）：
        ///   - preferCurved = true（左/右横格输入）：优先取第一条带弧线绕枪（rush_curve_deg &gt; 0）的 Melee；
        ///   - preferCurved = false（无横向输入 / N 格）：优先取第一条直线（rush_curve_deg == 0）的 Melee；
        ///   - 若该角色未配置对应变体（如单格斗灰盒机体），回退至第一条 Melee。
        /// </summary>
        public bool TryGetFirstMelee(bool preferCurved, out MoveRow row)
        {
            for (int i = 0; i < _ordered.Count; i++)
            {
                if (_ordered[i].Type == MoveType.Melee && _ordered[i].HasRushCurve == preferCurved)
                {
                    row = _ordered[i];
                    return true;
                }
            }
            return TryGetFirst(MoveType.Melee, out row);
        }

        public IReadOnlyList<MoveRow> Rows => _ordered;
    }
}
