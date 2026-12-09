using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Transactions;

namespace FamilyFinance.Domain.Accounts;

/// <summary>Balance of an account = opening balance + effect of every transaction touching it.</summary>
public static class BalanceCalculator
{
    public static Money BalanceOf(Account account, IEnumerable<Transaction> transactions)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(transactions);
        return transactions
            .Where(t => t.AccountId == account.Id || t.TargetAccountId == account.Id)
            .Select(t => t.EffectOn(account.Id))
            .Where(effect => effect.Currency == account.Currency) // cross-currency transfer without received amount
            .Aggregate(account.OpeningBalance, (sum, effect) => sum + effect);
    }
}
