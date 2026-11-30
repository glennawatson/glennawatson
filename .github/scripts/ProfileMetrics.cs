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

var projects = await ProjectStats.LoadAsync(http, token, Projects.All, cancellationToken).ConfigureAwait(false);
var badges = Badges.All(data, projects, Path.Combine(root, ".github", "scripts", "logos"));
foreach (var (name, render) in badges)
{
    foreach (var theme in new[] { Theme.Light, Theme.Dark })
    {
        var svg = render(theme);
        _ = XDocument.Parse(svg);
        await File.WriteAllTextAsync(Path.Combine(output, $"badge-{name}-{theme.Name}.svg"), svg, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
    }
}

Console.WriteLine($"Wrote {cards.Length * 2} cards and {badges.Count * 2} badges to {output}");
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
    internal const string Font = "-apple-system, BlinkMacSystemFont, 'Segoe UI', 'Noto Sans', Helvetica, Arial, sans-serif";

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

    internal static string Number(long value) => value switch
    {
        >= 1_000_000 => (value / 1_000_000.0).ToString("0.#", CultureInfo.InvariantCulture) + "M",
        >= 10_000 => (value / 1_000.0).ToString("0.#", CultureInfo.InvariantCulture) + "k",
        _ => value.ToString("N0", CultureInfo.InvariantCulture),
    };

    private static string Days(int value) => value == 1 ? "1 day" : $"{value} days";

    private static string Shorten(string value, int length) => value.Length <= length ? value : value[..(length - 1)] + "...";

    internal static string Escape(string value) =>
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
    public const string Star = "M8 .25a.75.75 0 0 1 .673.418l1.882 3.815 4.21.612a.75.75 0 0 1 .416 1.279l-3.046 2.97.719 4.192a.751.751 0 0 1-1.088.791L8 12.347l-3.766 1.98a.75.75 0 0 1-1.088-.79l.72-4.194L.818 6.374a.75.75 0 0 1 .416-1.28l4.21-.611L7.327.668A.75.75 0 0 1 8 .25Z";
    public const string Download = "M2.75 14A1.75 1.75 0 0 1 1 12.25v-2.5a.75.75 0 0 1 1.5 0v2.5c0 .138.112.25.25.25h10.5a.25.25 0 0 0 .25-.25v-2.5a.75.75 0 0 1 1.5 0v2.5A1.75 1.75 0 0 1 13.25 14ZM7.25 7.689V2a.75.75 0 0 1 1.5 0v5.689l1.97-1.969a.749.749 0 1 1 1.06 1.06l-3.25 3.25a.749.749 0 0 1-1.06 0L4.22 6.78a.749.749 0 1 1 1.06-1.06l1.97 1.969Z";
    public const string Tag = "M1 7.775V2.75C1 1.784 1.784 1 2.75 1h5.025c.464 0 .91.184 1.238.513l6.25 6.25a1.75 1.75 0 0 1 0 2.474l-5.026 5.026a1.75 1.75 0 0 1-2.474 0l-6.25-6.25A1.752 1.752 0 0 1 1 7.775Zm1.5 0c0 .066.026.13.073.177l6.25 6.25a.25.25 0 0 0 .354 0l5.025-5.025a.25.25 0 0 0 0-.354l-6.25-6.25a.25.25 0 0 0-.177-.073H2.75a.25.25 0 0 0-.25.25ZM6 5a1 1 0 1 1 0 2 1 1 0 0 1 0-2Z";
    public const string Location = "m12.596 11.596-3.535 3.536a1.5 1.5 0 0 1-2.122 0l-3.535-3.536a6.5 6.5 0 1 1 9.192-9.193 6.5 6.5 0 0 1 0 9.193Zm-1.06-8.132v-.001a5 5 0 1 0-7.072 7.072L8 14.07l3.536-3.534a5 5 0 0 0 0-7.072ZM8 9a2 2 0 1 1-.001-3.999A2 2 0 0 1 8 9Z";
    public const string Stopwatch = "M5.75.75A.75.75 0 0 1 6.5 0h3a.75.75 0 0 1 0 1.5h-.75v1l-.001.041a6.724 6.724 0 0 1 3.464 1.435l.007-.006.75-.75a.749.749 0 0 1 1.275.326.749.749 0 0 1-.215.734l-.75.75-.006.007a6.75 6.75 0 1 1-10.548 0L2.72 5.03l-.75-.75a.751.751 0 0 1 .018-1.042.751.751 0 0 1 1.042-.018l.75.75.007.006A6.72 6.72 0 0 1 7.25 2.541V1.5H6.5a.75.75 0 0 1-.75-.75ZM8 14.5a5.25 5.25 0 1 0-.001-10.501A5.25 5.25 0 0 0 8 14.5Zm.389-6.7 1.33-1.33a.75.75 0 1 1 1.061 1.06L9.45 8.861A1.503 1.503 0 0 1 8 10.75a1.499 1.499 0 1 1 .389-2.95Z";
    public const string Paintbrush = "M11.134 1.535c.7-.509 1.416-.942 2.076-1.155.649-.21 1.463-.267 2.069.34.603.601.568 1.411.368 2.07-.202.668-.624 1.39-1.125 2.096-1.011 1.424-2.496 2.987-3.775 4.249-1.098 1.084-2.132 1.839-3.04 2.3a3.744 3.744 0 0 1-1.055 3.217c-.431.431-1.065.691-1.657.861-.614.177-1.294.287-1.914.357A21.151 21.151 0 0 1 .797 16H.743l.007-.75H.749L.742 16a.75.75 0 0 1-.743-.742l.743-.008-.742.007v-.054a21.25 21.25 0 0 1 .13-2.284c.067-.647.187-1.287.358-1.914.17-.591.43-1.226.86-1.657a3.746 3.746 0 0 1 3.227-1.054c.466-.893 1.225-1.907 2.314-2.982 1.271-1.255 2.833-2.75 4.245-3.777ZM1.62 13.089c-.051.464-.086.929-.104 1.395.466-.018.932-.053 1.396-.104a10.511 10.511 0 0 0 1.668-.309c.526-.151.856-.325 1.011-.48a2.25 2.25 0 1 0-3.182-3.182c-.155.155-.329.485-.48 1.01a10.515 10.515 0 0 0-.309 1.67Zm10.396-10.34c-1.224.89-2.605 2.189-3.822 3.384l1.718 1.718c1.21-1.205 2.51-2.597 3.387-3.833.47-.662.78-1.227.912-1.662.134-.444.032-.551.009-.575h-.001V1.78c-.014-.014-.113-.113-.548.027-.432.14-.995.462-1.655.901Zm-4.832 7.266-.001.001a9.859 9.859 0 0 0 1.63-1.142L7.155 7.216a9.7 9.7 0 0 0-1.161 1.607c.482.302.889.71 1.19 1.192Z";
    public const string Trophy ="M3.217 6.962A3.75 3.75 0 0 1 0 3.25v-.5C0 1.784.784 1 1.75 1h1.356c.228-.585.796-1 1.462-1h6.864c.647 0 1.227.397 1.462 1h1.356c.966 0 1.75.784 1.75 1.75v.5a3.75 3.75 0 0 1-3.217 3.712 5.014 5.014 0 0 1-2.771 3.117l.144 1.446c.005.05.03.12.114.204.086.087.217.17.373.227.283.1.573.209.828.353l.024.014c.276.158.592.384.808.75H13.25a.75.75 0 0 1 0 1.5H2.75a.75.75 0 0 1 0-1.5h1.272c.216-.366.532-.592.808-.75l.024-.014c.255-.144.545-.253.828-.353.156-.057.287-.14.373-.227.084-.084.109-.154.114-.204l.144-1.446a5.015 5.015 0 0 1-2.772-3.117Z";
}

