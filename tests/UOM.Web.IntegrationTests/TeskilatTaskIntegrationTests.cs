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

public class TeskilatTaskIntegrationTests
{
    private const string ParentPassword = "TeskilatParent!2026";
    private const string AhmetliPassword = "AhmetliGiris!2026";
    private const string AkhisarPassword = "AkhisarGiris!2026";
    private const string TaskTitle = "Pano kontrolu";
    private const string TaskBody = "Ahmetli panosunu kontrol etsin";
    private const string SneakTitle = "Baskasina gorev";

    [Fact]
    public async Task Assigned_child_and_parent_see_the_task_and_another_child_does_not()
    {
        using var factory = CreateFactory();
        var ahmetliId = await SeedAsync(factory.Services);

        var parent = CreateClient(factory);
        var parentHome = await SignInAsync(parent, TeskilatAccounts.ParentName, ParentPassword);
        parentHome.Should().Contain("href=\"/teskilat-alani/gorevler\"");
        var form = await parent.GetStringAsync("/teskilat-alani/gorevler");
        Text(form).Should().Contain("Görevi ver");
        var assigned = await parent.PostAsync(
            "/teskilat-alani/gorevler",
            Fields(form, ("assigneeId", ahmetliId.ToString()), ("title", TaskTitle), ("body", TaskBody)));
        assigned.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var taskId = TaskId(assigned);

        var parentView = Text(await parent.GetStringAsync($"/teskilat-alani/gorevler/{taskId}"));
        parentView.Should().Contain(TaskTitle);
        parentView.Should().Contain(TaskBody);
        parentView.Should().Contain("Verildi");
        var list = await parent.GetStringAsync("/teskilat-alani/gorevler");
        var decoded = Text(list);
        decoded.Should().Contain(TaskTitle);
        decoded.Should().Contain("Sürüyor");
        decoded.Should().Contain("Bitti");
        var saved = await parent.PostAsync(
            $"/teskilat-alani/gorevler/{taskId}/ilerleme",
            Fields(list, ("progress", "Sürüyor")));
        saved.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(saved).Should().Be("/teskilat-alani/gorevler");
        Text(await parent.GetStringAsync($"/teskilat-alani/gorevler/{taskId}")).Should().Contain("Sürüyor");

        var ahmetli = CreateClient(factory);
        var ahmetliHome = await SignInAsync(ahmetli, "Ahmetli", AhmetliPassword);
        ahmetliHome.Should().Contain("href=\"/teskilat-alani/gorevler\"");
        ahmetliHome.Should().NotContain("İzinler");
        var ownList = Text(await ahmetli.GetStringAsync("/teskilat-alani/gorevler"));
        ownList.Should().Contain(TaskTitle);
        ownList.Should().Contain("Sürüyor");
        ownList.Should().NotContain("Görevi ver");
        ownList.Should().NotContain("name=\"progress\"");
        var childChange = await ahmetli.PostAsync(
            $"/teskilat-alani/gorevler/{taskId}/ilerleme",
            Fields(ahmetliHome, ("progress", "Bitti")));
        childChange.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(childChange).Should().Be("/teskilat-alani/gorevler");
        var unchanged = Text(await parent.GetStringAsync($"/teskilat-alani/gorevler/{taskId}"));
        unchanged.Should().Contain("Sürüyor");
        unchanged.Should().NotContain("Bitti");
        var ownTask = Text(await ahmetli.GetStringAsync($"/teskilat-alani/gorevler/{taskId}"));
        ownTask.Should().Contain(TaskTitle);
        ownTask.Should().Contain(TaskBody);

        var akhisar = CreateClient(factory);
        var akhisarHome = await SignInAsync(akhisar, "Akhisar", AkhisarPassword);
        var otherList = Text(await akhisar.GetStringAsync("/teskilat-alani/gorevler"));
        otherList.Should().NotContain(TaskTitle);
        otherList.Should().NotContain(TaskBody);
        otherList.Should().Contain("Görev yok.");
        var hidden = await akhisar.GetAsync($"/teskilat-alani/gorevler/{taskId}");
        hidden.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(hidden).Should().Be("/teskilat-alani/gorevler");
        Text(await hidden.Content.ReadAsStringAsync()).Should().NotContain(TaskBody);

        var sneak = await akhisar.PostAsync(
            "/teskilat-alani/gorevler",
            Fields(akhisarHome, ("assigneeId", ahmetliId.ToString()), ("title", SneakTitle), ("body", "Gizli metin")));
        sneak.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(sneak).Should().Be("/teskilat-alani/gorevler");
        (await TitleExistsAsync(factory.Services, SneakTitle)).Should().BeFalse();
        (await TitleExistsAsync(factory.Services, TaskTitle)).Should().BeTrue();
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
        await OpenAsync(db, hasher, "Ahmetli", AhmetliPassword);
        await OpenAsync(db, hasher, "Akhisar", AkhisarPassword);
        return await db.TeskilatAccounts.Where(account => account.Name == "Ahmetli").Select(account => account.Id).SingleAsync();
    }

    private static async Task OpenAsync(AppDbContext db, IPasswordHasher<TeskilatAccount> hasher, string name, string password)
    {
        var account = await db.TeskilatAccounts.SingleAsync(item => item.Name == name);
        account.IsActive = true;
        account.PasswordHash = hasher.HashPassword(account, password);
        await db.SaveChangesAsync();
    }

    private static async Task<bool> TitleExistsAsync(IServiceProvider services, string title)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.TeskilatTasks.AnyAsync(task => task.Title == title);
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

    private static int TaskId(HttpResponseMessage response)
    {
        var id = Regex.Match(Location(response), @"/gorevler/(\d+)").Groups[1].Value;
        id.Should().NotBeNullOrEmpty();
        return int.Parse(id, System.Globalization.CultureInfo.InvariantCulture);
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
