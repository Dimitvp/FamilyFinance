namespace FamilyFinance.Application.Receipts.Reading;

/// <summary>The instructions sent with every photo: what to read and the JSON to answer with.</summary>
public static class ReceiptPrompt
{
    public static string For(string baseCurrency) => $$"""
        This is a photo of a fiscal receipt (касова бележка), usually Bulgarian. Read it and answer with JSON only, no other text:
        {
          "store": "the shop or chain as a person would name it, e.g. Lidl, Билла, аптека Субра",
          "date": "YYYY-MM-DD",
          "time": "HH:MM",
          "currency": "ISO 4217 code of the amounts you give, e.g. {{baseCurrency}}, or RON for Romanian lei",
          "total": 12.34,
          "lines": [
            { "name": "product", "quantity": 1, "unit": "pcs", "unit_price": 1.23, "total": 1.23 }
          ]
        }
        Rules:
        - One line per product. Keep the brand and the package size in the name when printed ("Мляко Верея 3% 1 л", "Сирене 400 г"); expand cryptic abbreviations if you are sure, otherwise keep the printed text.
        - "unit" is "kg" for weighed goods (the quantity is then the weight in kg), "l" for goods sold by the litre, otherwise "pcs".
        - "total" of a line is what was paid for it. A discount printed under a product is a line with a negative total.
        - If amounts are printed in both {{baseCurrency}} and another currency, give the {{baseCurrency}} amounts.
        - A receipt from abroad stays in its own currency: give the printed amounts and never convert them. If no currency is printed, tell it from the country of the shop and the language.
        - Numbers use a dot for decimals. Leave out anything you cannot read rather than guessing; use null for an unreadable field.
        """;
}
