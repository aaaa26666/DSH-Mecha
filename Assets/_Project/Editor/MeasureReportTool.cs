using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using DSH.Simulation;

namespace DSH.Editor
{
    /// <summary>
    /// `docs/MEASURE.md` 的重算入口（阶段 2 交付物「脚本生成的逐帧实测输出」）。
    ///
    /// 场景定义在模拟层的 `MeasureReport` 里，这里只负责取帧数据、渲染、落盘 ——
    /// 数值改动后跑一次这个菜单，实测表就跟着变；守卫断言在 `MeasureReportTests`。
    /// </summary>
    public static class MeasureReportTool
    {
        private const string CsvPath = "Assets/_Project/Data/framedata/a/moves.csv";
        private const string OutputPath = "docs/MEASURE.md";

        [MenuItem("DSH/训练/重写 docs/MEASURE.md", priority = 40)]
        public static void Rewrite()
        {
            MoveSet moves = LoadMoves();
            if (moves == null) return;

            string text = MeasureReport.Render(new SimConfig(), moves);
            string full = Path.GetFullPath(Path.Combine(Application.dataPath, "..", OutputPath));
            File.WriteAllText(full, text, new UTF8Encoding(false));
            AssetDatabase.Refresh();
            Debug.Log("[DSH] 实测表已重写：" + full
                      + "\n  场景：" + MeasureReport.ScenarioFrames + " 帧 / 双方 Cost "
                      + MeasureReport.CharacterMilliCost + " / 间距 " + MeasureReport.StartSeparationMeters + "m");
        }

        [MenuItem("DSH/训练/预览 docs/MEASURE.md", priority = 41)]
        public static void Preview()
        {
            MoveSet moves = LoadMoves();
            if (moves == null) return;
            Debug.Log("[DSH] 实测表预览（未落盘）：\n" + MeasureReport.Render(new SimConfig(), moves));
        }

        private static MoveSet LoadMoves()
        {
            if (!File.Exists(CsvPath))
            {
                Debug.LogError("[DSH] 找不到帧数据：" + CsvPath + "（先跑 DSH/场景/生成阶段 2 灰盒测试场）");
                return null;
            }

            MovesParseResult parsed = MovesCsv.Parse(File.ReadAllText(CsvPath));
            if (parsed.Ok) return new MoveSet(parsed.Rows);

            foreach (CsvError error in parsed.Errors) Debug.LogError(CsvPath + ": " + error);
            return null;
        }
    }
}
