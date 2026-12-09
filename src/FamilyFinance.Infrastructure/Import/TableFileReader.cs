using System.Text;
using FamilyFinance.Application.Import.Statements;

namespace FamilyFinance.Infrastructure.Import;

/// <summary>
/// .xlsx through ClosedXML; .csv/.txt as text — UTF-8 when it is valid UTF-8, otherwise Windows-1251, which older
/// Bulgarian bank exports use.
/// </summary>
public sealed class TableFileReader(ISpreadsheetReader spreadsheets) : ITableFileReader
{
    static TableFileReader() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public IReadOnlyList<IReadOnlyList<string>> Read(byte[] content, string fileName)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (IsZip(content))
        {
            try
            {
                using var stream = new MemoryStream(content, writable: false);
                return spreadsheets.ReadFirstSheet(stream);
            }
            catch (Exception ex) when (ex is not InvalidDataException and not OutOfMemoryException)
            {
                throw new InvalidDataException($"„{fileName}“ не е таблица Excel: {ex.Message}", ex);
            }
        }

        return CsvTable.Parse(Text(content));
    }

    /// <summary>The file as text: UTF-8 (with or without BOM) if it decodes cleanly, otherwise Windows-1251.</summary>
    public static string Text(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        try
        {
            var text = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(content);
            return text.TrimStart('﻿');
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding(1251).GetString(content);
        }
    }

    /// <summary>.xlsx is a zip ("PK\x03\x04").</summary>
    public static bool IsZip(byte[] content) =>
        content is { Length: > 4 } && content[0] == 0x50 && content[1] == 0x4B && content[2] == 0x03 && content[3] == 0x04;
}
