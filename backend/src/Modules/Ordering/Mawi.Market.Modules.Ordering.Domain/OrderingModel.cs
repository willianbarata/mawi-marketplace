using Mawi.Market.SharedKernel.Domain;
using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Modules.Ordering.Domain;

public static class OrderingErrors
{
    public static readonly Error CartEmpty = Error.Validation("ordering.cart_empty", "Seu carrinho está vazio.");
    public static readonly Error CartOtherStore = Error.Conflict("ordering.cart_other_store", "Seu carrinho tem itens de outra loja. Esvazie o carrinho para pedir aqui.");
    public static readonly Error CartLineNotFound = Error.NotFound("ordering.cart_line_not_found", "Item do carrinho não encontrado.");
    public static readonly Error QuantityInvalid = Error.Validation("ordering.quantity_invalid", "Quantidade de 1 a 50.");
    public static readonly Error NotesTooLong = Error.Validation("ordering.notes_too_long", "Use até 140 caracteres na observação.");
    public static readonly Error CartTooBig = Error.Validation("ordering.cart_too_big", "O carrinho aceita até 50 itens diferentes.");
    public static readonly Error OrderNotFound = Error.NotFound("ordering.order_not_found", "Pedido não encontrado.");
    public static readonly Error StoreClosed = Error.Conflict("ordering.store_closed", "A loja não está recebendo pedidos agora.");
    public static readonly Error BelowMinimum = Error.Validation("ordering.below_minimum", "O pedido não atingiu o valor mínimo da loja.");
    public static readonly Error PaymentMethodInvalid = Error.Validation("ordering.payment_method_invalid", "Forma de pagamento não aceita por esta loja.");
    public static readonly Error AgeRequired = Error.Validation("ordering.age_required", "Este pedido tem item para maiores de idade: informe sua data de nascimento no perfil.");
    public static readonly Error Underage = Error.Forbidden("ordering.underage", "Este pedido tem item proibido para menores de idade.");
    public static readonly Error InvalidTransition = Error.Conflict("ordering.invalid_transition", "Essa ação não vale para a situação atual do pedido.");
    public static readonly Error CancelRequiresStore = Error.Conflict("ordering.cancel_requires_store", "A loja já aceitou o pedido. Peça o cancelamento à loja pelo chat ou suporte.");
    public static readonly Error ReasonRequired = Error.Validation("ordering.reason_required", "Informe o motivo.");
    public static readonly Error PrepInvalid = Error.Validation("ordering.prep_invalid", "Tempo de preparo de 5 a 180 minutos.");
    public static readonly Error LineNotFound = Error.NotFound("ordering.line_not_found", "Item do pedido não encontrado.");
    public static readonly Error SubstitutionNotFound = Error.NotFound("ordering.substitution_not_found", "Não há troca de item esperando sua resposta.");
    public static readonly Error SubstitutionPending = Error.Conflict("ordering.substitution_pending", "Já existe uma troca esperando a resposta do cliente.");
    public static readonly Error RoleForbidden = Error.Forbidden("ordering.role_forbidden", "Seu papel na loja não permite esta ação.");
    public static readonly Error SettingsInvalid = Error.Validation("ordering.settings_invalid", "Pedido mínimo de R$ 0 a R$ 1.000 e preparo de 5 a 180 minutos.");
    public static readonly Error MarketCartTooManyStores = Error.Validation("ordering.too_many_stores", "O carrinho aceita itens de até 10 lojas por compra.");
    public static readonly Error CheckoutNotFound = Error.NotFound("ordering.checkout_not_found", "Compra não encontrada.");
    public static readonly Error AddressRequired = Error.Validation("ordering.address_required", "Escolha um endereço para as lojas com entrega.");
    public static readonly Error MarketPaymentOnlineOnly = Error.Validation("ordering.market_payment_online_only", "Compras em Lojas aceitam pagamento online (Pix ou cartão).");
    public static readonly Error FulfillmentInvalid = Error.Validation("ordering.fulfillment_invalid", "Escolha entrega (delivery) ou retirada na loja (pickup).");
    public static readonly Error InvalidPickupCode = Error.Validation("ordering.invalid_pickup_code", "Código de retirada incorreto.");
    public static readonly Error ReturnNotFound = Error.NotFound("ordering.return_not_found", "Solicitação de devolução não encontrada.");
    public static readonly Error ReturnAlreadyExists = Error.Conflict("ordering.return_already_exists", "Já existe uma solicitação de devolução para este pedido.");
    public static readonly Error ReturnNotEligible = Error.Conflict("ordering.return_not_eligible", "Este pedido não é elegível para devolução por autoatendimento.");
    public static readonly Error RegretWindowClosed = Error.Conflict("ordering.regret_window_closed", "O prazo de 7 dias para arrependimento após a entrega já terminou.");
    public static readonly Error ReturnWindowClosed = Error.Conflict("ordering.return_window_closed", "O prazo para solicitar devolução por autoatendimento já terminou.");
    public static readonly Error ReturnDescriptionRequired = Error.Validation("ordering.return_description_required", "Descreva o problema com pelo menos 10 caracteres.");
    public static readonly Error ReturnTooManyPhotos = Error.Validation("ordering.return_too_many_photos", "Você pode anexar até 4 fotos na devolução.");
    public static readonly Error ReturnInvalidTransition = Error.Conflict("ordering.return_invalid_transition", "Esta ação não vale para a situação atual da devolução.");
    public static readonly Error ReturnReasonInvalid = Error.Validation("ordering.return_reason_invalid", "Motivo de devolução inválido.");
    public static readonly Error ReturnLogisticsInvalid = Error.Validation("ordering.return_logistics_invalid", "Modalidade de logística reversa inválida.");
    public static readonly Error InvalidFiscalKey = Error.Validation("ordering.invalid_fiscal_key", "Chave fiscal (NFC-e/NF-e) deve ter 44 dígitos numéricos.");
}

