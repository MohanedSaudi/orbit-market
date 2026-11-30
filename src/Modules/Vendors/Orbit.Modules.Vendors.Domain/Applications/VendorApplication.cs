using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Domain.Applications.Events;
using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Domain.Applications;

/// <summary>
/// Vendor onboarding application aggregate enforcing mandatory business document completeness
/// and Draft -> Pending -> Approved/Rejected review lifecycle.
/// </summary>
internal sealed class VendorApplication : AggregateRoot<VendorApplicationId>
{
    public const int MaxBusinessNameLength = 200;
    public const int MaxRejectionReasonLength = 500;

    public static readonly IReadOnlyList<DocumentType> MandatoryDocuments =
    [
        DocumentType.CommercialRegistration,
        DocumentType.TaxCard,
        DocumentType.NationalId,
        DocumentType.BankAccountProof,
    ];

    private readonly List<ApplicationDocument> _documents = [];

    private VendorApplication()
    {
        BusinessName = string.Empty;
    }

    private VendorApplication(
        VendorApplicationId id,
        Guid applicantUserId,
        string businessName,
        string? businessNameAr,
        DateTimeOffset createdAt)
        : base(id)
    {
        ApplicantUserId = applicantUserId;
        BusinessName = businessName;
        BusinessNameAr = businessNameAr;
        Status = ApplicationStatus.Draft;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
    }

    public Guid ApplicantUserId { get; private set; }

    public string BusinessName { get; private set; }

    public string? BusinessNameAr { get; private set; }

    public ApplicationStatus Status { get; private set; }

    public IReadOnlyCollection<ApplicationDocument> Documents => _documents.AsReadOnly();

    public DateTimeOffset? SubmittedAt { get; private set; }

    public DateTimeOffset? ReviewedAt { get; private set; }

    public Guid? ReviewedByUserId { get; private set; }

    public string? RejectionReason { get; private set; }

    public StoreId? ApprovedStoreId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Result<VendorApplication> CreateDraft(
        Guid applicantUserId,
        string? businessName,
        string? businessNameAr,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (applicantUserId == Guid.Empty)
        {
            return ApplicationErrors.ApplicantUserRequired;
        }

        if (string.IsNullOrWhiteSpace(businessName))
        {
            return ApplicationErrors.BusinessNameRequired;
        }

        string trimmedName = businessName.Trim();
        if (trimmedName.Length > MaxBusinessNameLength)
        {
            return ApplicationErrors.BusinessNameTooLong;
        }

        string? trimmedAr = string.IsNullOrWhiteSpace(businessNameAr) ? null : businessNameAr.Trim();
        if (trimmedAr is not null && trimmedAr.Length > MaxBusinessNameLength)
        {
            return ApplicationErrors.BusinessNameTooLong;
        }

        return Result.Success(new VendorApplication(
            VendorApplicationId.New(timeProvider),
            applicantUserId,
            trimmedName,
            trimmedAr,
            timeProvider.GetUtcNow()));
    }

    public static Result<VendorApplication> SubmitNew(
        Guid applicantUserId,
        string? businessName,
        string? businessNameAr,
        IEnumerable<ApplicationDocument>? documents,
        TimeProvider timeProvider)
    {
        Result<VendorApplication> draftResult = CreateDraft(applicantUserId, businessName, businessNameAr, timeProvider);
        if (draftResult.IsFailure)
        {
            return draftResult;
        }

        VendorApplication application = draftResult.Value;
        if (documents is not null)
        {
            foreach (ApplicationDocument document in documents)
            {
                Result addResult = application.AddOrReplaceDocument(document, timeProvider);
                if (addResult.IsFailure)
                {
                    return Result.Failure<VendorApplication>(addResult.Error);
                }
            }
        }

        Result submitResult = application.Submit(timeProvider);
        return submitResult.IsSuccess
            ? Result.Success(application)
            : Result.Failure<VendorApplication>(submitResult.Error);
    }

    public Result AddOrReplaceDocument(ApplicationDocument document, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status != ApplicationStatus.Draft)
        {
            return ApplicationErrors.CannotModifyAfterSubmission;
        }

        _documents.RemoveAll(existing => existing.Type == document.Type);
        _documents.Add(document);
        UpdatedAt = timeProvider.GetUtcNow();
        return Result.Success();
    }

    public Result Submit(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status != ApplicationStatus.Draft)
        {
            return ApplicationErrors.CannotModifyAfterSubmission;
        }

        HashSet<DocumentType> present = [.. _documents.Select(static doc => doc.Type)];
        List<DocumentType> missing = [.. MandatoryDocuments.Where(required => !present.Contains(required))];
        if (missing.Count > 0)
        {
            return ApplicationErrors.MissingMandatoryDocuments(missing);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Status = ApplicationStatus.Pending;
        SubmittedAt = now;
        UpdatedAt = now;

        RaiseDomainEvent(new VendorApplicationSubmittedDomainEvent(
            StronglyTypedId.NewGuid(timeProvider),
            now,
            Id,
            ApplicantUserId,
            BusinessName));

        return Result.Success();
    }

    public Result Approve(Guid reviewerUserId, StoreId storeId, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (reviewerUserId == Guid.Empty)
        {
            return ApplicationErrors.ReviewerRequired;
        }

        if (storeId is null)
        {
            return ApplicationErrors.StoreIdRequired;
        }

        if (Status == ApplicationStatus.Approved)
        {
            return ApplicationErrors.AlreadyApproved;
        }

        if (Status != ApplicationStatus.Pending)
        {
            return ApplicationErrors.NotPending;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Status = ApplicationStatus.Approved;
        ReviewedAt = now;
        ReviewedByUserId = reviewerUserId;
        ApprovedStoreId = storeId;
        UpdatedAt = now;

        RaiseDomainEvent(new VendorApprovedDomainEvent(
            StronglyTypedId.NewGuid(timeProvider),
            now,
            Id,
            storeId,
            ApplicantUserId,
            BusinessName));

        return Result.Success();
    }

    public Result Reject(Guid reviewerUserId, string? reason, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (reviewerUserId == Guid.Empty)
        {
            return ApplicationErrors.ReviewerRequired;
        }

        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > MaxRejectionReasonLength)
        {
            return ApplicationErrors.RejectionReasonRequired;
        }

        if (Status != ApplicationStatus.Pending)
        {
            return ApplicationErrors.NotPending;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        string trimmedReason = reason.Trim();
        Status = ApplicationStatus.Rejected;
        ReviewedAt = now;
        ReviewedByUserId = reviewerUserId;
        RejectionReason = trimmedReason;
        UpdatedAt = now;

        RaiseDomainEvent(new VendorRejectedDomainEvent(
            StronglyTypedId.NewGuid(timeProvider),
            now,
            Id,
            ApplicantUserId,
            trimmedReason));

        return Result.Success();
    }
}
