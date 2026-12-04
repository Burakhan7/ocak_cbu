using System.Net;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using UOM.Domain.Constants;
using UOM.Web;
using UOM.Domain.Entities;
using UOM.Domain.Enums;
using UOM.Infrastructure.Identity;
using UOM.Infrastructure.Persistence;
using UOM.Infrastructure.Persistence.Seed;

namespace UOM.Web.IntegrationTests;

public class TeskilatParentScreenIntegrationTests
{
    private const string ParentPassword = "TeskilatParent!2026";
    private const string ChildPassword = "AhmetliMerkez!2026";
    private const string TaskTitle = "Pano kablosu";
    private const string TaskBody = "Ahmetli panosunu kontrol etsin";
    private const string SecondTitle = "Ikinci gorev";
    private const string SecondBody = "Ayni ilceye ikinci gorev";
    private const string AkhisarTitle = "Akhisar gorevi";
    private const string AkhisarBody = "Akhisar kaydini gor";

    [Fact]
    public async Task Parent_sees_the_yunusemre_board_and_child_is_turned_away()
    {
        using var factory = CreateFactory();
        var (ahmetliId, akhisarId) = await SeedAsync(factory.Services);

        var anonymous = await CreateClient(factory).GetAsync("/teskilat-alani/merkez");
        anonymous.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(anonymous).Should().StartWith("/teskilat-alani/giris");

        var parent = CreateClient(factory);
        var home = await SignInAsync(parent, TeskilatAccounts.ParentName, ParentPassword);
        home.Should().Contain("href=\"/teskilat-alani/merkez\"");
        home.Should().Contain("href=\"/teskilat-alani/hesaplar\"");
        home.Should().Contain("href=\"/teskilat-alani/izinler\"");
        home.Should().Contain("href=\"/teskilat-alani/yazismalar\"");
        home.Should().Contain("href=\"/teskilat-alani/gorevler\"");

        (await parent.GetAsync("/teskilat-alani/hesaplar")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await parent.GetAsync("/teskilat-alani/izinler")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await parent.GetAsync("/teskilat-alani/yazismalar")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await parent.GetAsync("/teskilat-alani/gorevler")).StatusCode.Should().Be(HttpStatusCode.OK);

        var board = Text(await parent.GetStringAsync("/teskilat-alani/merkez"));
        board.Should().Contain("tokens.css");
        board.Should().Contain("site.css");
        board.Should().Contain("bootstrap.min.css");
        board.Should().NotContain("logo-placeholder");
        board.Should().NotContain("Yeni görev ver");
        board.Should().NotContain("İlçeyi Düzenle");
        board.Should().NotContain("İlçeyi Sil");
        board.Should().NotContain("Başkan");
        board.Should().NotContain(TaskTitle);

        TeskilatMonogram.From("Yunusemre").Should().Be("YU");
        TeskilatMonogram.From("Şehzadeler").Should().Be("ŞE");
        TeskilatMonogram.From("Kırkağaç").Should().Be("KI");
        TeskilatMonogram.From("Gölmarmara").Should().Be("GÖ");

        var hub = Between(board, "teskilat-board__hub", "teskilat-board__empty");
        hub.Should().Contain("teskilat-board__logo");
        hub.Should().Contain(">YU<");
        hub.Should().Contain(">Yunusemre<");
        hub.Should().NotContain("<img");
        board.Should().NotContain("<img");
        board.Should().Contain("Aktif görev yok.");
        board.Should().NotContain("teskilat-board__cable");

        var catalog = Section(board, "teskilat-board__catalog");
        Regex.IsMatch(catalog, "<a\\b").Should().BeFalse();
        Regex.Matches(catalog, "class=\"teskilat-board__district\"").Count
            .Should().Be(ManisaDistrictCatalog.All.Length);
        foreach (var (name, slug) in ManisaDistrictCatalog.All)
        {
            Regex.Matches(catalog, ">" + Regex.Escape(name) + "<").Count.Should().Be(1);
            var card = Card(catalog, $"id=\"ilce-{slug}\"");
            card.Should().Contain(">" + TeskilatMonogram.From(name) + "<");
            card.Should().NotContain("<img");
        }

        var css = await parent.GetStringAsync("/css/site.css");
        var hover = css.IndexOf(".teskilat-board__district:hover", StringComparison.Ordinal);
        hover.Should().BeGreaterThanOrEqualTo(0);
        css[hover..Math.Min(css.Length, hover + 280)].Should().Contain("transform: none");
        css.Should().Contain(".manisa-map__district:hover .manisa-map__shape");
        css.Should().Contain("translateY(-6px)");

        var accounts = await parent.GetStringAsync("/teskilat-alani/hesaplar");
        var opened = await parent.PostAsync(
            $"/teskilat-alani/hesaplar/{ahmetliId}/ac",
            Fields(accounts, ("password", ChildPassword)));
        opened.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(opened).Should().Be("/teskilat-alani/hesaplar");

        var firstId = await AssignAsync(parent, ahmetliId, TaskTitle, TaskBody);
        var withOne = Text(await parent.GetStringAsync("/teskilat-alani/merkez"));
        withOne.Should().NotContain("Aktif görev yok.");
        withOne.Should().Contain(TaskTitle);
        withOne.Should().NotContain(TaskBody);
        withOne.Should().Contain("Sürüyor");
        withOne.Should().Contain("Bitti");
        var nodes = Between(withOne, "teskilat-board__nodes", "teskilat-board__catalog");
        Regex.IsMatch(nodes, "<a\\b").Should().BeFalse();
        nodes.Should().Contain("id=\"bagli-ahmetli\"");
        nodes.Should().Contain(">AH<");
        nodes.Should().Contain(">Ahmetli<");
        nodes.Should().NotContain(">Akhisar<");
        Cable(nodes, TaskTitle).Should().Contain("teskilat-board__cable--verildi");
        Regex.Matches(nodes, "teskilat-board__cable--").Count.Should().Be(1);
        Regex.Matches(nodes, "class=\"teskilat-board__node\"").Count.Should().Be(1);

        await AssignAsync(parent, ahmetliId, SecondTitle, SecondBody);
        var stillOne = Between(
            Text(await parent.GetStringAsync("/teskilat-alani/merkez")),
            "teskilat-board__nodes",
            "teskilat-board__catalog");
        Regex.Matches(stillOne, "class=\"teskilat-board__node\"").Count.Should().Be(1);
        stillOne.Should().Contain(TaskTitle);
        stillOne.Should().Contain(SecondTitle);
        Cable(stillOne, SecondTitle).Should().Contain("teskilat-board__cable--verildi");
        Regex.Matches(stillOne, "teskilat-board__cable--").Count.Should().Be(2);

        await AddDeletedTaskAsync(factory.Services, akhisarId);
        var withoutDeleted = Between(
            Text(await parent.GetStringAsync("/teskilat-alani/merkez")),
            "teskilat-board__nodes",
            "teskilat-board__catalog");
        withoutDeleted.Should().NotContain(">Akhisar<");
        withoutDeleted.Should().NotContain("Silinmis gorev");

        await AssignAsync(parent, akhisarId, AkhisarTitle, AkhisarBody);
        var both = Between(
            Text(await parent.GetStringAsync("/teskilat-alani/merkez")),
            "teskilat-board__nodes",
            "teskilat-board__catalog");
        both.Should().Contain(">Ahmetli<");
        both.Should().Contain(">Akhisar<");
        both.Should().Contain(AkhisarTitle);
        Cable(both, AkhisarTitle).Should().Contain("teskilat-board__cable--verildi");
        Regex.Matches(both, "teskilat-board__cable--").Count.Should().Be(3);
        Regex.IsMatch(
            Section(Text(await parent.GetStringAsync("/teskilat-alani/merkez")), "teskilat-board__catalog"),
            "<a\\b").Should().BeFalse();

        var taskList = await parent.GetStringAsync("/teskilat-alani/gorevler");
        Text(taskList).Should().Contain("name=\"progress\"");
        var running = await parent.PostAsync(
            $"/teskilat-alani/gorevler/{firstId}/ilerleme",
            Fields(taskList, ("progress", "Suruyor")));
        running.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(running).Should().Be("/teskilat-alani/gorevler");
        var runningNodes = Between(
            Text(await parent.GetStringAsync("/teskilat-alani/merkez")),
            "teskilat-board__nodes",
            "teskilat-board__catalog");
        Cable(runningNodes, TaskTitle).Should().Contain("teskilat-board__cable--suruyor");
        Cable(runningNodes, SecondTitle).Should().Contain("teskilat-board__cable--verildi");

        var again = await parent.GetStringAsync("/teskilat-alani/gorevler");
        var finished = await parent.PostAsync(
            $"/teskilat-alani/gorevler/{firstId}/ilerleme",
            Fields(again, ("progress", "Bitti")));
        finished.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var finishedNodes = Between(
            Text(await parent.GetStringAsync("/teskilat-alani/merkez")),
            "teskilat-board__nodes",
            "teskilat-board__catalog");
        Cable(finishedNodes, TaskTitle).Should().Contain("teskilat-board__cable--bitti");
        finishedNodes.Should().Contain(TaskTitle);
        Regex.Matches(finishedNodes, "teskilat-board__cable--").Count.Should().Be(3);

        var child = CreateClient(factory);
        var childHome = await SignInAsync(child, "Ahmetli", ChildPassword);
        childHome.Should().NotContain("href=\"/teskilat-alani/merkez\"");
        childHome.Should().NotContain("href=\"/teskilat-alani/hesaplar\"");
        childHome.Should().NotContain("href=\"/teskilat-alani/izinler\"");
        childHome.Should().Contain("href=\"/teskilat-alani/yazismalar\"");
        childHome.Should().Contain("href=\"/teskilat-alani/gorevler\"");

        var refused = await child.GetAsync("/teskilat-alani/merkez");
        refused.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(refused).Should().Be("/teskilat-alani");
        Location(await child.GetAsync("/teskilat-alani/hesaplar")).Should().Be("/teskilat-alani");
        Location(await child.GetAsync("/teskilat-alani/izinler")).Should().Be("/teskilat-alani");

        var childTasks = await child.GetStringAsync("/teskilat-alani/gorevler");
        childTasks.Should().NotContain("name=\"progress\"");
        var childChange = await child.PostAsync(
            $"/teskilat-alani/gorevler/{firstId}/ilerleme",
            Fields(childHome, ("progress", "Verildi")));
        childChange.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(childChange).Should().Be("/teskilat-alani/gorevler");
        Cable(
            Between(Text(await parent.GetStringAsync("/teskilat-alani/merkez")), "teskilat-board__nodes", "teskilat-board__catalog"),
            TaskTitle).Should().Contain("teskilat-board__cable--bitti");

        var resetPage = await parent.GetStringAsync("/teskilat-alani/gorevler");
        var reset = await parent.PostAsync(
            $"/teskilat-alani/gorevler/{firstId}/ilerleme",
            Fields(resetPage, ("progress", "Verildi")));
        reset.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Cable(
            Between(Text(await parent.GetStringAsync("/teskilat-alani/merkez")), "teskilat-board__nodes", "teskilat-board__catalog"),
            TaskTitle).Should().Contain("teskilat-board__cable--verildi");

        var blocked = await child.PostAsync(
            "/teskilat-alani/merkez/izinler/anahtar",
            Fields(childHome, ("enabled", "false")));
        blocked.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(blocked).Should().Be("/teskilat-alani");
        (await SwitchEnabledAsync(factory.Services)).Should().BeTrue();
    }

