using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Sync;
using FamilyFinance.Ui.Services;
using FamilyFinance.Infrastructure.Crypto;
using FamilyFinance.Infrastructure.Relay;
using FamilyFinance.Infrastructure.Sync;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels;

/// <summary>
/// Settings → Синхронизация: connect this computer to the family on the relay (first computer, or joining one),
/// and keep it in step — at start, every few minutes and on demand.
/// </summary>
public sealed partial class SyncViewModel : ViewModelBase, IDisposable
{
    private readonly IScopeRunner scopes;
    private readonly SyncConnection connection;
    private readonly AppState state;
    private readonly RelayNotifications notifications;
    private readonly AppLog log;
    private readonly AppActivity activity;
    private bool _again;
    private bool _registered;
    private int _soonRequests;

    /// <summary>How long one sync may spend putting photos on the server; the rest go with the next ones.</summary>
    private static readonly TimeSpan PhotoBudget = TimeSpan.FromSeconds(20);

    public SyncViewModel(IScopeRunner scopes, SyncConnection connection, AppState state, RelayNotifications notifications, SyncSwitch logging, AppLog log, AppActivity activity)
    {
        (this.scopes, this.connection, this.state, this.notifications, this.log, this.activity) = (scopes, connection, state, notifications, log, activity);
        activity.CameBack += (_, _) =>
        {
            if (IsConnected)
            {
                SyncSoon(TimeSpan.FromSeconds(1)); // what changed elsewhere while the app was put away
            }
        };
        ArgumentNullException.ThrowIfNull(logging);
        // Something new from the family: fetch it in a moment. Something saved here: send it in a moment.
        notifications.Changed += (_, _) => SyncSoon(TimeSpan.FromSeconds(1));
        logging.ChangesLogged += (_, _) => SyncSoon(TimeSpan.FromSeconds(3));
    }

    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);
    private readonly SemaphoreSlim _once = new(1, 1);
    private CancellationTokenSource? _automatic;

    public bool IsAvailable => connection.IsAvailable;

    public bool IsConnected => connection.Identity is not null;

    public bool IsNotConnected => IsAvailable && !IsConnected;

    public string ConnectedAs => connection.Identity is { } identity ? $"Свързан като {identity.Username}." : string.Empty;

    /// <summary>Joined by invitation: the member has no password login of their own yet.</summary>
    public bool NeedsLogin => connection.Identity is { Username.Length: 0 };

    /// <summary>Connected, but other computers cannot join yet: the authenticator was not confirmed.</summary>
    public bool NeedsAuthenticator => connection.Identity is { LoginReady: false } && !NeedsLogin;

    // Inviting
    [ObservableProperty]
    private string? _inviteCode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WaitingSafetyCode))]
    private InviteeWaiting? _waiting;

    public string? WaitingSafetyCode => Waiting?.SafetyCode;

    // Joining by invitation
    [ObservableProperty]
    private string _invitationInput = string.Empty;

    [ObservableProperty]
    private string? _joinSafetyCode;

    [ObservableProperty]
    private string? _status;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteFamilyCommand), nameof(CreateCommand), nameof(JoinCommand), nameof(ConfirmAuthenticatorCommand), nameof(SyncNowCommand), nameof(InviteCommand), nameof(AcceptInvitationCommand), nameof(StartInvitationJoinCommand), nameof(FinishInvitationJoinCommand), nameof(SetUpLoginCommand))]
    private bool _isBusy;

    // First computer
    [ObservableProperty]
    private string _username = string.Empty;

    [ObservableProperty]
    private string _password = string.Empty;

    [ObservableProperty]
    private string _passwordAgain = string.Empty;

    /// <summary>Shown once, right after the family is made.</summary>
    [ObservableProperty]
    private string? _recoveryText;

    [ObservableProperty]
    private Bitmap? _authenticatorQr;

    [ObservableProperty]
    private string? _authenticatorSecret;

    [ObservableProperty]
    private string _authenticatorCode = string.Empty;

    // Another computer
    [ObservableProperty]
    private string _joinUsername = string.Empty;

    [ObservableProperty]
    private string _joinPassword = string.Empty;

    [ObservableProperty]
    private string _joinRecovery = string.Empty;

    [ObservableProperty]
    private string _joinCode = string.Empty;

    private bool IsIdle => !IsBusy;

    /// <summary>At start: sync now and then every <see cref="Interval"/>, while connected.</summary>
    public void StartAutomatic()
    {
        _automatic?.Cancel();
        if (!IsConnected)
        {
            return;
        }

        _automatic = new CancellationTokenSource();
        var token = _automatic.Token;
        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(Interval);
            do
            {
                if (activity.IsInBackground)
                {
                    continue; // the phone may have no network now; coming back syncs at once
                }

                await ListenAsync(token).ConfigureAwait(false); // again after a lost connection
                await Dispatcher.UIThread.InvokeAsync(() => SyncCoreAsync(quiet: true));
            }
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false));
        }, token);
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task CreateAsync()
    {
        if (!CheckPassword())
        {
            return;
        }

        await RunAsync("Създавам семейството…", async () =>
        {
            var created = await scopes.RunAsync(sp => sp.GetRequiredService<RelaySetup>().CreateFamilyAsync(Username, Password, CancellationToken.None));
            (Password, PasswordAgain) = (string.Empty, string.Empty);
            RecoveryText = created.RecoverySecret.ToKitText();
            ShowAuthenticator(created.Authenticator);
            Refresh();
            Status = "Семейството е създадено. Сега: 1) препиши тайната от комплекта на хартия; 2) сканирай QR кода с приложение за кодове и въведи 6-те цифри.";
            await SyncCoreAsync(quiet: true); // the first copy of what is already here
            StartAutomatic();
        });
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task SetUpLoginAsync()
    {
        if (!CheckPassword())
        {
            return;
        }

        await RunAsync("Създавам входа…", async () =>
        {
            var created = await scopes.RunAsync(sp => sp.GetRequiredService<RelaySetup>().SetUpLoginAsync(Username, Password, CancellationToken.None));
            (Password, PasswordAgain) = (string.Empty, string.Empty);
            RecoveryText = created.RecoverySecret.ToKitText();
            ShowAuthenticator(created.Authenticator);
            Refresh();
            Status = "Входът е създаден. Запиши тайната от комплекта и добави кода в приложението за кодове.";
        });
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task InviteAsync() => RunAsync("Създавам покана…", async () =>
    {
        InviteCode = await scopes.RunAsync(sp => sp.GetRequiredService<MemberInvitations>().InviteAsync(CancellationToken.None));
        Status = "Дай кода на човека (важи 24 часа, веднъж). Когато го въведе, натисни „Провери за отговор“.";
    });

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task CheckInvitationsAsync() => RunAsync("Проверявам…", async () =>
    {
        var waiting = await scopes.RunAsync(sp => sp.GetRequiredService<MemberInvitations>().WaitingAsync(CancellationToken.None));
        Waiting = waiting.Count > 0 ? waiting[0] : null;
        Status = Waiting is null
            ? "Още никой не е отговорил на поканата."
            : "Сверете кода по-долу с кода на екрана на другия човек — лично или по телефона. Приеми само ако е същият.";
    });

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task AcceptInvitationAsync() => RunAsync("Приемам…", async () =>
    {
        var waiting = Waiting ?? throw new InvalidOperationException("Няма чакаща покана.");
        await scopes.RunAsync(async sp =>
        {
            await sp.GetRequiredService<MemberInvitations>().AcceptAsync(waiting, CancellationToken.None);
            return true;
        });
        (Waiting, InviteCode) = (null, null);
        Status = "Приет. На другото устройство натисни „Готово, кодът съвпада“.";
    });

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task StartInvitationJoinAsync()
    {
        try
        {
            _ = Infrastructure.Relay.InviteCodes.ParseInvitation(InvitationInput);
        }
        catch (FormatException)
        {
            Status = "Кодът за покана започва с FFP1 и има още 32 знака.";
            return;
        }

        await RunAsync("Свързвам…", async () =>
        {
            var joining = await scopes.RunAsync(sp => sp.GetRequiredService<MemberInvitations>().StartJoinAsync(InvitationInput, CancellationToken.None));
            JoinSafetyCode = joining.SafetyCode;
            Status = "Сверете този код с човека, който те покани. Когато той приеме, натисни „Готово, кодът съвпада“.";
        });
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task FinishInvitationJoinAsync() => RunAsync("Проверявам…", async () =>
    {
        if (!await scopes.RunAsync(sp => sp.GetRequiredService<MemberInvitations>().FinishJoinAsync(CancellationToken.None)))
        {
            Status = "Поканата още не е приета. Опитай пак след малко.";
            return;
        }

        (InvitationInput, JoinSafetyCode) = (string.Empty, null);
        Refresh();
        await SyncCoreAsync(quiet: false);
        StartAutomatic();
        Status = "Свързан. Сега си създай вход (имейл и парола), за да можеш да добавяш свои устройства и да възстановиш достъпа.";
    });

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task RestartAuthenticatorAsync() => RunAsync("Нов код…", async () =>
        ShowAuthenticator(await scopes.RunAsync(sp => sp.GetRequiredService<RelaySetup>().StartAuthenticatorAsync(CancellationToken.None))));

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task ConfirmAuthenticatorAsync() => RunAsync("Проверявам кода…", async () =>
    {
        await scopes.RunAsync(async sp =>
        {
            await sp.GetRequiredService<RelaySetup>().ConfirmAuthenticatorAsync(AuthenticatorCode, CancellationToken.None);
            return true;
        });
        (AuthenticatorQr, AuthenticatorSecret, AuthenticatorCode) = (null, null, string.Empty);
        Refresh();
        Status = "Готово. Сега на телефона (или друго свое устройство) избери ② „Свържи това устройство към семейството си“ с имейла, паролата, тайната от комплекта и код от приложението.";
    });

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task JoinAsync()
    {
        RecoverySecret secret;
        try
        {
            secret = RecoverySecret.Parse(JoinRecovery);
        }
        catch (FormatException)
        {
            Status = "Тайната от комплекта започва с FF1 и има още 32 знака.";
            return;
        }

        await RunAsync("Свързвам… (паролата се проверява няколко секунди)", async () =>
        {
            await scopes.RunAsync(async sp =>
            {
                await sp.GetRequiredService<RelaySetup>().JoinAsync(JoinUsername, JoinPassword, secret, JoinCode, CancellationToken.None);
                return true;
            });
            (JoinPassword, JoinRecovery, JoinCode) = (string.Empty, string.Empty, string.Empty);
            Refresh();
            await SyncCoreAsync(quiet: false);
            StartAutomatic();
        });
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task SyncNowAsync() => SyncCoreAsync(quiet: false);

    /// <summary>Typed by hand before the family can be deleted from the server.</summary>
    public const string DeleteWord = "ИЗТРИЙ";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteFamilyCommand))]
    private string _deleteConfirmation = string.Empty;

    private bool CanDeleteFamily => IsIdle && string.Equals(DeleteConfirmation.Trim().ToUpperInvariant(), DeleteWord, StringComparison.Ordinal);

    [RelayCommand(CanExecute = nameof(CanDeleteFamily))]
    private Task DeleteFamilyAsync() => RunAsync("Изтривам семейството от сървъра…", async () =>
    {
        _automatic?.Cancel();
        await notifications.StopAsync();
        await scopes.RunAsync(async sp =>
        {
            await sp.GetRequiredService<RelaySetup>().DeleteFamilyAsync(CancellationToken.None);
            return true;
        });
        (DeleteConfirmation, _registered) = (string.Empty, false);
        Refresh();
        Status = "Семейството е изтрито от сървъра. Данните на това устройство остават; другите устройства вече не се синхронизират.";
    });

    [RelayCommand]
    private void Disconnect()
    {
        _automatic?.Cancel();
        _ = notifications.StopAsync();
        connection.Disconnect();
        _registered = false;
        Refresh();
        Status = "Компютърът не е свързан. Данните му остават тук, а тези на семейството — на сървъра.";
    }

    public void Dispose()
    {
        _automatic?.Cancel();
        _automatic?.Dispose();
        _once.Dispose();
        AuthenticatorQr?.Dispose();
    }

    private async Task SyncCoreAsync(bool quiet)
    {
        if (!IsConnected)
        {
            return;
        }

        if (!await _once.WaitAsync(0))
        {
            _again = true; // one at a time; whatever came in meanwhile is fetched right after
            return;
        }

        try
        {
            IsBusy = true;
            var report = await scopes.RunInBackgroundAsync(async sp =>
            {
                if (!_registered)
                {
                    await sp.GetRequiredService<DeviceRegistry>().RegisterThisDeviceAsync(CancellationToken.None); // once a run: name and member, for the others' list
                    _registered = true;
                }

                return await sp.GetRequiredService<SyncService>().SyncAsync(CancellationToken.None);
            }); // off the screen's thread
            var changedHere = report.Pulled.Applied + report.Pulled.Deleted;
            if (changedHere > 0)
            {
                state.NotifyDataChanged();
            }

            if (!quiet || changedHere > 0 || report.Published > 0)
            {
                Status = $"Синхронизирано в {DateTime.Now:HH:mm}: изпратени {report.Published}, получени {report.Pulled.Received} промени.";
            }

            await SharePhotosAsync();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or RelayException)
        {
            Status = $"Синхронизацията не успя ({DateTime.Now:HH:mm}): {Explain(ex)}";
        }
        finally
        {
            IsBusy = false;
            _once.Release();
        }

        if (_again)
        {
            _again = false;
            await SyncCoreAsync(quiet: true);
        }
    }

    /// <summary>
    /// Puts this device's new photos on the server for the family's other devices. A problem here never fails the sync
    /// itself: the photos simply wait for the next one.
    /// </summary>
    private async Task SharePhotosAsync()
    {
        try
        {
            var shared = await scopes.RunLongInBackgroundAsync(sp => sp.GetRequiredService<AttachmentCopies>().ShareAsync(PhotoBudget, CancellationToken.None));
            if (shared.ServerFull)
            {
                Status = "Мястото за снимки на сървъра е запълнено — новите снимки остават само на това устройство.";
            }
            else if (shared.Uploaded > 0 || shared.Left > 0)
            {
                PhotoStatus = shared.Left > 0
                    ? $"Снимки за другите устройства: качени {shared.Uploaded}, остават {shared.Left} (продължава при следващата синхронизация)."
                    : $"Снимки за другите устройства: качени {shared.Uploaded}.";
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or RelayException or IOException)
        {
            log.Error("Качване на снимки", ex);
        }
    }

    /// <summary>How the photos of this device are reaching the others; empty when there is nothing to tell.</summary>
    [ObservableProperty]
    private string _photoStatus = string.Empty;

    /// <summary>One sync after a short pause; requests within the pause share it.</summary>
    private void SyncSoon(TimeSpan delay)
    {
        if (!IsConnected || Interlocked.Increment(ref _soonRequests) > 1)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            await Task.Delay(delay).ConfigureAwait(false);
            Interlocked.Exchange(ref _soonRequests, 0);
            await Dispatcher.UIThread.InvokeAsync(() => SyncCoreAsync(quiet: true));
        });
    }

    private async Task ListenAsync(CancellationToken cancellationToken)
    {
        try
        {
            await notifications.EnsureStartedAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or RelayException or InvalidOperationException or TaskCanceledException or Microsoft.AspNetCore.SignalR.HubException)
        {
            // Without notifications the timer still syncs; the next tick tries again.
        }
    }

    private async Task RunAsync(string working, Func<Task> work)
    {
        IsBusy = true;
        Status = working;
        try
        {
            await work();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or RelayException or InvalidOperationException)
        {
            Status = Explain(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static string Explain(Exception ex) => ex switch
    {
        RelayException { Status: System.Net.HttpStatusCode.Unauthorized } => "Грешен имейл, парола, тайна от комплекта или код. След 5 грешни опита входът се заключва за 15 минути.",
        RelayException { Status: System.Net.HttpStatusCode.Conflict } => "Този имейл вече е зает.",
        RelayException { Status: System.Net.HttpStatusCode.Forbidden } => "Сървърът не приема това устройство: достъпът му до семейството е отнет от друго устройство.",
        RelayException { Status: System.Net.HttpStatusCode.TooManyRequests } => "Твърде много опити. Изчакай минута.",
        RelayException { Status: System.Net.HttpStatusCode.BadRequest } => "Сървърът не прие данните (например грешен код).",
        RelayException { Status: System.Net.HttpStatusCode.NotFound } => "Кодът не е намерен: грешен, изтекъл (важи 24 часа) или вече използван.",
        RelayException relay => relay.Message,
        InvalidOperationException when ex.Message.Contains("not signed by the person", StringComparison.Ordinal) =>
            "Отговорът не е от човека, който те покани. Не продължавай и създай нова покана.",
        InvalidOperationException when ex.Message.Contains("already has data", StringComparison.Ordinal) =>
            "Това устройство вече има свои данни. Свързва се само устройство с празна база, за да не се удвоят записите. Ако това е устройството с данните ти, избери ① „Създай семейство“.",
        HttpRequestException or TaskCanceledException => "Няма връзка със сървъра. Опитай по-късно.",
        _ => ex.Message,
    };

    private bool CheckPassword()
    {
        if (string.IsNullOrWhiteSpace(Username) || Password.Length < 12)
        {
            Status = "Въведи имейл и парола от поне 12 знака.";
            return false;
        }

        if (Password != PasswordAgain)
        {
            Status = "Двете пароли не съвпадат.";
            return false;
        }

        return true;
    }

    private void ShowAuthenticator(TotpSetupResponse authenticator)
    {
        AuthenticatorSecret = authenticator.Secret;
        using var qr = new QRCoder.QRCodeGenerator();
        using var data = qr.CreateQrCode(authenticator.Uri, QRCoder.QRCodeGenerator.ECCLevel.M);
        var png = new QRCoder.PngByteQRCode(data).GetGraphic(6);
        AuthenticatorQr?.Dispose();
        AuthenticatorQr = new Bitmap(new MemoryStream(png));
    }

    private void Refresh()
    {
        OnPropertyChanged(nameof(IsConnected));
        OnPropertyChanged(nameof(IsNotConnected));
        OnPropertyChanged(nameof(ConnectedAs));
        OnPropertyChanged(nameof(NeedsAuthenticator));
        OnPropertyChanged(nameof(NeedsLogin));
    }
}
