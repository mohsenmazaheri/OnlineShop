using OnlineShop.Domain.Accounting;

namespace OnlineShop.Application.Accounting;

/// <summary>The roles the shop's automatic entries book to (each held by one account of the chart).</summary>
public static class AccountRoles
{
    public const string Cash = "cash";
    public const string Bank = "bank";
    public const string Gateways = "gateways";
    public const string Receivable = "receivable";
    public const string Inventory = "inventory";
    public const string Payable = "payable";
    public const string TaxPayable = "tax_payable";
    public const string CustomerDeposits = "customer_deposits";
    public const string Capital = "capital";
    public const string RetainedEarnings = "retained_earnings";
    public const string OpeningBalance = "opening_balance";
    public const string Sales = "sales";
    public const string ShippingIncome = "shipping_income";
    public const string SalesDiscounts = "sales_discounts";
    public const string SalesReturns = "sales_returns";
    public const string CostOfGoodsSold = "cogs";
    public const string InventoryDifferences = "inventory_differences";
    public const string PaymentFees = "payment_fees";
    public const string GeneralExpenses = "general_expenses";
    public const string ShippingCosts = "shipping_costs";

    /// <summary>The roles of money accounts (cash, bank, gateways): always <see cref="LedgerAccount.IsMoney"/>.</summary>
    public static bool IsMoney(string? role) => role is Cash or Bank or Gateways;
}

/// <summary>
/// The chart of accounts a new shop starts with: five groups and the accounts a small shop needs, named in the shop's
/// default language. The admin may rename, add and deactivate accounts; the roles stay with their accounts.
/// </summary>
public static class DefaultChart
{
    /// <param name="Names">fa, en, de, hy, ar.</param>
    public sealed record Account(string Code, string? Parent, AccountType Type, string? Role, bool IsContra, string[] Names)
    {
        public bool IsPostable => Parent is not null;
    }

    private static readonly string[] Locales = ["fa", "en", "de", "hy", "ar"];