    private static async Task<int> AssignAsync(HttpClient client, int assigneeId, string title, string body)
    {
        var page = await client.GetStringAsync("/teskilat-alani/gorevler");
        var assigned = await client.PostAsync(
            "/teskilat-alani/gorevler",
            Fields(page, ("assigneeId", assigneeId.ToString()), ("title", title), ("body", body)));
        assigned.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var location = Location(assigned);
        location.Should().StartWith("/teskilat-alani/gorevler/");
        return int.Parse(Regex.Match(location, @"/gorevler/(\d+)").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string Cable(string html, string title)
    {
        var at = html.IndexOf(">" + title + "<", StringComparison.Ordinal);
        at.Should().BeGreaterThan(0);
        var start = html.LastIndexOf("teskilat-board__cable ", at, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0);
        return html[start..at];
    }

    private static async Task AddDeletedTaskAsync(IServiceProvider services, int assigneeId)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var task = new TeskilatTask
        {
            AssigneeAccountId = assigneeId,
            Title = "Silinmis gorev",
            Body = "Bu gorev panoda durmaz",
        };
        db.TeskilatTasks.Add(task);
        await db.SaveChangesAsync();
        task.IsDeleted = true;
        await db.SaveChangesAsync();
    }

    private static async Task<(int AhmetliId, int AkhisarId)> SeedAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        db.Districts.Add(new District { Name = "Ahmetli", Slug = "ahmetli", IsActive = false });
        db.Districts.Add(new District { Name = "Akhisar", Slug = "akhisar", IsActive = false });
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<TeskilatAccount>>();
        var parent = new TeskilatAccount
        {
            Name = TeskilatAccounts.ParentName,
            NormalizedName = TeskilatAccounts.NormalizeName(TeskilatAccounts.ParentName),
            Rank = TeskilatRank.Parent,
            IsActive = true,
        };
        parent.PasswordHash = hasher.HashPassword(parent, ParentPassword);
        db.TeskilatAccounts.Add(parent);
        await db.SaveChangesAsync();
        await scope.ServiceProvider.GetRequiredService<TeskilatParentBootstrap>().EnsureAsync();
        var ahmetliId = await db.TeskilatAccounts.Where(account => account.Name == "Ahmetli").Select(account => account.Id).SingleAsync();
        var akhisarId = await db.TeskilatAccounts.Where(account => account.Name == "Akhisar").Select(account => account.Id).SingleAsync();
        return (ahmetliId, akhisarId);
    }

