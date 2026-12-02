namespace Orbit.Modules.Catalog.Application.Products.GetListingDetails;

internal interface IListingDetailsReadRepository
{
    Task<ListingDetailsDto?> GetByListingIdAsync(Guid listingId, CancellationToken cancellationToken);
}
