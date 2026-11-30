namespace Orbit.Modules.Vendors.Domain.Applications;

internal interface IVendorApplicationRepository
{
    Task<VendorApplication?> GetByIdAsync(VendorApplicationId id, CancellationToken cancellationToken);

    Task<bool> HasActiveApplicationForApplicantAsync(Guid applicantUserId, CancellationToken cancellationToken);

    Task AddAsync(VendorApplication application, CancellationToken cancellationToken);
}
