using System.Net;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.Tests.Unit.Fakes;
using FamilyFinance.Ui.ViewModels;

namespace FamilyFinance.Ui.Tests.Unit;

/// <summary>„Версия и обновления“ on its own: what the check says when it finds something, nothing, or fails.</summary>
public sealed class UpdatesViewModelTests
{
    private readonly FakeUpdates _updates = new();
    private readonly UpdatesViewModel _viewModel;

    public UpdatesViewModelTests() => _viewModel = new UpdatesViewModel(_updates, new InlineUiThread());

    [Fact]
    public async Task NewVersion_IsOffered()
    {
        _updates.Available = new AvailableUpdate("1.0.500", " Нещо ново ");

        await _viewModel.CheckCommand.ExecuteAsync(null);

        Assert.True(_viewModel.IsUpdateAvailable);
        Assert.Equal("Има нова версия 1.0.500.", _viewModel.Status);
        Assert.Equal("Нещо ново", _viewModel.Notes);
    }

    [Fact]
    public async Task NoNewVersion_SaysItIsTheLatest()
    {
        await _viewModel.CheckCommand.ExecuteAsync(null);

        Assert.False(_viewModel.IsUpdateAvailable);
        Assert.Equal("Имаш последната версия.", _viewModel.Status);
    }

    [Fact]
    public async Task FailedCheck_SaysWhy_AndAsksForNoToken()
    {
        _updates.Failure = new HttpRequestException("няма мрежа", null, HttpStatusCode.ServiceUnavailable);

        await _viewModel.CheckCommand.ExecuteAsync(null);

        Assert.Equal("Проверката не успя. Провери връзката и опитай пак. (няма мрежа)", _viewModel.Status);
    }

    [Fact]
    public async Task FailedCheckOnStartup_StaysQuiet()
    {
        _updates.Failure = new HttpRequestException("няма мрежа");

        await _viewModel.CheckSilentlyAsync();

        Assert.Null(_viewModel.Status);
        Assert.False(_viewModel.IsUpdateAvailable);
    }

    private sealed class FakeUpdates : IUpdateService
    {
        public AvailableUpdate? Available { get; set; }

        public Exception? Failure { get; set; }

        public bool IsInstalled => true;

        public string CurrentVersion => "1.0.1";

        public string? HowToUpdate => null;

        public Task<AvailableUpdate?> CheckAsync(CancellationToken cancellationToken) =>
            Failure is null ? Task.FromResult(Available) : Task.FromException<AvailableUpdate?>(Failure);

        public Task DownloadAndRestartAsync(Action<int> progress, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
