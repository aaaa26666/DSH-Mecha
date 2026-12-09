using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DSH.Editor
{
    /// <summary>
    /// 阶段 M（GM）角色导入与场景挂载工具：
    ///   1. 自动配置 2K 贴图（BaseColor / Normal / MetallicSmoothness）与 URP Lit 材质（躯干单面、披风双面）。
    ///   2. 自动配置 chr_hibiki.fbx 为 Humanoid Avatar、映射材质并输出 §5.3 预算体检报告。
    ///   3. 一键替换 Stage2_Blockout 场景玩家灰盒（chr_a）为 Hibiki 模型，方便人工看图验收 GM-7 朝向。
    /// </summary>
    public static class CharacterImportTool
    {
        private const string CharRoot = "Assets/_Project/Art/Characters/Hibiki";
        private const string FbxPath = CharRoot + "/chr_hibiki.fbx";
        private const string TexDir = CharRoot + "/Textures";
        private const string MatDir = CharRoot + "/Materials";
        private const string PrefabPath = CharRoot + "/chr_hibiki.prefab";

        private const string BaseColorPath = TexDir + "/T_Hibiki_BaseColor.png";
        private const string NormalPath = TexDir + "/T_Hibiki_Normal.png";
        private const string MetallicSmoothnessPath = TexDir + "/T_Hibiki_MetallicSmoothness.png";

        private const string BodyMatName = "mat_hibiki_body";
        private const string CapeMatName = "mat_hibiki_cape";
        private const string BodyMatPath = MatDir + "/" + BodyMatName + ".mat";
        private const string CapeMatPath = MatDir + "/" + CapeMatName + ".mat";

        private const string Stage2ScenePath = "Assets/Scenes/Stage2_Blockout.unity";

        // 表现层身高对齐（1.70m × 1.18 ≈ 2.00m，对齐 SimConfig.ChestHeight=1.2m 与灰盒 2m，不碰模拟层 C1）
        private const float HibikiVisualScale = 1.18f;
        // 实机微调定档焦段：42.0°
        private const float ReferenceCameraFov = 42.0f;

        // §5.3 预算上限（对照 docs/PROCESS.md）
        private const int MaxCharacterTris = 60000;
        private const int MaxCharacterBones = 90;
        private const int MaxCharacterMaterials = 4;
        private const int MaxTextureSize = 2048;

        [MenuItem("DSH/美术/1. 配置 Hibiki 导入与 URP 材质", priority = 30)]
        public static void ConfigureHibikiAssets()
        {
            if (!File.Exists(FbxPath))
            {
                Debug.LogError("[DSH-Art] 未找到模型文件：" + FbxPath);
                return;
            }

            AssetDatabase.Refresh();

            // 1. 贴图导入设置（统一 2K 上限，法线设 NormalMap，MetallicSmoothness 走线性）
            ConfigureTexture(BaseColorPath, isNormal: false, isSRgb: true);
            ConfigureTexture(NormalPath, isNormal: true, isSRgb: false);
            ConfigureTexture(MetallicSmoothnessPath, isNormal: false, isSRgb: false);

            Texture2D baseColor = AssetDatabase.LoadAssetAtPath<Texture2D>(BaseColorPath);
            Texture2D normalMap = AssetDatabase.LoadAssetAtPath<Texture2D>(NormalPath);
            Texture2D metallicMap = AssetDatabase.LoadAssetAtPath<Texture2D>(MetallicSmoothnessPath);

            // 2. 生成/更新 URP Lit 材质（躯干单面、披风双面）
            Directory.CreateDirectory(MatDir);
            Material bodyMat = CreateOrUpdateUrpLitMaterial(BodyMatPath, baseColor, normalMap, metallicMap, doubleSided: false);
            Material capeMat = CreateOrUpdateUrpLitMaterial(CapeMatPath, baseColor, normalMap, metallicMap, doubleSided: true);

            // 3. 配置 FBX：Humanoid Avatar + 材质重定向 + 关闭无用动画导入
            var importer = AssetImporter.GetAtPath(FbxPath) as ModelImporter;
            if (importer == null)
            {
                Debug.LogError("[DSH-Art] 无法获取 ModelImporter：" + FbxPath);
                return;
            }

            importer.globalScale = 1f;
            importer.useFileScale = true;
            importer.importBlendShapes = false;
            importer.importCameras = false;
            importer.importLights = false;
            importer.importAnimation = false;
            importer.meshCompression = ModelImporterMeshCompression.Off;
            importer.isReadable = false;

            importer.animationType = ModelImporterAnimationType.Human;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
            ResetHumanoidAvatarCache(importer);

            if (bodyMat != null)
                importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), BodyMatName), bodyMat);
            if (capeMat != null)
                importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), CapeMatName), capeMat);

            importer.SaveAndReimport();

            // 4. 生成/更新 Prefab
            GameObject fbxPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
            if (fbxPrefab != null)
            {
                GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(fbxPrefab);
                try
                {
                    instance.name = "chr_hibiki";
                    var oldTwist = instance.GetComponent<DSH.Presentation.TwistBoneDriver>();
                    if (oldTwist != null) Object.DestroyImmediate(oldTwist);

                    var spring = instance.GetComponent<DSH.Presentation.SecondarySpringBoneDriver>();
                    if (spring == null) spring = instance.AddComponent<DSH.Presentation.SecondarySpringBoneDriver>();
                    spring.AutoBindDefaultChains();

                    PrefabUtility.SaveAsPrefabAsset(instance, PrefabPath);
                }
                finally
                {
                    Object.DestroyImmediate(instance);
                }
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            // 5. 自动体检报告（GM-1 Avatar 映射 + §5.3 资产预算）
            LogAssetAudit(importer);
        }

        [MenuItem("DSH/美术/2. 替换测试场玩家为 Hibiki 模型", priority = 31)]
        public static void MountHibikiOnStage2Player()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab == null)
            {
                ConfigureHibikiAssets();
                prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            }
            if (prefab == null)
            {
                Debug.LogError("[DSH-Art] 未能生成 Hibiki Prefab：" + PrefabPath);
                return;
            }

            Scene active = SceneManager.GetActiveScene();
            if (active.path != Stage2ScenePath)
            {
                if (!File.Exists(Stage2ScenePath))
                {
                    Debug.LogError("[DSH-Art] 未找到测试场，请先执行 DSH/场景/生成阶段 2 灰盒测试场：" + Stage2ScenePath);
                    return;
                }
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                active = EditorSceneManager.OpenScene(Stage2ScenePath, OpenSceneMode.Single);
            }

            GameObject player = GameObject.Find("chr_a");
            if (player == null)
            {
                Debug.LogError("[DSH-Art] 当前场景中未找到玩家根节点 chr_a。");
                return;
            }

            // 隐藏灰盒躯干（保留 chr_a_nose 仅按需开关，方便对比 +Z 朝向）
            Transform oldBody = player.transform.Find("chr_a_body");
            if (oldBody != null) oldBody.gameObject.SetActive(false);

            Transform oldNose = player.transform.Find("chr_a_nose");
            if (oldNose != null) oldNose.gameObject.SetActive(false);

            // 移除已存在的旧模型挂载，避免重复叠放
            Transform existing = player.transform.Find("chr_hibiki_model");
            if (existing != null) Object.DestroyImmediate(existing.gameObject);

            GameObject model = (GameObject)PrefabUtility.InstantiatePrefab(prefab, player.transform);
            model.name = "chr_hibiki_model";
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            model.transform.localScale = Vector3.one * HibikiVisualScale;

            Camera mainCam = Camera.main;
            if (mainCam == null) mainCam = Object.FindFirstObjectByType<Camera>();
            if (mainCam != null)
            {
                mainCam.fieldOfView = ReferenceCameraFov;
                Vector3 start = player.transform.position + Vector3.up * 2.4f - player.transform.forward * 3.6f;
                mainCam.transform.position = start;
                mainCam.transform.LookAt(player.transform.position + Vector3.up * 1.55f);
            }

            EditorSceneManager.MarkSceneDirty(active);
            EditorSceneManager.SaveScene(active);

            Selection.activeGameObject = model;
            Debug.Log($"[DSH-Art] 已将 Hibiki 挂载到 chr_a/chr_hibiki_model（表现缩放 {HibikiVisualScale:0.00}x ≈ 2.0m，Main Camera FOV = {ReferenceCameraFov:0}°）并保存场景。\n"
                      + "  ⚠ GM-7 必做：请在 Scene / Game 视图实际看一眼人物正面是否朝 +Z（面对靶子 chr_t1），\n"
                      + "    如朝反了把 chr_hibiki_model 的 localRotation.y 改 180° 或回 Blender 调整后再记录结论。");
        }

        private static void ConfigureTexture(string assetPath, bool isNormal, bool isSRgb)
        {
            var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer == null)
            {
                Debug.LogWarning("[DSH-Art] 跳过不存在的贴图：" + assetPath);
                return;
            }

            bool dirty = false;
            TextureImporterType targetType = isNormal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            if (importer.textureType != targetType)
            {
                importer.textureType = targetType;
                dirty = true;
            }
            if (importer.sRGBTexture != isSRgb)
            {
                importer.sRGBTexture = isSRgb;
                dirty = true;
            }
            if (importer.maxTextureSize != MaxTextureSize)
            {
                importer.maxTextureSize = MaxTextureSize;
                dirty = true;
            }
            if (!isNormal && importer.alphaIsTransparency)
            {
                importer.alphaIsTransparency = false;
                dirty = true;
            }

            if (dirty) importer.SaveAndReimport();
        }

        private static Material CreateOrUpdateUrpLitMaterial(
            string matPath,
            Texture2D baseColor,
            Texture2D normalMap,
            Texture2D metallicMap,
            bool doubleSided)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            if (shader == null)
            {
                Debug.LogError("[DSH-Art] 未找到 URP/Lit 或 Standard Shader。");
                return null;
            }

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            bool isNew = mat == null;
            if (isNew) mat = new Material(shader);
            else mat.shader = shader;

            mat.SetColor("_BaseColor", Color.white);
            if (baseColor != null) mat.SetTexture("_BaseMap", baseColor);

            if (normalMap != null)
            {
                mat.SetTexture("_BumpMap", normalMap);
                mat.SetFloat("_BumpScale", 1f);
                mat.EnableKeyword("_NORMALMAP");
            }

            if (metallicMap != null)
            {
                mat.SetTexture("_MetallicGlossMap", metallicMap);
                mat.SetFloat("_Metallic", 1f);
                mat.SetFloat("_Smoothness", 1f);
                mat.SetFloat("_SmoothnessTextureChannel", 0f); // 0 = Metallic Alpha
                mat.EnableKeyword("_METALLICSPECGLOSSMAP");
            }

            // URP Lit: _Cull 2 = Back (Front-only 单面), 0 = Off (Both 双面)
            mat.SetFloat("_Cull", doubleSided ? 0f : 2f);
            mat.doubleSidedGI = doubleSided;

            if (isNew) AssetDatabase.CreateAsset(mat, matPath);
            else EditorUtility.SetDirty(mat);

            return mat;
        }

        private static void LogAssetAudit(ModelImporter importer)
        {
            var sb = new StringBuilder();
            sb.AppendLine("[DSH-Art] Hibiki 导入与体检报告（对照 docs/PROCESS.md §5.3 & GM-1）：");

            Avatar avatar = AssetDatabase.LoadAssetAtPath<Avatar>(FbxPath);
            if (avatar == null)
            {
                sb.AppendLine("  ❌ Avatar：未生成");
            }
            else
            {
                sb.AppendLine($"  {(avatar.isValid && avatar.isHuman ? "✅" : "❌")} Avatar：isValid={avatar.isValid}, isHuman={avatar.isHuman}");
                HumanDescription desc = importer.humanDescription;
                sb.AppendLine($"  Humanoid 映射骨骼数：{desc.human.Length}");
                var mapped = new Dictionary<string, string>();
                foreach (HumanBone hb in desc.human) mapped[hb.humanName] = hb.boneName;
                string[] keyBones = { "Hips", "Spine", "Chest", "UpperChest", "Neck", "Head", "LeftUpperArm", "RightUpperArm", "LeftUpperLeg", "RightUpperLeg" };
                var pairs = new List<string>();
                foreach (string k in keyBones)
                {
                    if (mapped.TryGetValue(k, out string b)) pairs.Add($"{k}={b}");
                    else pairs.Add($"{k}=<未映射>");
                }
                sb.AppendLine("  关键脊柱/四肢映射：" + string.Join(", ", pairs));
            }

            GameObject root = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
            if (root != null)
            {
                int totalTris = 0;
                int totalVerts = 0;
                int maxBones = 0;
                var mats = new HashSet<Material>();
                foreach (SkinnedMeshRenderer smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (smr.sharedMesh != null)
                    {
                        totalTris += smr.sharedMesh.triangles.Length / 3;
                        totalVerts += smr.sharedMesh.vertexCount;
                    }
                    if (smr.bones != null && smr.bones.Length > maxBones) maxBones = smr.bones.Length;
                    foreach (Material m in smr.sharedMaterials)
                        if (m != null) mats.Add(m);
                }
                sb.AppendLine($"  {(totalTris <= MaxCharacterTris ? "✅" : "❌")} 三角面：{totalTris:N0} / {MaxCharacterTris:N0}（顶点数 {totalVerts:N0}）");
                sb.AppendLine($"  {(maxBones <= MaxCharacterBones ? "✅" : "❌")} 骨骼数：{maxBones} / {MaxCharacterBones}");
                sb.AppendLine($"  {(mats.Count <= MaxCharacterMaterials ? "✅" : "❌")} 材质数：{mats.Count} / {MaxCharacterMaterials}");
            }

            Debug.Log(sb.ToString());
        }

        /// <summary>
        /// 强制清空 .fbx.meta 中缓存的旧 m_HumanDescription，并恢复 Unity C++ 默认肌肉/缩放参数。
        /// 切记不可直接赋 new HumanDescription()：C# 结构体零初始化会把私有字段 m_GlobalScale 与 m_LegStretch 置 0，
        /// 导致 Humanoid IK 腿长坍缩、双腿扭成麻花！
        /// </summary>
        public static void ResetHumanoidAvatarCache(ModelImporter importer)
        {
            if (importer == null) return;
            var so = new SerializedObject(importer);
            SerializedProperty autoMap = so.FindProperty("m_AutoGenerateAvatarMappingIfUnspecified");
            if (autoMap != null) autoMap.boolValue = true;

            SerializedProperty hd = so.FindProperty("m_HumanDescription");
            if (hd != null)
            {
                SerializedProperty human = hd.FindPropertyRelative("m_Human");
                if (human != null && human.isArray) human.ClearArray();
                SerializedProperty skel = hd.FindPropertyRelative("m_Skeleton");
                if (skel != null && skel.isArray) skel.ClearArray();

                SetFloatIfPresent(hd, "m_ArmTwist", 0.5f);
                SetFloatIfPresent(hd, "m_ForeArmTwist", 0.5f);
                SetFloatIfPresent(hd, "m_UpperLegTwist", 0.5f);
                SetFloatIfPresent(hd, "m_LegTwist", 0.5f);
                SetFloatIfPresent(hd, "m_ArmStretch", 0.05f);
                SetFloatIfPresent(hd, "m_LegStretch", 0.05f);
                SetFloatIfPresent(hd, "m_FeetSpacing", 0f);
                SetFloatIfPresent(hd, "m_GlobalScale", 1f);

                SerializedProperty hasTrans = hd.FindPropertyRelative("m_HasTranslationDoF");
                if (hasTrans != null) hasTrans.boolValue = false;
            }
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void SetFloatIfPresent(SerializedProperty parent, string relativeName, float value)
        {
            SerializedProperty p = parent.FindPropertyRelative(relativeName);
            if (p != null) p.floatValue = value;
        }
    }
}
