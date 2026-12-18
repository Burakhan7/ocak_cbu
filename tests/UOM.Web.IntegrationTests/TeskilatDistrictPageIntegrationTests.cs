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

public class TeskilatDistrictPageIntegrationTests
{
    private const string ParentPassword = "TeskilatParent!2026";
    private const string AhmetliPassword = "AhmetliSayfa!2026";
    private const string FirstTitle = "Ilk gorev";
    private const string SecondTitle = "Ikinci gorev";
    private const string FirstBody = "Ilk gorevin metni sohbette durmaz";
    private const string SecondBody = "Ikinci gorevin metni de kartta durmaz";
    private const string FirstMessage = "Ilk goreve yazilan ileti";
    private const string SecondMessage = "Ikinci goreve yazilan ileti";
    private const string AfterFinish = "Biten goreve yazilan ileti";
    private const string WhileClosed = "Anahtar kapaliyken merkez iletisi";

    [Fact]
    public async Task District_page_keeps_each_task_thread_and_a_child_cannot_open_it()
    {
        using var factory = CreateFactory();
        var ahmetliId = await SeedAsync(factory.Services);
        var parent = CreateClient(factory);
        await SignInAsync(parent, TeskilatAccounts.ParentName, ParentPassword);

        var firstId = await AssignAsync(parent, ahmetliId, FirstTitle, FirstBody);
        var secondId = await AssignAsync(parent, ahmetliId, SecondTitle, SecondBody);

        var child = CreateClient(factory);
        await SignInAsync(child, "Ahmetli", AhmetliPassword);
        var blocked = await child.GetAsync("/teskilat-alani/ilce/ahmetli");
        blocked.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(blocked).Should().Be("/teskilat-alani");
        var blockedSend = await child.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{firstId}",
            Fields(await child.GetStringAsync("/teskilat-alani"), ("body", "Cocuk yazamaz")));
        Location(blockedSend).Should().Be("/teskilat-alani");
        (await BodyExistsAsync(factory.Services, "Cocuk yazamaz")).Should().BeFalse();

        var missing = await parent.GetAsync("/teskilat-alani/ilce/yok");
        missing.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(missing).Should().Be("/teskilat-alani/merkez");

        var emptyDistrict = Text(await parent.GetStringAsync("/teskilat-alani/ilce/sehzadeler"));
        emptyDistrict.Should().Contain(">Şehzadeler<");
        emptyDistrict.Should().Contain("Görev yok.");
        emptyDistrict.Should().NotContain("<textarea");

        var opened = Text(await parent.GetStringAsync("/teskilat-alani/ilce/ahmetli"));
        var card = Between(opened, "teskilat-district__card", "teskilat-district__chat");
        card.Should().Contain(FirstTitle);
        card.Should().Contain(SecondTitle);
        card.Should().Contain("Verildi");
        card.Should().NotContain(FirstBody);
        card.Should().NotContain(SecondBody);
        Regex.IsMatch(opened, $"aria-current=\"true\"[^>]*>\\s*<span>{SecondTitle}</span>").Should().BeTrue();
        opened.Should().NotContain("Sohbet bir göreve aittir.");

