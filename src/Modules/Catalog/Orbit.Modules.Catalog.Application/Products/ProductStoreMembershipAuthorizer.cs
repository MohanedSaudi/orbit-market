using Orbit.BuildingBlocks.Application.Authorization;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Application.Products.CreateProductDraft;
using Orbit.Modules.Catalog.Application.Products.ListVendorProducts;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Catalog.Application.Products;

internal sealed class ProductStoreMembershipAuthorizer(
    IVendorsApi vendorsApi)
    : IRequestAuthorizer<CreateProductDraftCommand>,
      IRequestAuthorizer<ListVendorProductsQuery>
{
    public Task<Result> AuthorizeAsync(CreateProductDraftCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return AuthorizeStoreMemberAsync(request.StoreId, request.ActorUserId, allowElevated: false, cancellationToken);
    }

    public Task<Result> AuthorizeAsync(ListVendorProductsQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return AuthorizeStoreMemberAsync(
            request.StoreId,
            request.ActorUserId,
            request.IsModeratorOrAdmin,
            cancellationToken);
    }

    private async Task<Result> AuthorizeStoreMemberAsync(
        Guid storeId,
        Guid actorUserId,
        bool allowElevated,
        CancellationToken cancellationToken)
    {
        if (allowElevated)
        {
            return Result.Success();
        }

        // Let FluentValidation produce 400 Bad Request for empty identifiers rather than 403 Forbidden.
        if (storeId == Guid.Empty || actorUserId == Guid.Empty)
        {
            return Result.Success();
        }

        bool isMember = await vendorsApi
            .IsStoreMemberAsync(storeId, actorUserId, cancellationToken)
            .ConfigureAwait(false);

        return isMember ? Result.Success() : ProductUseCaseErrors.UnauthorizedStoreAction;
    }
}