public enum OrderStatus
{
    AwaitingPayment = 0,
    AwaitingAcceptance = 1,
    Accepted = 2,
    Preparing = 3,
    Ready = 4,
    OutForDelivery = 5,
    Delivered = 6,
    Rejected = 7,
    Expired = 8,
    Cancelled = 9,
}

public enum PaymentMethod
{
    Pix = 0,
    Card = 1,
    CashOnDelivery = 2,
    CardOnDelivery = 3,
}

public static class PaymentMethods
{
    /// <summary>Pago pelo app (PSP); os demais são pagos na entrega, direto à loja (RN-PAY-04).</summary>
    public static bool IsOnline(this PaymentMethod method) => method is PaymentMethod.Pix or PaymentMethod.Card;
}

public sealed record CartLine(Guid Id, Guid ItemId, string Name, Guid? SizeId, List<Guid> OptionIds, Guid? SecondFlavorId, int Quantity, string? Notes, Guid? VariantId = null);

/// <summary>Carrinho do consumidor: uma loja por vez na Entrega (RN-ORD-01). Id = conta do consumidor.</summary>
public sealed class Cart : AggregateRoot<Guid>
{
    public const int MaxLines = 50;
    public const int MaxQuantity = 50;
    public const int NotesMaxLength = 140;

    private Cart()
    {
    }

    private Cart(Guid customerId)
        : base(customerId)
    {
    }

    public Guid? SellerId { get; private set; }

    public List<CartLine> Lines { get; private set; } = [];

    public static Cart For(Guid customerId) => new(customerId);

    /// <summary>Inclui ou troca a linha. Itens de outra loja só entram com <paramref name="replaceCart"/> (esvazia antes).</summary>
    public Result<CartLine> Put(Guid sellerId, CartLine line, bool replaceCart)
    {
        if (line.Quantity is < 1 or > MaxQuantity)
        {
            return OrderingErrors.QuantityInvalid;
        }

        if (line.Notes is { Length: > NotesMaxLength })
        {
            return OrderingErrors.NotesTooLong;
        }

        if (Lines.Count > 0 && SellerId != sellerId)
        {
            if (!replaceCart)
            {
                return OrderingErrors.CartOtherStore;
            }

            Lines = [];
        }

        var index = Lines.FindIndex(l => l.Id == line.Id);
        if (index < 0 && Lines.Count >= MaxLines)
        {
            return OrderingErrors.CartTooBig;
        }

        var stored = line with { Notes = string.IsNullOrWhiteSpace(line.Notes) ? null : line.Notes.Trim() };
        var lines = Lines.ToList();
        if (index >= 0)
        {
            lines[index] = stored;
        }
        else
        {
            lines.Add(stored);
        }

        Lines = lines;
        SellerId = sellerId;
        return stored;
    }

