using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Mawi.Market.SharedKernel.Domain;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.ValueObjects;

namespace Mawi.Market.Modules.Reviews.Domain;

public static class ReviewErrors
{
    public static readonly Error NotAllowed = Error.Conflict("reviews.not_allowed", "Este pedido não pode ser avaliado.");
    public static readonly Error EditWindowClosed = Error.Conflict("reviews.edit_window_closed", "O prazo de 7 dias para editar esta avaliação já terminou.");
    public static readonly Error ReviewWindowClosed = Error.Conflict("reviews.review_window_closed", "O prazo de 14 dias após a entrega para avaliar já terminou.");
    public static readonly Error AlreadyAnswered = Error.Conflict("reviews.already_answered", "Esta avaliação já foi respondida pela loja.");
    public static readonly Error RoleForbidden = Error.Forbidden("reviews.role_forbidden", "Só o dono ou gerente da loja pode responder avaliações.");
    public static readonly Error InvalidTarget = Error.Validation("reviews.invalid_target", "Alvo da avaliação inválido. Use store ou courier.");
    public static readonly Error InvalidRating = Error.Validation("reviews.invalid_rating", "A nota deve ser de 1 a 5 estrelas.");
    public static readonly Error CommentTooLong = Error.Validation("reviews.comment_too_long", "O comentário deve ter no máximo 500 caracteres.");
    public static readonly Error InvalidTag = Error.Validation("reviews.invalid_tag", "Marcador de avaliação desconhecido.");
    public static readonly Error AnswerRequired = Error.Validation("reviews.answer_required", "Escreva uma resposta para a avaliação.");
    public static readonly Error AnswerTooLong = Error.Validation("reviews.answer_too_long", "A resposta deve ter no máximo 500 caracteres.");
    public static readonly Error NotFound = Error.NotFound("reviews.not_found", "Avaliação não encontrada.");
}

public enum ReviewTarget
{
    Store = 0,
    Courier = 1,
}

public enum ReviewTextState
{
    Visible = 0,
    InModeration = 1,
    Removed = 2,
}

/// <summary>Filtro automático de dado pessoal e ofensas (SPEC-REV-001 RN-REV-06, CA-REV-06).</summary>
public static partial class ReviewTextFilter
{
    private static readonly string[] OffensiveWords =
    [
        "idiota", "imbecil", "burro", "lixo", "vagabundo", "vagabunda",
        "pilantra", "ladrao", "desgracado", "desgracada", "merda", "porra",
        "caralho", "puta", "fdp", "arrombado", "babaca", "otario",
    ];

    [GeneratedRegex(@"[a-zA-Z0-9._%+\-]+@[a-zA-Z0-9.\-]+\.[a-zA-Z]{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"\b\d{3}\.\d{3}\.\d{3}-\d{2}\b", RegexOptions.CultureInvariant)]
    private static partial Regex FormattedCpfRegex();

    [GeneratedRegex(@"\b\d{11}\b", RegexOptions.CultureInvariant)]
    private static partial Regex ElevenDigitsRegex();

    [GeneratedRegex(@"(?:\+?\d{1,3}[\s.\-]?)?(?:\(?\d{2}\)?[\s.\-]?)?\d{4,5}[\s.\-]?\d{4}", RegexOptions.CultureInvariant)]
    private static partial Regex PhoneRegex();

    public static (bool Flagged, string? Reason) Inspect(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return (false, null);
        }

        if (EmailRegex().IsMatch(text))
        {
            return (true, "email");
        }

        if (FormattedCpfRegex().IsMatch(text) || ElevenDigitsRegex().Matches(text).Any(m => Cpf.Create(m.Value).IsSuccess))
        {
            return (true, "cpf");
        }

        if (PhoneRegex().IsMatch(text))
        {
            return (true, "phone");
        }

        var normalized = Fold(text);
        var words = normalized.Split([' ', '\t', '\r', '\n', ',', '.', '!', '?', ';', ':', '-', '_', '/', '"', '\'', '(', ')'], StringSplitOptions.RemoveEmptyEntries);
        foreach (var word in words)
        {
            if (OffensiveWords.Contains(word, StringComparer.Ordinal))
            {
                return (true, "profanity");
            }
        }

        return (false, null);
    }

    private static string Fold(string input)
    {
        var formD = input.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(formD.Length);
        foreach (var ch in formD)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(char.ToLowerInvariant(ch));
            }
        }

        return sb.ToString();
    }
}

public sealed record RatingSample(int Rating, DateTimeOffset SubmittedAt);

