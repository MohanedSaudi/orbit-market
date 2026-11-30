using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Transactions;

namespace Orbit.BuildingBlocks.Application.Tests;

public sealed class MultiModuleUnitOfWorkTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Module_unit_of_work_registration_routes_commands_to_their_own_module_uow()
    {
        var moduleOneUow = new NamedUnitOfWork("ModuleOne");
        var fallbackUow = new NamedUnitOfWork("Fallback");

        await using var provider = TestHost.Create(services =>
        {
            services.AddSingleton<IModuleOneUnitOfWork>(moduleOneUow);
            services.AddSingleton<IUnitOfWork>(fallbackUow);
            services.AddModuleUnitOfWork<CreateWidget, IModuleOneUnitOfWork>();
        });

        await using var scope = provider.CreateAsyncScope();
        var result = await scope.Dispatcher().SendAsync(Widgets.Valid(), Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(1, moduleOneUow.Commits);
        Assert.Equal(0, fallbackUow.Commits);
    }

    [Fact]
    public void Resolver_routes_two_distinct_assemblies_independently_without_shadowing()
    {
        var moduleOneUow = new NamedUnitOfWork("ModuleOne");
        var moduleTwoUow = new NamedUnitOfWork("ModuleTwo");

        var services = new ServiceCollection();
        services.AddSingleton<IModuleOneUnitOfWork>(moduleOneUow);
        services.AddSingleton<IModuleTwoUnitOfWork>(moduleTwoUow);
        services.AddModuleUnitOfWork<CreateWidget, IModuleOneUnitOfWork>();
        services.AddModuleUnitOfWork<IUnitOfWork, IModuleTwoUnitOfWork>();

        using var provider = services.BuildServiceProvider();
        var resolver = provider.GetRequiredService<IUnitOfWorkResolver>();

        Assert.Same(moduleOneUow, resolver.Resolve(typeof(CreateWidget), provider));
        Assert.Same(moduleTwoUow, resolver.Resolve(typeof(IUnitOfWork), provider));
    }

    [Fact]
    public void Resolver_throws_when_same_assembly_registers_two_conflicting_unit_of_work_types()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IModuleOneUnitOfWork>(new NamedUnitOfWork("One"));
        services.AddSingleton<IModuleTwoUnitOfWork>(new NamedUnitOfWork("Two"));
        services.AddModuleUnitOfWork<CreateWidget, IModuleOneUnitOfWork>();
        services.AddModuleUnitOfWork<CreateWidget, IModuleTwoUnitOfWork>();

        using var provider = services.BuildServiceProvider();

        Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<IUnitOfWorkResolver>());
    }

    private interface IModuleOneUnitOfWork : IUnitOfWork;

    private interface IModuleTwoUnitOfWork : IUnitOfWork;

    private sealed class NamedUnitOfWork(string name) : IModuleOneUnitOfWork, IModuleTwoUnitOfWork
    {
        public string Name { get; } = name;

        public int Commits { get; private set; }

        public Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IUnitOfWorkTransaction>(new Tx(this));

        private sealed class Tx(NamedUnitOfWork owner) : IUnitOfWorkTransaction
        {
            public Task CommitAsync(CancellationToken cancellationToken)
            {
                owner.Commits++;
                return Task.CompletedTask;
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
