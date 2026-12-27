using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OwOWinDeployer.App.Services.Software;

public enum StarAnswer
{
    Starred,
    NotStarred,
    /// <summary>No public stars at all: none given, or the profile is private. GitHub does not say which.</summary>
    NothingVisible,
    NoSuchUser,
    /// <summary>GitHub allows 60 questions an hour without a login.</summary>
    TooMany,
    Unreachable,
}

/// <summary>Finds out whether a GitHub user has starred this project. Only the name is sent, and only to GitHub.
/// The list of a project's stargazers needs a login, the list of a user's stars does not.</summary>
public static partial class StarCheck
{
    /// <summary>The number of the project on GitHub, which stays when the project is renamed.</summary>
    private const long ProjectId = 1276616637;
    /// <summary>The project cannot have been starred before it existed, so older stars need not be read.</summary>
    private static readonly DateTimeOffset ProjectCreated = new(2026, 6, 22, 0, 0, 0, TimeSpan.Zero);
    private const int PageSize = 100, MostPages = 20;

    [GeneratedRegex(@"^(?:(?:https?://)?(?:www\.)?github\.com/|@)?([A-Za-z0-9](?:[A-Za-z0-9_-]{0,38}))/?$", RegexOptions.IgnoreCase)]
    private static partial Regex Name();

    /// <summary>The user name in what was typed; also takes "@name" and the address of the profile. Null when it cannot be one.</summary>
    public static string? UserIn(string? typed) => Name().Match(typed?.Trim() ?? "") is { Success: true } m ? m.Groups[1].Value : null;

    public static async Task<StarAnswer> AskAsync(string user, CancellationToken ct = default)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("OwO-Win-Deployer");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github.star+json");   // with the time of each star
        return await AskAsync(user, async url =>
        {
            using var reply = await http.GetAsync(url, ct);
            return (reply.StatusCode, await reply.Content.ReadAsStringAsync(ct));
        });
    }

    internal static async Task<StarAnswer> AskAsync(string user, Func<string, Task<(HttpStatusCode Status, string Body)>> get)
    {
        try
        {
            for (var page = 1; page <= MostPages; page++)
            {
                var (status, body) = await get($"https://api.github.com/users/{Uri.EscapeDataString(user)}/starred?sort=created&direction=desc&per_page={PageSize}&page={page}");
                if (status == HttpStatusCode.NotFound) return StarAnswer.NoSuchUser;
                if (status is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests) return StarAnswer.TooMany;
                if (status != HttpStatusCode.OK) return StarAnswer.Unreachable;

                using var doc = JsonDocument.Parse(body);
                var count = 0;
                foreach (var star in doc.RootElement.EnumerateArray())
                {
                    count++;
                    if (star.GetProperty("repo").GetProperty("id").GetInt64() == ProjectId) return StarAnswer.Starred;
                    if (star.GetProperty("starred_at").GetDateTimeOffset() < ProjectCreated) return StarAnswer.NotStarred;
                }
                if (count == 0 && page == 1) return StarAnswer.NothingVisible;
                if (count < PageSize) return StarAnswer.NotStarred;
            }
            return StarAnswer.Unreachable;   // too many to read: not known
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return StarAnswer.Unreachable;
        }
    }
}
