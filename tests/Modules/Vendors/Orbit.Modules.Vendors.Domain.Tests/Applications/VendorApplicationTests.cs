using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Domain.Applications;
using Orbit.Modules.Vendors.Domain.Applications.Events;
using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Domain.Tests.Applications;

public sealed class VendorApplicationTests
{
    private static readonly DateTimeOffset BaseNow = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Submit_WithAllMandatoryDocuments_TransitionsToPendingAndRaisesSubmittedEvent()
    {
        FakeTimeProvider clock = new(BaseNow);
        Guid applicantId = Guid.CreateVersion7();

        Result<VendorApplication> draftResult = VendorApplication.CreateDraft(
            applicantId,
            "Cairo Crafts",
            "حرف القاهرة",
            clock);

        Assert.True(draftResult.IsSuccess);
        VendorApplication application = draftResult.Value;

        foreach (DocumentType docType in VendorApplication.MandatoryDocuments)
        {
            ApplicationDocument doc = ApplicationDocument.Create(
                docType,
                $"{docType}.pdf",
                $"vendors/apps/{application.Id.Value}/{docType}.pdf",
                "application/pdf",
                clock).Value;

            Assert.True(application.AddOrReplaceDocument(doc, clock).IsSuccess);
        }

        clock.Advance(TimeSpan.FromMinutes(5));
        Result submitResult = application.Submit(clock);

        Assert.True(submitResult.IsSuccess);
        Assert.Equal(ApplicationStatus.Pending, application.Status);
        Assert.Equal(clock.GetUtcNow(), application.SubmittedAt);
        VendorApplicationSubmittedDomainEvent submitted = Assert.Single(
            application.DomainEvents.OfType<VendorApplicationSubmittedDomainEvent>());
        Assert.Equal(application.Id, submitted.ApplicationId);
        Assert.Equal(applicantId, submitted.ApplicantUserId);
    }

    [Fact]
    public void Submit_MissingMandatoryDocuments_ReturnsValidationErrorListingAllMissingItems()
    {
        FakeTimeProvider clock = new(BaseNow);
        VendorApplication application = VendorApplication.CreateDraft(
            Guid.CreateVersion7(),
            "Nile Traders",
            null,
            clock).Value;

        ApplicationDocument crDoc = ApplicationDocument.Create(
            DocumentType.CommercialRegistration,
            "cr.pdf",
            "vendors/apps/cr.pdf",
            "application/pdf",
            clock).Value;
        Assert.True(application.AddOrReplaceDocument(crDoc, clock).IsSuccess);

        Result result = application.Submit(clock);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
        Assert.Equal("Vendors.Application.MissingMandatoryDocuments", result.Error.Code);
        Assert.Equal(ApplicationStatus.Draft, application.Status);
        Assert.Empty(application.DomainEvents);

        Assert.Equal(3, result.Error.ValidationErrors.Count);
        Assert.True(result.Error.ValidationErrors.ContainsKey(nameof(DocumentType.TaxCard)));
        Assert.True(result.Error.ValidationErrors.ContainsKey(nameof(DocumentType.NationalId)));
        Assert.True(result.Error.ValidationErrors.ContainsKey(nameof(DocumentType.BankAccountProof)));
        Assert.False(result.Error.ValidationErrors.ContainsKey(nameof(DocumentType.CommercialRegistration)));
    }

    [Fact]
    public void Submit_WithZeroDocuments_ReturnsAllFourMandatoryDocumentsMissing()
    {
        FakeTimeProvider clock = new(BaseNow);
        VendorApplication application = VendorApplication.CreateDraft(
            Guid.CreateVersion7(),
            "Delta Goods",
            null,
            clock).Value;

        Result result = application.Submit(clock);

        Assert.True(result.IsFailure);
        Assert.Equal(VendorApplication.MandatoryDocuments.Count, result.Error.ValidationErrors.Count);
        foreach (DocumentType required in VendorApplication.MandatoryDocuments)
        {
            Assert.True(result.Error.ValidationErrors.ContainsKey(required.ToString()));
        }
    }

    [Fact]
    public void Approve_PendingApplication_TransitionsToApprovedAndRaisesEvent()
    {
        FakeTimeProvider clock = new(BaseNow);
        VendorApplication application = CreatePendingApplication(clock);
        Guid reviewerId = Guid.CreateVersion7();
        StoreId storeId = StoreId.New(clock);

        clock.Advance(TimeSpan.FromHours(1));
        Result result = application.Approve(reviewerId, storeId, clock);

        Assert.True(result.IsSuccess);
        Assert.Equal(ApplicationStatus.Approved, application.Status);
        Assert.Equal(storeId, application.ApprovedStoreId);
        Assert.Equal(reviewerId, application.ReviewedByUserId);
        Assert.Equal(clock.GetUtcNow(), application.ReviewedAt);

        VendorApprovedDomainEvent approved = Assert.Single(
            application.DomainEvents.OfType<VendorApprovedDomainEvent>());
        Assert.Equal(storeId, approved.StoreId);
        Assert.Equal(application.ApplicantUserId, approved.OwnerUserId);
    }

    [Fact]
    public void Reject_PendingApplicationWithoutReason_ReturnsValidationError()
    {
        FakeTimeProvider clock = new(BaseNow);
        VendorApplication application = CreatePendingApplication(clock);

        Result result = application.Reject(Guid.CreateVersion7(), "   ", clock);

        Assert.True(result.IsFailure);
        Assert.Equal(ApplicationErrors.RejectionReasonRequired, result.Error);
        Assert.Equal(ApplicationStatus.Pending, application.Status);
    }

    [Fact]
    public void Reject_PendingApplicationWithReason_TransitionsToRejectedAndRaisesEvent()
    {
        FakeTimeProvider clock = new(BaseNow);
        VendorApplication application = CreatePendingApplication(clock);
        Guid reviewerId = Guid.CreateVersion7();

        Result result = application.Reject(reviewerId, "Expired tax card", clock);

        Assert.True(result.IsSuccess);
        Assert.Equal(ApplicationStatus.Rejected, application.Status);
        Assert.Equal("Expired tax card", application.RejectionReason);
        VendorRejectedDomainEvent rejected = Assert.Single(
            application.DomainEvents.OfType<VendorRejectedDomainEvent>());
        Assert.Equal("Expired tax card", rejected.Reason);
    }

    private static VendorApplication CreatePendingApplication(FakeTimeProvider clock)
    {
        ApplicationDocument[] docs =
        [
            .. VendorApplication.MandatoryDocuments.Select(type =>
                ApplicationDocument.Create(type, $"{type}.pdf", $"keys/{type}.pdf", "application/pdf", clock).Value),
        ];

        Result<VendorApplication> result = VendorApplication.SubmitNew(
            Guid.CreateVersion7(),
            "Alexandria Home",
            null,
            docs,
            clock);

        Assert.True(result.IsSuccess);
        result.Value.ClearDomainEvents();
        return result.Value;
    }
}
