using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Vendors.Application.Applications.SubmitVendorApplication;

internal sealed record SubmitApplicationDocumentInput(
    string DocumentType,
    string FileName,
    string StorageKey,
    string ContentType);

internal sealed record SubmitVendorApplicationCommand(
    Guid ApplicantUserId,
    string BusinessName,
    string? BusinessNameAr,
    IReadOnlyList<SubmitApplicationDocumentInput> Documents) : ICommand<Guid>;
