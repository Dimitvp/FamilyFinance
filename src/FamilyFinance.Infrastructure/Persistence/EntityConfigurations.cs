using FamilyFinance.Domain.Attachments;
using FamilyFinance.Domain.Investments;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using System.Globalization;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Payroll;
using FamilyFinance.Domain.Pensions;
using FamilyFinance.Domain.Insurance;
using FamilyFinance.Domain.Receipts;
using FamilyFinance.Domain.Merchants;
using System.Text.Json;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using FamilyFinance.Domain.SinkingFunds;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using FamilyFinance.Domain.Transactions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FamilyFinance.Infrastructure.Persistence;

internal static class OwnedTypeExtensions
{
    public static void OwnsMoney<T>(this EntityTypeBuilder<T> builder, System.Linq.Expressions.Expression<Func<T, Money>> property, string prefix)
        where T : class =>
        builder.ComplexProperty(property, money =>
        {
            money.Property(m => m.Amount).HasColumnName($"{prefix}Amount");
            money.Property(m => m.Currency).HasColumnName($"{prefix}Currency");
        });

    public static void OwnsOwnership<T>(this EntityTypeBuilder<T> builder, System.Linq.Expressions.Expression<Func<T, Ownership>> property)
        where T : class =>
        builder.ComplexProperty(property, owner => owner.Property(o => o.MemberId).HasColumnName("OwnerMemberId"));

    /// <summary>Stores a small value (a list, a record) as JSON text; compared by content for change tracking.</summary>
    public static PropertyBuilder<TValue> AsJson<TValue>(this PropertyBuilder<TValue> property) =>
        property.HasConversion(
            v => JsonSerializer.Serialize(v, JsonSerializerOptions.Default),
            s => JsonSerializer.Deserialize<TValue>(s, JsonSerializerOptions.Default)!,
            new ValueComparer<TValue>(
                (a, b) => JsonSerializer.Serialize(a, JsonSerializerOptions.Default) == JsonSerializer.Serialize(b, JsonSerializerOptions.Default),
                v => JsonSerializer.Serialize(v, JsonSerializerOptions.Default).GetHashCode(StringComparison.Ordinal),
                v => JsonSerializer.Deserialize<TValue>(JsonSerializer.Serialize(v, JsonSerializerOptions.Default), JsonSerializerOptions.Default)!));
}

internal sealed class ReceiptConfiguration : IEntityTypeConfiguration<Receipt>
{
    public void Configure(EntityTypeBuilder<Receipt> builder)
    {
        builder.HasKey(r => r.Id);
        builder.Property(r => r.StoreName).HasMaxLength(150);
        builder.Property(r => r.StoreEik).HasMaxLength(20);
        builder.Property(r => r.StoreAddress).HasMaxLength(250);
        builder.OwnsMoney(r => r.Total, "Total");
        builder.OwnsOwnership(r => r.Owner);
        builder.Ignore(r => r.LinesTotal);
        builder.Ignore(r => r.IsBalanced);
        builder.Ignore(r => r.Images);
        builder.Property<List<string>>("_images").HasColumnName("Images").AsJson();
        // Required: a line taken off a receipt is deleted, not left without one.
        builder.HasMany(r => r.Lines).WithOne().HasForeignKey("ReceiptId").IsRequired().OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(r => r.Lines).HasField("_lines").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasOne<Merchant>().WithMany().HasForeignKey(r => r.MerchantId).OnDelete(DeleteBehavior.SetNull);
        builder.HasIndex(r => r.IssuedAt);
    }
}

internal sealed class ReceiptLineConfiguration : IEntityTypeConfiguration<ReceiptLine>
{
    public void Configure(EntityTypeBuilder<ReceiptLine> builder)
    {
        builder.ToTable("ReceiptLines");
        builder.HasKey(l => l.Id);
        // Lines get their ids in the domain; a new line on a saved receipt must be inserted, not updated.
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Property(l => l.RawName).HasMaxLength(200);
        builder.Property(l => l.Unit).HasConversion<string>().HasMaxLength(20);
        builder.OwnsMoney(l => l.UnitPrice, "UnitPrice");
        builder.OwnsMoney(l => l.LineTotal, "LineTotal");
        builder.HasOne<Product>().WithMany().HasForeignKey(l => l.ProductId).OnDelete(DeleteBehavior.SetNull);
        builder.HasIndex(l => l.ProductId);
    }
}

