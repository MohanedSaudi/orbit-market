using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Pricing.Domain.Coupons;
using Orbit.Modules.Pricing.Infrastructure.Persistence;

namespace Orbit.Modules.Pricing.Infrastructure.Coupons;

internal sealed class CouponRepository(PricingDbContext dbContext) : ICouponRepository
{
    public Task<Coupon?> GetByIdAsync(CouponId couponId, CancellationToken cancellationToken) =>
        dbContext.Coupons.FirstOrDefaultAsync(c => c.Id == couponId, cancellationToken);

    public Task<Coupon?> GetByCodeAsync(Guid storeId, string normalizedCode, CancellationToken cancellationToken) =>
        dbContext.Coupons.FirstOrDefaultAsync(
            c => c.StoreId == storeId && c.Code == normalizedCode,
            cancellationToken);

    public void Add(Coupon coupon)
    {
        ArgumentNullException.ThrowIfNull(coupon);
        dbContext.Coupons.Add(coupon);
    }

    public Task<CouponRedemption?> GetRedemptionByIdAsync(
        CouponRedemptionId redemptionId,
        CancellationToken cancellationToken) =>
        dbContext.CouponRedemptions.FirstOrDefaultAsync(r => r.Id == redemptionId, cancellationToken);

    public Task<CouponRedemption?> GetRedemptionByOrderGroupAsync(
        CouponId couponId,
        Guid orderGroupId,
        CancellationToken cancellationToken) =>
        dbContext.CouponRedemptions.FirstOrDefaultAsync(
            r => r.CouponId == couponId && r.OrderGroupId == orderGroupId,
            cancellationToken);

    public async Task<IReadOnlyList<CouponRedemption>> GetActiveRedemptionsByOrderGroupAsync(
        Guid orderGroupId,
        Guid? storeId,
        CancellationToken cancellationToken)
    {
        IQueryable<CouponRedemption> query = dbContext.CouponRedemptions
            .Where(r => r.OrderGroupId == orderGroupId && r.Status == CouponRedemptionStatus.Redeemed);

        if (storeId.HasValue)
        {
            Guid targetStoreId = storeId.Value;
            query = query.Where(r => r.StoreId == targetStoreId);
        }

        return await query.ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    public void AddRedemption(CouponRedemption redemption)
    {
        ArgumentNullException.ThrowIfNull(redemption);
        dbContext.CouponRedemptions.Add(redemption);
    }
}
