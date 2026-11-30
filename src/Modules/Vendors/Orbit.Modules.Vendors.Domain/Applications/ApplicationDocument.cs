using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Vendors.Domain.Applications;

internal enum DocumentType
{
    CommercialRegistration = 0,
    TaxCard = 1,
    NationalId = 2,
    BankAccountProof = 3,
    Other = 4
}

internal sealed record ApplicationDocument
{
    public const int MaxFileNameLength = 255;
    public const int MaxStorageKeyLength = 512;
    public const int MaxContentTypeLength = 128;

    private ApplicationDocument()
    {
        FileName = string.Empty;
        StorageKey = string.Empty;
        ContentType = string.Empty;
    }

    private ApplicationDocument(
        DocumentType type,
        string fileName,
        string storageKey,
        string contentType,
        DateTimeOffset uploadedAt)
    {
        Type = type;
        FileName = fileName;
        StorageKey = storageKey;
        ContentType = contentType;
        UploadedAt = uploadedAt;
    }

    public DocumentType Type { get; private set; }

    public string FileName { get; private set; }

    public string StorageKey { get; private set; }

    public string ContentType { get; private set; }

    public DateTimeOffset UploadedAt { get; private set; }

    public static Result<ApplicationDocument> Create(
        DocumentType type,
        string? fileName,
        string? storageKey,
        string? contentType,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (string.IsNullOrWhiteSpace(fileName) || fileName.Trim().Length > MaxFileNameLength)
        {
            return ApplicationErrors.InvalidDocumentFileName;
        }

        if (string.IsNullOrWhiteSpace(storageKey) || storageKey.Trim().Length > MaxStorageKeyLength)
        {
            return ApplicationErrors.InvalidDocumentStorageKey;
        }

        if (string.IsNullOrWhiteSpace(contentType) || contentType.Trim().Length > MaxContentTypeLength)
        {
            return ApplicationErrors.InvalidDocumentContentType;
        }

        return Result.Success(new ApplicationDocument(
            type,
            fileName.Trim(),
            storageKey.Trim(),
            contentType.Trim(),
            timeProvider.GetUtcNow()));
    }
}
