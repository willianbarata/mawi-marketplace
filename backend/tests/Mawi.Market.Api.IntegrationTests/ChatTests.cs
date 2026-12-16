using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Mawi.Market.Modules.Chat.Application;
using Mawi.Market.Modules.Listings.Application;
using Mawi.Market.Modules.Listings.Infrastructure.Persistence;
using Mawi.Market.Modules.Taxonomy.Application;
using Mawi.Market.Modules.Trust.Application;
using Mawi.Market.Modules.Trust.Contracts;
using Shouldly;
using SkiaSharp;

namespace Mawi.Market.Api.IntegrationTests;

/// <summary>Critérios de aceite da SPEC-CHT-001 (Etapa 20 — Módulo chat do Desapega).</summary>
[Collection(ApiCollection.Name)]
public sealed class ChatTests(ApiFactory api)
{
    private static async Task<Guid> ClassifiedsCategoryIdAsync(ApiFactory api, string name)
    {
        var nodes = (await api.CreateClient().GetFromJsonAsync<List<CategoryNodeDto>>("/api/v1/public/categories?vertical=classifieds"))!;
        return nodes.SelectMany(n => n.Children.Prepend(n)).First(n => n.Name == name).Id;
    }

    private static byte[] MakeJpegWithExif(byte r, byte g, byte b)
    {
        using var bmp = new SKBitmap(32, 32);
        using (var canvas = new SKCanvas(bmp))
        {
            canvas.Clear(new SKColor(r, g, b));
        }

        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Jpeg, 85);
        var raw = data.ToArray();
        var payload = Encoding.ASCII.GetBytes("Exif\0\0CHAT_EXIF_GPS_SECRET");
        var len = payload.Length + 2;
        using var ms = new MemoryStream();
        ms.Write(raw, 0, 2);
        ms.WriteByte(0xFF);
        ms.WriteByte(0xE1);
        ms.WriteByte((byte)((len >> 8) & 0xFF));
        ms.WriteByte((byte)(len & 0xFF));
        ms.Write(payload, 0, payload.Length);
        ms.Write(raw, 2, raw.Length - 2);
        return ms.ToArray();
    }

    private static async Task<MyListingDto> PublishListingAsync(ApiFactory api, HttpClient seller, string title, long priceCents = 50_000)
    {
        await TestCities.ExampleCityOpen(api);
        var cat = await ClassifiedsCategoryIdAsync(api, "Esportes e lazer");
        var draft = (await (await seller.PostAsJsonAsync("/api/v1/me/listings", new
        {
            categoryId = cat,
            title,
            description = "Item em excelente estado de conservação, pronto para retirada.",
            priceCents,
            condition = "like_new",
            acceptsTrade = true,
            city = "Cidade Exemplo",
            state = "SP",
            district = "Centro",
        })).Content.ReadFromJsonAsync<MyListingDto>())!;

        using var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(MakeJpegWithExif(40, 120, 200));
        content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(content, "file", "item.jpg");
        (await seller.PostAsync($"/api/v1/me/listings/{draft.Id}/photos", form)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var pub = (await (await seller.PostAsync($"/api/v1/me/listings/{draft.Id}/publish", null))
            .Content.ReadFromJsonAsync<MyListingDto>())!;
        pub.Status.ShouldBe("published");
        return pub;
    }

    private HubConnection ConnectHub(string accessToken) =>
        new HubConnectionBuilder()
            .WithUrl(new Uri(api.Server.BaseAddress, "/hubs/market"), opts =>
            {
                opts.HttpMessageHandlerFactory = _ => api.Server.CreateHandler();
                opts.AccessTokenProvider = () => Task.FromResult<string?>(accessToken);
            })
            .Build();

    [Fact]
    public async Task CA_CHT_01_Isolamento_de_participantes_na_API_e_no_SignalR()
    {
        var sellerTokens = await TestMarket.Login(api, TestMarket.NewPhone(), "consumer");
        var buyerTokens = await TestMarket.Login(api, TestMarket.NewPhone(), "consumer");
        var intruderTokens = await TestMarket.Login(api, TestMarket.NewPhone(), "consumer");

        var seller = TestMarket.As(api, sellerTokens.AccessToken);
        var buyer = TestMarket.As(api, buyerTokens.AccessToken);
        var intruder = TestMarket.As(api, intruderTokens.AccessToken);

        var listing = await PublishListingAsync(api, seller, $"Skate longboard maple {Guid.NewGuid():N}"[..36]);

        // Vendedor não abre conversa consigo mesmo
        (await seller.PostAsJsonAsync("/api/v1/me/chat/conversations", new { listingId = listing.Id }))
            .StatusCode.ShouldBe(HttpStatusCode.Conflict);

        // Comprador abre conversa
        var openResp = await buyer.PostAsJsonAsync("/api/v1/me/chat/conversations", new
        {
            listingId = listing.Id,
            initialMessage = "Olá, ainda está disponível?",
        });
        openResp.StatusCode.ShouldBe(HttpStatusCode.Created);
        var conv = (await openResp.Content.ReadFromJsonAsync<ConversationDetailDto>())!;

        // Terceiro (intruder) não consegue ler nem enviar mensagens (404)
        (await intruder.GetAsync($"/api/v1/me/chat/conversations/{conv.Id}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await intruder.PostAsJsonAsync($"/api/v1/me/chat/conversations/{conv.Id}/messages", new { kind = "text", body = "Oi" }))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // SignalR: comprador e vendedor entram no grupo chat:{id}, mas terceiro é recusado com HubException
        await using var buyerHub = ConnectHub(buyerTokens.AccessToken);
        await using var intruderHub = ConnectHub(intruderTokens.AccessToken);
        await buyerHub.StartAsync();
        await intruderHub.StartAsync();

        await buyerHub.InvokeAsync("JoinChat", conv.Id);
        await Should.ThrowAsync<HubException>(() => intruderHub.InvokeAsync("JoinChat", conv.Id));
    }

    [Fact]
    public async Task CA_CHT_02_Proposta_de_preco_e_aceite_somente_pelo_anunciante()
    {
        var seller = await TestMarket.Consumer(api);
        var buyer = await TestMarket.Consumer(api);
        var listing = await PublishListingAsync(api, seller, $"Patins inline roller {Guid.NewGuid():N}"[..36], 60_000);

        var conv = (await (await buyer.PostAsJsonAsync("/api/v1/me/chat/conversations", new { listingId = listing.Id }))
            .Content.ReadFromJsonAsync<ConversationDetailDto>())!;

        // Vendedor não pode enviar proposta (403)
        (await seller.PostAsJsonAsync($"/api/v1/me/chat/conversations/{conv.Id}/messages", new { kind = "offer", offerPriceCents = 45_000L }))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        // Comprador envia proposta de R$ 450
        var offerResp = await buyer.PostAsJsonAsync($"/api/v1/me/chat/conversations/{conv.Id}/messages", new
        {
            kind = "offer",
            offerPriceCents = 45_000L,
            body = "Retiro hoje à tarde!",
        });
        offerResp.StatusCode.ShouldBe(HttpStatusCode.Created);
        var offer = (await offerResp.Content.ReadFromJsonAsync<ChatMessageDto>())!;
        offer.OfferStatus.ShouldBe("pending");

        // Comprador não pode aceitar a própria proposta (403)
        (await buyer.PostAsJsonAsync($"/api/v1/me/chat/conversations/{conv.Id}/offers/{offer.Id}/respond", new { accept = true }))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        // Vendedor aceita -> status accepted + mensagem de sistema
        var accepted = (await (await seller.PostAsJsonAsync($"/api/v1/me/chat/conversations/{conv.Id}/offers/{offer.Id}/respond", new { accept = true }))
            .Content.ReadFromJsonAsync<ChatMessageDto>())!;
        accepted.OfferStatus.ShouldBe("accepted");

        var detail = (await buyer.GetFromJsonAsync<ConversationDetailDto>($"/api/v1/me/chat/conversations/{conv.Id}"))!;
        detail.Messages.Any(m => m.Kind == "system" && (m.Body ?? string.Empty).Contains("aceita")).ShouldBeTrue();
    }

    [Fact]
    public async Task CA_CHT_03_Alertas_de_seguranca_no_chat_sem_bloquear_e_sinal_de_risco()
    {
        var sellerTokens = await TestMarket.Login(api, TestMarket.NewPhone(), "consumer");
        var buyerTokens = await TestMarket.Login(api, TestMarket.NewPhone(), "consumer");
        var seller = TestMarket.As(api, sellerTokens.AccessToken);
        var buyer = TestMarket.As(api, buyerTokens.AccessToken);

        var listing = await PublishListingAsync(api, seller, $"Barraca camping 4 pessoas {Guid.NewGuid():N}"[..36]);
        var conv = (await (await buyer.PostAsJsonAsync("/api/v1/me/chat/conversations", new { listingId = listing.Id }))
            .Content.ReadFromJsonAsync<ConversationDetailDto>())!;

        var msgResp = await buyer.PostAsJsonAsync($"/api/v1/me/chat/conversations/{conv.Id}/messages", new
        {
            kind = "text",
            body = "Me paga por fora no Pix pelo whats (11) 98888-7777",
        });
        msgResp.StatusCode.ShouldBe(HttpStatusCode.Created);
        var msg = (await msgResp.Content.ReadFromJsonAsync<ChatMessageDto>())!;
        msg.SafetyAlerts.Select(a => a.Code).ShouldContain("off_platform_payment");
        msg.SafetyAlerts.Select(a => a.Code).ShouldContain("external_contact");

        var mod = TestMarket.WithPermissions(api, TrustPermissions.Moderate);
        var signals = (await mod.GetFromJsonAsync<List<RiskSignalDto>>($"/api/v1/admin/trust/risk-signals?accountId={buyerTokens.AccountId}"))!;
        signals.Any(s => s.Kind == "chat_safety_alert" && s.DetailsJson.Contains("off_platform_payment")).ShouldBeTrue();
    }

    [Fact]
    public async Task CA_CHT_04_Apagar_conversa_some_so_para_quem_apagou_RN_CLS_08()
    {
        var seller = await TestMarket.Consumer(api);
        var buyer = await TestMarket.Consumer(api);
        var listing = await PublishListingAsync(api, seller, $"Raquete tênis grafite {Guid.NewGuid():N}"[..36]);

        var conv = (await (await buyer.PostAsJsonAsync("/api/v1/me/chat/conversations", new { listingId = listing.Id, initialMessage = "Bom dia!" }))
            .Content.ReadFromJsonAsync<ConversationDetailDto>())!;

        (await buyer.DeleteAsync($"/api/v1/me/chat/conversations/{conv.Id}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var buyerList = (await buyer.GetFromJsonAsync<List<ConversationSummaryDto>>("/api/v1/me/chat/conversations"))!;
        buyerList.Any(c => c.Id == conv.Id).ShouldBeFalse();

        var sellerList = (await seller.GetFromJsonAsync<List<ConversationSummaryDto>>("/api/v1/me/chat/conversations"))!;
        sellerList.Any(c => c.Id == conv.Id).ShouldBeTrue();
    }

    [Fact]
    public async Task CA_CHT_05_Bloqueio_e_vendido_para_este_comprador()
    {
        var seller = await TestMarket.Consumer(api);
        var buyerTokens = await TestMarket.Login(api, TestMarket.NewPhone(), "consumer");
        var buyer = TestMarket.As(api, buyerTokens.AccessToken);
        var listing = await PublishListingAsync(api, seller, $"Prancha bodyboard profissional {Guid.NewGuid():N}"[..36]);

        var conv = (await (await buyer.PostAsJsonAsync("/api/v1/me/chat/conversations", new { listingId = listing.Id, initialMessage = "Quero ficar com ela" }))
            .Content.ReadFromJsonAsync<ConversationDetailDto>())!;

        // Vendedor marca vendido para o comprador da conversa
        (await seller.PostAsync($"/api/v1/me/chat/conversations/{conv.Id}/mark-sold", null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await api.CreateClient().GetAsync($"/api/v1/public/listings/{listing.Slug}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        await using (var scope = api.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ListingsDbContext>();
            var entity = await db.Listings.AsNoTracking().SingleAsync(l => l.Id == listing.Id);
            entity.SoldToAccountId.ShouldBe(buyerTokens.AccountId);
        }

        // Bloquear impede novas mensagens
        (await buyer.PostAsync($"/api/v1/me/chat/conversations/{conv.Id}/block", null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var blockedSend = await seller.PostAsJsonAsync($"/api/v1/me/chat/conversations/{conv.Id}/messages", new { kind = "text", body = "Teste" });
        blockedSend.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await TestMarket.CodeOf(blockedSend)).ShouldBe("chat.conversation_blocked");
    }

    [Fact]
    public async Task CA_CHT_06_Foto_no_chat_remove_EXIF_e_respeita_isolamento()
    {
        var seller = await TestMarket.Consumer(api);
        var buyer = await TestMarket.Consumer(api);
        var intruder = await TestMarket.Consumer(api);
        var listing = await PublishListingAsync(api, seller, $"Capacete ciclismo M {Guid.NewGuid():N}"[..36]);

        var conv = (await (await buyer.PostAsJsonAsync("/api/v1/me/chat/conversations", new { listingId = listing.Id }))
            .Content.ReadFromJsonAsync<ConversationDetailDto>())!;

        using var form = new MultipartFormDataContent();
        var photoContent = new ByteArrayContent(MakeJpegWithExif(190, 40, 40));
        photoContent.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(photoContent, "file", "detalhe.jpg");

        var uploadResp = await buyer.PostAsync($"/api/v1/me/chat/conversations/{conv.Id}/photos", form);
        uploadResp.StatusCode.ShouldBe(HttpStatusCode.Created);
        var photoMsg = (await uploadResp.Content.ReadFromJsonAsync<ChatMessageDto>())!;
        photoMsg.PhotoUrl.ShouldNotBeNullOrEmpty();

        // Participante baixa a foto e confirma remoção de EXIF
        var bytes = await seller.GetByteArrayAsync(photoMsg.PhotoUrl!);
        Encoding.ASCII.GetString(bytes).ShouldNotContain("CHAT_EXIF_GPS_SECRET");

        // Terceiro não acessa a foto privada (404)
        (await intruder.GetAsync(photoMsg.PhotoUrl!)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