public sealed record RatingSnapshot(decimal? Average, int ReviewCount, decimal WeightedSum, int WeightTotal)
{
    public bool IsNew => ReviewCount < RatingCalculator.MinimumForPublicAverage;
}

/// <summary>Cálculo de nota ponderada por recência (SPEC-REV-001 RN-REV-05, CA-REV-07).</summary>
public static class RatingCalculator
{
    public const int WindowDays = 180;
    public const int RecentDays = 30;
    public const int MinimumForPublicAverage = 5;

    public static RatingSnapshot Compute(IEnumerable<RatingSample> samples, DateTimeOffset now)
    {
        var windowCutoff = now.AddDays(-WindowDays);
        var recentCutoff = now.AddDays(-RecentDays);
        var count = 0;
        var weightedSum = 0m;
        var weightTotal = 0;

        foreach (var s in samples)
        {
            if (s.SubmittedAt < windowCutoff)
            {
                continue;
            }

            var weight = s.SubmittedAt >= recentCutoff ? 2 : 1;
            count++;
            weightedSum += s.Rating * weight;
            weightTotal += weight;
        }

        var average = count >= MinimumForPublicAverage && weightTotal > 0
            ? Math.Round(weightedSum / weightTotal, 1, MidpointRounding.AwayFromZero)
            : (decimal?)null;

        return new RatingSnapshot(average, count, weightedSum, weightTotal);
    }
}

/// <summary>Avaliação de loja ou entregador de um pedido entregue (SPEC-REV-001).</summary>
public sealed class Review : AggregateRoot<Guid>, IOwnedBySeller
{
    public const int EditWindowDays = 7;
    public const int SubmitWindowDays = 14;
    public const int MaxCommentLength = 500;
    public const int MaxAnswerLength = 500;

    private static readonly string[] AllowedTags =
    [
        "chegou_quente",
        "embalagem_boa",
        "demorou",
        "otimo_atendimento",
        "bem_servido",
        "item_errado",
    ];

    private Review()
    {
    }

    private Review(Guid id)
        : base(id)
    {
    }

    public Guid SellerId { get; private set; }

    public Guid OrderId { get; private set; }

    public Guid AuthorAccountId { get; private set; }

    /// <summary>Apenas o primeiro nome do consumidor (LGPD §6.7). Nulo se anonimizado ou sem nome.</summary>
    public string? AuthorFirstName { get; private set; }

    public ReviewTarget Target { get; private set; }

    public Guid TargetId { get; private set; }

    public int Rating { get; private set; }

    public List<string> Tags { get; private set; } = [];

    public string? Comment { get; private set; }

    public ReviewTextState TextState { get; private set; }

    public string? ModerationReason { get; private set; }

    public string? AnswerText { get; private set; }

    public Guid? AnsweredBy { get; private set; }

    public DateTimeOffset? AnsweredAt { get; private set; }

    public DateTimeOffset SubmittedAt { get; private set; }

    public DateTimeOffset? EditedAt { get; private set; }

    public static Result<Review> Submit(
        Guid sellerId,
        Guid orderId,
        Guid authorAccountId,
        string? authorFirstName,
        ReviewTarget target,
        Guid targetId,
        int rating,
        IReadOnlyList<string>? tags,
        string? comment,
        DateTimeOffset deliveredAt,
        DateTimeOffset now)
    {
        if (now > deliveredAt.AddDays(SubmitWindowDays))
        {
            return ReviewErrors.ReviewWindowClosed;
        }

        var validated = ValidateInput(target, rating, tags, comment);
        if (validated.IsFailure)
        {
            return validated.Error;
        }

        var (cleanTags, cleanComment, textState, modReason) = validated.Value;
        return new Review(Ids.New())
        {
            SellerId = sellerId,
            OrderId = orderId,
            AuthorAccountId = authorAccountId,
            AuthorFirstName = ExtractFirstName(authorFirstName),
            Target = target,
            TargetId = targetId,
            Rating = rating,
            Tags = cleanTags,
            Comment = cleanComment,
            TextState = textState,
            ModerationReason = modReason,
            SubmittedAt = now,
        };
    }

