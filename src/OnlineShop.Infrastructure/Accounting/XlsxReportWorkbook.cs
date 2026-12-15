using MiniExcelLibs;
using OnlineShop.Application.Accounting;

namespace OnlineShop.Infrastructure.Accounting;

/// <summary>Report sheets as Excel (.xlsx) through MiniExcel: numbers stay numeric cells, text stays text.</summary>
public sealed class XlsxReportWorkbook : IReportWorkbook
{
    private const int MaxSheetName = 31;

    public string ContentType => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public byte[] Write(ReportSheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        var headers = UniqueHeaders(sheet.Headers);
        var rows = sheet.Rows.Select(row =>
        {
            var values = new Dictionary<string, object?>(StringComparer.Ordinal);
            for (var i = 0; i < headers.Count; i++)
                values[headers[i]] = i < row.Count ? row[i] : null;
            return values;
        }).ToList();
        if (rows.Count == 0)
            rows.Add(headers.ToDictionary(h => h, _ => (object?)null, StringComparer.Ordinal));
        using var stream = new MemoryStream();
        stream.SaveAs(rows, printHeader: true, sheetName: SheetName(sheet.Name), excelType: ExcelType.XLSX);
        return stream.ToArray();
    }

    /// <summary>Excel's rules for a sheet name: 1–31 characters, none of : \ / ? * [ ].</summary>
    public static string SheetName(string name)
    {
        var clean = new string((name ?? "").Where(c => c is not (':' or '\\' or '/' or '?' or '*' or '[' or ']')).ToArray()).Trim().Trim('\'');
        if (clean.Length > MaxSheetName)
            clean = clean[..MaxSheetName].TrimEnd();
        return clean.Length == 0 ? "report" : clean;
    }

    /// <summary>Column names must differ: a repeated one gets " (2)".</summary>
    public static IReadOnlyList<string> UniqueHeaders(IReadOnlyList<string> headers)
    {
        ArgumentNullException.ThrowIfNull(headers);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return headers.Select(h =>
        {
            var name = h;
            for (var n = 2; !seen.Add(name); n++)
                name = $"{h} ({n})";
            return name;
        }).ToList();
    }
}
