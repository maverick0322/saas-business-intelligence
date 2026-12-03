namespace Saas.Bi.Api.Composition;

public static class BiErrorCodes
{
    public const string InvalidPeriodRange = "BI_INVALID_PERIOD";
    public const string IdentityUnauthenticated = "BI_IDENTITY_UNAUTHENTICATED";
    public const string IdentityForbidden = "BI_IDENTITY_FORBIDDEN";
    public const string IdentityTenantNotFound = "BI_IDENTITY_TENANT_NOT_FOUND";
    public const string IdentityUnavailable = "BI_IDENTITY_UNAVAILABLE";
    public const string IdentityIncompatiblePayload = "BI_IDENTITY_INCOMPATIBLE_PAYLOAD";
    public const string AccountDisabled = "BI_ACCOUNT_DISABLED";
    public const string ActorMismatch = "BI_ACTOR_MISMATCH";
    public const string ProviderSecurityRejected = "BI_PROVIDER_SECURITY_REJECTED";
    public const string PlatformUnavailable = "BI_PLATFORM_UNAVAILABLE";
    public const string PlatformIncompatiblePayload = "BI_PLATFORM_INCOMPATIBLE_PAYLOAD";
    public const string IdentityMetricsUnavailable = "BI_IDENTITY_METRICS_UNAVAILABLE";
    public const string IdentityMetricsIncompatiblePayload = "BI_IDENTITY_METRICS_INCOMPATIBLE_PAYLOAD";
    public const string AgendaUnavailable = "BI_AGENDA_UNAVAILABLE";
    public const string AgendaIncompatiblePayload = "BI_AGENDA_INCOMPATIBLE_PAYLOAD";
    public const string DocumentsUnavailable = "BI_DOCUMENTS_UNAVAILABLE";
    public const string DocumentsIncompatiblePayload = "BI_DOCUMENTS_INCOMPATIBLE_PAYLOAD";
    public const string ClinicalUnavailable = "BI_CLINICAL_UNAVAILABLE";
    public const string ClinicalIncompatiblePayload = "BI_CLINICAL_INCOMPATIBLE_PAYLOAD";
    public const string BillingUnavailable = "BI_BILLING_UNAVAILABLE";
    public const string BillingIncompatiblePayload = "BI_BILLING_INCOMPATIBLE_PAYLOAD";
}
