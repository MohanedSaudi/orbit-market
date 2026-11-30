namespace Orbit.Modules.Vendors.Presentation.Applications;

internal sealed record SubmitApplicationDocumentRequest(
    string DocumentType,
    string FileName,
    string StorageKey,
    string ContentType);

internal sealed record SubmitVendorApplicationRequest(
    string BusinessName,
    string? BusinessNameAr,
    IReadOnlyList<SubmitApplicationDocumentRequest>? Documents);

internal sealed record SubmitVendorApplicationResponse(Guid ApplicationId);
