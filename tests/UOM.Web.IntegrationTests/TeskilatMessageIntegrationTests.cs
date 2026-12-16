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

public class TeskilatMessageIntegrationTests
{
    private const string ParentPassword = "TeskilatParent!2026";
    private const string AhmetliPassword = "AhmetliGiris!2026";
    private const string AkhisarPassword = "AkhisarGiris!2026";
    private const string AlasehirPassword = "AlasehirGiris!2026";
    private const string FromAhmetli = "Ahmetliden selam";
    private const string FromAkhisar = "Akhisardan cevap";
    private const string BlockedPair = "Kapali cift denemesi";
    private const string BlockedSwitch = "Anahtar sonrasi deneme";
    private const string FromParent = "Merkezden yazi";

    [Fact]
    public async Task Children_exchange_a_thread_the_third_cannot_see_and_blocks_stop_the_send()
    {
        using var factory = CreateFactory();
        var (ahmetliId, akhisarId) = await SeedAsync(factory.Services);

        var ahmetli = CreateClient(factory);
        var ahmetliHome = await SignInAsync(ahmetli, "Ahmetli", AhmetliPassword);
        ahmetliHome.Should().NotContain("href=\"/teskilat-alani/yazismalar\"");
        ahmetliHome.Should().NotContain("İzinler");

        var akhisar = CreateClient(factory);
        await SignInAsync(akhisar, "Akhisar", AkhisarPassword);
        var alasehir = CreateClient(factory);
        await SignInAsync(alasehir, "Alaşehir", AlasehirPassword);
        var parent = CreateClient(factory);
        await SignInAsync(parent, TeskilatAccounts.ParentName, ParentPassword);

        var compose = await ahmetli.GetStringAsync("/teskilat-alani/yazismalar");
        Text(compose).Should().Contain("Akhisar");
        var sent = await ahmetli.PostAsync("/teskilat-alani/yazismalar", Fields(compose, ("recipientId", akhisarId.ToString()), ("body", FromAhmetli)));
        sent.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var threadId = ThreadId(sent);
        Text(await ahmetli.GetStringAsync($"/teskilat-alani/yazismalar/{threadId}")).Should().Contain(FromAhmetli);

        var replyPage = await akhisar.GetStringAsync($"/teskilat-alani/yazismalar/{threadId}");
        Text(replyPage).Should().Contain(FromAhmetli);
        var replied = await akhisar.PostAsync($"/teskilat-alani/yazismalar/{threadId}", Fields(replyPage, ("body", FromAkhisar)));
        replied.StatusCode.Should().Be(HttpStatusCode.Redirect);
        ThreadId(replied).Should().Be(threadId);
        var exchanged = Text(await akhisar.GetStringAsync($"/teskilat-alani/yazismalar/{threadId}"));
        exchanged.Should().Contain(FromAhmetli);
        exchanged.Should().Contain(FromAkhisar);

        var hiddenList = Text(await alasehir.GetStringAsync("/teskilat-alani/yazismalar"));
        hiddenList.Should().NotContain(FromAhmetli);
        hiddenList.Should().NotContain(FromAkhisar);
        var hiddenThread = await alasehir.GetAsync($"/teskilat-alani/yazismalar/{threadId}");
        hiddenThread.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(hiddenThread).Should().Be("/teskilat-alani/yazismalar");
        Text(await hiddenThread.Content.ReadAsStringAsync()).Should().NotContain(FromAhmetli);
        var sneak = await alasehir.PostAsync($"/teskilat-alani/yazismalar/{threadId}", Fields(hiddenList, ("body", "Gizlice")));
        sneak.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(sneak).Should().Be("/teskilat-alani/yazismalar");

        var parentView = Text(await parent.GetStringAsync($"/teskilat-alani/yazismalar/{threadId}"));
        parentView.Should().Contain(FromAhmetli);
        parentView.Should().Contain(FromAkhisar);

        await ClosePairAsync(factory.Services, ahmetliId, akhisarId);
        var blockedCompose = await ahmetli.GetStringAsync("/teskilat-alani/yazismalar");
        var blocked = await ahmetli.PostAsync("/teskilat-alani/yazismalar", Fields(blockedCompose, ("recipientId", akhisarId.ToString()), ("body", BlockedPair)));
        blocked.StatusCode.Should().Be(HttpStatusCode.OK);
        Text(await blocked.Content.ReadAsStringAsync()).Should().Contain("Bu teşkilata yazılamaz.");
        (await BodyExistsAsync(factory.Services, BlockedPair)).Should().BeFalse();

        await SetSwitchAsync(factory.Services, false);
        var switchedCompose = await akhisar.GetStringAsync("/teskilat-alani/yazismalar");
        var switched = await akhisar.PostAsync("/teskilat-alani/yazismalar", Fields(switchedCompose, ("recipientId", ahmetliId.ToString()), ("body", BlockedSwitch)));
        switched.StatusCode.Should().Be(HttpStatusCode.OK);
        Text(await switched.Content.ReadAsStringAsync()).Should().Contain("Bu teşkilata yazılamaz.");
        (await BodyExistsAsync(factory.Services, BlockedSwitch)).Should().BeFalse();

        var parentCompose = await parent.GetStringAsync("/teskilat-alani/yazismalar");
        var parentSent = await parent.PostAsync("/teskilat-alani/yazismalar", Fields(parentCompose, ("recipientId", ahmetliId.ToString()), ("body", FromParent)));
        parentSent.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var parentThread = ThreadId(parentSent);
        Text(await parent.GetStringAsync($"/teskilat-alani/yazismalar/{parentThread}")).Should().Contain(FromParent);
        Text(await ahmetli.GetStringAsync($"/teskilat-alani/yazismalar/{parentThread}")).Should().Contain(FromParent);
        Text(await alasehir.GetStringAsync("/teskilat-alani/yazismalar")).Should().NotContain(FromParent);
        var outsider = await alasehir.GetAsync($"/teskilat-alani/yazismalar/{parentThread}");
        outsider.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(outsider).Should().Be("/teskilat-alani/yazismalar");
    }

