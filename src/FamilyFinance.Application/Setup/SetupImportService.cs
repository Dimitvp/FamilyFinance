using System.Text.Json;
using System.Text.Json.Serialization;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Accounts;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Transactions;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Payroll;
using FamilyFinance.Domain.Pensions;
using FamilyFinance.Domain.Insurance;
using FamilyFinance.Application.Payroll;
using FamilyFinance.Domain.SinkingFunds;

namespace FamilyFinance.Application.Setup;

/// <summary>
/// Initial data that does not come from Money Manager: family members, extra accounts (e.g. the spouse's),
/// today's real balances and the scheduled payments ("копчинки"). Idempotent: existing records are matched by name.
/// </summary>
public sealed class SetupData
{
    /// <summary>The currency reports total in (ISO code, "EUR"); applied only while there are no transactions yet.</summary>
    public string? BaseCurrency { get; init; }

    public List<MemberData> Members { get; init; } = [];

    /// <summary>
    /// Member who owns everything not explicitly given to someone else: unassigned accounts, their transactions
    /// and the scheduled payments. Shared ("общо") stays only where the file says so.
    /// </summary>
    public string? DefaultOwner { get; init; }

    public List<AccountData> Accounts { get; init; } = [];

    public List<ScheduledPaymentData> ScheduledPayments { get; init; } = [];

    public List<PayslipData> Payslips { get; init; } = [];

    public List<IncomeSourceData> IncomeSources { get; init; } = [];

    public List<PensionProfileData> PensionProfiles { get; init; } = [];

    public List<InsurancePolicyData> InsurancePolicies { get; init; } = [];

    /// <summary>Categories to add when missing (matched by name and kind), with the budget row they count in.</summary>
    public List<CategoryData> Categories { get; init; } = [];
}

public sealed record CategoryData(string Name, CategoryKind Kind, BudgetGroup? Group = null);

public sealed record MemberData(string Name, MemberRole Role);

/// <param name="Owner">Member name; null = shared by the household.</param>
/// <param name="CurrentBalance">Balance shown by the bank today; reconciles the opening balance.</param>
/// <param name="Archived">Old account kept for history but hidden from balances (e.g. moved to another bank).</param>
public sealed record AccountData(string Name, AccountType? Type, string? Currency, string? Owner, decimal? CurrentBalance, bool? EmergencyFund, bool? Archived = null);

public sealed record ScheduledPaymentData(string Name, decimal Amount, List<int> DueMonths, string? Owner, Dictionary<int, decimal>? Overrides);

/// <summary>One payslip as typed from the slip; <paramref name="Net"/> is the printed "Сума за получаване" and is checked against the lines.</summary>
public sealed record PayslipData(string? Owner, string Employer, int Year, int Month, decimal BaseSalary, decimal InsurableIncome, decimal Net, List<PayslipLine> Lines);

/// <summary>A regular income known by its monthly net; <paramref name="GrossMonthly"/> only when known.</summary>
public sealed record IncomeSourceData(string Name, string? Owner, decimal NetMonthly, decimal? GrossMonthly);

/// <summary>Pension inputs: NOI data for the I pillar and the УПФ account; one profile per member (replaced on re-import).</summary>
public sealed record PensionProfileData(string? Owner, DateOnly RetirementDate, int RequiredServiceYears, StatePensionData State, SecondPillarData? SecondPillar);

/// <summary>A unit-linked life policy: contract data, charges from the general conditions and the latest statement; matched by number.</summary>
public sealed record InsurancePolicyData(
    string? Owner, string Number, string Insurer, DateOnly Start, int TermYears, decimal Instalment, int InstalmentsPerYear,
    decimal SumInsured, PolicyTerms Terms, PolicyValuation Valuation, List<PolicyValuation>? Statements = null);

public sealed record SetupResult(int MembersAdded, int AccountsAdded, int BalancesReconciled, int PaymentsAdded, int PaymentsUpdated, int PayslipsImported = 0, int CategoriesAdded = 0);

