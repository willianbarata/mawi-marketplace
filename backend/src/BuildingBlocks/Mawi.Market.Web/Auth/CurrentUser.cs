using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Mawi.Market.Application.Abstractions;

namespace Mawi.Market.Web.Auth;

/// <summary>Usuário atual a partir das claims do JWT.</summary>
public sealed class CurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private ClaimsPrincipal? Principal => accessor.HttpContext?.User;

    public Guid? UserId =>
        Guid.TryParse(Principal?.FindFirstValue(MawiClaims.UserId) ?? Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
            ? id
            : null;

    public IReadOnlyCollection<Guid> SellerIds =>
        Principal?.FindAll(MawiClaims.Seller).Select(c => Guid.TryParse(c.Value, out var id) ? id : Guid.Empty).Where(id => id != Guid.Empty).ToArray()
        ?? [];

    public bool HasPermission(string permission) =>
        Principal?.Claims.Any(c => c.Type == MawiClaims.Permission && PermissionMatch.Grants(c.Value, permission)) == true;
}
