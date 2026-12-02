using FluentValidation;

using Orbit.Modules.Catalog.Domain.Products;

namespace Orbit.Modules.Catalog.Application.Products.SearchListings;

internal sealed class SearchListingsQueryValidator : AbstractValidator<SearchListingsQuery>
{
    public const int MaxPageSize = 100;
    public const int MaxQueryLength = 200;

    public SearchListingsQueryValidator()
    {
        RuleFor(x => x.PageSize)
            .InclusiveBetween(1, MaxPageSize)
            .WithErrorCode("Catalog.Search.InvalidPageSize")
            .WithMessage($"Page size must be between 1 and {MaxPageSize}.");

        RuleFor(x => x.Query)
            .MaximumLength(MaxQueryLength)
            .When(x => x.Query is not null)
            .WithErrorCode("Catalog.Search.QueryTooLong");

        RuleFor(x => x.Brand)
            .MaximumLength(Product.MaxBrandLength)
            .When(x => x.Brand is not null)
            .WithErrorCode("Catalog.Search.BrandTooLong");

        RuleFor(x => x.MinPriceMinor)
            .GreaterThanOrEqualTo(0)
            .When(x => x.MinPriceMinor.HasValue)
            .WithErrorCode("Catalog.Search.InvalidPriceRange");

        RuleFor(x => x.MaxPriceMinor)
            .GreaterThanOrEqualTo(0)
            .When(x => x.MaxPriceMinor.HasValue)
            .WithErrorCode("Catalog.Search.InvalidPriceRange");

        RuleFor(x => x)
            .Must(x => !x.MinPriceMinor.HasValue || !x.MaxPriceMinor.HasValue || x.MinPriceMinor.Value <= x.MaxPriceMinor.Value)
            .WithErrorCode("Catalog.Search.InvalidPriceRange")
            .WithMessage("minPriceMinor cannot exceed maxPriceMinor.");

        RuleFor(x => x.MinRating)
            .InclusiveBetween(0m, 5m)
            .When(x => x.MinRating.HasValue)
            .WithErrorCode("Catalog.Search.InvalidRatingFilter");

        RuleFor(x => x)
            .Must(x => ListingSearchCursor.TryParseSortBy(x.SortBy, !string.IsNullOrEmpty(x.NormalizedQuery), out _))
            .When(x => !string.IsNullOrWhiteSpace(x.SortBy))
            .WithErrorCode("Catalog.Search.InvalidSortBy")
            .WithMessage("SortBy must be one of: relevance, newest, price_asc, price_desc, rating_desc.");

        RuleFor(x => x)
            .Must(HasValidCursor)
            .When(x => !string.IsNullOrWhiteSpace(x.Cursor))
            .WithErrorCode("Catalog.Search.InvalidCursor")
            .WithMessage("Cursor is malformed or does not match the active sort order.");
    }

    private static bool HasValidCursor(SearchListingsQuery query)
    {
        bool hasQuery = !string.IsNullOrEmpty(query.NormalizedQuery);
        if (!ListingSearchCursor.TryParseSortBy(query.SortBy, hasQuery, out ListingSortBy resolvedSort))
        {
            return false;
        }

        return ListingSearchCursor.TryDecode(query.Cursor, resolvedSort, out _);
    }
}
