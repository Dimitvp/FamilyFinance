using FamilyFinance.Application.Abstractions;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.SinkingFunds;

namespace FamilyFinance.Application.SinkingFunds;

public sealed record ScheduledPaymentInput(string Name, decimal AmountPerPayment, IReadOnlyList<int> DueMonths, Guid? OwnerMemberId, IReadOnlyDictionary<int, decimal>? MonthOverrides = null);

/// <summary>One "купчинка" as shown on screen: what to set aside each month and when it is paid.</summary>
public sealed record SinkingFundView(
    Guid Id,
    string Name,
    decimal AmountPerPayment,
    IReadOnlyList<int> DueMonths,
    bool IsMonthly,
    decimal AnnualCost,
    IReadOnlyList<decimal> SetAsideByMonth,
    IReadOnlyList<decimal> PaidByMonth,
    Guid? OwnerMemberId);

public sealed record SinkingFundOverview(IReadOnlyList<SinkingFundView> Funds, IReadOnlyList<decimal> TotalSetAsideByMonth, IReadOnlyList<decimal> TotalOutflowByMonth);

/// <summary>The "купчинки": certain payments and what to set aside for them each month.</summary>
public interface IScheduledPaymentService
{
    Task<SinkingFundOverview> GetOverviewAsync(CancellationToken cancellationToken);

    Task<Guid> CreateAsync(ScheduledPaymentInput input, CancellationToken cancellationToken);

    Task UpdateAsync(Guid id, ScheduledPaymentInput input, CancellationToken cancellationToken);

    Task DeleteAsync(Guid id, CancellationToken cancellationToken);
}

/// <inheritdoc cref="IScheduledPaymentService"/>
public sealed class ScheduledPaymentService(IScheduledPaymentRepository payments, IAllocationPolicy policy, IUnitOfWork unitOfWork, Currencies.BaseCurrency baseCurrency)
    : IScheduledPaymentService
{
    public async Task<SinkingFundOverview> GetOverviewAsync(CancellationToken cancellationToken)
    {
        var planner = new SinkingFundPlanner(policy);
        var funds = (await payments.ListAsync(cancellationToken).ConfigureAwait(false))
            .Where(p => p.IsActive)
            .OrderBy(p => p.IsMonthly ? 0 : 1)
            .ThenBy(p => p.Name)
            .Select(p =>
            {
                var plan = planner.Plan(p, Money.Zero(p.AmountPerPayment.Currency));
                var paid = Enumerable.Range(1, 12).Select(m => p.AmountDueIn(m).Amount).ToList();
                return new SinkingFundView(
                    p.Id, p.Name, p.AmountPerPayment.Amount, p.DueMonths.ToList(), p.IsMonthly, p.AnnualCost.Amount,
                    plan.Months.OrderBy(m => m.Month).Select(m => m.SetAside.Amount).ToList(), paid, p.Owner.MemberId);
            })
            .ToList();

        // Monthly bills are paid from the month's income; periodic ones are funded by setting money aside.
        var setAside = Enumerable.Range(0, 12).Select(i => funds.Sum(f => f.SetAsideByMonth[i])).ToList();
        var outflow = Enumerable.Range(0, 12).Select(i => funds.Sum(f => f.IsMonthly ? f.PaidByMonth[i] : f.SetAsideByMonth[i])).ToList();
        return new SinkingFundOverview(funds, setAside, outflow);
    }

    public async Task<Guid> CreateAsync(ScheduledPaymentInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var payment = new ScheduledPayment(Guid.NewGuid(), input.Name, baseCurrency.Of(input.AmountPerPayment), input.DueMonths, Ownership.FromNullable(input.OwnerMemberId));
        ApplyOverrides(payment, input.MonthOverrides);
        payments.Add(payment);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return payment.Id;
    }

    public async Task UpdateAsync(Guid id, ScheduledPaymentInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var payment = await payments.GetAsync(id, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Scheduled payment", id);
        payment.Rename(input.Name);
        payment.ChangeAmount(baseCurrency.Of(input.AmountPerPayment));
        payment.SetDueMonths(input.DueMonths);
        payment.ChangeOwner(Ownership.FromNullable(input.OwnerMemberId));
        if (input.MonthOverrides is not null)
        {
            foreach (var month in Enumerable.Range(1, 12))
            {
                payment.ClearOverride(month);
            }

            ApplyOverrides(payment, input.MonthOverrides);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var payment = await payments.GetAsync(id, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Scheduled payment", id);
        payments.Remove(payment);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private void ApplyOverrides(ScheduledPayment payment, IReadOnlyDictionary<int, decimal>? overrides)
    {
        foreach (var (month, amount) in overrides ?? new Dictionary<int, decimal>())
        {
            if (payment.DueMonths.Contains(month))
            {
                payment.OverrideAmount(month, baseCurrency.Of(amount));
            }
        }
    }
}
