using System.Net;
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

public class TeskilatArchiveIntegrationTests
{
    private const string ParentPassword = "TeskilatParent!2026";
    private const string AhmetliPassword = "AhmetliArsiv!2026";
    private const string RunningTitle = "Suren gorev";
    private const string FinishedTitle = "Yazili biten";
    private const string SilentTitle = "Sessiz biten";
    private const string FinishedMessage = "Biten gorevin iletisi";
    private const string SilentBody = "Bu metin arsiv satirinda durmaz";
    private const string LateMessage = "Arsive yazilan ileti";

    [Fact]
    public async Task Finished_task_leaves_the_board_and_stays_in_the_read_only_archive()
    {
        using var factory = CreateFactory();
        var (ahmetliId, akhisarId) = await SeedAsync(factory.Services);
        var silentId = await SeedFinishedWithoutMessagesAsync(factory.Services, akhisarId);
        var parent = CreateClient(factory);
        await SignInAsync(parent, TeskilatAccounts.ParentName, ParentPassword);

        var runningId = await AssignAsync(parent, ahmetliId, RunningTitle, "Suruyor metni");
        var finishedId = await AssignAsync(parent, ahmetliId, FinishedTitle, "Biten metin");
        var sent = await parent.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{finishedId}",
            Fields(await parent.GetStringAsync($"/teskilat-alani/ilce/ahmetli?gorev={finishedId}"), ("body", FinishedMessage)));
        sent.StatusCode.Should().Be(HttpStatusCode.Redirect);

        var taskList = await parent.GetStringAsync("/teskilat-alani/gorevler");
        var running = await parent.PostAsync(
            $"/teskilat-alani/gorevler/{runningId}/ilerleme",
            Fields(taskList, ("progress", "Suruyor")));
        running.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var finished = await parent.PostAsync(
            $"/teskilat-alani/gorevler/{finishedId}/ilerleme",
            Fields(await parent.GetStringAsync("/teskilat-alani/gorevler"), ("progress", "Bitti")));
        finished.StatusCode.Should().Be(HttpStatusCode.Redirect);

        var board = Text(await parent.GetStringAsync("/teskilat-alani/merkez"));
        var nodes = Between(board, "teskilat-board__nodes", "teskilat-board__catalog");
        nodes.Should().Contain(RunningTitle);
        nodes.Should().Contain("teskilat-board__cable--suruyor");
        nodes.Should().NotContain(FinishedTitle);
        nodes.Should().NotContain(SilentTitle);
        nodes.Should().Contain(">AH<");
        Card(Section(board, "teskilat-board__catalog"), "id=\"ilce-ahmetli\"").Should().Contain("Görev ekle");
        board.Should().Contain("href=\"/teskilat-alani/arsiv\"");

        var district = Text(await parent.GetStringAsync("/teskilat-alani/ilce/ahmetli"));
        var card = Between(district, "teskilat-district__card", "teskilat-district__chat");
        card.Should().Contain(RunningTitle);
        card.Should().Contain("Sürüyor");
        card.Should().NotContain(FinishedTitle);
        card.Should().NotContain(SilentTitle);
        district.Should().Contain($"/teskilat-alani/ilce/ahmetli?arsiv={finishedId}");
        district.Should().NotContain(FinishedMessage);

        var onlyArchive = Text(await parent.GetStringAsync("/teskilat-alani/ilce/akhisar"));
        onlyArchive.Should().Contain(">Akhisar<");
        onlyArchive.Should().Contain(SilentTitle);
        onlyArchive.Should().Contain($"href=\"/teskilat-alani/ilce/akhisar?arsiv={silentId}\"");
        onlyArchive.Should().NotContain("teskilat-district__card");
        onlyArchive.Should().NotContain("Sohbet bir göreve aittir.");
        onlyArchive.Should().NotContain("<textarea");
        var silentOnDistrict = Text(await parent.GetStringAsync($"/teskilat-alani/ilce/akhisar?arsiv={silentId}"));
        silentOnDistrict.Should().Contain("teskilat-district__archive-scroll");
        silentOnDistrict.Should().Contain("Bu görevde ileti yok.");
        silentOnDistrict.Should().NotContain("<textarea");
        silentOnDistrict.Should().NotContain("teskilat-district__card");

        var otherId = await AssignAsync(parent, ahmetliId, "Ikinci arsiv", "Ikinci metin");
        var otherFinished = await parent.PostAsync(
            $"/teskilat-alani/gorevler/{otherId}/ilerleme",
            Fields(await parent.GetStringAsync("/teskilat-alani/gorevler"), ("progress", "Bitti")));
        otherFinished.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var openedArchive = Text(await parent.GetStringAsync($"/teskilat-alani/ilce/ahmetli?arsiv={finishedId}"));
        Between(openedArchive, "teskilat-district__archive-scroll", "teskilat-district__archives")
            .Should().Contain(FinishedMessage);
        openedArchive.Should().Contain("teskilat-district__card");
        openedArchive.Should().Contain(RunningTitle);
        openedArchive.Should().Contain($"arsiv={otherId}");
        Regex.IsMatch(openedArchive, $"href=\"/teskilat-alani/ilce/ahmetli\\?arsiv={finishedId}\"").Should().BeFalse();
        var replaced = Text(await parent.GetStringAsync($"/teskilat-alani/ilce/ahmetli?arsiv={otherId}"));
        var replacedChat = Between(replaced, "teskilat-district__archive-chat", "teskilat-district__archives");
        replacedChat.Should().Contain("Ikinci arsiv");
        replacedChat.Should().Contain("teskilat-district__archive-scroll");
        replacedChat.Should().NotContain(FinishedMessage);
        replaced.Should().Contain($"arsiv={finishedId}");