/// <summary>A featured project: its repository and, when it ships one, its main NuGet package.</summary>
internal sealed record Project(string Key, string Repository, string? Package);

/// <summary>The live numbers for one featured project.</summary>
internal sealed record ProjectNumbers(long Stars, string? Version, long? Downloads);

/// <summary>The projects in the README's project tables.</summary>
internal static class Projects
{
    public static Project[] All { get; } =
    [
        new("refit", "reactiveui/refit", "Refit"),
        new("reactiveui", "reactiveui/ReactiveUI", "ReactiveUI"),
        new("primitives", "reactiveui/Primitives", "ReactiveUI.Primitives"),
        new("splat", "reactiveui/splat", "Splat"),
        new("akavache", "reactiveui/Akavache", "Akavache"),
        new("validation", "reactiveui/ReactiveUI.Validation", "ReactiveUI.Validation"),
        new("sourcegenerators", "reactiveui/ReactiveUI.SourceGenerators", "ReactiveUI.SourceGenerators"),
        new("binding", "reactiveui/ReactiveUI.SourceGenerators", "ReactiveUI.Binding"),
        new("splatdi", "reactiveui/Splat.DI.SourceGenerator", "Splat.DependencyInjection.SourceGenerator"),
        new("observableevents", "reactiveui/Primitives", "ReactiveUI.Primitives.ObservableEvents"),
        new("analyzers", "glennawatson/RoslynCommonAnalyzers", "StyleSharp.Analyzers"),
        new("publicapisharp", "glennawatson/PublicApiRoslynGenerator", "PublicApiSharp.Analyzers"),
        new("nustreamdocs", "glennawatson/NuStreamDocs", "NuStreamDocs"),
        new("sourcedocparser", "glennawatson/SourceDocParserLib", "SourceDocParser"),
        new("gitreleasenotes", "glennawatson/GitReleaseNoteGenerator", "GitReleaseNoteGenerator"),
        new("safesign", "glennawatson/SafeSign", "SafeSign"),
        new("hyperpdf", "glennawatson/HyperPDF", null),
        new("hyperpdflibrary", "glennawatson/HyperPDF", "HyperPdfLibrary"),
        new("hypercodecs", "glennawatson/HyperCodecs", "HyperCodecs"),
        new("agentskills", "glennawatson/CSharpAgentSkills", null),
        new("mtpcoverage", "glennawatson/dotnet-mtp-coverage-mcp", null),
        new("claudeconverter", "glennawatson/ClaudeConverter", null),
    ];
}

/// <summary>Loads stars from GitHub and the version and downloads from NuGet, or the latest GitHub release.</summary>
internal static class ProjectStats
{
    public static async Task<Dictionary<string, ProjectNumbers>> LoadAsync(HttpClient http, string token, Project[] projects, CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, ProjectNumbers>(StringComparer.Ordinal);
        foreach (var project in projects)
        {
            var repo = await GetAsync(http, token, $"https://api.github.com/repos/{project.Repository}", cancellationToken).ConfigureAwait(false);
            var stars = (long?)repo?["stargazers_count"] ?? 0;
            string? version = null;
            long? downloads = null;
            if (project.Package is not null)
            {
                var search = await GetAsync(http, null, $"https://azuresearch-usnc.nuget.org/query?q=packageid:{Uri.EscapeDataString(project.Package)}&prerelease=false&semVerLevel=2.0.0", cancellationToken).ConfigureAwait(false);
                var package = search?["data"]?.AsArray().FirstOrDefault(p => string.Equals((string?)p!["id"], project.Package, StringComparison.OrdinalIgnoreCase));
                version = (string?)package?["version"];
                downloads = (long?)package?["totalDownloads"];
            }
            else
            {
                var release = await GetAsync(http, token, $"https://api.github.com/repos/{project.Repository}/releases/latest", cancellationToken).ConfigureAwait(false);
                version = ((string?)release?["tag_name"])?.TrimStart('v');
            }

            result[project.Key] = new ProjectNumbers(stars, version, downloads);
        }

        return result;
    }