        var sent = await parent.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{firstId}",
            Fields(await parent.GetStringAsync($"/teskilat-alani/ilce/ahmetli?gorev={firstId}"), ("body", FirstMessage)));
        sent.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(sent).Should().Be($"/teskilat-alani/ilce/ahmetli?gorev={firstId}");

        var firstPage = Text(await parent.GetStringAsync($"/teskilat-alani/ilce/ahmetli?gorev={firstId}"));
        Between(firstPage, "teskilat-district__card", "teskilat-district__chat").Should().NotContain(FirstMessage);
        Section(firstPage, "teskilat-district__chat").Should().Contain(FirstMessage);
        firstPage.Should().NotContain(SecondMessage);

        var other = Text(await parent.GetStringAsync($"/teskilat-alani/ilce/ahmetli?gorev={secondId}"));
        Section(other, "teskilat-district__chat").Should().NotContain(FirstMessage);
        var secondSent = await parent.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{secondId}",
            Fields(await parent.GetStringAsync($"/teskilat-alani/ilce/ahmetli?gorev={secondId}"), ("body", SecondMessage)));
        Location(secondSent).Should().Be($"/teskilat-alani/ilce/ahmetli?gorev={secondId}");
        var secondPage = Text(await parent.GetStringAsync($"/teskilat-alani/ilce/ahmetli?gorev={secondId}"));
        Section(secondPage, "teskilat-district__chat").Should().Contain(SecondMessage);
        Section(secondPage, "teskilat-district__chat").Should().NotContain(FirstMessage);
        Text(await parent.GetStringAsync("/teskilat-alani/yazismalar")).Should().NotContain(FirstMessage);
        Text(await parent.GetStringAsync("/teskilat-alani/yazismalar")).Should().NotContain(SecondMessage);

        var empty = await parent.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{firstId}",
            Fields(await parent.GetStringAsync($"/teskilat-alani/ilce/ahmetli?gorev={firstId}"), ("body", "  ")));
        empty.StatusCode.Should().Be(HttpStatusCode.OK);
        Text(await empty.Content.ReadAsStringAsync()).Should().Contain("İleti boş olamaz.");

        var taskList = await parent.GetStringAsync("/teskilat-alani/gorevler");
        var finished = await parent.PostAsync(
            $"/teskilat-alani/gorevler/{firstId}/ilerleme",
            Fields(taskList, ("progress", "Bitti")));
        finished.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var finishedPage = Text(await parent.GetStringAsync($"/teskilat-alani/ilce/ahmetli?gorev={firstId}"));
        var finishedCard = Between(finishedPage, "teskilat-district__card", "teskilat-district__chat");
        finishedCard.Should().NotContain(FirstTitle);
        finishedCard.Should().Contain(SecondTitle);
        finishedCard.Should().NotContain("Bitti");
        Section(finishedPage, "teskilat-district__chat").Should().NotContain(FirstMessage);
        var after = await parent.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{firstId}",
            Fields(finishedPage, ("body", AfterFinish)));
        after.StatusCode.Should().Be(HttpStatusCode.OK);
        Text(await after.Content.ReadAsStringAsync()).Should().Contain("Arşivlenen yazışmaya yazılamaz.");
        var archived = Text(await parent.GetStringAsync($"/teskilat-alani/arsiv/{firstId}"));
        archived.Should().Contain("Ahmetli");
        archived.Should().Contain(FirstTitle);
        archived.Should().Contain(FirstMessage);
        archived.Should().NotContain(AfterFinish);
        archived.Should().NotContain("<textarea");

        await SetSwitchAsync(factory.Services, false);
        var closedSwitch = await parent.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{secondId}",
            Fields(await parent.GetStringAsync($"/teskilat-alani/ilce/ahmetli?gorev={secondId}"), ("body", WhileClosed)));
        closedSwitch.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Text(await parent.GetStringAsync($"/teskilat-alani/ilce/ahmetli?gorev={secondId}")).Should().Contain(WhileClosed);
        (await TaskThreadCountAsync(factory.Services)).Should().Be(2);

        var css = await parent.GetStringAsync("/css/site.css");
        var sticky = css.IndexOf(".teskilat-district__card", StringComparison.Ordinal);
        sticky.Should().BeGreaterThanOrEqualTo(0);
        css[sticky..Math.Min(css.Length, sticky + 180)].Should().Contain("position: sticky");
        var hover = css.IndexOf(".teskilat-board__district:hover", StringComparison.Ordinal);
        css[hover..Math.Min(css.Length, hover + 280)].Should().Contain("transform: none");
    }

    private static async Task<int> AssignAsync(HttpClient client, int assigneeId, string title, string body)
    {
        var page = await client.GetStringAsync("/teskilat-alani/gorevler");
        var assigned = await client.PostAsync(
            "/teskilat-alani/gorevler",
            Fields(page, ("assigneeId", assigneeId.ToString()), ("title", title), ("body", body), ("due", "2099-12-31")));
        assigned.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var location = Location(assigned);
        location.Should().StartWith("/teskilat-alani/gorevler/");
        return int.Parse(Regex.Match(location, @"/gorevler/(\d+)").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task<int> SeedAsync(IServiceProvider services)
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
        var account = await db.TeskilatAccounts.SingleAsync(item => item.Name == "Ahmetli");
        account.IsActive = true;
        account.PasswordHash = hasher.HashPassword(account, AhmetliPassword);
        await db.SaveChangesAsync();
        return account.Id;
    }

    private static async Task SetSwitchAsync(IServiceProvider services, bool enabled)
    {
        using var scope = services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<TeskilatPermissionService>().SetChildToChildAsync(enabled);
    }

    private static async Task<bool> BodyExistsAsync(IServiceProvider services, string body)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.TeskilatMessages.AnyAsync(message => message.Body == body);
    }

    private static async Task<int> TaskThreadCountAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.TeskilatThreads.CountAsync(thread => thread.TaskId != null);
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
