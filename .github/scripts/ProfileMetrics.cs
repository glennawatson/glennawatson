#:property TargetFramework=net11.0
#:property Nullable=enable
#:property ImplicitUsings=enable

// Generates the profile metric cards as static SVGs, one light and one dark file per card.
// The data comes from the GitHub GraphQL API (GITHUB_TOKEN) and the NuGet search API.
// Without arguments the cards are written to assets/metrics for a local preview. Pass --publish to commit them to
// assets/metrics on the metrics branch instead (the daily workflow does this). The main branch ruleset requires pull
// requests and cannot name GitHub Actions as a bypass actor, so the cards live on a branch it does not cover.
using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml.Linq;

const string Login = "glennawatson";
const string Organization = "reactiveui";
string[] nugetOwners = ["glennawatson", "reactiveui"];

var publish = args.Contains("--publish", StringComparer.Ordinal);
var token = Environment.GetEnvironmentVariable("GITHUB_TOKEN");
if (string.IsNullOrWhiteSpace(token))
{
    Console.Error.WriteLine("GITHUB_TOKEN is not set.");
    return 1;
}

using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(10));
var cancellationToken = timeout.Token;
using var http = new HttpClient();
http.DefaultRequestHeaders.UserAgent.ParseAdd("profile-metrics/1.0");

var data = await MetricsData.LoadAsync(http, token, Login, Organization, nugetOwners, cancellationToken).ConfigureAwait(false);

var root = FindRepositoryRoot(Environment.CurrentDirectory);
var output = publish
    ? Path.Combine(Path.GetTempPath(), $"profile-metrics-{Guid.NewGuid():N}")
    : Path.Combine(root, "assets", "metrics");
Directory.CreateDirectory(output);

(string Name, Func<Theme, MetricsData, string> Render)[] cards =
[
    ("overview", Cards.Overview),
    ("calendar", Cards.Calendar),
    ("activity", Cards.Activity),
    ("weekdays", Cards.Weekdays),
    ("repositories", Cards.Repositories),
    ("languages", Cards.Languages),
    ("nuget", Cards.NuGet),
    ("stars", Cards.Stars),
];

