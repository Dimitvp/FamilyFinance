using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.ViewModels;
using FamilyFinance.Ui.Views;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.Tests;

/// <summary>
/// One copy of the app for one test: its own database and files, in a window the size of a phone or of a computer.
/// The test clicks and types like a person and reads what is on the screen.
/// </summary>
public sealed class AppUnderTest : IAsyncDisposable
{
    public static readonly Size Phone = new(412, 860);
    public static readonly Size Computer = new(1400, 900);

    private readonly string _folder;

    private AppUnderTest(string folder, ServiceProvider services, ShellViewModel shell, Window window) =>
        (_folder, Services, Shell, Window) = (folder, services, shell, window);

    public ServiceProvider Services { get; }

    public ShellViewModel Shell { get; }

    public Window Window { get; }

    /// <summary>
    /// Starts the app; with <paramref name="demo"/> the made-up household is there, otherwise it is new.
    /// <paramref name="replace"/> swaps services at the edge of the app (an AI service, a file picker) for fakes.
    /// </summary>
    public static async Task<AppUnderTest> StartAsync(Size size, bool demo = true, Action<IServiceCollection>? replace = null)
    {
        var folder = Directory.CreateTempSubdirectory("ff-ui-").FullName;
        var services = App.BuildServices(new NoFilePicker(), $"Data Source={Path.Combine(folder, "finance.db")}", Path.Combine(folder, "attachments"), replace: replace);
        App.EnsureDatabase(services);
        if (demo)
        {
            await Demo.SeedAsync(services);
        }

        var shell = services.GetRequiredService<ShellViewModel>();
        var window = new Window { Width = size.Width, Height = size.Height, Content = new ShellView { DataContext = shell } };
        window.Show();
        var app = new AppUnderTest(folder, services, shell, window);
        await SettleAsync();
        return app;
    }

    /// <summary>Lets the app finish what it started (loading, layout, drawing).</summary>
    public static async Task SettleAsync(int milliseconds = 600)
    {
        var until = DateTime.UtcNow.AddMilliseconds(milliseconds);
        do
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            await Task.Delay(15);
        }
        while (DateTime.UtcNow < until);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Waits until <paramref name="condition"/> holds, for at most a few seconds.</summary>
    public static async Task WaitForAsync(Func<bool> condition, string what)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            await SettleAsync(50);
        }

        Assert.True(condition(), $"Не дочаках: {what}");
    }

    public async Task OpenPageAsync(string title)
    {
        Shell.NavigateCommand.Execute(Shell.Navigation.Single(n => n.Title == title));
        await SettleAsync(1500);
    }

    /// <summary>What a person reads on the screen now (visible text, in order).</summary>
    public IReadOnlyList<string> VisibleTexts() =>
        [.. Window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && !string.IsNullOrWhiteSpace(t.Text)).Select(t => t.Text!)];

    public bool Shows(string text) => VisibleTexts().Any(t => t.Contains(text, StringComparison.Ordinal));

    /// <summary>Clicks the visible button with this text (or tooltip), as a person would.</summary>
    public async Task ClickAsync(string text)
    {
        var button = Window.GetVisualDescendants().OfType<Button>()
            .Where(b => b.IsEffectivelyVisible && b.IsEffectivelyEnabled)
            .FirstOrDefault(b => Says(b, text))
            ?? throw new InvalidOperationException($"Няма видим бутон „{text}“. На екрана: {string.Join(" | ", VisibleTexts().Take(40))}");
        var centre = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), Window)!.Value;
        Window.MouseDown(centre, MouseButton.Left);
        Window.MouseUp(centre, MouseButton.Left);
        await SettleAsync();
    }

    /// <summary>Clicks a visible text that is not a button (a row in a list), as a person would.</summary>
    public async Task ClickTextAsync(string text)
    {
        var block = Window.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.IsEffectivelyVisible && t.Text == text)
            ?? throw new InvalidOperationException($"Няма видим текст „{text}“.");
        var centre = block.TranslatePoint(new Point(block.Bounds.Width / 2, block.Bounds.Height / 2), Window)!.Value;
        Window.MouseDown(centre, MouseButton.Left);
        Window.MouseUp(centre, MouseButton.Left);
        await SettleAsync();
    }

    /// <summary>Types into the visible field with this placeholder, then presses Enter if asked.</summary>
    public async Task TypeAsync(string placeholder, string text, bool enter = false)
    {
        var field = Field(placeholder);
        field.Focus();
        field.SelectAll();
        Window.KeyTextInput(text);
        if (enter)
        {
            Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        }

        await SettleAsync();
    }

    /// <summary>The text now in the visible field with this placeholder.</summary>
    public string TextIn(string placeholder) => Field(placeholder).Text ?? string.Empty;

    /// <summary>Where on the screen (top to bottom) a visible text is; to check the order things are shown in.</summary>
    public double TopOf(string text)
    {
        var block = Window.GetVisualDescendants().OfType<TextBlock>().First(t => t.IsEffectivelyVisible && t.Text == text);
        return block.TranslatePoint(default, Window)!.Value.Y;
    }

    /// <summary>A text field, or the text field inside a box that also suggests (AutoCompleteBox).</summary>
    private TextBox Field(string placeholder)
    {
        var visible = Window.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c.IsEffectivelyEnabled);
        return visible.FirstOrDefault(c => c is TextBox t && t.PlaceholderText == placeholder && !t.GetVisualAncestors().OfType<AutoCompleteBox>().Any()) as TextBox
            ?? visible.OfType<AutoCompleteBox>().Where(a => a.PlaceholderText == placeholder).SelectMany(a => a.GetVisualDescendants().OfType<TextBox>()).FirstOrDefault()
            ?? throw new InvalidOperationException($"Няма видимо поле „{placeholder}“.");
    }

    /// <summary>What the screen shows, saved for a person to look at (in the test results).</summary>
    public void Snap(string name)
    {
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        var folder = Environment.GetEnvironmentVariable("FAMILYFINANCE_SCREENS") is { Length: > 0 } given ? given : Path.Combine(AppContext.BaseDirectory, "screens");
        Directory.CreateDirectory(folder);
        Window.CaptureRenderedFrame()?.Save(Path.Combine(folder, name + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
    }

    public async ValueTask DisposeAsync()
    {
        Window.Close();
        await Services.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // a file still held for a moment; the temporary folder is cleaned by the system
        }
    }

    private static bool Says(Button button, string text) =>
        (button.Content is string s && s.Contains(text, StringComparison.Ordinal))
        || button.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains(text, StringComparison.Ordinal) == true)
        || (ToolTip.GetTip(button) as string)?.Contains(text, StringComparison.Ordinal) == true;

    private sealed class NoFilePicker : IFilePicker
    {
        public Task<Stream?> OpenAsync(string title, string extension) => Task.FromResult<Stream?>(null);

        public Task<IReadOnlyList<string>> PickFilesAsync(string title, string typeName, IReadOnlyList<string> extensions) => Task.FromResult<IReadOnlyList<string>>([]);

        public Task<string?> PickFolderAsync(string title) => Task.FromResult<string?>(null);

        public Task<PickedFile?> PickFileAsync(string title, string typeName, IReadOnlyList<string> extensions) => Task.FromResult<PickedFile?>(null);

        public Task<Stream?> SaveAsync(string title, string suggestedName, string extension) => Task.FromResult<Stream?>(null);
    }
}