    private static async Task<JsonNode?> GetAsync(HttpClient http, string? token, string url, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);

        // A repository with no release, or a package missing from NuGet, leaves that number blank.
        return response.IsSuccessStatusCode
            ? JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false))
            : null;
    }
}

/// <summary>An icon drawn at the left of a badge: its width at a given height, and its markup.</summary>
internal sealed record BadgeIcon(double AspectRatio, Func<Theme, double, double, double, string> Draw);

/// <summary>Renders the page's badges in the same palette and font as the metric cards.</summary>
internal static class Badges
{
    public static List<(string Name, Func<Theme, string> Render)> All(MetricsData data, Dictionary<string, ProjectNumbers> projects, string logoDirectory)
    {
        var reactiveUi = Logo(Path.Combine(logoDirectory, "reactiveui.svg"));
        var uno = Logo(Path.Combine(logoDirectory, "uno.svg"));
        var tunit = Logo(Path.Combine(logoDirectory, "tunit.svg"));
        var dotnet = Brand(BrandIcons.Dotnet, "#512bd4", "#a89cf7");
        var windows = Brand(BrandIcons.Windows, "#0078d4", "#4cc2ff");

        var list = new List<(string, Func<Theme, string>)>
        {
            ("mvp", t => Pill(t, windows, "Microsoft MVP", "since 2019")),
            ("lead", t => Pill(t, reactiveUi, "ReactiveUI", "lead maintainer")),
            ("downloads", t => Pill(t, Brand(BrandIcons.Nuget, "#004880", "#3ea6ff"), "NuGet", $"{Cards.Number(data.NuGetDownloads)} downloads")),
            ("stars", t => Pill(t, Octicon(Icons.Star, "#bf8700", "#e3b341"), "GitHub", $"{Cards.Number(data.OwnStars + data.OrganizationStars)} stars")),
            ("location", t => Pill(t, Octicon(Icons.Location, null, null), "Melbourne, Australia", null)),
            ("pride", t => Pill(t, Pride(), null, null)),
            ("neurodiversity", t => Pill(t, Infinity(), null, null)),
            ("blog", t => Pill(t, Brand(BrandIcons.Rss, "#e36209", "#ffa657"), "glennwatson.net", null)),
            ("linkedin", t => Pill(t, Brand(BrandIcons.Linkedin, "#0a66c2", "#58a6ff"), "LinkedIn", null)),
            ("followers", t => Pill(t, Brand(BrandIcons.Github, null, null), "Followers", Cards.Number(data.Followers))),
            ("sponsor", t => Pill(t, Brand(BrandIcons.Githubsponsors, "#bf3989", "#db61a2"), "Sponsor", null)),
            ("tech-dotnet", t => Pill(t, dotnet, ".NET", null)),
            ("tech-csharp", t => Pill(t, Brand(BrandIcons.Csharp, "#512bd4", "#a89cf7"), "C#", null)),
            ("tech-roslyn", t => Pill(t, dotnet, "Roslyn", null)),
            ("tech-sourcegenerators", t => Pill(t, dotnet, "Source Generators", null)),
            ("tech-nativeaot", t => Pill(t, dotnet, "Native AOT", null)),
            ("tech-githubactions", t => Pill(t, Brand(BrandIcons.Githubactions, "#2088ff", "#58a6ff"), "GitHub Actions", null)),
            ("tech-rx", t => Pill(t, Brand(BrandIcons.Reactivex, "#b7178c", "#e75bbd"), "Rx.NET", null)),
            ("tech-reactiveui", t => Pill(t, reactiveUi, "ReactiveUI", null)),
            ("tech-tunit", t => Pill(t, tunit, "TUnit", null)),
            ("tech-benchmarkdotnet", t => Pill(t, Octicon(Icons.Stopwatch, null, null), "BenchmarkDotNet", null)),
            ("tech-skiasharp", t => Pill(t, Octicon(Icons.Paintbrush, null, null), "SkiaSharp", null)),
            ("tech-onnx", t => Pill(t, Brand(BrandIcons.Onnx, "#005ced", "#58a6ff"), "ONNX Runtime", null)),
            ("tech-avalonia", t => Pill(t, Brand(BrandIcons.Avaloniaui, "#8b44ac", "#c297db"), "Avalonia", null)),
            ("tech-maui", t => Pill(t, dotnet, ".NET MAUI", null)),
            ("tech-wpf", t => Pill(t, windows, "WPF", null)),
            ("tech-winui", t => Pill(t, windows, "WinUI", null)),
            ("tech-uno", t => Pill(t, uno, "Uno Platform", null)),
            ("tech-blazor", t => Pill(t, Brand(BrandIcons.Blazor, "#512bd4", "#a89cf7"), "Blazor", null)),
            ("tech-aspnetcore", t => Pill(t, dotnet, "ASP.NET Core", null)),
        };

        foreach (var (key, numbers) in projects)
        {
            list.Add(($"{key}-stars", t => Pill(t, Octicon(Icons.Star, "#bf8700", "#e3b341"), null, Cards.Number(numbers.Stars), small: true, minWidth: 72)));
            list.Add(($"{key}-version", t => Pill(t, Octicon(Icons.Tag, null, null), null, numbers.Version is null ? "–" : $"v{numbers.Version}", small: true, minWidth: 96)));
            list.Add(($"{key}-downloads", t => Pill(t, Octicon(Icons.Download, null, null), null, numbers.Downloads is null ? "–" : Cards.Number(numbers.Downloads.Value), small: true, minWidth: 84)));
        }

        return list;
    }

