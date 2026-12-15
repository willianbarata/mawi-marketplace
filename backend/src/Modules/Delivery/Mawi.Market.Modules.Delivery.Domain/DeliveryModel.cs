using Mawi.Market.SharedKernel.Domain;
using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Modules.Delivery.Domain;

public static class DeliveryErrors
{
    public static readonly Error NotFound = Error.NotFound("delivery.not_found", "Entrega não encontrada.");
    public static readonly Error OrderNotReady = Error.Conflict("delivery.order_not_ready", "O pedido precisa estar pronto para sair.");
    public static readonly Error NotACourier = Error.Validation("delivery.not_a_courier", "Essa pessoa não é entregadora da loja.");
    public static readonly Error AlreadyStarted = Error.Conflict("delivery.already_started", "A entrega já saiu; não dá para trocar o entregador.");
    public static readonly Error InvalidTransition = Error.Conflict("delivery.invalid_transition", "Essa ação não vale para a situação da entrega.");
    public static readonly Error CodeRequired = Error.Validation("delivery.code_required", "Peça ao cliente o código de entrega.");
    public static readonly Error CodeWrong = Error.Validation("delivery.code_wrong", "Código incorreto.");
    public static readonly Error CodeLocked = Error.Conflict("delivery.code_locked", "Código errado muitas vezes. Conclua com justificativa; o suporte vai analisar.");
    public static readonly Error PhotoRequired = Error.Validation("delivery.photo_required", "Sem o código, tire uma foto da entrega antes de concluir.");
    public static readonly Error PhotoInvalid = Error.Validation("delivery.photo_invalid", "Envie uma foto JPEG, PNG ou WebP de até 5 MB.");
    public static readonly Error JustificationRequired = Error.Validation("delivery.justification_required", "Explique por que a entrega foi concluída sem o código.");
    public static readonly Error CylinderRequired = Error.Validation("delivery.cylinder_exchange_required", "Confirme a troca do vasilhame (recebido ou vendido) antes de concluir.");
    public static readonly Error AgeCheckRequired = Error.Validation("delivery.age_check_required", "Confira o documento do cliente (item para maiores de idade) antes de concluir.");
    public static readonly Error PositionInvalid = Error.Validation("delivery.position_invalid", "Posição inválida.");
}

public enum DeliveryStatus
{
    Assigned = 0,
    OnTheWay = 1,
    Delivered = 2,
}

public enum CylinderOutcome
{
    Received = 0,
    Sold = 1,
}

/// <summary>Entrega pelo entregador da própria loja (SPEC-DLV-001). Uma por pedido.</summary>
public sealed class Delivery : AggregateRoot<Guid>, IOwnedBySeller
{
    public const int MaxCodeAttempts = 5;

    private Delivery()
    {
    }

    private Delivery(Guid id)
        : base(id)
    {
    }

    public Guid SellerId { get; private set; }

    public Guid OrderId { get; private set; }

    public Guid CourierAccountId { get; private set; }

    public DeliveryStatus Status { get; private set; }

    /// <summary>Pedido com item de troca de botijão (RN-DLV1-05).</summary>
    public bool RequiresCylinder { get; private set; }

    /// <summary>Pedido com item de idade mínima: documento conferido na porta (RN-DLV1-08).</summary>
    public bool RequiresAgeCheck { get; private set; }

    public CylinderOutcome? Cylinder { get; private set; }

    public bool? DocumentOk { get; private set; }

    public int CodeAttempts { get; private set; }

    public bool ConfirmedWithCode { get; private set; }

    /// <summary>Concluída sem código: vira caso de suporte (RN-DLV1-04).</summary>
    public string? Justification { get; private set; }

    /// <summary>Foto de prova (S3 privado), obrigatória quando a entrega é concluída sem o código.</summary>
    public string? ProofPhotoKey { get; private set; }

    public DateTimeOffset AssignedAt { get; private set; }

    public DateTimeOffset? StartedAt { get; private set; }

    public DateTimeOffset? DeliveredAt { get; private set; }

    public double? LastLatitude { get; private set; }

    public double? LastLongitude { get; private set; }

    public DateTimeOffset? LastPositionAt { get; private set; }

    public bool CodeLocked => CodeAttempts >= MaxCodeAttempts;

    public static Delivery Assign(Guid sellerId, Guid orderId, Guid courierAccountId, bool requiresCylinder, bool requiresAgeCheck, DateTimeOffset now) => new(Ids.New())
    {
        SellerId = sellerId,
        OrderId = orderId,
        CourierAccountId = courierAccountId,
        RequiresCylinder = requiresCylinder,
        RequiresAgeCheck = requiresAgeCheck,
        Status = DeliveryStatus.Assigned,
        AssignedAt = now,
    };

