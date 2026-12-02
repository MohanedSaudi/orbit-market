using System.Data.Common;

using Dapper;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Ordering.Application.Carts.GetCart;
using Orbit.Modules.Ordering.Contracts.Dtos;

namespace Orbit.Modules.Ordering.Infrastructure.Carts;

internal sealed class DapperCartReadRepository(
    IDbConnectionFactory connectionFactory) : ICartReadRepository
{
    private const string GetActiveByBuyerSql = """
        SELECT c.id AS CartId,
               c.buyer_id AS BuyerId,
               c.guest_token AS GuestToken,
               c.status AS Status,
               c.expires_at AS ExpiresAt
        FROM ordering.carts c
        WHERE c.buyer_id = @BuyerId
          AND c.status = 'Active'
          AND c.expires_at > @NowUtc
        LIMIT 1;
        """;

    private const string GetActiveByGuestSql = """
        SELECT c.id AS CartId,
               c.buyer_id AS BuyerId,
               c.guest_token AS GuestToken,
               c.status AS Status,
               c.expires_at AS ExpiresAt
        FROM ordering.carts c
        WHERE c.guest_token = @GuestToken
          AND c.status = 'Active'
          AND c.expires_at > @NowUtc
        LIMIT 1;
        """;

    private const string GetItemsByCartIdSql = """
        SELECT ci.id AS CartItemId,
               ci.sku_id AS SkuId,
               ci.store_id AS StoreId,
               ci.quantity AS Quantity
        FROM ordering.cart_items ci
        WHERE ci.cart_id = @CartId
        ORDER BY ci.added_at ASC, ci.id ASC;
        """;

    public async Task<CartDto?> GetActiveByBuyerIdAsync(
        Guid buyerId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        if (buyerId == Guid.Empty)
        {
            return null;
        }

        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        CartRow? cart = await connection.QuerySingleOrDefaultAsync<CartRow>(
            new CommandDefinition(
                commandText: GetActiveByBuyerSql,
                parameters: new { BuyerId = buyerId, NowUtc = nowUtc.ToUniversalTime() },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return cart is null ? null : await LoadWithItemsAsync(connection, cart, cancellationToken).ConfigureAwait(false);
    }

    public async Task<CartDto?> GetActiveByGuestTokenAsync(
        string guestToken,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(guestToken))
        {
            return null;
        }

        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        CartRow? cart = await connection.QuerySingleOrDefaultAsync<CartRow>(
            new CommandDefinition(
                commandText: GetActiveByGuestSql,
                parameters: new { GuestToken = guestToken.Trim(), NowUtc = nowUtc.ToUniversalTime() },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return cart is null ? null : await LoadWithItemsAsync(connection, cart, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<CartDto> LoadWithItemsAsync(
        DbConnection connection,
        CartRow cart,
        CancellationToken cancellationToken)
    {
        IEnumerable<CartItemRow> items = await connection.QueryAsync<CartItemRow>(
            new CommandDefinition(
                commandText: GetItemsByCartIdSql,
                parameters: new { cart.CartId },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return new CartDto(
            cart.CartId,
            cart.BuyerId,
            cart.GuestToken,
            cart.Status,
            cart.ExpiresAt,
            [.. items.Select(static i => new CartItemDto(i.CartItemId, i.SkuId, i.StoreId, i.Quantity))]);
    }

    private sealed class CartRow
    {
        public Guid CartId { get; init; }
        public Guid? BuyerId { get; init; }
        public string? GuestToken { get; init; }
        public string Status { get; init; } = string.Empty;
        public DateTimeOffset ExpiresAt { get; init; }
    }

    private sealed class CartItemRow
    {
        public Guid CartItemId { get; init; }
        public Guid SkuId { get; init; }
        public Guid StoreId { get; init; }
        public int Quantity { get; init; }
    }
}
