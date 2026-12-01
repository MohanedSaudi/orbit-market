using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Vendors.Domain.Applications;
using Orbit.Modules.Vendors.Infrastructure.Persistence;

namespace Orbit.Modules.Vendors.Infrastructure.Applications;

internal sealed class VendorApplicationRepository(VendorsDbContext dbContext) : IVendorApplicationRepository
{
    public Task<VendorApplication?> GetByIdAsync(VendorApplicationId id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);
        return dbContext.VendorApplications
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
    }

    public Task<bool> HasActiveApplicationForApplicantAsync(Guid applicantUserId, CancellationToken cancellationToken) =>
        dbContext.VendorApplications.AnyAsync(
            x => x.ApplicantUserId == applicantUserId &&
                 (x.Status == ApplicationStatus.Draft ||
                  x.Status == ApplicationStatus.Pending ||
                  x.Status == ApplicationStatus.Approved),
            cancellationToken);

    public async Task AddAsync(VendorApplication application, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(application);
        await dbContext.VendorApplications.AddAsync(application, cancellationToken).ConfigureAwait(false);
    }
}
