using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Mawi.Market.Modules.Couriers.Application;
using Mawi.Market.Modules.Couriers.Contracts;
using Mawi.Market.Modules.Couriers.Domain;
using Mawi.Market.Modules.Couriers.Infrastructure.Persistence;
using Shouldly;
using SkiaSharp;

namespace Mawi.Market.Api.IntegrationTests;

/// <summary>Critérios de aceite da SPEC-LOG-001 (F5-BE-01 — Módulo couriers: cadastro, documentos e disponibilidade).</summary>
[Collection(ApiCollection.Name)]
public sealed class CouriersTests(ApiFactory api)
{
    public static string GenerateValidCpf()
    {
        var digits = new int[11];
        for (var i = 0; i < 9; i++)
        {
            digits[i] = Random.Shared.Next(0, 10);
        }

        if (digits.Take(9).Distinct().Count() == 1)
        {
            digits[8] = (digits[8] + 1) % 10;
        }

        var sum1 = 0;
        for (var i = 0; i < 9; i++)
        {
            sum1 += digits[i] * (10 - i);
        }

        var r1 = sum1 % 11;
        digits[9] = r1 < 2 ? 0 : 11 - r1;

        var sum2 = 0;
        for (var i = 0; i < 10; i++)
        {
            sum2 += digits[i] * (11 - i);
        }

        var r2 = sum2 % 11;
        digits[10] = r2 < 2 ? 0 : 11 - r2;

        return string.Concat(digits.Select(d => d.ToString()));
    }

