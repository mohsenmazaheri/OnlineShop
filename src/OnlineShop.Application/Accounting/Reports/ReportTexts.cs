namespace OnlineShop.Application.Accounting;

/// <summary>The words of report spreadsheets (column headers, totals, sheet names) in the five shop languages.</summary>
public static class ReportTexts
{
    public const string ProfitLoss = "profit_loss";
    public const string BalanceSheet = "balance_sheet";
    public const string Ledger = "ledger";
    public const string Sales = "sales";
    public const string Tax = "tax";
    public const string Inventory = "inventory";
    public const string Code = "code";
    public const string Account = "account";
    public const string Amount = "amount";
    public const string Income = "income";
    public const string TotalIncome = "total_income";
    public const string Expenses = "expenses";
    public const string TotalExpenses = "total_expenses";
    public const string CostOfGoodsSold = "cogs";
    public const string GrossProfit = "gross_profit";
    public const string NetProfit = "net_profit";
    public const string Assets = "assets";
    public const string TotalAssets = "total_assets";
    public const string Liabilities = "liabilities";
    public const string TotalLiabilities = "total_liabilities";
    public const string Equity = "equity";
    public const string Profit = "profit";
    public const string TotalEquity = "total_equity";
    public const string Date = "date";
    public const string Number = "number";
    public const string Description = "description";
    public const string Memo = "memo";
    public const string Debit = "debit";
    public const string Credit = "credit";
    public const string Balance = "balance";
    public const string Opening = "opening";
    public const string Closing = "closing";
    public const string Total = "total";
    public const string Period = "period";
    public const string Invoices = "invoices";
    public const string Shipping = "shipping";
    public const string Discounts = "discounts";
    public const string Returns = "returns";
    public const string NetSales = "net_sales";
    public const string Collected = "collected";
    public const string Paid = "paid";
    public const string Product = "product";
    public const string Name = "name";
    public const string Sku = "sku";
    public const string Quantity = "quantity";
    public const string AverageCost = "average_cost";
    public const string Value = "value";
    public const string LedgerBalance = "ledger_balance";
    public const string Difference = "difference";

    private static readonly string[] Locales = ["fa", "en", "de", "hy", "ar"];