internal sealed class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> builder)
    {
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Name).HasMaxLength(200);
        builder.Property(p => p.Category).HasMaxLength(60);
        builder.Property(p => p.ComparableUnit).HasConversion<string>().HasMaxLength(20);
        builder.Ignore(p => p.Aliases);
        builder.Property<List<string>>("_aliases").HasColumnName("Aliases").AsJson();
        builder.Ignore(p => p.ShopItems);
        builder.Property<List<ShopItem>>("_shopItems").HasColumnName("ShopItems").AsJson();
        builder.HasIndex(p => p.Name);
    }
}

/// <summary>
/// No foreign key to the category (a group pointing at a deleted category simply counts in the payment's), and the
/// name is not unique, so two devices naming the same group never clash in sync - the oldest row is read.
/// </summary>
internal sealed class ProductGroupConfiguration : IEntityTypeConfiguration<ProductGroup>
{
    public void Configure(EntityTypeBuilder<ProductGroup> builder)
    {
        builder.HasKey(g => g.Id);
        builder.Property(g => g.Name).HasMaxLength(60);
        builder.HasIndex(g => g.Name);
    }
}

internal sealed class HouseholdSettingsConfiguration : IEntityTypeConfiguration<Domain.Household.HouseholdSettings>
{
    public void Configure(EntityTypeBuilder<Domain.Household.HouseholdSettings> builder)
    {
        builder.HasKey(s => s.Id);
        builder.Property(s => s.BaseCurrency).HasConversion(c => c.Code, code => new Currency(code)).HasMaxLength(3);
        builder.Property(s => s.ShopSettlementCode).HasMaxLength(5).HasDefaultValue(Domain.Household.HouseholdSettings.DefaultSettlementCode);
        builder.Property(s => s.ShopSettlementName).HasMaxLength(100).HasDefaultValue(Domain.Household.HouseholdSettings.DefaultSettlementName);
        builder.Property(s => s.CakeTargets).AsJson();
        builder.HasData(new Domain.Household.HouseholdSettings(Currency.Eur));
    }
}

internal sealed class StatutoryRatesConfiguration : IEntityTypeConfiguration<Domain.Law.StatutoryRates>
{
    public void Configure(EntityTypeBuilder<Domain.Law.StatutoryRates> builder)
    {
        builder.HasKey(r => r.Id);
        // Not unique: two devices apart can each make one; TwinRows merges them after syncing.
        builder.HasIndex(r => r.ValidFrom);
        builder.Property(r => r.Source).HasMaxLength(200);
        builder.Ignore(r => r.Employee);
        builder.Ignore(r => r.BuyBack);
        builder.HasData(Domain.Law.StatutoryRates.BulgariaDefaults());
    }
}

internal sealed class InstrumentConfiguration : IEntityTypeConfiguration<Instrument>
{
    public void Configure(EntityTypeBuilder<Instrument> builder)
    {
        builder.HasKey(i => i.Id);
        builder.Property(i => i.QuoteSymbol).HasMaxLength(30);
        // Not unique: two devices apart can each make one; TwinRows merges them after syncing.
        builder.HasIndex(i => i.QuoteSymbol);
        builder.Property(i => i.Ticker).HasMaxLength(30);
        builder.Property(i => i.Exchange).HasMaxLength(40);
        builder.Property(i => i.Isin).HasMaxLength(12);
        builder.Property(i => i.Name).HasMaxLength(150);
        builder.Property(i => i.Type).HasConversion<string>().HasMaxLength(20);
        builder.Property(i => i.Source).HasConversion<string>().HasMaxLength(20);
        builder.Property<List<string>>("_pricePages").HasColumnName("PricePages").AsJson().HasDefaultValue(new List<string>());
        builder.Property<List<DailyPrice>>("_dailyPrices").HasColumnName("DailyPrices").AsJson().HasDefaultValue(new List<DailyPrice>());
        builder.Ignore(i => i.IsBullion);
        builder.Ignore(i => i.IsOnEuRegulatedMarket);
        builder.Ignore(i => i.CakeLayerOrDefault);
        builder.Property(i => i.CakeLayer).HasConversion<string>().HasMaxLength(20);
        builder.Ignore(i => i.DailyPrices);
    }
}

