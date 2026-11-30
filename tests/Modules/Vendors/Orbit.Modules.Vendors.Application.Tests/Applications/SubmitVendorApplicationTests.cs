using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Orbit.Modules.Vendors.Application.Tests.TestDoubles;
using Orbit.Modules.Vendors.Contracts.Dtos;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Presentation.Applications;

namespace Orbit.Modules.Vendors.Application.Tests.Applications;

public sealed class SubmitVendorApplicationTests
{
    [Fact]
    public async Task Submit_MissingMandatoryDocuments_Returns422ProblemDetailsListingEachMissingDoc()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using VendorsEndpointTestHost host = await VendorsEndpointTestHost.CreateAsync(cancellationToken: ct);
        Guid applicantId = Guid.CreateVersion7();

        SubmitVendorApplicationRequest payload = new(
            BusinessName: "Nile Crafts LLC",
            BusinessNameAr: "حرف النيل",
            Documents:
            [
                new SubmitApplicationDocumentRequest("CommercialRegistration", "cr.pdf", "vendors/cr.pdf", "application/pdf"),
                new SubmitApplicationDocumentRequest("NationalId", "id.pdf", "vendors/id.pdf", "application/pdf"),
            ]);

        using HttpRequestMessage request = CreateRequest(HttpMethod.Post, "/api/v1/vendors/applications", applicantId, payload);
        using HttpResponseMessage response = await host.Client.SendAsync(request, ct);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);

        using JsonDocument body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        JsonElement root = body.RootElement;
        Assert.Equal(422, root.GetProperty("status").GetInt32());
        Assert.Equal("Vendors.Application.MissingMandatoryDocuments", root.GetProperty("code").GetString());
        Assert.True(root.TryGetProperty("traceId", out _));

        JsonElement errors = root.GetProperty("errors");
        Assert.True(errors.TryGetProperty("TaxCard", out JsonElement taxCardErrors));
        Assert.True(taxCardErrors.GetArrayLength() > 0);
        Assert.True(errors.TryGetProperty("BankAccountProof", out JsonElement bankErrors));
        Assert.True(bankErrors.GetArrayLength() > 0);
        Assert.False(errors.TryGetProperty("CommercialRegistration", out _));
        Assert.False(errors.TryGetProperty("NationalId", out _));

        Assert.Empty(host.Applications.All);
        Assert.Empty(host.Outbox.Events);
    }

    [Fact]
    public async Task Submit_EmptyDocumentsList_Returns422ProblemDetailsListingAllFourMandatoryDocs()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using VendorsEndpointTestHost host = await VendorsEndpointTestHost.CreateAsync(cancellationToken: ct);
        Guid applicantId = Guid.CreateVersion7();

        SubmitVendorApplicationRequest payload = new("Empty Docs Store", null, []);
        using HttpRequestMessage request = CreateRequest(HttpMethod.Post, "/api/v1/vendors/applications", applicantId, payload);
        using HttpResponseMessage response = await host.Client.SendAsync(request, ct);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);

        using JsonDocument body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        JsonElement errors = body.RootElement.GetProperty("errors");
        Assert.True(errors.TryGetProperty("CommercialRegistration", out _));
        Assert.True(errors.TryGetProperty("TaxCard", out _));
        Assert.True(errors.TryGetProperty("NationalId", out _));
        Assert.True(errors.TryGetProperty("BankAccountProof", out _));
    }

    [Fact]
    public async Task Submit_CompleteMandatoryDocuments_Returns201_PersistsPending_AndEnqueuesOutboxEvent()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using VendorsEndpointTestHost host = await VendorsEndpointTestHost.CreateAsync(cancellationToken: ct);
        Guid applicantId = Guid.CreateVersion7();

        SubmitVendorApplicationRequest payload = CreateCompleteRequest("Cairo Tech Trading");
        using HttpRequestMessage request = CreateRequest(HttpMethod.Post, "/api/v1/vendors/applications", applicantId, payload);
        using HttpResponseMessage response = await host.Client.SendAsync(request, ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        SubmitVendorApplicationResponse? created = await response.Content.ReadFromJsonAsync<SubmitVendorApplicationResponse>(ct);
        Assert.NotNull(created);
        Assert.NotEqual(Guid.Empty, created.ApplicationId);
        Assert.EndsWith($"/api/v1/vendors/applications/{created.ApplicationId:D}", response.Headers.Location?.ToString(), StringComparison.Ordinal);

        CapturedOutboxEvent outboxEvent = Assert.Single(host.Outbox.Events);
        Assert.Equal(VendorEventTypes.VendorApplicationSubmitted, outboxEvent.EventType);
        VendorApplicationSubmittedIntegrationEvent integrationEvent = Assert.IsType<VendorApplicationSubmittedIntegrationEvent>(outboxEvent.Payload);
        Assert.Equal(created.ApplicationId, integrationEvent.ApplicationId);
        Assert.Equal(applicantId, integrationEvent.ApplicantUserId);
        Assert.Equal("Cairo Tech Trading", integrationEvent.BusinessName);

        // Applicant can retrieve their own application; another non-admin user gets 403.
        using HttpRequestMessage ownerGet = CreateRequest(HttpMethod.Get, $"/api/v1/vendors/applications/{created.ApplicationId:D}", applicantId);
        using HttpResponseMessage ownerResp = await host.Client.SendAsync(ownerGet, ct);
        Assert.Equal(HttpStatusCode.OK, ownerResp.StatusCode);
        VendorApplicationDto? dto = await ownerResp.Content.ReadFromJsonAsync<VendorApplicationDto>(ct);
        Assert.NotNull(dto);
        Assert.Equal("Pending", dto.Status);
        Assert.Equal(4, dto.Documents.Count);

        using HttpRequestMessage otherGet = CreateRequest(HttpMethod.Get, $"/api/v1/vendors/applications/{created.ApplicationId:D}", Guid.CreateVersion7());
        using HttpResponseMessage otherResp = await host.Client.SendAsync(otherGet, ct);
        Assert.Equal(HttpStatusCode.Forbidden, otherResp.StatusCode);
    }

    [Fact]
    public async Task Submit_DuplicateActiveApplicationForSameApplicant_Returns409Conflict()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using VendorsEndpointTestHost host = await VendorsEndpointTestHost.CreateAsync(cancellationToken: ct);
        Guid applicantId = Guid.CreateVersion7();

        using HttpRequestMessage first = CreateRequest(HttpMethod.Post, "/api/v1/vendors/applications", applicantId, CreateCompleteRequest("Delta Mart"));
        using HttpResponseMessage firstResp = await host.Client.SendAsync(first, ct);
        Assert.Equal(HttpStatusCode.Created, firstResp.StatusCode);

        using HttpRequestMessage second = CreateRequest(HttpMethod.Post, "/api/v1/vendors/applications", applicantId, CreateCompleteRequest("Delta Mart 2"));
        using HttpResponseMessage secondResp = await host.Client.SendAsync(second, ct);
        Assert.Equal(HttpStatusCode.Conflict, secondResp.StatusCode);
    }

    [Fact]
    public async Task Submit_WithoutAuthentication_Returns401Unauthorized()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using VendorsEndpointTestHost host = await VendorsEndpointTestHost.CreateAsync(cancellationToken: ct);

        using HttpResponseMessage response = await host.Client.PostAsJsonAsync(
            "/api/v1/vendors/applications",
            CreateCompleteRequest("Anonymous Store"),
            ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    internal static SubmitVendorApplicationRequest CreateCompleteRequest(string businessName) =>
        new(
            BusinessName: businessName,
            BusinessNameAr: "متجر",
            Documents:
            [
                new SubmitApplicationDocumentRequest("CommercialRegistration", "cr.pdf", "vendors/cr.pdf", "application/pdf"),
                new SubmitApplicationDocumentRequest("TaxCard", "tax.pdf", "vendors/tax.pdf", "application/pdf"),
                new SubmitApplicationDocumentRequest("NationalId", "id.pdf", "vendors/id.pdf", "application/pdf"),
                new SubmitApplicationDocumentRequest("BankAccountProof", "iban.pdf", "vendors/iban.pdf", "application/pdf"),
            ]);

    internal static HttpRequestMessage CreateRequest(
        HttpMethod method,
        string path,
        Guid userId,
        object? jsonBody = null,
        string? roles = null)
    {
        HttpRequestMessage message = new(method, path);
        message.Headers.Add(TestHeaderAuthHandler.UserIdHeader, userId.ToString("D"));
        if (!string.IsNullOrWhiteSpace(roles))
        {
            message.Headers.Add(TestHeaderAuthHandler.RolesHeader, roles);
        }

        if (jsonBody is not null)
        {
            message.Content = JsonContent.Create(jsonBody);
        }

        return message;
    }
}
