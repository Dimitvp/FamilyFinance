using FamilyFinance.Application.Payroll;
using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Payroll;
using FamilyFinance.Ui.Tests.Unit.Fakes;
using FamilyFinance.Ui.ViewModels;
using FamilyFinance.Ui.ViewModels.Dialogs;

namespace FamilyFinance.Ui.Tests.Unit;

/// <summary>The payslip editor on its own: a new slip starts as a copy of the latest one, for the next month (amounts are invented).</summary>
public sealed class PayslipEditorViewModelTests
{
    private readonly FakePayrollService _payroll = new();
    private readonly PayslipEditorViewModel _editor;

    public PayslipEditorViewModelTests()
    {
        _editor = new PayslipEditorViewModel(new InlineScoped<IPayrollService>(_payroll), new InlineScoped<ILookupQueries>(new FakeLookupQueries()), new AppState());
    }

    [Fact]
    public async Task InitializeForNew_CopyingADecemberSlip_StartsInJanuaryOfTheNextYear_WithItsLines()
    {
        var latest = Guid.NewGuid();
        _payroll.Payslips[latest] = Slip(2025, 12);

        await _editor.InitializeForNewAsync(latest);

        Assert.Equal("2026", _editor.Year);
        Assert.Equal(1, _editor.Month?.Value);
        Assert.Equal("Примерна фирма", _editor.Employer);
        Assert.Single(_editor.Lines);
        Assert.False(_editor.IsEditing);
    }

    [Fact]
    public async Task InitializeForNew_CopyingAMidYearSlip_StartsInTheNextMonth()
    {
        var latest = Guid.NewGuid();
        _payroll.Payslips[latest] = Slip(2026, 5);

        await _editor.InitializeForNewAsync(latest);

        Assert.Equal("2026", _editor.Year);
        Assert.Equal(6, _editor.Month?.Value);
    }

    private static PayslipInput Slip(int year, int month) => new(
        OwnerMemberId: null,
        Employer: "Примерна фирма",
        Year: year,
        Month: month,
        BaseSalary: 1000m,
        InsurableIncome: 1000m,
        StatedNet: 1000m,
        Lines: [new PayslipLine(101, "Основна заплата", PayslipLineKind.Earning, PayPurpose.None, 1000m)]);
}
