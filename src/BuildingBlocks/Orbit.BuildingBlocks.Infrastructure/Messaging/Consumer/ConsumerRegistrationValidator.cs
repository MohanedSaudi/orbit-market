using Orbit.BuildingBlocks.Infrastructure.Persistence;

namespace Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;

/// <summary>
/// Fail-fast startup validator enforcing single transaction ownership and Model A inbox deduplication invariants
/// across all registered consumer queues.
/// </summary>
public static class ConsumerRegistrationValidator
{
    public static void Validate(
        RabbitMqConsumerOptions options,
        IReadOnlyCollection<ConsumerQueueRegistration> registrations)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(registrations);
        options.Validate();

        if (registrations.Count == 0)
        {
            throw new InvalidOperationException("At least one ConsumerQueueRegistration must be configured.");
        }

        HashSet<string> seenQueues = new(StringComparer.Ordinal);
        Dictionary<string, List<ConsumerQueueRegistration>> bySchema = new(StringComparer.Ordinal);

        foreach (ConsumerQueueRegistration reg in registrations)
        {
            ArgumentNullException.ThrowIfNull(reg);

            if (!seenQueues.Add(reg.QueueName))
            {
                throw new InvalidOperationException(
                    $"Duplicate consumer queue registration '{reg.QueueName}'. Each queue must be registered once.");
            }

            ValidateSingleRegistration(reg);

            if (!bySchema.TryGetValue(reg.Schema, out List<ConsumerQueueRegistration>? schemaList))
            {
                schemaList = [];
                bySchema[reg.Schema] = schemaList;
            }

            schemaList.Add(reg);
        }

        foreach ((string schema, List<ConsumerQueueRegistration> schemaRegs) in bySchema)
        {
            ValidateSchemaGroup(schema, schemaRegs);
        }
    }

    private static void ValidateSingleRegistration(ConsumerQueueRegistration reg)
    {
        if (reg.TransactionMode == ConsumerTransactionMode.EfCore)
        {
            if (reg.DbContextType is null || !typeof(ModuleDbContextBase).IsAssignableFrom(reg.DbContextType) || reg.DbContextType.IsAbstract)
            {
                throw new InvalidOperationException(
                    $"Consumer queue '{reg.QueueName}' uses EfCore mode and must specify a concrete ModuleDbContextBase type.");
            }

            if (reg.ConnectionFactory is not null)
            {
                throw new InvalidOperationException(
                    $"Consumer queue '{reg.QueueName}' uses EfCore mode and cannot also configure an independent IDbConnectionFactory.");
            }
        }
        else if (reg.DbContextType is not null)
        {
            throw new InvalidOperationException(
                $"Consumer queue '{reg.QueueName}' uses Dapper mode and cannot specify a DbContextType.");
        }

        if (reg.PrefetchCountOverride is { } prefetch && prefetch is < 1 or > 1000)
        {
            throw new ArgumentOutOfRangeException(nameof(reg), $"PrefetchCountOverride for '{reg.QueueName}' must be between 1 and 1000.");
        }

        if (reg.MaxConcurrencyOverride is { } concurrency && concurrency is < 1 or > 128)
        {
            throw new ArgumentOutOfRangeException(nameof(reg), $"MaxConcurrencyOverride for '{reg.QueueName}' must be between 1 and 128.");
        }

        if (reg.RetryStagesOverride is not null)
        {
            RabbitMqConsumerOptions.ValidateRetryStages(reg.RetryStagesOverride, nameof(reg.RetryStagesOverride));
        }
    }

    private static void ValidateSchemaGroup(string schema, List<ConsumerQueueRegistration> schemaRegs)
    {
        ConsumerQueueRegistration baseline = schemaRegs[0];

        for (int i = 1; i < schemaRegs.Count; i++)
        {
            ConsumerQueueRegistration current = schemaRegs[i];

            if (!string.Equals(baseline.ConsumerModule, current.ConsumerModule, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Schema '{schema}' is bound to conflicting consumer modules '{baseline.ConsumerModule}' and '{current.ConsumerModule}'.");
            }

            if (baseline.TransactionMode != current.TransactionMode || baseline.DbContextType != current.DbContextType)
            {
                throw new InvalidOperationException(
                    $"Schema '{schema}' mixes incompatible transaction modes or DbContext types between queues '{baseline.QueueName}' and '{current.QueueName}'.");
            }
        }

        // Model A inbox uniqueness is PRIMARY KEY (event_id) per schema.
        // Multiple queues on the same schema are only valid if their event bindings are provably disjoint.
        for (int i = 0; i < schemaRegs.Count; i++)
        {
            for (int j = i + 1; j < schemaRegs.Count; j++)
            {
                ConsumerQueueRegistration a = schemaRegs[i];
                ConsumerQueueRegistration b = schemaRegs[j];

                bool couldShareExchange = a.PublisherModule is null
                    || b.PublisherModule is null
                    || string.Equals(a.PublisherModule, b.PublisherModule, StringComparison.Ordinal);

                if (!couldShareExchange)
                {
                    continue;
                }

                foreach (string keyA in a.RoutingKeys)
                {
                    foreach (string keyB in b.RoutingKeys)
                    {
                        if (AmqpTopicPatternMatcher.PatternsOverlap(keyA, keyB))
                        {
                            throw new InvalidOperationException(
                                $"Conflicting inbox deduplication boundary on schema '{schema}': queues '{a.QueueName}' ('{keyA}') and '{b.QueueName}' ('{keyB}') " +
                                "have overlapping event bindings sharing the same inbox_messages PRIMARY KEY (event_id). " +
                                "Under Model A, consolidate handlers for overlapping events onto a single module queue or bind disjoint publisher/event routing keys.");
                        }
                    }
                }
            }
        }
    }
}
