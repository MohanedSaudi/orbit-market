using System.Globalization;
using System.Text;

namespace Orbit.Modules.Catalog.Application.Products.SearchListings;

internal enum ListingSortBy
{
    Relevance = 0,
    Newest = 1,
    PriceAsc = 2,
    PriceDesc = 3,
    RatingDesc = 4
}

internal sealed record ListingSearchCursor(
    ListingSortBy SortBy,
    long? IntSortValue,
    decimal? DecimalSortValue,
    DateTimeOffset? TimestampSortValue,
    Guid Id)
{
    private const string VersionPrefix = "v1";

    public static bool TryParseSortBy(string? raw, bool hasQuery, out ListingSortBy sortBy)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            sortBy = hasQuery ? ListingSortBy.Relevance : ListingSortBy.Newest;
            return true;
        }

        switch (raw.Trim().ToUpperInvariant())
        {
            case "RELEVANCE":
                sortBy = ListingSortBy.Relevance;
                return true;
            case "NEWEST":
                sortBy = ListingSortBy.Newest;
                return true;
            case "PRICE_ASC":
                sortBy = ListingSortBy.PriceAsc;
                return true;
            case "PRICE_DESC":
                sortBy = ListingSortBy.PriceDesc;
                return true;
            case "RATING_DESC":
                sortBy = ListingSortBy.RatingDesc;
                return true;
            default:
                sortBy = ListingSortBy.Newest;
                return false;
        }
    }

    public static string ToCanonicalSortName(ListingSortBy sortBy) => sortBy switch
    {
        ListingSortBy.Relevance => "relevance",
        ListingSortBy.Newest => "newest",
        ListingSortBy.PriceAsc => "price_asc",
        ListingSortBy.PriceDesc => "price_desc",
        ListingSortBy.RatingDesc => "rating_desc",
        _ => "newest"
    };

    public static string Encode(ListingSearchCursor cursor)
    {
        ArgumentNullException.ThrowIfNull(cursor);

        string sortValue = cursor.SortBy switch
        {
            ListingSortBy.Relevance or ListingSortBy.PriceAsc or ListingSortBy.PriceDesc =>
                (cursor.IntSortValue ?? 0L).ToString(CultureInfo.InvariantCulture),
            ListingSortBy.Newest =>
                (cursor.TimestampSortValue ?? DateTimeOffset.UnixEpoch).UtcTicks.ToString(CultureInfo.InvariantCulture),
            ListingSortBy.RatingDesc =>
                (cursor.DecimalSortValue ?? 0m).ToString("F2", CultureInfo.InvariantCulture),
            _ => throw new ArgumentOutOfRangeException(nameof(cursor))
        };

        string raw = $"{VersionPrefix}|{ToCanonicalSortName(cursor.SortBy)}|{sortValue}|{cursor.Id:N}";
        byte[] bytes = Encoding.UTF8.GetBytes(raw);
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    public static bool TryDecode(
        string? token,
        ListingSortBy expectedSortBy,
        out ListingSearchCursor? cursor)
    {
        cursor = null;
        if (string.IsNullOrWhiteSpace(token) || token.Length > 256)
        {
            return false;
        }

        string padded = token.Trim().Replace('-', '+').Replace('_', '/');
        int mod = padded.Length % 4;
        if (mod == 1)
        {
            return false;
        }

        if (mod > 0)
        {
            padded = padded.PadRight(padded.Length + (4 - mod), '=');
        }

        string decoded;
        try
        {
            byte[] bytes = Convert.FromBase64String(padded);
            decoded = Encoding.UTF8.GetString(bytes);
        }
        catch (FormatException)
        {
            return false;
        }

        string[] parts = decoded.Split('|');
        if (parts.Length != 4 || !string.Equals(parts[0], VersionPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        if (!TryParseSortBy(parts[1], hasQuery: false, out ListingSortBy parsedSort) || parsedSort != expectedSortBy)
        {
            return false;
        }

        if (!Guid.TryParseExact(parts[3], "N", out Guid id) || id == Guid.Empty)
        {
            return false;
        }

        switch (parsedSort)
        {
            case ListingSortBy.Relevance:
            case ListingSortBy.PriceAsc:
            case ListingSortBy.PriceDesc:
                if (!long.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out long intValue))
                {
                    return false;
                }

                cursor = new ListingSearchCursor(parsedSort, intValue, null, null, id);
                return true;

            case ListingSortBy.Newest:
                if (!long.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out long utcTicks)
                    || utcTicks < DateTimeOffset.MinValue.UtcTicks
                    || utcTicks > DateTimeOffset.MaxValue.UtcTicks)
                {
                    return false;
                }

                cursor = new ListingSearchCursor(parsedSort, null, null, new DateTimeOffset(utcTicks, TimeSpan.Zero), id);
                return true;

            case ListingSortBy.RatingDesc:
                if (!decimal.TryParse(parts[2], NumberStyles.Number, CultureInfo.InvariantCulture, out decimal decValue)
                    || decValue < 0m
                    || decValue > 5m)
                {
                    return false;
                }

                cursor = new ListingSearchCursor(parsedSort, null, decValue, null, id);
                return true;

            default:
                return false;
        }
    }
}