    public Result Remove(Guid lineId)
    {
        if (Lines.All(l => l.Id != lineId))
        {
            return OrderingErrors.CartLineNotFound;
        }

        Lines = Lines.Where(l => l.Id != lineId).ToList();
        if (Lines.Count == 0)
        {
            SellerId = null;
        }

        return Result.Success();
    }

    public void Clear()
    {
        Lines = [];
        SellerId = null;
    }
}

public sealed record OrderOption(Guid Id, string Name, long PriceCents);

/// <summary>Cópia do item comprado (RN-CAT-06). Linha removida (esgotou, documento) fica no histórico com valor zero.</summary>
public sealed record OrderLine(
    Guid Id,
    Guid ItemId,
    Guid? SizeId,
    Guid? SecondFlavorId,
    string Name,
    string? SizeName,
    string? SecondFlavorName,
    List<OrderOption> Options,
    int Quantity,
    long UnitPriceCents,
    string? Notes,
    Dictionary<string, string> Attributes,
    int? MinimumAge,
    bool Removed = false,
    string? RemovedReason = null,
    Guid? VariantId = null)
{
    public long TotalCents => Removed ? 0 : UnitPriceCents * Quantity;
}

public sealed record DeliveryAddress(Guid AddressId, string Text, string? Reference, double Latitude, double Longitude);

public sealed record OrderEvent(DateTimeOffset At, string Action, Guid? By, string? Note);

/// <summary>Troca proposta pela loja (RN-DLV-06): o consumidor responde até <see cref="ExpiresAt"/>; sem resposta, a linha sai.</summary>
public sealed record Substitution(Guid LineId, Guid ReplacementItemId, Guid? ReplacementSizeId, string ReplacementName, long ReplacementUnitPriceCents, DateTimeOffset ExpiresAt);

/// <summary>Valor a devolver ao consumidor por uma mudança no pedido (estorno parcial ou total, SPEC-PAY-001).</summary>
public sealed record RefundDue(long AmountCents, string Reason);

public sealed record PlaceOrderData(
    Guid SellerId,
    string SellerName,
    Guid CustomerId,
    string? CustomerName,
    string? CustomerPhone,
    int Number,
    DateOnly LocalDate,
    IReadOnlyList<OrderLine> Lines,
    long DeliveryFeeCents,
    int DeliveryEtaMinutes,
    DeliveryAddress Address,
    PaymentMethod PaymentMethod,
    string? Notes,
    string? DeliveryCode,
    int CommissionBps,
    Guid? CheckoutId = null,
    FulfillmentMode FulfillmentMode = FulfillmentMode.Delivery);

/// <summary>Pedido de delivery de uma loja (SPEC-ORD-001). Estados e quem muda cada um: RN-ORD-05.</summary>
public sealed class Order : AggregateRoot<Guid>, IOwnedBySeller
{
    public const int SubstitutionMinutes = 5;
    public const int LateCancelToleranceMinutes = 15;
    public const int ReasonMaxLength = 200;

    private Order()
    {
    }

    private Order(Guid id)
        : base(id)
    {
    }

    public Guid SellerId { get; private set; }

    /// <summary>Pedido-pai quando a compra veio do carrinho multi-loja (SPEC-MKT-001); nulo na Entrega avulsa.</summary>
    public Guid? CheckoutId { get; private set; }

    public FulfillmentMode FulfillmentMode { get; private set; }

    public string SellerName { get; private set; } = string.Empty;

    public Guid CustomerId { get; private set; }

    public string? CustomerName { get; private set; }

    /// <summary>Telefone do consumidor para a loja falar com ele; mascarado 24 h depois do fim (SPEC-ORD-001 §6.7).</summary>
    public string? CustomerPhone { get; private set; }

