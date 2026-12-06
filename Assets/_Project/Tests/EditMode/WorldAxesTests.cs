using NUnit.Framework;
using DSH.Simulation;

namespace DSH.Tests.EditMode
{
    /// <summary>
    /// 逻辑平面 → Unity 世界的换算。放在模拟层是为了能被断言：
    /// 这条映射错了只会表现成"朝向怪怪的"，靠肉眼很难判。
    /// 注意：本测试只证明数值换算对，不证明模型朝哪边——那要看图（`GM-7`）。
    /// </summary>
    public class WorldAxesTests
    {
        private const float Tolerance = 1e-3f;

        [Test]
        public void FacingZeroPointsToUnityPlusX()
        {
            // 逻辑 0 弧度 = +X；Unity 前向是 +Z，所以要绕到 yaw 90° 才是 +X
            Assert.AreEqual(90f, WorldAxes.UnityYawDegrees(0f), Tolerance);
        }

        [Test]
        public void FacingHalfPiPointsToUnityPlusZ()
        {
            float halfPi = MechMath.DegreesToRadians(90f);
            Assert.AreEqual(0f, WorldAxes.UnityYawDegrees(halfPi), Tolerance);
        }

        [Test]
        public void FacingPiPointsToUnityMinusX()
        {
            Assert.AreEqual(-90f, WorldAxes.UnityYawDegrees(MechMath.DegreesToRadians(180f)), Tolerance);
        }

        [Test]
        public void FacingMinusHalfPiPointsToUnityMinusZ()
        {
            Assert.AreEqual(180f, WorldAxes.UnityYawDegrees(MechMath.DegreesToRadians(-90f)), Tolerance);
        }
    }
}
