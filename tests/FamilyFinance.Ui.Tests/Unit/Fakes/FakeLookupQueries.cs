using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Transactions;

namespace FamilyFinance.Ui.Tests.Unit.Fakes;

/// <summary>The household's members and accounts, as the editors offer them to choose from.</summary>
internal sealed class FakeLookupQueries : ILookupQueries
{
    public List<MemberOption> Members { get; } = [];

    public List<AccountOption> Accounts { get; } = [];

    public List<CategoryOption> Categories { get; } = [];

    public Task<IReadOnlyList<AccountOption>> AccountsAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<AccountOption>>([.. Accounts]);

    public Task<IReadOnlyList<MemberOption>> MembersAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<MemberOption>>([.. Members]);

    public Task<IReadOnlyList<CategoryOption>> CategoriesAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<CategoryOption>>([.. Categories]);

    public Task<IReadOnlyDictionary<Guid, int>> CategoryUsageAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<Guid, int>>(new Dictionary<Guid, int>());

    public Task<IReadOnlyList<NoteSuggestion>> NoteSuggestionsAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<NoteSuggestion>>([]);
}
