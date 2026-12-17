using Mawi.Market.SharedKernel.Domain;
using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Modules.Couriers.Domain;

public enum CourierVehicleType
{
    Foot = 0,
    Bike = 1,
    Motorcycle = 2,
    Car = 3,
}

public enum CourierStatus
{
    Draft = 0,
    PendingReview = 1,
    Approved = 2,
    Rejected = 3,
    SuspendedDocumentExpired = 4,
    SuspendedManual = 5,
}

public enum CourierDocKind
{
    Selfie = 0,
    Cnh = 1,
    VehicleDoc = 2,
    Declaration = 3,
    BackgroundCheck = 4,
}

public enum CourierDocStatus
{
    Pending = 0,
    Approved = 1,
    Rejected = 2,
    Expired = 3,
}

public static class CouriersErrors
{
    public static readonly Error ProfileNotFound = Error.NotFound("couriers.profile_not_found", "Cadastro de entregador não encontrado.");
    public static readonly Error DocumentNotFound = Error.NotFound("couriers.document_not_found", "Documento do entregador não encontrado.");
    public static readonly Error InvalidName = Error.Validation("couriers.invalid_name", "Informe o nome completo do entregador.");
    public static readonly Error InvalidCpf = Error.Validation("couriers.invalid_cpf", "Informe um CPF válido.");
    public static readonly Error PixMustMatchCpf = Error.Validation("couriers.pix_must_match_cpf", "A chave Pix deve ser o CPF do próprio entregador (RN-LOG-06).");
    public static readonly Error InvalidVehicle = Error.Validation("couriers.invalid_vehicle", "Tipo de veículo inválido.");
    public static readonly Error VehicleDetailsRequired = Error.Validation("couriers.vehicle_details_required", "Informe a placa e o modelo para moto ou carro.");
    public static readonly Error CityNotServed = Error.Validation("couriers.city_not_served", "Esta cidade ainda não está atendida pela Rede MAWI.");
    public static readonly Error InvalidDocKind = Error.Validation("couriers.invalid_doc_kind", "Tipo de documento inválido.");
    public static readonly Error ExpiryRequired = Error.Validation("couriers.expiry_required", "Informe uma data de validade futura para este documento.");
    public static readonly Error MissingDocuments = Error.Validation("couriers.missing_documents", "Envie todos os documentos obrigatórios válidos antes de submeter.");
    public static readonly Error InvalidTransition = Error.Conflict("couriers.invalid_transition", "Ação não permitida no estado atual do cadastro.");
    public static readonly Error NotApproved = Error.Conflict("couriers.not_approved", "Apenas entregadores aprovados e com documentos em dia podem ficar online.");
    public static readonly Error ReasonRequired = Error.Validation("couriers.reason_required", "Informe o motivo da decisão.");
    public static readonly Error CpfAlreadyRegistered = Error.Conflict("couriers.cpf_already_registered", "Este CPF já está cadastrado em outro perfil de entregador.");
}

public static class CpfValidator
{
    public static string DigitsOnly(string? raw) =>
        string.IsNullOrWhiteSpace(raw) ? string.Empty : new string(raw.Where(char.IsDigit).ToArray());

    public static bool IsValid(string? raw)
    {
        var d = DigitsOnly(raw);
        if (d.Length != 11 || d.Distinct().Count() == 1)
        {
            return false;
        }

        var sum1 = 0;
        for (var i = 0; i < 9; i++)
        {
            sum1 += (d[i] - '0') * (10 - i);
        }

        var r1 = sum1 % 11;
        var c1 = r1 < 2 ? 0 : 11 - r1;
        if ((d[9] - '0') != c1)
        {
            return false;
        }

        var sum2 = 0;
        for (var i = 0; i < 10; i++)
        {
            sum2 += (d[i] - '0') * (11 - i);
        }

        var r2 = sum2 % 11;
        var c2 = r2 < 2 ? 0 : 11 - r2;
        return (d[10] - '0') == c2;
    }
}

/// <summary>Cadastro do entregador autônomo da Rede MAWI (SPEC-LOG-001, RN-LOG-07, docs/03 §6).</summary>
public sealed class CourierProfile : Entity<Guid>
{
    private readonly List<CourierDocument> _documents = [];

