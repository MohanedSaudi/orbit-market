using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Catalog.Domain.Products;

internal sealed class Variant : Entity<VariantId>
{
    public const int MaxSkuLength = 64;

    private Dictionary<string, string> _attributes = new(StringComparer.Ordinal);

    private Variant()
    {
        ProductId = null!;
        Sku = string.Empty;
        Title = LocalizedText.Empty;
    }

    private Variant(
        VariantId id,
        ProductId productId,
        string sku,
        LocalizedText title,
        Dictionary<string, string> attributes,
        DateTimeOffset createdAt)
        : base(id)
    {
        ProductId = productId;
        Sku = sku;
        Title = title;
        _attributes = attributes;
        IsActive = true;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
    }

    public ProductId ProductId { get; private set; }

    public string Sku { get; private set; }

    public LocalizedText Title { get; private set; }

    public IReadOnlyDictionary<string, string> Attributes => _attributes;

    public bool IsActive { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Result<Variant> Create(
        ProductId productId,
        string? sku,
        LocalizedText? title,
        IReadOnlyDictionary<string, string>? attributes,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(productId);
        ArgumentNullException.ThrowIfNull(timeProvider);

        Result<string> skuResult = NormalizeSku(sku);
        if (skuResult.IsFailure)
        {
            return Result.Failure<Variant>(skuResult.Error);
        }

        if (title is null || !title.IsComplete)
        {
            return ProductErrors.VariantTitleRequired;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        return Result.Success(new Variant(
            VariantId.New(timeProvider),
            productId,
            skuResult.Value,
            title,
            NormalizeAttributes(attributes),
            now));
    }

    public Result Update(
        string? sku,
        LocalizedText? title,
        IReadOnlyDictionary<string, string>? attributes,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        Result<string> skuResult = NormalizeSku(sku);
        if (skuResult.IsFailure)
        {
            return skuResult;
        }

        if (title is null || !title.IsComplete)
        {
            return ProductErrors.VariantTitleRequired;
        }

        Sku = skuResult.Value;
        Title = title;
        _attributes = NormalizeAttributes(attributes);
        UpdatedAt = timeProvider.GetUtcNow();
        return Result.Success();
    }

    public void Deactivate(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        IsActive = false;
        UpdatedAt = timeProvider.GetUtcNow();
    }

    public void Activate(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        IsActive = true;
        UpdatedAt = timeProvider.GetUtcNow();
    }

    internal static Result<string> NormalizeSku(string? sku)
    {
        if (string.IsNullOrWhiteSpace(sku))
        {
            return ProductErrors.VariantSkuRequired;
        }

        string trimmed = sku.Trim();
        return trimmed.Length > MaxSkuLength
            ? ProductErrors.VariantSkuRequired
            : Result.Success(trimmed);
    }

    internal static Dictionary<string, string> NormalizeAttributes(IReadOnlyDictionary<string, string>? attributes)
    {
        Dictionary<string, string> normalized = new(StringComparer.Ordinal);
        if (attributes is null)
        {
            return normalized;
        }

        foreach ((string key, string value) in attributes)
        {
            if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            normalized[key.Trim().ToLowerInvariant()] = value.Trim();
        }

        return normalized;
    }
}
