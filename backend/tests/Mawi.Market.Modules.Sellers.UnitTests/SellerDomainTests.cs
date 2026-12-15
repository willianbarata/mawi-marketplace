using Mawi.Market.Modules.Sellers.Domain;
using Mawi.Market.SharedKernel.ValueObjects;
using Shouldly;

namespace Mawi.Market.Modules.Sellers.UnitTests;

/// <summary>Regras da loja (SPEC-SEL-001) sem banco.</summary>
public sealed class SellerDomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 14);
    private static readonly Guid OwnerId = Guid.CreateVersion7();
    private static readonly Guid OperatorId = Guid.CreateVersion7();

    // 11.222.333/0001-81: CNPJ válido de exemplo.
    private static Cnpj ValidCnpj => Cnpj.Create("11222333000181").Value;

    private static Seller NewSeller(bool active = true) =>
        Seller.Create(ValidCnpj, new CompanyRecord("Forno da Praça LTDA", "Forno da Praça", "5611201", active), OwnerId, Now).Value;

    private static Address SomeAddress => Address.Create("01001000", "Praça da Sé", "100", "Centro", "São Paulo", "SP").Value;

    private static Phone SomePhone => Phone.Create("11987654321").Value;

    private static Seller Approved()
    {
        var seller = NewSeller();
        var owner = seller.MemberOf(OwnerId)!;
        seller.UpdateProfile(owner, null, SomePhone, SomeAddress).IsSuccess.ShouldBeTrue();
        seller.Submit(owner, Now).IsSuccess.ShouldBeTrue();
        seller.Approve(OperatorId, Now).IsSuccess.ShouldBeTrue();
        return seller;
    }

    private static Membership Join(Seller seller, SellerRole role)
    {
        var accountId = Guid.CreateVersion7();
        var phone = Phone.Create($"1199{Random.Shared.Next(1_000_000, 9_999_999)}").Value;
        var invitation = seller.Invite(seller.MemberOf(OwnerId)!, phone, role, Now).Value;
        seller.Accept(invitation.Id, accountId, phone.Value, Now).IsSuccess.ShouldBeTrue();
        return seller.MemberOf(accountId)!;
    }

    [Fact]
    public void CA_SEL_03_CNPJ_baixado_nao_cria_loja() =>
        Seller.Create(ValidCnpj, new CompanyRecord("X LTDA", null, null, IsActive: false), OwnerId, Now).Error.ShouldBe(SellerErrors.CnpjInactive);

    [Fact]
    public void Loja_nova_e_rascunho_com_quem_cadastrou_como_dono_e_nome_fantasia()
    {
        var seller = NewSeller();
        seller.Status.ShouldBe(SellerStatus.Draft);
        seller.TradeName.ShouldBe("Forno da Praça");
        seller.Slug.ShouldStartWith("forno-da-praca-");
        seller.MemberOf(OwnerId)!.Role.ShouldBe(SellerRole.Owner);
    }

    [Fact]
    public void Enviar_exige_endereco_e_telefone()
    {
        var seller = NewSeller();
        seller.Submit(seller.MemberOf(OwnerId)!, Now).Error.ShouldBe(SellerErrors.Incomplete);
    }

    [Fact]
    public void RN_SEL_04_Ciclo_de_revisao_registra_decisao_com_motivo()
    {
        var seller = NewSeller();
        var owner = seller.MemberOf(OwnerId)!;
        seller.UpdateProfile(owner, null, SomePhone, SomeAddress);
        seller.Submit(owner, Now).IsSuccess.ShouldBeTrue();
        seller.Status.ShouldBe(SellerStatus.InReview);
        seller.DomainEvents.ShouldContain(e => e is SellerSubmitted);

        seller.UpdateProfile(owner, "Outro nome", null, null).Error.ShouldBe(SellerErrors.NotEditable);
        seller.RequestChanges(OperatorId, "", Now).Error.ShouldBe(SellerErrors.ReasonRequired);
        seller.RequestChanges(OperatorId, "Foto da fachada ilegível", Now).IsSuccess.ShouldBeTrue();
        seller.Status.ShouldBe(SellerStatus.ChangesRequested);

        seller.Submit(owner, Now).IsSuccess.ShouldBeTrue();
        seller.Approve(OperatorId, Now).IsSuccess.ShouldBeTrue();
        seller.IsApproved.ShouldBeTrue();
        seller.Decisions.Select(d => d.Decision).ShouldBe(["changes_requested", "approved"]);
        seller.Decisions[0].OperatorId.ShouldBe(OperatorId);

        seller.Approve(OperatorId, Now).Error.ShouldBe(SellerErrors.InvalidTransition);
        seller.Suspend(OperatorId, "Fraude", Now).IsSuccess.ShouldBeTrue();
        seller.Status.ShouldBe(SellerStatus.Suspended);
    }

    [Fact]
    public void Somente_o_dono_envia_para_revisao()
    {
        var seller = NewSeller();
        var owner = seller.MemberOf(OwnerId)!;
        seller.UpdateProfile(owner, null, SomePhone, SomeAddress);
        var manager = Join(seller, SellerRole.Manager);
        seller.Submit(manager, Now).Error.ShouldBe(SellerErrors.RoleForbidden);
    }

    [Theory]
    [InlineData(SellerRole.Manager)]
    [InlineData(SellerRole.Attendant)]
    [InlineData(SellerRole.Finance)]
    public void CA_SEL_05_So_o_dono_altera_dados_de_recebimento(SellerRole role)
    {
        var seller = Approved();
        var member = Join(seller, role);
        seller.SetPayout(member, "chave@pix.com").Error.ShouldBe(SellerErrors.RoleForbidden);
        seller.SetPayout(seller.MemberOf(OwnerId)!, "chave@pix.com").IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public void CA_SEL_06_Convite_aceito_pelo_mesmo_telefone_vira_membro_com_o_papel()
    {
        var seller = Approved();
        var phone = Phone.Create("11988887777").Value;
        var invitation = seller.Invite(seller.MemberOf(OwnerId)!, phone, SellerRole.Kitchen, Now).Value;
        var account = Guid.CreateVersion7();

        seller.Accept(invitation.Id, account, "5511900000000", Now).Error.ShouldBe(SellerErrors.InvitationNotFound);
        seller.Accept(invitation.Id, account, phone.Value, Now.AddDays(8)).Error.ShouldBe(SellerErrors.InvitationNotFound);
        seller.Accept(invitation.Id, account, phone.Value, Now.AddDays(6)).IsSuccess.ShouldBeTrue();
        seller.MemberOf(account)!.Role.ShouldBe(SellerRole.Kitchen);
        seller.Accept(invitation.Id, account, phone.Value, Now.AddDays(6)).Error.ShouldBe(SellerErrors.InvitationNotFound);
    }

    [Fact]
    public void RN_SEL_03_Gerente_cuida_da_equipe_mas_nao_de_gerentes_nem_do_dono()
    {
        var seller = Approved();
        var manager = Join(seller, SellerRole.Manager);
        var attendant = Join(seller, SellerRole.Attendant);
        var otherManager = Join(seller, SellerRole.Manager);

        seller.Invite(manager, Phone.Create("11977776666").Value, SellerRole.Manager, Now).Error.ShouldBe(SellerErrors.RoleForbidden);
        seller.Invite(manager, Phone.Create("11977776666").Value, SellerRole.Attendant, Now).IsSuccess.ShouldBeTrue();
        seller.ChangeRole(manager, attendant.AccountId, SellerRole.Kitchen).IsSuccess.ShouldBeTrue();
        seller.RemoveMember(manager, otherManager.AccountId).Error.ShouldBe(SellerErrors.RoleForbidden);
        seller.RemoveMember(manager, OwnerId).Error.ShouldBe(SellerErrors.OnlyOneOwner);
        seller.Invite(attendant, Phone.Create("11966665555").Value, SellerRole.Attendant, Now).Error.ShouldBe(SellerErrors.RoleForbidden);
        seller.RemoveMember(seller.MemberOf(OwnerId)!, otherManager.AccountId).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public void CA_SEL_07_Licenca_ANP_aprovada_e_valida_libera_a_categoria()
    {
        var seller = Approved();
        var owner = seller.MemberOf(OwnerId)!;
        var license = seller.AddLicense(owner, "anp_glp_reseller", "ANP-123", Today.AddMonths(6), Today, Now).Value;
        seller.HasValidLicense("anp_glp_reseller", Today).ShouldBeFalse();

        seller.ReviewLicense(license.Id, true, OperatorId, null, Today, Now).IsSuccess.ShouldBeTrue();
        seller.HasValidLicense("anp_glp_reseller", Today).ShouldBeTrue();
        seller.HasValidLicense("afe", Today).ShouldBeFalse();
    }

    [Fact]
    public void Licenca_ja_vencida_ou_tipo_desconhecido_sao_recusados()
    {
        var seller = Approved();
        var owner = seller.MemberOf(OwnerId)!;
        seller.AddLicense(owner, "anp_glp_reseller", "ANP-1", Today, Today, Now).Error.ShouldBe(SellerErrors.LicenseAlreadyExpired);
        seller.AddLicense(owner, "x", "1", Today.AddDays(5), Today, Now).Error.ShouldBe(SellerErrors.InvalidLicenseType);
        seller.AddLicense(Join(seller, SellerRole.Attendant), "afe", "1", Today.AddDays(5), Today, Now).Error.ShouldBe(SellerErrors.RoleForbidden);
    }

    [Fact]
    public void CA_SEL_08_Aviso_a_30_dias_sai_uma_vez_para_dono_e_gerentes()
    {
        var seller = Approved();
        var owner = seller.MemberOf(OwnerId)!;
        var manager = Join(seller, SellerRole.Manager);
        Join(seller, SellerRole.Attendant);
        var license = seller.AddLicense(owner, "anp_glp_reseller", "ANP-123", Today.AddDays(30), Today, Now).Value;
        seller.ReviewLicense(license.Id, true, OperatorId, null, Today, Now);
        seller.ClearDomainEvents();

        seller.CheckLicenses(Today, Now);
        seller.CheckLicenses(Today.AddDays(1), Now);
        var notices = seller.DomainEvents.OfType<LicenseExpiring>().ToList();
        notices.ShouldHaveSingleItem().NotifyAccountIds.ShouldBe([OwnerId, manager.AccountId], ignoreOrder: true);
    }

    [Fact]
    public void CA_SEL_02_Licenca_vencendo_hoje_suspende_a_categoria()
    {
        var seller = Approved();
        var owner = seller.MemberOf(OwnerId)!;
        var license = seller.AddLicense(owner, "anp_glp_reseller", "ANP-123", Today.AddDays(1), Today, Now).Value;
        seller.ReviewLicense(license.Id, true, OperatorId, null, Today, Now);
        seller.ClearDomainEvents();

        var tomorrow = Today.AddDays(1);
        seller.CheckLicenses(tomorrow, Now.AddDays(1));
        license.Status.ShouldBe(LicenseStatus.Expired);
        seller.HasValidLicense("anp_glp_reseller", tomorrow).ShouldBeFalse();
        seller.DomainEvents.OfType<LicenseExpired>().ShouldHaveSingleItem().NotifyAccountIds.ShouldContain(OwnerId);
    }
}
