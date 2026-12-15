using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Modules.Sellers.Domain;

public static class SellerErrors
{
    public static readonly Error CnpjInactive = Error.Validation("sellers.cnpj_inactive", "Este CNPJ não está ativo na Receita Federal.");
    public static readonly Error CnpjNotFound = Error.Validation("sellers.cnpj_not_found", "Não encontramos este CNPJ na Receita Federal.");
    public static readonly Error CnpjInUse = Error.Conflict("sellers.cnpj_in_use", "Já existe uma loja com este CNPJ. Peça ao dono um convite para a equipe.");
    public static readonly Error NotFound = Error.NotFound("sellers.not_found", "Loja não encontrada.");
    public static readonly Error RoleForbidden = Error.Forbidden("sellers.role_forbidden", "Seu papel na loja não permite esta ação.");
    public static readonly Error NotEditable = Error.Conflict("sellers.not_editable", "A loja não pode ser alterada neste momento.");
    public static readonly Error InvalidTransition = Error.Conflict("sellers.invalid_transition", "Esta ação não vale para a situação atual da loja.");
    public static readonly Error Incomplete = Error.Validation("sellers.incomplete", "Preencha o endereço e o telefone da loja antes de enviar.");
    public static readonly Error InvalidName = Error.Validation("sellers.name_invalid", $"Use de 1 a {Seller.NameMaxLength} caracteres no nome.");
    public static readonly Error InvalidPhone = Error.Validation("sellers.phone_invalid", "Informe um telefone válido com DDD.");
    public static readonly Error InvalidPixKey = Error.Validation("sellers.pix_key_invalid", "Informe uma chave Pix válida.");
    public static readonly Error ReasonRequired = Error.Validation("sellers.reason_required", "Informe o motivo.");
    public static readonly Error ReasonTooLong = Error.Validation("sellers.reason_too_long", $"Use até {Seller.ReasonMaxLength} caracteres no motivo.");
    public static readonly Error OnlyOneOwner = Error.Validation("sellers.only_one_owner", "A loja tem um único dono; esse papel não muda por aqui.");
    public static readonly Error AlreadyInvited = Error.Conflict("sellers.already_invited", "Já existe um convite aberto para este telefone.");
    public static readonly Error InvitationNotFound = Error.NotFound("sellers.invitation_not_found", "Convite não encontrado ou expirado.");
    public static readonly Error MemberNotFound = Error.NotFound("sellers.member_not_found", "Pessoa não encontrada na equipe.");
    public static readonly Error InvalidLicenseType = Error.Validation("sellers.license_type_invalid", "Tipo de licença desconhecido.");
    public static readonly Error InvalidLicenseNumber = Error.Validation("sellers.license_number_invalid", "Informe o número da licença.");
    public static readonly Error LicenseAlreadyExpired = Error.Validation("sellers.license_expired", "A validade precisa ser uma data futura.");
    public static readonly Error LicenseNotFound = Error.NotFound("sellers.license_not_found", "Licença não encontrada.");

    public static readonly Error InvalidHours = Error.Validation("sellers.hours_invalid", "Confira os horários: até 3 turnos por dia, sem sobreposição e com abertura diferente do fechamento.");
    public static readonly Error InvalidPause = Error.Validation("sellers.pause_invalid", "Escolha uma pausa de 15, 30 ou 60 minutos.");
    public static readonly Error ImageInvalid = Error.Validation("sellers.image_invalid", "Envie uma imagem válida em JPEG, PNG ou WebP de até 5 MB.");

    /// <summary>Categoria regulada sem licença válida (CA-SEL-01). Usado pelo catálogo.</summary>
    public static readonly Error LicenseRequired = Error.Validation("sellers.license_required", "Esta categoria exige licença válida cadastrada e aprovada.");
}

public interface ISellerRepository
{
    Task<Seller?> GetAsync(SellerId id, CancellationToken cancellationToken);

    Task<Seller?> FindBySlugAsync(string slug, CancellationToken cancellationToken);

    Task<bool> CnpjExistsAsync(string cnpj, CancellationToken cancellationToken);

    Task<IReadOnlyList<Seller>> ListForAccountAsync(Guid accountId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Seller>> ListWithOpenInvitationsAsync(string phone, DateTimeOffset now, CancellationToken cancellationToken);

    Task<IReadOnlyList<Seller>> ListByStatusAsync(SellerStatus? status, CancellationToken cancellationToken);

    Task<IReadOnlyList<Seller>> ListWithValidLicensesAsync(CancellationToken cancellationToken);

    void Add(Seller seller);
}

public interface ISellersUnitOfWork
{
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
