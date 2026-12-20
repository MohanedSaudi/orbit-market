using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Npgsql;

using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Reviews.Contracts;
using Orbit.Modules.Reviews.Contracts.Dtos;
using Orbit.Modules.Reviews.Contracts.IntegrationEvents;
using Orbit.Modules.Reviews.GetRatingSummary;
using Orbit.Modules.Reviews.ListPendingReviews;
using Orbit.Modules.Reviews.ListProductReviews;
using Orbit.Modules.Reviews.Persistence;

namespace Orbit.Modules.Reviews;

internal sealed class ReviewsApi(IRatingSummaryReader ratingSummaryReader) : IReviewsApi
{
    public Task<ProductRatingSummaryDto> GetProductRatingSummaryAsync(
        Guid productId,
        CancellationToken cancellationToken)
        => ratingSummaryReader.GetSummaryAsync(productId, cancellationToken);
}

internal interface IReviewsUnitOfWork : IUnitOfWork;

internal sealed class ReviewsUnitOfWork(ReviewsDbContext dbContext) : IReviewsUnitOfWork
{
    private readonly EfUnitOfWork<ReviewsDbContext> _inner = new(dbContext);

    public Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken)
        => _inner.BeginTransactionAsync(cancellationToken);
}

public static class ReviewsModule
{
    public const string ModuleName = "reviews";
    public const string SchemaName = ReviewsDbContext.SchemaName;

    public static IServiceCollection AddReviewsModule(
        this IServiceCollection services,
        string connectionString,
        IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        _ = configuration;

        services.TryAddSingleton(TimeProvider.System);

        services.AddDbContext<ReviewsDbContext>(options =>
            options.UseNpgsql(
                connectionString,
                npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", ReviewsDbContext.SchemaName)));

        services.TryAddSingleton<IDbConnectionFactory>(_ =>
            new NpgsqlConnectionFactory(NpgsqlDataSource.Create(connectionString), ownsDataSources: true));

        services.AddScoped<IReviewsUnitOfWork, ReviewsUnitOfWork>();
        services.AddModuleUnitOfWork<ReviewsDbContext, IReviewsUnitOfWork>();

        services.AddScoped<IReviewsRepository, ReviewsRepository>();
        services.AddScoped<IProductReviewsReader, DapperProductReviewsReader>();
        services.AddScoped<IPendingReviewsReader, DapperPendingReviewsReader>();
        services.AddScoped<IRatingSummaryReader, DapperRatingSummaryReader>();
        services.AddScoped<IReviewsApi, ReviewsApi>();

        services.AddOrbitDispatcher(options =>
            options.RegisterServicesFromAssemblyContaining<ReviewsDbContext>());

        services.AddOpenTelemetry()
            .WithTracing(tracing => tracing.AddSource(ReviewsTelemetry.SourceName))
            .WithMetrics(metrics => metrics.AddMeter(ReviewsTelemetry.SourceName));

        return services;
    }

    public static IntegrationEventTypeRegistry RegisterReviewsIntegrationEvents(
        this IntegrationEventTypeRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        RegisterIfAbsent<ReviewSubmittedIntegrationEvent>(registry, ReviewEventTypes.ReviewSubmitted, version: 1);
        RegisterIfAbsent<ReviewPublishedIntegrationEvent>(registry, ReviewEventTypes.ReviewPublished, version: 1);
        RegisterIfAbsent<ReviewRejectedIntegrationEvent>(registry, ReviewEventTypes.ReviewRejected, version: 1);

        return registry;
    }

    internal static void RegisterIfAbsent<TEvent>(
        IntegrationEventTypeRegistry registry,
        string eventType,
        int version)
        where TEvent : class
    {
        if (!registry.TryResolve(eventType, version, out _))
        {
            registry.Register<TEvent>(eventType, version);
        }
    }
}
