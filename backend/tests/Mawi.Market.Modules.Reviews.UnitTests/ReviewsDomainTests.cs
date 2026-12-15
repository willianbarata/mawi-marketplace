using Mawi.Market.Modules.Reviews.Domain;
using Shouldly;

namespace Mawi.Market.Modules.Reviews.UnitTests;

public sealed class ReviewsDomainTests
{
    [Fact]
    public void RN_REV_05_Media_ponderada_por_recencia()
    {
        var now = new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);

        // 4 avaliações recentes → ainda é "Nova" (sem média pública).
        var four = RatingCalculator.Compute(
        [
            new(5, now.AddDays(-1)),
            new(4, now.AddDays(-2)),
            new(5, now.AddDays(-5)),
            new(4, now.AddDays(-10)),
        ], now);
        four.IsNew.ShouldBeTrue();
        four.Average.ShouldBeNull();
        four.ReviewCount.ShouldBe(4);

        // 5 avaliações dentro de 180 dias: 3 recentes (peso 2) com nota 5 e 2 antigas (peso 1) com nota 2,
        // mais 1 avaliação de 200 dias atrás (fora da janela, ignorada).
        // Soma ponderada = 3*(5*2) + 2*(2*1) = 34; peso total = 6 + 2 = 8; média = 34 / 8 = 4.25 -> 4.3 (AwayFromZero).
        var five = RatingCalculator.Compute(
        [
            new(5, now.AddDays(-1)),
            new(5, now.AddDays(-15)),
            new(5, now.AddDays(-29)),
            new(2, now.AddDays(-60)),
            new(2, now.AddDays(-120)),
            new(1, now.AddDays(-200)),
        ], now);
        five.IsNew.ShouldBeFalse();
        five.ReviewCount.ShouldBe(5);
        five.Average.ShouldBe(4.3m);
    }

    [Theory]
    [InlineData("Ligue para (11) 99999-8888", true, "phone")]
    [InlineData("Meu zap 14988887777", true, "phone")]
    [InlineData("Escreva para teste@exemplo.com.br", true, "email")]
    [InlineData("Meu CPF 123.456.789-01", true, "cpf")]
    [InlineData("Serviço muito idiota!", true, "profanity")]
    [InlineData("Chegou quentinha e bem embalada, recomendo!", false, null)]
    [InlineData("", false, null)]
    public void RN_REV_06_Filtro_de_texto_detecta_dado_pessoal_e_ofensa(string text, bool expectedFlagged, string? expectedReason)
    {
        var (flagged, reason) = ReviewTextFilter.Inspect(text);
        flagged.ShouldBe(expectedFlagged);
        reason.ShouldBe(expectedReason);
    }
}