    /// <summary>Draws a rounded badge: an optional icon, an optional label, and an optional value in the accent colour.</summary>
    public static string Pill(Theme theme, BadgeIcon? icon, string? label, string? value, bool small = false, double minWidth = 0)
    {
        var height = small ? 22 : 28;
        var fontSize = small ? 11 : 12;
        var iconHeight = small ? 14.0 : 16.0;
        var padding = small ? 8.0 : 10.0;

        // A badge narrower than minWidth is widened and its content centred, so a column of them lines up.
        var natural = (padding * 2)
            + (icon is null ? 0 : (iconHeight * icon.AspectRatio) + (label is not null || value is not null ? 6 : 0))
            + (label is null ? 0 : TextWidth(label, fontSize) + (value is not null ? 14 : 0))
            + (value is null ? 0 : TextWidth(value, fontSize));
        var x = padding + Math.Max(0, (minWidth - natural) / 2);
        var body = new StringBuilder();

        if (icon is not null)
        {
            var iconWidth = iconHeight * icon.AspectRatio;
            body.Append(icon.Draw(theme, x, (height - iconHeight) / 2, iconHeight));
            x += iconWidth;
            if (label is not null || value is not null)
            {
                x += 6;
            }
        }

        var baseline = (height / 2.0) + (fontSize * 0.36);
        if (label is not null)
        {
            var width = TextWidth(label, fontSize);
            body.Append(CultureInfo.InvariantCulture, $"""<text x="{x:0.#}" y="{baseline:0.#}" class="label" textLength="{width:0.#}" lengthAdjust="spacingAndGlyphs">{Cards.Escape(label)}</text>""");
            x += width;
            if (value is not null)
            {
                body.Append(CultureInfo.InvariantCulture, $"""<line x1="{x + 7:0.#}" x2="{x + 7:0.#}" y1="{height * 0.28:0.#}" y2="{height * 0.72:0.#}" stroke="{theme.Border}"/>""");
                x += 14;
            }
        }

        if (value is not null)
        {
            var width = TextWidth(value, fontSize);
            body.Append(CultureInfo.InvariantCulture, $"""<text x="{x:0.#}" y="{baseline:0.#}" class="value" textLength="{width:0.#}" lengthAdjust="spacingAndGlyphs">{Cards.Escape(value)}</text>""");
            x += width;
        }

        var total = Math.Ceiling(Math.Max(natural, minWidth));
        var title = string.Join(" ", new[] { label, value }.Where(static s => s is not null));
        return new StringBuilder()
            .Append(CultureInfo.InvariantCulture, $"""<svg xmlns="http://www.w3.org/2000/svg" width="{total}" height="{height}" viewBox="0 0 {total} {height}" role="img" aria-label="{Cards.Escape(title)}">""")
            .Append(CultureInfo.InvariantCulture, $"""<title>{Cards.Escape(title)}</title>""")
            .Append(CultureInfo.InvariantCulture, $$"""<style>.label{font:600 {{fontSize}}px {{Cards.Font}};fill:{{theme.Text}}}.value{font:600 {{fontSize}}px {{Cards.Font}};fill:{{theme.Accent}}}</style>""")
            .Append(CultureInfo.InvariantCulture, $"""<rect x="0.5" y="0.5" width="{total - 1}" height="{height - 1}" rx="6" fill="{theme.Background}" stroke="{BadgeBorder(theme)}"/>""")
            .Append(body)
            .Append("</svg>")
            .ToString();
    }

    // There are no font metrics here, so widths come from per-character estimates and textLength keeps the text inside them.
    private static double TextWidth(string text, int fontSize) =>
        text.Sum(static c => c switch
        {
            ' ' => 0.3,
            '.' or ',' or ':' or 'i' or 'l' or 'I' or 'j' or '\'' => 0.3,
            'f' or 't' or 'r' => 0.42,
            'm' or 'w' or 'M' or 'W' => 0.85,
            >= 'A' and <= 'Z' => 0.66,
            >= '0' and <= '9' => 0.6,
            '#' or '+' => 0.65,
            _ => 0.56,
        }) * fontSize;

    private static BadgeIcon Brand(string path, string? light, string? dark) =>
        new(1, (t, x, y, s) => string.Create(CultureInfo.InvariantCulture, $"""<svg x="{x:0.#}" y="{y:0.#}" width="{s:0.#}" height="{s:0.#}" viewBox="0 0 24 24"><path d="{path}" fill="{Pick(t, light, dark)}"/></svg>"""));

    private static BadgeIcon Octicon(string path, string? light, string? dark) =>
        new(1, (t, x, y, s) => string.Create(CultureInfo.InvariantCulture, $"""<svg x="{x:0.#}" y="{y:0.#}" width="{s:0.#}" height="{s:0.#}" viewBox="0 0 16 16"><path d="{path}" fill="{Pick(t, light, dark)}"/></svg>"""));

    private static BadgeIcon Logo(string file)
    {
        var data = Convert.ToBase64String(File.ReadAllBytes(file));
        return new(1, (_, x, y, s) => string.Create(CultureInfo.InvariantCulture, $"""<image x="{x:0.#}" y="{y:0.#}" width="{s:0.#}" height="{s:0.#}" href="data:image/svg+xml;base64,{data}"/>"""));
    }

    // Badges sit on the page background, so they take a stronger border than the cards to stand apart from it.
    private static string BadgeBorder(Theme theme) => theme.Name == "dark" ? "#6e7681" : "#8c959f";

