namespace Saas.Bi.Api.Composition;

public sealed record KpiEnvelope
{
    private KpiEnvelope(string kpiKey, string status, object? data, string evaluatedAt)
    {
        KpiKey = kpiKey;
        Status = status;
        Data = data;
        EvaluatedAt = evaluatedAt;
    }

    public string KpiKey { get; }

    public string Status { get; }

    public object? Data { get; }

    public string EvaluatedAt { get; }

    public static KpiEnvelope Available(string kpiKey, object data, string evaluatedAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kpiKey);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentException.ThrowIfNullOrWhiteSpace(evaluatedAt);

        return new KpiEnvelope(kpiKey, KpiStatus.Available, data, evaluatedAt);
    }

    public static KpiEnvelope Unavailable(string kpiKey, string evaluatedAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kpiKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(evaluatedAt);

        return new KpiEnvelope(kpiKey, KpiStatus.Unavailable, null, evaluatedAt);
    }

    public static KpiEnvelope NotApplicable(string kpiKey, string evaluatedAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kpiKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(evaluatedAt);

        return new KpiEnvelope(kpiKey, KpiStatus.NotApplicable, null, evaluatedAt);
    }
}
