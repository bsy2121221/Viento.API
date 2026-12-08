using Viento.Models.Reporting;

namespace Viento.Services.Finance;

/// <summary>Bound from the "Finance" section. Every money rule of the ledger and the payouts is here.</summary>
public sealed class FinanceOptions
{
    public const string SectionName = "Finance";

    /// <summary>
    /// GST TCS collected by the marketplace (CGST Act section 52) on the net taxable value of each seller's supplies.
    /// 0.5% since 10 July 2024 (0.25% CGST + 0.25% SGST, or 0.5% IGST). Confirm with the tax adviser.
    /// </summary>
    public decimal TcsPercent { get; set; } = 0.5m;

    /// <summary>GST charged to the seller on VIENTO's commission (services, 18%).</summary>
    public decimal CommissionGstPercent { get; set; } = 18m;

    /// <summary>Used only when no commission rule and no category commission applies.</summary>
    public decimal DefaultCommissionPercent { get; set; } = 10m;

    /// <summary>Extra time after the buyer's return window before the money is posted (late return requests, open pickups).</summary>
    public int PostingGraceHours { get; set; } = 24;

    /// <summary>Posted money can be settled this many days after the return window closed.</summary>
    public int SettlementDelayDays { get; set; } = 7;

    public bool PostingEnabled { get; set; } = true;

    /// <summary>How often the background job posts delivered orders whose return window has closed.</summary>
    public int PostingIntervalMinutes { get; set; } = 60;

    public int PostingBatchSize { get; set; } = 200;

    /// <summary>Generate settlements automatically once a week (on <see cref="SettlementDayOfWeek"/> after <see cref="SettlementHourLocal"/>).</summary>
    public bool AutoSettlementEnabled { get; set; } = true;

    public DayOfWeek SettlementDayOfWeek { get; set; } = DayOfWeek.Monday;

    /// <summary>Local (India) hour from which the weekly run may start.</summary>
    public int SettlementHourLocal { get; set; } = 6;

    /// <summary>Balances below this are carried to the next settlement.</summary>
    public decimal MinPayoutAmount { get; set; } = 100m;

    /// <summary>Settle the official store too (normally not: its money is VIENTO's own).</summary>
    public bool IncludeOfficialStore { get; set; }

    /// <summary>Local time used for report days and statement periods (IST = +330 minutes).</summary>
    public int UtcOffsetMinutes { get; set; } = 330;

    /// <summary>COD cash not remitted by the courier after this many days is flagged in the reconciliation report.</summary>
    public int CodRemitDays { get; set; } = 15;

    /// <summary>Longest period one report or statement may cover.</summary>
    public int MaxReportDays { get; set; } = 400;

    /// <summary>Shown to sellers on the Payments page.</summary>
    public string PayoutScheduleText() =>
        $"Weekly on {SettlementDayOfWeek}: money from orders whose return window closed at least {SettlementDelayDays} days earlier " +
        $"(minimum payout ₹{MinPayoutAmount:0}).";
}

/// <summary>Turns report dates (India time, both inclusive) into UTC instants.</summary>
public static class ReportPeriods
{
    public static ReportPeriod Resolve(DateOnly? from, DateOnly? to, int defaultDays, DateTime utcNow, int offsetMinutes, int maxDays)
    {
        var today = DateOnly.FromDateTime(utcNow.AddMinutes(offsetMinutes));
        var end = to ?? today;
        var start = from ?? end.AddDays(-(defaultDays - 1));
        if (start > end) (start, end) = (end, start);
        if (end.DayNumber - start.DayNumber + 1 > maxDays) start = end.AddDays(-(maxDays - 1));
        return new ReportPeriod
        {
            From = start,
            To = end,
            FromUtc = ToUtc(start, offsetMinutes),
            ToUtc = ToUtc(end.AddDays(1), offsetMinutes),
        };
    }

    /// <summary>Current month so far (statements).</summary>
    public static ReportPeriod MonthToDate(DateOnly? from, DateOnly? to, DateTime utcNow, int offsetMinutes, int maxDays)
    {
        if (from is not null || to is not null) return Resolve(from, to, 30, utcNow, offsetMinutes, maxDays);
        var today = DateOnly.FromDateTime(utcNow.AddMinutes(offsetMinutes));
        return Resolve(new DateOnly(today.Year, today.Month, 1), today, 30, utcNow, offsetMinutes, maxDays);
    }

    public static DateTime ToUtc(DateOnly localDate, int offsetMinutes) =>
        DateTime.SpecifyKind(localDate.ToDateTime(TimeOnly.MinValue).AddMinutes(-offsetMinutes), DateTimeKind.Utc);

    public static DateTime? FromUtc(DateOnly? localDate, int offsetMinutes) => localDate is null ? null : ToUtc(localDate.Value, offsetMinutes);

    /// <summary>Exclusive end for an inclusive local "to" date.</summary>
    public static DateTime? ToUtcExclusive(DateOnly? localDate, int offsetMinutes) =>
        localDate is null ? null : ToUtc(localDate.Value.AddDays(1), offsetMinutes);
}
