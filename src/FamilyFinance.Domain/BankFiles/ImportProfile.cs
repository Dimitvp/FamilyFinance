using FamilyFinance.Domain.Common;

namespace FamilyFinance.Domain.BankFiles;

/// <summary>
/// Which column of a bank's table is what. Columns are 0-based. The amount is either one signed column
/// (<see cref="Amount"/>) or money in and money out in two columns (<see cref="MoneyIn"/>, <see cref="MoneyOut"/>).
/// The currency comes from a column, or is the same for the whole file (<see cref="FixedCurrency"/>).
/// </summary>
public sealed record ColumnMapping(
    int HeaderRow,
    int Date,
    string DateFormat,
    IReadOnlyList<int> Description,
    int? Amount,
    int? MoneyIn,
    int? MoneyOut,
    int? Currency,
    string FixedCurrency)
{
    /// <summary>Throws <see cref="DomainException"/> with what is missing.</summary>
    public void Validate()
    {
        if (HeaderRow < 0 || Date < 0)
        {
            throw new DomainException("Избери колоната с датата.");
        }

        if (string.IsNullOrWhiteSpace(DateFormat))
        {
            throw new DomainException("Не разпознавам формата на датата.");
        }

        if (Amount is null && (MoneyIn is null || MoneyOut is null))
        {
            throw new DomainException("Избери колоната със сумата, или двете колони — постъпления и плащания.");
        }

        if (Description is null || Description.Count == 0)
        {
            throw new DomainException("Избери поне една колона с описание.");
        }

        if (Currency is null && (FixedCurrency is not { Length: 3 } code || !code.All(char.IsAsciiLetter)))
        {
            throw new DomainException("Избери колоната с валутата или посочи валутата на сметката (EUR, BGN…).");
        }
    }
}

/// <summary>
/// A bank's table layout, set once by the user and recognised by its header next time. Kept with the data (not per
/// computer), so it travels with an archive.
/// </summary>
public sealed class ImportProfile : Entity
{
    public ImportProfile(Guid id, string name, string signature, ColumnMapping mapping)
        : base(id)
    {
        Change(name, signature, mapping);
    }

    private ImportProfile()
    {
    }

    /// <summary>The user's name for the source: "ДСК", "Fibank".</summary>
    public string Name { get; private set; } = string.Empty;

    /// <summary>The header row in lower case, cells joined by "|": how the file is recognised.</summary>
    public string Signature { get; private set; } = string.Empty;

    public ColumnMapping Mapping { get; private set; } = null!;

    public void Change(string name, string signature, ColumnMapping mapping)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        mapping.Validate();
        Name = string.IsNullOrWhiteSpace(name) ? throw new DomainException("Дай име на източника (напр. името на банката).") : name.Trim();
        Signature = string.IsNullOrWhiteSpace(signature) ? throw new DomainException("Няма ред със заглавия на колоните.") : signature;
        Mapping = mapping;
    }
}
