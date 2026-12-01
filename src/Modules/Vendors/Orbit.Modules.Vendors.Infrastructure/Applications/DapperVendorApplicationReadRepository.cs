using System.Data.Common;

using Dapper;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Vendors.Application.Abstractions;
using Orbit.Modules.Vendors.Contracts.Dtos;

namespace Orbit.Modules.Vendors.Infrastructure.Applications;

internal sealed class DapperVendorApplicationReadRepository(
    IDbConnectionFactory connectionFactory) : IVendorApplicationReadRepository
{
    private const string GetByIdSql = """
        SELECT id AS Id,
               applicant_user_id AS ApplicantUserId,
               business_name AS BusinessName,
               business_name_ar AS BusinessNameAr,
               status AS Status,
               submitted_at AS SubmittedAt,
               reviewed_at AS ReviewedAt,
               reviewed_by_user_id AS ReviewedByUserId,
               rejection_reason AS RejectionReason,
               approved_store_id AS ApprovedStoreId
        FROM "vendors".vendor_applications
        WHERE id = @ApplicationId
        LIMIT 1;
        """;

    private const string ListPendingSql = """
        SELECT id AS Id,
               applicant_user_id AS ApplicantUserId,
               business_name AS BusinessName,
               business_name_ar AS BusinessNameAr,
               status AS Status,
               submitted_at AS SubmittedAt,
               reviewed_at AS ReviewedAt,
               reviewed_by_user_id AS ReviewedByUserId,
               rejection_reason AS RejectionReason,
               approved_store_id AS ApprovedStoreId
        FROM "vendors".vendor_applications
        WHERE status = 'Pending'
          AND (@CursorCreatedAt IS NULL
               OR created_at < @CursorCreatedAt
               OR (created_at = @CursorCreatedAt AND id < @CursorId))
        ORDER BY created_at DESC, id DESC
        LIMIT @Limit;
        """;

    private const string GetDocumentsByAppIdsSql = """
        SELECT vendor_application_id AS VendorApplicationId,
               document_type AS DocumentType,
               file_name AS FileName,
               storage_key AS StorageKey,
               content_type AS ContentType,
               uploaded_at AS UploadedAt
        FROM "vendors".application_documents
        WHERE vendor_application_id = ANY(@ApplicationIds)
        ORDER BY id;
        """;

    public async Task<VendorApplicationDto?> GetByIdAsync(Guid applicationId, CancellationToken cancellationToken)
    {
        if (applicationId == Guid.Empty)
        {
            return null;
        }

        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        ApplicationRow? row = await connection.QuerySingleOrDefaultAsync<ApplicationRow>(
            new CommandDefinition(
                commandText: GetByIdSql,
                parameters: new { ApplicationId = applicationId },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        if (row is null)
        {
            return null;
        }

        Dictionary<Guid, List<ApplicationDocumentDto>> docs = await LoadDocumentsAsync(
            connection,
            [row.Id],
            cancellationToken).ConfigureAwait(false);

        return MapDto(row, docs.GetValueOrDefault(row.Id));
    }

    public async Task<IReadOnlyList<VendorApplicationDto>> ListPendingAsync(
        int limit,
        DateTimeOffset? cursorCreatedAt,
        Guid? cursorId,
        CancellationToken cancellationToken)
    {
        int clampedLimit = Math.Clamp(limit, 1, 100);

        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        List<ApplicationRow> rows =
        [
            .. await connection.QueryAsync<ApplicationRow>(
                new CommandDefinition(
                    commandText: ListPendingSql,
                    parameters: new
                    {
                        Limit = clampedLimit,
                        CursorCreatedAt = cursorCreatedAt?.ToUniversalTime(),
                        CursorId = cursorId ?? Guid.Empty
                    },
                    cancellationToken: cancellationToken)).ConfigureAwait(false),
        ];

        if (rows.Count == 0)
        {
            return [];
        }

        Guid[] appIds = [.. rows.Select(static r => r.Id)];
        Dictionary<Guid, List<ApplicationDocumentDto>> docs = await LoadDocumentsAsync(
            connection,
            appIds,
            cancellationToken).ConfigureAwait(false);

        return [.. rows.Select(r => MapDto(r, docs.GetValueOrDefault(r.Id)))];
    }

    private static async Task<Dictionary<Guid, List<ApplicationDocumentDto>>> LoadDocumentsAsync(
        DbConnection connection,
        Guid[] applicationIds,
        CancellationToken cancellationToken)
    {
        IEnumerable<DocumentRow> rows = await connection.QueryAsync<DocumentRow>(
            new CommandDefinition(
                commandText: GetDocumentsByAppIdsSql,
                parameters: new { ApplicationIds = applicationIds },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        Dictionary<Guid, List<ApplicationDocumentDto>> byApp = [];
        foreach (DocumentRow doc in rows)
        {
            if (!byApp.TryGetValue(doc.VendorApplicationId, out List<ApplicationDocumentDto>? list))
            {
                list = [];
                byApp[doc.VendorApplicationId] = list;
            }

            list.Add(new ApplicationDocumentDto(
                doc.DocumentType,
                doc.FileName,
                doc.StorageKey,
                doc.ContentType,
                doc.UploadedAt));
        }

        return byApp;
    }

    private static VendorApplicationDto MapDto(ApplicationRow row, List<ApplicationDocumentDto>? documents) =>
        new(
            row.Id,
            row.ApplicantUserId,
            row.BusinessName,
            row.BusinessNameAr,
            row.Status,
            documents ?? [],
            row.SubmittedAt,
            row.ReviewedAt,
            row.ReviewedByUserId,
            row.RejectionReason,
            row.ApprovedStoreId);

    private sealed class ApplicationRow
    {
        public Guid Id { get; init; }

        public Guid ApplicantUserId { get; init; }

        public string BusinessName { get; init; } = string.Empty;

        public string? BusinessNameAr { get; init; }

        public string Status { get; init; } = string.Empty;

        public DateTimeOffset? SubmittedAt { get; init; }

        public DateTimeOffset? ReviewedAt { get; init; }

        public Guid? ReviewedByUserId { get; init; }

        public string? RejectionReason { get; init; }

        public Guid? ApprovedStoreId { get; init; }
    }

    private sealed class DocumentRow
    {
        public Guid VendorApplicationId { get; init; }

        public string DocumentType { get; init; } = string.Empty;

        public string FileName { get; init; } = string.Empty;

        public string StorageKey { get; init; } = string.Empty;

        public string ContentType { get; init; } = string.Empty;

        public DateTimeOffset UploadedAt { get; init; }
    }
}