foreach (var (name, render) in cards)
{
    foreach (var theme in new[] { Theme.Light, Theme.Dark })
    {
        var svg = render(theme, data);

        // Parsing the result catches malformed markup before it reaches the profile page.
        _ = XDocument.Parse(svg);
        await File.WriteAllTextAsync(Path.Combine(output, $"{name}-{theme.Name}.svg"), svg, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
    }
}

Console.WriteLine($"Wrote {cards.Length * 2} cards to {output}");
if (publish)
{
    await Git.PublishAsync(root, output, "metrics", "assets/metrics", "chore: refresh profile metrics", cancellationToken).ConfigureAwait(false);
    Directory.Delete(output, recursive: true);
}

return 0;

static string FindRepositoryRoot(string start)
{
    for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
    {
        if (Directory.Exists(Path.Combine(dir.FullName, ".git")))
        {
            return dir.FullName;
        }
    }

    throw new InvalidOperationException($"No git repository above {start}.");
}

/// <summary>One colour palette for the cards.</summary>
internal sealed record Theme(
    string Name,
    string Background,
    string Border,
    string Title,
    string Text,
    string Muted,
    string Accent,
    string AccentSoft,
    string Track,
    string[] Heat)
{
    /// <summary>Gets the palette for GitHub's light theme.</summary>
    public static Theme Light { get; } = new(
        "light", "#ffffff", "#d0d7de", "#0969da", "#1f2328", "#59636e", "#0969da", "#0969da33", "#eaeef2",
        ["#ebedf0", "#9be9a8", "#40c463", "#30a14e", "#216e39"]);

    /// <summary>Gets the palette for GitHub's dark theme.</summary>
    public static Theme Dark { get; } = new(
        "dark", "#0d1117", "#30363d", "#58a6ff", "#e6edf3", "#8d96a0", "#58a6ff", "#58a6ff33", "#21262d",
        ["#161b22", "#0e4429", "#006d32", "#26a641", "#39d353"]);
}

/// <summary>A day in the contribution calendar.</summary>
internal readonly record struct ContributionDay(DateOnly Date, int Count);

/// <summary>A language's share of the code across the user's repositories.</summary>
internal readonly record struct LanguageShare(string Name, string Color, long Bytes);

/// <summary>A count against a label, for bar charts.</summary>
internal readonly record struct NamedCount(string Name, long Count);

/// <summary>Everything the cards draw.</summary>
internal sealed class MetricsData
{
    public required string DisplayName { get; init; }

    public required int Followers { get; init; }

    public required int PublicRepositories { get; init; }

    public required int RepositoriesContributedTo { get; init; }

    public required int OwnStars { get; init; }

    public required int OrganizationStars { get; init; }

    public required int Commits { get; init; }

    public required int PullRequests { get; init; }

    public required int Reviews { get; init; }

    public required int Issues { get; init; }

    public required int TotalContributions { get; init; }

    public required List<ContributionDay> Days { get; init; }

    public required List<NamedCount> TopRepositories { get; init; }

    public required List<NamedCount> TopStarred { get; init; }

    public required List<LanguageShare> Languages { get; init; }

    public required long NuGetDownloads { get; init; }

    public required int NuGetPackages { get; init; }

    public required List<NamedCount> TopPackages { get; init; }

    public DateOnly Generated { get; } = DateOnly.FromDateTime(DateTime.UtcNow);

    /// <summary>Gets the run of consecutive days with contributions that reaches today or yesterday.</summary>
    public int CurrentStreak
    {
        get
        {
            var streak = 0;
            var index = Days.Count - 1;

            // Today may have no contributions yet, so the streak can end yesterday.
            if (index >= 0 && Days[index].Count == 0)
            {
                index--;
            }

            for (; index >= 0 && Days[index].Count > 0; index--)
            {
                streak++;
            }

            return streak;
        }
    }

    /// <summary>Gets the longest run of consecutive days with contributions in the calendar.</summary>
    public int LongestStreak
    {
        get
        {
            var longest = 0;
            var run = 0;
            foreach (var day in Days)
            {
                run = day.Count > 0 ? run + 1 : 0;
                longest = Math.Max(longest, run);
            }

            return longest;
        }
    }

    public static async Task<MetricsData> LoadAsync(
        HttpClient http,
        string token,
        string login,
        string organization,
        string[] nugetOwners,
        CancellationToken cancellationToken)
    {
        const string userQuery = """
            query($login: String!) {
              user(login: $login) {
                name
                followers { totalCount }
                repositoriesContributedTo(first: 1, contributionTypes: [COMMIT, PULL_REQUEST, ISSUE, PULL_REQUEST_REVIEW]) { totalCount }
                repositories(ownerAffiliations: OWNER, isFork: false, privacy: PUBLIC, first: 100, orderBy: { field: STARGAZERS, direction: DESC }) {
                  totalCount
                  nodes {
                    name
                    stargazerCount
                    languages(first: 10, orderBy: { field: SIZE, direction: DESC }) { edges { size node { name color } } }
                  }
                }
                contributionsCollection {
                  totalCommitContributions
                  totalPullRequestContributions
                  totalPullRequestReviewContributions
                  totalIssueContributions
                  restrictedContributionsCount
                  contributionCalendar { totalContributions weeks { contributionDays { date contributionCount } } }
                  commitContributionsByRepository(maxRepositories: 8) { repository { nameWithOwner } contributions { totalCount } }
                }
              }
            }
            """;
        const string organizationQuery = """
            query($login: String!) {
              organization(login: $login) {
                repositories(privacy: PUBLIC, first: 100, orderBy: { field: STARGAZERS, direction: DESC }) {
                  nodes { name stargazerCount isArchived }
                }
              }
            }
            """;

        var user = (await GraphAsync(http, token, userQuery, login, cancellationToken).ConfigureAwait(false))["user"]!;
        var org = (await GraphAsync(http, token, organizationQuery, organization, cancellationToken).ConfigureAwait(false))["organization"]!;
        var contributions = user["contributionsCollection"]!;

        var days = contributions["contributionCalendar"]!["weeks"]!.AsArray()
            .SelectMany(static week => week!["contributionDays"]!.AsArray())
            .Select(static day => new ContributionDay(DateOnly.ParseExact((string)day!["date"]!, "yyyy-MM-dd", CultureInfo.InvariantCulture), (int)day["contributionCount"]!))
            .OrderBy(static day => day.Date)
            .ToList();

        var repositories = user["repositories"]!["nodes"]!.AsArray();
        var languages = new Dictionary<string, LanguageShare>(StringComparer.Ordinal);
        foreach (var edge in repositories.SelectMany(static repo => repo!["languages"]!["edges"]!.AsArray()))
        {
            var name = (string)edge!["node"]!["name"]!;
            var color = (string?)edge["node"]!["color"] ?? "#8d96a0";
            var size = (long)edge["size"]!;
            languages[name] = languages.TryGetValue(name, out var existing) ? existing with { Bytes = existing.Bytes + size } : new LanguageShare(name, color, size);
        }

        var orgRepositories = org["repositories"]!["nodes"]!.AsArray();
        var (nugetDownloads, nugetPackages, topPackages) = await NuGetAsync(http, nugetOwners, cancellationToken).ConfigureAwait(false);

        return new MetricsData
        {
            DisplayName = (string?)user["name"] ?? login,
            Followers = (int)user["followers"]!["totalCount"]!,
            PublicRepositories = (int)user["repositories"]!["totalCount"]!,
            RepositoriesContributedTo = (int)user["repositoriesContributedTo"]!["totalCount"]!,
            OwnStars = repositories.Sum(static repo => (int)repo!["stargazerCount"]!),
            OrganizationStars = orgRepositories.Sum(static repo => (int)repo!["stargazerCount"]!),
            Commits = (int)contributions["totalCommitContributions"]! + (int)contributions["restrictedContributionsCount"]!,
            PullRequests = (int)contributions["totalPullRequestContributions"]!,
            Reviews = (int)contributions["totalPullRequestReviewContributions"]!,
            Issues = (int)contributions["totalIssueContributions"]!,
            TotalContributions = (int)contributions["contributionCalendar"]!["totalContributions"]!,
            Days = days,
            TopRepositories = contributions["commitContributionsByRepository"]!.AsArray()
                .Select(static entry => new NamedCount((string)entry!["repository"]!["nameWithOwner"]!, (int)entry["contributions"]!["totalCount"]!))
                .ToList(),
            TopStarred = orgRepositories
                .Where(static repo => !(bool)repo!["isArchived"]!)
                .Select(repo => new NamedCount($"{organization}/{(string)repo!["name"]!}", (int)repo["stargazerCount"]!))
                .Concat(repositories.Select(repo => new NamedCount($"{login}/{(string)repo!["name"]!}", (int)repo["stargazerCount"]!)))
                .OrderByDescending(static repo => repo.Count)
                .Take(8)
                .ToList(),
            Languages = [.. languages.Values.OrderByDescending(static language => language.Bytes)],
            NuGetDownloads = nugetDownloads,
            NuGetPackages = nugetPackages,
            TopPackages = topPackages,
        };
    }

    private static async Task<JsonNode> GraphAsync(HttpClient http, string token, string query, string login, CancellationToken cancellationToken)
    {
        var body = new JsonObject { ["query"] = query, ["variables"] = new JsonObject { ["login"] = login } };
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.github.com/graphql")
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var json = JsonNode.Parse(text)!;
        return json["errors"] is JsonArray { Count: > 0 } errors
            ? throw new InvalidOperationException($"GraphQL errors: {errors.ToJsonString()}")
            : json["data"]!;
    }

    private static async Task<(long Downloads, int Packages, List<NamedCount> Top)> NuGetAsync(HttpClient http, string[] owners, CancellationToken cancellationToken)
    {
        // A package owned by both accounts appears in both searches, so packages are keyed by id.
        var packages = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var owner in owners)
        {
            var url = $"https://azuresearch-usnc.nuget.org/query?q=owner:{owner}&take=1000&prerelease=false&semVerLevel=2.0.0";
            var json = JsonNode.Parse(await http.GetStringAsync(url, cancellationToken).ConfigureAwait(false))!;
            foreach (var package in json["data"]!.AsArray())
            {
                packages[(string)package!["id"]!] = (long)package["totalDownloads"]!;
            }
        }

        var top = packages
            .OrderByDescending(static package => package.Value)
            .Take(8)
            .Select(static package => new NamedCount(package.Key, package.Value))
            .ToList();
        return (packages.Values.Sum(), packages.Count, top);
    }
}

