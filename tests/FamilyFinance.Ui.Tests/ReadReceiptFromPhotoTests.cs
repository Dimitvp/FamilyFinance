using Avalonia.Headless.XUnit;
using FamilyFinance.Application.Receipts.Reading;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.ViewModels;
using FamilyFinance.Ui.ViewModels.Dialogs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SkiaSharp;

namespace FamilyFinance.Ui.Tests;

/// <summary>
/// "Прочети от снимка" in the receipt editor, with a made-up AI service in place of the real one: the form is filled
/// from its answer, a refusal is shown, and a slow read can be stopped. No network, no key.
/// </summary>
public sealed class ReadReceiptFromPhotoTests : IDisposable
{
    private const string Answer = """
        {"store": "Магазин Ябълка", "date": "2026-11-10", "time": "18:42", "currency": "EUR", "total": 4.78,
         "lines": [
           {"name": "Мляко 1 л", "quantity": 2, "unit": "pcs", "unit_price": 1.64, "total": 3.28},
           {"name": "Хляб", "quantity": 1, "unit": "pcs", "unit_price": 1.50, "total": 1.50}
         ]}
        """;

    private readonly string _photo = PhotoFile();

    [AvaloniaFact]
    public async Task OnAComputer_APickedPhoto_FillsTheForm_ForTheUserToCheck()
    {
        var vision = new FakeVision(_ => Task.FromResult(Answer));
        await using var app = await StartAsync(AppUnderTest.Computer, vision, picker: new OnePhotoPicker(_photo));
        var editor = await OpenNewReceiptAsync(app);

        await app.ClickAsync("Прочети от снимка");
        await AppUnderTest.WaitForAsync(() => editor.Lines.Rows.Count == 2, "прочетените продукти");

        Assert.Equal("Магазин Ябълка", editor.Store);
        Assert.Equal("18:42", editor.Time);
        Assert.Equal(["Мляко 1 л", "Хляб"], editor.Lines.Rows.Select(l => l.Product));
        Assert.Contains("провери", editor.ReadNotes, StringComparison.Ordinal);
        Assert.Null(editor.Error);
        Assert.Equal("модел-тест", vision.Request!.Model);
        Assert.Equal("image/jpeg", vision.Request.MediaType);
        Assert.Equal(new byte[] { 0xFF, 0xD8 }, vision.Request.Image[..2]); // sent as JPEG whatever the file was
    }