    private static byte[] MakePng(byte seed)
    {
        using var bmp = new SKBitmap(24, 24);
        using (var canvas = new SKCanvas(bmp))
        {
            canvas.Clear(new SKColor(seed, (byte)((seed + 50) % 255), (byte)((seed + 100) % 255)));
        }

        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 90);
        return data.ToArray();
    }

    public static async Task<CourierProfileDto> UploadDocAsync(HttpClient courier, string kind, DateTimeOffset? expiresAt = null, byte seed = 42)
    {
        using var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(MakePng(seed));
        content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(content, "file", $"{kind}.png");

        var query = expiresAt is { } exp
            ? $"/api/v1/courier/documents?kind={Uri.EscapeDataString(kind)}&expiresAt={Uri.EscapeDataString(exp.ToString("O"))}"
            : $"/api/v1/courier/documents?kind={Uri.EscapeDataString(kind)}";
        var resp = await courier.PostAsync(query, form);
        resp.StatusCode.ShouldBe(HttpStatusCode.OK, await resp.Content.ReadAsStringAsync());
        return (await resp.Content.ReadFromJsonAsync<CourierProfileDto>())!;
    }

    public static async Task<(HttpClient Client, CourierProfileDto Profile, string Cpf)> RegisterAndApproveCourierAsync(
        ApiFactory api,
        string fullName = "Carlos Moto",
        string vehicleType = "motorcycle",
        bool goOnline = true,
        double? lat = null,
        double? lng = null)
    {
        await TestCities.ExampleCityOpen(api);
        var tokens = await TestMarket.Login(api, TestMarket.NewPhone(), "courier");
        var client = TestMarket.As(api, tokens.AccessToken);
        var cpf = GenerateValidCpf();

        var upsert = await client.PutAsJsonAsync("/api/v1/courier/profile", new
        {
            fullName,
            cpf,
            pixKey = cpf,
            city = "Cidade Exemplo",
            state = "SP",
            vehicleType,
            vehiclePlate = vehicleType is "motorcycle" or "car" ? $"ABC{Random.Shared.Next(1000, 9999)}" : (string?)null,
            vehicleModel = vehicleType is "motorcycle" or "car" ? "CG 160" : "Caloi",
        });
        upsert.StatusCode.ShouldBe(HttpStatusCode.OK, await upsert.Content.ReadAsStringAsync());

        var future = DateTimeOffset.UtcNow.AddDays(365);
        await UploadDocAsync(client, "selfie", seed: 20);
        await UploadDocAsync(client, "background_check", seed: 25);
        if (vehicleType is "motorcycle" or "car")
        {
            await UploadDocAsync(client, "cnh", expiresAt: future, seed: 30);
            await UploadDocAsync(client, "vehicle_doc", expiresAt: future, seed: 40);
        }
        else
        {
            await UploadDocAsync(client, "declaration", seed: 35);
        }

        var submit = await client.PostAsync("/api/v1/courier/submit", null);
        submit.StatusCode.ShouldBe(HttpStatusCode.OK, await submit.Content.ReadAsStringAsync());
        var submitted = (await submit.Content.ReadFromJsonAsync<CourierProfileDto>())!;

        var reviewer = TestMarket.WithPermissions(api, CouriersPermissions.Review, CouriersPermissions.Manage);
        var approve = await reviewer.PostAsync($"/api/v1/admin/couriers/{submitted.Id}/approve", null);
        approve.StatusCode.ShouldBe(HttpStatusCode.OK, await approve.Content.ReadAsStringAsync());
        var approved = (await approve.Content.ReadFromJsonAsync<CourierProfileDto>())!;

        if (goOnline)
        {
            var avail = await client.PutAsJsonAsync("/api/v1/courier/availability", new
            {
                isOnline = true,
                latitude = lat ?? TestMarket.StoreLat,
                longitude = lng ?? TestMarket.StoreLng,
            });
            avail.StatusCode.ShouldBe(HttpStatusCode.OK, await avail.Content.ReadAsStringAsync());
            approved = (await avail.Content.ReadFromJsonAsync<CourierProfileDto>())!;
        }

        return (client, approved, cpf);
    }

    [Fact]
    public async Task CA_LOG1_01_Cadastro_moto_exige_CNH_e_CRLV_aprova_e_fica_online_com_indicadores()
    {
        await TestCities.ExampleCityOpen(api);
        var tokens = await TestMarket.Login(api, TestMarket.NewPhone(), "courier");
        var courier = TestMarket.As(api, tokens.AccessToken);
        var cpf = GenerateValidCpf();

        var created = await courier.PutAsJsonAsync("/api/v1/courier/profile", new
        {
            fullName = "Marcos Entregador",
            cpf,
            pixKey = cpf,
            city = "Cidade Exemplo",
            state = "SP",
            vehicleType = "motorcycle",
            vehiclePlate = "MOTO123",
            vehicleModel = "Honda CG 160",
        });
        created.StatusCode.ShouldBe(HttpStatusCode.OK, await created.Content.ReadAsStringAsync());
        var profile = (await created.Content.ReadFromJsonAsync<CourierProfileDto>())!;
        profile.Status.ShouldBe("draft");
        profile.RequiredDocuments.ShouldContain("cnh");
        profile.RequiredDocuments.ShouldContain("vehicle_doc");

        // Tentar enviar sem CNH/CRLV falha com 400
        await UploadDocAsync(courier, "selfie");
        await UploadDocAsync(courier, "background_check");
        var submitIncomplete = await courier.PostAsync("/api/v1/courier/submit", null);
        submitIncomplete.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await TestMarket.CodeOf(submitIncomplete)).ShouldBe(CouriersErrors.MissingDocuments.Code);

        // Envia CNH e CRLV com validade futura e submete
        var future = DateTimeOffset.UtcNow.AddDays(300);
        await UploadDocAsync(courier, "cnh", expiresAt: future);
        await UploadDocAsync(courier, "vehicle_doc", expiresAt: future);

        var submit = await courier.PostAsync("/api/v1/courier/submit", null);
        submit.StatusCode.ShouldBe(HttpStatusCode.OK, await submit.Content.ReadAsStringAsync());
        var pending = (await submit.Content.ReadFromJsonAsync<CourierProfileDto>())!;
        pending.Status.ShouldBe("pending_review");

        // Antes da aprovação não pode ficar online
        var earlyOnline = await courier.PutAsJsonAsync("/api/v1/courier/availability", new { isOnline = true, latitude = TestMarket.StoreLat, longitude = TestMarket.StoreLng });
        earlyOnline.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        // Operador revisa documento privado e aprova
        var reviewer = TestMarket.WithPermissions(api, CouriersPermissions.Review);
        var cnhDoc = pending.Documents.First(d => d.Kind == "cnh");
        var docResp = await reviewer.GetAsync($"/api/v1/admin/couriers/{pending.Id}/documents/{cnhDoc.Id}");
        docResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await docResp.Content.ReadAsByteArrayAsync()).Length.ShouldBeGreaterThan(20);

        var approveResp = await reviewer.PostAsync($"/api/v1/admin/couriers/{pending.Id}/approve", null);
        approveResp.StatusCode.ShouldBe(HttpStatusCode.OK, await approveResp.Content.ReadAsStringAsync());
        var approved = (await approveResp.Content.ReadFromJsonAsync<CourierProfileDto>())!;
        approved.Status.ShouldBe("approved");

        // Entregador fica online e consulta seus indicadores
        var onlineResp = await courier.PutAsJsonAsync("/api/v1/courier/availability", new { isOnline = true, latitude = TestMarket.StoreLat, longitude = TestMarket.StoreLng });
        onlineResp.StatusCode.ShouldBe(HttpStatusCode.OK, await onlineResp.Content.ReadAsStringAsync());
        (await onlineResp.Content.ReadFromJsonAsync<CourierProfileDto>())!.IsOnline.ShouldBeTrue();

        var indicators = await courier.GetFromJsonAsync<CourierIndicatorsDto>("/api/v1/courier/indicators");
        indicators.ShouldNotBeNull();
        indicators.AcceptanceRate.ShouldBeGreaterThanOrEqualTo(0);
    }

    [Fact]
    public async Task CA_LOG1_02_CNH_vencida_suspende_automaticamente_e_renovacao_reativa_RN_LOG_07()
    {
        var (courier, profile, _) = await RegisterAndApproveCourierAsync(api, fullName: "Renato Moto", vehicleType: "motorcycle", goOnline: true);
        profile.IsOnline.ShouldBeTrue();

        // Retroage validade da CNH no banco para simular documento vencido
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CouriersDbContext>();
            var cnh = await db.Documents.FirstAsync(d => d.CourierProfileId == profile.Id && d.Kind == CourierDocKind.Cnh);
            await db.Documents
                .Where(d => d.Id == cnh.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.ExpiresAt, DateTimeOffset.UtcNow.AddDays(-2)));
        }

        // Job / endpoint administrativo processa vencimentos (RN-LOG-07)
        var manager = TestMarket.WithPermissions(api, CouriersPermissions.Review, CouriersPermissions.Manage);
        var expResp = await manager.PostAsync("/api/v1/admin/couriers/process-expirations", null);
        expResp.StatusCode.ShouldBe(HttpStatusCode.OK, await expResp.Content.ReadAsStringAsync());
        var expResult = (await expResp.Content.ReadFromJsonAsync<CourierExpirationsResultDto>())!;
        expResult.SuspendedCount.ShouldBeGreaterThanOrEqualTo(1);

        var afterSuspension = (await courier.GetFromJsonAsync<CourierProfileDto>("/api/v1/courier/profile"))!;
        afterSuspension.Status.ShouldBe("suspended_document_expired");
        afterSuspension.IsOnline.ShouldBeFalse();

        // Não pode voltar online enquanto suspenso
        var blocked = await courier.PutAsJsonAsync("/api/v1/courier/availability", new { isOnline = true });
        blocked.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        // Renova CNH, reenvia e operador aprova novamente
        await UploadDocAsync(courier, "cnh", expiresAt: DateTimeOffset.UtcNow.AddDays(400), seed: 88);
        var resubmit = await courier.PostAsync("/api/v1/courier/submit", null);
        resubmit.StatusCode.ShouldBe(HttpStatusCode.OK, await resubmit.Content.ReadAsStringAsync());

        var reapprove = await manager.PostAsync($"/api/v1/admin/couriers/{profile.Id}/approve", null);
        reapprove.StatusCode.ShouldBe(HttpStatusCode.OK, await reapprove.Content.ReadAsStringAsync());
        var restored = (await reapprove.Content.ReadFromJsonAsync<CourierProfileDto>())!;
        restored.Status.ShouldBe("approved");
    }

    [Fact]
    public async Task CA_LOG1_03_Isolamento_documentos_privados_e_permissoes()
    {
        var (courierA, profileA, _) = await RegisterAndApproveCourierAsync(api, fullName: "Entregador A", vehicleType: "bike", goOnline: false);
        var (courierB, profileB, _) = await RegisterAndApproveCourierAsync(api, fullName: "Entregador B", vehicleType: "bike", goOnline: false);

        profileA.Id.ShouldNotBe(profileB.Id);

        // Entregador B não acessa endpoint admin nem documento privado de A
        var docA = profileA.Documents.First();
        var forbiddenDoc = await courierB.GetAsync($"/api/v1/admin/couriers/{profileA.Id}/documents/{docA.Id}");
        forbiddenDoc.StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        var forbiddenList = await courierA.GetAsync("/api/v1/admin/couriers");
        forbiddenList.StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        // Cada entregador vê apenas seu próprio cadastro
        var ownB = (await courierB.GetFromJsonAsync<CourierProfileDto>("/api/v1/courier/profile"))!;
        ownB.Id.ShouldBe(profileB.Id);
        ownB.FullName.ShouldBe("Entregador B");
    }
}