    // The flag is drawn at three quarters of the icon height so the badge stays close to the size of its neighbours.
    private static BadgeIcon Pride() =>
        new(1.5, static (_, x, y, s) => string.Create(CultureInfo.InvariantCulture, $"""
            <svg x="{x:0.#}" y="{y + (s * 0.125):0.#}" width="{s * 1.5:0.#}" height="{s * 0.75:0.#}" viewBox="0 0 28 14"><clipPath id="f"><rect width="28" height="14" rx="2"/></clipPath><g clip-path="url(#f)"><rect width="28" height="2.34" fill="#e40303"/><rect y="2.33" width="28" height="2.34" fill="#ff8c00"/><rect y="4.67" width="28" height="2.34" fill="#ffed00"/><rect y="7" width="28" height="2.34" fill="#008026"/><rect y="9.33" width="28" height="2.34" fill="#24408e"/><rect y="11.67" width="28" height="2.34" fill="#732982"/><path d="M0 0h7l7 7-7 7H0z" fill="#000"/><path d="M0 0h5.4l7 7-7 7H0z" fill="#613915"/><path d="M0 0h3.8l7 7-7 7H0z" fill="#5bcefa"/><path d="M0 0h2.2l7 7-7 7H0z" fill="#f5a9b8"/><path d="M0 0l7 7-7 7z" fill="#fff"/><path d="M0 1.6l5.4 5.4L0 12.4z" fill="#ffd800"/><circle cx="2.3" cy="7" r="1.4" fill="none" stroke="#7902aa" stroke-width="0.6"/></g></svg>
            """));

    private static BadgeIcon Infinity() =>
        new(1.6, static (_, x, y, s) => string.Create(CultureInfo.InvariantCulture, $"""
            <svg x="{x:0.#}" y="{y:0.#}" width="{s * 1.6:0.#}" height="{s:0.#}" viewBox="0 0 26 16"><linearGradient id="n" x1="0" x2="1"><stop offset="0" stop-color="#ff3b30"/><stop offset=".2" stop-color="#ff9500"/><stop offset=".4" stop-color="#ffcc00"/><stop offset=".6" stop-color="#34c759"/><stop offset=".8" stop-color="#0a84ff"/><stop offset="1" stop-color="#bf5af2"/></linearGradient><path d="M6.3 3.5C3.7 3.5 1.7 5.5 1.7 8s2 4.5 4.6 4.5c3.6 0 5.1-2.9 6.7-4.5 1.6-1.6 3.1-4.5 6.7-4.5 2.6 0 4.6 2 4.6 4.5s-2 4.5-4.6 4.5c-3.6 0-5.1-2.9-6.7-4.5-1.6-1.6-3.1-4.5-6.7-4.5z" fill="none" stroke="url(#n)" stroke-width="2.4" stroke-linecap="round"/></svg>
            """));

    // A null colour falls back to the theme's text colour, so monochrome glyphs follow light and dark mode.
    private static string Pick(Theme theme, string? light, string? dark) =>
        (theme.Name == "dark" ? dark : light) ?? theme.Text;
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

/// <summary>24x24 Simple Icons paths (CC0) for the brand badges.</summary>
internal static class BrandIcons
{
    public const string Avaloniaui = "M12.034 8.208c-2.003 0-3.627 1.696-3.627 3.789s1.624 3.789 3.627 3.789 3.627-1.697 3.627-3.79-1.624-3.788-3.627-3.788m-7.392 2.067c.72.211 1.248.902 1.248 1.722s-.528 1.51-1.248 1.721c.752 3.54 3.776 6.188 7.392 6.188 1.316 0 2.554-.35 3.632-.967v.914h3.94v-7.528a5 5 0 0 0 0-.224v-.104c0-4.369-3.39-7.91-7.572-7.91-3.616 0-6.64 2.648-7.392 6.188m-.5 2.982c.67 0 1.212-.567 1.212-1.266s-.542-1.265-1.212-1.265-1.211.566-1.211 1.265c0 .7.542 1.266 1.211 1.266M20.682 24H11.8C5.549 23.887.515 18.556.515 12c0-6.627 5.143-12 11.487-12 6.241 0 11.32 5.2 11.483 11.678l-.02 9.743C23.3 22.876 22.12 24 20.683 24";

    public const string Blazor = "M23.8337 8.1013a13.9123 13.9123 0 0 1-13.6424 11.72 10.1053 10.1053 0 0 1-1.994-.121 6.111 6.111 0 0 1-5.0824-5.7607 5.9344 5.9344 0 0 1 11.867-.0838c.025.9835-.4011 1.8464-1.277 1.8713-.9356 0-1.3742-.6677-1.3742-1.5674v-2.5001a1.5313 1.5313 0 0 0-1.5196-1.5328H8.7152a3.6481 3.6481 0 1 0 2.6948 6.0794l.0733-.1093.0734.1213a2.5807 2.5807 0 0 0 2.2007 1.0479 2.9088 2.9088 0 0 0 2.6947-3.0406 7.912 7.912 0 0 0-.217-1.9324 7.4043 7.4043 0 0 0-14.6395 1.6033 7.4971 7.4971 0 0 0 7.307 7.4043s.549.05 1.1677.0357a15.8029 15.8029 0 0 0 8.4747-2.5283c.036-.025.0719.025.048.0614a12.4392 12.4392 0 0 1-9.6901 3.9625A8.7442 8.7442 0 0 1 .003 13.8603a9.049 9.049 0 0 1 3.6349-7.2471 8.8634 8.8634 0 0 1 5.229-1.7262h2.813a7.9145 7.9145 0 0 0 5.8386-2.5777.1093.1093 0 0 1 .0594-.034.1115.1115 0 0 1 .1195.0522.113.113 0 0 1 .0155.0672 7.9345 7.9345 0 0 1-1.2274 3.5493.1075.1075 0 0 0-.0132.0609.1098.1098 0 0 0 .0724.0945.109.109 0 0 0 .0619.0033 8.5054 8.5054 0 0 0 5.9134-4.876.1554.1554 0 0 1 .0546-.0527.1497.1497 0 0 1 .147 0 .1535.1535 0 0 1 .0546.0527 10.779 10.779 0 0 1 1.0575 6.8746zm-14.9383 3.527a2.188 2.188 0 1 0 2.1877 2.1878v-2.0425a.1577.1577 0 0 0-.1497-.1497Z";

