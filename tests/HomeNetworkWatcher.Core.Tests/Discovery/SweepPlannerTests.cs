using System.Net;
using HomeNetworkWatcher.Core.Discovery;

namespace HomeNetworkWatcher.Core.Tests.Discovery;

[TestClass]
public sealed class SweepPlannerTests
{
    [TestMethod]
    public void PrivateSlash24_Planned_TargetsEveryHostExceptOwnAddress()
    {
        var plan = SweepPlanner.Plan(TestData.HomeNetwork());

        Assert.HasCount(253, plan.Targets);
        Assert.DoesNotContain(IPAddress.Parse("192.168.1.10"), plan.Targets);
        Assert.AreEqual("192.168.1.0/24", plan.Range.ToString());
        Assert.IsNull(plan.Note);
    }

    [TestMethod]
    public void GatewayInsideSweptRange_Planned_IsCheckedOnce()
    {
        var plan = SweepPlanner.Plan(TestData.HomeNetwork());

        Assert.AreEqual(1, plan.Targets.Count(t => t.Equals(IPAddress.Parse("192.168.1.1"))));
    }

    [TestMethod]
    public void PrivateSlash22_Planned_SweepsWholeNetworkWithoutNote()
    {
        var plan = SweepPlanner.Plan(TestData.HomeNetwork("192.168.2.10", 22, gatewayIp: "192.168.0.1"));

        Assert.HasCount(1021, plan.Targets);
        Assert.IsNull(plan.Note);
    }

    [TestMethod]
    public void PrivateSlash16_Planned_LimitsToOwnSlash24WithNote()
    {
        var plan = SweepPlanner.Plan(TestData.HomeNetwork("10.0.5.20", 16, gatewayIp: "10.0.5.1"));

        Assert.AreEqual("10.0.5.0/24", plan.Range.ToString());
        Assert.HasCount(253, plan.Targets);
        Assert.IsTrue(plan.Targets.All(t => plan.Range.Contains(t)));
        Assert.IsNotNull(plan.Note);
        Assert.Contains("10.0.0.0/16", plan.Note);
        Assert.Contains("10.0.5.0/24", plan.Note);
    }

    [TestMethod]
    public void LargeNetworkWithGatewayOutsideOwnSlash24_Planned_PutsGatewayFirst()
    {
        var plan = SweepPlanner.Plan(TestData.HomeNetwork("10.0.5.20", 16, gatewayIp: "10.0.0.1"));

        Assert.AreEqual(IPAddress.Parse("10.0.0.1"), plan.Targets[0]);
        Assert.HasCount(254, plan.Targets);
    }

    [TestMethod]
    public void GatewayOutsideNetwork_Planned_IsNotAdded()
    {
        var plan = SweepPlanner.Plan(TestData.HomeNetwork(gatewayIp: "10.9.9.9"));

        Assert.DoesNotContain(IPAddress.Parse("10.9.9.9"), plan.Targets);
    }

    [TestMethod]
    public void PublicAddress_Planned_HasNoTargetsAndExplains()
    {
        var plan = SweepPlanner.Plan(TestData.HomeNetwork("203.0.113.5", 24, gatewayIp: "203.0.113.1"));

        Assert.IsEmpty(plan.Targets);
        Assert.IsNotNull(plan.Note);
        Assert.Contains("203.0.113.5", plan.Note);
    }
}