/// <summary>Renders the cards.</summary>
internal static class Cards
{
    private const string Font = "-apple-system, BlinkMacSystemFont, 'Segoe UI', 'Noto Sans', Helvetica, Arial, sans-serif";

    public static string Overview(Theme theme, MetricsData data)
    {
        (string Label, string Value, string Icon)[] rows =
        [
            ("Contributions (last year)", Number(data.TotalContributions), Icons.Pulse),
            ("Commits", Number(data.Commits), Icons.Commit),
            ("Pull requests", Number(data.PullRequests), Icons.PullRequest),
            ("Pull request reviews", Number(data.Reviews), Icons.Review),
            ("Issues", Number(data.Issues), Icons.Issue),
            ("Repositories contributed to", Number(data.RepositoriesContributedTo), Icons.Repo),
            ("Current streak", Days(data.CurrentStreak), Icons.Flame),
            ("Longest streak", Days(data.LongestStreak), Icons.Trophy),
        ];

        var sb = Start(theme, 495, 270, $"{data.DisplayName}'s GitHub activity");
        for (var i = 0; i < rows.Length; i++)
        {
            var y = 66 + (i * 25);
            sb.Append(CultureInfo.InvariantCulture, $"""<g transform="translate(25,{y})">""")
              .Append(CultureInfo.InvariantCulture, $"""<path transform="translate(0,-12) scale(0.9)" d="{rows[i].Icon}" fill="{theme.Accent}"/>""")
              .Append(CultureInfo.InvariantCulture, $"""<text x="26" y="0" class="label">{Escape(rows[i].Label)}</text>""")
              .Append(CultureInfo.InvariantCulture, $"""<text x="445" y="0" text-anchor="end" class="value">{rows[i].Value}</text></g>""");
        }

        return End(sb, theme, 270);
    }

