using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using UOM.Domain.Constants;
using UOM.Domain.Entities;
using UOM.Domain.Enums;
using UOM.Infrastructure.Identity;
using UOM.Infrastructure.Persistence;
using UOM.Infrastructure.Persistence.Seed;

namespace UOM.Web.IntegrationTests;

public class TeskilatBoardDialogIntegrationTests
{
    private const string ParentPassword = "TeskilatParent!2026";
    private const string ChildPassword = "AhmetliDiyalog!2026";
    private const string LiveTitle = "Canli gorev";
    private const string LiveBody = "Canli gorev metni kartta durmaz";
    private const string DialogMessage = "Diyalogdan giden ileti";
    private const string FinishedTitle = "Arsivlenen gorev";
    private const string FinishedBody = "Arsiv gorev metni onizlemede durmaz";
    private const string FinishedMessage = "Arsiv onizlemesinde gorunen ileti";

    [Fact]
    public async Task Merkez_splits_live_chat_and_archive_dialogs_without_leaving_the_board()
    {
        using var factory = CreateFactory();
        var ahmetliId = await SeedAsync(factory.Services);
        var parent = CreateClient(factory);
        await SignInAsync(parent, TeskilatAccounts.ParentName, ParentPassword);

        var css = await parent.GetStringAsync("/css/site.css");
        var frame = css.IndexOf(".teskilat-dialog__frame {", StringComparison.Ordinal);
        frame.Should().BeGreaterThanOrEqualTo(0);
        var frameRule = css[frame..css.IndexOf('}', frame)];
        frameRule.Should().Contain("width: 75vw");
        frameRule.Should().Contain("height: 75vh");
        frameRule.Should().Contain("overflow: hidden");
        css.Should().Contain("html.teskilat-dialog-open");
        css.Should().Contain("body.teskilat-dialog-open");
        var pageLock = css.IndexOf("html.teskilat-dialog-open", StringComparison.Ordinal);
        css[pageLock..css.IndexOf('}', pageLock)].Should().Contain("overflow: hidden");
        var bodyRule = css.IndexOf(".teskilat-dialog__body {", StringComparison.Ordinal);
        var bodyCss = css[bodyRule..css.IndexOf('}', bodyRule)];
        bodyCss.Should().Contain("overflow-y: auto");
        bodyCss.Should().Contain("scrollbar-width: thin");
        var firstHover = css.IndexOf(".teskilat-board__district:hover", StringComparison.Ordinal);
        css[firstHover..Math.Min(css.Length, firstHover + 280)].Should().Contain("transform: none");
        var lift = css.IndexOf(".teskilat-board__catalog .teskilat-board__district:hover", StringComparison.Ordinal);
        lift.Should().BeGreaterThan(firstHover);
        css[lift..css.IndexOf('}', lift)].Should().Contain("translateY(-4px)");
        Regex.IsMatch(css, @"(?<!-)filter:\s*blur").Should().BeFalse();

        var liveId = await AssignAsync(parent, ahmetliId, LiveTitle, LiveBody);
        var finishedId = await AssignAsync(parent, ahmetliId, FinishedTitle, FinishedBody);
        var sent = await parent.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{finishedId}",
            Fields(await parent.GetStringAsync($"/teskilat-alani/ilce/ahmetli?gorev={finishedId}"), ("body", FinishedMessage)));
        sent.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var finished = await parent.PostAsync(
            $"/teskilat-alani/gorevler/{finishedId}/ilerleme",
            Fields(await parent.GetStringAsync("/teskilat-alani/gorevler"), ("progress", "Bitti")));
        finished.StatusCode.Should().Be(HttpStatusCode.Redirect);

        var board = Text(await parent.GetStringAsync("/teskilat-alani/merkez"));
        board.Should().Contain("teskilat-dialog.js");
        board.Should().Contain("id=\"teskilat-dialog\"");
        board.Should().Contain("teskilat-dialog__composer");
        board.Should().Contain("aria-label=\"Dosya\"");
        board.Should().Contain("aria-label=\"Kapat\"");
        board.Should().Contain(">Geri<");
        board.Should().Contain(">Gönder<");
        board.Should().NotContain("tailwind");
        board.Should().NotContain(LiveBody);
        board.Should().NotContain(FinishedBody);
        board.Should().NotContain("<img");
        board.Should().NotContain("teskilat-board__cable--bitti");

        var nodes = Between(board, "teskilat-board__nodes", "teskilat-board__catalog");
        nodes.Should().Contain("teskilat-board__live");
        nodes.Should().Contain("teskilat-board__node-card--verildi");
        nodes.Should().Contain("href=\"/teskilat-alani/ilce/ahmetli\"");
        nodes.Should().Contain("data-slug=\"ahmetli\"");
        nodes.Should().Contain(LiveTitle);
        nodes.Should().NotContain(FinishedTitle);
        nodes.Should().NotContain("/gorev");
        nodes.Should().NotContain("Görev ekle");