    public static IReadOnlyList<Account> Accounts { get; } =
    [
        new("1", null, AccountType.Asset, null, false, ["دارایی‌ها", "Assets", "Vermögen", "Ակտիվներ", "الأصول"]),
        new("1100", "1", AccountType.Asset, AccountRoles.Cash, false, ["صندوق", "Cash", "Kasse", "Դրամարկղ", "الصندوق"]),
        new("1110", "1", AccountType.Asset, AccountRoles.Bank, false, ["بانک", "Bank", "Bank", "Բանկ", "البنك"]),
        new("1120", "1", AccountType.Asset, AccountRoles.Gateways, false, ["درگاه‌های پرداخت", "Payment gateways", "Zahlungsanbieter", "Վճարային համակարգեր", "بوابات الدفع"]),
        new("1200", "1", AccountType.Asset, AccountRoles.Receivable, false, ["حساب‌های دریافتنی", "Accounts receivable", "Forderungen", "Դեբիտորական պարտքեր", "الذمم المدينة"]),
        new("1300", "1", AccountType.Asset, AccountRoles.Inventory, false, ["موجودی کالا", "Inventory", "Warenbestand", "Ապրանքային պաշարներ", "المخزون"]),
        new("2", null, AccountType.Liability, null, false, ["بدهی‌ها", "Liabilities", "Verbindlichkeiten", "Պարտավորություններ", "الالتزامات"]),
        new("2100", "2", AccountType.Liability, AccountRoles.Payable, false, ["حساب‌های پرداختنی", "Accounts payable", "Lieferantenverbindlichkeiten", "Կրեդիտորական պարտքեր", "الذمم الدائنة"]),
        new("2200", "2", AccountType.Liability, AccountRoles.TaxPayable, false, ["مالیات بر ارزش افزودهٔ پرداختنی", "Sales tax payable", "Umsatzsteuer", "Վճարվելիք ԱԱՀ", "ضريبة المبيعات المستحقة"]),
        new("2300", "2", AccountType.Liability, AccountRoles.CustomerDeposits, false, ["پیش‌دریافت از مشتریان", "Customer deposits", "Kundenanzahlungen", "Գնորդների կանխավճարներ", "دفعات مقدمة من العملاء"]),
        new("3", null, AccountType.Equity, null, false, ["حقوق صاحبان سرمایه", "Equity", "Eigenkapital", "Սեփական կապիտալ", "حقوق الملكية"]),
        new("3100", "3", AccountType.Equity, AccountRoles.Capital, false, ["سرمایه", "Owner's capital", "Kapital", "Կապիտալ", "رأس المال"]),
        new("3200", "3", AccountType.Equity, AccountRoles.RetainedEarnings, false, ["سود (زیان) انباشته", "Retained earnings", "Gewinnvortrag", "Չբաշխված շահույթ", "الأرباح المحتجزة"]),
        new("3300", "3", AccountType.Equity, AccountRoles.OpeningBalance, false, ["تراز افتتاحیه", "Opening balances", "Eröffnungsbilanz", "Բացման մնացորդներ", "الأرصدة الافتتاحية"]),
        new("4", null, AccountType.Income, null, false, ["درآمدها", "Income", "Erträge", "Եկամուտներ", "الإيرادات"]),
        new("4100", "4", AccountType.Income, AccountRoles.Sales, false, ["فروش کالا", "Sales", "Umsatzerlöse", "Վաճառքից հասույթ", "المبيعات"]),
        new("4200", "4", AccountType.Income, AccountRoles.ShippingIncome, false, ["درآمد ارسال", "Shipping income", "Versanderlöse", "Առաքման եկամուտ", "إيرادات الشحن"]),
        new("4300", "4", AccountType.Income, AccountRoles.SalesDiscounts, true, ["تخفیفات فروش", "Sales discounts", "Erlösschmälerungen", "Վաճառքի զեղչեր", "خصومات المبيعات"]),
        new("4400", "4", AccountType.Income, AccountRoles.SalesReturns, true, ["برگشت از فروش", "Sales returns and refunds", "Retouren und Erstattungen", "Վաճառքի վերադարձներ", "مردودات المبيعات"]),
        new("5", null, AccountType.Expense, null, false, ["هزینه‌ها", "Expenses", "Aufwendungen", "Ծախսեր", "المصروفات"]),
        new("5100", "5", AccountType.Expense, AccountRoles.CostOfGoodsSold, false, ["بهای تمام‌شدهٔ کالای فروش‌رفته", "Cost of goods sold", "Wareneinsatz", "Վաճառված ապրանքների ինքնարժեք", "تكلفة البضاعة المباعة"]),
        new("5200", "5", AccountType.Expense, AccountRoles.InventoryDifferences, false, ["کسر و اضافهٔ انبار", "Inventory differences", "Bestandsdifferenzen", "Պաշարների տարբերություններ", "فروقات المخزون"]),
        new("5300", "5", AccountType.Expense, AccountRoles.PaymentFees, false, ["کارمزد پرداخت", "Payment fees", "Zahlungsgebühren", "Վճարման միջնորդավճարներ", "رسوم الدفع"]),
        new("5400", "5", AccountType.Expense, AccountRoles.GeneralExpenses, false, ["هزینه‌های عمومی و اداری", "General expenses", "Allgemeine Kosten", "Ընդհանուր ծախսեր", "المصروفات العامة"]),
        new("5500", "5", AccountType.Expense, AccountRoles.ShippingCosts, false, ["هزینهٔ حمل", "Shipping costs", "Versandkosten", "Առաքման ծախսեր", "تكاليف الشحن"]),
    ];

    /// <summary>An account's name in the shop's default language (English for a language without names).</summary>
    public static string NameIn(Account account, string locale)
    {
        ArgumentNullException.ThrowIfNull(account);
        var index = Array.IndexOf(Locales, locale);
        return account.Names[index < 0 ? 1 : index];
    }
}