    public static string Calendar(Theme theme, MetricsData data)
    {
        const int cell = 11;
        const int gap = 3;
        const int left = 40;
        const int top = 62;
        var days = data.Days;
        var first = days.Count > 0 ? days[0].Date : data.Generated;
        var start = first.AddDays(-(int)first.DayOfWeek);
        var weeks = ((days.Count > 0 ? days[^1].Date.DayNumber : start.DayNumber) - start.DayNumber) / 7 + 1;
        var width = left + (weeks * (cell + gap)) + 25;
        // Shades come from quartiles of the active days, like GitHub's own calendar, so one huge day does not wash out the rest.
        var active = days.Where(static d => d.Count > 0).Select(static d => d.Count).Order().ToArray();
        int[] thresholds = active.Length == 0
            ? [1, 1, 1]
            : [active[active.Length / 4], active[active.Length / 2], active[active.Length * 3 / 4]];

        var sb = Start(theme, width, 200, $"{Number(data.TotalContributions)} contributions in the last year");
        var lastMonth = -1;
        foreach (var day in days)
        {
            var week = (day.Date.DayNumber - start.DayNumber) / 7;
            var x = left + (week * (cell + gap));
            var y = top + ((int)day.Date.DayOfWeek * (cell + gap));
            if (day.Date.Month != lastMonth && day.Date.Day <= 7)
            {
                lastMonth = day.Date.Month;
                sb.Append(CultureInfo.InvariantCulture, $"""<text x="{x}" y="{top - 8}" class="small">{day.Date.ToString("MMM", CultureInfo.InvariantCulture)}</text>""");
            }

            sb.Append(CultureInfo.InvariantCulture, $"""<rect x="{x}" y="{y}" width="{cell}" height="{cell}" rx="2" fill="{theme.Heat[Level(day.Count, thresholds)]}"><title>{day.Date:yyyy-MM-dd}: {day.Count}</title></rect>""");
        }

        foreach (var (label, row) in new[] { ("Mon", 1), ("Wed", 3), ("Fri", 5) })
        {
            sb.Append(CultureInfo.InvariantCulture, $"""<text x="25" y="{top + (row * (cell + gap)) + 9}" class="small">{label}</text>""");
        }

        var legendX = width - 25 - (5 * (cell + gap)) - 60;
        sb.Append(CultureInfo.InvariantCulture, $"""<text x="{legendX - 6}" y="{top + 117}" text-anchor="end" class="small">Less</text>""");
        for (var level = 0; level < 5; level++)
        {
            sb.Append(CultureInfo.InvariantCulture, $"""<rect x="{legendX + (level * (cell + gap))}" y="{top + 108}" width="{cell}" height="{cell}" rx="2" fill="{theme.Heat[level]}"/>""");
        }

        sb.Append(CultureInfo.InvariantCulture, $"""<text x="{legendX + (5 * (cell + gap)) + 4}" y="{top + 117}" class="small">More</text>""");
        return End(sb, theme, 200);
    }

