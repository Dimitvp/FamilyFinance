using FamilyFinance.Application.Queries;

namespace FamilyFinance.Application.Reports;

/// <param name="EmergencyMonths">Months of usual spending the emergency fund covers; null without spending history.</param>
/// <param name="Months">The last complete months (income and spending).</param>
/// <param name="MonthlyLoanPayments">
/// The latest installments of all loans, together — paid as transfers to the loan accounts, so not in the months'
/// spending; they are added to it here (a loan paid as an expense has no installment here, so it is not counted twice).
/// </param>
/// <param name="Invested">Investments and life insurance with a savings part, at today's value.</param>
public sealed record HealthInputs(decimal? EmergencyMonths, IReadOnlyList<MonthTotals> Months, decimal MonthlyLoanPayments, decimal Invested);

/// <param name="Points">Out of <see cref="FinancialHealth.PartPoints"/>; null when there is no data to judge.</param>
/// <param name="Finding">What the numbers show.</param>
/// <param name="Advice">What „Умни пари“ advises, in one line.</param>
public sealed record HealthPart(string Name, decimal? Points, string Finding, string Advice);

/// <param name="Score">0–100 over the parts that could be judged.</param>
public sealed record HealthScore(int? Score, string Verdict, IReadOnlyList<HealthPart> Parts);

/// <summary>
/// A financial health check by the principles of „Умни пари“ (idea from Finny and Finance Hub, ROADMAP 7):
/// five parts of 20 points each — emergency fund, how much stays each month, months in the black, the weight of
/// the loans and how much is invested. The thresholds are this app's reading of the book, not an official standard;
/// each part says what it measured, so the score can be checked.
/// </summary>
public static class FinancialHealth
{
    public const int PartPoints = 20;

    private static readonly System.Globalization.CultureInfo Bulgarian = System.Globalization.CultureInfo.GetCultureInfo("bg-BG");

    public static HealthScore Assess(HealthInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        var months = inputs.Months.Where(m => m.IncomeEur > 0m || m.ExpenseEur > 0m)
            .Select(m => m with { ExpenseEur = m.ExpenseEur + inputs.MonthlyLoanPayments })
            .ToList();
        var income = months.Sum(m => m.IncomeEur);
        var spending = months.Sum(m => m.ExpenseEur);
        var averageIncome = months.Count == 0 ? 0m : income / months.Count;
        var averageSpending = months.Count == 0 ? 0m : spending / months.Count;

        HealthPart[] parts =
        [
            Emergency(inputs.EmergencyMonths),
            SavingsRate(income, spending, months.Count),
            InTheBlack(months),
            Loans(inputs.MonthlyLoanPayments, averageIncome),
            Investing(inputs.Invested, averageSpending, months.Count),
        ];

        var judged = parts.Where(p => p.Points is not null).ToList();
        int? score = judged.Count == 0 ? null : (int)Math.Round(judged.Sum(p => p.Points!.Value) / (judged.Count * PartPoints) * 100m, MidpointRounding.AwayFromZero);
        var verdict = score switch
        {
            null => "Още няма достатъчно данни — нужен е поне един пълен месец.",
            >= 80 => "Отлично — основите по „Умни пари“ са на място.",
            >= 60 => "Добре — има едно-две неща за подобряване.",
            >= 40 => "Средно — вижте частите с най-малко точки.",
            _ => "Внимание — първо авариен фонд и разходи под дохода.",
        };
        return new HealthScore(score, verdict, parts);
    }

    /// <summary>Linear between points: below the first x the first y, above the last x the last y.</summary>
    public static decimal Scale(decimal x, params (decimal X, decimal Y)[] points)
    {
        ArgumentNullException.ThrowIfNull(points);
        if (x <= points[0].X)
        {
            return points[0].Y;
        }

        for (var i = 1; i < points.Length; i++)
        {
            if (x <= points[i].X)
            {
                var (x0, y0) = points[i - 1];
                var (x1, y1) = points[i];
                return decimal.Round(y0 + ((y1 - y0) * (x - x0) / (x1 - x0)), 1);
            }
        }

        return points[^1].Y;
    }

    private static HealthPart Emergency(decimal? months) => months is not { } m
        ? new("Авариен фонд", null, "Няма история на разходите или аварийна сметка.", "Отбележи сметката с аварийния фонд в Сметки.")
        : new("Авариен фонд", Scale(m, (0m, 0m), (3m, 12m), (6m, 20m)),
            string.Create(Bulgarian, $"Покрива {m:0.0} месеца разходи."),
            m >= 6m ? "Пълен — 6 месеца са достатъчни; излишъкът може да се инвестира." : "Стойне: 3–6 месеца разходи, на отделна сметка.");

    private static HealthPart SavingsRate(decimal income, decimal spending, int count)
    {
        if (count == 0 || income <= 0m)
        {
            return new("Остават от дохода", null, "Няма приходи за сравнение.", "Записвай и приходите.");
        }

        var rate = (income - spending) / income * 100m;
        return new("Остават от дохода", Scale(rate, (0m, 0m), (10m, 12m), (20m, 20m)),
            string.Create(Bulgarian, $"Средно {rate:0.0} % от приходите остават след разходите и вноските ({count} мес.)."),
            rate >= 20m ? "Над 20 % — отлично." : "Стойне: поне 10 % — първо плати на себе си.");
    }

    private static HealthPart InTheBlack(List<MonthTotals> months)
    {
        if (months.Count == 0)
        {
            return new("Месеци на плюс", null, "Няма пълен месец.", "Разходите да са под приходите всеки месец.");
        }

        var positive = months.Count(m => m.IncomeEur >= m.ExpenseEur);
        return new("Месеци на плюс", decimal.Round((decimal)positive / months.Count * PartPoints, 1),
            $"{positive} от {months.Count} месеца с разходи и вноски под приходите.",
            positive == months.Count ? "Всеки месец на плюс." : "Месец на минус се покрива от спестявания — следи кой и защо.");
    }

    private static HealthPart Loans(decimal payments, decimal averageIncome)
    {
        if (payments <= 0m)
        {
            return new("Тежест на кредитите", PartPoints, "Няма вноски по кредити.", "Без дългове — най-сигурната основа.");
        }

        if (averageIncome <= 0m)
        {
            return new("Тежест на кредитите", null, "Няма приходи за сравнение.", "Вноските да не надвишават 30–40 % от дохода.");
        }

        var share = payments / averageIncome * 100m;
        return new("Тежест на кредитите", Scale(share, (10m, 20m), (35m, 5m), (50m, 0m)),
            string.Create(Bulgarian, $"Вноските са {share:0.0} % от средния доход."),
            share <= 30m ? "В разумни граници." : "Над 30 % натоварва бюджета — виж „Кой кредит първо“ в Отчети.");
    }

    private static HealthPart Investing(decimal invested, decimal averageSpending, int count)
    {
        if (count == 0 || averageSpending <= 0m)
        {
            return new("Инвестиции", null, "Няма разходи за сравнение.", "Дългосрочно инвестиране в широки фондове.");
        }

        var years = invested / (averageSpending * 12m);
        return new("Инвестиции", Scale(years, (0m, 0m), (1m, 20m)),
            string.Create(Bulgarian, $"Инвестирани са {years:0.00} години разходи."),
            years >= 1m ? "Поне година разходи работят за теб." : "Стойне: редовно, дългосрочно, в широки индексни фондове.");
    }
}