    /// <summary>Número curto por loja e dia (#0042, RN-ORD-10).</summary>
    public int Number { get; private set; }

    public DateOnly LocalDate { get; private set; }

    public OrderStatus Status { get; private set; }

    public PaymentMethod PaymentMethod { get; private set; }

    public List<OrderLine> Lines { get; private set; } = [];

    public long DeliveryFeeCents { get; private set; }

    public int DeliveryEtaMinutes { get; private set; }

    public DeliveryAddress Address { get; private set; } = null!;

    public string? Notes { get; private set; }

    /// <summary>Comissão do MAWI gravada na compra, em pontos-base (RN-PAY-08).</summary>
    public int CommissionBps { get; private set; }

    /// <summary>Código de 4 dígitos da entrega (RN-DLV-07); só o consumidor vê.</summary>
    public string? DeliveryCode { get; private set; }

    public DateTimeOffset PlacedAt { get; private set; }

    public DateTimeOffset? AcceptDeadline { get; private set; }

    public DateTimeOffset? AcceptedAt { get; private set; }

    public int? PrepMinutes { get; private set; }

    /// <summary>Hora prometida ao consumidor = aceite + preparo + deslocamento (RN-DLV-04).</summary>
    public DateTimeOffset? PromisedAt { get; private set; }

    public DateTimeOffset? FinishedAt { get; private set; }

    public string? CancelReason { get; private set; }

    /// <summary>Chave de 44 dígitos da NFC-e/NF-e enviada pelo integrador/ERP (docs/12 §3).</summary>
    public string? FiscalKey { get; private set; }

    public Substitution? PendingSubstitution { get; private set; }

    public List<OrderEvent> History { get; private set; } = [];

    public long SubtotalCents => Lines.Sum(l => l.TotalCents);

    public long TotalCents => SubtotalCents + DeliveryFeeCents;

    public bool IsActive => Status is OrderStatus.AwaitingPayment or OrderStatus.AwaitingAcceptance or OrderStatus.Accepted or OrderStatus.Preparing or OrderStatus.Ready or OrderStatus.OutForDelivery;

    public bool IsPaidOnline => PaymentMethod.IsOnline() && Status != OrderStatus.AwaitingPayment && History.Any(h => h.Action == "paid");

    public bool IsRetail => CheckoutId is not null || Lines.Any(l => l.VariantId is not null);

    public static Order Place(PlaceOrderData data, DateTimeOffset now, int acceptMinutes)
    {
        var order = new Order(Ids.New())
        {
            SellerId = data.SellerId,
            CheckoutId = data.CheckoutId,
            FulfillmentMode = data.FulfillmentMode,
            SellerName = data.SellerName,
            CustomerId = data.CustomerId,
            CustomerName = data.CustomerName,
            CustomerPhone = data.CustomerPhone,
            Number = data.Number,
            LocalDate = data.LocalDate,
            Lines = data.Lines.ToList(),
            DeliveryFeeCents = data.DeliveryFeeCents,
            DeliveryEtaMinutes = data.DeliveryEtaMinutes,
            Address = data.Address,
            PaymentMethod = data.PaymentMethod,
            Notes = string.IsNullOrWhiteSpace(data.Notes) ? null : data.Notes.Trim(),
            DeliveryCode = data.DeliveryCode,
            CommissionBps = data.CommissionBps,
            PlacedAt = now,
        };

        order.Log(now, "placed", data.CustomerId, null);
        if (data.PaymentMethod.IsOnline())
        {
            order.Status = OrderStatus.AwaitingPayment;
        }
        else
        {
            order.WaitForStore(now, acceptMinutes);
        }

        return order;
    }

    /// <summary>Pagamento confirmado pelo PSP (RN-PAY-01): vai para a fila da loja.</summary>
    public Result MarkPaid(DateTimeOffset now, int acceptMinutes)
    {
        if (Status != OrderStatus.AwaitingPayment)
        {
            return OrderingErrors.InvalidTransition;
        }

        Log(now, "paid", null, null);
        WaitForStore(now, acceptMinutes);
        return Result.Success();
    }