    public static string Activity(Theme theme, MetricsData data)
    {
        const int width = 990;
        const int height = 260;
        const int left = 55;
        const int right = 25;
        const int top = 60;
        const int bottom = 210;
        var days = data.Days.TakeLast(31).ToList();
        var max = NiceCeiling(days.Count > 0 ? days.Max(static d => d.Count) : 1);
        var stepX = days.Count > 1 ? (width - left - right) / (double)(days.Count - 1) : 0;
        double X(int i) => left + (i * stepX);
        double Y(int count) => bottom - ((bottom - top) * count / (double)max);

        var sb = Start(theme, width, height, $"Contributions in the last {days.Count} days");
        for (var line = 0; line <= 4; line++)
        {
            var y = bottom - ((bottom - top) * line / 4.0);
            var value = (int)Math.Round(max * line / 4.0);
            sb.Append(CultureInfo.InvariantCulture, $"""<line x1="{left}" x2="{width - right}" y1="{y:0.#}" y2="{y:0.#}" stroke="{theme.Track}"/>""")
              .Append(CultureInfo.InvariantCulture, $"""<text x="{left - 10}" y="{y + 4:0.#}" text-anchor="end" class="small">{value}</text>""");
        }

        if (days.Count > 1)
        {
            var points = string.Join(" ", days.Select((d, i) => string.Create(CultureInfo.InvariantCulture, $"{X(i):0.#},{Y(d.Count):0.#}")));
            sb.Append(CultureInfo.InvariantCulture, $"""<polygon points="{left},{bottom} {points} {X(days.Count - 1):0.#},{bottom}" fill="{theme.AccentSoft}"/>""")
              .Append(CultureInfo.InvariantCulture, $"""<polyline points="{points}" fill="none" stroke="{theme.Accent}" stroke-width="2.5" stroke-linejoin="round"/>""");
            for (var i = 0; i < days.Count; i++)
            {
                sb.Append(CultureInfo.InvariantCulture, $"""<circle cx="{X(i):0.#}" cy="{Y(days[i].Count):0.#}" r="3" fill="{theme.Accent}"><title>{days[i].Date:yyyy-MM-dd}: {days[i].Count}</title></circle>""");
                if (i % 5 == 0 || i == days.Count - 1)
                {
                    sb.Append(CultureInfo.InvariantCulture, $"""<text x="{X(i):0.#}" y="{bottom + 20}" text-anchor="middle" class="small">{days[i].Date.ToString("d MMM", CultureInfo.InvariantCulture)}</text>""");
                }
            }
        }

        return End(sb, theme, height);
    }

    public static string Weekdays(Theme theme, MetricsData data)
    {
        string[] names = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];
        var totals = new long[7];
        foreach (var day in data.Days)
        {
            totals[(int)day.Date.DayOfWeek] += day.Count;
        }

        var max = Math.Max(1, totals.Max());
        var busiest = names[Array.IndexOf(totals, totals.Max())];
        var sb = Start(theme, 495, 245, $"Busiest day of the week: {busiest}");
        for (var i = 0; i < 7; i++)
        {
            var barHeight = 120.0 * totals[i] / max;
            var x = 40 + (i * 62);
            sb.Append(CultureInfo.InvariantCulture, $"""<rect x="{x}" y="{70}" width="34" height="120" rx="4" fill="{theme.Track}"/>""")
              .Append(CultureInfo.InvariantCulture, $"""<rect x="{x}" y="{190 - barHeight:0.#}" width="34" height="{barHeight:0.#}" rx="4" fill="{theme.Accent}"><title>{names[i]}: {totals[i]}</title></rect>""")
              .Append(CultureInfo.InvariantCulture, $"""<text x="{x + 17}" y="{208}" text-anchor="middle" class="small">{names[i]}</text>""");
        }

