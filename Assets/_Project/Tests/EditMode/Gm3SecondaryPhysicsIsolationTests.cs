#if UNITY_EDITOR
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using DSH.Presentation;

namespace DSH.Tests.EditMode
{
    /// <summary>
    /// 阶段 M 门槛 GM-3 / C14 自动化验收测试：
    ///   - 披风（Cape_L/R）、发束（Hair_L/R/Back）、裙摆（Skirt_L/R）7 条次级骨骼链全部正确绑定到表现层 SpringBone 驱动。
    ///   - 角色 Prefab 上严禁挂任何 PhysX Collider、Rigidbody 或 Cloth 组件（确保次级物理与骨骼绝不参与逻辑判定）。
    ///   - 骨骼总数维持在 §5.3 上限（≤ 90）以内。
    /// </summary>
    public class Gm3SecondaryPhysicsIsolationTests
    {
        private const string HibikiPrefabPath = "Assets/_Project/Art/Characters/Hibiki/chr_hibiki.prefab";

        [Test]
        public void HibikiSecondaryChainsAreBoundAndStrictlyIsolatedFromPhysicsAndHitboxes()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(HibikiPrefabPath);
            Assert.IsNotNull(prefab, "未找到 Hibiki Prefab：" + HibikiPrefabPath);

            SecondarySpringBoneDriver driver = prefab.GetComponent<SecondarySpringBoneDriver>();
            Assert.IsNotNull(driver, "Hibiki Prefab 必须挂载 SecondarySpringBoneDriver（执行 DSH/美术/3）");
            Assert.IsNotNull(driver.Chains);
            Assert.AreEqual(7, driver.Chains.Length, "应绑定 7 条次级骨链（Cape×2 + Hair×3 + Skirt×2）");

            // GM-3 / C14 硬隔离：绝不允许次级骨骼携带 PhysX 碰撞体、刚体或 Cloth 模拟
            Assert.AreEqual(0, prefab.GetComponentsInChildren<Collider>(true).Length,
                "GM-3 违例：角色表现 Prefab 不得包含 PhysX Collider");
            Assert.AreEqual(0, prefab.GetComponentsInChildren<Rigidbody>(true).Length,
                "GM-3 违例：角色表现 Prefab 不得包含 Rigidbody");
            Assert.AreEqual(0, prefab.GetComponentsInChildren<Cloth>(true).Length,
                "§5.3 / GM-3 违例：禁止使用 Cloth 网格模拟，须走骨骼驱动");

            // §5.3 骨骼预算检查（≤ 90）
            int maxBones = 0;
            foreach (SkinnedMeshRenderer smr in prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr.bones != null && smr.bones.Length > maxBones) maxBones = smr.bones.Length;
            }
            Assert.LessOrEqual(maxBones, 90, "§5.3 骨骼数不得超过 90");
        }
    }
}
#endif
