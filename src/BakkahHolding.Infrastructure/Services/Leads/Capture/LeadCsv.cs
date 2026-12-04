using System.Text;

namespace BakkahHolding.Infrastructure.Services.Leads.Capture;

/// <summary>Business failure of an import (file level). ErrorKey is a localizer key.</summary>
public sealed class LeadImportException : Exception
{
    public string ErrorKey { get; }
    public LeadImportException(string errorKey) : base(errorKey) => ErrorKey = errorKey;
}

/// <summary>Small RFC 4180 reader / writer. UTF-8 (BOM optional), delimiter sniffed from the header line (comma, semicolon, tab).</summary>
internal static class LeadCsv
{
    public const int MaxCellLength = 4000;
    private const long MaxChars = 20_000_000;

    /// <summary>Reads at most <paramref name="maxRows"/> data rows plus the header. Throws LeadImportException when the file is not CSV or too big.</summary>
    public static List<string[]> Read(Stream stream, int maxRows)
    {
        using var reader = new StreamReader(stream, new UTF8Encoding(false, true), true, 16 * 1024, leaveOpen: true);
        var rows = new List<string[]>();
        char delimiter = ',';
        long total = 0;

        var cell = new StringBuilder();
        var row = new List<string>();
        var inQuotes = false;
        var first = true;
        var wasQuoted = false;

        int ch;
        try
        {
            while ((ch = reader.Read()) >= 0)
            {
                if (++total > MaxChars) throw new LeadImportException("leads.err.importTooLarge");
                var c = (char)ch;

                if (inQuotes)
                {
                    if (c == '"')
                    {
                        if (reader.Peek() == '"') { reader.Read(); Append(cell, '"'); }
                        else inQuotes = false;
                    }
                    else Append(cell, c);
                    continue;
                }

                if (c == '"' && cell.Length == 0) { inQuotes = true; wasQuoted = true; continue; }
                if (c == delimiter) { row.Add(Finish(cell, ref wasQuoted)); continue; }
                if (c == '\r') continue;
                if (c == '\n')
                {
                    row.Add(Finish(cell, ref wasQuoted));
                    if (first)
                    {
                        // Sniff the delimiter from the header text when it came out as a single column.
                        first = false;
                        if (row.Count == 1)
                        {
                            var d = Sniff(row[0]);
                            if (d != ',')
                            {
                                delimiter = d;
                                row = row[0].Split(d).Select(x => x.Trim().Trim('"')).ToList();
                            }
                        }
                    }
                    if (row.Any(x => x.Length > 0))
                    {
                        rows.Add(row.ToArray());
                        if (rows.Count > maxRows + 1) throw new LeadImportException("leads.err.importTooLarge");
                    }
                    row = new List<string>();
                    continue;
                }
                Append(cell, c);
            }
        }
        catch (DecoderFallbackException)
        {
            throw new LeadImportException("leads.err.invalidFile");
        }

        if (inQuotes) throw new LeadImportException("leads.err.invalidFile");
        if (cell.Length > 0 || row.Count > 0)
        {
            row.Add(Finish(cell, ref wasQuoted));
            if (first && row.Count == 1)
            {
                var d = Sniff(row[0]);
                if (d != ',') row = row[0].Split(d).Select(x => x.Trim().Trim('"')).ToList();
            }
            if (row.Any(x => x.Length > 0)) rows.Add(row.ToArray());
        }
        if (rows.Count > maxRows + 1) throw new LeadImportException("leads.err.importTooLarge");
        if (rows.Count == 0) throw new LeadImportException("leads.err.invalidFile");
        return rows;
    }

    private static void Append(StringBuilder sb, char c)
    {
        if (sb.Length < MaxCellLength) sb.Append(c);
    }

    private static string Finish(StringBuilder cell, ref bool wasQuoted)
    {
        var s = cell.ToString();
        cell.Clear();
        var result = wasQuoted ? s : s.Trim();
        wasQuoted = false;
        return result;
    }

    private static char Sniff(string header)
    {
        var semi = header.Count(x => x == ';');
        var tab = header.Count(x => x == '\t');
        if (tab > 0 && tab >= semi) return '\t';
        return semi > 0 ? ';' : ',';
    }

    public static string Cell(string? value)
    {
        var safe = BakkahHolding.Application.Services.Leads.LeadNormalizer.CsvSafe(value);
        if (safe.Length == 0) return string.Empty;
        return safe.IndexOfAny(new[] { ',', '"', '\r', '\n', ';' }) >= 0 ? "\"" + safe.Replace("\"", "\"\"") + "\"" : safe;
    }
}
