using BakkahHolding.Application.Services.BookingInstallments;

namespace BakkahHolding.Tests;

/// <summary>T3: pure installment maths (no database).</summary>
public class T3InstallmentCalculatorTests
{
    private static readonly DateTime Start = new(2026, 1, 15);

    [Fact]
    public void Schedule_sums_exactly_for_odd_amounts_and_every_tenure_up_to_the_maximum()
    {
        var totals = new[] { 100m, 100.01m, 999_999.99m, 1_000_000.01m, 3_333_333.33m, 77.77m, 12_345_678.91m };
        var downs = new[] { 0m, 0.01m, 33.33m };
        foreach (var total in totals)
        foreach (var down in downs)
        {
            if (down >= total) continue;
            for (var tenure = 1; tenure <= InstallmentCalculator.MaxTenureMonths; tenure++)
            {
                var preview = InstallmentCalculator.Preview(total, down, tenure, 0m, Start);
                Assert.Equal(tenure, preview.Lines.Count);
                Assert.Equal(total - down, preview.Lines.Sum(l => l.Amount));
                Assert.All(preview.Lines, l => Assert.Equal(l.Amount, decimal.Round(l.Amount, 2)));
            }
        }
    }

    [Fact]
    public void Lines_are_equal_except_the_last_which_absorbs_the_rounding_remainder()
    {
        var preview = InstallmentCalculator.Preview(1_000_000.01m, 0m, 7, 0m, Start);
        var per = preview.Lines[0].Amount;
        Assert.All(preview.Lines.Take(6), l => Assert.Equal(per, l.Amount));
        var last = preview.Lines[6].Amount;
        Assert.True(last >= per);
        Assert.True(last - per < 0.07m, "remainder is below one cent per installment");
        Assert.Equal(1_000_000.01m, preview.Lines.Sum(l => l.Amount));
    }

    [Fact]
    public void Interest_defaults_to_zero_and_financed_amount_is_total_minus_down_payment()
    {
        var preview = InstallmentCalculator.Preview(900_000m, 100_000m, 6, 0m, Start);
        Assert.Equal(0m, preview.InterestPercent);
        Assert.Equal(0m, preview.InterestAmount);
        Assert.Equal(800_000m, preview.FinancedAmount);
        Assert.Equal(100_000m, preview.DownPayment);
        Assert.Equal(900_000m, preview.TotalAmount);
        Assert.Equal(800_000m, preview.Lines.Sum(l => l.Amount));
    }

    [Fact]
    public void Interest_is_applied_once_to_the_financed_amount_and_rounded_to_two_decimals()
    {
        var preview = InstallmentCalculator.Preview(1000.01m, 0m, 3, 3m, Start);
        Assert.Equal(30.00m, preview.InterestAmount);          // 30.0003 -> 30.00
        Assert.Equal(1030.01m, preview.Lines.Sum(l => l.Amount));

        var half = InstallmentCalculator.Preview(100m, 0m, 2, 0.5m, Start);
        Assert.Equal(0.50m, half.InterestAmount);
        Assert.Equal(100.50m, half.Lines.Sum(l => l.Amount));
    }

    [Fact]
    public void Due_dates_are_monthly_from_the_first_due_date_and_the_time_of_day_is_dropped()
    {
        var preview = InstallmentCalculator.Preview(1200m, 0m, 4, 0m, new DateTime(2026, 11, 30, 17, 45, 12));
        Assert.Equal(new DateTime(2026, 11, 30), preview.Lines[0].DueDate);
        Assert.Equal(new DateTime(2026, 12, 30), preview.Lines[1].DueDate);
        Assert.Equal(new DateTime(2027, 1, 30), preview.Lines[2].DueDate);
        Assert.Equal(new DateTime(2027, 2, 28), preview.Lines[3].DueDate);   // short month, no day drift later
        Assert.Equal(new[] { 1, 2, 3, 4 }, preview.Lines.Select(l => l.Number).ToArray());
        Assert.All(preview.Lines, l => Assert.Equal(TimeSpan.Zero, l.DueDate.TimeOfDay));
    }

    [Fact]
    public void Leap_day_anchor_clamps_in_common_years()
    {
        var preview = InstallmentCalculator.Preview(1200m, 0m, 13, 0m, new DateTime(2028, 2, 29));
        Assert.Equal(new DateTime(2028, 2, 29), preview.Lines[0].DueDate);
        Assert.Equal(new DateTime(2028, 3, 29), preview.Lines[1].DueDate);
        Assert.Equal(new DateTime(2029, 2, 28), preview.Lines[12].DueDate);
    }

    [Fact]
    public void Due_dates_are_strictly_increasing()
    {
        var preview = InstallmentCalculator.Preview(5000m, 0m, InstallmentCalculator.MaxTenureMonths, 0m, new DateTime(2026, 1, 31));
        for (var i = 1; i < preview.Lines.Count; i++)
            Assert.True(preview.Lines[i].DueDate > preview.Lines[i - 1].DueDate);
    }

    [Fact]
    public void Single_installment_equals_the_financed_amount()
    {
        var preview = InstallmentCalculator.Preview(500.55m, 0.55m, 1, 0m, Start);
        Assert.Single(preview.Lines);
        Assert.Equal(500m, preview.Lines[0].Amount);
    }

    [Fact]
    public void Inputs_are_rounded_half_away_from_zero_before_use()
    {
        Assert.Equal(0.01m, InstallmentCalculator.Round(0.005m));
        Assert.Equal(-0.01m, InstallmentCalculator.Round(-0.005m));
        Assert.Equal(2.35m, InstallmentCalculator.Round(2.345m));

        var preview = InstallmentCalculator.Preview(100.005m, 0m, 2, 0m, Start);
        Assert.Equal(100.01m, preview.TotalAmount);
        Assert.Equal(100.01m, preview.Lines.Sum(l => l.Amount));
    }

    [Theory]
    [InlineData(100, 25, 25)]
    [InlineData(100, 0, 0)]
    [InlineData(100, 100, 100)]
    [InlineData(100, 150, 100)]
    [InlineData(100, -10, 0)]
    public void Percent_of_is_clamped_between_zero_and_the_total(double total, double percent, double expected)
    {
        Assert.Equal((decimal)expected, InstallmentCalculator.PercentOf((decimal)total, (decimal)percent));
    }

    [Fact]
    public void Down_payment_equal_to_total_or_negative_is_rejected_and_zero_is_allowed()
    {
        Assert.Throws<ArgumentException>(() => InstallmentCalculator.Preview(1000m, 1000m, 3, 0m, Start));
        Assert.Throws<ArgumentException>(() => InstallmentCalculator.Preview(1000m, 1000.004m, 3, 0m, Start));
        Assert.Throws<ArgumentException>(() => InstallmentCalculator.Preview(1000m, -0.01m, 3, 0m, Start));
        var ok = InstallmentCalculator.Preview(1000m, 0m, 3, 0m, Start);
        Assert.Equal(1000m, ok.Lines.Sum(l => l.Amount));
    }

    [Fact]
    public void Tenure_boundaries_are_enforced()
    {
        Assert.Throws<ArgumentException>(() => InstallmentCalculator.Preview(1000m, 0m, 0, 0m, Start));
        Assert.Throws<ArgumentException>(() => InstallmentCalculator.Preview(1000m, 0m, InstallmentCalculator.MaxTenureMonths + 1, 0m, Start));
        Assert.Equal(InstallmentCalculator.MaxTenureMonths,
            InstallmentCalculator.Preview(1000m, 0m, InstallmentCalculator.MaxTenureMonths, 0m, Start).Lines.Count);
    }
}
