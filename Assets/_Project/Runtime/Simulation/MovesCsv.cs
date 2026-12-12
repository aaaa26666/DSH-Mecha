using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DSH.Simulation
{
    public enum MoveType
    {
        Ranged,
        Melee,
        Special,
        Awaken,
    }

    /// <summary>一行帧数据。字段与 docs/FRAMEDATA-SPEC（§5.1）一一对应。</summary>
    [Serializable]
    public struct MoveRow
    {
        public string Id;
        public string NameZh;
        public MoveType Type;
        public int Startup;
        public int Active;
        public int Recovery;
        public int CancelFrom;
        public string CancelTo;
        public int HitboxFrom;
        public int HitboxTo;
        public float HitboxReach;
        public float HitboxRadius;
        public float HitboxHeight;
        public int Damage;
        public int Hitstop;
        public int Stun;
        public int Down;
        public float Knockback;
        public int Ammo;
        public int Cooldown;
        public float BoostCost;
        public float BoostBurst;
        public bool LockTurn;
        public int Reload;
        public bool AirStop;
        public float ProjSpeed;
        public float ProjHoming;
        public float RushSpeed;
        public float RushRange;
        public float RushStop;
        public bool WhiffLock;
        public float RushCurveDeg;

        public MoveRow(string id, string nameZh, MoveType type, int startup, int active, int recovery,
                       int cancelFrom, string cancelTo, int hitboxFrom, int hitboxTo,
                       float hitboxReach, float hitboxRadius, float hitboxHeight,
                       int damage, int hitstop, int stun, int down, float knockback,
                       int ammo, int cooldown, float boostCost, float boostBurst, bool lockTurn,
                       int reload = 0, bool airStop = false, float projSpeed = 0f, float projHoming = 0f,
                       float rushSpeed = 0f, float rushRange = 0f, float rushStop = 0f, bool whiffLock = false,
                       float rushCurveDeg = 0f)
        {
            Id = id; NameZh = nameZh; Type = type;
            Startup = startup; Active = active; Recovery = recovery;
            CancelFrom = cancelFrom; CancelTo = cancelTo;
            HitboxFrom = hitboxFrom; HitboxTo = hitboxTo;
            HitboxReach = hitboxReach; HitboxRadius = hitboxRadius; HitboxHeight = hitboxHeight;
            Damage = damage; Hitstop = hitstop; Stun = stun; Down = down; Knockback = knockback;
            Ammo = ammo; Cooldown = cooldown;
            BoostCost = boostCost; BoostBurst = boostBurst; LockTurn = lockTurn;
            Reload = reload; AirStop = airStop;
            ProjSpeed = projSpeed; ProjHoming = projHoming;
            RushSpeed = rushSpeed; RushRange = rushRange; RushStop = rushStop; WhiffLock = whiffLock;
            RushCurveDeg = rushCurveDeg;
        }

        /// <summary>是否为独立飞行弹丸（proj_speed &gt; 0）；否则沿用身前即时扫掠判定。</summary>
        public bool IsProjectile => ProjSpeed > SimConfig.Epsilon;

        /// <summary>是否配置了格斗起手锁定高速突进。</summary>
        public bool HasMeleeRush => RushSpeed > SimConfig.Epsilon && RushRange > SimConfig.Epsilon;

        /// <summary>是否配置了横向绕枪弧线突进（rush_curve_deg &gt; 0，供横格方向路由与弧线速度解算）。</summary>
        public bool HasRushCurve => RushCurveDeg > SimConfig.Epsilon;

        /// <summary>三段总长（发生+持续+收招）。</summary>
        public int TotalFrames => Startup + Active + Recovery;

        /// <summary>某帧是否处在持続帧且判定生效。</summary>
        public bool HasHitboxAt(int frame) => frame >= HitboxFrom && frame <= HitboxTo;

        /// <summary>某帧的相位（纯函数，不存字段 —— C4）。</summary>
        public MovePhase PhaseAt(int frame)
        {
            if (frame < 0) return MovePhase.None;
            if (frame < Startup) return MovePhase.Startup;
            if (frame < Startup + Active) return MovePhase.Active;
            if (frame < TotalFrames) return MovePhase.Recovery;
            return MovePhase.Done;
        }
    }

    public enum MovePhase
    {
        None,
        Startup,
        Active,
        Recovery,
        Done,
    }

    public readonly struct CsvError
    {
        public readonly int Line;
        public readonly string Column;
        public readonly string Message;

        public CsvError(int line, string column, string message)
        {
            Line = line;
            Column = column;
            Message = message;
        }

        public override string ToString() =>
            "行 " + Line + (string.IsNullOrEmpty(Column) ? "" : " [" + Column + "]") + ": " + Message;
    }

    public sealed class MovesParseResult
    {
        public readonly List<MoveRow> Rows = new List<MoveRow>();
        public readonly List<CsvError> Errors = new List<CsvError>();
        public bool Ok => Errors.Count == 0;
    }

    /// <summary>
    /// 帧数据 CSV 解析与校验。纯 C#，不依赖引擎，因此可脱离 Unity 单测（G1-6）。
    ///
    /// 硬规则（§5.1）：
    ///   - 全部帧数为整数逻辑帧，不接受小数
    ///   - hitbox_from &gt;= startup
    ///   - hitbox_to &lt;= startup + active - 1 且 &gt;= hitbox_from
    ///   - cancel_from 为 -1 或 &gt;= startup + active
    ///   - 任一不满足：解析失败并报行号，不静默修正
    /// </summary>
    public static class MovesCsv
    {
        public const int MinStartup = 1;
        public const int MaxStartup = 60;
        public const int MinActive = 1;
        public const int MaxActive = 30;
        public const int MinRecovery = 1;
        public const int MaxRecovery = 90;

        public static readonly string[] RequiredColumns =
        {
            "id", "name_zh", "type", "startup", "active", "recovery",
            "cancel_from", "cancel_to",
            "hitbox_reach", "hitbox_radius", "hitbox_height",
            "damage", "hitstop", "stun", "down", "knockback",
            "ammo", "cooldown", "boost_cost", "boost_burst", "lock_turn",
        };

        public static MovesParseResult Parse(string text)
        {
            var result = new MovesParseResult();
            if (string.IsNullOrWhiteSpace(text))
            {
                result.Errors.Add(new CsvError(0, "", "文件为空"));
                return result;
            }

            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

            var headerIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            int headerLine = -1;
            string[] header = null;

            for (int i = 0; i < lines.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(lines[i])) continue;
                if (lines[i].TrimStart().StartsWith("#")) continue;
                header = SplitCsvLine(lines[i]);
                headerLine = i + 1;
                for (int c = 0; c < header.Length; c++)
                    headerIndex[header[c].Trim()] = c;
                break;
            }

            if (header == null)
            {
                result.Errors.Add(new CsvError(0, "", "找不到表头行"));
                return result;
            }

            foreach (string col in RequiredColumns)
            {
                if (!headerIndex.ContainsKey(col))
                    result.Errors.Add(new CsvError(headerLine, col, "表头缺少必需列"));
            }
            if (result.Errors.Count > 0) return result;

            var seenIds = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            for (int i = headerLine; i < lines.Length; i++)
            {
                string raw = lines[i];
                if (string.IsNullOrWhiteSpace(raw)) continue;
                if (raw.TrimStart().StartsWith("#")) continue;

                int lineNo = i + 1;
                string[] cells = SplitCsvLine(raw);
                if (cells.Length < header.Length)
                    result.Errors.Add(new CsvError(lineNo, "", "列数少于表头 (" + cells.Length + "/" + header.Length + ")"));

                string Get(string col)
                {
                    if (!headerIndex.TryGetValue(col, out int idx)) return "";
                    return idx < cells.Length ? cells[idx].Trim() : "";
                }

                int Int(string col, int fallback)
                {
                    string s = Get(col);
                    if (string.IsNullOrEmpty(s)) return fallback;
                    if (!int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
                    {
                        result.Errors.Add(new CsvError(lineNo, col, "不是整数: \"" + s + "\""));
                        return fallback;
                    }
                    return v;
                }

                float Float(string col, float fallback)
                {
                    string s = Get(col);
                    if (string.IsNullOrEmpty(s)) return fallback;
                    if (!float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v))
                    {
                        result.Errors.Add(new CsvError(lineNo, col, "不是数字: \"" + s + "\""));
                        return fallback;
                    }
                    return v;
                }

                string id = Get("id");
                if (string.IsNullOrEmpty(id))
                {
                    result.Errors.Add(new CsvError(lineNo, "id", "不能为空"));
                    continue;
                }
                if (seenIds.TryGetValue(id, out int firstLine))
                    result.Errors.Add(new CsvError(lineNo, "id", "重复的 id（首次出现在行 " + firstLine + "）"));
                else
                    seenIds[id] = lineNo;

                string typeText = Get("type");
                if (!TryParseType(typeText, out MoveType type))
                    result.Errors.Add(new CsvError(lineNo, "type", "非法类型: \"" + typeText + "\"（可选 ranged/melee/special/awaken）"));

                int startup = Int("startup", -1);
                int active = Int("active", -1);
                int recovery = Int("recovery", -1);

                if (startup < MinStartup || startup > MaxStartup)
                    result.Errors.Add(new CsvError(lineNo, "startup", "超出范围 " + MinStartup + ".." + MaxStartup + "，实际 " + startup));
                if (active < MinActive || active > MaxActive)
                    result.Errors.Add(new CsvError(lineNo, "active", "超出范围 " + MinActive + ".." + MaxActive + "，实际 " + active));
                if (recovery < MinRecovery || recovery > MaxRecovery)
                    result.Errors.Add(new CsvError(lineNo, "recovery", "超出范围 " + MinRecovery + ".." + MaxRecovery + "，实际 " + recovery));

                int hitboxFrom = Int("hitbox_from", startup);
                int hitboxTo = Int("hitbox_to", startup + active - 1);
                int cancelFrom = Int("cancel_from", -1);

                if (startup > 0 && active > 0)
                {
                    if (hitboxFrom < startup)
                        result.Errors.Add(new CsvError(lineNo, "hitbox_from", "早于发生帧 (" + hitboxFrom + " < " + startup + ")"));
                    if (hitboxTo < hitboxFrom)
                        result.Errors.Add(new CsvError(lineNo, "hitbox_to", "早于 hitbox_from (" + hitboxTo + " < " + hitboxFrom + ")"));
                    if (hitboxFrom <= startup + active - 1 && hitboxTo > startup + active - 1)
                        result.Errors.Add(new CsvError(lineNo, "hitbox_to", "越过持続帧末帧 (" + hitboxTo + " > " + (startup + active - 1) + ")"));

                    if (cancelFrom != -1 && cancelFrom < startup + active)
                        result.Errors.Add(new CsvError(lineNo, "cancel_from", "早于持続帧结束 (" + cancelFrom + " < " + (startup + active) + ")"));
                }

                int damage = Int("damage", 0);
                if (damage < 0)
                    result.Errors.Add(new CsvError(lineNo, "damage", "不能为负"));

                int reload = Int("reload", 0);
                if (reload < 0)
                    result.Errors.Add(new CsvError(lineNo, "reload", "不能为负"));

                float projSpeed = Float("proj_speed", 0f);
                if (projSpeed < 0f)
                    result.Errors.Add(new CsvError(lineNo, "proj_speed", "不能为负"));

                float projHoming = Float("proj_homing", 0f);
                if (projHoming < 0f)
                    result.Errors.Add(new CsvError(lineNo, "proj_homing", "不能为负"));

                float rushSpeed = Float("rush_speed", 0f);
                if (rushSpeed < 0f)
                    result.Errors.Add(new CsvError(lineNo, "rush_speed", "不能为负"));

                float rushRange = Float("rush_range", 0f);
                if (rushRange < 0f)
                    result.Errors.Add(new CsvError(lineNo, "rush_range", "不能为负"));

                float rushStop = Float("rush_stop", 0f);
                if (rushStop < 0f)
                    result.Errors.Add(new CsvError(lineNo, "rush_stop", "不能为负"));

                float rushCurveDeg = Float("rush_curve_deg", 0f);
                if (float.IsNaN(rushCurveDeg) || rushCurveDeg < 0f || rushCurveDeg > 85f)
                    result.Errors.Add(new CsvError(lineNo, "rush_curve_deg", "超出范围 0..85，实际 " + rushCurveDeg));

                if (result.Errors.Count > 0 && result.Errors[result.Errors.Count - 1].Line == lineNo)
                    continue; // 本行已有硬错误，不再构造行数据

                result.Rows.Add(new MoveRow(
                    id,
                    Get("name_zh"),
                    type,
                    startup, active, recovery,
                    cancelFrom, Get("cancel_to"),
                    hitboxFrom, hitboxTo,
                    Float("hitbox_reach", 0f), Float("hitbox_radius", 0f), Float("hitbox_height", 0f),
                    damage, Int("hitstop", 0), Int("stun", 0), Int("down", 0), Float("knockback", 0f),
                    Int("ammo", -1), Int("cooldown", 0),
                    Float("boost_cost", 0f), Float("boost_burst", 0f),
                    ParseBool(Get("lock_turn")),
                    reload,
                    ParseBool(Get("air_stop")),
                    projSpeed,
                    projHoming,
                    rushSpeed,
                    rushRange,
                    rushStop,
                    ParseBool(Get("whiff_lock")),
                    rushCurveDeg));
            }

            return result;
        }

        private static bool TryParseType(string s, out MoveType type)
        {
            switch ((s ?? "").Trim().ToLowerInvariant())
            {
                case "ranged": type = MoveType.Ranged; return true;
                case "melee": type = MoveType.Melee; return true;
                case "special": type = MoveType.Special; return true;
                case "awaken": type = MoveType.Awaken; return true;
                default: type = MoveType.Ranged; return false;
            }
        }

        private static bool ParseBool(string s)
        {
            s = (s ?? "").Trim();
            return s == "1" || s.Equals("true", StringComparison.OrdinalIgnoreCase) || s.Equals("yes", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>支持双引号包裹（notes 里可能带逗号），不支持字段内换行。</summary>
        public static string[] SplitCsvLine(string line)
        {
            var cells = new List<string>();
            var sb = new StringBuilder();
            bool inQuotes = false;

            for (int i = 0; i < line.Length; i++)
            {
                char ch = line[i];
                if (inQuotes)
                {
                    if (ch == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                        else inQuotes = false;
                    }
                    else sb.Append(ch);
                }
                else
                {
                    if (ch == '"') inQuotes = true;
                    else if (ch == ',') { cells.Add(sb.ToString()); sb.Length = 0; }
                    else sb.Append(ch);
                }
            }
            cells.Add(sb.ToString());
            return cells.ToArray();
        }
    }
}
