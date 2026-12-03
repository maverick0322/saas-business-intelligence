using Saas.Bi.Api.Composition;
using Xunit;

namespace Saas.Bi.UnitTests;

public sealed class KpiEnvelopeTests
{
    [Fact]
    public void Available_Preserves_Data_Including_Zero_Values()
    {
        var data = new { total = 0L };
        var envelope = KpiEnvelope.Available("platform.tenants_by_operational_state", data, "2026-12-02T12:00:00.0000000-06:00");

        Assert.Equal(KpiStatus.Available, envelope.Status);
        Assert.Same(data, envelope.Data);
    }

    [Fact]
    public void Available_With_Null_Data_Throws()
    {
        Assert.Throws<ArgumentNullException>(() =>
            KpiEnvelope.Available("platform.tenants_by_operational_state", null!, "2026-12-02T12:00:00.0000000-06:00"));
    }

    [Fact]
    public void Unavailable_And_NotApplicable_Force_Null_Data()
    {
        var unavailable = KpiEnvelope.Unavailable("kpi.a", "2026-12-02T12:00:00.0000000-06:00");
        var notApplicable = KpiEnvelope.NotApplicable("kpi.b", "2026-12-02T12:00:00.0000000-06:00");

        Assert.Equal(KpiStatus.Unavailable, unavailable.Status);
        Assert.Null(unavailable.Data);
        Assert.Equal(KpiStatus.NotApplicable, notApplicable.Status);
        Assert.Null(notApplicable.Data);
    }
}