internal sealed class HoldingConfiguration : IEntityTypeConfiguration<Holding>
{
    public void Configure(EntityTypeBuilder<Holding> builder)
    {
        builder.HasKey(h => h.Id);
        // Not unique: two devices apart can each make one; TwinRows merges them after syncing.
        builder.HasIndex(h => new { h.AccountId, h.InstrumentId });
        builder.HasOne<Account>().WithMany().HasForeignKey(h => h.AccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Instrument>().WithMany().HasForeignKey(h => h.InstrumentId).OnDelete(DeleteBehavior.Restrict);
        builder.Ignore(h => h.Lots);
        builder.Ignore(h => h.Quantity);
        builder.Ignore(h => h.IsClosed);
        builder.Property<List<Lot>>("_lots").HasColumnName("Lots").HasConversion(
            lots => JsonSerializer.Serialize(lots.Select(StoredLot.From).ToList(), LotJson),
            json => JsonSerializer.Deserialize<List<StoredLot>>(json, JsonSerializerOptions.Default)!.Select(l => l.ToLot()).ToList(),
            new ValueComparer<List<Lot>>((a, b) => a!.SequenceEqual(b!), v => v.Count, v => v.ToList()));
    }

    /// <summary>A lot without a linked transfer is written as before, so older copies of the app read it unchanged.</summary>
    private static readonly JsonSerializerOptions LotJson = new() { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    /// <summary>Lots as plain numbers and a currency code: Money has no parameterless JSON shape.</summary>
    private sealed record StoredLot(DateTimeOffset TradedAt, decimal Quantity, decimal Price, decimal Fees, string Currency, Guid? TransactionId = null)
    {
        public static StoredLot From(Lot l) => new(l.TradedAt, l.Quantity, l.UnitPrice, l.Fees.Amount, l.Currency.Code, l.TransactionId);

        public Lot ToLot() => new(TradedAt, Quantity, Price, new Money(Fees, new Currency(Currency)), TransactionId);
    }
}

internal sealed class MonthlyBudgetConfiguration : IEntityTypeConfiguration<Domain.Budgets.MonthlyBudget>
{
    public void Configure(EntityTypeBuilder<Domain.Budgets.MonthlyBudget> builder)
    {
        builder.HasKey(b => b.Id);
        // Not unique: two devices apart can each make one; TwinRows merges them after syncing.
        builder.HasIndex(b => new { b.Year, b.Month });
        builder.Ignore(b => b.Lines);

        // Rows by name, so the stored JSON stays readable and survives reordering the enum.
        builder.Property<List<Domain.Budgets.BudgetLine>>("_lines").HasColumnName("Lines").HasConversion(
            lines => JsonSerializer.Serialize(lines.ToDictionary(l => l.Group.ToString(), l => l.Amount), JsonSerializerOptions.Default),
            json => JsonSerializer.Deserialize<Dictionary<string, decimal>>(json, JsonSerializerOptions.Default)!
                .Select(kv => new Domain.Budgets.BudgetLine(Enum.Parse<BudgetGroup>(kv.Key), kv.Value)).ToList(),
            new ValueComparer<List<Domain.Budgets.BudgetLine>>((a, b) => a!.SequenceEqual(b!), v => v.Count, v => v.ToList()));
    }
}

internal sealed class PersonalAssetConfiguration : IEntityTypeConfiguration<Domain.Assets.PersonalAsset>
{
    public void Configure(EntityTypeBuilder<Domain.Assets.PersonalAsset> builder)
    {
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Name).HasMaxLength(150);
        builder.Property(a => a.Kind).HasConversion<string>().HasMaxLength(30);
        builder.Property(a => a.Note).HasMaxLength(500);
        builder.Ignore(a => a.IsFinancial);
        builder.Ignore(a => a.IsProperty);
        builder.Property(a => a.Property).AsJson();
        builder.Property<List<string>>("_pricePages").HasColumnName("PricePages").AsJson().HasDefaultValue(new List<string>());
        builder.OwnsMoney(a => a.Value, "Value");
        builder.OwnsOwnership(a => a.Owner);
    }
}

internal sealed class AttachmentOrientationConfiguration : IEntityTypeConfiguration<AttachmentOrientation>
{
    public void Configure(EntityTypeBuilder<AttachmentOrientation> builder)
    {
        builder.HasKey(a => a.Key);
        builder.Property(a => a.Key).HasMaxLength(260);
    }
}

internal sealed class MerchantConfiguration : IEntityTypeConfiguration<Merchant>
{
    public void Configure(EntityTypeBuilder<Merchant> builder)
    {
        builder.HasKey(m => m.Id);
        builder.Property(m => m.DisplayName).HasMaxLength(150);
        builder.Property(m => m.LegalName).HasMaxLength(200);
        builder.Property(m => m.Eik).HasMaxLength(20);
        builder.Ignore(m => m.Aliases);
        builder.Property<List<MerchantAlias>>("_aliases").HasColumnName("Aliases").AsJson();
    }
}

internal sealed class MemberConfiguration : IEntityTypeConfiguration<Member>
{
    public void Configure(EntityTypeBuilder<Member> builder)
    {
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Name).HasMaxLength(100);
        builder.Property(m => m.Role).HasConversion<string>().HasMaxLength(20);
    }
}

