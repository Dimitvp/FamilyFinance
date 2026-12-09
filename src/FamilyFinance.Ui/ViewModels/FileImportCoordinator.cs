using FamilyFinance.Application.Import;
using FamilyFinance.Application.Import.Statements;
using FamilyFinance.Application.Investments;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Application.Setup;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.ViewModels.Dialogs;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels;

/// <summary>
/// The one "Внеси файл" entry: asks <see cref="ImportDetector"/> what the file is and sends it on — a bank statement
/// to the statement dialog (after the column mapping for a new bank), IBKR to its dialog, Money Manager, receipts
/// and starting data straight to their import. Every result is reported through <c>report</c>.
/// </summary>
public sealed class FileImportCoordinator(
    IScopeRunner scopes,
    IDialogHost dialogs,
    AppState state,
    Func<StatementImportViewModel> newStatement,
    Func<ColumnMappingViewModel> newMapping,
    Func<BrokerImportViewModel> newBroker)
{
    public async Task ImportAsync(PickedFile file, Action<string> report)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(report);
        var detected = await scopes.RunAsync(sp => sp.GetRequiredService<ImportDetector>().DetectAsync(file.Content, file.Name, CancellationToken.None));
        try
        {
            switch (detected.Kind)
            {
                case ImportKind.BankStatement:
                    await OpenStatementAsync(detected.Format!, detected.Table!, report);
                    break;
                case ImportKind.UnknownTable:
                    var mapping = newMapping();
                    mapping.Initialize(detected.Table!, detected.Guess, file.Name);
                    mapping.Continue = format => OpenStatementAsync(format, detected.Table!, report);
                    dialogs.Show(mapping);
                    break;
                case ImportKind.Broker:
                    BrokerStatement statement;
                    try
                    {
                        using var csv = new MemoryStream(file.Content, writable: false);
                        statement = BrokerStatements.Read(csv);
                    }
                    catch (FormatException ex)
                    {
                        report(ex.Message);
                        break;
                    }

                    var import = newBroker();
                    import.Imported = report;
                    await import.InitializeAsync(statement);
                    dialogs.Show(import);
                    break;
                case ImportKind.MoneyManager:
                    report(await ImportMoneyManagerAsync(file.Content));
                    state.NotifyDataChanged();
                    break;
                case ImportKind.Receipts:
                    report(await scopes.RunAsync(async sp =>
                    {
                        using var json = new MemoryStream(file.Content, writable: false);
                        var r = await sp.GetRequiredService<ReceiptImportService>().ImportAsync(ReceiptImportService.Parse(json), CancellationToken.None);
                        return $"Касови бележки: внесени {r.Added}, вече внесени {r.Skipped}, свързани с транзакции {r.LinkedPayments}, нови продукти {r.NewProducts}, нови магазини {r.NewMerchants}.";
                    }));
                    state.NotifyDataChanged();
                    break;
                case ImportKind.Setup:
                    report(await scopes.RunAsync(async sp =>
                    {
                        using var json = new MemoryStream(file.Content, writable: false);
                        var r = await sp.GetRequiredService<SetupImportService>().ImportAsync(SetupImportService.Parse(json), CancellationToken.None);
                        return $"Начални данни: нови членове {r.MembersAdded}, нови сметки {r.AccountsAdded}, изравнени салда {r.BalancesReconciled}, копчинки +{r.PaymentsAdded} / обновени {r.PaymentsUpdated}, фишове {r.PayslipsImported}.";
                    }));
                    state.NotifyDataChanged();
                    break;
                default:
                    report($"Не разпознавам „{file.Name}“ ({detected.What}). Става: извлечение от банка (.csv, .xlsx), Money Manager (.xlsx), Interactive Brokers (.csv), касови бележки или начални данни (.json).");
                    break;
            }
        }
        catch (Exception ex) when (ex is FormatException or IOException or DomainException or System.Text.Json.JsonException or InvalidDataException)
        {
            report($"Вносът на „{file.Name}“ не успя: {ex.Message}");
        }
    }

    private async Task OpenStatementAsync(IStatementFormat format, IReadOnlyList<IReadOnlyList<string>> table, Action<string> report)
    {
        var statement = newStatement();
        statement.Imported = report;
        if (await statement.InitializeAsync(format, table))
        {
            dialogs.Show(statement);
        }
        else
        {
            report(statement.Error ?? $"Във файла няма движения от {format.Name}.");
        }
    }

    /// <summary>Money Manager is the user's own app, so its records belong to the "Аз" member.</summary>
    private Task<string> ImportMoneyManagerAsync(byte[] content) => scopes.RunAsync(async sp =>
    {
        var self = (await sp.GetRequiredService<ILookupQueries>().MembersAsync(CancellationToken.None)).FirstOrDefault(m => m.Role == MemberRole.Self);
        var owner = self is null ? Ownership.Shared : Ownership.Of(self.Id);
        using var xlsx = new MemoryStream(content, writable: false);
        var r = await sp.GetRequiredService<MoneyManagerImportService>().ImportAsync(xlsx, owner, CancellationToken.None);
        return $"Money Manager: внесени {r.Imported}, вече съществуващи {r.SkippedAsDuplicate}, нови сметки {r.AccountsCreated}, нови категории {r.CategoriesCreated}."
            + (r.Warnings.Count > 0 ? "\n" + string.Join('\n', r.Warnings) : string.Empty);
    });
}
