using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using DSH.Presentation;
using DSH.Simulation;
using DSH.InputLayer;

namespace DSH.Editor
{
    /// <summary>
    /// 一键生成阶段 2 灰盒测试场（§5.4 结构规则的最小可玩版）：
    /// 地面 120m×120m、3 个高度层、1 根可遮挡锁定的柱、方块机体（1 玩家 + **2 靶子**）、
    /// 锁定相机、锁定指示框、训练 HUD。
    ///
    /// 为什么 2 个靶子：`G2-8` 的判据是「切换 2 目标无卡顿无丢失」，只有 1 个靶子时这条门验不了。
    /// 为什么障碍盒单独登记：锁定的遮挡判定走模拟层的纯数学 AABB（确定性），
    /// 登记进来就不依赖物理射线的加载顺序（见 `SimulationDriver.BuildOcclusionProbe`）。
    ///
    /// 生成完成后仍需**人看一眼**：机体朝向是否朝他该朝的方向（同 `GM-7` 的道理，算不出来）。
    /// </summary>
    public static class Stage2SceneTool
    {
        private const string CsvDir = "Assets/_Project/Data/framedata/a";
        private const string CsvPath = CsvDir + "/moves.csv";
        private const string ScenePath = "Assets/Scenes/Stage2_Blockout.unity";

        private const int DummyCount = 2;

        /// <summary>
        /// 起步帧数据：判定窗口全部落在持続帧内、取消窗口全部在持続之后。
        /// 数值是占位锚点，手感验收（S5/S6）后必须改，并按 C12 留改前/改后实测。
        /// </summary>
        private const string StarterCsv =
            "id,name_zh,type,startup,active,recovery,cancel_from,cancel_to," +
            "hitbox_from,hitbox_to,hitbox_reach,hitbox_radius,hitbox_height," +
            "damage,hitstop,stun,down,knockback,ammo,cooldown,boost_cost,boost_burst,lock_turn,notes\n" +
            "br,光束步枪,ranged,8,3,12,11,bd;step,8,10,18.0,0.6,1.4,60,4,14,0,4.0,-1,0,0,0,0,\"即时弹\"\n" +
            "bs,光束军刀,melee,10,4,18,14,bd;step;jump,10,13,2.5,0.8,1.2,90,6,20,0,9.0,-1,0,0,0,1,\"格斗起手\"\n";

        [MenuItem("DSH/训练/导出本局命中统计")]
        private static void ExportMetrics()
        {
            var driver = UnityEngine.Object.FindFirstObjectByType<SimulationDriver>();
            if (!Application.isPlaying || driver == null || !driver.Ready) return;
            var result = driver.ReplayFromStart() ?? driver.World;
            if (result.StateHash() != driver.StateHash())
            {
                Debug.LogError("训练回放与实战状态不一致，已取消导出。");
                return;
            }
            string path = EditorUtility.SaveFilePanel("导出训练统计", "", "training-results.csv", "csv");
            if (!string.IsNullOrEmpty(path)) File.WriteAllText(path, DSH.Simulation.TrainingReplay.MetricsCsv(result));
        }