    private static async Task<bool> SwitchEnabledAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<TeskilatPermissionService>().ChildToChildEnabledAsync();
    }

    private static async Task<string> SignInAsync(HttpClient client, string name, string password)
    {
        var login = await client.GetAsync("/teskilat-alani/giris");
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        var html = await login.Content.ReadAsStringAsync();
        var response = await client.PostAsync("/teskilat-alani/giris", Fields(html, ("Name", name), ("Password", password)));
        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(response).Should().Be("/teskilat-alani");
        return await client.GetStringAsync("/teskilat-alani");
    }

    private static string Card(string html, string marker)
    {
        var at = html.IndexOf(marker, StringComparison.Ordinal);
        at.Should().BeGreaterThanOrEqualTo(0);
        var end = html.IndexOf("</article>", at, StringComparison.Ordinal);
        end.Should().BeGreaterThan(at);
        return html[at..end];
    }

    private static string Section(string html, string className)
    {
        var at = html.IndexOf($"class=\"{className}\"", StringComparison.Ordinal);
        at.Should().BeGreaterThanOrEqualTo(0);
        return html[at..];
    }

    private static string Between(string html, string start, string end)
    {
        var at = html.IndexOf(start, StringComparison.Ordinal);
        at.Should().BeGreaterThanOrEqualTo(0);
        var to = html.IndexOf(end, at, StringComparison.Ordinal);
        to.Should().BeGreaterThan(at);
        return html[at..to];
    }

    private static FormUrlEncodedContent Fields(string html, params (string Name, string Value)[] extra)
    {
        var fields = new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value,
        };
        fields["__RequestVerificationToken"].Should().NotBeNullOrEmpty();
        foreach (var (name, value) in extra)
        {
            fields[name] = value;
        }

        return new FormUrlEncodedContent(fields);
    }

    private static string Text(string html) => System.Net.WebUtility.HtmlDecode(html);

    private static string Location(HttpResponseMessage response)
    {
        var location = response.Headers.Location!;
        return location.IsAbsoluteUri ? location.PathAndQuery : location.OriginalString;
    }

    private static WebApplicationFactory<Program> CreateFactory() =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", "Server=test;Database=test;Trusted_Connection=True;TrustServerCertificate=True");
            builder.UseSetting("Database:UseInMemory", "true");
            builder.UseSetting("Database:InMemoryName", Guid.NewGuid().ToString());
            builder.UseSetting("RateLimit:LoginPerMinutePerIp", "30");
        });

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = true,
        });
}
