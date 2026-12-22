using System.Net.Http;
using System.Text.Json;

namespace OwOWinDeployer.App.Services.Pets;

/// <summary>Pets that people contributed to the project's repository: the folder <c>pets/</c>, listed in
/// <c>pets/index.json</c>. Every one was reviewed in a pull request, but is still read as if from a stranger.</summary>
public static class PetCommunity
{
    private const int MaxPets = 300;
    public static readonly string BaseUrl = $"https://raw.githubusercontent.com/{AppInfo.Repo}/main/pets/";
    public static readonly string GuideUrl = $"https://github.com/{AppInfo.Repo}/blob/main/docs/wiki/";
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = PetDesign.MaxFileBytes };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("OwO-Win-Deployer");
        return http;
    }

    /// <summary>File names from an index; anything that is not a plain pet file name is refused.</summary>
    public static IReadOnlyList<string> ReadIndex(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.GetProperty("pets").EnumerateArray().Select(p => p.GetString() ?? "")
            .Where(f => f.EndsWith(PetLibrary.Extension, StringComparison.Ordinal) && PetDesign.IdPattern.IsMatch(f[..^PetLibrary.Extension.Length]))
            .Distinct().Take(MaxPets).ToList();
    }

    /// <summary>Everything on offer. A pet that this version cannot show is left out.</summary>
    public static async Task<IReadOnlyList<PetDesign>> LoadAsync(Func<string, Task<string>>? get = null)
    {
        get ??= file => Http.GetStringAsync(BaseUrl + file);
        var files = ReadIndex(await get("index.json"));
        using var few = new SemaphoreSlim(6);
        var pets = await Task.WhenAll(files.Select(async file =>
        {
            await few.WaitAsync();
            try { return PetDesign.Parse(await get(file)) is var pet && pet.Id + PetLibrary.Extension == file && !PetLibrary.IsBuiltInId(pet.Id) ? pet : null; }
            catch (Exception e) when (e is PetDesignException or HttpRequestException or TaskCanceledException) { return null; }
            finally { few.Release(); }
        }));
        return pets.OfType<PetDesign>().ToList();
    }
}
