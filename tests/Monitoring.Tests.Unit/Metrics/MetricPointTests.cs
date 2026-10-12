using System.Runtime.CompilerServices;
using Monitoring.Shared.Metrics;

namespace Monitoring.Tests.Unit.Metrics;

public class MetricPointTests
{
    [Fact]
    public void MetricPoint_IsSixteenBytes() => Assert.Equal(16, Unsafe.SizeOf<MetricPoint>());
}
