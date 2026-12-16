using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Mawi.Market.Application.Pagination;
using Mawi.Market.Infrastructure.Outbox;
using Mawi.Market.Modules.Identity.Infrastructure.Persistence;
using Mawi.Market.Modules.Listings.Application;
using Mawi.Market.Modules.Listings.Contracts;
using Mawi.Market.Modules.Listings.Domain;
using Mawi.Market.Modules.Listings.Infrastructure.Persistence;
using Mawi.Market.Modules.Taxonomy.Application;
using Mawi.Market.Modules.Taxonomy.Infrastructure.Persistence;
using Mawi.Market.Web.Auth;
using Shouldly;
using SkiaSharp;

namespace Mawi.Market.Api.IntegrationTests;

/// <summary>Critérios de aceite da SPEC-CLS-001 (F4-BE-01 — Desapega: ciclo do anúncio).</summary>
[Collection(ApiCollection.Name)]
public sealed class ListingsTests(ApiFactory api)
{
    private static async Task<List<CategoryNodeDto>> ClassifiedsCategoriesAsync(ApiFactory api) =>
        (await api.CreateClient().GetFromJsonAsync<List<CategoryNodeDto>>("/api/v1/public/categories?vertical=classifieds"))!;

    private static async Task<Guid> CategoryIdAsync(ApiFactory api, string name)
    {
        var nodes = await ClassifiedsCategoriesAsync(api);
        return nodes.SelectMany(n => n.Children.Prepend(n)).First(n => n.Name == name).Id;
    }

