namespace Mawi.Market.Web.Auth;

/// <summary>
/// Mesma regra de curingas do Identity (PermissionFormat.Grants): "*" vale tudo; "modulo.*" e "modulo.recurso.*"
/// valem o que começa com o prefixo. Sem isso os papéis padrão (Gerente "sales.*", Garçom "foodservice.tables.*")
/// não acessavam nenhuma rota com permissão específica.
/// </summary>
public static class PermissionMatch
{
    public static bool Grants(string granted, string required)
    {
        if (granted == MawiClaims.AllPermissions || granted == required)
        {
            return true;
        }

        return granted.Length > 2 && granted.EndsWith(".*", StringComparison.Ordinal) && required.StartsWith(granted[..^1], StringComparison.Ordinal);
    }
}