    private static async Task<(int AhmetliId, int AkhisarId)> SeedAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        db.Districts.Add(new District { Name = "Ahmetli", Slug = "ahmetli", IsActive = false });
        db.Districts.Add(new District { Name = "Akhisar", Slug = "akhisar", IsActive = false });
        db.Districts.Add(new District { Name = "Alaşehir", Slug = "alasehir", IsActive = false });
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
        await OpenAsync(db, hasher, "Alaşehir", AlasehirPassword);
        var ahmetliId = await db.TeskilatAccounts.Where(account => account.Name == "Ahmetli").Select(account => account.Id).SingleAsync();
        var akhisarId = await db.TeskilatAccounts.Where(account => account.Name == "Akhisar").Select(account => account.Id).SingleAsync();
        return (ahmetliId, akhisarId);
    }

    private static async Task OpenAsync(AppDbContext db, IPasswordHasher<TeskilatAccount> hasher, string name, string password)
    {
        var account = await db.TeskilatAccounts.SingleAsync(item => item.Name == name);
        account.IsActive = true;
        account.PasswordHash = hasher.HashPassword(account, password);
        await db.SaveChangesAsync();
    }

    private static async Task ClosePairAsync(IServiceProvider services, int fromId, int toId)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var pairId = await db.TeskilatSendPermissions
            .Where(pair => pair.FromAccountId == fromId && pair.ToAccountId == toId)
            .Select(pair => pair.Id)
            .SingleAsync();
        (await scope.ServiceProvider.GetRequiredService<TeskilatPermissionService>().SetPairAsync(pairId, false)).Should().BeTrue();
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

    private static int ThreadId(HttpResponseMessage response)
    {
        var id = Regex.Match(Location(response), @"/yazismalar/(\d+)").Groups[1].Value;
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