    private static byte[] MakePng(byte r, byte g, byte b, int w = 64, int h = 64)
    {
        using var bmp = new SKBitmap(w, h);
        using (var canvas = new SKCanvas(bmp))
        {
            canvas.Clear(new SKColor(r, g, b));
            using var paint = new SKPaint { Color = SKColors.White };
            canvas.DrawRect(4, 4, w / 2f, h / 2f, paint);
        }

        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 90);
        return data.ToArray();
    }

    /// <summary>Cria um JPEG válido com bloco APP1 EXIF contendo coordenadas GPS para validar a remoção (RN-CLS-01).</summary>
    private static byte[] MakeJpegWithExifGps(byte r, byte g, byte b)
    {
        using var bmp = new SKBitmap(48, 48);
        using (var canvas = new SKCanvas(bmp))
        {
            canvas.Clear(new SKColor(r, g, b));
        }

        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Jpeg, 85);
        var raw = data.ToArray();

        // Injeta marcador APP1 (FF E1) com "Exif\0\0" + texto de GPS logo após SOI (FF D8).
        var payload = Encoding.ASCII.GetBytes("Exif\0\0GPS_SECRET_COORD_22_3150_49_0650");
        var length = payload.Length + 2;
        using var ms = new MemoryStream();
        ms.Write(raw, 0, 2); // FF D8
        ms.WriteByte(0xFF);
        ms.WriteByte(0xE1);
        ms.WriteByte((byte)((length >> 8) & 0xFF));
        ms.WriteByte((byte)(length & 0xFF));
        ms.Write(payload, 0, payload.Length);
        ms.Write(raw, 2, raw.Length - 2);
        return ms.ToArray();
    }

    private static async Task<HttpResponseMessage> UploadPhotoAsync(HttpClient client, Guid listingId, byte[] bytes, string fileName = "foto.png", string mediaType = "image/png")
    {
        using var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        form.Add(content, "file", fileName);
        return await client.PostAsync($"/api/v1/me/listings/{listingId}/photos", form);
    }

    private static string ValidCpf(int seed)
    {
        var d = new int[11];
        var v = 100_000_000 + (Math.Abs(seed) % 899_999_999);
        for (var i = 8; i >= 0; i--)
        {
            d[i] = v % 10;
            v /= 10;
        }

        if (d.Take(9).Distinct().Count() == 1)
        {
            d[8] = (d[8] + 1) % 10;
        }

        var sum1 = 0;
        for (var i = 0; i < 9; i++)
        {
            sum1 += d[i] * (10 - i);
        }

        var r1 = sum1 % 11;
        d[9] = r1 < 2 ? 0 : 11 - r1;

        var sum2 = 0;
        for (var i = 0; i < 10; i++)
        {
            sum2 += d[i] * (11 - i);
        }

        var r2 = sum2 % 11;
        d[10] = r2 < 2 ? 0 : 11 - r2;
        return string.Concat(d);
    }

    private static HttpClient PlatformAdminClient(ApiFactory api) =>
        TestMarket.WithPermissions(api, ListingsPermissions.Manage);

    [Fact]
    public async Task CA_CLS_01_Ciclo_completo_do_anuncio_e_validacao_de_atributos()
    {
        await TestCities.ExampleCityOpen(api);
        var seller = await TestMarket.Consumer(api);
        var phoneCat = await CategoryIdAsync(api, "Celulares e eletrônicos");

        // Cria rascunho sem o atributo obrigatório "marca" (rascunho pode ser salvo incompleto)
        var incompleteDraft = (await (await seller.PostAsJsonAsync("/api/v1/me/listings", new
        {
            categoryId = phoneCat,
            title = "Smartphone Galaxy S23 256GB",
            description = "Aparelho muito bem conservado, acompanha caixa e carregador original.",
            priceCents = 249900L,
            condition = "like_new",
            acceptsTrade = true,
            attributes = new Dictionary<string, string>(),
            city = "Cidade Exemplo",
            state = "SP",
            district = "Jardim América",
            latitude = -22.315678,
            longitude = -49.065432,
        })).Content.ReadFromJsonAsync<MyListingDto>())!;
        incompleteDraft.Status.ShouldBe("draft");

        // Publicar sem foto é rejeitado
        var noPhoto = await seller.PostAsync($"/api/v1/me/listings/{incompleteDraft.Id}/publish", null);
        noPhoto.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await TestMarket.CodeOf(noPhoto)).ShouldBe("listings.photo_required");

        // Envia foto mas ainda sem o atributo obrigatório "marca" → publicar falha com 400
        (await UploadPhotoAsync(seller, incompleteDraft.Id, MakePng(20, 90, 180))).StatusCode.ShouldBe(HttpStatusCode.OK);
        var missingAttr = await seller.PostAsync($"/api/v1/me/listings/{incompleteDraft.Id}/publish", null);
        missingAttr.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await TestMarket.CodeOf(missingAttr)).ShouldBe("listings.attributes_missing");

        // Preenche o atributo obrigatório e publica
        var updated = await seller.PutAsJsonAsync($"/api/v1/me/listings/{incompleteDraft.Id}", new
        {
            categoryId = phoneCat,
            title = "Smartphone Galaxy S23 256GB",
            description = "Aparelho muito bem conservado, acompanha caixa e carregador original.",
            priceCents = 249900L,
            condition = "like_new",
            acceptsTrade = true,
            attributes = new Dictionary<string, string> { ["marca"] = "Samsung", ["armazenamento"] = "256 GB" },
            city = "Cidade Exemplo",
            state = "SP",
            district = "Jardim América",
            latitude = -22.315678,
            longitude = -49.065432,
        });
        updated.StatusCode.ShouldBe(HttpStatusCode.OK);
        var draft = incompleteDraft;

        var published = (await (await seller.PostAsync($"/api/v1/me/listings/{draft.Id}/publish", null))
            .Content.ReadFromJsonAsync<MyListingDto>())!;
        published.Status.ShouldBe("published");
        published.ExpiresAt.ShouldNotBeNull();

        // Visível na vitrine pública
        var pub = api.CreateClient();
        var detail = (await pub.GetFromJsonAsync<PublicListingDetailDto>($"/api/v1/public/listings/{published.Slug}"))!;
        detail.Title.ShouldBe("Smartphone Galaxy S23 256GB");
        detail.District.ShouldBe("Jardim América");
        detail.City.ShouldBe("Cidade Exemplo");

        // Pausar remove da vitrine pública; retomar devolve
        (await seller.PostAsync($"/api/v1/me/listings/{draft.Id}/pause", null)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await pub.GetAsync($"/api/v1/public/listings/{published.Slug}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        (await seller.PostAsync($"/api/v1/me/listings/{draft.Id}/resume", null)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await pub.GetAsync($"/api/v1/public/listings/{published.Slug}")).StatusCode.ShouldBe(HttpStatusCode.OK);

        // Marcar como vendido encerra o ciclo e sai da vitrine pública
        var sold = (await (await seller.PostAsJsonAsync($"/api/v1/me/listings/{draft.Id}/mark-sold", new { }))
            .Content.ReadFromJsonAsync<MyListingDto>())!;
        sold.Status.ShouldBe("sold");
        (await pub.GetAsync($"/api/v1/public/listings/{published.Slug}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task CA_CLS_02_Upload_ate_10_fotos_capa_reordenacao_e_remocao_EXIF()
    {
        await TestCities.ExampleCityOpen(api);
        var seller = await TestMarket.Consumer(api);
        var cat = await CategoryIdAsync(api, "Esportes e lazer");

        var draft = (await (await seller.PostAsJsonAsync("/api/v1/me/listings", new
        {
            categoryId = cat,
            title = "Prancha de stand up paddle inflável",
            description = "Inclui remo de alumínio, bomba de ar e mochila de transporte.",
            priceCents = 135000L,
            condition = "used",
            acceptsTrade = false,
            city = "Cidade Exemplo",
            state = "SP",
            district = "Centro",
        })).Content.ReadFromJsonAsync<MyListingDto>())!;

        // 1ª foto é um JPEG com metadados EXIF/GPS que devem ser removidos ao salvar
        var exifJpeg = MakeJpegWithExifGps(200, 50, 30);
        var firstResp = await UploadPhotoAsync(seller, draft.Id, exifJpeg, "exif.jpg", "image/jpeg");
        firstResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var afterFirst = (await firstResp.Content.ReadFromJsonAsync<MyListingDto>())!;
        afterFirst.Photos.Count.ShouldBe(1);

        // Baixa a imagem salva e confirma que nenhum marcador/dado EXIF sobreviveu
        var savedBytes = await api.CreateClient().GetByteArrayAsync(afterFirst.Photos[0].Url);
        Encoding.ASCII.GetString(savedBytes).ShouldNotContain("GPS_SECRET_COORD");
        Encoding.ASCII.GetString(savedBytes).ShouldNotContain("Exif\0\0");

        // Envia mais 9 fotos (total 10)
        MyListingDto current = afterFirst;
        for (var i = 1; i < 10; i++)
        {
            var resp = await UploadPhotoAsync(seller, draft.Id, MakePng((byte)(20 * i), (byte)(10 * i), 120));
            resp.StatusCode.ShouldBe(HttpStatusCode.OK);
            current = (await resp.Content.ReadFromJsonAsync<MyListingDto>())!;
        }

        current.Photos.Count.ShouldBe(10);

        // 11ª foto é rejeitada (422)
        var eleventh = await UploadPhotoAsync(seller, draft.Id, MakePng(5, 5, 5));
        eleventh.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await TestMarket.CodeOf(eleventh)).ShouldBe("listings.photos_limit");

        // Reordena colocando a última foto como capa (posição 0)
        var newOrder = current.Photos.Select(p => p.Id).Reverse().ToList();
        var reordered = (await (await seller.PutAsJsonAsync($"/api/v1/me/listings/{draft.Id}/photos/order", new { photoIds = newOrder }))
            .Content.ReadFromJsonAsync<MyListingDto>())!;
        reordered.Photos[0].Id.ShouldBe(newOrder[0]);
        reordered.Photos[0].Position.ShouldBe(0);

        // Remove uma foto e confirma contagem 9
        var afterDelete = (await (await seller.DeleteAsync($"/api/v1/me/listings/{draft.Id}/photos/{newOrder[1]}"))
            .Content.ReadFromJsonAsync<MyListingDto>())!;
        afterDelete.Photos.Count.ShouldBe(9);
    }

    [Fact]
    public async Task CA_CLS_03_Validade_60_dias_aviso_3_dias_antes_e_renovacao_gratis_unica()
    {
        await TestCities.ExampleCityOpen(api);
        var seller = await TestMarket.Consumer(api);
        var cat = await CategoryIdAsync(api, "Infantil");

        var draft = (await (await seller.PostAsJsonAsync("/api/v1/me/listings", new
        {
            categoryId = cat,
            title = "Violão acústico nylon com capa",
            description = "Violão estudantil afinado com cordas novas e capa acolchoada.",
            priceCents = 42000L,
            condition = "used",
            acceptsTrade = false,
            city = "Cidade Exemplo",
            state = "SP",
            district = "Vila Nova",
        })).Content.ReadFromJsonAsync<MyListingDto>())!;
        (await UploadPhotoAsync(seller, draft.Id, MakePng(40, 120, 60))).StatusCode.ShouldBe(HttpStatusCode.OK);
        var published = (await (await seller.PostAsync($"/api/v1/me/listings/{draft.Id}/publish", null))
            .Content.ReadFromJsonAsync<MyListingDto>())!;

        // Tentar renovar logo após publicar falha (janela de 7 dias antes do vencimento)
        var earlyRenew = await seller.PostAsync($"/api/v1/me/listings/{draft.Id}/renew", null);
        earlyRenew.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await TestMarket.CodeOf(earlyRenew)).ShouldBe("listings.renew_too_early");

        // Aproxima ExpiresAt para 2 dias a partir de agora → job emite aviso (expiring)
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ListingsDbContext>();
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE listings.listings SET expires_at = {DateTimeOffset.UtcNow.AddDays(2)} WHERE id = {draft.Id}");
        }

        var admin = PlatformAdminClient(api);
        var warnResp = await admin.PostAsync("/api/v1/admin/listings/process-expirations", null);
        warnResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var warnRun = (await warnResp.Content.ReadFromJsonAsync<ListingExpirationsResultDto>())!;
        warnRun.Warned.ShouldBeGreaterThanOrEqualTo(1);

        // Verifica evento listings.expiring na outbox
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ListingsDbContext>();
            var expiringMsgs = await db.OutboxMessages
                .Where(m => m.Type.Contains(nameof(ListingExpiringSoonIntegrationEvent)))
                .Select(m => m.Payload)
                .ToListAsync();
            expiringMsgs.Any(p => p.Contains(draft.Id.ToString())).ShouldBeTrue();
        }

        // Move ExpiresAt para o passado → job expira o anúncio
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ListingsDbContext>();
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE listings.listings SET expires_at = {DateTimeOffset.UtcNow.AddMinutes(-5)} WHERE id = {draft.Id}");
        }

        var expireResp = await admin.PostAsync("/api/v1/admin/listings/process-expirations", null);
        expireResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var expireRun = (await expireResp.Content.ReadFromJsonAsync<ListingExpirationsResultDto>())!;
        expireRun.Expired.ShouldBeGreaterThanOrEqualTo(1);

        var expiredDto = (await seller.GetFromJsonAsync<MyListingDto>($"/api/v1/me/listings/{draft.Id}"))!;
        expiredDto.Status.ShouldBe("expired");
        expiredDto.CanFreeRenew.ShouldBeTrue();

        // 1ª renovação gratuita republica por +60 dias
        var renewed = (await (await seller.PostAsync($"/api/v1/me/listings/{draft.Id}/renew", null))
            .Content.ReadFromJsonAsync<MyListingDto>())!;
        renewed.Status.ShouldBe("published");
        renewed.RenewCount.ShouldBe(1);
        renewed.CanFreeRenew.ShouldBeFalse();
        renewed.ExpiresAt!.Value.ShouldBeGreaterThan(DateTimeOffset.UtcNow.AddDays(55));

        // 2ª renovação gratuita é bloqueada (RN-CLS-02)
        var secondRenew = await seller.PostAsync($"/api/v1/me/listings/{draft.Id}/renew", null);
        secondRenew.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await TestMarket.CodeOf(secondRenew)).ShouldBe("listings.free_renewal_exhausted");
    }

    [Fact]
    public async Task CA_CLS_04_Limites_por_nivel_V0_e_V1_por_categoria()
    {
        await TestCities.ExampleCityOpen(api);
        var seller = await TestMarket.Consumer(api);
        var cat = await CategoryIdAsync(api, "Moda e beleza");

        // Conta V0 (sem CPF) publica até 3 anúncios ativos na mesma categoria
        var titles = new[]
        {
            "Jaqueta jeans tamanho M azul",
            "Tênis corrida número 41 preto",
            "Mochila escolar reforçada verde",
            "Relógio esportivo digital resistente",
        };

        Guid fourthId = Guid.Empty;
        for (var i = 0; i < 4; i++)
        {
            var created = (await (await seller.PostAsJsonAsync("/api/v1/me/listings", new
            {
                categoryId = cat,
                title = titles[i],
                description = "Peça em ótimo estado de conservação, disponível para retirada.",
                priceCents = 8000L + (i * 1000L),
                condition = "used",
                acceptsTrade = false,
                city = "Cidade Exemplo",
                state = "SP",
                district = "Centro",
            })).Content.ReadFromJsonAsync<MyListingDto>())!;
            (await UploadPhotoAsync(seller, created.Id, MakePng((byte)(30 + i * 50), 90, 140))).StatusCode.ShouldBe(HttpStatusCode.OK);

            var pubResp = await seller.PostAsync($"/api/v1/me/listings/{created.Id}/publish", null);
            if (i < 3)
            {
                pubResp.StatusCode.ShouldBe(HttpStatusCode.OK);
            }
            else
            {
                // 4º anúncio na mesma categoria é barrado no nível V0 (RN-CLS-03)
                fourthId = created.Id;
                pubResp.StatusCode.ShouldBe(HttpStatusCode.Conflict);
                (await TestMarket.CodeOf(pubResp)).ShouldBe("listings.active_limit_reached");
            }
        }

        // Cadastra CPF válido na conta (promove para V1: até 10 por categoria) → 4º anúncio agora publica!
        var cpf = ValidCpf(Random.Shared.Next(1, 900_000_000));
        var cpfResp = await seller.PutAsJsonAsync("/api/v1/me/cpf", new { cpf });
        cpfResp.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var promotedPub = await seller.PostAsync($"/api/v1/me/listings/{fourthId}/publish", null);
        promotedPub.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task CA_CLS_05_Recusa_duplicata_por_hash_de_foto_e_titulo_parecido_do_mesmo_anunciante()
    {
        await TestCities.ExampleCityOpen(api);
        var seller = await TestMarket.Consumer(api);
        var cat = await CategoryIdAsync(api, "Eletrodomésticos");

        var samePhoto = MakePng(15, 160, 210);
        var first = (await (await seller.PostAsJsonAsync("/api/v1/me/listings", new
        {
            categoryId = cat,
            title = "Cafeteira expresso inox 110v seminova",
            description = "Funciona perfeitamente, pouco uso, acompanha porta-filtro.",
            priceCents = 35000L,
            condition = "like_new",
            acceptsTrade = false,
            city = "Cidade Exemplo",
            state = "SP",
            district = "Centro",
        })).Content.ReadFromJsonAsync<MyListingDto>())!;
        (await UploadPhotoAsync(seller, first.Id, samePhoto)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await seller.PostAsync($"/api/v1/me/listings/{first.Id}/publish", null)).StatusCode.ShouldBe(HttpStatusCode.OK);

        // Duplicata por mesma foto (mesmo hash SHA-256), título diferente
        var samePhotoListing = (await (await seller.PostAsJsonAsync("/api/v1/me/listings", new
        {
            categoryId = cat,
            title = "Batedeira planetária vermelha usada",
            description = "Batedeira com três batedores e tigela de inox original.",
            priceCents = 29000L,
            condition = "used",
            acceptsTrade = false,
            city = "Cidade Exemplo",
            state = "SP",
            district = "Centro",
        })).Content.ReadFromJsonAsync<MyListingDto>())!;
        (await UploadPhotoAsync(seller, samePhotoListing.Id, samePhoto)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var dupPhotoResp = await seller.PostAsync($"/api/v1/me/listings/{samePhotoListing.Id}/publish", null);
        dupPhotoResp.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await TestMarket.CodeOf(dupPhotoResp)).ShouldBe("listings.duplicate_detected");

        // Duplicata por título muito parecido na mesma categoria (Jaccard >= 0.85), foto diferente
        var sameTitleListing = (await (await seller.PostAsJsonAsync("/api/v1/me/listings", new
        {
            categoryId = cat,
            title = "Cafeteira expresso inox 110v seminova!",
            description = "Outro texto de descrição com mais de dez caracteres.",
            priceCents = 34000L,
            condition = "like_new",
            acceptsTrade = false,
            city = "Cidade Exemplo",
            state = "SP",
            district = "Centro",
        })).Content.ReadFromJsonAsync<MyListingDto>())!;
        (await UploadPhotoAsync(seller, sameTitleListing.Id, MakePng(210, 40, 120))).StatusCode.ShouldBe(HttpStatusCode.OK);
        var dupTitleResp = await seller.PostAsync($"/api/v1/me/listings/{sameTitleListing.Id}/publish", null);
        dupTitleResp.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await TestMarket.CodeOf(dupTitleResp)).ShouldBe("listings.duplicate_detected");
    }

    [Fact]
    public async Task CA_CLS_06_Reducao_de_preco_emite_evento_e_edicao_de_titulo_mantem_coerencia()
    {
        await TestCities.ExampleCityOpen(api);
        var seller = await TestMarket.Consumer(api);
        var cat = await CategoryIdAsync(api, "Móveis");

        var draft = (await (await seller.PostAsJsonAsync("/api/v1/me/listings", new
        {
            categoryId = cat,
            title = "Poltrona retrô tecido linho bege",
            description = "Poltrona confortável em linho claro, pés palito de madeira.",
            priceCents = 60000L,
            condition = "like_new",
            acceptsTrade = false,
            attributes = new Dictionary<string, string> { ["dimensoes"] = "80x85x90 cm" },
            city = "Cidade Exemplo",
            state = "SP",
            district = "Jardim Europa",
        })).Content.ReadFromJsonAsync<MyListingDto>())!;
        (await UploadPhotoAsync(seller, draft.Id, MakePng(180, 150, 90))).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await seller.PostAsync($"/api/v1/me/listings/{draft.Id}/publish", null)).StatusCode.ShouldBe(HttpStatusCode.OK);

        // Redução de preço registra PreviousPriceCents e emite ListingPriceDroppedEvent na outbox
        var lowered = (await (await seller.PutAsJsonAsync($"/api/v1/me/listings/{draft.Id}", new
        {
            categoryId = cat,
            title = "Poltrona retrô tecido linho bege",
            description = "Poltrona confortável em linho claro, pés palito de madeira.",
            priceCents = 48000L,
            condition = "like_new",
            acceptsTrade = false,
            attributes = new Dictionary<string, string> { ["dimensoes"] = "80x85x90 cm" },
            city = "Cidade Exemplo",
            state = "SP",
            district = "Jardim Europa",
        })).Content.ReadFromJsonAsync<MyListingDto>())!;
        lowered.PriceCents.ShouldBe(48000L);
        lowered.PreviousPriceCents.ShouldBe(60000L);
        lowered.Status.ShouldBe("published");

        await using (var scope = api.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ListingsDbContext>();
            var dropMsgs = await db.OutboxMessages
                .Where(m => m.Type.Contains(nameof(ListingPriceDroppedIntegrationEvent)))
                .Select(m => m.Payload)
                .ToListAsync();
            dropMsgs.Any(p => p.Contains(draft.Id.ToString())).ShouldBeTrue();
        }

        // Edição de título funciona e atualiza o texto na vitrine (com gate default = aprovado)
        var edited = (await (await seller.PutAsJsonAsync($"/api/v1/me/listings/{draft.Id}", new
        {
            categoryId = cat,
            title = "Poltrona retrô linho bege com puff",
            description = "Poltrona confortável em linho claro com puff incluso.",
            priceCents = 48000L,
            condition = "like_new",
            acceptsTrade = true,
            attributes = new Dictionary<string, string> { ["dimensoes"] = "80x85x90 cm" },
            city = "Cidade Exemplo",
            state = "SP",
            district = "Jardim Europa",
        })).Content.ReadFromJsonAsync<MyListingDto>())!;
        edited.Title.ShouldBe("Poltrona retrô linho bege com puff");
        edited.Status.ShouldBe("published");
    }

    [Fact]
    public async Task CA_CLS_07_Privacidade_bairro_cidade_categoria_proibida_e_isolamento_entre_anunciantes()
    {
        await TestCities.ExampleCityOpen(api);
        var alice = await TestMarket.Consumer(api);
        var bob = await TestMarket.Consumer(api);

        // Categoria proibida (RN-CLS-07) é recusada com 422
        Guid prohibitedId;
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var tdb = scope.ServiceProvider.GetRequiredService<TaxonomyDbContext>();
            var list = await tdb.Categories.Where(c => c.Vertical == "classifieds").ToListAsync();
            prohibitedId = list.First(c => c.Rules.Prohibited).Id;
        }

        var prohibitedResp = await alice.PostAsJsonAsync("/api/v1/me/listings", new
        {
            categoryId = prohibitedId,
            title = "Item em categoria bloqueada",
            description = "Tentativa de criar anúncio em categoria proibida.",
            priceCents = 10000L,
            condition = "used",
            acceptsTrade = false,
            city = "Cidade Exemplo",
            state = "SP",
            district = "Centro",
        });
        prohibitedResp.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await TestMarket.CodeOf(prohibitedResp)).ShouldBe("listings.category_prohibited");

        // Alice publica anúncio informando coordenadas precisas → público só recebe arredondadas (~1,1 km) e bairro/cidade (RN-CLS-06)
        var cat = await CategoryIdAsync(api, "Agro e indústria");
        var created = (await (await alice.PostAsJsonAsync("/api/v1/me/listings", new
        {
            categoryId = cat,
            title = "Caixa organizadora empilhável 40L",
            description = "Kit com duas caixas organizadoras transparentes com tampa.",
            priceCents = 7500L,
            condition = "like_new",
            acceptsTrade = false,
            city = "Cidade Exemplo",
            state = "SP",
            district = "Centro",
            latitude = -22.315678,
            longitude = -49.065432,
        })).Content.ReadFromJsonAsync<MyListingDto>())!;
        (await UploadPhotoAsync(alice, created.Id, MakePng(90, 90, 90))).StatusCode.ShouldBe(HttpStatusCode.OK);
        var published = (await (await alice.PostAsync($"/api/v1/me/listings/{created.Id}/publish", null))
            .Content.ReadFromJsonAsync<MyListingDto>())!;

        var rawPublic = await api.CreateClient().GetStringAsync($"/api/v1/public/listings/{published.Slug}");
        rawPublic.ShouldNotContain("-22.315678");
        rawPublic.ShouldNotContain("-49.065432");
        rawPublic.ShouldContain("-22.32");
        rawPublic.ShouldContain("-49.07");

        // Isolamento: Bob não consegue ver, editar, pausar nem apagar o anúncio de Alice
        (await bob.GetAsync($"/api/v1/me/listings/{created.Id}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await bob.PostAsync($"/api/v1/me/listings/{created.Id}/pause", null)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await bob.DeleteAsync($"/api/v1/me/listings/{created.Id}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
