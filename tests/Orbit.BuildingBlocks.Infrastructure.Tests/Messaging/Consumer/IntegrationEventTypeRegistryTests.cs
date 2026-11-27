using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;

namespace Orbit.BuildingBlocks.Infrastructure.Tests.Messaging.Consumer;

public sealed class IntegrationEventTypeRegistryTests
{
    [Fact]
    public void RegisterAndResolve_StableEventNameAndVersions_ReturnsExpectedClrTypes()
    {
        var registry = new IntegrationEventTypeRegistry();
        registry.Register<TestOrderGroupPlacedEvent>("ordering.order-group-placed", version: 1);
        registry.Register<TestOrderGroupPlacedEventV2>("ordering.order-group-placed", version: 2);

        Assert.True(registry.IsKnownEventType("ordering.order-group-placed"));
        Assert.False(registry.IsKnownEventType("ordering.unknown-event"));

        Assert.True(registry.TryResolve("ordering.order-group-placed", 1, out Type? v1Type));
        Assert.Equal(typeof(TestOrderGroupPlacedEvent), v1Type);

        Assert.True(registry.TryResolve("ordering.order-group-placed", 2, out Type? v2Type));
        Assert.Equal(typeof(TestOrderGroupPlacedEventV2), v2Type);

        Assert.False(registry.TryResolve("ordering.order-group-placed", 3, out Type? v3Type));
        Assert.Null(v3Type);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Orbit.Modules.Ordering.OrderPlaced")]
    [InlineData("Orbit.Modules.Ordering.OrderPlaced, Orbit.Modules.Ordering.Contracts")]
    [InlineData("ordering.OrderPlaced")]
    [InlineData("ordering.order_placed`1")]
    [InlineData("singleword")]
    public void Register_RejectsClrTypeNamesAndMalformedEventNames(string invalidEventType)
    {
        var registry = new IntegrationEventTypeRegistry();

        Assert.Throws<ArgumentException>(() =>
            registry.Register<TestOrderGroupPlacedEvent>(invalidEventType, version: 1));
    }

    [Fact]
    public void Register_DuplicateOrConflictingRegistration_ThrowsInvalidOperationException()
    {
        var registry = new IntegrationEventTypeRegistry();
        registry.Register<TestOrderGroupPlacedEvent>("ordering.order-group-placed", version: 1);

        Assert.Throws<InvalidOperationException>(() =>
            registry.Register<TestOrderGroupPlacedEvent>("ordering.order-group-placed", version: 1));

        Assert.Throws<InvalidOperationException>(() =>
            registry.Register<TestOrderGroupPlacedEventV2>("ordering.order-group-placed", version: 1));
    }

    [Fact]
    public void TryResolve_UnregisteredClrFullName_ReturnsFalseWithoutReflectionActivation()
    {
        var registry = new IntegrationEventTypeRegistry();
        registry.Register<TestOrderGroupPlacedEvent>("ordering.order-group-placed", version: 1);

        string clrName = typeof(TestOrderGroupPlacedEvent).FullName!;
        string aqn = typeof(TestOrderGroupPlacedEvent).AssemblyQualifiedName!;

        Assert.False(registry.TryResolve(clrName, 1, out _));
        Assert.False(registry.TryResolve(aqn, 1, out _));
    }

    [Fact]
    public void ConsumerRegistrationValidator_AllowsDisjointQueuesSharingSchema()
    {
        var options = new RabbitMqConsumerOptions();
        ConsumerQueueRegistration[] registrations =
        [
            ConsumerQueueRegistration.ForDapper(
                queueName: "payments.on-ordering",
                consumerModule: "payments",
                schema: "payments",
                publisherModule: "ordering",
                routingKeys: ["ordering.order-group-placed", "ordering.order-cancelled"]),
            ConsumerQueueRegistration.ForDapper(
                queueName: "payments.on-fulfillment",
                consumerModule: "payments",
                schema: "payments",
                publisherModule: "fulfillment",
                routingKeys: ["fulfillment.shipment-created"])
        ];

        ConsumerRegistrationValidator.Validate(options, registrations);
    }

    [Theory]
    [InlineData("ordering.order-group-placed", "ordering.order-group-placed")]
    [InlineData("ordering.*", "ordering.order-group-placed")]
    [InlineData("ordering.#", "ordering.orders.placed")]
    [InlineData("#", "ordering.order-group-placed")]
    [InlineData("*.order-placed", "ordering.*")]
    public void ConsumerRegistrationValidator_RejectsOverlappingBindingsSharingSameSchema(
        string routingKeyA,
        string routingKeyB)
    {
        var options = new RabbitMqConsumerOptions();
        ConsumerQueueRegistration[] registrations =
        [
            ConsumerQueueRegistration.ForDapper(
                queueName: "payments.consumer-a",
                consumerModule: "payments",
                schema: "payments",
                publisherModule: "ordering",
                routingKeys: [routingKeyA]),
            ConsumerQueueRegistration.ForDapper(
                queueName: "payments.consumer-b",
                consumerModule: "payments",
                schema: "payments",
                publisherModule: "ordering",
                routingKeys: [routingKeyB])
        ];

        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() =>
            ConsumerRegistrationValidator.Validate(options, registrations));

        Assert.Contains("inbox", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ConsumerRegistrationValidator_AllowsSameEventAcrossIndependentModuleSchemas()
    {
        var options = new RabbitMqConsumerOptions();
        ConsumerQueueRegistration[] registrations =
        [
            ConsumerQueueRegistration.ForDapper(
                queueName: "inventory.on-ordering",
                consumerModule: "inventory",
                schema: "inventory",
                publisherModule: "ordering",
                routingKeys: ["ordering.order-group-placed"]),
            ConsumerQueueRegistration.ForDapper(
                queueName: "reporting.on-ordering",
                consumerModule: "reporting",
                schema: "reporting",
                publisherModule: "ordering",
                routingKeys: ["ordering.order-group-placed"])
        ];

        ConsumerRegistrationValidator.Validate(options, registrations);
    }

    [Fact]
    public void ConsumerRegistrationValidator_RejectsMixedTransactionModesOnSameSchema()
    {
        var options = new RabbitMqConsumerOptions();
        ConsumerQueueRegistration[] registrations =
        [
            ConsumerQueueRegistration.ForEfCore<ConsumerTestDbContext>(
                queueName: "payments.on-ordering",
                consumerModule: "payments",
                schema: "payments",
                publisherModule: "ordering",
                routingKeys: ["ordering.order-group-placed"]),
            ConsumerQueueRegistration.ForDapper(
                queueName: "payments.on-fulfillment",
                consumerModule: "payments",
                schema: "payments",
                publisherModule: "fulfillment",
                routingKeys: ["fulfillment.shipment-created"])
        ];

        Assert.Throws<InvalidOperationException>(() =>
            ConsumerRegistrationValidator.Validate(options, registrations));
    }

    [Fact]
    public void ConsumerRegistrationValidator_RejectsDuplicateQueueNames()
    {
        var options = new RabbitMqConsumerOptions();
        ConsumerQueueRegistration[] registrations =
        [
            ConsumerQueueRegistration.ForDapper("payments.q1", "payments", "payments", "ordering", ["ordering.a"]),
            ConsumerQueueRegistration.ForDapper("payments.q1", "payments", "payments", "fulfillment", ["fulfillment.b"])
        ];

        Assert.Throws<InvalidOperationException>(() =>
            ConsumerRegistrationValidator.Validate(options, registrations));
    }

    [Fact]
    public void ConsumerTransactionAccessor_DoesNotExposeRawDbConnectionOrDbTransaction()
    {
        Type iface = typeof(IConsumerTransactionAccessor);
        foreach (System.Reflection.PropertyInfo prop in iface.GetProperties())
        {
            Assert.False(typeof(System.Data.IDbConnection).IsAssignableFrom(prop.PropertyType));
            Assert.False(typeof(System.Data.IDbTransaction).IsAssignableFrom(prop.PropertyType));
        }

        foreach (System.Reflection.MethodInfo method in iface.GetMethods())
        {
            Assert.False(typeof(System.Data.IDbConnection).IsAssignableFrom(method.ReturnType));
            Assert.False(typeof(System.Data.IDbTransaction).IsAssignableFrom(method.ReturnType));
            Assert.DoesNotContain("Commit", method.Name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Rollback", method.Name, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void RabbitMqConsumerOptions_RejectsNonFiveRetryStageSchedule()
    {
        var tooFew = new RabbitMqConsumerOptions
        {
            RetryStages = [new(".retry.1s", TimeSpan.FromMilliseconds(50))]
        };

        Assert.Throws<ArgumentException>(() => tooFew.Validate());
    }
}