        return End(sb, theme, 245);
    }

    public static string Repositories(Theme theme, MetricsData data) =>
        Bars(theme, "Most commits this year", data.TopRepositories, static count => Number(count));

    public static string Stars(Theme theme, MetricsData data)
    {
        var title = $"{Number(data.OwnStars + data.OrganizationStars)} stars across my repositories and ReactiveUI";
        return Bars(theme, title, data.TopStarred, static count => Number(count));
    }

    public static string NuGet(Theme theme, MetricsData data)
    {
        var title = $"{Number(data.NuGetDownloads)} NuGet downloads across {data.NuGetPackages} packages";
        return Bars(theme, title, data.TopPackages, static count => Number(count));
    }

    public static string Languages(Theme theme, MetricsData data)
    {
        // Languages under 0.1% would only show as 0.0%, so they are left out.
        var top = data.Languages.Where(l => l.Bytes * 1000 >= data.Languages.Sum(static x => x.Bytes)).Take(8).ToList();
        var total = Math.Max(1, data.Languages.Sum(static l => l.Bytes));
        var sb = Start(theme, 495, 215, "Most used languages");
        sb.Append("""<g transform="translate(25,58)"><mask id="bar"><rect width="445" height="10" rx="5" fill="white"/></mask><g mask="url(#bar)">""");
        double x = 0;
        foreach (var language in top)
        {
            var width = 445.0 * language.Bytes / total;
            sb.Append(CultureInfo.InvariantCulture, $"""<rect x="{x:0.##}" width="{width:0.##}" height="10" fill="{language.Color}"/>""");
            x += width;
        }

        sb.Append(CultureInfo.InvariantCulture, $"""<rect x="{x:0.##}" width="{Math.Max(0, 445 - x):0.##}" height="10" fill="{theme.Track}"/></g></g>""");
        for (var i = 0; i < top.Count; i++)
        {
            var column = i / 4;
            var row = i % 4;
            var lx = 25 + (column * 235);
            var ly = 98 + (row * 26);
            var share = 100.0 * top[i].Bytes / total;
            sb.Append(CultureInfo.InvariantCulture, $"""<circle cx="{lx + 6}" cy="{ly - 4}" r="5" fill="{top[i].Color}"/>""")
              .Append(CultureInfo.InvariantCulture, $"""<text x="{lx + 18}" y="{ly}" class="label">{Escape(top[i].Name)}</text>""")
              .Append(CultureInfo.InvariantCulture, $"""<text x="{lx + 205}" y="{ly}" text-anchor="end" class="value">{share:0.0}%</text>""");
        }

        return End(sb, theme, 215);
    }

    private static string Bars(Theme theme, string title, List<NamedCount> items, Func<long, string> format)
    {
        var height = 70 + (items.Count * 28) + 20;
        var max = Math.Max(1, items.Count > 0 ? items.Max(static i => i.Count) : 1);
        var sb = Start(theme, 495, height, title);
        for (var i = 0; i < items.Count; i++)
        {
            var y = 66 + (i * 28);
            var width = 110.0 * items[i].Count / max;
            sb.Append(CultureInfo.InvariantCulture, $"""<text x="25" y="{y + 4}" class="label">{Escape(Shorten(items[i].Name, 40))}</text>""")
              .Append(CultureInfo.InvariantCulture, $"""<rect x="300" y="{y - 6}" width="110" height="12" rx="6" fill="{theme.Track}"/>""")
              .Append(CultureInfo.InvariantCulture, $"""<rect x="300" y="{y - 6}" width="{Math.Max(4, width):0.#}" height="12" rx="6" fill="{theme.Accent}"/>""")
              .Append(CultureInfo.InvariantCulture, $"""<text x="470" y="{y + 4}" text-anchor="end" class="value">{format(items[i].Count)}</text>""");
        }

        return End(sb, theme, height);
    }

    private static StringBuilder Start(Theme theme, int width, int height, string title)
    {
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"""<svg xmlns="http://www.w3.org/2000/svg" width="{width}" height="{height}" viewBox="0 0 {width} {height}" role="img" aria-label="{Escape(title)}">""")
          .Append(CultureInfo.InvariantCulture, $"""<title>{Escape(title)}</title>""")
          .Append("<style>")
          .Append(CultureInfo.InvariantCulture, $$""".title{font:600 17px {{Font}};fill:{{theme.Title}}}.label{font:400 13px {{Font}};fill:{{theme.Text}}}.value{font:600 13px {{Font}};fill:{{theme.Text}}}.small{font:400 10px {{Font}};fill:{{theme.Muted}}}""")
          .Append("</style>")
          .Append(CultureInfo.InvariantCulture, $"""<rect x="0.5" y="0.5" width="{width - 1}" height="{height - 1}" rx="6" fill="{theme.Background}" stroke="{theme.Border}"/>""")
          .Append(CultureInfo.InvariantCulture, $"""<text x="25" y="35" class="title">{Escape(title)}</text>""");
        return sb;
    }

    private static string End(StringBuilder sb, Theme theme, int height) =>
        sb.Append(CultureInfo.InvariantCulture, $"""<text x="25" y="{height - 8}" class="small" opacity="0.8">Updated {DateTime.UtcNow:d MMM yyyy}</text>""")
          .Append("</svg>")
          .ToString();

    private static int Level(int count, int[] thresholds) => count switch
    {
        0 => 0,
        _ when count <= thresholds[0] => 1,
        _ when count <= thresholds[1] => 2,
        _ when count <= thresholds[2] => 3,
        _ => 4,
    };

    // Rounds an axis maximum up to 1, 2 or 5 times a power of ten so the grid lines land on readable values.
    private static int NiceCeiling(int value)
    {
        var magnitude = (int)Math.Pow(10, Math.Floor(Math.Log10(Math.Max(1, value))));
        foreach (var step in new[] { 1, 2, 5, 10 })
        {
            if (step * magnitude >= value)
            {
                return step * magnitude;
            }
        }

        return 10 * magnitude;
    }

    private static string Number(long value) => value switch
    {
        >= 1_000_000 => (value / 1_000_000.0).ToString("0.#", CultureInfo.InvariantCulture) + "M",
        >= 10_000 => (value / 1_000.0).ToString("0.#", CultureInfo.InvariantCulture) + "k",
        _ => value.ToString("N0", CultureInfo.InvariantCulture),
    };

    private static string Days(int value) => value == 1 ? "1 day" : $"{value} days";

    private static string Shorten(string value, int length) => value.Length <= length ? value : value[..(length - 1)] + "...";

    private static string Escape(string value) =>
        value.Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal);
}

