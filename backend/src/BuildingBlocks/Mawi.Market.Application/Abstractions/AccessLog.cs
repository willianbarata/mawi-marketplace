namespace Mawi.Market.Application.Abstractions;

/// <summary>
/// Registro de acesso a aplicações (Marco Civil art. 15, SPEC-AUD-001 RN-AUD-01). Quem implementa completa IP,
/// porta de origem, data/hora e aparelho a partir da requisição atual e grava em lote.
/// </summary>
public interface IAccessLog
{
    /// <param name="accountId">Conta que acessou.</param>
    /// <param name="action">O que foi feito (ex.: "login", "GET /api/v1/seller/profile").</param>
    /// <param name="deviceId">Aparelho; sem valor, vem da claim do token.</param>
    void Record(Guid accountId, string action, string? deviceId = null);
}