        var catalogAt = board.IndexOf("teskilat-board__catalog", StringComparison.Ordinal);
        var dataAt = board.IndexOf("id=\"teskilat-dialog-data\"", StringComparison.Ordinal);
        dataAt.Should().BeGreaterThan(catalogAt);
        var dialogData = board[dataAt..];
        dialogData.Should().Contain(FinishedTitle);
        dialogData.Should().Contain(FinishedMessage);
        dialogData.Should().Contain("Bitti");
        dialogData.Should().NotContain(FinishedBody);

        var catalog = board[catalogAt..];
        var ahmetli = Card(catalog, "id=\"ilce-ahmetli\"");
        var linkStart = ahmetli.IndexOf("teskilat-board__district-link", StringComparison.Ordinal);
        var linkEnd = ahmetli.IndexOf("</a>", linkStart, StringComparison.Ordinal);
        var link = ahmetli[linkStart..linkEnd];
        link.Should().Contain("href=\"/teskilat-alani/ilce/ahmetli\"");
        link.Should().NotContain("Görev ekle");
        link.Should().NotContain("Düzenle");
        link.Should().NotContain(">Sil<");
        ahmetli.Should().Contain("Görev ekle");
        ahmetli.Should().Contain("Düzenle");
        ahmetli.Should().Contain(">Sil<");
        ahmetli.Should().Contain("href=\"/teskilat-alani/ilce/ahmetli/gorev\"");
        ahmetli.Should().Contain("href=\"/teskilat-alani/ilce/ahmetli/duzenle\"");
        Regex.IsMatch(ahmetli, "teskilat-board__archive-count\"[^>]*>1<").Should().BeTrue();
        var yunusemre = Card(catalog, "id=\"ilce-yunusemre\"");
        yunusemre.Should().NotContain(">Sil<");
        yunusemre.Should().NotContain("Görev ekle");
        Regex.IsMatch(yunusemre, "teskilat-board__archive-count\"[^>]*>0<").Should().BeTrue();

        var empty = await parent.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{liveId}",
            Fields(board, ("body", "  "), ("yanit", "json")));
        empty.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonField(await empty.Content.ReadAsStringAsync(), "error").Should().Be("İleti boş olamaz.");
        (await BodyExistsAsync(factory.Services, "İleti boş olamaz.")).Should().BeFalse();

        var posted = await parent.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{liveId}",
            Fields(board, ("body", DialogMessage), ("yanit", "json")));
        posted.StatusCode.Should().Be(HttpStatusCode.OK);
        var payload = JsonDocument.Parse(await posted.Content.ReadAsStringAsync());
        payload.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
        payload.RootElement.GetProperty("body").GetString().Should().Be(DialogMessage);
        payload.RootElement.GetProperty("sender").GetString().Should().Be("Yunusemre");
        payload.Dispose();
        (await BodyExistsAsync(factory.Services, DialogMessage)).Should().BeTrue();

        var archived = await parent.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{finishedId}",
            Fields(board, ("body", "Arsive yazilamaz"), ("yanit", "json")));
        archived.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonField(await archived.Content.ReadAsStringAsync(), "error").Should().Be("Arşivlenen yazışmaya yazılamaz.");
        (await BodyExistsAsync(factory.Services, "Arsive yazilamaz")).Should().BeFalse();

        var child = CreateClient(factory);
        await SignInAsync(child, "Ahmetli", ChildPassword);
        var blockedBoard = await child.GetAsync("/teskilat-alani/merkez");
        blockedBoard.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(blockedBoard).Should().Be("/teskilat-alani");
        var blockedSend = await child.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{liveId}",
            Fields(await child.GetStringAsync("/teskilat-alani"), ("body", "Cocuk diyalogdan yazamaz"), ("yanit", "json")));
        Location(blockedSend).Should().Be("/teskilat-alani");
        (await BodyExistsAsync(factory.Services, "Cocuk diyalogdan yazamaz")).Should().BeFalse();
    }

    private static async Task<int> AssignAsync(HttpClient client, int assigneeId, string title, string body)
    {
        var page = await client.GetStringAsync("/teskilat-alani/gorevler");
        var assigned = await client.PostAsync(
            "/teskilat-alani/gorevler",
            Fields(page, ("assigneeId", assigneeId.ToString()), ("title", title), ("body", body)));
        assigned.StatusCode.Should().Be(HttpStatusCode.Redirect);
        return int.Parse(Regex.Match(Location(assigned), @"/gorevler/(\d+)").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task<int> SeedAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        db.Districts.Add(new District { Name = "Ahmetli", Slug = "ahmetli", IsActive = false });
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
        var account = await db.TeskilatAccounts.SingleAsync(item => item.Name == "Ahmetli");
        account.IsActive = true;
        account.PasswordHash = hasher.HashPassword(account, ChildPassword);
        await db.SaveChangesAsync();
        return account.Id;
    }

    private static async Task<bool> BodyExistsAsync(IServiceProvider services, string body)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.TeskilatMessages.AnyAsync(message => message.Body == body);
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

    private static string JsonField(string json, string name)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.GetProperty(name).GetString()!;
    }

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
