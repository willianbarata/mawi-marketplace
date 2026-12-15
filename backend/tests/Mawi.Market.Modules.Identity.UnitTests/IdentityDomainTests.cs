using Mawi.Market.Modules.Identity.Application;
using Mawi.Market.Modules.Identity.Domain;
using Mawi.Market.SharedKernel.ValueObjects;
using Shouldly;

namespace Mawi.Market.Modules.Identity.UnitTests;

public sealed class OtpChallengeTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    private static OtpChallenge New() => OtpChallenge.Issue("5511987654321", "hash", OtpChannel.WhatsApp, "10.0.0.1", Now);

    [Fact]
    public void RN_IDN_02_Codigo_certo_dentro_do_prazo_e_consumido_uma_vez()
    {
        var challenge = New();
        challenge.Verify(true, Now.AddMinutes(4)).IsSuccess.ShouldBeTrue();
        challenge.Verify(true, Now.AddMinutes(4)).Error.ShouldBe(IdentityErrors.OtpExpired);
    }

    [Fact]
    public void RN_IDN_02_Codigo_expira_em_5_minutos() =>
        New().Verify(true, Now.AddMinutes(5)).Error.ShouldBe(IdentityErrors.OtpExpired);

    [Fact]
    public void CA_IDN_02_Quinta_tentativa_errada_trava_por_15_minutos_e_avisa_o_antifraude()
    {
        var challenge = New();
        for (var i = 1; i < OtpChallenge.MaxAttempts; i++)
        {
            challenge.Verify(false, Now).Error.ShouldBe(IdentityErrors.OtpInvalid);
        }

        challenge.Verify(false, Now).Error.ShouldBe(IdentityErrors.OtpLocked);
        challenge.LockedUntil.ShouldBe(Now.AddMinutes(15));
        challenge.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<OtpLockedOut>();
        challenge.Verify(true, Now.AddMinutes(1)).Error.ShouldBe(IdentityErrors.OtpLocked);
    }
}

public sealed class SessionTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    private static Session New() => Session.Start(AccountId.New(), "consumer", "device-1", "Moto G", "android", null, "h1", Now);

    [Fact]
    public void RN_IDN_05_Renovacao_troca_o_token_e_estende_a_validade()
    {
        var session = New();
        session.Rotate(true, "consumer", "h2", null, Now.AddDays(10)).IsSuccess.ShouldBeTrue();
        session.RefreshTokenHash.ShouldBe("h2");
        session.ExpiresAt.ShouldBe(Now.AddDays(40));
    }

    [Fact]
    public void RN_IDN_05_Token_antigo_reapresentado_revoga_a_sessao()
    {
        var session = New();
        session.Rotate(false, "consumer", "h2", null, Now).Error.ShouldBe(IdentityErrors.SessionInvalid);
        session.RevokedAt.ShouldNotBeNull();
    }

    [Fact]
    public void CA_IDN_06_Sessao_de_um_app_nao_renova_em_outro() =>
        New().Rotate(true, "partner", "h2", null, Now).Error.ShouldBe(IdentityErrors.SessionInvalid);

    [Fact]
    public void Sessao_vencida_nao_renova() =>
        New().Rotate(true, "consumer", "h2", null, Now.AddDays(31)).Error.ShouldBe(IdentityErrors.SessionInvalid);
}

public sealed class AccountTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 14);

    private static Account New() => Account.Register(Phone.Create("(11) 98765-4321").Value, Now);

    [Fact]
    public void CA_IDN_08_Exclusao_anonimiza_os_dados_pessoais()
    {
        var account = New();
        account.UpdateProfile("Ana", "ana@exemplo.com", new DateOnly(1990, 1, 1), Today).IsSuccess.ShouldBeTrue();
        account.SetCpf(Cpf.Create("529.982.247-25").Value);

        account.Delete(Now);

        account.Phone.ShouldBeNull();
        account.Name.ShouldBeNull();
        account.Email.ShouldBeNull();
        account.BirthDate.ShouldBeNull();
        account.Cpf.ShouldBeNull();
        account.Status.ShouldBe(AccountStatus.Deleted);
        account.DomainEvents.OfType<AccountDeleted>().ShouldHaveSingleItem();
    }

    [Theory]
    [InlineData("ana", false)]
    [InlineData("ana@exemplo.com", true)]
    public void Valida_email(string email, bool ok) =>
        New().UpdateProfile(null, email, null, Today).IsSuccess.ShouldBe(ok);

    [Fact]
    public void Nascimento_no_futuro_e_recusado() =>
        New().UpdateProfile(null, null, Today.AddDays(1), Today).Error.ShouldBe(IdentityErrors.InvalidBirthDate);
}

public sealed class RefreshTokenFormatTests
{
    [Fact]
    public void Compoe_e_le_o_token()
    {
        var id = SessionId.New();
        RefreshTokenFormat.TryParse(RefreshTokenFormat.Compose(id, "segredo"), out var parsed, out var secret).ShouldBeTrue();
        parsed.ShouldBe(id);
        secret.ShouldBe("segredo");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("sem-ponto")]
    [InlineData("nao-e-guid.segredo")]
    public void Recusa_token_malformado(string? token) =>
        RefreshTokenFormat.TryParse(token, out _, out _).ShouldBeFalse();
}
