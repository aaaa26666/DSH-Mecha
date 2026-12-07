using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using DSH.Simulation;

namespace DSH.Editor
{
    /// <summary>
    /// 帧数据 CSV 工具。校验逻辑在 DSH.Simulation（纯 C#，可脱离 Unity 单测），
    /// 这里只做文件选择与日志输出 —— 分层边界不破。
    /// </summary>
    public static class MovesCsvTool
    {
        public const string TemplateHeader =
            "id,name_zh,type,startup,active,recovery,cancel_from,cancel_to," +
            "hitbox_from,hitbox_to,hitbox_reach,hitbox_radius,hitbox_height," +
            "damage,hitstop,stun,down,knockback,ammo,cooldown,boost_cost,boost_burst,lock_turn,notes";

        public const string TemplateRows =
            "br,光束步枪,ranged,8,1,11,11,bd;step,8,8,12.0,1.0,1.3,90,1,0,0,4.0,-1,0,0,0,0,\"标准 BR，可蓄力\"\n" +
            "bs,光束军刀,melee,6,10,11,18,bd;step,6,15,2.2,1.15,2.35,180,3,22,0,9.0,-1,0,24,0,1,\"格斗起手，锁朝向\"\n" +
            "cs,蓄力射击,ranged,24,2,20,26,bd,24,25,14.0,1.4,1.4,220,4,18,0,7.0,1,90,0,0,0,\"蓄力弹\"\n";

        [MenuItem("DSH/帧数据/生成 CSV 模板", priority = 1)]
        public static void GenerateTemplate()
        {
            string path = EditorUtility.SaveFilePanel("保存帧数据模板", "", "moves.csv", "csv");
            if (string.IsNullOrEmpty(path)) return;

            File.WriteAllText(path, TemplateHeader + "\n" + TemplateRows, new UTF8Encoding(false));

            var result = MovesCsv.Parse(TemplateHeader + "\n" + TemplateRows);
            if (result.Ok)
                Debug.Log($"[DSH] 模板已写入：{path}（{result.Rows.Count} 行，自校验通过）");
            else
                Debug.LogError($"[DSH] 模板写入成功但自校验失败，共 {result.Errors.Count} 条错误：\n" + string.Join("\n", result.Errors));

            AssetDatabase.Refresh();
        }

        [MenuItem("DSH/帧数据/校验 CSV...", priority = 2)]
        public static void ValidateCsv()
        {
            string path = EditorUtility.OpenFilePanel("选择帧数据 CSV", "", "csv");
            if (string.IsNullOrEmpty(path)) return;
            ValidatePath(path);
        }

        public static bool ValidatePath(string path)
        {
            if (!File.Exists(path))
            {
                Debug.LogError($"[DSH] 文件不存在：{path}");
                return false;
            }

            var result = MovesCsv.Parse(File.ReadAllText(path));

            if (result.Ok)
            {
                Debug.Log($"[DSH] 校验通过：{path}（{result.Rows.Count} 行）");
                return true;
            }

            var sb = new StringBuilder();
            sb.AppendLine($"[DSH] 校验失败：{path}（{result.Errors.Count} 条错误，未写入任何数据）");
            foreach (var e in result.Errors) sb.AppendLine("  " + e);
            Debug.LogError(sb.ToString());
            return false;
        }
    }
}