    public Result Accept(Guid by, int prepMinutes, DateTimeOffset now)
    {
        if (prepMinutes is < 5 or > 180)
        {
            return OrderingErrors.PrepInvalid;
        }

        if (Status != OrderStatus.AwaitingAcceptance)
        {
            return OrderingErrors.InvalidTransition;
        }

        Status = OrderStatus.Accepted;
        AcceptedAt = now;
        PrepMinutes = prepMinutes;
        PromisedAt = now.AddMinutes(prepMinutes + DeliveryEtaMinutes);
        Log(now, "accepted", by, $"{prepMinutes} min");
        return Result.Success();
    }

    public Result StartPreparing(Guid by, DateTimeOffset now) => Move(OrderStatus.Accepted, OrderStatus.Preparing, "preparing", by, now);

    public Result MarkReady(Guid by, DateTimeOffset now)
    {
        if (Status is not (OrderStatus.Accepted or OrderStatus.Preparing))
        {
            return OrderingErrors.InvalidTransition;
        }

        Status = OrderStatus.Ready;
        Log(now, "ready", by, null);
        return Result.Success();
    }

    /// <summary>Confirma a retirada na loja (pickup) com o código de 4 dígitos do consumidor (SPEC-MKT-002).</summary>
    public Result ConfirmPickup(string code, Guid by, DateTimeOffset now)
    {
        if (FulfillmentMode != FulfillmentMode.Pickup || Status != OrderStatus.Ready)
        {
            return OrderingErrors.InvalidTransition;
        }

        var trimmed = code?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(DeliveryCode) || !string.Equals(DeliveryCode, trimmed, StringComparison.Ordinal))
        {
            return OrderingErrors.InvalidPickupCode;
        }