    public const string Csharp = "M1.194 7.543v8.913c0 1.103.588 2.122 1.544 2.674l7.718 4.456a3.086 3.086 0 0 0 3.088 0l7.718-4.456a3.087 3.087 0 0 0 1.544-2.674V7.543a3.084 3.084 0 0 0-1.544-2.673L13.544.414a3.086 3.086 0 0 0-3.088 0L2.738 4.87a3.085 3.085 0 0 0-1.544 2.673Zm5.403 2.914v3.087a.77.77 0 0 0 .772.772.773.773 0 0 0 .772-.772.773.773 0 0 1 1.317-.546.775.775 0 0 1 .226.546 2.314 2.314 0 1 1-4.631 0v-3.087c0-.615.244-1.203.679-1.637a2.312 2.312 0 0 1 3.274 0c.434.434.678 1.023.678 1.637a.769.769 0 0 1-.226.545.767.767 0 0 1-1.091 0 .77.77 0 0 1-.226-.545.77.77 0 0 0-.772-.772.771.771 0 0 0-.772.772Zm12.35 3.087a.77.77 0 0 1-.772.772h-.772v.772a.773.773 0 0 1-1.544 0v-.772h-1.544v.772a.773.773 0 0 1-1.317.546.775.775 0 0 1-.226-.546v-.772H12a.771.771 0 1 1 0-1.544h.772v-1.543H12a.77.77 0 1 1 0-1.544h.772v-.772a.773.773 0 0 1 1.317-.546.775.775 0 0 1 .226.546v.772h1.544v-.772a.773.773 0 0 1 1.544 0v.772h.772a.772.772 0 0 1 0 1.544h-.772v1.543h.772a.776.776 0 0 1 .772.772Zm-3.088-2.315h-1.544v1.543h1.544v-1.543Z";

    public const string Dotnet = "M24 8.77h-2.468v7.565h-1.425V8.77h-2.462V7.53H24zm-6.852 7.565h-4.821V7.53h4.63v1.24h-3.205v2.494h2.953v1.234h-2.953v2.604h3.396zm-6.708 0H8.882L4.78 9.863a2.896 2.896 0 0 1-.258-.51h-.036c.032.189.048.592.048 1.21v5.772H3.157V7.53h1.659l3.965 6.32c.167.261.275.442.323.54h.024c-.04-.233-.06-.629-.06-1.185V7.529h1.372zm-8.703-.693a.868.829 0 0 1-.869.829.868.829 0 0 1-.868-.83.868.829 0 0 1 .868-.828.868.829 0 0 1 .869.829Z";

    public const string Github = "M12 .297c-6.63 0-12 5.373-12 12 0 5.303 3.438 9.8 8.205 11.385.6.113.82-.258.82-.577 0-.285-.01-1.04-.015-2.04-3.338.724-4.042-1.61-4.042-1.61C4.422 18.07 3.633 17.7 3.633 17.7c-1.087-.744.084-.729.084-.729 1.205.084 1.838 1.236 1.838 1.236 1.07 1.835 2.809 1.305 3.495.998.108-.776.417-1.305.76-1.605-2.665-.3-5.466-1.332-5.466-5.93 0-1.31.465-2.38 1.235-3.22-.135-.303-.54-1.523.105-3.176 0 0 1.005-.322 3.3 1.23.96-.267 1.98-.399 3-.405 1.02.006 2.04.138 3 .405 2.28-1.552 3.285-1.23 3.285-1.23.645 1.653.24 2.873.12 3.176.765.84 1.23 1.91 1.23 3.22 0 4.61-2.805 5.625-5.475 5.92.42.36.81 1.096.81 2.22 0 1.606-.015 2.896-.015 3.286 0 .315.21.69.825.57C20.565 22.092 24 17.592 24 12.297c0-6.627-5.373-12-12-12";

    public const string Githubactions = "M10.984 13.836a.5.5 0 0 1-.353-.146l-.745-.743a.5.5 0 1 1 .706-.708l.392.391 1.181-1.18a.5.5 0 0 1 .708.707l-1.535 1.533a.504.504 0 0 1-.354.146zm9.353-.147l1.534-1.532a.5.5 0 0 0-.707-.707l-1.181 1.18-.392-.391a.5.5 0 1 0-.706.708l.746.743a.497.497 0 0 0 .706-.001zM4.527 7.452l2.557-1.585A1 1 0 0 0 7.09 4.17L4.533 2.56A1 1 0 0 0 3 3.406v3.196a1.001 1.001 0 0 0 1.527.85zm2.03-2.436L4 6.602V3.406l2.557 1.61zM24 12.5c0 1.93-1.57 3.5-3.5 3.5a3.503 3.503 0 0 1-3.46-3h-2.08a3.503 3.503 0 0 1-3.46 3 3.502 3.502 0 0 1-3.46-3h-.558c-.972 0-1.85-.399-2.482-1.042V17c0 1.654 1.346 3 3 3h.04c.244-1.693 1.7-3 3.46-3 1.93 0 3.5 1.57 3.5 3.5S13.43 24 11.5 24a3.502 3.502 0 0 1-3.46-3H8c-2.206 0-4-1.794-4-4V9.899A5.008 5.008 0 0 1 0 5c0-2.757 2.243-5 5-5s5 2.243 5 5a5.005 5.005 0 0 1-4.952 4.998A2.482 2.482 0 0 0 7.482 12h.558c.244-1.693 1.7-3 3.46-3a3.502 3.502 0 0 1 3.46 3h2.08a3.503 3.503 0 0 1 3.46-3c1.93 0 3.5 1.57 3.5 3.5zm-15 8c0 1.378 1.122 2.5 2.5 2.5s2.5-1.122 2.5-2.5-1.122-2.5-2.5-2.5S9 19.122 9 20.5zM5 9c2.206 0 4-1.794 4-4S7.206 1 5 1 1 2.794 1 5s1.794 4 4 4zm9 3.5c0-1.378-1.122-2.5-2.5-2.5S9 11.122 9 12.5s1.122 2.5 2.5 2.5 2.5-1.122 2.5-2.5zm9 0c0-1.378-1.122-2.5-2.5-2.5S18 11.122 18 12.5s1.122 2.5 2.5 2.5 2.5-1.122 2.5-2.5zm-13 8a.5.5 0 1 0 1 0 .5.5 0 0 0-1 0zm2 0a.5.5 0 1 0 1 0 .5.5 0 0 0-1 0zm12 0c0 1.93-1.57 3.5-3.5 3.5a3.503 3.503 0 0 1-3.46-3.002c-.007.001-.013.005-.021.005l-.506.017h-.017a.5.5 0 0 1-.016-.999l.506-.017c.018-.002.035.006.052.007A3.503 3.503 0 0 1 20.5 17c1.93 0 3.5 1.57 3.5 3.5zm-1 0c0-1.378-1.122-2.5-2.5-2.5S18 19.122 18 20.5s1.122 2.5 2.5 2.5 2.5-1.122 2.5-2.5z";