/// <summary>16x16 Octicon paths for the overview rows.</summary>
internal static class Icons
{
    public const string Pulse = "M6 2c.306 0 .582.187.696.471L10 10.731l1.304-3.26A.751.751 0 0 1 12 7h3.25a.75.75 0 0 1 0 1.5h-2.742l-1.812 4.528a.751.751 0 0 1-1.392 0L6 4.77 4.696 8.03A.75.75 0 0 1 4 8.5H.75a.75.75 0 0 1 0-1.5h2.742l1.812-4.529A.751.751 0 0 1 6 2Z";
    public const string Commit = "M11.93 8.5a4.002 4.002 0 0 1-7.86 0H.75a.75.75 0 0 1 0-1.5h3.32a4.002 4.002 0 0 1 7.86 0h3.32a.75.75 0 0 1 0 1.5Zm-1.43-.75a2.5 2.5 0 1 0-5 0 2.5 2.5 0 0 0 5 0Z";
    public const string PullRequest = "M1.5 3.25a2.25 2.25 0 1 1 3 2.122v5.256a2.251 2.251 0 1 1-1.5 0V5.372A2.25 2.25 0 0 1 1.5 3.25Zm5.677-.177L9.573.677A.25.25 0 0 1 10 .854V2.5h1A2.5 2.5 0 0 1 13.5 5v5.628a2.251 2.251 0 1 1-1.5 0V5a1 1 0 0 0-1-1h-1v1.646a.25.25 0 0 1-.427.177L7.177 3.427a.25.25 0 0 1 0-.354ZM3.75 2.5a.75.75 0 1 0 0 1.5.75.75 0 0 0 0-1.5Zm0 9.5a.75.75 0 1 0 0 1.5.75.75 0 0 0 0-1.5Zm8.25.75a.75.75 0 1 0 1.5 0 .75.75 0 0 0-1.5 0Z";
    public const string Review = "M8 2c1.981 0 3.671.992 4.933 2.078 1.27 1.091 2.187 2.345 2.637 3.023a1.62 1.62 0 0 1 0 1.798c-.45.678-1.367 1.932-2.637 3.023C11.67 13.008 9.981 14 8 14c-1.981 0-3.671-.992-4.933-2.078C1.797 10.83.88 9.576.43 8.898a1.62 1.62 0 0 1 0-1.798c.45-.677 1.367-1.931 2.637-3.022C4.33 2.992 6.019 2 8 2ZM8 10a2 2 0 1 0 0-4 2 2 0 0 0 0 4Z";
    public const string Issue = "M8 9.5a1.5 1.5 0 1 0 0-3 1.5 1.5 0 0 0 0 3ZM8 0a8 8 0 1 1 0 16A8 8 0 0 1 8 0ZM1.5 8a6.5 6.5 0 1 0 13 0 6.5 6.5 0 0 0-13 0Z";
    public const string Repo = "M2 2.5A2.5 2.5 0 0 1 4.5 0h8.75a.75.75 0 0 1 .75.75v12.5a.75.75 0 0 1-.75.75h-2.5a.75.75 0 0 1 0-1.5h1.75v-2h-8a1 1 0 0 0-.714 1.7.75.75 0 1 1-1.072 1.05A2.495 2.495 0 0 1 2 11.5Zm10.5-1h-8a1 1 0 0 0-1 1v6.708A2.486 2.486 0 0 1 4.5 9h8Z";
    public const string Flame = "M9.533.753V.752c.217 2.385 1.463 3.626 2.653 4.81C13.37 6.74 14.498 7.863 14.498 10c0 3.5-3 6-6.5 6S1.5 13.512 1.5 10c0-1.298.536-2.56 1.425-3.286.376-.308.862 0 1.035.454C4.46 8.487 5.581 8.419 6 8c.282-.282.341-.811-.003-1.5C4.34 3.187 7.035.75 8.77.146c.39-.137.726.204.763.607Z";
    public const string Trophy = "M3.217 6.962A3.75 3.75 0 0 1 0 3.25v-.5C0 1.784.784 1 1.75 1h1.356c.228-.585.796-1 1.462-1h6.864c.647 0 1.227.397 1.462 1h1.356c.966 0 1.75.784 1.75 1.75v.5a3.75 3.75 0 0 1-3.217 3.712 5.014 5.014 0 0 1-2.771 3.117l.144 1.446c.005.05.03.12.114.204.086.087.217.17.373.227.283.1.573.209.828.353l.024.014c.276.158.592.384.808.75H13.25a.75.75 0 0 1 0 1.5H2.75a.75.75 0 0 1 0-1.5h1.272c.216-.366.532-.592.808-.75l.024-.014c.255-.144.545-.253.828-.353.156-.057.287-.14.373-.227.084-.084.109-.154.114-.204l.144-1.446a5.015 5.015 0 0 1-2.772-3.117Z";
}

