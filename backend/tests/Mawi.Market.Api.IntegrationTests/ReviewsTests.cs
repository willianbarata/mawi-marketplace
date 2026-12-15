using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Mawi.Market.Infrastructure.Outbox;
using Mawi.Market.Modules.Delivery.Application;
using Mawi.Market.Modules.Identity.Infrastructure.Persistence;
using Mawi.Market.Modules.Ordering.Application;
using Mawi.Market.Modules.Reviews.Application;
using Mawi.Market.Modules.Reviews.Contracts;
using Mawi.Market.SharedKernel.Time;
using Shouldly;

namespace Mawi.Market.Api.IntegrationTests;

/// <summary>SPEC-REV-001: avaliações de loja e entregador, janela de edição, resposta única, moderação e isolamento.</summary>
[Collection(ApiCollection.Name)]
public sealed class ReviewsTests(ApiFactory api)
{
    private sealed record DeliveredOrder(PizzaShop Shop, HttpClient Consumer, Guid OrderId, HttpClient Courier, Guid CourierId);

    private async Task<DeliveredOrder> DeliverAsync(PizzaShop? existing = null, string? customerName = "Ana Silva")
    {
        var shop = existing ?? await OrderingTests.Shop(api);
        var consumer = await TestMarket.Consumer(api);
        if (customerName is not null)
        {
            (await consumer.PatchAsJsonAsync("/api/v1/me", new { name = customerName })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        (await OrderingTests.Put(consumer, shop.Calabresa)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await OrderingTests.Put(consumer, shop.Marguerita)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var order = await OrderingTests.Place(consumer, await TestMarket.Address(consumer), "cash_on_delivery");

        (await shop.Store.Owner.PostAsJsonAsync($"/api/v1/seller/orders/{order.Id}/accept", new { })).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await shop.Store.Owner.PostAsync($"/api/v1/seller/orders/{order.Id}/ready", null)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var (courier, courierId) = await TestMarket.Member(api, shop.Store, "courier", "courier");

        var assign = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/seller/orders/{order.Id}/courier") { Content = JsonContent.Create(new { courierAccountId = courierId }) };
        assign.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var delivery = (await (await shop.Store.Owner.SendAsync(assign)).Content.ReadFromJsonAsync<SellerDeliveryDto>())!;

        var start = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/courier/deliveries/{delivery.Id}/start") { Content = JsonContent.Create(new { }) };
        start.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        (await courier.SendAsync(start)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var code = (await consumer.GetFromJsonAsync<OrderDto>($"/api/v1/me/orders/{order.Id}"))!.DeliveryCode!;
        var confirm = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/courier/deliveries/{delivery.Id}/confirm") { Content = JsonContent.Create(new { code }) };
        confirm.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        (await courier.SendAsync(confirm)).StatusCode.ShouldBe(HttpStatusCode.OK);

        return new DeliveredOrder(shop, consumer, order.Id, courier, courierId);
    }

    [Fact]
    public async Task CA_REV_01_Pedido_entregue_salva_avaliacao_e_atualiza_nota_da_loja()
    {
        var delivered = await DeliverAsync();
        var resp = await delivered.Consumer.PutAsJsonAsync($"/api/v1/me/orders/{delivered.OrderId}/reviews/store", new
        {
            rating = 4,
            tags = new[] { ReviewTags.Hot, ReviewTags.GoodPackaging },
            comment = "Chegou quentinha!",
        });
        resp.StatusCode.ShouldBe(HttpStatusCode.OK, await resp.Content.ReadAsStringAsync());
        var dto = (await resp.Content.ReadFromJsonAsync<ReviewDto>())!;
        dto.Rating.ShouldBe(4);
        dto.Target.ShouldBe("store");
        dto.TextState.ShouldBe("visible");
        dto.Tags.ShouldContain(ReviewTags.Hot);
        dto.CanEdit.ShouldBeTrue();

        var publicPage = (await api.CreateClient().GetFromJsonAsync<PublicStoreReviewsDto>($"/api/v1/public/sellers/{delivered.Shop.Store.Slug}/reviews"))!;
        publicPage.Summary.ReviewCount.ShouldBe(1);
        publicPage.Items.ShouldHaveSingleItem();
        // LGPD §6.7: página pública exibe só o primeiro nome.
        publicPage.Items[0].AuthorFirstName.ShouldBe("Ana");
        publicPage.Items[0].Comment.ShouldBe("Chegou quentinha!");
    }

    [Fact]
    public async Task CA_REV_02_Pedido_nao_entregue_cancelado_ou_de_outra_pessoa_retorna_not_allowed()
    {
        var shop = await OrderingTests.Shop(api);
        var (consumer, order, _) = await OrderingTests.Order100(api, shop, "cash_on_delivery");

        // Pedido ainda aguardando aceite → reviews.not_allowed.
        var notDelivered = await consumer.PutAsJsonAsync($"/api/v1/me/orders/{order.Id}/reviews/store", new { rating = 5 });
        notDelivered.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await TestMarket.CodeOf(notDelivered)).ShouldBe("reviews.not_allowed");

        // Pedido cancelado → reviews.not_allowed (RN-REV-08).
        (await consumer.PostAsJsonAsync($"/api/v1/me/orders/{order.Id}/cancel", new { reason = "Desisti" })).StatusCode.ShouldBe(HttpStatusCode.OK);
        var cancelled = await consumer.PutAsJsonAsync($"/api/v1/me/orders/{order.Id}/reviews/store", new { rating = 1 });
        cancelled.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await TestMarket.CodeOf(cancelled)).ShouldBe("reviews.not_allowed");

        // Pedido entregue de outra pessoa → reviews.not_allowed.
        var delivered = await DeliverAsync(shop);
        var other = await TestMarket.Consumer(api);
        var intruder = await other.PutAsJsonAsync($"/api/v1/me/orders/{delivered.OrderId}/reviews/store", new { rating = 2 });
        intruder.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await TestMarket.CodeOf(intruder)).ShouldBe("reviews.not_allowed");
    }

    [Fact]
    public async Task CA_REV_03_e_CA_REV_04_Editar_dentro_de_7_dias_substitui_e_apos_8_dias_recusa()
    {
        var delivered = await DeliverAsync();
        (await delivered.Consumer.PutAsJsonAsync($"/api/v1/me/orders/{delivered.OrderId}/reviews/store", new { rating = 3, comment = "Ok" }))
            .StatusCode.ShouldBe(HttpStatusCode.OK);

        // CA-REV-04: segunda avaliação dentro de 7 dias substitui a primeira (não cria outra).
        var second = await delivered.Consumer.PutAsJsonAsync($"/api/v1/me/orders/{delivered.OrderId}/reviews/store", new { rating = 5, comment = "Excelente na verdade" });
        second.StatusCode.ShouldBe(HttpStatusCode.OK);
        var edited = (await second.Content.ReadFromJsonAsync<ReviewDto>())!;
        edited.Rating.ShouldBe(5);
        edited.EditedAt.ShouldNotBeNull();

        var mine = (await delivered.Consumer.GetFromJsonAsync<List<ReviewDto>>($"/api/v1/me/orders/{delivered.OrderId}/reviews"))!;
        mine.ShouldHaveSingleItem();
        mine[0].Rating.ShouldBe(5);

        // CA-REV-03: 8 dias depois → reviews.edit_window_closed.
        var future = DateTimeOffset.UtcNow.AddDays(8);
        await using var futureHost = api.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<IClock>(new FixedClock(future))));
        var futureClient = futureHost.CreateClient();
        futureClient.DefaultRequestHeaders.Authorization = delivered.Consumer.DefaultRequestHeaders.Authorization;
        var lateEdit = await futureClient.PutAsJsonAsync($"/api/v1/me/orders/{delivered.OrderId}/reviews/store", new { rating = 1 });
        lateEdit.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await TestMarket.CodeOf(lateEdit)).ShouldBe("reviews.edit_window_closed");
    }

    [Fact]
    public async Task CA_REV_05_Resposta_unica_da_loja_so_para_dono_ou_gerente()
    {
        var delivered = await DeliverAsync();
        var created = (await (await delivered.Consumer.PutAsJsonAsync($"/api/v1/me/orders/{delivered.OrderId}/reviews/store", new { rating = 5, comment = "Muito bom" }))
            .Content.ReadFromJsonAsync<ReviewDto>())!;

        // Atendente não pode responder (403).
        var (attendant, _) = await TestMarket.Member(api, delivered.Shop.Store, "attendant");
        var byAttendant = await attendant.PostAsJsonAsync($"/api/v1/seller/reviews/{created.Id}/answer", new { text = "Obrigado!" });
        byAttendant.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await TestMarket.CodeOf(byAttendant)).ShouldBe("reviews.role_forbidden");

        // Gerente responde uma vez → 200.
        var (manager, _) = await TestMarket.Member(api, delivered.Shop.Store, "manager");
        var first = await manager.PostAsJsonAsync($"/api/v1/seller/reviews/{created.Id}/answer", new { text = "Obrigado pela preferência!" });
        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        var answered = (await first.Content.ReadFromJsonAsync<SellerReviewDto>())!;
        answered.AnswerText.ShouldBe("Obrigado pela preferência!");
        answered.CanAnswer.ShouldBeFalse();

        // Segunda resposta → reviews.already_answered.
        var second = await manager.PostAsJsonAsync($"/api/v1/seller/reviews/{created.Id}/answer", new { text = "Outra resposta" });
        second.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await TestMarket.CodeOf(second)).ShouldBe("reviews.already_answered");
    }

    [Fact]
    public async Task CA_REV_06_Comentario_com_telefone_vai_para_moderacao_e_so_aparece_apos_aprovar()
    {
        var delivered = await DeliverAsync();
        var resp = await delivered.Consumer.PutAsJsonAsync($"/api/v1/me/orders/{delivered.OrderId}/reviews/store", new
        {
            rating = 5,
            comment = "Ótima pizza, me chama no (11) 98765-4321",
        });
        resp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var created = (await resp.Content.ReadFromJsonAsync<ReviewDto>())!;
        created.TextState.ShouldBe("in_moderation");

        // Nota já conta, mas texto fica oculto na página pública até aprovação.
        var before = (await api.CreateClient().GetFromJsonAsync<PublicStoreReviewsDto>($"/api/v1/public/sellers/{delivered.Shop.Store.Slug}/reviews"))!;
        before.Summary.ReviewCount.ShouldBe(1);
        before.Items[0].Comment.ShouldBeNull();

        // Aparece na fila de moderação do backoffice.
        var moderator = TestMarket.WithPermissions(api, ReviewsPermissions.Moderate);
        var queue = (await moderator.GetFromJsonAsync<List<ModerationReviewDto>>("/api/v1/admin/reviews/moderation"))!;
        queue.ShouldContain(q => q.Id == created.Id && q.ModerationReason == "phone");

        // Operador aprova → texto passa a aparecer na página pública.
        var approved = await moderator.PostAsync($"/api/v1/admin/reviews/{created.Id}/approve", null);
        approved.StatusCode.ShouldBe(HttpStatusCode.OK);

        var after = (await api.CreateClient().GetFromJsonAsync<PublicStoreReviewsDto>($"/api/v1/public/sellers/{delivered.Shop.Store.Slug}/reviews"))!;
        after.Items[0].Comment.ShouldBe("Ótima pizza, me chama no (11) 98765-4321");
    }

    [Fact]
    public async Task CA_REV_07_Menos_de_5_avaliacoes_mostra_Nova_e_com_5_mostra_media()
    {
        var shop = await OrderingTests.Shop(api);
        var ratings = new[] { 5, 4, 5, 4 };
        foreach (var r in ratings)
        {
            var d = await DeliverAsync(shop);
            (await d.Consumer.PutAsJsonAsync($"/api/v1/me/orders/{d.OrderId}/reviews/store", new { rating = r })).StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        var withFour = (await api.CreateClient().GetFromJsonAsync<PublicStoreReviewsDto>($"/api/v1/public/sellers/{shop.Store.Slug}/reviews"))!;
        withFour.Summary.IsNew.ShouldBeTrue();
        withFour.Summary.Average.ShouldBeNull();
        withFour.Summary.ReviewCount.ShouldBe(4);

        var fifth = await DeliverAsync(shop);
        (await fifth.Consumer.PutAsJsonAsync($"/api/v1/me/orders/{fifth.OrderId}/reviews/store", new { rating = 5 })).StatusCode.ShouldBe(HttpStatusCode.OK);

        var withFive = (await api.CreateClient().GetFromJsonAsync<PublicStoreReviewsDto>($"/api/v1/public/sellers/{shop.Store.Slug}/reviews"))!;
        withFive.Summary.IsNew.ShouldBeFalse();
        withFive.Summary.ReviewCount.ShouldBe(5);
        withFive.Summary.Average.ShouldBe(4.6m);
    }

    [Fact]
    public async Task CA_REV_08_Avaliacao_de_entregador_isolada_e_sem_nome_do_consumidor()
    {
        var deliveredA = await DeliverAsync(customerName: "Carlos Sigiloso");
        var shopB = await OrderingTests.Shop(api);

        (await deliveredA.Consumer.PutAsJsonAsync($"/api/v1/me/orders/{deliveredA.OrderId}/reviews/courier", new
        {
            rating = 5,
            comment = "Muito educado!",
        })).StatusCode.ShouldBe(HttpStatusCode.OK);

        // Loja A vê a avaliação do entregador SEM o nome do consumidor (RN-REV-07).
        var sellerA = (await deliveredA.Shop.Store.Owner.GetFromJsonAsync<SellerReviewsPageDto>("/api/v1/seller/reviews?target=courier"))!;
        sellerA.Items.ShouldHaveSingleItem();
        sellerA.Items[0].AuthorFirstName.ShouldBeNull();
        sellerA.Items[0].Rating.ShouldBe(5);
        sellerA.Couriers.ShouldContain(c => c.CourierAccountId == deliveredA.CourierId && c.Average == 5.0m);

        // Entregador vê a própria média sem nome do consumidor.
        var mine = (await deliveredA.Courier.GetFromJsonAsync<CourierMyReviewsDto>("/api/v1/courier/reviews"))!;
        mine.ReviewCount.ShouldBe(1);
        mine.Average.ShouldBe(5.0m);

        // Loja B não vê avaliações da loja A.
        var sellerB = (await shopB.Store.Owner.GetFromJsonAsync<SellerReviewsPageDto>("/api/v1/seller/reviews?target=courier"))!;
        sellerB.Items.ShouldBeEmpty();
        sellerB.Couriers.ShouldBeEmpty();

        // LGPD: exclusão da conta anonimiza o autor e mantém a nota.
        (await deliveredA.Consumer.PutAsJsonAsync($"/api/v1/me/orders/{deliveredA.OrderId}/reviews/store", new { rating = 5, comment = "Top" })).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await deliveredA.Consumer.PostAsync("/api/v1/me/deletion", null)).StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var scopes = api.Services.GetRequiredService<IServiceScopeFactory>();
        while (await OutboxProcessor<IdentityDbContext>.ProcessBatchAsync(scopes, NullLogger.Instance, CancellationToken.None) > 0)
        {
        }

        var publicAfterDelete = (await api.CreateClient().GetFromJsonAsync<PublicStoreReviewsDto>($"/api/v1/public/sellers/{deliveredA.Shop.Store.Slug}/reviews"))!;
        publicAfterDelete.Summary.ReviewCount.ShouldBe(1);
        publicAfterDelete.Items[0].AuthorFirstName.ShouldBeNull();
    }
}
