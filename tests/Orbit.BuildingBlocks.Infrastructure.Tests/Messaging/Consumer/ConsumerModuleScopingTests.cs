using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;

namespace Orbit.BuildingBlocks.Infrastructure.Tests.Messaging.Consumer
{
    public sealed class ConsumerModuleScopingTests
    {
        [Fact]
        public async Task DispatchHandlersForModule_InvokesOnlyOwningModuleHandler_WhenMultipleModulesSubscribeToSameEvent()
        {
            var services = new ServiceCollection();
            var tracker = new InvocationTracker();
            services.AddSingleton(tracker);
            services.AddScoped<IIntegrationEventHandler<SharedOrderCancelledEvent>, global::Orbit.Modules.Inventory.FakeInventoryHandler>();
            services.AddScoped<IIntegrationEventHandler<SharedOrderCancelledEvent>, global::Orbit.Modules.Payments.FakePaymentsHandler>();
            services.AddScoped<IIntegrationEventHandler<SharedOrderCancelledEvent>, NonModuleHostHandler>();

            await using ServiceProvider root = services.BuildServiceProvider();
            await using AsyncServiceScope scope = root.CreateAsyncScope();

            var envelope = IntegrationEventEnvelope.Create(
                Guid.CreateVersion7(),
                "ordering.order-cancelled",
                1,
                DateTimeOffset.UtcNow,
                null,
                null,
                null,
                Guid.CreateVersion7().ToString("D"),
                1,
                "{}");

            int invoked = await RabbitMqConsumerHost.DispatchHandlersForModuleAsync<SharedOrderCancelledEvent>(
                scope.ServiceProvider,
                "payments",
                envelope,
                new SharedOrderCancelledEvent(Guid.CreateVersion7()),
                retryCount: 0,
                traceParent: null,
                CancellationToken.None);

            Assert.Equal(2, invoked);
            Assert.Contains("payments", tracker.Modules);
            Assert.Contains("host", tracker.Modules);
            Assert.DoesNotContain("inventory", tracker.Modules);
        }

        [Fact]
        public void IsHandlerOwnedByModule_DistinguishesModulesAndAllowsHostHandlers()
        {
            Assert.True(RabbitMqConsumerHost.IsHandlerOwnedByModule(typeof(global::Orbit.Modules.Inventory.FakeInventoryHandler), "inventory"));
            Assert.False(RabbitMqConsumerHost.IsHandlerOwnedByModule(typeof(global::Orbit.Modules.Inventory.FakeInventoryHandler), "payments"));
            Assert.True(RabbitMqConsumerHost.IsHandlerOwnedByModule(typeof(NonModuleHostHandler), "payments"));
        }

        public sealed record SharedOrderCancelledEvent(Guid OrderGroupId);

        public sealed class InvocationTracker
        {
            public List<string> Modules { get; } = [];
        }

        private sealed class NonModuleHostHandler(InvocationTracker tracker) : IIntegrationEventHandler<SharedOrderCancelledEvent>
        {
            public Task HandleAsync(ConsumeContext<SharedOrderCancelledEvent> context, CancellationToken cancellationToken)
            {
                tracker.Modules.Add("host");
                return Task.CompletedTask;
            }
        }
    }
}

#pragma warning disable IDE0130 // Intentional cross-module namespaces to verify module-scoped consumer dispatch.
namespace Orbit.Modules.Inventory
{
    using Orbit.BuildingBlocks.Application.Messaging;
    using Orbit.BuildingBlocks.Infrastructure.Tests.Messaging.Consumer;

    internal sealed class FakeInventoryHandler(ConsumerModuleScopingTests.InvocationTracker tracker)
        : IIntegrationEventHandler<ConsumerModuleScopingTests.SharedOrderCancelledEvent>
    {
        public Task HandleAsync(
            ConsumeContext<ConsumerModuleScopingTests.SharedOrderCancelledEvent> context,
            CancellationToken cancellationToken)
        {
            tracker.Modules.Add("inventory");
            return Task.CompletedTask;
        }
    }
}

namespace Orbit.Modules.Payments
{
    using Orbit.BuildingBlocks.Application.Messaging;
    using Orbit.BuildingBlocks.Infrastructure.Tests.Messaging.Consumer;

    internal sealed class FakePaymentsHandler(ConsumerModuleScopingTests.InvocationTracker tracker)
        : IIntegrationEventHandler<ConsumerModuleScopingTests.SharedOrderCancelledEvent>
    {
        public Task HandleAsync(
            ConsumeContext<ConsumerModuleScopingTests.SharedOrderCancelledEvent> context,
            CancellationToken cancellationToken)
        {
            tracker.Modules.Add("payments");
            return Task.CompletedTask;
        }
    }
}
#pragma warning restore IDE0130
