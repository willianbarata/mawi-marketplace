using System.Text;
using Mawi.Market.Modules.Finance.Domain;
using Shouldly;

namespace Mawi.Market.Modules.Finance.UnitTests;

public sealed class FinanceDomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public void RN_FIN_01_Ajuste_acima_do_limite_exige_segundo_operador()
    {
        var sellerId = Guid.CreateVersion7();
        var opA = Guid.CreateVersion7();
        var opB = Guid.CreateVersion7();

        // Até o limite (R$ 50,00 = 5000 centavos): aprova automaticamente.
        var auto = ManualAdjustment.Request(sellerId, AdjustmentKind.Credit, false, 5_000, "Estorno de taxa promocional", "2026-12", opA, 5_000, Now);
        auto.IsSuccess.ShouldBeTrue();
        auto.Value.Status.ShouldBe(AdjustmentStatus.Approved);
        auto.Value.RequiresSecondApproval.ShouldBeFalse();

        // Acima do limite: fica pendente e recusa autoaprovação pelo mesmo operador.
        var pending = ManualAdjustment.Request(sellerId, AdjustmentKind.Credit, true, 12_000, "Crédito comercial acordado", "2026-12", opA, 5_000, Now);
        pending.IsSuccess.ShouldBeTrue();
        pending.Value.Status.ShouldBe(AdjustmentStatus.PendingApproval);
        pending.Value.RequiresSecondApproval.ShouldBeTrue();

        var selfApprove = pending.Value.Review(opA, approve: true, "Ok", Now.AddMinutes(5));
        selfApprove.IsFailure.ShouldBeTrue();
        selfApprove.Error.Code.ShouldBe(FinanceErrors.SelfApprovalForbidden.Code);

        // Segundo operador aprova normalmente.
        var secondApprove = pending.Value.Review(opB, approve: true, "Conferido", Now.AddMinutes(10));
        secondApprove.IsSuccess.ShouldBeTrue();
        pending.Value.Status.ShouldBe(AdjustmentStatus.Approved);
        pending.Value.ReviewedBy.ShouldBe(opB);

        // Segunda revisão bloqueada.
        var again = pending.Value.Review(opB, approve: false, null, Now.AddMinutes(15));
        again.IsFailure.ShouldBeTrue();
        again.Error.Code.ShouldBe(FinanceErrors.AlreadyReviewed.Code);
    }

    [Fact]
    public void RN_FIN_04_Resumo_do_extrato_e_RN_FIN_08_Csv_sanitizado()
    {
        var sellerId = Guid.CreateVersion7();
        var order1 = Guid.CreateVersion7();
        var order2 = Guid.CreateVersion7();

        var pay = LedgerEntry.ForPayment(sellerId, Guid.CreateVersion7(), order1, 101, "pix", 10_000, 1_000, 0, 9_000, Now);
        var refund = LedgerEntry.ForRefund(sellerId, Guid.CreateVersion7(), order1, 3_000, 2_700, 300, "=CMD|' /C calc'!A0", Now.AddMinutes(10));
        var debit = LedgerEntry.ForOnDeliveryDebit(sellerId, Guid.CreateVersion7(), order2, 102, 8_000, 800, Now.AddMinutes(20));

        var summary = StatementSummary.Compute([pay, refund, debit], openDebitCents: 800);
        summary.GrossCents.ShouldBe(18_000);
        summary.RefundedGrossCents.ShouldBe(3_000);
        summary.CommissionCents.ShouldBe(1_500);
        summary.OnlineNetCents.ShouldBe(6_300);
        summary.OnDeliveryCommissionCents.ShouldBe(800);
        summary.NetCents.ShouldBe(5_500);
        summary.OpenDebitCents.ShouldBe(800);
        summary.CommissionNetForInvoiceCents.ShouldBe(1_500);

        var csvBytes = FinanceCsvExporter.Build("2026-12", [pay, refund, debit], summary);
        // UTF-8 BOM presente
        csvBytes[0].ShouldBe((byte)0xEF);
        csvBytes[1].ShouldBe((byte)0xBB);
        csvBytes[2].ShouldBe((byte)0xBF);

        var text = Encoding.UTF8.GetString(csvBytes, 3, csvBytes.Length - 3);
        text.ShouldContain("TOTAL 2026-12");
        text.ShouldContain("5500");
        // Neutralização contra CSV injection
        FinanceCsvExporter.SanitizeCell("=SUM(A1:A2)").ShouldBe("'=SUM(A1:A2)");
        FinanceCsvExporter.SanitizeCell("+123").ShouldBe("'+123");
        FinanceCsvExporter.SanitizeCell("-123").ShouldBe("'-123");
        FinanceCsvExporter.SanitizeCell("@cmd").ShouldBe("'@cmd");
    }

    [Fact]
    public void FinancePeriod_interpreta_competencia_no_fuso_de_Brasilia()
    {
        // 2026-12-01 01:30 UTC == 2026-11-30 22:30 BRT → competência 2026-11
        FinancePeriod.FromTimestamp(new DateTimeOffset(2026, 12, 1, 1, 30, 0, TimeSpan.Zero)).ShouldBe("2026-11");
        // 2026-12-01 03:00 UTC == 2026-12-01 00:00 BRT → competência 2026-12
        FinancePeriod.FromTimestamp(new DateTimeOffset(2026, 12, 1, 3, 0, 0, TimeSpan.Zero)).ShouldBe("2026-12");

        var range = FinancePeriod.ParseRange("2026-12", Now);
        range.IsSuccess.ShouldBeTrue();
        range.Value.Normalized.ShouldBe("2026-12");
        range.Value.FromUtc.ShouldBe(new DateTimeOffset(2026, 12, 1, 3, 0, 0, TimeSpan.Zero));
        range.Value.ToUtc.ShouldBe(new DateTimeOffset(2027, 1, 1, 3, 0, 0, TimeSpan.Zero));

        FinancePeriod.ParseRange("2026-13", Now).IsFailure.ShouldBeTrue();
        FinancePeriod.ParseRange("invalido", Now).IsFailure.ShouldBeTrue();
    }
}
