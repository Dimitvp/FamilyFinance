using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;

namespace FamilyFinance.Ui.Tests;

/// <summary>A password of 12 characters and more is typed blind only if one wants: every password field has an eye.</summary>
public sealed class PasswordFieldTests
{
    [AvaloniaFact]
    public async Task EveryPasswordField_HasAnEyeThatShowsWhatWasTyped()
    {
        await using var app = await AppUnderTest.StartAsync(AppUnderTest.Computer);
        await app.OpenPageAsync("Настройки");
        foreach (var expander in app.Window.GetVisualDescendants().OfType<Expander>())
        {
            expander.IsExpanded = true;
        }

        await AppUnderTest.SettleAsync();
        var fields = app.Window.GetVisualDescendants().OfType<TextBox>().Where(t => t.PasswordChar != default && t.IsEffectivelyVisible).ToList();
        Assert.NotEmpty(fields);
        foreach (var field in fields)
        {
            field.Text = "парола-за-проба";
            await AppUnderTest.SettleAsync(100);
            var eye = field.GetVisualDescendants().OfType<ToggleButton>().FirstOrDefault(b => b.IsEffectivelyVisible);
            Assert.True(eye is not null, $"Полето „{field.PlaceholderText}“ няма око.");
            eye!.IsChecked = true;
            Assert.True(field.RevealPassword, $"Окото на „{field.PlaceholderText}“ не показва паролата.");
        }
    }
}