        var archive = Text(await parent.GetStringAsync("/teskilat-alani/arsiv"));
        archive.Should().Contain("Ahmetli");
        archive.Should().Contain(FinishedTitle);
        archive.Should().Contain("Akhisar");
        archive.Should().Contain(SilentTitle);
        archive.Should().NotContain(FinishedMessage);
        archive.Should().NotContain(SilentBody);
        archive.Should().NotContain(RunningTitle);
        Regex.IsMatch(archive, $"href=\"/teskilat-alani/arsiv/{finishedId}\"[^>]*>[\\s\\S]*Ahmetli[\\s\\S]*{FinishedTitle}").Should().BeTrue();
        (await TaskStillExistsAsync(factory.Services, finishedId)).Should().BeTrue();
        (await TaskStillExistsAsync(factory.Services, silentId)).Should().BeTrue();
        (await MessageCountAsync(factory.Services, silentId)).Should().Be(0);
        (await ThreadCountAsync(factory.Services, silentId)).Should().Be(1);

        var saved = Text(await parent.GetStringAsync($"/teskilat-alani/arsiv/{finishedId}"));
        saved.Should().Contain("Ahmetli");
        saved.Should().Contain(FinishedTitle);
        saved.Should().Contain(FinishedMessage);
        saved.Should().Contain("Bu yazışma salt okunur.");
        saved.Should().NotContain("<textarea");
        var silent = Text(await parent.GetStringAsync($"/teskilat-alani/arsiv/{silentId}"));
        silent.Should().Contain("Akhisar");
        silent.Should().Contain(SilentTitle);
        silent.Should().Contain("Bu görevde ileti yok.");
        silent.Should().NotContain(SilentBody);
        silent.Should().NotContain("<textarea");

        var late = await parent.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{finishedId}",
            Fields(district, ("body", LateMessage)));
        late.StatusCode.Should().Be(HttpStatusCode.OK);
        Text(await late.Content.ReadAsStringAsync()).Should().Contain("Arşivlenen yazışmaya yazılamaz.");
        (await MessageCountAsync(factory.Services, finishedId)).Should().Be(1);

        var child = CreateClient(factory);
        await SignInAsync(child, "Ahmetli", AhmetliPassword);
        var blockedList = await child.GetAsync("/teskilat-alani/arsiv");
        blockedList.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(blockedList).Should().Be("/teskilat-alani");
        var blocked = await child.GetAsync($"/teskilat-alani/arsiv/{silentId}");
        blocked.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(blocked).Should().Be("/teskilat-alani");
        Text(await child.GetStringAsync("/teskilat-alani")).Should().NotContain(SilentTitle);
        Text(await child.GetStringAsync("/teskilat-alani")).Should().NotContain(FinishedMessage);

        var restored = await parent.PostAsync(
            $"/teskilat-alani/gorevler/{finishedId}/ilerleme",
            Fields(await parent.GetStringAsync("/teskilat-alani/gorevler"), ("progress", "Verildi")));
        restored.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var back = Between(
            Text(await parent.GetStringAsync("/teskilat-alani/merkez")),
            "teskilat-board__nodes",
            "teskilat-board__catalog");
        back.Should().Contain(FinishedTitle);
        back.Should().Contain("teskilat-board__cable--verildi");
        Text(await parent.GetStringAsync("/teskilat-alani/arsiv")).Should().NotContain(FinishedTitle);
        Text(await parent.GetStringAsync($"/teskilat-alani/ilce/ahmetli?gorev={finishedId}")).Should().Contain(FinishedMessage);
        Text(await parent.GetStringAsync("/teskilat-alani/arsiv")).Should().Contain(SilentTitle);
    }

    private static async Task<int> AssignAsync(HttpClient client, int assigneeId, string title, string body)
    {
        var page = await client.GetStringAsync("/teskilat-alani/gorevler");
        var assigned = await client.PostAsync(
            "/teskilat-alani/gorevler",
            Fields(page, ("assigneeId", assigneeId.ToString()), ("title", title), ("body", body), ("due", "2099-12-31")));
        assigned.StatusCode.Should().Be(HttpStatusCode.Redirect);
        return int.Parse(Regex.Match(Location(assigned), @"/gorevler/(\d+)").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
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
        var ahmetli = await db.TeskilatAccounts.SingleAsync(item => item.Name == "Ahmetli");
        ahmetli.IsActive = true;
        ahmetli.PasswordHash = hasher.HashPassword(ahmetli, AhmetliPassword);
        await db.SaveChangesAsync();
        var akhisarId = await db.TeskilatAccounts.Where(account => account.Name == "Akhisar").Select(account => account.Id).SingleAsync();
        return (ahmetli.Id, akhisarId);
    }

    private static async Task<int> SeedFinishedWithoutMessagesAsync(IServiceProvider services, int assigneeId)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var task = new TeskilatTask
        {
            AssigneeAccountId = assigneeId,
            Title = SilentTitle,
            Body = SilentBody,
            Progress = TeskilatTaskProgress.Bitti,
        };
        db.TeskilatTasks.Add(task);
        await db.SaveChangesAsync();
        return task.Id;
    }

    private static async Task<bool> TaskStillExistsAsync(IServiceProvider services, int taskId)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.TeskilatTasks.AnyAsync(task => task.Id == taskId && !task.IsDeleted);
    }

    private static async Task<int> ThreadCountAsync(IServiceProvider services, int taskId)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.TeskilatThreads.CountAsync(thread => thread.TaskId == taskId);
    }

    private static async Task<int> MessageCountAsync(IServiceProvider services, int taskId)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var threadIds = db.TeskilatThreads.Where(thread => thread.TaskId == taskId).Select(thread => thread.Id);
        return await db.TeskilatMessages.CountAsync(message => threadIds.Contains(message.ThreadId));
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
