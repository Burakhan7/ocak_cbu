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
        home.Should().Contain("href=\"/teskilat-alani/hesaplar\">Hesaplar ve izinler");
        home.Should().NotContain("href=\"/teskilat-alani/izinler\"");
        home.Should().NotContain("href=\"/teskilat-alani/yazismalar\"");
        home.Should().Contain("href=\"/teskilat-alani/gorevler\">Toplu görev");
        home.IndexOf(">Arşiv<").Should().BeGreaterThan(home.IndexOf(">Toplu görev<"));
        home.IndexOf(">Hesaplar ve izinler<").Should().BeGreaterThan(home.IndexOf(">Arşiv<"));
        home.IndexOf("Çıkış yap").Should().BeGreaterThan(home.IndexOf(">Hesaplar ve izinler<"));

        (await parent.GetAsync("/teskilat-alani/hesaplar")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await parent.GetAsync("/teskilat-alani/izinler")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await parent.GetAsync("/teskilat-alani/yazismalar")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await parent.GetAsync("/teskilat-alani/gorevler")).StatusCode.Should().Be(HttpStatusCode.OK);

        var board = Text(await parent.GetStringAsync("/teskilat-alani/merkez"));
        board.Should().Contain("tokens.css");
        board.Should().Contain("site.css");
        board.Should().Contain("bootstrap.min.css");
        board.Should().NotContain("logo-placeholder");
        board.Should().Contain("Görev ekle");
        board.Should().Contain("Düzenle");
        board.Should().Contain(">Sil<");
        board.Should().NotContain("Başkan");
        board.Should().NotContain("Adres");
        board.Should().NotContain("Telefon");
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
        catalog.Should().NotContain("teskilat-board__district-link");
        Regex.Matches(catalog, "class=\"teskilat-board__district\"").Count
            .Should().Be(ManisaDistrictCatalog.All.Length);
        foreach (var (name, slug) in ManisaDistrictCatalog.All)
        {
            Regex.Matches(catalog, ">" + Regex.Escape(name) + "<").Count.Should().Be(1);
            var card = Card(catalog, $"id=\"ilce-{slug}\"");
            card.Should().Contain(">" + TeskilatMonogram.From(name) + "<");
            card.Should().NotContain("<img");
        }

        var ahmetliCard = Card(catalog, "id=\"ilce-ahmetli\"");
        ahmetliCard.Should().Contain("href=\"/teskilat-alani/ilce/ahmetli/gorev\"");
        ahmetliCard.Should().Contain("href=\"/teskilat-alani/ilce/ahmetli/duzenle\"");
        ahmetliCard.Should().Contain("Görev ekle");
        ahmetliCard.Should().Contain("Düzenle");
        ahmetliCard.Should().NotContain(">Sil<");
        ahmetliCard.Should().NotContain("confirm('Bu teşkilat hesabı kapatılsın mı?')");
        ahmetliCard.Should().NotContain("name=\"title\"");
        ahmetliCard.Should().NotContain("name=\"password\"");
        ahmetliCard.Should().NotContain($"/merkez/hesaplar/{ahmetliId}/kapat");
        Card(catalog, "id=\"ilce-yunusemre\"").Should().NotContain(">Sil<");
        Card(catalog, "id=\"ilce-yunusemre\"").Should().NotContain("Görev ekle");
        Card(catalog, "id=\"ilce-sehzadeler\"").Should().NotContain("Görev ekle");

        var css = await parent.GetStringAsync("/css/site.css");
        var hover = css.IndexOf(".teskilat-board__district:hover", StringComparison.Ordinal);
        hover.Should().BeGreaterThanOrEqualTo(0);
        css[hover..Math.Min(css.Length, hover + 280)].Should().Contain("transform: none");
        css.IndexOf(".teskilat-board__district:hover:has(.teskilat-board__menu)", StringComparison.Ordinal)
            .Should().BeGreaterThan(hover);
        css.Should().Contain(".teskilat-board__option:hover");
        css.Should().NotContain("::details-content");
        Regex.IsMatch(css, @"(?<!-)filter:\s*blur").Should().BeFalse();
        var menuAt = css.IndexOf(".teskilat-board__menu {", StringComparison.Ordinal);
        menuAt.Should().BeGreaterThanOrEqualTo(0);
        css[menuAt..css.IndexOf('}', menuAt)].Should().Contain("backdrop-filter: blur(8px)");
        var publicHeader = css.IndexOf("body.public-site .site-header", StringComparison.Ordinal);
        var headerRule = css[publicHeader..css.IndexOf('}', publicHeader)];
        headerRule.Should().Contain("backdrop-filter: none");
        headerRule.Should().NotContain("blur(");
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
        withOne.Should().NotContain("teskilat-board__cable--bitti");
        var nodes = Between(withOne, "teskilat-board__nodes", "teskilat-board__catalog");
        nodes.Should().Contain("href=\"/teskilat-alani/ilce/ahmetli\"");
        nodes.Should().Contain("teskilat-board__node-card--verildi");
        nodes.Should().NotContain("/gorev");
        nodes.Should().NotContain("/duzenle");
        nodes.Should().Contain("id=\"bagli-ahmetli\"");
        nodes.Should().Contain(">AH<");
        nodes.Should().Contain(">Ahmetli<");
        nodes.Should().NotContain(">Akhisar<");
        nodes.Should().NotContain("Görev ekle");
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
        var catalogAfter = Section(Text(await parent.GetStringAsync("/teskilat-alani/merkez")), "teskilat-board__catalog");
        var ahmetliAfter = Card(catalogAfter, "id=\"ilce-ahmetli\"");
        ahmetliAfter.Should().Contain("href=\"/teskilat-alani/ilce/ahmetli/gorev\"");
        ahmetliAfter.Should().Contain("href=\"/teskilat-alani/ilce/ahmetli/duzenle\"");
        ahmetliAfter.Should().NotContain("<form");
        both.Should().Contain("href=\"/teskilat-alani/ilce/ahmetli\"");
        both.Should().Contain("href=\"/teskilat-alani/ilce/akhisar\"");
        both.Should().NotContain("/gorev");
        both.Should().NotContain("/duzenle");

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
        finishedNodes.Should().NotContain(TaskTitle);
        finishedNodes.Should().Contain(SecondTitle);
        finishedNodes.Should().Contain(AkhisarTitle);
        Regex.Matches(finishedNodes, "teskilat-board__cable--").Count.Should().Be(2);

        var child = CreateClient(factory);
        var childHome = await SignInAsync(child, "Ahmetli", ChildPassword);
        childHome.Should().NotContain("href=\"/teskilat-alani/merkez\"");
        childHome.Should().NotContain("href=\"/teskilat-alani/hesaplar\"");
        childHome.Should().NotContain("href=\"/teskilat-alani/izinler\"");
        childHome.Should().NotContain("href=\"/teskilat-alani/yazismalar\"");
        childHome.Should().Contain("href=\"/teskilat-alani/gorevler\">Toplu görev");
        childHome.Should().NotContain(">Arşiv<");
        childHome.Should().NotContain("Görev ekle");
        childHome.Should().NotContain(">Düzenle<");
        childHome.Should().NotContain(">Sil<");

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
        Between(
            Text(await parent.GetStringAsync("/teskilat-alani/merkez")),
            "teskilat-board__nodes",
            "teskilat-board__catalog").Should().NotContain(TaskTitle);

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

    [Fact]
    public async Task District_card_menu_adds_a_cable_edits_the_password_and_closes_the_account()
    {
        const string menuPassword = "AhmetliMenu!2026";
        const string nextPassword = "AhmetliYeni!2026";
        const string menuTitle = "Menu gorevi";
        const string menuBody = "Menuden verilen gorev";

        using var factory = CreateFactory();
        var (ahmetliId, _) = await SeedAsync(factory.Services);
        var parent = CreateClient(factory);
        await SignInAsync(parent, TeskilatAccounts.ParentName, ParentPassword);

        var board = Text(await parent.GetStringAsync("/teskilat-alani/merkez"));
        var ahmetliMenu = Card(Section(board, "teskilat-board__catalog"), "id=\"ilce-ahmetli\"");
        ahmetliMenu.Should().Contain("href=\"/teskilat-alani/ilce/ahmetli/gorev\"");
        ahmetliMenu.Should().Contain("href=\"/teskilat-alani/ilce/ahmetli/duzenle\"");
        ahmetliMenu.Should().NotContain("confirm('Bu teşkilat hesabı kapatılsın mı?')");
        (await parent.GetAsync("/teskilat-alani/ilce/yunusemre/gorev")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await parent.GetAsync("/teskilat-alani/ilce/yunusemre/duzenle")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var editPage = Text(await parent.GetStringAsync("/teskilat-alani/ilce/ahmetli/duzenle"));
        editPage.Should().Contain("name=\"password\"");
        editPage.Should().Contain("Şifre kapalı hesabı da açar.");
        editPage.Should().Contain(">Ahmetli<");
        editPage.Should().NotContain("Başkan");
        editPage.Should().NotContain("Adres");
        editPage.Should().NotContain("Telefon");
        editPage.Should().NotContain("name=\"title\"");
        var tooShort = await parent.PostAsync(
            "/teskilat-alani/ilce/ahmetli/duzenle",
            Fields(editPage, ("password", "kisa")));
        tooShort.StatusCode.Should().Be(HttpStatusCode.OK);
        Text(await tooShort.Content.ReadAsStringAsync()).Should().Contain("Şifre en az 8 karakter olmalıdır.");
        (await ActiveAsync(factory.Services, ahmetliId)).Should().BeFalse();

        var openPage = await parent.GetStringAsync("/teskilat-alani/ilce/ahmetli/duzenle");
        var opened = await parent.PostAsync(
            "/teskilat-alani/ilce/ahmetli/duzenle",
            Fields(openPage, ("password", menuPassword)));
        opened.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(opened).Should().Be("/teskilat-alani/merkez");
        (await ActiveAsync(factory.Services, ahmetliId)).Should().BeTrue();

        await AssignAsync(parent, ahmetliId, TaskTitle, TaskBody);
        var taskPage = Text(await parent.GetStringAsync("/teskilat-alani/ilce/ahmetli/gorev"));
        taskPage.Should().Contain("name=\"title\"");
        taskPage.Should().Contain("name=\"body\"");
        taskPage.Should().Contain(">Ahmetli<");
        taskPage.Should().NotContain("Başkan");
        taskPage.Should().NotContain("Adres");
        taskPage.Should().NotContain("Telefon");
        taskPage.Should().NotContain("name=\"password\"");
        var emptyTitle = await parent.PostAsync(
            "/teskilat-alani/ilce/ahmetli/gorev",
            Fields(taskPage, ("title", ""), ("body", menuBody)));
        emptyTitle.StatusCode.Should().Be(HttpStatusCode.OK);
        Text(await emptyTitle.Content.ReadAsStringAsync()).Should().Contain("Başlık zorunludur.");
        (await TitleExistsAsync(factory.Services, menuTitle)).Should().BeFalse();

        var assignPage = await parent.GetStringAsync("/teskilat-alani/ilce/ahmetli/gorev");
        var added = await parent.PostAsync(
            "/teskilat-alani/ilce/ahmetli/gorev",
            Fields(assignPage, ("title", menuTitle), ("body", menuBody), ("due", "2099-12-31")));
        added.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(added).Should().Be("/teskilat-alani/merkez");
        var nodes = Between(
            Text(await parent.GetStringAsync("/teskilat-alani/merkez")),
            "teskilat-board__nodes",
            "teskilat-board__catalog");
        nodes.Should().Contain(TaskTitle);
        nodes.Should().Contain(menuTitle);
        Cable(nodes, menuTitle).Should().Contain("teskilat-board__cable--verildi");
        Regex.Matches(nodes, "teskilat-board__cable--").Count.Should().Be(2);
        Regex.Matches(nodes, "class=\"teskilat-board__node\"").Count.Should().Be(1);
        Text(await parent.GetStringAsync("/teskilat-alani/gorevler")).Should().Contain("Görevi ver");

        var child = CreateClient(factory);
        var childHome = await SignInAsync(child, "Ahmetli", menuPassword);
        var blockedTaskPage = await child.GetAsync("/teskilat-alani/ilce/ahmetli/gorev");
        blockedTaskPage.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(blockedTaskPage).Should().Be("/teskilat-alani");
        var blockedEditPage = await child.GetAsync("/teskilat-alani/ilce/ahmetli/duzenle");
        blockedEditPage.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(blockedEditPage).Should().Be("/teskilat-alani");
        var blockedPassword = await child.PostAsync(
            "/teskilat-alani/ilce/ahmetli/duzenle",
            Fields(childHome, ("password", "Baskasifre!2026")));
        blockedPassword.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(blockedPassword).Should().Be("/teskilat-alani");
        var blockedTask = await child.PostAsync(
            "/teskilat-alani/ilce/ahmetli/gorev",
            Fields(childHome, ("title", "Gizli gorev"), ("body", "Gizli metin")));
        Location(blockedTask).Should().Be("/teskilat-alani");
        (await TitleExistsAsync(factory.Services, "Gizli gorev")).Should().BeFalse();
        var blockedClose = await child.PostAsync(
            $"/teskilat-alani/merkez/hesaplar/{ahmetliId}/kapat",
            Fields(childHome));
        Location(blockedClose).Should().Be("/teskilat-alani");
        (await ActiveAsync(factory.Services, ahmetliId)).Should().BeTrue();

        var changePage = await parent.GetStringAsync("/teskilat-alani/ilce/ahmetli/duzenle");
        var changed = await parent.PostAsync(
            "/teskilat-alani/ilce/ahmetli/duzenle",
            Fields(changePage, ("password", nextPassword)));
        changed.StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await ActiveAsync(factory.Services, ahmetliId)).Should().BeTrue();
        var oldPassword = CreateClient(factory);
        var rejectedOld = await oldPassword.PostAsync(
            "/teskilat-alani/giris",
            Fields(await oldPassword.GetStringAsync("/teskilat-alani/giris"), ("Name", "Ahmetli"), ("Password", menuPassword)));
        rejectedOld.StatusCode.Should().Be(HttpStatusCode.OK);
        Text(await rejectedOld.Content.ReadAsStringAsync()).Should().Contain("Geçersiz giriş denemesi.");
        await SignInAsync(CreateClient(factory), "Ahmetli", nextPassword);

        (await DistrictCountAsync(factory.Services, "ahmetli")).Should().Be(1);
        var closePage = await parent.GetStringAsync("/teskilat-alani/merkez");
        var closed = await parent.PostAsync(
            $"/teskilat-alani/merkez/hesaplar/{ahmetliId}/kapat",
            Fields(closePage));
        closed.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(closed).Should().Be("/teskilat-alani/merkez");
        (await ActiveAsync(factory.Services, ahmetliId)).Should().BeFalse();
        (await DistrictCountAsync(factory.Services, "ahmetli")).Should().Be(1);
        var afterClose = Text(await parent.GetStringAsync("/teskilat-alani/merkez"));
        Card(Section(afterClose, "teskilat-board__catalog"), "id=\"ilce-ahmetli\"").Should().Contain(">Ahmetli<");
        afterClose.Should().Contain(menuTitle);
        afterClose.Should().Contain(TaskTitle);
        afterClose.Should().NotContain("Başkan");

        var stale = await child.GetAsync("/teskilat-alani");
        stale.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Location(stale).Should().StartWith("/teskilat-alani/giris");
        var rejected = await child.PostAsync(
            "/teskilat-alani/giris",
            Fields(await child.GetStringAsync("/teskilat-alani/giris"), ("Name", "Ahmetli"), ("Password", nextPassword)));
        rejected.StatusCode.Should().Be(HttpStatusCode.OK);
        Text(await rejected.Content.ReadAsStringAsync()).Should().Contain("Geçersiz giriş denemesi.");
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

    private static async Task<bool> ActiveAsync(IServiceProvider services, int id)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.TeskilatAccounts.Where(account => account.Id == id).Select(account => account.IsActive).SingleAsync();
    }

    private static async Task<int> DistrictCountAsync(IServiceProvider services, string slug)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Districts.CountAsync(district => district.Slug == slug);
    }

    private static async Task<bool> TitleExistsAsync(IServiceProvider services, string title)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.TeskilatTasks.AnyAsync(task => task.Title == title);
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