    public const string Githubsponsors = "M17.625 1.499c-2.32 0-4.354 1.203-5.625 3.03-1.271-1.827-3.305-3.03-5.625-3.03C3.129 1.499 0 4.253 0 8.249c0 4.275 3.068 7.847 5.828 10.227a33.14 33.14 0 0 0 5.616 3.876l.028.017.008.003-.001.003c.163.085.342.126.521.125.179.001.358-.041.521-.125l-.001-.003.008-.003.028-.017a33.14 33.14 0 0 0 5.616-3.876C20.932 16.096 24 12.524 24 8.249c0-3.996-3.129-6.75-6.375-6.75zm-.919 15.275a30.766 30.766 0 0 1-4.703 3.316l-.004-.002-.004.002a30.955 30.955 0 0 1-4.703-3.316c-2.677-2.307-5.047-5.298-5.047-8.523 0-2.754 2.121-4.5 4.125-4.5 2.06 0 3.914 1.479 4.544 3.684.143.495.596.797 1.086.796.49.001.943-.302 1.085-.796.63-2.205 2.484-3.684 4.544-3.684 2.004 0 4.125 1.746 4.125 4.5 0 3.225-2.37 6.216-5.048 8.523z";

    public const string Linkedin = "M20.447 20.452h-3.554v-5.569c0-1.328-.027-3.037-1.852-3.037-1.853 0-2.136 1.445-2.136 2.939v5.667H9.351V9h3.414v1.561h.046c.477-.9 1.637-1.85 3.37-1.85 3.601 0 4.267 2.37 4.267 5.455v6.286zM5.337 7.433c-1.144 0-2.063-.926-2.063-2.065 0-1.138.92-2.063 2.063-2.063 1.14 0 2.064.925 2.064 2.063 0 1.139-.925 2.065-2.064 2.065zm1.782 13.019H3.555V9h3.564v11.452zM22.225 0H1.771C.792 0 0 .774 0 1.729v20.542C0 23.227.792 24 1.771 24h20.451C23.2 24 24 23.227 24 22.271V1.729C24 .774 23.2 0 22.222 0h.003z";

    public const string Nuget = "M1.998.342a1.997 1.997 0 1 0 0 3.995 1.997 1.997 0 0 0 0-3.995zm9.18 4.34a6.156 6.156 0 0 0-6.153 6.155v6.667c0 3.4 2.756 6.154 6.154 6.154h6.667c3.4 0 6.154-2.755 6.154-6.154v-6.667a6.154 6.154 0 0 0-6.154-6.155zm-1.477 2.8a2.496 2.496 0 1 1 0 4.993 2.496 2.496 0 0 1 0-4.993zm7.968 6.16a3.996 3.996 0 1 1-.002 7.992 3.996 3.996 0 0 1 .002-7.992z";

    public const string Onnx = "M23.0325 11.2963c-.0503 0-.1006 0-.1508.0126l-4.021-7.4387c.0754-.1383.1131-.289.1131-.4524 0-.5403-.4398-.9675-.9675-.9675-.2765 0-.5278.113-.7037.3015L9.286 1.156C9.2357.6785 8.821.3016 8.3184.3016c-.5277 0-.9675.4398-.9675.9675 0 .1634.0377.3141.113.4524l-6.245 8.9591c-.0753-.0251-.1633-.0377-.2513-.0377-.5403 0-.9675.4398-.9675.9676 0 .5403.4398.9675.9675.9675h.0377l3.3676 8.3309c-.0503.1257-.088.2639-.088.402 0 .5404.4398.9676.9676.9676.2764 0 .5277-.113.7036-.3015l10.1152.9926c.1005.4273.49.7288.9424.7288.5403 0 .9676-.4398.9676-.9675 0-.2388-.088-.465-.2262-.6283l5.1141-8.8712c.0503.0126.1005.0126.1634.0126.5403 0 .9675-.4398.9675-.9676 0-.5403-.4272-.98-.9675-.98zM17.2272 4.021c.1131.1508.2765.264.4524.3267l-1.533 11.5728c-.1005.0252-.1885.0503-.2764.1005L7.4513 8.708c.0251-.0754.0377-.1634.0377-.2514 0-.0628-.0126-.1256-.0126-.1884zm4.8754 8.5068l-5.177 3.556a1.105 1.105 0 0 0-.1256-.0753L18.3455 4.335h.0126l3.9456 7.288c-.1508.1759-.2388.3895-.2388.6408 0 .1005.0126.1885.0377.2638zM6.3832 7.5016c-.4649.0754-.8293.4775-.8293.955v.0628l-3.4555 2.0481 5.378-7.7026zm.3519 1.91c.1256-.0252.2513-.088.3518-.1634l8.356 7.2628c-.0377.113-.0628.2262-.0628.3518v.0503l-9.311 3.845c-.1382-.201-.3518-.3518-.6031-.402zm8.8963 8.1172c.1257.1382.3016.2513.5026.289l.465 4.046c-.201.1006-.3519.264-.4524.4524l-9.8136-.955zm1.1435.2136c.3267-.1633.5403-.49.5403-.867 0-.088-.0126-.1634-.0377-.2513l4.7372-3.2545-4.8 8.331zm.2513-14.3497l-9.889 4.31-.1131-.0755 1.2565-5.3906h.0377c.3393 0 .6409-.1759.8168-.4397l7.891 1.5706zM1.935 11.6105c0-.0629-.0126-.1257-.0126-.1885l3.9079-2.2995c.0754.0754.1633.1508.2638.201L4.8252 20.243l-3.2043-7.9036c.1885-.176.3142-.4398.3142-.7288Z";