    public Result Edit(int rating, IReadOnlyList<string>? tags, string? comment, DateTimeOffset now)
    {
        if (now > SubmittedAt.AddDays(EditWindowDays))
        {
            return ReviewErrors.EditWindowClosed;
        }

        var validated = ValidateInput(Target, rating, tags, comment);
        if (validated.IsFailure)
        {
            return validated.Error;
        }

        var (cleanTags, cleanComment, textState, modReason) = validated.Value;
        Rating = rating;
        Tags = cleanTags;
        Comment = cleanComment;
        // Se um operador já removeu o texto, mantém removido salvo se novo comentário passar limpo ou entrar em moderação.
        TextState = TextState == ReviewTextState.Removed && !string.IsNullOrEmpty(cleanComment)
            ? ReviewTextState.InModeration
            : textState;
        ModerationReason = TextState == ReviewTextState.InModeration ? modReason ?? "edited_after_removal" : null;
        EditedAt = now;
        return Result.Success();
    }

    public Result Answer(Guid answeredBy, string text, DateTimeOffset now)
    {
        if (Target != ReviewTarget.Store)
        {
            return ReviewErrors.NotAllowed;
        }

        if (AnswerText is not null)
        {
            return ReviewErrors.AlreadyAnswered;
        }

        var clean = text?.Trim() ?? string.Empty;
        if (clean.Length == 0)
        {
            return ReviewErrors.AnswerRequired;
        }

        if (clean.Length > MaxAnswerLength)
        {
            return ReviewErrors.AnswerTooLong;
        }

        var (flagged, reason) = ReviewTextFilter.Inspect(clean);
        if (flagged)
        {
            TextState = ReviewTextState.InModeration;
            ModerationReason = $"answer:{reason}";
        }

        AnswerText = clean;
        AnsweredBy = answeredBy;
        AnsweredAt = now;
        return Result.Success();
    }

    public void ApproveText()
    {
        TextState = ReviewTextState.Visible;
        ModerationReason = null;
    }

    public void RemoveText(string? reason)
    {
        TextState = ReviewTextState.Removed;
        ModerationReason = string.IsNullOrWhiteSpace(reason) ? "removed_by_moderator" : reason.Trim();
    }

    public void AnonymizeAuthor() => AuthorFirstName = null;

    private static string? ExtractFirstName(string? fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName))
        {
            return null;
        }

        var first = fullName.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
        return first.Length > 60 ? first[..60] : first;
    }

    private static Result<(List<string> Tags, string? Comment, ReviewTextState TextState, string? ModerationReason)> ValidateInput(
        ReviewTarget target,
        int rating,
        IReadOnlyList<string>? tags,
        string? comment)
    {
        if (rating is < 1 or > 5)
        {
            return ReviewErrors.InvalidRating;
        }

        var cleanTags = new List<string>();
        if (tags is not null && target == ReviewTarget.Store)
        {
            foreach (var raw in tags)
            {
                var tag = raw?.Trim().ToLowerInvariant() ?? string.Empty;
                if (!AllowedTags.Contains(tag, StringComparer.Ordinal))
                {
                    return ReviewErrors.InvalidTag;
                }

                if (!cleanTags.Contains(tag, StringComparer.Ordinal))
                {
                    cleanTags.Add(tag);
                }
            }
        }

        var cleanComment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
        if (cleanComment is { Length: > MaxCommentLength })
        {
            return ReviewErrors.CommentTooLong;
        }

        var (flagged, reason) = ReviewTextFilter.Inspect(cleanComment);
        return (cleanTags, cleanComment, flagged ? ReviewTextState.InModeration : ReviewTextState.Visible, reason);
    }
}

/// <summary>Projeção da nota da loja (SPEC-REV-001 §6.1, RN-REV-05).</summary>
public sealed class StoreRating : AggregateRoot<Guid>, IOwnedBySeller
{
    private StoreRating()
    {
    }

    private StoreRating(Guid id)
        : base(id)
    {
    }

    public Guid SellerId { get; private set; }

    public decimal? Average { get; private set; }

    public int ReviewCount { get; private set; }

    public decimal WeightedSum { get; private set; }

    public int WeightTotal { get; private set; }

    public DateTimeOffset RecalculatedAt { get; private set; }

    public static StoreRating For(Guid sellerId, RatingSnapshot snapshot, DateTimeOffset now) => new(Ids.New())
    {
        SellerId = sellerId,
        Average = snapshot.Average,
        ReviewCount = snapshot.ReviewCount,
        WeightedSum = snapshot.WeightedSum,
        WeightTotal = snapshot.WeightTotal,
        RecalculatedAt = now,
    };

    public void Update(RatingSnapshot snapshot, DateTimeOffset now)
    {
        Average = snapshot.Average;
        ReviewCount = snapshot.ReviewCount;
        WeightedSum = snapshot.WeightedSum;
        WeightTotal = snapshot.WeightTotal;
        RecalculatedAt = now;
    }
}