    /// <summary>fa, en, de, hy, ar.</summary>
    private static readonly Dictionary<string, string[]> Words = new(StringComparer.Ordinal)
    {
        [ProfitLoss] = ["سود و زیان", "Profit and loss", "GuV", "Շահույթ և վնաս", "الأرباح والخسائر"],
        [BalanceSheet] = ["ترازنامه", "Balance sheet", "Bilanz", "Հաշվեկշիռ", "الميزانية العمومية"],
        [Ledger] = ["دفتر حساب", "Account ledger", "Kontoblatt", "Հաշվի քաղվածք", "دفتر الحساب"],
        [Sales] = ["فروش", "Sales", "Umsatz", "Վաճառք", "المبيعات"],
        [Tax] = ["مالیات", "Tax", "Steuer", "Հարկ", "الضريبة"],
        [Inventory] = ["ارزش موجودی", "Inventory value", "Lagerwert", "Պաշարների արժեք", "قيمة المخزون"],
        [Code] = ["کد", "Code", "Konto", "Կոդ", "الرمز"],
        [Account] = ["حساب", "Account", "Bezeichnung", "Հաշիվ", "الحساب"],
        [Amount] = ["مبلغ", "Amount", "Betrag", "Գումար", "المبلغ"],
        [Income] = ["درآمدها", "Income", "Erträge", "Եկամուտներ", "الإيرادات"],
        [TotalIncome] = ["جمع درآمدها", "Total income", "Summe Erträge", "Ընդամենը եկամուտ", "إجمالي الإيرادات"],
        [Expenses] = ["هزینه‌ها", "Expenses", "Aufwendungen", "Ծախսեր", "المصروفات"],
        [TotalExpenses] = ["جمع هزینه‌ها", "Total expenses", "Summe Aufwendungen", "Ընդամենը ծախս", "إجمالي المصروفات"],
        [CostOfGoodsSold] = ["بهای تمام‌شدهٔ کالای فروش‌رفته", "Cost of goods sold", "Wareneinsatz", "Ինքնարժեք", "تكلفة البضاعة المباعة"],
        [GrossProfit] = ["سود ناخالص", "Gross profit", "Rohertrag", "Համախառն շահույթ", "مجمل الربح"],
        [NetProfit] = ["سود (زیان) خالص", "Net profit", "Jahresergebnis", "Զուտ շահույթ", "صافي الربح"],
        [Assets] = ["دارایی‌ها", "Assets", "Aktiva", "Ակտիվներ", "الأصول"],
        [TotalAssets] = ["جمع دارایی‌ها", "Total assets", "Summe Aktiva", "Ընդամենը ակտիվներ", "إجمالي الأصول"],
        [Liabilities] = ["بدهی‌ها", "Liabilities", "Verbindlichkeiten", "Պարտավորություններ", "الالتزامات"],
        [TotalLiabilities] = ["جمع بدهی‌ها", "Total liabilities", "Summe Verbindlichkeiten", "Ընդամենը պարտավորություններ", "إجمالي الالتزامات"],
        [Equity] = ["حقوق صاحبان سرمایه", "Equity", "Eigenkapital", "Սեփական կապիտալ", "حقوق الملكية"],
        [Profit] = ["سود (زیان) دوره", "Profit not yet closed", "Laufendes Ergebnis", "Ընթացիկ շահույթ", "أرباح الفترة"],
        [TotalEquity] = ["جمع حقوق صاحبان سرمایه", "Total equity", "Summe Eigenkapital", "Ընդամենը կապիտալ", "إجمالي حقوق الملكية"],
        [Date] = ["تاریخ", "Date", "Datum", "Ամսաթիվ", "التاريخ"],
        [Number] = ["شماره", "No.", "Nr.", "Համար", "الرقم"],
        [Description] = ["شرح", "Description", "Buchungstext", "Նկարագրություն", "البيان"],
        [Memo] = ["یادداشت", "Memo", "Notiz", "Նշում", "ملاحظة"],
        [Debit] = ["بدهکار", "Debit", "Soll", "Դեբետ", "مدين"],
        [Credit] = ["بستانکار", "Credit", "Haben", "Կրեդիտ", "دائن"],
        [Balance] = ["مانده", "Balance", "Saldo", "Մնացորդ", "الرصيد"],
        [Opening] = ["ماندهٔ اول دوره", "Opening balance", "Anfangssaldo", "Սկզբնական մնացորդ", "الرصيد الافتتاحي"],
        [Closing] = ["ماندهٔ پایان دوره", "Closing balance", "Endsaldo", "Վերջնական մնացորդ", "الرصيد الختامي"],
        [Total] = ["جمع", "Total", "Summe", "Ընդամենը", "المجموع"],
        [Period] = ["دوره", "Period", "Zeitraum", "Ժամանակահատված", "الفترة"],
        [Invoices] = ["فاکتورها", "Invoices", "Rechnungen", "Հաշիվներ", "الفواتير"],
        [Shipping] = ["ارسال", "Shipping", "Versand", "Առաքում", "الشحن"],
        [Discounts] = ["تخفیف", "Discounts", "Rabatte", "Զեղչեր", "الخصومات"],
        [Returns] = ["برگشت از فروش", "Returns", "Retouren", "Վերադարձներ", "المردودات"],
        [NetSales] = ["فروش خالص", "Net sales", "Nettoumsatz", "Զուտ վաճառք", "صافي المبيعات"],
        [Collected] = ["مالیات دریافتی", "Collected", "Vereinnahmt", "Հավաքագրված", "المحصّل"],
        [Paid] = ["پرداخت یا تسویه", "Paid", "Gezahlt", "Վճարված", "المدفوع"],
        [Product] = ["شمارهٔ کالا", "Product no.", "Artikel-Nr.", "Ապրանքի համար", "رقم المنتج"],
        [Name] = ["نام", "Name", "Name", "Անվանում", "الاسم"],
        [Sku] = ["SKU", "SKU", "SKU", "SKU", "SKU"],
        [Quantity] = ["تعداد", "Quantity", "Menge", "Քանակ", "الكمية"],
        [AverageCost] = ["بهای میانگین", "Average cost", "Durchschnittskosten", "Միջին ինքնարժեք", "متوسط التكلفة"],
        [Value] = ["ارزش", "Value", "Wert", "Արժեք", "القيمة"],
        [LedgerBalance] = ["ماندهٔ حساب موجودی کالا", "Inventory account", "Bestandskonto", "Պաշարների հաշիվ", "حساب المخزون"],
        [Difference] = ["اختلاف", "Difference", "Differenz", "Տարբերություն", "الفرق"],
    };

    /// <summary>A word in the language (English for one without words; the key itself if unknown).</summary>
    public static string Get(string key, string? locale)
    {
        if (!Words.TryGetValue(key, out var words))
            return key;
        var index = Array.IndexOf(Locales, locale?.ToLowerInvariant());
        return words[index < 0 ? 1 : index];
    }

    /// <summary>Every key (tests check that each has all languages).</summary>
    public static IReadOnlyCollection<string> Keys => Words.Keys;

    /// <summary>How many languages a word has (a test checks every word has all of them).</summary>
    public static int LanguageCount(string key) => Words[key].Length;
}
