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
using UOM.Web;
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
        (await parent.GetStringAsync("/teskilat-alani/merkez")).Should().Contain("href=\"/teskilat-alani/gorevler\"");
        var form = await parent.GetStringAsync("/teskilat-alani/gorevler");
        Text(form).Should().Contain("Görevi ver");
        var assigned = await parent.PostAsync(
            "/teskilat-alani/gorevler",
            Fields(form, ("assigneeId", ahmetliId.ToString()), ("title", TaskTitle), ("body", TaskBody), ("due", "2099-12-31")));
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
        ahmetliHome.Should().Contain("href=\"/teskilat-alani\" aria-current=\"page\">Görevlerim");
        Text(ahmetliHome).Should().Contain(TaskTitle);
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

    [Fact]
    public async Task Due_date_is_required_and_a_past_day_marks_the_task_late()
    {
        using var factory = CreateFactory();
        var ahmetliId = await SeedAsync(factory.Services);
        var parent = CreateClient(factory);
        await SignInAsync(parent, TeskilatAccounts.ParentName, ParentPassword);

        var form = await parent.GetStringAsync("/teskilat-alani/gorevler");
        Text(form).Should().Contain("Son tarih");
        Text(form).Should().Contain("name=\"due\"");
        Text(await parent.GetStringAsync("/teskilat-alani/ilce/ahmetli/gorev")).Should().Contain("name=\"due\"");

        var missing = await parent.PostAsync(
            "/teskilat-alani/gorevler",
            Fields(form, ("assigneeId", ahmetliId.ToString()), ("title", "Tarihsiz"), ("body", "Metin")));
        missing.StatusCode.Should().Be(HttpStatusCode.OK);
        Text(await missing.Content.ReadAsStringAsync()).Should().Contain("Son tarih zorunludur.");
        (await TitleExistsAsync(factory.Services, "Tarihsiz")).Should().BeFalse();

        var invalidForm = await parent.GetStringAsync("/teskilat-alani/gorevler");
        var invalid = await parent.PostAsync(
            "/teskilat-alani/gorevler",
            Fields(invalidForm, ("assigneeId", ahmetliId.ToString()), ("title", "Bozuk"), ("body", "Metin"), ("due", "dün")));
        invalid.StatusCode.Should().Be(HttpStatusCode.OK);
        Text(await invalid.Content.ReadAsStringAsync()).Should().Contain("Son tarih geçersiz.");
        (await TitleExistsAsync(factory.Services, "Bozuk")).Should().BeFalse();

        var yesterday = TeskilatDialogTime.Today().AddDays(-1);
        var lateForm = await parent.GetStringAsync("/teskilat-alani/gorevler");
        var late = await parent.PostAsync(
            "/teskilat-alani/gorevler",
            Fields(
                lateForm,
                ("assigneeId", ahmetliId.ToString()),
                ("title", "Geciken"),
                ("body", "Metin"),
                ("due", yesterday.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))));
        late.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var lateDetail = Text(await parent.GetStringAsync($"/teskilat-alani/gorevler/{TaskId(late)}"));
        lateDetail.Should().Contain(TeskilatDialogTime.Day(yesterday));
        lateDetail.Should().Contain("Gecikti");

        var live = DistrictDialog(await parent.GetStringAsync("/teskilat-alani"), "ahmetli")
            .GetProperty("live")
            .EnumerateArray()
            .Single(item => item.GetProperty("title").GetString() == "Geciken");
        live.GetProperty("due").GetString().Should().Be(TeskilatDialogTime.Day(yesterday));
        live.GetProperty("late").GetBoolean().Should().BeTrue();

        var today = TeskilatDialogTime.Today();
        var todayForm = await parent.GetStringAsync("/teskilat-alani/gorevler");
        var onTime = await parent.PostAsync(
            "/teskilat-alani/gorevler",
            Fields(
                todayForm,
                ("assigneeId", ahmetliId.ToString()),
                ("title", "Bugunku"),
                ("body", "Metin"),
                ("due", today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))));
        onTime.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var onTimeDetail = Text(await parent.GetStringAsync($"/teskilat-alani/gorevler/{TaskId(onTime)}"));
        onTimeDetail.Should().Contain(TeskilatDialogTime.Day(today));
        onTimeDetail.Should().NotContain("Gecikti");

        var current = DistrictDialog(await parent.GetStringAsync("/teskilat-alani"), "ahmetli")
            .GetProperty("live")
            .EnumerateArray()
            .Single(item => item.GetProperty("title").GetString() == "Bugunku");
        current.GetProperty("due").GetString().Should().Be(TeskilatDialogTime.Day(today));
        current.GetProperty("late").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task District_reply_is_unread_until_the_parent_opens_the_task()
    {
        using var factory = CreateFactory();
        var ahmetliId = await SeedAsync(factory.Services);
        var parent = CreateClient(factory);
        var parentHome = await SignInAsync(parent, TeskilatAccounts.ParentName, ParentPassword);
        var assigned = await parent.PostAsync(
            "/teskilat-alani/gorevler",
            Fields(
                parentHome,
                ("assigneeId", ahmetliId.ToString()),
                ("title", "Okunmamis"),
                ("body", "Ilce yazsin"),
                ("due", "2099-12-31")));
        assigned.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var taskId = TaskId(assigned);

        var composer = await parent.GetStringAsync("/teskilat-alani");
        var own = await parent.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{taskId}",
            Fields(composer, ("body", "Ustten yazildi")));
        own.StatusCode.Should().Be(HttpStatusCode.Redirect);
        LiveUnread(await parent.GetStringAsync("/teskilat-alani"), "Okunmamis").Should().Be(0);

        var child = CreateClient(factory);
        await SignInAsync(child, "Ahmetli", AhmetliPassword);
        var detail = await child.GetStringAsync($"/teskilat-alani/gorevler/{taskId}");
        Text(detail).Should().Contain("for=\"gorev-ileti\"");
        Text(detail).Should().Contain("Ustten yazildi");
        var beforeReply = await child.GetStringAsync("/teskilat-alani/gorevler");
        beforeReply.Should().Contain("gorev-seal gorev-seal--verildi");
        beforeReply.Should().NotContain("gorev-seal--suruyor");
        var empty = await child.PostAsync(
            $"/teskilat-alani/gorevler/{taskId}/ileti",
            Fields(detail, ("body", "")));
        empty.StatusCode.Should().Be(HttpStatusCode.OK);
        var emptyHtml = await empty.Content.ReadAsStringAsync();
        Text(emptyHtml).Should().Contain("İleti boş olamaz.");

        var reply = await child.PostAsync(
            $"/teskilat-alani/gorevler/{taskId}/ileti",
            Fields(emptyHtml, ("body", "Ilce yaniti")));
        reply.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(reply).Should().Be($"/teskilat-alani/gorevler/{taskId}");
        Text(await child.GetStringAsync($"/teskilat-alani/gorevler/{taskId}")).Should().Contain("Ilce yaniti");
        var afterReply = await child.GetStringAsync("/teskilat-alani/gorevler");
        afterReply.Should().Contain("gorev-seal gorev-seal--suruyor");
        afterReply.Should().NotContain("name=\"progress\"");

        var map = await parent.GetStringAsync("/teskilat-alani");
        LiveUnread(map, "Okunmamis").Should().Be(1);

        var other = CreateClient(factory);
        var otherHome = await SignInAsync(other, "Akhisar", AkhisarPassword);
        var sneak = await other.PostAsync(
            $"/teskilat-alani/gorevler/{taskId}/ileti",
            Fields(otherHome, ("body", "Baskasinin iletisi")));
        sneak.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(sneak).Should().Be("/teskilat-alani/gorevler");
        var beforeSeen = await parent.GetStringAsync("/teskilat-alani");
        LiveUnread(beforeSeen, "Okunmamis").Should().Be(1);

        var seen = await parent.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{taskId}/goruldu",
            Fields(beforeSeen, ("yanit", "json")));
        seen.StatusCode.Should().Be(HttpStatusCode.OK);
        LiveUnread(await parent.GetStringAsync("/teskilat-alani"), "Okunmamis").Should().Be(0);
    }

    [Fact]
    public async Task One_assignment_can_go_to_several_districts()
    {
        using var factory = CreateFactory();
        var ahmetliId = await SeedAsync(factory.Services);
        var akhisarId = await AccountIdAsync(factory.Services, "Akhisar");
        var parent = CreateClient(factory);
        await SignInAsync(parent, TeskilatAccounts.ParentName, ParentPassword);

        var form = await parent.GetStringAsync("/teskilat-alani/gorevler");
        Text(form).Should().Contain("name=\"assigneeId\"");
        Text(form).Should().Contain("type=\"checkbox\"");

        var missing = await parent.PostAsync(
            "/teskilat-alani/gorevler",
            Fields(form, ("title", "Ilcesiz"), ("body", "Metin"), ("due", "2099-12-31")));
        missing.StatusCode.Should().Be(HttpStatusCode.OK);
        var missingHtml = Text(await missing.Content.ReadAsStringAsync());
        missingHtml.Should().Contain("En az bir ilçe seçin.");
        missingHtml.Should().Contain("value=\"Ilcesiz\"");
        (await TitleExistsAsync(factory.Services, "Ilcesiz")).Should().BeFalse();

        var again = await parent.GetStringAsync("/teskilat-alani/gorevler");
        var rejected = await parent.PostAsync(
            "/teskilat-alani/gorevler",
            ManyFields(again, ("assigneeId", ahmetliId.ToString()), ("assigneeId", "999999"), ("title", "Karisik"), ("body", "Metin"), ("due", "2099-12-31")));
        rejected.StatusCode.Should().Be(HttpStatusCode.OK);
        Text(await rejected.Content.ReadAsStringAsync()).Should().Contain("Görev yalnız bir ilçe teşkilatına verilir.");
        (await TitleExistsAsync(factory.Services, "Karisik")).Should().BeFalse();

        var fresh = await parent.GetStringAsync("/teskilat-alani/gorevler");
        var assigned = await parent.PostAsync(
            "/teskilat-alani/gorevler",
            ManyFields(
                fresh,
                ("assigneeId", ahmetliId.ToString()),
                ("assigneeId", akhisarId.ToString()),
                ("title", "Ortak gorev"),
                ("body", "Iki ilce"),
                ("due", "2099-12-31")));
        assigned.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(assigned).Should().Be("/teskilat-alani/gorevler");

        var list = Text(await parent.GetStringAsync("/teskilat-alani/gorevler"));
        Regex.Matches(list, "Ortak gorev").Count.Should().Be(2);
        list.Should().Contain("Ahmetli");
        list.Should().Contain("Akhisar");

        var map = await parent.GetStringAsync("/teskilat-alani");
        LiveTitle(map, "ahmetli").Should().Be("Ortak gorev");
        LiveTitle(map, "akhisar").Should().Be("Ortak gorev");

        var ahmetli = CreateClient(factory);
        await SignInAsync(ahmetli, "Ahmetli", AhmetliPassword);
        var own = Text(await ahmetli.GetStringAsync("/teskilat-alani/gorevler"));
        Regex.Matches(own, "Ortak gorev").Count.Should().Be(1);

        var akhisar = CreateClient(factory);
        await SignInAsync(akhisar, "Akhisar", AkhisarPassword);
        Regex.Matches(Text(await akhisar.GetStringAsync("/teskilat-alani/gorevler")), "Ortak gorev").Count.Should().Be(1);
    }

    private static string LiveTitle(string html, string slug) =>
        DistrictDialog(html, slug)
            .GetProperty("live")
            .EnumerateArray()
            .Single()
            .GetProperty("title")
            .GetString()!;

    private static async Task<int> AccountIdAsync(IServiceProvider services, string name)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.TeskilatAccounts.Where(account => account.Name == name).Select(account => account.Id).SingleAsync();
    }

    private static FormUrlEncodedContent ManyFields(string html, params (string Name, string Value)[] extra)
    {
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        token.Should().NotBeNullOrEmpty();
        var fields = new List<KeyValuePair<string, string>> { new("__RequestVerificationToken", token) };
        foreach (var (name, value) in extra)
        {
            fields.Add(new KeyValuePair<string, string>(name, value));
        }

        return new FormUrlEncodedContent(fields);
    }

    private static int LiveUnread(string html, string title) =>
        DistrictDialog(html, "ahmetli")
            .GetProperty("live")
            .EnumerateArray()
            .Single(item => item.GetProperty("title").GetString() == title)
            .GetProperty("unread")
            .GetInt32();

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

    private static JsonElement DistrictDialog(string html, string slug)
    {
        var at = html.IndexOf("id=\"teskilat-dialog-data\"", StringComparison.Ordinal);
        var start = html.IndexOf('>', at) + 1;
        var end = html.IndexOf("</script>", start, StringComparison.Ordinal);
        using var document = JsonDocument.Parse(System.Net.WebUtility.HtmlDecode(html[start..end]));
        foreach (var item in document.RootElement.EnumerateArray())
        {
            if (item.GetProperty("slug").GetString() == slug)
            {
                return item.Clone();
            }
        }

        throw new InvalidOperationException(slug);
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