internal sealed class AccountConfiguration : IEntityTypeConfiguration<Account>
{
    public void Configure(EntityTypeBuilder<Account> builder)
    {
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Name).HasMaxLength(100);
        // Not unique in the database: two devices can name an account the same while apart, and both accounts must
        // reach every device (a unique index made each keep only its own). AccountService refuses a taken name here.
        builder.HasIndex(a => a.Name);
        builder.Property(a => a.Type).HasConversion<string>().HasMaxLength(20);
        builder.OwnsOwnership(a => a.Owner);
        builder.OwnsMoney(a => a.OpeningBalance, "OpeningBalance");
    }
}

internal sealed class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> builder)
    {
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Name).HasMaxLength(100);
        builder.Property(c => c.Icon).HasMaxLength(50);
        builder.Property(c => c.Color).HasMaxLength(7);
        builder.Property(c => c.Kind).HasConversion<string>().HasMaxLength(10);
        builder.Property(c => c.BudgetGroup).HasConversion<string>().HasMaxLength(30);
        builder.HasOne<Category>().WithMany().HasForeignKey(c => c.ParentId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class TransactionConfiguration : IEntityTypeConfiguration<Transaction>
{
    public void Configure(EntityTypeBuilder<Transaction> builder)
    {
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Kind).HasConversion<string>().HasMaxLength(20);
        builder.OwnsMoney(t => t.Amount, string.Empty);
        builder.ComplexProperty(t => t.TargetAmount, m =>
        {
            m.Property(x => x.Amount).HasColumnName("TargetAmount");
            m.Property(x => x.Currency).HasColumnName("TargetCurrency");
        });
        builder.ComplexProperty(t => t.AmountInBaseCurrency, m =>
        {
            m.Property(x => x.Amount).HasColumnName("BaseAmount");
            m.Property(x => x.Currency).HasColumnName("BaseCurrency");
        });
        builder.ComplexProperty(t => t.OriginalAmount, m =>
        {
            m.Property(x => x.Amount).HasColumnName("OriginalAmount");
            m.Property(x => x.Currency).HasColumnName("OriginalCurrency");
        });
        builder.OwnsOwnership(t => t.Owner);
        builder.Property(t => t.Note).HasMaxLength(500);
        builder.Property(t => t.Description).HasMaxLength(1000);
        builder.Property(t => t.ExternalReference).HasMaxLength(200);
        builder.Ignore(t => t.Attachments);
        builder.Property<List<string>>("_attachments").HasColumnName("Attachments").AsJson().HasDefaultValue(new List<string>());
        // Not unique: two devices apart can each make one; TwinRows merges them after syncing.
        builder.HasIndex(t => t.ExternalReference);
        builder.HasIndex(t => t.SplitGroupId);
        builder.HasIndex(t => t.OccurredAt);
        builder.HasIndex(t => t.FeeForId);
        builder.HasOne<Account>().WithMany().HasForeignKey(t => t.AccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Account>().WithMany().HasForeignKey(t => t.TargetAccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Category>().WithMany().HasForeignKey(t => t.CategoryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Receipt>().WithMany().HasForeignKey(t => t.ReceiptId).OnDelete(DeleteBehavior.SetNull);
    }
}

internal sealed class ScheduledPaymentConfiguration : IEntityTypeConfiguration<ScheduledPayment>
{
    public void Configure(EntityTypeBuilder<ScheduledPayment> builder)
    {
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Name).HasMaxLength(100);
        builder.OwnsMoney(p => p.AmountPerPayment, "Payment");
        builder.OwnsOwnership(p => p.Owner);
        builder.Ignore(p => p.DueMonths);
        builder.Ignore(p => p.AmountOverrides);

        // Small value lists stored as text ("1,4,7,10" and "1=84.04;2=91.5"): readable and provider-neutral.
        builder.Property<List<int>>("_dueMonths")
            .HasColumnName("DueMonths")
            .HasConversion(
                months => string.Join(',', months),
                text => text.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToList(),
                new ValueComparer<List<int>>((a, b) => a!.SequenceEqual(b!), l => l.Aggregate(0, (h, v) => HashCode.Combine(h, v)), l => l.ToList()));

        builder.Property<List<MonthAmount>>("_amountOverrides")
            .HasColumnName("AmountOverrides")
            .HasConversion(
                list => string.Join(';', list.Select(o => o.Month.ToString(CultureInfo.InvariantCulture) + "=" + o.Amount.ToString(CultureInfo.InvariantCulture))),
                text => text.Split(';', StringSplitOptions.RemoveEmptyEntries)
                    .Select(part => part.Split('='))
                    .Select(kv => new MonthAmount(int.Parse(kv[0], CultureInfo.InvariantCulture), decimal.Parse(kv[1], CultureInfo.InvariantCulture)))
                    .ToList(),
                new ValueComparer<List<MonthAmount>>((a, b) => a!.SequenceEqual(b!), l => l.Aggregate(0, (h, v) => HashCode.Combine(h, v)), l => l.ToList()));
    }
}

internal sealed class InsurancePolicyConfiguration : IEntityTypeConfiguration<InsurancePolicy>
{
    public void Configure(EntityTypeBuilder<InsurancePolicy> builder)
    {
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Number).HasMaxLength(50);
        builder.Property(p => p.Insurer).HasMaxLength(100);
        builder.OwnsOwnership(p => p.Owner);
        builder.Ignore(p => p.End);
        builder.Ignore(p => p.TotalInstalments);

        // Terms and the latest statement are small documents that are always replaced whole: stored as JSON text.
        builder.Property(p => p.Terms).AsJson();
        builder.Property(p => p.Valuation).AsJson();
        builder.Ignore(p => p.Statements);
        builder.Property<List<PolicyValuation>>("_statements").HasColumnName("Statements").AsJson();
    }
}

internal sealed class PensionProfileConfiguration : IEntityTypeConfiguration<PensionProfile>
{
    public void Configure(EntityTypeBuilder<PensionProfile> builder)
    {
        builder.HasKey(p => p.Id);
        builder.OwnsOwnership(p => p.Owner);
        builder.ComplexProperty(p => p.State, state =>
        {
            state.Ignore(s => s.ServiceInMonths);
            state.Ignore(s => s.Reduction);
        });
        builder.ComplexProperty(p => p.SecondPillar, pillar => pillar.Property(s => s.Fund).HasMaxLength(100));
    }
}

internal sealed class IncomeSourceConfiguration : IEntityTypeConfiguration<IncomeSource>
{
    public void Configure(EntityTypeBuilder<IncomeSource> builder)
    {
        builder.HasKey(i => i.Id);
        builder.Property(i => i.Name).HasMaxLength(100);
        builder.OwnsOwnership(i => i.Owner);
    }
}

internal sealed class PayslipConfiguration : IEntityTypeConfiguration<Payslip>
{
    public void Configure(EntityTypeBuilder<Payslip> builder)
    {
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Employer).HasMaxLength(100);
        builder.OwnsOwnership(p => p.Owner);
        builder.HasIndex(p => new { p.Year, p.Month });
        builder.Ignore(p => p.Gross);
        builder.Ignore(p => p.Benefits);
        builder.Ignore(p => p.Deductions);
        builder.Ignore(p => p.EmployerContributions);
        builder.Ignore(p => p.Net);
        builder.Ignore(p => p.TotalLabourCost);
        builder.Ignore(p => p.TaxBase);
        builder.Ignore(p => p.NetDiscrepancy);

        builder.OwnsMany(p => p.Lines, line =>
        {
            line.ToTable("PayslipLines");
            line.WithOwner().HasForeignKey("PayslipId");
            line.Property<Guid>("Id"); // made on the device, so lines from two devices never share an id
            line.HasKey("Id");
            line.Property(l => l.Name).HasMaxLength(100);
            line.Property(l => l.Kind).HasConversion<string>().HasMaxLength(30);
            line.Property(l => l.Purpose).HasConversion<string>().HasMaxLength(30);
            line.Property(l => l.Quantity).HasMaxLength(20);
        });
        builder.Navigation(p => p.Lines).HasField("_lines").UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class ImportProfileConfiguration : IEntityTypeConfiguration<Domain.BankFiles.ImportProfile>
{
    public void Configure(EntityTypeBuilder<Domain.BankFiles.ImportProfile> builder)
    {
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Name).HasMaxLength(100);
        builder.Property(p => p.Signature).HasMaxLength(2000);
        builder.Property(p => p.Mapping).AsJson();
    }
}

internal sealed class CurrencyRateConfiguration : IEntityTypeConfiguration<Domain.Currencies.CurrencyRate>
{
    public void Configure(EntityTypeBuilder<Domain.Currencies.CurrencyRate> builder)
    {
        builder.HasKey(r => r.Id);
        builder.Property(r => r.UnitsPerBase).HasPrecision(18, 6);
        // Not unique: two devices apart can each make one; TwinRows merges them after syncing.
        builder.HasIndex(r => r.Currency);
    }
}

internal sealed class ShoppingListConfiguration : IEntityTypeConfiguration<Domain.Shopping.ShoppingList>
{
    public void Configure(EntityTypeBuilder<Domain.Shopping.ShoppingList> builder)
    {
        builder.ToTable("ShoppingLists");
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Name).HasMaxLength(100);
        builder.OwnsOwnership(l => l.Owner);
        builder.Ignore(l => l.SharedWith);
        builder.Property<List<Guid>>("_sharedWith").HasColumnName("SharedWith").AsJson().HasDefaultValue(new List<Guid>());
        builder.HasMany(l => l.Items).WithOne().HasForeignKey("ShoppingListId").IsRequired().OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(l => l.Items).HasField("_items").UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class ShoppingItemConfiguration : IEntityTypeConfiguration<Domain.Shopping.ShoppingItem>
{
    public void Configure(EntityTypeBuilder<Domain.Shopping.ShoppingItem> builder)
    {
        builder.ToTable("ShoppingItems");
        builder.HasKey(i => i.Id);
        builder.Property(i => i.Id).ValueGeneratedNever(); // made in the domain; a new item must be inserted
        builder.Property(i => i.Text).HasMaxLength(200);
        builder.Property(i => i.Quantity).HasMaxLength(50);
        builder.Ignore(i => i.IsTaken);
        builder.HasOne<Domain.Shopping.ShoppingGroup>().WithMany().HasForeignKey(i => i.GroupId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne<Product>().WithMany().HasForeignKey(i => i.ProductId).OnDelete(DeleteBehavior.SetNull);
    }
}

internal sealed class ShoppingGroupConfiguration : IEntityTypeConfiguration<Domain.Shopping.ShoppingGroup>
{
    public void Configure(EntityTypeBuilder<Domain.Shopping.ShoppingGroup> builder)
    {
        builder.ToTable("ShoppingGroups");
        builder.HasKey(g => g.Id);
        builder.Property(g => g.Id).ValueGeneratedNever();
        builder.Property(g => g.Name).HasMaxLength(60);
    }
}

internal sealed class ShoppingGroupChoiceConfiguration : IEntityTypeConfiguration<Domain.Shopping.ShoppingGroupChoice>
{
    public void Configure(EntityTypeBuilder<Domain.Shopping.ShoppingGroupChoice> builder)
    {
        builder.ToTable("ShoppingGroupChoices");
        builder.HasKey(c => c.Key);
        builder.Property(c => c.Key).HasMaxLength(200).ValueGeneratedNever();
        builder.HasOne<Domain.Shopping.ShoppingGroup>().WithMany().HasForeignKey(c => c.GroupId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class MonthlyReviewConfiguration : IEntityTypeConfiguration<Domain.Reviews.MonthlyReview>
{
    public void Configure(EntityTypeBuilder<Domain.Reviews.MonthlyReview> builder)
    {
        builder.ToTable("MonthlyReviews");
        builder.HasKey(r => r.Id);
        builder.HasIndex(r => r.Month); // not unique: two devices may start the same month's review before they sync
        builder.Property(r => r.WentWell).HasMaxLength(Domain.Reviews.MonthlyReview.MaxNoteLength);
        builder.Property(r => r.ToChange).HasMaxLength(Domain.Reviews.MonthlyReview.MaxNoteLength);
        builder.Ignore(r => r.IsEmpty);
        builder.Property<List<Guid>>("_kept").HasColumnName("KeptPrinciples").AsJson().HasDefaultValue(new List<Guid>());
        builder.Property<List<Guid>>("_broken").HasColumnName("BrokenPrinciples").AsJson().HasDefaultValue(new List<Guid>());
    }
}

internal sealed class PrincipleConfiguration : IEntityTypeConfiguration<Domain.Reviews.Principle>
{
    public void Configure(EntityTypeBuilder<Domain.Reviews.Principle> builder)
    {
        builder.ToTable("Principles");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Text).HasMaxLength(Domain.Reviews.Principle.MaxLength);
    }
}

internal sealed class GoalConfiguration : IEntityTypeConfiguration<Domain.Goals.Goal>
{
    public void Configure(EntityTypeBuilder<Domain.Goals.Goal> builder)
    {
        builder.ToTable("Goals");
        builder.HasKey(g => g.Id);
        builder.Property(g => g.Name).HasMaxLength(Domain.Goals.Goal.MaxNameLength);
        builder.Property(g => g.Why).HasMaxLength(Domain.Goals.Goal.MaxWhyLength);
        builder.OwnsMoney(g => g.Target, "Target");
        builder.OwnsMoney(g => g.SavedElsewhere, "SavedElsewhere");
        builder.OwnsOwnership(g => g.Owner);
        builder.Property(g => g.ExpectedReturnPercent).HasPrecision(5, 2);
        builder.Ignore(g => g.IsAchieved);
        builder.Ignore(g => g.AccountIds);
        builder.Property<List<Guid>>("_accountIds").HasColumnName("AccountIds").AsJson().HasDefaultValue(new List<Guid>());
        builder.Ignore(g => g.SetAsides);
        builder.Ignore(g => g.SetAsideTotal);
        builder.Property<List<Domain.Goals.GoalSetAside>>("_setAsides").HasColumnName("SetAsides").AsJson().HasDefaultValue(new List<Domain.Goals.GoalSetAside>());
    }
}

internal sealed class DividendConfiguration : IEntityTypeConfiguration<Domain.Investments.Dividend>
{
    public void Configure(EntityTypeBuilder<Domain.Investments.Dividend> builder)
    {
        builder.ToTable("Dividends");
        builder.HasKey(d => d.Id);
        builder.Property(d => d.Symbol).HasMaxLength(Domain.Investments.Dividend.MaxSymbolLength);
        builder.Property(d => d.Isin).HasMaxLength(12);
        builder.Property(d => d.Note).HasMaxLength(Domain.Investments.Dividend.MaxNoteLength);
        builder.OwnsMoney(d => d.Gross, "Gross");
        builder.OwnsMoney(d => d.WithheldAbroad, "WithheldAbroad");
        builder.Ignore(d => d.Net);
        builder.Ignore(d => d.IsinCountry);
        builder.HasOne<Account>().WithMany().HasForeignKey(d => d.AccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(d => d.PaidOn);
    }
}

internal sealed class AssetValuationConfiguration : IEntityTypeConfiguration<Domain.Assets.AssetValuation>
{
    public void Configure(EntityTypeBuilder<Domain.Assets.AssetValuation> builder)
    {
        builder.ToTable("AssetValuations");
        builder.HasKey(v => v.Id);
        builder.OwnsMoney(v => v.Value, "Value");
        builder.HasOne<Domain.Assets.PersonalAsset>().WithMany().HasForeignKey(v => v.AssetId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(v => new { v.AssetId, v.ValuedOn });
    }
}