        Status = OrderStatus.Delivered;
        FinishedAt = now;
        Log(now, "delivered", by, "Retirada confirmada na loja");
        return Result.Success();
    }

    public Result MarkOutForDelivery(Guid by, DateTimeOffset now) => Move(OrderStatus.Ready, OrderStatus.OutForDelivery, "out_for_delivery", by, now);

    public Result MarkDelivered(Guid by, DateTimeOffset now)
    {
        var moved = Move(OrderStatus.OutForDelivery, OrderStatus.Delivered, "delivered", by, now);
        if (moved.IsSuccess)
        {
            FinishedAt = now;
        }

        return moved;
    }

    public Result SetFiscalKey(string? fiscalKey, Guid by, DateTimeOffset now)
    {
        var digits = (fiscalKey ?? string.Empty).Trim();
        if (digits.Length != 44 || !digits.All(char.IsAsciiDigit))
        {
            return OrderingErrors.InvalidFiscalKey;
        }

        FiscalKey = digits;
        Log(now, "fiscal_key_set", by, digits[^8..]);
        return Result.Success();
    }

    /// <summary>Recusa da loja: estorno total (RN-DLV-01).</summary>
    public Result<RefundDue> Reject(Guid by, string reason, DateTimeOffset now)
    {
        if (Status != OrderStatus.AwaitingAcceptance)
        {
            return OrderingErrors.InvalidTransition;
        }

        return End(OrderStatus.Rejected, "rejected", by, reason, now);
    }

    /// <summary>Sem aceite no prazo (RN-ORD-06, CA-ORD-03).</summary>
    public Result<RefundDue> Expire(DateTimeOffset now)
    {
        if (Status != OrderStatus.AwaitingAcceptance || AcceptDeadline is not { } deadline || now < deadline)
        {
            return OrderingErrors.InvalidTransition;
        }

        return End(OrderStatus.Expired, "expired", null, "Loja não aceitou no prazo", now);
    }

    /// <summary>RN-ORD-07: sem custo até o aceite; depois, só por atraso acima do prometido.</summary>
    public Result<RefundDue> CancelByCustomer(string? reason, DateTimeOffset now)
    {
        if (Status is OrderStatus.AwaitingPayment or OrderStatus.AwaitingAcceptance)
        {
            return End(OrderStatus.Cancelled, "cancelled_by_customer", CustomerId, reason ?? "Cancelado pelo cliente", now);
        }

        var late = PromisedAt is { } promised && now > promised.AddMinutes(LateCancelToleranceMinutes);
        if (IsActive && late)
        {
            return End(OrderStatus.Cancelled, "cancelled_late", CustomerId, reason ?? "Atraso acima do prometido", now);
        }

        return IsActive ? OrderingErrors.CancelRequiresStore : OrderingErrors.InvalidTransition;
    }

    /// <summary>Cancelamento pela loja depois do aceite (com o consumidor de acordo, RN-ORD-07).</summary>
    public Result<RefundDue> CancelByStore(Guid by, string reason, DateTimeOffset now)
    {
        if (Status is not (OrderStatus.Accepted or OrderStatus.Preparing or OrderStatus.Ready))
        {
            return OrderingErrors.InvalidTransition;
        }

        return End(OrderStatus.Cancelled, "cancelled_by_store", by, reason, now);
    }

    /// <summary>Pagamento não concluído (Pix vencido, cartão recusado, RN-PAY-05).</summary>
    public Result CancelUnpaid(string reason, DateTimeOffset now)
    {
        if (Status != OrderStatus.AwaitingPayment)
        {
            return OrderingErrors.InvalidTransition;
        }

        Status = OrderStatus.Cancelled;
        CancelReason = reason;
        FinishedAt = now;
        Log(now, "payment_failed", null, reason);
        return Result.Success();
    }

    /// <summary>Remove a linha com estorno parcial (RN-DLV-06 e RN-DLV-08).</summary>
    public Result<RefundDue> RemoveLine(Guid lineId, Guid? by, string reason, DateTimeOffset now)
    {
        if (Status is not (OrderStatus.Accepted or OrderStatus.Preparing or OrderStatus.Ready or OrderStatus.OutForDelivery))
        {
            return OrderingErrors.InvalidTransition;
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return OrderingErrors.ReasonRequired;
        }

        var index = Lines.FindIndex(l => l.Id == lineId && !l.Removed);
        if (index < 0)
        {
            return OrderingErrors.LineNotFound;
        }

        var line = Lines[index];
        var lines = Lines.ToList();
        lines[index] = line with { Removed = true, RemovedReason = Trim(reason) };
        Lines = lines;
        if (PendingSubstitution?.LineId == lineId)
        {
            PendingSubstitution = null;
        }

        Log(now, "line_removed", by, $"{line.Quantity}x {line.Name}: {Trim(reason)}");
        return new RefundDue(line.TotalCents, Trim(reason));
    }

    /// <summary>A loja propõe trocar um item que acabou (RN-DLV-06). Uma troca por vez.</summary>
    public Result ProposeSubstitution(Guid by, Guid lineId, Guid replacementItemId, Guid? replacementSizeId, string replacementName, long replacementUnitPriceCents, DateTimeOffset now)
    {
        if (Status is not (OrderStatus.Accepted or OrderStatus.Preparing))
        {
            return OrderingErrors.InvalidTransition;
        }

        if (PendingSubstitution is not null)
        {
            return OrderingErrors.SubstitutionPending;
        }

        if (Lines.All(l => l.Id != lineId || l.Removed))
        {
            return OrderingErrors.LineNotFound;
        }

        PendingSubstitution = new Substitution(lineId, replacementItemId, replacementSizeId, replacementName, replacementUnitPriceCents, now.AddMinutes(SubstitutionMinutes));
        Log(now, "substitution_proposed", by, replacementName);
        return Result.Success();
    }

    /// <summary>
    /// Resposta do consumidor. Aceita: a linha passa a ser o substituto, cobrado no máximo pelo preço original (a diferença a
    /// menor é estornada). Recusa: a linha sai com estorno.
    /// </summary>
    public Result<RefundDue> AnswerSubstitution(bool accept, DateTimeOffset now)
    {
        if (PendingSubstitution is not { } proposal || now >= proposal.ExpiresAt)
        {
            return OrderingErrors.SubstitutionNotFound;
        }

        if (!accept)
        {
            return RemoveLine(proposal.LineId, CustomerId, "Troca recusada pelo cliente", now);
        }

        var index = Lines.FindIndex(l => l.Id == proposal.LineId);
        var line = Lines[index];
        var unit = Math.Min(line.UnitPriceCents, proposal.ReplacementUnitPriceCents);
        var lines = Lines.ToList();
        lines[index] = line with { ItemId = proposal.ReplacementItemId, SizeId = proposal.ReplacementSizeId, SecondFlavorId = null, Name = proposal.ReplacementName, SecondFlavorName = null, Options = [], UnitPriceCents = unit };
        Lines = lines;
        PendingSubstitution = null;
        Log(now, "substitution_accepted", CustomerId, proposal.ReplacementName);
        return new RefundDue((line.UnitPriceCents - unit) * line.Quantity, "Troca de item");
    }

    /// <summary>Sem resposta em 5 min vale a remoção (RN-DLV-06).</summary>
    public Result<RefundDue> ExpireSubstitution(DateTimeOffset now)
    {
        if (PendingSubstitution is not { } proposal || now < proposal.ExpiresAt)
        {
            return OrderingErrors.SubstitutionNotFound;
        }

        return RemoveLine(proposal.LineId, null, "Sem resposta à troca", now);
    }

    private void WaitForStore(DateTimeOffset now, int acceptMinutes)
    {
        Status = OrderStatus.AwaitingAcceptance;
        AcceptDeadline = now.AddMinutes(acceptMinutes);
    }

    private Result Move(OrderStatus from, OrderStatus to, string action, Guid by, DateTimeOffset now)
    {
        if (Status != from)
        {
            return OrderingErrors.InvalidTransition;
        }

        Status = to;
        Log(now, action, by, null);
        return Result.Success();
    }

    private Result<RefundDue> End(OrderStatus status, string action, Guid? by, string? reason, DateTimeOffset now)
    {
        if (status is OrderStatus.Rejected or OrderStatus.Cancelled && action != "cancelled_by_customer" && action != "cancelled_late" && string.IsNullOrWhiteSpace(reason))
        {
            return OrderingErrors.ReasonRequired;
        }

        var paid = IsPaidOnline;
        Status = status;
        CancelReason = reason is null ? null : Trim(reason);
        FinishedAt = now;
        PendingSubstitution = null;
        Log(now, action, by, CancelReason);
        return new RefundDue(paid ? TotalCents : 0, CancelReason ?? action);
    }

    private void Log(DateTimeOffset at, string action, Guid? by, string? note) =>
        History = [.. History, new OrderEvent(at, action, by, note)];

    private static string Trim(string value) => value.Trim().Length > ReasonMaxLength ? value.Trim()[..ReasonMaxLength] : value.Trim();
}