public sealed class SetupImportService(
    IMemberRepository members,
    IAccountRepository accounts,
    IScheduledPaymentRepository payments,
    ITransactionRepository transactions,
    IPayslipRepository payslips,
    IIncomeSourceRepository incomeSources,
    IPensionProfileRepository pensions,
    IInsurancePolicyRepository policies,
    ICategoryRepository categories,
    AccountService accountService,
    IUnitOfWork unitOfWork,
    Currencies.BaseCurrencyService baseCurrencyService,
    Currencies.BaseCurrency baseCurrency)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static SetupData Parse(Stream json) =>
        JsonSerializer.Deserialize<SetupData>(json, JsonOptions) ?? throw new FormatException("Файлът с начални данни е празен.");

    public async Task<SetupResult> ImportAsync(SetupData data, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.BaseCurrency is { Length: > 0 } code && !baseCurrency.Is(code) && await baseCurrencyService.CanChangeAsync(cancellationToken).ConfigureAwait(false))
        {
            await baseCurrencyService.ChangeAsync(code, cancellationToken).ConfigureAwait(false);
        }

        var memberList = (await members.ListAsync(cancellationToken).ConfigureAwait(false)).ToList();
        var membersAdded = 0;
        foreach (var m in data.Members.Where(m => !memberList.Exists(x => SameName(x.Name, m.Name))))
        {
            var member = new Member(Guid.NewGuid(), m.Name, m.Role);
            members.Add(member);
            memberList.Add(member);
            membersAdded++;
        }

        Guid? OwnerId(string? name) =>
            string.IsNullOrWhiteSpace(name) ? null : memberList.Find(m => SameName(m.Name, name))?.Id ?? throw new FormatException($"Няма член „{name}“.");

        var accountList = (await accounts.ListAsync(cancellationToken).ConfigureAwait(false)).ToList();
        var defaultOwner = OwnerId(data.DefaultOwner);
        var explicitlyShared = data.Accounts.Where(a => a.Owner is not null && OwnerId(a.Owner) is null).Select(a => a.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (defaultOwner is { } owner)
        {
            foreach (var account in accountList.Where(a => a.Owner.IsShared && !explicitlyShared.Contains(a.Name)))
            {
                account.ChangeOwner(Ownership.Of(owner));
            }
        }

        int accountsAdded = 0, reconciled = 0;
        foreach (var a in data.Accounts)
        {
            var account = accountList.Find(x => SameName(x.Name, a.Name));
            if (account is null)
            {
                var currency = a.Currency is { Length: > 0 } accountCurrency ? new Currency(accountCurrency) : baseCurrency.Value;
                account = new Account(Guid.NewGuid(), a.Name, a.Type ?? AccountType.BankCurrent, currency, Ownership.FromNullable(a.Owner is null ? defaultOwner : OwnerId(a.Owner)), Money.Zero(currency));
                accounts.Add(account);
                accountList.Add(account);
                accountsAdded++;
            }
            else
            {
                if (a.Type is { } type)
                {
                    account.ChangeType(type);
                }

                if (a.Owner is not null)
                {
                    account.ChangeOwner(Ownership.FromNullable(OwnerId(a.Owner)));
                }
            }

            if (a.EmergencyFund is { } emergency)
            {
                account.MarkAsEmergencyFund(emergency);
            }

            if (a.Archived is true)
            {
                account.Archive();
            }
            else if (a.Archived is false)
            {
                account.Restore();
            }

            if (a.CurrentBalance is { } balance)
            {
                await accountService.ReconcileAsync(account, balance, cancellationToken).ConfigureAwait(false);
                reconciled++;
            }
        }

        var paymentList = await payments.ListAsync(cancellationToken).ConfigureAwait(false);
        int paymentsAdded = 0, paymentsUpdated = 0;
        foreach (var p in data.ScheduledPayments)
        {
            var existing = paymentList.FirstOrDefault(x => SameName(x.Name, p.Name));
            var paymentOwner = Ownership.FromNullable(p.Owner is null ? defaultOwner : OwnerId(p.Owner));
            var payment = existing ?? new ScheduledPayment(Guid.NewGuid(), p.Name, baseCurrency.Of(p.Amount), p.DueMonths, paymentOwner);
            if (existing is null)
            {
                payments.Add(payment);
                paymentsAdded++;
            }
            else
            {
                payment.ChangeAmount(baseCurrency.Of(p.Amount));
                payment.SetDueMonths(p.DueMonths);
                payment.ChangeOwner(paymentOwner);
                paymentsUpdated++;
            }

            foreach (var (month, amount) in p.Overrides ?? [])
            {
                payment.OverrideAmount(month, baseCurrency.Of(amount));
            }
        }

        // A transaction belongs to whoever owns its account, unless it was assigned to someone already.
        var owners = accountList.ToDictionary(a => a.Id, a => a.Owner);
        foreach (var transaction in await transactions.ListSharedAsync(cancellationToken).ConfigureAwait(false))
        {
            if (owners.TryGetValue(transaction.AccountId, out var accountOwner) && !accountOwner.IsShared)
            {
                transaction.ChangeOwner(accountOwner);
            }
        }

        var payslipsImported = await ImportPayslipsAsync(data.Payslips, owner => Ownership.FromNullable(owner is null ? defaultOwner : OwnerId(owner)), cancellationToken).ConfigureAwait(false);

        var sources = (await incomeSources.ListAsync(cancellationToken).ConfigureAwait(false)).ToList();
        foreach (var i in data.IncomeSources)
        {
            var incomeOwner = Ownership.FromNullable(i.Owner is null ? defaultOwner : OwnerId(i.Owner));
            var source = sources.Find(x => SameName(x.Name, i.Name));
            if (source is null)
            {
                source = new IncomeSource(Guid.NewGuid(), i.Name, incomeOwner, i.NetMonthly, i.GrossMonthly);
                incomeSources.Add(source);
                sources.Add(source);
            }
            else
            {
                source.ChangeOwner(incomeOwner);
                source.ChangeAmounts(i.NetMonthly, i.GrossMonthly);
            }
        }

        var profiles = (await pensions.ListAsync(cancellationToken).ConfigureAwait(false)).ToList();
        foreach (var p in data.PensionProfiles)
        {
            var pensionOwner = Ownership.FromNullable(p.Owner is null ? defaultOwner : OwnerId(p.Owner));
            var profile = profiles.Find(x => x.Owner == pensionOwner);
            if (profile is null)
            {
                profile = new PensionProfile(Guid.NewGuid(), pensionOwner, p.RetirementDate, p.RequiredServiceYears, p.State, p.SecondPillar);
                pensions.Add(profile);
                profiles.Add(profile);
            }
            else
            {
                profile.Update(p.RetirementDate, p.RequiredServiceYears, p.State, p.SecondPillar);
            }
        }

        var existingPolicies = (await policies.ListAsync(cancellationToken).ConfigureAwait(false)).ToList();
        foreach (var p in data.InsurancePolicies)
        {
            var policyOwner = Ownership.FromNullable(p.Owner is null ? defaultOwner : OwnerId(p.Owner));
            var policy = existingPolicies.Find(x => SameName(x.Number, p.Number));
            if (policy is null)
            {
                policy = new InsurancePolicy(Guid.NewGuid(), policyOwner, p.Number, p.Insurer, p.Start, p.TermYears, p.Instalment, p.InstalmentsPerYear, p.SumInsured, p.Terms, p.Valuation);
                policies.Add(policy);
                existingPolicies.Add(policy);
            }
            else
            {
                policy.ChangeOwner(policyOwner);
                policy.Update(p.Number, p.Insurer, p.Start, p.TermYears, p.Instalment, p.InstalmentsPerYear, p.SumInsured, p.Terms, p.Valuation);
            }

            // Earlier yearly statements, so the policy's history (value against what was paid in) can be drawn.
            foreach (var statement in p.Statements ?? [])
            {
                policy.RecordStatement(statement);
            }

            policy.RecordStatement(p.Valuation);
        }

        var categoryList = (await categories.ListAsync(cancellationToken).ConfigureAwait(false)).ToList();
        var categoriesAdded = 0;
        foreach (var c in data.Categories.Where(c => !categoryList.Exists(x => x.Kind == c.Kind && SameName(x.Name, c.Name))))
        {
            var category = new Category(Guid.NewGuid(), c.Name, c.Kind, budgetGroup: c.Group ?? BudgetGroup.Other);
            categories.Add(category);
            categoryList.Add(category);
            categoriesAdded++;
        }

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new SetupResult(membersAdded, accountsAdded, reconciled, paymentsAdded, paymentsUpdated, payslipsImported, categoriesAdded);
    }

    /// <summary>Payslips are matched by owner, employer and month, so re-importing a corrected file updates them.</summary>
    private async Task<int> ImportPayslipsAsync(List<PayslipData> data, Func<string?, Ownership> ownerOf, CancellationToken cancellationToken)
    {
        var existing = (await payslips.ListAsync(cancellationToken).ConfigureAwait(false)).ToList();
        foreach (var p in data)
        {
            var owner = ownerOf(p.Owner);
            var slip = existing.Find(x => x.Owner == owner && x.Year == p.Year && x.Month == p.Month && SameName(x.Employer, p.Employer));
            if (slip is null)
            {
                slip = new Payslip(Guid.NewGuid(), owner, p.Employer, p.Year, p.Month, baseCurrency.Value);
                payslips.Add(slip);
                existing.Add(slip);
            }

            PayrollService.Apply(slip, new PayslipInput(owner.MemberId, p.Employer, p.Year, p.Month, p.BaseSalary, p.InsurableIncome, p.Net, p.Lines));
        }

        return data.Count;
    }

    private static bool SameName(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
