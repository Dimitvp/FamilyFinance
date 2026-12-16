using FamilyFinance.Ui.Services;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.Tests;

/// <summary>
/// A view model keeps its <see cref="IScoped{TService}"/> for the life of the app, so each piece of work must get the
/// service from a scope of its own, and that scope must be gone when the work ends (the database context with it).
/// </summary>
public sealed class ScopedTests : IDisposable
{
    private readonly string _logFile = Path.GetTempFileName();
    private readonly ServiceProvider _provider;
    private readonly IScoped<Tracked> _scoped;

    public ScopedTests()
    {
        var services = new ServiceCollection();
        services.AddScoped<Tracked>();
        services.AddSingleton(new AppLog(_logFile));
        services.AddSingleton<IScopeRunner, ScopeRunner>();
        services.AddSingleton(typeof(IScoped<>), typeof(Scoped<>));
        _provider = services.BuildServiceProvider();
        _scoped = _provider.GetRequiredService<IScoped<Tracked>>();
    }

    [Fact]
    public async Task RunAsync_EachPieceOfWork_GetsAServiceOfItsOwn()
    {
        var first = await _scoped.RunAsync(service => Task.FromResult(service));
        var second = await _scoped.RunAsync(service => Task.FromResult(service));

        Assert.NotSame(first, second);
    }

    [Fact]
    public async Task RunAsync_WhenTheWorkEnds_TheServiceIsDisposed()
    {
        Tracked? used = null;

        await _scoped.RunAsync(service =>
        {
            used = service;
            Assert.False(service.IsDisposed);
            return Task.CompletedTask;
        });

        Assert.True(used?.IsDisposed);
    }

    [Fact]
    public async Task RunInBackgroundAsync_ReturnsWhatTheWorkReturns()
    {
        var answer = await _scoped.RunInBackgroundAsync(_ => Task.FromResult(42));

        Assert.Equal(42, answer);
    }

    public void Dispose()
    {
        _provider.Dispose();
        File.Delete(_logFile);
    }

    private sealed class Tracked : IDisposable
    {
        public bool IsDisposed { get; private set; }

        public void Dispose() => IsDisposed = true;
    }
}
