using FamilyFinance.Application.Payroll;
using FamilyFinance.Application.Queries;

namespace FamilyFinance.Ui.Tests.Unit.Fakes;

/// <summary>Keeps payslips in memory and remembers the ones created.</summary>
internal sealed class FakePayrollService : IPayrollService
{
    public Dictionary<Guid, PayslipInput> Payslips { get; } = [];

    public List<PayslipInput> Created { get; } = [];

    public Task<PayrollOverview> GetOverviewAsync(int? year, OwnerFilter filter, CancellationToken cancellationToken) =>
        throw new NotSupportedException("The editor does not read the overview.");

    public Task<PayslipInput> GetForEditAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(Payslips[id]);

    public Task<Guid> CreateAsync(PayslipInput input, CancellationToken cancellationToken)
    {
        Created.Add(input);
        return Task.FromResult(Guid.NewGuid());
    }

    public Task UpdateAsync(Guid id, PayslipInput input, CancellationToken cancellationToken) =>
        throw new NotSupportedException("Not used by these tests.");

    public Task DeleteAsync(Guid id, CancellationToken cancellationToken) =>
        throw new NotSupportedException("Not used by these tests.");
}