    [AvaloniaFact]
    public async Task AReceiptInLei_IsFilledInLei()
    {
        var vision = new FakeVision(_ => Task.FromResult(Answer.Replace("EUR", "RON", StringComparison.Ordinal)));
        await using var app = await StartAsync(AppUnderTest.Computer, vision, picker: new OnePhotoPicker(_photo));
        var editor = await OpenNewReceiptAsync(app);

        await app.ClickAsync("Прочети от снимка");
        await AppUnderTest.WaitForAsync(() => editor.Lines.Rows.Count == 2, "прочетените продукти");

        Assert.Equal("RON", editor.Lines.Currency);
        Assert.Contains("RON", editor.ReadNotes, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task OnAPhone_TheCameraOpens_AndTheGalleryIsOneTapAway()
    {
        var vision = new FakeVision(_ => Task.FromResult(Answer));
        await using var app = await StartAsync(AppUnderTest.Phone, vision, camera: new FakeCamera(_photo));
        var editor = await OpenNewReceiptAsync(app);
        app.Snap("phone-receipt-read-from-photo");
        Assert.Empty(Layout.Problems(app.Window));

        await app.ClickAsync("Прочети от снимка");
        await AppUnderTest.WaitForAsync(() => editor.Lines.Rows.Count == 2, "продуктите от снимката с камерата");

        Assert.True(editor.CanTakePhoto);
        Assert.NotNull(vision.Request);
    }

    [AvaloniaFact]
    public async Task ARefusal_IsShown_AndTheFormIsLeftAsItWas()
    {
        var vision = new FakeVision(_ => throw new AiReadingException("Claude (Anthropic) не прие API ключа. Провери го в Настройки."));
        await using var app = await StartAsync(AppUnderTest.Computer, vision, picker: new OnePhotoPicker(_photo));
        var editor = await OpenNewReceiptAsync(app);
        editor.Store = "Писано на ръка";

        await app.ClickAsync("Прочети от снимка");
        await AppUnderTest.WaitForAsync(() => editor.Error is not null, "съобщението за отказа");

        Assert.Contains("API ключа", editor.Error, StringComparison.Ordinal);
        Assert.Equal("Писано на ръка", editor.Store);
        Assert.False(editor.IsReading);
    }

    [AvaloniaFact]
    public async Task ASlowRead_CanBeStopped_WithoutAnError()
    {
        var vision = new FakeVision(async cancellationToken =>
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return Answer;
        });
        await using var app = await StartAsync(AppUnderTest.Computer, vision, picker: new OnePhotoPicker(_photo));
        var editor = await OpenNewReceiptAsync(app);

        await app.ClickAsync("Прочети от снимка");
        await AppUnderTest.WaitForAsync(() => app.Shows("Чета снимката"), "че чете");
        await app.ClickAsync("Спри");
        await AppUnderTest.WaitForAsync(() => !editor.IsReading, "спирането");

        Assert.True(vision.WasCancelled);
        Assert.Null(editor.Error);
        Assert.Equal("Четенето е спряно.", editor.ReadNotes);
        Assert.Equal(string.Empty, editor.Store);
    }

    public void Dispose() => File.Delete(_photo);

    private static Task<AppUnderTest> StartAsync(Avalonia.Size size, FakeVision vision, IFilePicker? picker = null, ICameraCapture? camera = null) =>
        AppUnderTest.StartAsync(size, replace: services =>
        {
            services.RemoveAll<IVisionModelClient>();
            services.AddSingleton<IVisionModelClient>(vision);
            services.AddSingleton<IAiReaderSettingsStore>(new ReadingOn());
            if (picker is not null)
            {
                services.AddSingleton(picker);
            }

            if (camera is not null)
            {
                services.AddSingleton(camera);
            }
        });

    private static async Task<ReceiptEditorViewModel> OpenNewReceiptAsync(AppUnderTest app)
    {
        await app.OpenPageAsync("Бележки");
        await app.ClickAsync("Нова");
        await AppUnderTest.WaitForAsync(() => app.Shows("Прочети от снимка"), "бутона за четене от снимка");
        return Assert.IsType<ReceiptEditorViewModel>(app.Services.GetRequiredService<DialogHost>().Current);
    }

    /// <summary>A small white picture standing in for a receipt photo; PNG, so the test also sees it turned into JPEG.</summary>
    private static string PhotoFile()
    {
        using var bitmap = new SKBitmap(60, 90);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        var path = Path.Combine(Path.GetTempPath(), $"ff-receipt-{Guid.NewGuid():N}.png");
        File.WriteAllBytes(path, png.ToArray());
        return path;
    }

    /// <summary>Answers like a provider would, and remembers what it was sent.</summary>
    private sealed class FakeVision(Func<CancellationToken, Task<string>> answer) : IVisionModelClient
    {
        public AiProvider Provider => AiProvider.Anthropic;

        public VisionRequest? Request { get; private set; }

        public bool WasCancelled { get; private set; }

        public async Task<string> ReadAsync(VisionRequest request, CancellationToken cancellationToken)
        {
            Request = request;
            try
            {
                return await answer(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                WasCancelled = true;
                throw;
            }
        }
    }

    /// <summary>Reading turned on, with a key, and nothing written to the real settings file.</summary>
    private sealed class ReadingOn : IAiReaderSettingsStore
    {
        public AiReaderSettings AiReader { get; } = new(true, AiProvider.Anthropic, "модел-тест", "ключ-тест");

        public bool HasAiKey(AiProvider provider) => true;

        public string AiModel(AiProvider provider) => AiReader.Model;

        public void SaveAiReader(bool enabled, AiProvider provider, string model)
        {
        }

        public void SaveAiKey(AiProvider provider, string? key)
        {
        }
    }

    private sealed class OnePhotoPicker(string path) : IFilePicker
    {
        public Task<Stream?> OpenAsync(string title, string extension) => Task.FromResult<Stream?>(null);

        public Task<IReadOnlyList<string>> PickFilesAsync(string title, string typeName, IReadOnlyList<string> extensions) =>
            Task.FromResult<IReadOnlyList<string>>([path]);

        public Task<string?> PickFolderAsync(string title) => Task.FromResult<string?>(null);

        public Task<PickedFile?> PickFileAsync(string title, string typeName, IReadOnlyList<string> extensions) => Task.FromResult<PickedFile?>(null);

        public Task<Stream?> SaveAsync(string title, string suggestedName, string extension) => Task.FromResult<Stream?>(null);
    }

    private sealed class FakeCamera(string path) : ICameraCapture
    {
        public bool IsAvailable => true;

        public Task<string?> TakePhotoAsync() => Task.FromResult<string?>(path);
    }
}
