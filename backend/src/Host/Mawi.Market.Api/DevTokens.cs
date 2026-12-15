using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Mawi.Market.Modules.Identity.Infrastructure;
using Mawi.Market.Web.Auth;

namespace Mawi.Market.Api;

/// <summary>
/// Login de demonstração da F0, só em Development: escolhe uma conta de <see cref="DemoData"/> (sem senha) e recebe um JWT.
/// Some quando o módulo identity (F1-BE-01) existir.
/// </summary>
public static class DevTokens
{
    public static string Issue(JwtOptions options, Guid userId, IEnumerable<Guid> sellerIds, TimeSpan? lifetime = null, IEnumerable<string>? permissions = null)
    {
        var claims = new List<Claim> { new(MawiClaims.UserId, userId.ToString()) };
        claims.AddRange(sellerIds.Select(id => new Claim(MawiClaims.Seller, id.ToString())));
        claims.AddRange((permissions ?? []).Select(p => new Claim(MawiClaims.Permission, p)));
        var token = new JwtSecurityToken(
            options.Issuer,
            options.Audience,
            claims,
            expires: DateTime.UtcNow.Add(lifetime ?? TimeSpan.FromHours(8)),
            signingCredentials: new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(options.SigningKey)), SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public static void MapDevTokens(this WebApplication app)
    {
        var dev = app.MapGroup("/api/v1/dev").WithTags("Dev").ExcludeFromDescription();

        dev.MapGet("/accounts", () => Results.Ok(DemoData.Users.Select(u => new
        {
            u.Name,
            u.Email,
            u.Role,
            sellers = u.SellerIds.Select(id => new { id, name = DemoData.Sellers.Single(s => s.Id == id).Name }),
        })));

        // Código do login por telefone no envio simulado (SPEC-IDN-001): o "WhatsApp" de desenvolvimento.
        dev.MapGet("/otp", (string phone, SimulatedOtpOutbox outbox) =>
            outbox.LastCodeFor(phone) is { } code ? Results.Ok(new { phone, code }) : Results.NotFound());

        // Sem e-mail, entra como a primeira conta (compatível com a F0).
        dev.MapPost("/token", (string? email, IOptions<JwtOptions> jwt) =>
        {
            var user = email is null
                ? DemoData.Users[0]
                : DemoData.Users.SingleOrDefault(u => string.Equals(u.Email, email, StringComparison.OrdinalIgnoreCase));
            if (user is null)
            {
                return Results.NotFound();
            }

            return Results.Ok(new
            {
                accessToken = Issue(jwt.Value, user.Id, user.SellerIds),
                userId = user.Id,
                user.Name,
                user.Email,
                sellers = user.SellerIds.Select(id => new { id, name = DemoData.Sellers.Single(s => s.Id == id).Name }),
                sellerId = user.SellerIds.Cast<Guid?>().FirstOrDefault(),
            });
        });
    }
}