        [MenuItem("DSH/训练/保存本局回放")]
        private static void SaveReplay()
        {
            var driver = UnityEngine.Object.FindFirstObjectByType<SimulationDriver>();
            if (!Application.isPlaying || driver == null || driver.Replay == null) return;
            string path = EditorUtility.SaveFilePanel("保存训练回放", "", "training", "dshr");
            if (string.IsNullOrEmpty(path)) return;
            string pending = path + "." + System.Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var writer = new BinaryWriter(File.Open(pending, FileMode.CreateNew)))
                    driver.Replay.Write(writer, driver.World);
                if (File.Exists(path)) File.Replace(pending, path, null);
                else File.Move(pending, path);
            }
            finally
            {
                if (File.Exists(pending)) File.Delete(pending);
            }
        }

        [MenuItem("DSH/训练/复算回放并导出统计")]
        private static void LoadReplay()
        {
            var driver = UnityEngine.Object.FindFirstObjectByType<SimulationDriver>();
            if (driver == null) return;
            string path = EditorUtility.OpenFilePanel("读取训练回放", "", "dshr");
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                using var reader = new BinaryReader(File.OpenRead(path));
                SimWorld replayed = driver.ReadTrainingReplay(reader);
                string output = EditorUtility.SaveFilePanel("导出回放统计", Path.GetDirectoryName(path),
                    Path.GetFileNameWithoutExtension(path) + "-results", "csv");
                if (!string.IsNullOrEmpty(output)) File.WriteAllText(output, TrainingReplay.MetricsCsv(replayed));
            }
            catch (IOException ex)
            {
                Debug.LogError("[DSH] 回放文件处理失败：" + ex.Message);
            }
            catch (InvalidDataException ex)
            {
                Debug.LogError("[DSH] 回放校验失败：" + ex.Message);
            }
        }

        private static readonly Color PlayerColor = new Color(0.35f, 0.62f, 1f);
        private static readonly Color DummyColor = new Color(1f, 0.45f, 0.35f);
        private static readonly Color DummyColor2 = new Color(0.95f, 0.62f, 0.25f);

        [MenuItem("DSH/场景/生成阶段 2 灰盒测试场", priority = 20)]
        public static void BuildStage2Scene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            Directory.CreateDirectory(CsvDir);
            if (!File.Exists(CsvPath)) File.WriteAllText(CsvPath, StarterCsv, new UTF8Encoding(false));
            AssetDatabase.ImportAsset(CsvPath);
            TextAsset csv = AssetDatabase.LoadAssetAtPath<TextAsset>(CsvPath);
            if (csv == null)
            {
                Debug.LogError("[DSH] 帧数据写入后加载失败：" + CsvPath);
                return;
            }

            FrameDataAsset importedMoves = FrameDataPostprocessor.Import(CsvPath);
            if (importedMoves == null) return;

            UnityEngine.SceneManagement.Scene scene =
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            BuildLighting();
            List<BoxCollider> obstacles = BuildArena();

            Transform player = BuildFighter("chr_a", PlayerColor, new Vector3(0f, 0f, 0f));
            var dummies = new List<Transform>(DummyCount);
            for (int i = 0; i < DummyCount; i++)
            {
                Color color = i == 0 ? DummyColor : DummyColor2;
                dummies.Add(BuildFighter("chr_t" + (i + 1), color, new Vector3(12f + 8f * i, 0f, 0f)));
            }

            // ---- 驱动器 ----
            GameObject driverGo = new GameObject("sim_driver");
            InputSampler sampler = driverGo.AddComponent<InputSampler>();
            SimulationDriver driver = driverGo.AddComponent<SimulationDriver>();

            var so = new SerializedObject(driver);
            so.FindProperty("importedMoves").objectReferenceValue = importedMoves;
            so.FindProperty("movesCsv").objectReferenceValue = csv;
            so.FindProperty("playerInputSource").objectReferenceValue = sampler;
            so.FindProperty("dummyCount").intValue = DummyCount;
            so.FindProperty("enableLockOn").boolValue = true;
            so.ApplyModifiedPropertiesWithoutUndo();

            SerializedProperty obstacleArray = so.FindProperty("lockObstacles");
            obstacleArray.arraySize = obstacles.Count;
            for (int i = 0; i < obstacles.Count; i++)
                obstacleArray.GetArrayElementAtIndex(i).objectReferenceValue = obstacles[i];
            so.ApplyModifiedPropertiesWithoutUndo();

            AttachView(player, driver, 0);
            for (int i = 0; i < dummies.Count; i++) AttachView(dummies[i], driver, i + 1);

            // ---- 相机（锁定相机 + 指示框）----
            Camera cam = BuildCamera(player, driver);

            var camSo = new SerializedObject(driver);
            camSo.FindProperty("cameraTransform").objectReferenceValue = cam.transform;
            camSo.ApplyModifiedPropertiesWithoutUndo();

            LockIndicator indicator = cam.gameObject.AddComponent<LockIndicator>();
            var indSo = new SerializedObject(indicator);
            indSo.FindProperty("driver").objectReferenceValue = driver;
            indSo.FindProperty("targetCamera").objectReferenceValue = cam;
            indSo.ApplyModifiedPropertiesWithoutUndo();

            TrainingHud hud = driverGo.AddComponent<TrainingHud>();
            var hudSo = new SerializedObject(hud);
            hudSo.FindProperty("driver").objectReferenceValue = driver;
            hudSo.ApplyModifiedPropertiesWithoutUndo();

            CameraTunerOverlay tuner = driverGo.AddComponent<CameraTunerOverlay>();
            var tunerSo = new SerializedObject(tuner);
            tunerSo.FindProperty("driver").objectReferenceValue = driver;
            tunerSo.FindProperty("lockCamera").objectReferenceValue = cam.GetComponent<LockOnCamera>();
            tunerSo.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.Refresh();

            Debug.Log("[DSH] 阶段 2 灰盒测试场已生成：" + ScenePath
                      + "\n  帧数据：" + CsvPath
                      + "\n  机体：玩家 chr_a + 靶子 " + DummyCount + " 台（12m / 20m）"
                      + "\n  锁定：已接线（遮挡用灰盒 AABB，登记 " + obstacles.Count + " 个盒）"
                      + "\n  操作：WASD 移动 / J 射 / K 格斗 / Space 跳 / L Boost / U 防 / Tab 切换锁定 / F1 干净运行开关"
                      + "\n  ⚠ 仍需人看一眼机体朝向（GM-7：朝向只能看，不能算）。");
        }

        private static void BuildLighting()
        {
            var lightGo = new GameObject("Directional Light");
            Light light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.15f;
            light.shadows = LightShadows.Soft;
            lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
        }

        /// <summary>建场地并返回"会遮挡锁定"的盒体（地面不登记：视线基本水平，地面不该吃锁）。</summary>
        private static List<BoxCollider> BuildArena()
        {
            var obstacles = new List<BoxCollider>();

            // 地面：Plane 默认 10m×10m，scale 12 → 120m×120m（S8：主战区约 120×120）
            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "ground_main";
            ground.transform.localScale = new Vector3(12f, 1f, 12f);

            // 3 个高度层（S8：3–5 层，层高 8–15m）：8m / 16m / 24m
            obstacles.Add(AddBlock("floor_L1", new Vector3(-28f, 4f, 24f), new Vector3(26f, 8f, 26f)));
            obstacles.Add(AddBlock("floor_L2", new Vector3(26f, 8f, 26f), new Vector3(24f, 16f, 24f)));
            obstacles.Add(AddBlock("floor_L3", new Vector3(0f, 12f, -30f), new Vector3(30f, 24f, 20f)));

            // 可完全遮挡锁定的柱（S8：高度 ≥ 2 倍机体高度；机体 2m → 8m 足够）
            obstacles.Add(AddBlock("cover_pillar", new Vector3(6f, 4f, 0f), new Vector3(2f, 8f, 2f)));

            // 边界墙：不可穿越、无出界死亡（S8）；阶段 2 只做视觉边界
            obstacles.Add(AddBlock("wall_north", new Vector3(0f, 3f, 62f), new Vector3(130f, 6f, 2f)));
            obstacles.Add(AddBlock("wall_south", new Vector3(0f, 3f, -62f), new Vector3(130f, 6f, 2f)));
            obstacles.Add(AddBlock("wall_east", new Vector3(62f, 3f, 0f), new Vector3(2f, 6f, 130f)));
            obstacles.Add(AddBlock("wall_west", new Vector3(-62f, 3f, 0f), new Vector3(2f, 6f, 130f)));

            return obstacles;
        }

        private static BoxCollider AddBlock(string name, Vector3 center, Vector3 size)
        {
            GameObject block = GameObject.CreatePrimitive(PrimitiveType.Cube);
            block.name = name;
            block.transform.position = center;
            block.transform.localScale = size;
            return block.GetComponent<BoxCollider>();
        }

        private static Transform BuildFighter(string code, Color color, Vector3 footPosition)
        {
            var root = new GameObject(code);
            root.transform.position = footPosition;

            Material mat = MakeLitMaterial(color);

            GameObject body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            body.name = code + "_body";
            body.transform.SetParent(root.transform, false);
            body.transform.localPosition = new Vector3(0f, 1f, 0f);
            body.transform.localScale = new Vector3(1f, 2f, 1f);
            body.GetComponent<Renderer>().sharedMaterial = mat;

            // 朝向指示块：放在 +Z 侧，验证"Facing → yaw"映射是否对（看图确认）
            GameObject nose = GameObject.CreatePrimitive(PrimitiveType.Cube);
            nose.name = code + "_nose";
            nose.transform.SetParent(root.transform, false);
            nose.transform.localPosition = new Vector3(0f, 1.5f, 0.7f);
            nose.transform.localScale = new Vector3(0.3f, 0.3f, 0.8f);
            nose.GetComponent<Renderer>().sharedMaterial = mat;

            return root.transform;
        }

        private static Material MakeLitMaterial(Color color)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            var mat = new Material(shader) { name = "mat_blockout" };
            mat.color = color;
            return mat;
        }

        private static void AttachView(Transform fighter, SimulationDriver driver, int fighterIndex)
        {
            FighterView view = fighter.gameObject.AddComponent<FighterView>();
            var so = new SerializedObject(view);
            so.FindProperty("driver").objectReferenceValue = driver;
            so.FindProperty("fighterIndex").intValue = fighterIndex;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static Camera BuildCamera(Transform target, SimulationDriver driver)
        {
            var camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            Camera cam = camGo.AddComponent<Camera>();
            // 实机微调定档焦段：42.0°
            cam.fieldOfView = 42.0f;
            camGo.AddComponent<AudioListener>();

            // 锁定相机：有目标时两人入画，无目标时退回背后跟随（= 增量 1 的 CameraFollow 行为）
            LockOnCamera lockCamera = camGo.AddComponent<LockOnCamera>();
            lockCamera.SetDriver(driver);
            lockCamera.SetTarget(target);

            // 震动（本家 ShakeEffectSetting 六档）：由 LockOnCamera 每帧 Advance，自己不起 Update
            camGo.AddComponent<CameraShake>();

            // 初始机位对标实机微调定档构图（锚高 1.55m、臂长 ~3.8m）
            Vector3 start = target.position + Vector3.up * 2.4f - target.forward * 3.6f;
            camGo.transform.position = start;
            camGo.transform.LookAt(target.position + Vector3.up * 1.55f);
            return cam;
        }
    }
}
