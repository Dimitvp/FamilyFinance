using System.Text.RegularExpressions;

namespace FamilyFinance.Application.IncomeReview;

/// <summary>What money coming into an account really is.</summary>
public enum IncomeTreatment
{
    /// <summary>Real income: salary, fees, interest, vouchers, gifts.</summary>
    KeepIncome,

    /// <summary>Money given back for something already paid; lowers that expense category.</summary>
    Refund,

    /// <summary>Someone else's money paid out of our account and then returned: a transfer, not income or spending.</summary>
    HeldForOthers,

    /// <summary>Borrowed money: a transfer from a loan account, repaid with a transfer back.</summary>
    Loan,

    /// <summary>An opening balance or a correction to match the bank, entered as income in Money Manager.</summary>
    BalanceAdjustment,
}

/// <param name="Hint">For a refund, a word to find the expense category; for a loan, who lent the money.</param>
public sealed record IncomeGuess(IncomeTreatment Treatment, string? Hint = null);

/// <summary>
/// First guess from the note of an imported income. Only a suggestion: every row is shown for review
/// before anything changes, so a wrong guess costs one click.
/// </summary>
public static partial class IncomeClassifier
{
    public const string TreasurerCategory = "Касиер вход";

    private static readonly (string[] Words, string Category)[] RefundCategories =
    [
        (["fihealth", "мед", "ваксин", "аптек", "лекар"], "Health"),
        (["плуван", "фитнес", "футбол"], "Sport"),
        (["фланелк", "фанелк", "декатлон", "дрех", "обувк"], "Apparel"),
        (["пица", "ресторант"], "Food"),
        (["книга"], "Books"),
    ];

    public static IncomeGuess Guess(string? note)
    {
        var text = (note ?? string.Empty).ToLowerInvariant();
        if (text.Contains("касиер", StringComparison.Ordinal))
        {
            return new IncomeGuess(IncomeTreatment.KeepIncome, TreasurerCategory);
        }

        if (ContainsAny(text, "начално салдо", "корекция на салдо"))
        {
            return new IncomeGuess(IncomeTreatment.BalanceAdjustment);
        }

        if (LoanPattern().Match(text) is { Success: true } loan)
        {
            return new IncomeGuess(IncomeTreatment.Loan, loan.Groups["lender"].Value);
        }

        if (ContainsAny(text, "покрив", "данъци", "от входа", "за входа"))
        {
            return new IncomeGuess(IncomeTreatment.HeldForOthers);
        }

        if (ContainsAny(text, "fihealth", "възст", "рефънд", "refund", "връщане", "върна", "връща", "от сестра", "за пицата", "за книгата", "за прожектора", "ваксина"))
        {
            var category = RefundCategories.FirstOrDefault(r => ContainsAny(text, r.Words)).Category ?? "Other";
            return new IncomeGuess(IncomeTreatment.Refund, category);
        }

        return new IncomeGuess(IncomeTreatment.KeepIncome);
    }

    private static bool ContainsAny(string text, params string[] words) => words.Any(w => text.Contains(w, StringComparison.Ordinal));

    [GeneratedRegex(@"на заем от (?<lender>[\p{L}\-]+)", RegexOptions.CultureInvariant)]
    private static partial Regex LoanPattern();
}
