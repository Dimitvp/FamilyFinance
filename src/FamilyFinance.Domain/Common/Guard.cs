namespace FamilyFinance.Domain.Common;

internal static class Guard
{
    public static string NotBlank(string? value, string paramName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new DomainException($"{paramName} must not be empty.");
        }

        return value.Trim();
    }

    public static Money Positive(Money value, string paramName)
    {
        if (!value.IsPositive)
        {
            throw new DomainException($"{paramName} must be greater than zero (was {value}).");
        }

        return value;
    }

    public static decimal Positive(decimal value, string paramName)
    {
        if (value <= 0m)
        {
            throw new DomainException($"{paramName} must be greater than zero (was {value}).");
        }

        return value;
    }
}
