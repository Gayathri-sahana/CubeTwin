using System.ComponentModel.DataAnnotations;

namespace CubeTwin.Api.DTOs;

/// <summary>
/// Rejects strings containing control characters (such as tabs, carriage returns, or newlines)
/// while allowing normal leading/trailing ASCII spaces to be trimmed before persistence.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class NoControlCharactersAttribute : ValidationAttribute
{
    public NoControlCharactersAttribute()
        : base("Tracking number cannot contain control characters such as tabs, carriage returns, or newlines.")
    {
    }

    protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
    {
        if (value is null)
            return ValidationResult.Success;

        if (value is string str && str.Any(char.IsControl))
        {
            var memberNames = string.IsNullOrEmpty(validationContext.MemberName)
                ? null
                : new[] { validationContext.MemberName };
            return new ValidationResult(FormatErrorMessage(validationContext.DisplayName), memberNames);
        }

        return ValidationResult.Success;
    }
}
