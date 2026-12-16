using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.Services;

/// <summary>
/// One application service, given to a view model as a constructor dependency instead of being looked up in the
/// container. View models live for the whole app, the services they call hold a database context: so each piece of
/// work still gets a scope of its own (through <see cref="IScopeRunner"/>, with its diary of slow work and errors),
/// and the view model only says which service it needs. In a test it is a plain object handed straight to the work.
/// </summary>
/// <typeparam name="TService">The application service, by its interface.</typeparam>
public interface IScoped<TService>
    where TService : notnull
{
    /// <summary>On the screen's thread, for work the person waits on; see <see cref="IScopeRunner.RunAsync{T}"/>.</summary>
    Task<T> RunAsync<T>(Func<TService, Task<T>> work, [CallerMemberName] string caller = "", [CallerFilePath] string file = "");

    /// <inheritdoc cref="RunAsync{T}"/>
    Task RunAsync(Func<TService, Task> work, [CallerMemberName] string caller = "", [CallerFilePath] string file = "");

    /// <summary>Off the screen's thread; see <see cref="IScopeRunner.RunInBackgroundAsync{T}"/>.</summary>
    Task<T> RunInBackgroundAsync<T>(Func<TService, Task<T>> work, [CallerMemberName] string caller = "", [CallerFilePath] string file = "");
}

/// <summary>Resolves <typeparamref name="TService"/> from a fresh scope for every piece of work.</summary>
internal sealed class Scoped<TService>(IScopeRunner scopes) : IScoped<TService>
    where TService : notnull
{
    public Task<T> RunAsync<T>(Func<TService, Task<T>> work, string caller = "", string file = "")
    {
        ArgumentNullException.ThrowIfNull(work);
        return scopes.RunAsync(sp => work(sp.GetRequiredService<TService>()), caller, file);
    }

    public Task RunAsync(Func<TService, Task> work, string caller = "", string file = "")
    {
        ArgumentNullException.ThrowIfNull(work);
        return scopes.RunAsync(
            async sp =>
            {
                await work(sp.GetRequiredService<TService>());
                return true;
            },
            caller,
            file);
    }

    public Task<T> RunInBackgroundAsync<T>(Func<TService, Task<T>> work, string caller = "", string file = "")
    {
        ArgumentNullException.ThrowIfNull(work);
        return scopes.RunInBackgroundAsync(sp => work(sp.GetRequiredService<TService>()), caller, file);
    }
}
