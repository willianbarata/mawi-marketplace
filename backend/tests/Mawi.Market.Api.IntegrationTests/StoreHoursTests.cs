using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Mawi.Market.Modules.Catalog.Application;
using Mawi.Market.Modules.Sellers.Application;
using Mawi.Market.SharedKernel.Time;
using Shouldly;

namespace Mawi.Market.Api.IntegrationTests;

/// <summary>SPEC-SEL-002 — horário, abrir/fechar e pausa da loja.</summary>
[Collection(ApiCollection.Name)]
public sealed class StoreHoursTests(ApiFactory api)
{
    private static readonly object MondayLunchAndDinner = new
    {
        hours = new
        {
            week = new[] { new { day = 1, shifts = new[] { new { opens = "11:00", closes = "15:00" }, new { opens = "18:00", closes = "23:00" } } } },
            exceptions = Array.Empty<object>(),
        },
    };

    [Fact]
    public async Task CA_SEL2_01_Fora_do_horario_o_cardapio_mostra_fechada_e_itens_indisponiveis()
    {
        var store = await TestMarket.ApprovedStore(api, withDeliveryArea: false);
        var item = await TestMarket.Item(store.Owner, await TestMarket.Section(store.Owner, "Pratos"), await TestMarket.CategoryId(api, "Brasileira"), "PF", 2500);
        (await store.Owner.PutAsJsonAsync("/api/v1/seller/opening-hours", MondayLunchAndDinner)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        async Task<PublicMenuDto> MenuAt(int hourLocal)
        {
            var utc = new DateTimeOffset(2026, 12, 14, hourLocal, 0, 0, TimeSpan.FromHours(-3)); // segunda-feira
            await using var host = api.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<IClock>(new FixedClock(utc))));
            return (await host.CreateClient().GetFromJsonAsync<PublicMenuDto>($"/api/v1/public/sellers/{store.Slug}/menu"))!;
        }

        var afternoon = await MenuAt(16);
        afternoon.Status.State.ShouldBe("closed");
        afternoon.Status.Until.ShouldBe(new DateTimeOffset(2026, 12, 14, 18, 0, 0, TimeSpan.FromHours(-3)));
        afternoon.Sections.SelectMany(s => s.Items).Single(i => i.Id == item).Available.ShouldBeFalse();

        var lunch = await MenuAt(12);
        lunch.Status.State.ShouldBe("open");
        lunch.Sections.SelectMany(s => s.Items).Single(i => i.Id == item).Available.ShouldBeTrue();
    }

    [Fact]
    public async Task CA_SEL2_02_Atendente_pausa_por_30_min_e_a_loja_fica_pausada()
    {
        var store = await TestMarket.ApprovedStore(api, withDeliveryArea: false);
        var (attendant, _) = await TestMarket.Member(api, store, "attendant");

        var paused = await attendant.PostAsJsonAsync("/api/v1/seller/pause", new { minutes = 30, reason = "Cozinha lotada" });
        paused.StatusCode.ShouldBe(HttpStatusCode.OK);
        var status = (await paused.Content.ReadFromJsonAsync<StoreStatusDto>())!;
        status.State.ShouldBe("paused");
        status.Until!.Value.ShouldBeGreaterThan(DateTimeOffset.UtcNow.AddMinutes(29));

        (await api.CreateClient().GetFromJsonAsync<PublicSellerDto>($"/api/v1/public/sellers/{store.Slug}"))!.Status.State.ShouldBe("paused");
        (await TestMarket.CodeOf(await attendant.PostAsJsonAsync("/api/v1/seller/pause", new { minutes = 45 }))).ShouldBe("sellers.pause_invalid");

        (await (await attendant.PostAsync("/api/v1/seller/resume", null)).Content.ReadFromJsonAsync<StoreStatusDto>())!.State.ShouldBe("open");
    }

    [Fact]
    public async Task CA_SEL2_03_Fechar_agora_vale_ate_reabrir()
    {
        var store = await TestMarket.ApprovedStore(api, withDeliveryArea: false);

        (await (await store.Owner.PostAsync("/api/v1/seller/close-now", null)).Content.ReadFromJsonAsync<StoreStatusDto>())!.State.ShouldBe("closed_manually");
        (await store.Owner.GetFromJsonAsync<StoreHoursDto>("/api/v1/seller/opening-hours"))!.Status.State.ShouldBe("closed_manually");
        (await api.CreateClient().GetFromJsonAsync<PublicMenuDto>($"/api/v1/public/sellers/{store.Slug}/menu"))!.Status.State.ShouldBe("closed_manually");

        (await (await store.Owner.PostAsync("/api/v1/seller/reopen", null)).Content.ReadFromJsonAsync<StoreStatusDto>())!.State.ShouldBe("open");
    }

    [Fact]
    public async Task CA_SEL2_05_Atendente_nao_altera_o_horario()
    {
        var store = await TestMarket.ApprovedStore(api, withDeliveryArea: false);
        var (attendant, _) = await TestMarket.Member(api, store, "attendant");

        var response = await attendant.PutAsJsonAsync("/api/v1/seller/opening-hours", MondayLunchAndDinner);
        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await TestMarket.CodeOf(response)).ShouldBe("sellers.role_forbidden");

        (await attendant.GetFromJsonAsync<StoreHoursDto>("/api/v1/seller/opening-hours"))!.Hours.ShouldBeNull();
        (await store.Owner.PutAsJsonAsync("/api/v1/seller/opening-hours", MondayLunchAndDinner)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var saved = (await attendant.GetFromJsonAsync<StoreHoursDto>("/api/v1/seller/opening-hours"))!;
        saved.Hours!.Week.Single().Shifts.Select(s => s.Opens).ShouldBe(["11:00", "18:00"]);
    }
}
