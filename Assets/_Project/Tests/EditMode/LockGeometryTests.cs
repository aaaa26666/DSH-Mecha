using NUnit.Framework;
using DSH.Simulation;

namespace DSH.Tests.EditMode
{
    /// <summary>
    /// 遮挡几何（§5.4「相机→目标射线，命中障碍物即判完全遮挡」）的纯数学实现。
    /// 这些断言锁的是"射线到底算不算撞上"，与锁定逻辑本身分开 —— 混在一起就分不清是规则错还是几何错。
    /// </summary>
    public class LockGeometryTests
    {
        [Test]
        public void SegmentThroughBoxIsBlocked()
        {
            // 2m×2m 的柱子立在原点，中心高 4m（覆盖 0..8m）
            var pillar = LockObstacleBox.FromCenterSize(0f, 0f, 2f, 2f, 4f, 8f);
            var from = new Vec3(-10f, 0f, 1.2f);
            var to = new Vec3(10f, 0f, 1.2f);

            Assert.IsTrue(BoxOcclusionProbe.SegmentIntersectsBox(from, to, pillar), "穿过柱子必须判遮挡");
        }

        [Test]
        public void SegmentBesideBoxIsNotBlocked()
        {
            var pillar = LockObstacleBox.FromCenterSize(0f, 0f, 2f, 2f, 4f, 8f);
            var from = new Vec3(-10f, 6f, 1.2f);
            var to = new Vec3(10f, 6f, 1.2f);

            Assert.IsFalse(BoxOcclusionProbe.SegmentIntersectsBox(from, to, pillar),
                "从旁边过去（§5.4 的「部分遮挡」）不算完全遮挡");
        }

        [Test]
        public void SegmentOverTheTopOfBoxIsNotBlocked()
        {
            var pillar = LockObstacleBox.FromCenterSize(0f, 0f, 2f, 2f, 4f, 8f);
            var from = new Vec3(-10f, 0f, 9f);
            var to = new Vec3(10f, 0f, 9f);

            Assert.IsFalse(BoxOcclusionProbe.SegmentIntersectsBox(from, to, pillar), "从柱子顶上飞过不遮挡");
        }

        [Test]
        public void SegmentEndingInsideBoxIsBlocked()
        {
            var box = LockObstacleBox.FromCenterSize(0f, 0f, 4f, 4f, 2f, 4f);
            var from = new Vec3(-8f, 0f, 2f);
            var to = new Vec3(0f, 0f, 2f); // 端点正好在盒心

            Assert.IsTrue(BoxOcclusionProbe.SegmentIntersectsBox(from, to, box));
        }

        [Test]
        public void ZeroLengthSegmentInsideBoxIsBlocked()
        {
            var box = LockObstacleBox.FromCenterSize(0f, 0f, 4f, 4f, 2f, 4f);
            var p = new Vec3(0.5f, 0.5f, 2f);

            Assert.IsTrue(BoxOcclusionProbe.SegmentIntersectsBox(p, p, box), "相机陷在柱子里也要判遮挡");
        }

        [Test]
        public void ProbeWithoutBoxesNeverBlocks()
        {
            var probe = new BoxOcclusionProbe(null);
            Assert.AreEqual(0, probe.Count);
            Assert.IsFalse(probe.IsBlocked(new Vec3(-10f, 0f, 1f), new Vec3(10f, 0f, 1f)));
        }

        [Test]
        public void NullProbeNeverBlocks()
        {
            Assert.IsFalse(NullOcclusionProbe.Instance.IsBlocked(Vec3.Zero, new Vec3(50f, 0f, 0f)));
        }

        [Test]
        public void FromCenterSizeMatchesUnityTransformConvention()
        {
            // 对应 Stage2SceneTool 里 AddBlock("cover_pillar", (4,4,6), (2,8,2))
            LockObstacleBox box = LockObstacleBox.FromCenterSize(4f, 6f, 2f, 2f, 4f, 8f);

            Assert.AreEqual(3f, box.MinX, 1e-4f);
            Assert.AreEqual(5f, box.MaxX, 1e-4f);
            Assert.AreEqual(5f, box.MinY, 1e-4f);
            Assert.AreEqual(7f, box.MaxY, 1e-4f);
            Assert.AreEqual(0f, box.Bottom, 1e-4f);
            Assert.AreEqual(8f, box.Top, 1e-4f);
        }
    }
}