/// <summary>Publishes generated files to a branch from the workflow.</summary>
internal static class Git
{
    public static async Task PublishAsync(string root, string source, string branch, string path, string message, CancellationToken cancellationToken)
    {
        var worktree = Path.Combine(Path.GetTempPath(), $"{branch}-branch-{Guid.NewGuid():N}");

        // The first run has no branch to fetch, so it starts an orphan branch that holds only the cards.
        var exists = await RunAsync(root, ["fetch", "--depth", "1", "origin", branch], cancellationToken, allowFailure: true).ConfigureAwait(false) == 0;
        _ = exists
            ? await RunAsync(root, ["worktree", "add", "-B", branch, worktree, "FETCH_HEAD"], cancellationToken).ConfigureAwait(false)
            : await RunAsync(root, ["worktree", "add", "--orphan", "-b", branch, worktree], cancellationToken).ConfigureAwait(false);
        try
        {
            var target = Path.Combine(worktree, path);
            if (Directory.Exists(target))
            {
                Directory.Delete(target, recursive: true);
            }

            Directory.CreateDirectory(target);
            foreach (var file in Directory.EnumerateFiles(source))
            {
                File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
            }

            _ = await RunAsync(worktree, ["add", "-A", path], cancellationToken).ConfigureAwait(false);

            // git diff --cached --quiet exits 1 when something is staged.
            if (await RunAsync(worktree, ["diff", "--cached", "--quiet"], cancellationToken, allowFailure: true).ConfigureAwait(false) == 0)
            {
                Console.WriteLine("Metrics unchanged; nothing to publish.");
                return;
            }

            _ = await RunAsync(
                worktree,
                ["-c", "user.name=github-actions[bot]", "-c", "user.email=41898282+github-actions[bot]@users.noreply.github.com", "commit", "-m", message],
                cancellationToken).ConfigureAwait(false);
            _ = await RunAsync(worktree, ["push", "origin", $"HEAD:refs/heads/{branch}"], cancellationToken).ConfigureAwait(false);
            Console.WriteLine($"Published the refreshed metrics to {branch}.");
        }
        finally
        {
            _ = await RunAsync(root, ["worktree", "remove", "--force", worktree], cancellationToken, allowFailure: true).ConfigureAwait(false);
        }
    }

    private static async Task<int> RunAsync(string root, string[] arguments, CancellationToken cancellationToken, bool allowFailure = false)
    {
        var psi = new ProcessStartInfo("git") { WorkingDirectory = root };
        foreach (var argument in arguments)
        {
            psi.ArgumentList.Add(argument);
        }

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("git did not start.");
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        return process.ExitCode != 0 && !allowFailure
            ? throw new InvalidOperationException($"git {string.Join(' ', arguments)} exited with {process.ExitCode}.")
            : process.ExitCode;
    }
}
