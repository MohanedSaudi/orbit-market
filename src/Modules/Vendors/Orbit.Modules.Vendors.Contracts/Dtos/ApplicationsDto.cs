namespace Orbit.Modules.Vendors.Contracts.Dtos;

public sealed record ApplicationDocumentDto(
    string DocumentType,
    string FileName,
    string StorageKey,
    string ContentType,
    DateTimeOffset UploadedAt);

public sealed record VendorApplicationDto(
    Guid Id,
    Guid ApplicantUserId,
    string BusinessName,
    string? BusinessNameAr,
    string Status,
    IReadOnlyList<ApplicationDocumentDto> Documents,
    DateTimeOffset? SubmittedAt,
    DateTimeOffset? ReviewedAt,
    Guid? ReviewedByUserId,
    string? RejectionReason,
    Guid? ApprovedStoreId);
