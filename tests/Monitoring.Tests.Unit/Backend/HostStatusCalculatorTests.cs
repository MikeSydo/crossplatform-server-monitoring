using Monitoring.Backend.Hosts;

namespace Monitoring.Tests.Unit.Backend;

public class HostStatusCalculatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Threshold = TimeSpan.FromSeconds(120);

    [Theory]
    [InlineData(0, "Online")]
    [InlineData(119, "Online")]
    [InlineData(120, "Online")]
    [InlineData(121, "Offline")]
    public void Active_IsOnlineUpToTheThreshold(int ageSeconds, string expected) =>
        Assert.Equal(expected, HostStatusCalculator.Compute("Active", Now.AddSeconds(-ageSeconds), Now, Threshold));

    [Fact]
    public void Active_NeverSeen_IsOffline() =>
        Assert.Equal("Offline", HostStatusCalculator.Compute("Active", null, Now, Threshold));

    [Theory]
    [InlineData("Pending")]
    [InlineData("Revoked")]
    public void OtherStatuses_AreReturnedAsStored(string status) =>
        Assert.Equal(status, HostStatusCalculator.Compute(status, Now, Now, Threshold));
}