    public const string Reactivex = "M7.402 2.343c-2.224.984-3.615 2.583-4.4 3.747-.852 1.268-1.184 2.319-1.184 2.328-.002.036.005-.017 0 .019-.246.7-.473 1.798-.473 1.807-.265 1.344-.142 2.593-.142 2.612l.029.246a9.58 9.58 0 01.132-1.012c.019-.133.37-2.016 1.694-3.511.142-.218 1.675-2.233 4.495-2.233.606 0 1.24.094 1.874.283h.019c.038.01.87.313 1.173.464.284.142.786.36.795.36h.02c2.715 1.325 5.062 1.75 5.081 1.76.672.114 1.278.17 1.817.17 1.079 0 1.855-.236 2.262-.69.237-.26.307-.559.293-.814.019-.985-.785-2.044-1.467-2.754a10.868 10.868 0 00-1.542-1.344c-2.044-1.514-4.23-2.28-6.52-2.28-2.347.009-3.937.832-3.956.842zm7.419 2.659c.284 0 .511.227.511.51a.509.509 0 01-.511.512.509.509 0 01-.511-.511c0-.284.227-.511.511-.511zm-6.605-1.94c.075 0 .123.019.142.019l3.227 1.003-.123.255-1.543-.482c-.548-.17-1.12-.351-1.656-.52-.01 0-.028-.01-.047-.01-.02 0-.048 0-.067.01-.293.075-1.097.359-1.334.785a.481.481 0 00-.038.378c0 .01.17.54.596 1.088l2.14-.104 1.428-.066-.142.293-3.549.17c-.53-.643-.738-1.286-.738-1.286C6.181 3.554 8.083 3.07 8.083 3.07c.045-.001.09-.006.133-.01zm11.223 15.747c2.177-.946 3.104-2.584 3.104-2.584 2.035-2.772 1.344-5.697 1.344-5.697-1.296 2.82-2.48 3.596-2.48 3.596 3.19-4.854.02-7.788.02-7.788C22.723 9.1 21 12.468 21 12.468c-1.448 3.048-3.502 4.136-3.502 4.136 2.29.426 3.975-1.117 3.975-1.117-3.284 3.549-6.842 3.379-6.842 3.379 1.495 1.675 3.738 1.533 3.738 1.533-2.934.69-5.688-.284-7.95-2.167-.425-.35-.832-.73-1.21-1.136-.144-.15-.28-.31-.417-.464-.047 1.751 1.779 3.379 1.779 3.379-2.29-.947-3.34-3-3.34-3s-1.543-2.631-.426-5.631c1.107-2.962 4.419-3.626 4.504-3.645-.251-.117-.644-.292-.814-.367-.293-.142-1.145-.455-1.145-.455a6.397 6.397 0 00-1.798-.274c-2.792 0-4.277 2.11-4.277 2.11-1.316 1.477-1.628 3.388-1.628 3.388-.37 1.827.028 3.748.028 3.748s.038.151.048.217c.303.72.69 1.43 1.145 2.101 2.46 3.672 6.454 4.94 6.454 4.94 5.914 2.006 9.955-.946 9.955-.946 3.72-2.555 4.467-5.508 4.467-5.508-3.01 2.338-4.306 2.12-4.306 2.12zM1.307 14.948a12.545 12.545 0 01-.36-1.78c-.01-.098-.025-.207-.037-.302 0 0-.133-1.287.151-2.697 0 0 .01-.038.02-.095.036-.203.093-.407.132-.577.085-.37.208-.814.33-1.174 0 0 1.307-4.287 5.726-6.245 0 0 1.524-.805 3.823-.862-.162-.16-.349-.329-.51-.435-1.08-.72-2.688-.956-3.663.057-.293.303-.54.634-.814.937-.312.34-.69.624-1.126.785-.378.142-.757.114-1.145.18-.397.066-.804.208-1.126.464-.35.284-.492.662-.53 1.097-.038.341-.028.691-.047 1.032-.048 1.003-.37 1.287-1.089 1.845-.303.227-.558.53-.747.852-.568 1.003.34 2.044.388 3.057.01.208-.01.416-.085.615-.076.217-.228.36-.35.54-.171.236-.285.52-.237.813.047.293.199.568.34.823.275.455.616.862.975 1.25.012.016.038.04.054.052l-.073-.232z";

    public const string Rss = "M19.199 24C19.199 13.467 10.533 4.8 0 4.8V0c13.165 0 24 10.835 24 24h-4.801zM3.291 17.415c1.814 0 3.293 1.479 3.293 3.295 0 1.813-1.485 3.29-3.301 3.29C1.47 24 0 22.526 0 20.71s1.475-3.294 3.291-3.295zM15.909 24h-4.665c0-6.169-5.075-11.245-11.244-11.245V8.09c8.727 0 15.909 7.184 15.909 15.91z";

    public const string Windows = "M0,0H11.377V11.372H0ZM12.623,0H24V11.372H12.623ZM0,12.623H11.377V24H0Zm12.623,0H24V24H12.623";
}