    private CourierProfile()
    {
    }

    public Guid AccountId { get; private set; }

    public string FullName { get; private set; } = string.Empty;

    public string Cpf { get; private set; } = string.Empty;

    public string PixKey { get; private set; } = string.Empty;

    public string City { get; private set; } = string.Empty;

    public string State { get; private set; } = string.Empty;

    public CourierVehicleType VehicleType { get; private set; }

    public string? VehiclePlate { get; private set; }

    public string? VehicleModel { get; private set; }

    public CourierStatus Status { get; private set; }

    public string? RejectionReason { get; private set; }

    public bool IsOnline { get; private set; }

    public double? LastLatitude { get; private set; }

    public double? LastLongitude { get; private set; }

    public DateTimeOffset? LastLocationAt { get; private set; }

    public int OffersReceivedCount { get; private set; }

    public int OffersAcceptedCount { get; private set; }

    public int CompletedDeliveriesCount { get; private set; }

    public int CancelledAfterAcceptCount { get; private set; }

    public double RatingAverage { get; private set; }

    public long TotalDeliverySeconds { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyList<CourierDocument> Documents => _documents;

    public static Result<CourierProfile> Create(
        Guid accountId,
        string fullName,
        string cpf,
        string pixKey,
        string city,
        string state,
        CourierVehicleType vehicleType,
        string? vehiclePlate,
        string? vehicleModel,
        DateTimeOffset now)
    {
        var validation = ValidateProfileData(fullName, cpf, pixKey, vehicleType, vehiclePlate, vehicleModel);
        if (validation.IsFailure)
        {
            return validation.Error;
        }

        var cleanCpf = CpfValidator.DigitsOnly(cpf);
        var isMotorized = vehicleType is CourierVehicleType.Motorcycle or CourierVehicleType.Car;

        return new CourierProfile
        {
            Id = Ids.New(),
            AccountId = accountId,
            FullName = fullName.Trim(),
            Cpf = cleanCpf,
            PixKey = cleanCpf,
            City = city.Trim(),
            State = state.Trim().ToUpperInvariant(),
            VehicleType = vehicleType,
            VehiclePlate = isMotorized ? vehiclePlate!.Trim().ToUpperInvariant() : null,
            VehicleModel = isMotorized ? vehicleModel!.Trim() : null,
            Status = CourierStatus.Draft,
            RatingAverage = 5.0,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    public Result UpdateDetails(
        string fullName,
        string cpf,
        string pixKey,
        string city,
        string state,
        CourierVehicleType vehicleType,
        string? vehiclePlate,
        string? vehicleModel,
        DateTimeOffset now)
    {
        var validation = ValidateProfileData(fullName, cpf, pixKey, vehicleType, vehiclePlate, vehicleModel);
        if (validation.IsFailure)
        {
            return validation.Error;
        }

        var cleanCpf = CpfValidator.DigitsOnly(cpf);
        var isMotorized = vehicleType is CourierVehicleType.Motorcycle or CourierVehicleType.Car;

        FullName = fullName.Trim();
        Cpf = cleanCpf;
        PixKey = cleanCpf;
        City = city.Trim();
        State = state.Trim().ToUpperInvariant();
        VehicleType = vehicleType;
        VehiclePlate = isMotorized ? vehiclePlate!.Trim().ToUpperInvariant() : null;
        VehicleModel = isMotorized ? vehicleModel!.Trim() : null;
        UpdatedAt = now;
        return Result.Success();
    }

    private static Result ValidateProfileData(
        string fullName,
        string cpf,
        string pixKey,
        CourierVehicleType vehicleType,
        string? vehiclePlate,
        string? vehicleModel)
    {
        if (string.IsNullOrWhiteSpace(fullName) || fullName.Trim().Length < 4 || fullName.Trim().Length > 120)
        {
            return CouriersErrors.InvalidName;
        }

        if (!CpfValidator.IsValid(cpf))
        {
            return CouriersErrors.InvalidCpf;
        }

        var cleanCpf = CpfValidator.DigitsOnly(cpf);
        var cleanPix = CpfValidator.DigitsOnly(pixKey);
        if (cleanPix != cleanCpf)
        {
            return CouriersErrors.PixMustMatchCpf;
        }

        if (vehicleType is CourierVehicleType.Motorcycle or CourierVehicleType.Car)
        {
            if (string.IsNullOrWhiteSpace(vehiclePlate) || vehiclePlate.Trim().Length < 7
                || string.IsNullOrWhiteSpace(vehicleModel) || vehicleModel.Trim().Length < 2)
            {
                return CouriersErrors.VehicleDetailsRequired;
            }
        }

        return Result.Success();
    }

    public IReadOnlyList<CourierDocKind> RequiredDocumentKinds() => VehicleType switch
    {
        CourierVehicleType.Motorcycle or CourierVehicleType.Car =>
            [CourierDocKind.Selfie, CourierDocKind.Cnh, CourierDocKind.VehicleDoc, CourierDocKind.BackgroundCheck],
        _ =>
            [CourierDocKind.Selfie, CourierDocKind.Declaration, CourierDocKind.BackgroundCheck],
    };

    public static bool RequiresExpiry(CourierDocKind kind) =>
        kind is CourierDocKind.Cnh or CourierDocKind.VehicleDoc;

    public CourierDocument AttachDocument(CourierDocKind kind, string fileKey, string contentType, DateTimeOffset? expiresAt, DateTimeOffset now)
    {
        var doc = CourierDocument.Create(Id, kind, fileKey, contentType, expiresAt, now);
        _documents.Add(doc);
        UpdatedAt = now;
        return doc;
    }

    public Result Submit(DateTimeOffset now)
    {
        if (Status is not (CourierStatus.Draft or CourierStatus.Rejected or CourierStatus.SuspendedDocumentExpired))
        {
            return CouriersErrors.InvalidTransition;
        }

        var required = RequiredDocumentKinds();
        foreach (var kind in required)
        {
            var latest = _documents
                .Where(d => d.Kind == kind && d.Status != CourierDocStatus.Rejected && d.Status != CourierDocStatus.Expired)
                .OrderByDescending(d => d.UploadedAt)
                .FirstOrDefault();

            if (latest is null)
            {
                return CouriersErrors.MissingDocuments;
            }

            if (latest.ExpiresAt is { } exp && exp <= now)
            {
                return CouriersErrors.MissingDocuments;
            }
        }

        Status = CourierStatus.PendingReview;
        RejectionReason = null;
        UpdatedAt = now;
        return Result.Success();
    }

    public Result Approve(DateTimeOffset now)
    {
        if (Status is not (CourierStatus.PendingReview or CourierStatus.SuspendedDocumentExpired or CourierStatus.SuspendedManual))
        {
            return CouriersErrors.InvalidTransition;
        }

        foreach (var kind in RequiredDocumentKinds())
        {
            var latest = _documents
                .Where(d => d.Kind == kind)
                .OrderByDescending(d => d.UploadedAt)
                .FirstOrDefault();
            if (latest is null || (latest.ExpiresAt is { } exp && exp <= now))
            {
                return CouriersErrors.MissingDocuments;
            }

            latest.Approve();
        }

        Status = CourierStatus.Approved;
        RejectionReason = null;
        UpdatedAt = now;
        return Result.Success();
    }

    public Result Reject(string reason, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 5)
        {
            return CouriersErrors.ReasonRequired;
        }

        Status = CourierStatus.Rejected;
        RejectionReason = reason.Trim();
        IsOnline = false;
        UpdatedAt = now;
        return Result.Success();
    }

    public Result SuspendManual(string reason, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 5)
        {
            return CouriersErrors.ReasonRequired;
        }

        Status = CourierStatus.SuspendedManual;
        RejectionReason = reason.Trim();
        IsOnline = false;
        UpdatedAt = now;
        return Result.Success();
    }

    /// <summary>RN-LOG-07: documento obrigatório vencido suspende o entregador até atualização.</summary>
    public bool SuspendIfDocumentExpired(DateTimeOffset now)
    {
        if (Status != CourierStatus.Approved)
        {
            return false;
        }

        var expiredKinds = new List<CourierDocKind>();
        foreach (var kind in RequiredDocumentKinds())
        {
            var latest = _documents
                .Where(d => d.Kind == kind && d.Status == CourierDocStatus.Approved)
                .OrderByDescending(d => d.UploadedAt)
                .FirstOrDefault();

            if (latest is { ExpiresAt: { } exp } && exp <= now)
            {
                latest.MarkExpired();
                expiredKinds.Add(kind);
            }
        }

        if (expiredKinds.Count == 0)
        {
            return false;
        }

        Status = CourierStatus.SuspendedDocumentExpired;
        RejectionReason = $"Documento vencido ({string.Join(", ", expiredKinds)}). Envie novo documento para reativar (RN-LOG-07).";
        IsOnline = false;
        UpdatedAt = now;
        return true;
    }

    public Result SetOnline(bool online, double? latitude, double? longitude, DateTimeOffset now)
    {
        if (online)
        {
            if (Status != CourierStatus.Approved)
            {
                return CouriersErrors.NotApproved;
            }

            if (SuspendIfDocumentExpired(now))
            {
                return CouriersErrors.NotApproved;
            }
        }

        IsOnline = online;
        if (latitude.HasValue && longitude.HasValue)
        {
            LastLatitude = latitude;
            LastLongitude = longitude;
            LastLocationAt = now;
        }

        UpdatedAt = now;
        return Result.Success();
    }

    public void UpdateLocation(double latitude, double longitude, DateTimeOffset now)
    {
        LastLatitude = latitude;
        LastLongitude = longitude;
        LastLocationAt = now;
        UpdatedAt = now;
    }

    public void RecordOfferOutcome(bool accepted, DateTimeOffset now)
    {
        OffersReceivedCount++;
        if (accepted)
        {
            OffersAcceptedCount++;
        }

        UpdatedAt = now;
    }

    public void RecordDeliveryCompleted(int durationSeconds, DateTimeOffset now)
    {
        CompletedDeliveriesCount++;
        TotalDeliverySeconds += Math.Max(0, durationSeconds);
        UpdatedAt = now;
    }

    public double AcceptanceRate() =>
        OffersReceivedCount == 0 ? 1.0 : Math.Round((double)OffersAcceptedCount / OffersReceivedCount, 4);
}

public sealed class CourierDocument : Entity<Guid>
{
    private CourierDocument()
    {
    }

