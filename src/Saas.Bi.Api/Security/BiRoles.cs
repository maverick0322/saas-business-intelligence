namespace Saas.Bi.Api.Security;

public static class BiRoles
{
    public const string SuperAdmin = "SUPER_ADMIN";
    public const string AdminClinica = "ADMIN_CLINICA";
    public const string Especialista = "ESPECIALISTA";
    public const string Auxiliar = "AUXILIAR";

    public static bool IsKnown(string? role) =>
        role is SuperAdmin or AdminClinica or Especialista or Auxiliar;
}