    /// <summary>Troca o entregador antes da saída (RN-DLV1-02).</summary>
    public Result Reassign(Guid courierAccountId, DateTimeOffset now)
    {
        if (Status != DeliveryStatus.Assigned)
        {
            return DeliveryErrors.AlreadyStarted;
        }

        CourierAccountId = courierAccountId;
        AssignedAt = now;
        return Result.Success();
    }

    public Result Start(DateTimeOffset now)
    {
        if (Status != DeliveryStatus.Assigned)
        {
            return DeliveryErrors.InvalidTransition;
        }

        Status = DeliveryStatus.OnTheWay;
        StartedAt = now;
        return Result.Success();
    }

    /// <summary>Posição só durante a entrega (RN-DLV1-03).</summary>
    public Result Track(double latitude, double longitude, DateTimeOffset now)
    {
        if (Status != DeliveryStatus.OnTheWay)
        {
            return DeliveryErrors.InvalidTransition;
        }

        if (latitude is < -90 or > 90 || longitude is < -180 or > 180)
        {
            return DeliveryErrors.PositionInvalid;
        }

        LastLatitude = latitude;
        LastLongitude = longitude;
        LastPositionAt = now;
        return Result.Success();
    }

    public Result ConfirmCylinder(CylinderOutcome outcome)
    {
        if (Status != DeliveryStatus.OnTheWay)
        {
            return DeliveryErrors.InvalidTransition;
        }

        Cylinder = outcome;
        return Result.Success();
    }

    public Result CheckDocument(bool ok)
    {
        if (Status != DeliveryStatus.OnTheWay)
        {
            return DeliveryErrors.InvalidTransition;
        }

        DocumentOk = ok;
        return Result.Success();
    }

    /// <summary>
    /// Conclui a entrega (RN-DLV1-04/05/08): vasilhame e documento conferidos antes; com código, ele precisa bater
    /// (5 erros bloqueiam, CA-DLV1-02); sem código, só com justificativa.
    /// </summary>
    public Result AttachProofPhoto(string key)
    {
        if (Status != DeliveryStatus.OnTheWay)
        {
            return DeliveryErrors.InvalidTransition;
        }

        ProofPhotoKey = key;
        return Result.Success();
    }

    public Result Complete(string? expectedCode, string? code, string? justification, DateTimeOffset now)
    {
        if (Status != DeliveryStatus.OnTheWay)
        {
            return DeliveryErrors.InvalidTransition;
        }

        if (RequiresCylinder && Cylinder is null)
        {
            return DeliveryErrors.CylinderRequired;
        }

        if (RequiresAgeCheck && DocumentOk is null)
        {
            return DeliveryErrors.AgeCheckRequired;
        }

        if (expectedCode is not null)
        {
            if (!string.IsNullOrWhiteSpace(code))
            {
                if (CodeLocked)
                {
                    return DeliveryErrors.CodeLocked;
                }

                if (code.Trim() != expectedCode)
                {
                    CodeAttempts++;
                    return CodeLocked ? DeliveryErrors.CodeLocked : DeliveryErrors.CodeWrong;
                }

                ConfirmedWithCode = true;
            }
            else if (!CodeLocked)
            {
                return DeliveryErrors.CodeRequired;
            }
            else if (string.IsNullOrWhiteSpace(justification))
            {
                return DeliveryErrors.JustificationRequired;
            }
            else if (ProofPhotoKey is null)
            {
                return DeliveryErrors.PhotoRequired;
            }
            else
            {
                Justification = justification.Trim().Length > 300 ? justification.Trim()[..300] : justification.Trim();
            }
        }

        Status = DeliveryStatus.Delivered;
        DeliveredAt = now;
        LastLatitude = null;
        LastLongitude = null;
        LastPositionAt = null;
        return Result.Success();
    }
}

/// <summary>Posição do entregador numa entrega; guardada 30 dias para disputa e apagada depois (RN-DLV1-03).</summary>
public sealed class CourierPosition
{
    private CourierPosition()
    {
    }

    public CourierPosition(Guid deliveryId, Guid sellerId, double latitude, double longitude, DateTimeOffset at)
    {
        Id = Ids.New();
        DeliveryId = deliveryId;
        SellerId = sellerId;
        Latitude = latitude;
        Longitude = longitude;
        At = at;
    }

    public Guid Id { get; private set; }

    public Guid DeliveryId { get; private set; }

    public Guid SellerId { get; private set; }

    public double Latitude { get; private set; }

    public double Longitude { get; private set; }

    public DateTimeOffset At { get; private set; }
}