    public Guid CourierProfileId { get; private set; }

    public CourierDocKind Kind { get; private set; }

    public string FileKey { get; private set; } = string.Empty;

    public string ContentType { get; private set; } = string.Empty;

    public DateTimeOffset? ExpiresAt { get; private set; }

    public CourierDocStatus Status { get; private set; }

    public DateTimeOffset UploadedAt { get; private set; }

    public static CourierDocument Create(
        Guid profileId,
        CourierDocKind kind,
        string fileKey,
        string contentType,
        DateTimeOffset? expiresAt,
        DateTimeOffset now) => new()
        {
            Id = Ids.New(),
            CourierProfileId = profileId,
            Kind = kind,
            FileKey = fileKey,
            ContentType = contentType,
            ExpiresAt = expiresAt,
            Status = CourierDocStatus.Pending,
            UploadedAt = now,
        };

    public void Approve() => Status = CourierDocStatus.Approved;

    public void MarkExpired() => Status = CourierDocStatus.Expired;

    public void SetExpiresAt(DateTimeOffset expiresAt) => ExpiresAt = expiresAt;
}

/// <summary>Sessão online do entregador para registro de tempo conectado (docs/03 §6).</summary>
public sealed class CourierAvailabilitySession : Entity<Guid>
{
    private CourierAvailabilitySession()
    {
    }

    public Guid CourierProfileId { get; private set; }

    public Guid AccountId { get; private set; }

    public DateTimeOffset StartedAt { get; private set; }

    public DateTimeOffset? EndedAt { get; private set; }

    public static CourierAvailabilitySession Open(Guid profileId, Guid accountId, DateTimeOffset now) => new()
    {
        Id = Ids.New(),
        CourierProfileId = profileId,
        AccountId = accountId,
        StartedAt = now,
    };

    public void Close(DateTimeOffset now)
    {
        EndedAt ??= now < StartedAt ? StartedAt : now;
    }

    public double DurationSeconds(DateTimeOffset now) =>
        Math.Max(0, ((EndedAt ?? now) - StartedAt).TotalSeconds);
}
