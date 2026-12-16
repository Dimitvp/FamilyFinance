using FamilyFinance.Ui.Services;

namespace FamilyFinance.Ui.Tests.Unit.Fakes;

/// <summary>Hands the work the given service at once: no container, no scope, no thread switch.</summary>
internal sealed class InlineScoped<TService>(TService service) : IScoped<TService>
    where TService : notnull
{
    public Task<T> RunAsync<T>(Func<TService, Task<T>> work, string caller = "", string file = "") => work(service);

    public Task RunAsync(Func<TService, Task> work, string caller = "", string file = "") => work(service);

    public Task<T> RunInBackgroundAsync<T>(Func<TService, Task<T>> work, string caller = "", string file = "") => work(service);
}
