using BakkahHolding.Application.Interfaces;

namespace BakkahHolding.Application.Services.BookingInstallments;

/// <summary>
/// Pure money maths for deposits and installment schedules. Every amount is rounded to 2 decimals
/// (away from zero) and the schedule always sums exactly to the financed amount plus interest:
/// the last line absorbs the rounding remainder.
/// </summary>
public static class InstallmentCalculator
{
    public const int MaxTenureMonths = 120;

    public static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    /// <summary>Percentage of a total, rounded to 2 decimals. Percent is clamped to 0..100.</summary>
    public static decimal PercentOf(decimal total, decimal percent)
    {
        var p = Math.Clamp(percent, 0m, 100m);
        return Round(total * p / 100m);
    }

    /// <summary>
    /// Builds the schedule (installments 1..tenure; the down payment is a separate line created by the service).
    /// Throws <see cref="ArgumentException"/> for invalid input.
    /// </summary>
    public static InstallmentPreview Preview(decimal total, decimal downPayment, int tenureMonths, decimal interestPercent, DateTime firstDueDate)
    {
        total = Round(total);
        downPayment = Round(downPayment);
        if (total <= 0) throw new ArgumentException("Total must be greater than zero.", nameof(total));
        if (downPayment < 0 || downPayment >= total) throw new ArgumentException("Down payment must be at least zero and less than the total.", nameof(downPayment));
        if (tenureMonths < 1 || tenureMonths > MaxTenureMonths) throw new ArgumentException("Tenure is out of range.", nameof(tenureMonths));
        if (interestPercent < 0 || interestPercent > 100) throw new ArgumentException("Interest percent must be between 0 and 100.", nameof(interestPercent));

        var financed = total - downPayment;
        var interest = Round(financed * interestPercent / 100m);
        var toSpread = financed + interest;

        var per = Math.Floor(toSpread / tenureMonths * 100m) / 100m;
        var lines = new List<InstallmentLine>(tenureMonths);
        var allocated = 0m;
        var anchor = firstDueDate.Date;
        for (var i = 1; i <= tenureMonths; i++)
        {
            var amount = i < tenureMonths ? per : toSpread - allocated;
            allocated += amount;
            lines.Add(new InstallmentLine(i, anchor.AddMonths(i - 1), amount));
        }

        return new InstallmentPreview(total, downPayment, financed, interestPercent, interest, tenureMonths, lines);
    }
}