/// <summary>Configurações de pedido da loja: pedido mínimo, pagamento na entrega e preparo padrão (SPEC-ORD-001 §9).</summary>
public sealed class StoreOrderSettings : AggregateRoot<Guid>, IOwnedBySeller
{
    private StoreOrderSettings()
    {
    }

    private StoreOrderSettings(Guid sellerId)
        : base(sellerId)
    {
        SellerId = sellerId;
    }

    public Guid SellerId { get; private set; }

    public long MinimumOrderCents { get; private set; }

    public bool AcceptsCashOnDelivery { get; private set; } = true;

    public bool AcceptsCardOnDelivery { get; private set; } = true;

    public int DefaultPrepMinutes { get; private set; } = 30;

    public static StoreOrderSettings Default(Guid sellerId) => new(sellerId);

    public Result Update(long minimumOrderCents, bool cash, bool card, int prepMinutes)
    {
        if (minimumOrderCents is < 0 or > 100_000 || prepMinutes is < 5 or > 180)
        {
            return OrderingErrors.SettingsInvalid;
        }

        MinimumOrderCents = minimumOrderCents;
        AcceptsCashOnDelivery = cash;
        AcceptsCardOnDelivery = card;
        DefaultPrepMinutes = prepMinutes;
        return Result.Success();
    }

    public bool Accepts(PaymentMethod method) => method switch
    {
        PaymentMethod.CashOnDelivery => AcceptsCashOnDelivery,
        PaymentMethod.CardOnDelivery => AcceptsCardOnDelivery,
        _ => true,
    };
}
