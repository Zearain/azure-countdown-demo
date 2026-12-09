using System.Globalization;
using Microsoft.JSInterop;

namespace CountdownWidget.Services;

public class TargetStore(IJSRuntime js)
{
    private const string Key = "countdown.target";

    public async Task<DateTimeOffset?> LoadAsync()
    {
        var stored = await js.InvokeAsync<string?>("localStorage.getItem", Key);
        return DateTimeOffset.TryParse(stored, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var target)
            ? target.ToUniversalTime()
            : null;
    }

    public async Task SaveAsync(DateTimeOffset target) =>
        await js.InvokeVoidAsync("localStorage.setItem", Key, target.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
}
