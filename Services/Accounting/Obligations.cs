using KarakusAluminyum.Web.Models.Accounting;

namespace KarakusAluminyum.Web.Services.Accounting;

// Vadeli kayıt ve ödenen kısmı. Kalan tutar ve durum her zaman ödemelerden hesaplanır.
public sealed record ObligationRow(Obligation Row, decimal Paid)
{
    public decimal Open => Row.IsCancelled ? 0 : Math.Max(Row.Amount - Paid, 0);
    public ObligationState StateOn(DateOnly today) => ObligationRules.State(Row, Paid, today);
    public string? PartyName => Row.Employee?.Name ?? Row.Customer?.Name;
}

public static class ObligationRules
{
    public const int MaxRepeat = 52;

    public static ObligationState State(Obligation row, decimal paid, DateOnly today)
    {
        if (row.IsCancelled) return ObligationState.Cancelled;
        if (paid >= row.Amount) return ObligationState.Paid;
        if (row.DueDate < today) return ObligationState.Late;
        return paid > 0 ? ObligationState.Partial : ObligationState.Open;
    }

    // Tekrarlı kayıtların tarihleri: haftalıkta 7 gün, aylıkta bir ay arayla (31'i olmayan ayda ayın son günü).
    public static DateOnly Shift(DateOnly date, Recurrence repeat, int step) => repeat switch
    {
        Recurrence.Weekly => date.AddDays(7 * step),
        Recurrence.Monthly => date.AddMonths(step),
        _ => date
    };

    // Ödeme hangi kasa hareketi türüyle yazılır: personelde maaş/avans, caride tahsilat/ödeme, diğerlerinde vadeli ödeme/tahsilat.
    public static (CashKind Kind, bool IsIn) CashKindFor(Obligation row) => row.Kind switch
    {
        ObligationKind.Employee => (CashKind.Salary, false),
        ObligationKind.Party => row.Direction == ObligationDirection.Payable ? (CashKind.Payment, false) : (CashKind.Collection, true),
        _ => row.Direction == ObligationDirection.Payable ? (CashKind.DuePayment, false) : (CashKind.DueCollection, true)
    };

    public static string StateClass(ObligationState state) => state switch
    {
        ObligationState.Late => "ac-chip ac-chip--late", ObligationState.Paid => "ac-chip ac-chip--done", ObligationState.Partial => "ac-chip ac-chip--part",
        ObligationState.Cancelled => "ac-chip ac-chip--off", _ => "ac-chip ac-chip--open"
    };
}
