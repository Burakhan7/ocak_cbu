using System.Net;
using System.Net.Http.Headers;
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

public class TeskilatTaskWindowIntegrationTests
{
    private const string ParentPassword = "TeskilatParent!2026";
    private const string ChildPassword = "AhmetliPencere!2026";
    private static readonly byte[] Png =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x00,
    ];

    private static readonly byte[] Webm = [0x1A, 0x45, 0xDF, 0xA3, 0x01, 0x00, 0x00, 0x00];

    [Fact]
    public async Task Merkez_window_finishes_suspends_deletes_and_keeps_voice_and_media()
    {
        using var factory = CreateFactory();
        var ahmetliId = await SeedAsync(factory.Services);
        var districtsBefore = await CountAsync(factory.Services, db => db.Districts.CountAsync());
        var parent = CreateClient(factory);
        await SignInAsync(parent, TeskilatAccounts.ParentName, ParentPassword);

        var css = await parent.GetStringAsync("/css/site.css");
        var actions = css.IndexOf(".teskilat-dialog__actions {", StringComparison.Ordinal);
        actions.Should().BeGreaterThanOrEqualTo(0);
        css[actions..css.IndexOf('}', actions)].Should().Contain("display: flex");
        var script = await parent.GetStringAsync("/js/teskilat-dialog.js");
        script.Should().Contain("act === \"sil\" || act === \"devam\"");
        script.Should().Contain("act === \"bitir\" || act === \"askiya\" || act === \"sil\"");
        script.Should().Contain("showActions(null)");

        var liveId = await AssignAsync(parent, ahmetliId, "Pencere gorevi", "Pencere metni kartta durmaz");
        var board = Text(await parent.GetStringAsync("/teskilat-alani/merkez"));
        var dialog = board[board.IndexOf("id=\"teskilat-dialog\"", StringComparison.Ordinal)..];
        dialog.Should().Contain("Görevi bitir ve kaydet");
        dialog.Should().Contain("Görevi askıya al");
        dialog.Should().Contain("Görevi sil");
        dialog.Should().Contain("Göreve devam et");
        dialog.Should().Contain("aria-label=\"Ses\"");
        dialog.Should().Contain("aria-label=\"Dosya\"");
        dialog.Should().Contain("aria-label=\"İleti\"");
        var catalog = Card(board, "id=\"ilce-ahmetli\"");
        catalog.Should().NotContain("Görevi bitir ve kaydet");
        catalog.Should().NotContain("Görevi sil");
        catalog.Should().Contain("Görev ekle");
        catalog.Should().Contain("Düzenle");
        catalog.Should().NotContain(">Sil<");
        catalog.Should().NotContain($"/teskilat-alani/merkez/hesaplar/{ahmetliId}/kapat");

        var voice = await PostFileAsync(parent, board, liveId, "ses", "ses.webm", "audio/webm", Webm, "Sesli not");
        voice.StatusCode.Should().Be(HttpStatusCode.OK);
        var voiceJson = JsonDocument.Parse(await voice.Content.ReadAsStringAsync());
        voiceJson.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
        voiceJson.RootElement.GetProperty("kind").GetString().Should().Be("voice");
        voiceJson.RootElement.GetProperty("body").GetString().Should().Be("Sesli not");
        var voiceUrl = voiceJson.RootElement.GetProperty("url").GetString();
        voiceUrl.Should().StartWith("/teskilat-alani/iletler/");
        voiceJson.Dispose();
        var voiceFile = await parent.GetAsync(voiceUrl);
        voiceFile.StatusCode.Should().Be(HttpStatusCode.OK);
        voiceFile.Content.Headers.ContentType!.MediaType.Should().Be("audio/webm");
        (await voiceFile.Content.ReadAsByteArrayAsync()).Should().Equal(Webm);

        var media = await PostFileAsync(parent, board, liveId, "dosya", "not.png", "image/png", Png, "");
        media.StatusCode.Should().Be(HttpStatusCode.OK);
        var mediaJson = JsonDocument.Parse(await media.Content.ReadAsStringAsync());
        mediaJson.RootElement.GetProperty("kind").GetString().Should().Be("media");
        mediaJson.RootElement.GetProperty("contentType").GetString().Should().Be("image/png");
        var mediaUrl = mediaJson.RootElement.GetProperty("url").GetString()!;
        mediaJson.Dispose();
        (await (await parent.GetAsync(mediaUrl)).Content.ReadAsByteArrayAsync()).Should().Equal(Png);

        var junk = await PostFileAsync(parent, board, liveId, "dosya", "not.exe", "application/octet-stream", "merhaba"u8.ToArray(), "");
        junk.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonField(await junk.Content.ReadAsStringAsync(), "error").Should().Be("Geçersiz dosya türü.");

        var running = await parent.PostAsync(
            $"/teskilat-alani/gorevler/{liveId}/ilerleme",
            Fields(await parent.GetStringAsync("/teskilat-alani/gorevler"), ("progress", "Sürüyor")));
        running.StatusCode.Should().Be(HttpStatusCode.Redirect);

        var suspended = await parent.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{liveId}/askiya",
            Fields(board, ("yanit", "json")));
        suspended.StatusCode.Should().Be(HttpStatusCode.OK);
        var suspendedJson = JsonDocument.Parse(await suspended.Content.ReadAsStringAsync());
        suspendedJson.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
        suspendedJson.RootElement.GetProperty("suspended").GetBoolean().Should().BeTrue();
        suspendedJson.RootElement.GetProperty("onBoard").GetBoolean().Should().BeTrue();
        suspendedJson.RootElement.GetProperty("state").GetString().Should().Be("Sürüyor");
        suspendedJson.Dispose();

        var hung = Text(await parent.GetStringAsync("/teskilat-alani/merkez"));
        var hungNodes = Between(hung, "teskilat-board__nodes", "teskilat-board__catalog");
        hungNodes.Should().Contain("data-slug=\"ahmetli\"");
        hungNodes.Should().Contain("teskilat-board__node-card--askida");
        hungNodes.Should().Contain("teskilat-board__node-task");
        hungNodes.Should().Contain(">Ahmetli<");
        hungNodes.Should().Contain(">Pencere gorevi<");
        hungNodes.Should().NotContain("id=\"bagli-ahmetli\"");
        hungNodes.Should().NotContain("teskilat-board__cable");
        DialogData(hung).Should().Contain("\"suspended\":true");
        (await ProgressAsync(factory.Services, liveId)).Should().Be(TeskilatTaskProgress.Suruyor);
        (await SuspendedAsync(factory.Services, liveId)).Should().BeTrue();

        var resumed = await parent.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{liveId}/devam",
            Fields(hung, ("yanit", "json")));
        resumed.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonDocument.Parse(await resumed.Content.ReadAsStringAsync()).RootElement.GetProperty("state").GetString().Should().Be("Sürüyor");
        var back = Text(await parent.GetStringAsync("/teskilat-alani/merkez"));
        var backNodes = Between(back, "teskilat-board__nodes", "teskilat-board__catalog");
        backNodes.Should().Contain("teskilat-board__cable--suruyor");
        backNodes.Should().Contain("Pencere gorevi");
        backNodes.Should().Contain("id=\"bagli-ahmetli\"");
        backNodes.Should().NotContain("teskilat-board__node-task");
        (await ProgressAsync(factory.Services, liveId)).Should().Be(TeskilatTaskProgress.Suruyor);
        (await SuspendedAsync(factory.Services, liveId)).Should().BeFalse();

        await parent.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{liveId}/askiya",
            Fields(back, ("yanit", "json")));
        var removed = await parent.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{liveId}/sil",
            Fields(back, ("yanit", "json")));
        removed.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonDocument.Parse(await removed.Content.ReadAsStringAsync()).RootElement.GetProperty("onBoard").GetBoolean().Should().BeFalse();
        var afterDelete = Text(await parent.GetStringAsync("/teskilat-alani/merkez"));
        afterDelete.Should().NotContain("id=\"bagli-ahmetli\"");
        afterDelete.Should().Contain("Aktif görev yok.");
        Card(afterDelete, "id=\"ilce-ahmetli\"").Should().Contain("href=\"/teskilat-alani/ilce/ahmetli/duzenle\"");
        (await CountAsync(factory.Services, db => db.Districts.CountAsync())).Should().Be(districtsBefore);
        (await CountAsync(factory.Services, db => db.TeskilatAccounts.CountAsync(account => account.Id == ahmetliId && account.IsActive))).Should().Be(1);
        (await CountAsync(factory.Services, db => db.TeskilatTasks.CountAsync(task => task.Id == liveId))).Should().Be(0);
        (await CountAsync(factory.Services, db => db.TeskilatMessages.CountAsync(message => message.Body == "Sesli not"))).Should().Be(0);

        var keptId = await AssignAsync(parent, ahmetliId, "Arsiv gorevi", "Arsiv metni kartta durmaz");
        var keptPage = await parent.GetStringAsync("/teskilat-alani/merkez");
        var keptVoice = await PostFileAsync(parent, keptPage, keptId, "ses", "ses.webm", "audio/webm", Webm, "");
        var keptUrl = JsonDocument.Parse(await keptVoice.Content.ReadAsStringAsync()).RootElement.GetProperty("url").GetString()!;
        var finished = await parent.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{keptId}/bitir",
            Fields(keptPage, ("yanit", "json")));
        finished.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonDocument.Parse(await finished.Content.ReadAsStringAsync()).RootElement.GetProperty("onBoard").GetBoolean().Should().BeFalse();
        (await ProgressAsync(factory.Services, keptId)).Should().Be(TeskilatTaskProgress.Bitti);
        (await CountAsync(factory.Services, db => db.TeskilatThreads.CountAsync(thread => thread.TaskId == keptId))).Should().Be(1);
        var archivedBoard = Text(await parent.GetStringAsync("/teskilat-alani/merkez"));
        archivedBoard.Should().NotContain("id=\"bagli-ahmetli\"");
        archivedBoard.Should().NotContain("teskilat-board__cable");
        var archivedData = DialogData(archivedBoard);
        archivedData.Should().Contain("Arsiv gorevi");
        archivedData.Should().Contain("\"kind\":\"voice\"");
        archivedData.Should().Contain(keptUrl);
        archivedData.Should().Contain("\"cable\":\"bitti\"");
        var archivePage = Text(await parent.GetStringAsync($"/teskilat-alani/arsiv/{keptId}"));
        archivePage.Should().Contain("Bu yazışma salt okunur.");
        archivePage.Should().Contain(keptUrl);
        archivePage.Should().Contain("<audio");
        archivePage.Should().NotContain("teskilat-dialog__composer");
        archivePage.Should().NotContain("name=\"body\"");
        var blockedArchive = await parent.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{keptId}",
            Fields(archivedBoard, ("body", "Arsive yazilamaz"), ("yanit", "json")));
        JsonField(await blockedArchive.Content.ReadAsStringAsync(), "error").Should().Be("Arşivlenen yazışmaya yazılamaz.");
        (await parent.GetAsync(keptUrl)).StatusCode.Should().Be(HttpStatusCode.OK);

        var child = CreateClient(factory);
        await SignInAsync(child, "Ahmetli", ChildPassword);
        var blocked = await child.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{keptId}/askiya",
            Fields(await child.GetStringAsync("/teskilat-alani"), ("yanit", "json")));
        Location(blocked).Should().Be("/teskilat-alani");
        (await child.GetAsync("/teskilat-alani/merkez")).StatusCode.Should().Be(HttpStatusCode.Redirect);
    }

    [Fact]
    public async Task Finishing_one_gorev_leaves_the_other_cable_and_the_account()
    {
        using var factory = CreateFactory();
        var ahmetliId = await SeedAsync(factory.Services);
        var parent = CreateClient(factory);
        await SignInAsync(parent, TeskilatAccounts.ParentName, ParentPassword);
        var first = await AssignAsync(parent, ahmetliId, "Kalan gorev", "Kalan metin");
        var second = await AssignAsync(parent, ahmetliId, "Biten gorev", "Biten metin");
        var board = await parent.GetStringAsync("/teskilat-alani/merkez");
        var finished = await parent.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{second}/bitir",
            Fields(board, ("yanit", "json")));
        JsonDocument.Parse(await finished.Content.ReadAsStringAsync()).RootElement.GetProperty("onBoard").GetBoolean().Should().BeTrue();
        var nodes = Between(Text(await parent.GetStringAsync("/teskilat-alani/merkez")), "teskilat-board__nodes", "teskilat-board__catalog");
        nodes.Should().Contain("id=\"bagli-ahmetli\"");
        nodes.Should().Contain("Kalan gorev");
        nodes.Should().NotContain("Biten gorev");
        (await ProgressAsync(factory.Services, first)).Should().Be(TeskilatTaskProgress.Verildi);
        (await ProgressAsync(factory.Services, second)).Should().Be(TeskilatTaskProgress.Bitti);
    }

    [Fact]
    public async Task Deleting_a_connected_gorev_drops_it_and_skips_the_archive()
    {
        using var factory = CreateFactory();
        var ahmetliId = await SeedAsync(factory.Services);
        var districtsBefore = await CountAsync(factory.Services, db => db.Districts.CountAsync());
        var parent = CreateClient(factory);
        await SignInAsync(parent, TeskilatAccounts.ParentName, ParentPassword);

        var goneId = await AssignAsync(parent, ahmetliId, "Silinen gorev", "Silinen metin");
        var keptId = await AssignAsync(parent, ahmetliId, "Kalan gorev", "Kalan metin");
        var board = await parent.GetStringAsync("/teskilat-alani/merkez");
        var sent = await parent.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{goneId}",
            Fields(board, ("body", "Silinecek not"), ("yanit", "json")));
        sent.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonField(await sent.Content.ReadAsStringAsync(), "body").Should().Be("Silinecek not");

        var nodes = Between(Text(board), "teskilat-board__nodes", "teskilat-board__catalog");
        nodes.Should().Contain("Silinen gorev");
        nodes.Should().Contain("Kalan gorev");
        nodes.Should().Contain("teskilat-board__cable");
        nodes.Should().NotContain("teskilat-board__node-card--askida");

        var removed = await parent.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{goneId}/sil",
            Fields(board, ("yanit", "json")));
        removed.StatusCode.Should().Be(HttpStatusCode.OK);
        var removedJson = JsonDocument.Parse(await removed.Content.ReadAsStringAsync());
        removedJson.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
        removedJson.RootElement.GetProperty("onBoard").GetBoolean().Should().BeTrue();
        removedJson.Dispose();

        var afterRaw = await parent.GetStringAsync("/teskilat-alani/merkez");
        var after = Text(afterRaw);
        var afterNodes = Between(after, "teskilat-board__nodes", "teskilat-board__catalog");
        afterNodes.Should().Contain("id=\"bagli-ahmetli\"");
        afterNodes.Should().Contain("Kalan gorev");
        afterNodes.Should().NotContain("Silinen gorev");
        DialogData(after).Should().NotContain("Silinen gorev");
        DialogData(after).Should().NotContain("Silinecek not");
        (await CountAsync(factory.Services, db => db.TeskilatTasks.CountAsync(task => task.Id == goneId))).Should().Be(0);
        (await CountAsync(factory.Services, db => db.TeskilatMessages.CountAsync(message => message.Body == "Silinecek not"))).Should().Be(0);
        (await CountAsync(factory.Services, db => db.TeskilatThreads.CountAsync(thread => thread.TaskId == goneId))).Should().Be(0);
        (await CountAsync(factory.Services, db => db.Districts.CountAsync())).Should().Be(districtsBefore);
        (await CountAsync(factory.Services, db => db.TeskilatAccounts.CountAsync(account => account.Id == ahmetliId && account.IsActive))).Should().Be(1);
        Location(await parent.GetAsync($"/teskilat-alani/arsiv/{goneId}")).Should().Be("/teskilat-alani/arsiv");
        Text(await parent.GetStringAsync("/teskilat-alani/arsiv")).Should().NotContain("Silinen gorev");

        var cleared = await parent.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{keptId}/sil",
            Fields(afterRaw, ("yanit", "json")));
        cleared.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonDocument.Parse(await cleared.Content.ReadAsStringAsync()).RootElement.GetProperty("onBoard").GetBoolean().Should().BeFalse();
        var empty = Text(await parent.GetStringAsync("/teskilat-alani/merkez"));
        empty.Should().NotContain("id=\"bagli-ahmetli\"");
        empty.Should().NotContain("teskilat-board__cable");
        empty.Should().Contain("Aktif görev yok.");
        Card(empty, "id=\"ilce-ahmetli\"").Should().Contain("href=\"/teskilat-alani/ilce/ahmetli/duzenle\"");
        (await CountAsync(factory.Services, db => db.TeskilatTasks.CountAsync(task => task.Id == keptId))).Should().Be(0);
        Text(await parent.GetStringAsync("/teskilat-alani/arsiv")).Should().NotContain("Kalan gorev");
    }

    [Fact]
    public async Task Suspended_gorev_gets_its_own_card_without_copying_a_cabled_one()
    {
        using var factory = CreateFactory();
        var ahmetliId = await SeedAsync(factory.Services);
        var parent = CreateClient(factory);
        await SignInAsync(parent, TeskilatAccounts.ParentName, ParentPassword);
        var cableId = await AssignAsync(parent, ahmetliId, "Kablo gorevi", "Kablo metni");
        var hungId = await AssignAsync(parent, ahmetliId, "Aski gorevi", "Aski metni");
        var board = await parent.GetStringAsync("/teskilat-alani/merkez");
        var css = await parent.GetStringAsync("/css/site.css");
        var taskRule = css.IndexOf(".teskilat-board__pool .teskilat-board__node-task {", StringComparison.Ordinal);
        taskRule.Should().BeGreaterThanOrEqualTo(0);
        css[taskRule..css.IndexOf('}', taskRule)].Should().Contain("font-size: 0.68em");
        var nameRule = css.IndexOf(".teskilat-board__pool .teskilat-board__node-name {", StringComparison.Ordinal);
        css[nameRule..css.IndexOf('}', nameRule)].Should().Contain("font-size: 0.95em");
        (await parent.GetStringAsync("/js/teskilat-dialog.js")).Should().Contain("openLive: function (slug, taskId)");
        (await parent.GetStringAsync("/js/teskilat-pool.js")).Should().Contain("openLive(slug, target.getAttribute(\"data-task-id\"))");

        var suspended = await parent.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{hungId}/askiya",
            Fields(board, ("yanit", "json")));
        suspended.StatusCode.Should().Be(HttpStatusCode.OK);
        var mixed = Text(await parent.GetStringAsync("/teskilat-alani/merkez"));
        var mixedNodes = Between(mixed, "teskilat-board__nodes", "teskilat-board__catalog");
        Regex.Matches(mixedNodes, "class=\"teskilat-board__node\"").Count.Should().Be(2);
        var connected = NodeById(mixedNodes, "bagli-ahmetli");
        connected.Should().Contain("data-card=\"bagli\"");
        connected.Should().Contain("Kablo gorevi");
        connected.Should().Contain("teskilat-board__cable");
        connected.Should().NotContain("teskilat-board__node-task");
        connected.Should().NotContain("Aski gorevi");
        connected.Should().NotContain("data-card=\"askida\"");
        var hung = NodeById(mixedNodes, $"askida-ahmetli-{hungId}");
        hung.Should().Contain("data-card=\"askida\"");
        hung.Should().Contain($"data-task-id=\"{hungId}\"");
        hung.Should().Contain("teskilat-board__node-card--askida");
        hung.Should().Contain(">Ahmetli<");
        hung.Should().Contain("teskilat-board__node-task");
        hung.Should().Contain(">Aski gorevi<");
        hung.Should().NotContain("teskilat-board__cable");
        hung.Should().NotContain($"data-task-id=\"{cableId}\"");
        Regex.Matches(mixedNodes, "data-card=\"askida\"").Count.Should().Be(1);
        var dialog = DialogData(mixed);
        dialog.Should().Contain("Kablo gorevi");
        dialog.Should().Contain("Aski gorevi");
        dialog.Should().Contain("\"suspended\":true");
        dialog.Should().Contain("\"suspended\":false");

        var bothHung = await parent.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{cableId}/askiya",
            Fields(mixed, ("yanit", "json")));
        bothHung.StatusCode.Should().Be(HttpStatusCode.OK);
        var apart = Text(await parent.GetStringAsync("/teskilat-alani/merkez"));
        var apartNodes = Between(apart, "teskilat-board__nodes", "teskilat-board__catalog");
        apartNodes.Should().NotContain("id=\"bagli-ahmetli\"");
        apartNodes.Should().NotContain("teskilat-board__cable");
        Regex.Matches(apartNodes, "class=\"teskilat-board__node\"").Count.Should().Be(2);
        Regex.Matches(apartNodes, "data-card=\"askida\"").Count.Should().Be(2);
        NodeById(apartNodes, $"askida-ahmetli-{cableId}").Should().Contain(">Kablo gorevi<");
        NodeById(apartNodes, $"askida-ahmetli-{hungId}").Should().Contain(">Aski gorevi<");
        DialogData(apart).Should().Contain("Kablo gorevi");
        DialogData(apart).Should().Contain("Aski gorevi");

        var resumed = await parent.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{cableId}/devam",
            Fields(apart, ("yanit", "json")));
        resumed.StatusCode.Should().Be(HttpStatusCode.OK);
        var back = Text(await parent.GetStringAsync("/teskilat-alani/merkez"));
        var backNodes = Between(back, "teskilat-board__nodes", "teskilat-board__catalog");
        Regex.Matches(backNodes, "class=\"teskilat-board__node\"").Count.Should().Be(2);
        var restored = NodeById(backNodes, "bagli-ahmetli");
        restored.Should().Contain("Kablo gorevi");
        restored.Should().Contain("teskilat-board__cable");
        restored.Should().NotContain("teskilat-board__node-task");
        backNodes.Should().NotContain($"askida-ahmetli-{cableId}");
        NodeById(backNodes, $"askida-ahmetli-{hungId}").Should().Contain(">Aski gorevi<");
        Regex.Matches(backNodes, "data-card=\"askida\"").Count.Should().Be(1);
    }

    [Fact]
    public async Task Archive_thread_can_return_to_the_pool_or_be_deleted()
    {
        using var factory = CreateFactory();
        var ahmetliId = await SeedAsync(factory.Services);
        var districtsBefore = await CountAsync(factory.Services, db => db.Districts.CountAsync());
        var parent = CreateClient(factory);
        await SignInAsync(parent, TeskilatAccounts.ParentName, ParentPassword);

        var board = await parent.GetStringAsync("/teskilat-alani/merkez");
        var dialog = board[board.IndexOf("id=\"teskilat-dialog\"", StringComparison.Ordinal)..];
        var actions = dialog[dialog.IndexOf("teskilat-dialog__actions", StringComparison.Ordinal)..dialog.IndexOf("teskilat-dialog__note", StringComparison.Ordinal)];
        actions.Should().Contain("data-act=\"arsiv-devam\">Göreve devam et");
        actions.Should().Contain("data-act=\"arsiv-sil\">Sil");
        var script = await parent.GetStringAsync("/js/teskilat-dialog.js");
        script.Should().Contain("act === \"arsiv-devam\" || act === \"arsiv-sil\"");
        script.Should().Contain("mode = \"thread\"");
        script.Should().Contain("form.hidden = true");
        var catalog = Card(board, "id=\"ilce-ahmetli\"");
        catalog.Should().NotContain("arsiv-sil");
        catalog.Should().NotContain("arsiv-devam");
        catalog.Should().Contain("Görev ekle");
        catalog.Should().Contain("Düzenle");
        catalog.Should().NotContain(">Sil<");
        catalog.Should().NotContain($"/teskilat-alani/merkez/hesaplar/{ahmetliId}/kapat");

        var keptId = await AssignAsync(parent, ahmetliId, "Donen gorev", "Donen metin");
        var running = await parent.PostAsync(
            $"/teskilat-alani/gorevler/{keptId}/ilerleme",
            Fields(await parent.GetStringAsync("/teskilat-alani/gorevler"), ("progress", "Sürüyor")));
        running.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var noted = await parent.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{keptId}",
            Fields(board, ("body", "Kalacak not"), ("yanit", "json")));
        noted.StatusCode.Should().Be(HttpStatusCode.OK);
        var goneId = await AssignAsync(parent, ahmetliId, "Silinen arsiv", "Silinen arsiv metni");
        var goneNote = await parent.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{goneId}",
            Fields(board, ("body", "Silinecek arsiv"), ("yanit", "json")));
        goneNote.StatusCode.Should().Be(HttpStatusCode.OK);

        var finishedKept = await parent.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{keptId}/bitir",
            Fields(board, ("yanit", "json")));
        finishedKept.StatusCode.Should().Be(HttpStatusCode.OK);
        var finishedGone = await parent.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{goneId}/bitir",
            Fields(board, ("yanit", "json")));
        finishedGone.StatusCode.Should().Be(HttpStatusCode.OK);

        var archived = Text(await parent.GetStringAsync("/teskilat-alani/merkez"));
        archived.Should().Contain("Aktif görev yok.");
        archived.Should().NotContain("teskilat-board__cable");
        Card(archived, "id=\"ilce-ahmetli\"").Should().Contain("aria-label=\"Aktif görev yok\"");
        var archivedDialog = DistrictDialog(archived, "ahmetli");
        Titles(archivedDialog.GetProperty("archive")).Should().BeEquivalentTo("Donen gorev", "Silinen arsiv");
        Titles(archivedDialog.GetProperty("live")).Should().BeEmpty();
        var archivePage = Text(await parent.GetStringAsync($"/teskilat-alani/arsiv/{goneId}"));
        archivePage.Should().Contain("Bu yazışma salt okunur.");
        archivePage.Should().NotContain("data-act=\"arsiv-sil\"");
        archivePage.Should().NotContain("name=\"body\"");

        var child = CreateClient(factory);
        await SignInAsync(child, "Ahmetli", ChildPassword);
        var blockedRestore = await child.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{keptId}/arsivden",
            Fields(await child.GetStringAsync("/teskilat-alani"), ("yanit", "json")));
        Location(blockedRestore).Should().Be("/teskilat-alani");
        var blockedDelete = await child.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{goneId}/arsiv-sil",
            Fields(await child.GetStringAsync("/teskilat-alani"), ("yanit", "json")));
        Location(blockedDelete).Should().Be("/teskilat-alani");

        var restored = await parent.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{keptId}/arsivden",
            Fields(archived, ("yanit", "json")));
        restored.StatusCode.Should().Be(HttpStatusCode.OK);
        var restoredJson = JsonDocument.Parse(await restored.Content.ReadAsStringAsync());
        restoredJson.RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
        restoredJson.RootElement.GetProperty("state").GetString().Should().Be("Sürüyor");
        restoredJson.RootElement.GetProperty("cable").GetString().Should().Be("suruyor");
        restoredJson.Dispose();
        (await ProgressAsync(factory.Services, keptId)).Should().Be(TeskilatTaskProgress.Suruyor);
        (await SuspendedAsync(factory.Services, keptId)).Should().BeFalse();

        var back = Text(await parent.GetStringAsync("/teskilat-alani/merkez"));
        back.Should().NotContain("Aktif görev yok.");
        var backNodes = Between(back, "teskilat-board__nodes", "teskilat-board__catalog");
        var connected = NodeById(backNodes, "bagli-ahmetli");
        connected.Should().Contain("Donen gorev");
        connected.Should().Contain("teskilat-board__cable--suruyor");
        connected.Should().NotContain("teskilat-board__node-task");
        backNodes.Should().NotContain("Silinen arsiv");
        Card(back, "id=\"ilce-ahmetli\"").Should().Contain(">1 aktif<");
        var backDialog = DistrictDialog(back, "ahmetli");
        Titles(backDialog.GetProperty("live")).Should().Equal("Donen gorev");
        Titles(backDialog.GetProperty("archive")).Should().Equal("Silinen arsiv");
        backDialog.GetProperty("live")[0].GetProperty("suspended").GetBoolean().Should().BeFalse();
        MessageBodies(backDialog.GetProperty("live")[0]).Should().Contain("Kalacak not");
        var resumedWrite = await parent.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{keptId}",
            Fields(back, ("body", "Yeniden not"), ("yanit", "json")));
        JsonField(await resumedWrite.Content.ReadAsStringAsync(), "body").Should().Be("Yeniden not");

        var removed = await parent.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{goneId}/arsiv-sil",
            Fields(back, ("yanit", "json")));
        removed.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonDocument.Parse(await removed.Content.ReadAsStringAsync()).RootElement.GetProperty("ok").GetBoolean().Should().BeTrue();
        var afterDelete = Text(await parent.GetStringAsync("/teskilat-alani/merkez"));
        afterDelete.Should().Contain("Donen gorev");
        afterDelete.Should().NotContain("Silinen arsiv");
        Card(afterDelete, "id=\"ilce-ahmetli\"").Should().Contain(">1 aktif<");
        Titles(DistrictDialog(afterDelete, "ahmetli").GetProperty("archive")).Should().BeEmpty();
        (await CountAsync(factory.Services, db => db.TeskilatTasks.CountAsync(task => task.Id == goneId))).Should().Be(0);
        (await CountAsync(factory.Services, db => db.TeskilatMessages.CountAsync(message => message.Body == "Silinecek arsiv"))).Should().Be(0);
        (await CountAsync(factory.Services, db => db.TeskilatThreads.CountAsync(thread => thread.TaskId == goneId))).Should().Be(0);
        (await CountAsync(factory.Services, db => db.Districts.CountAsync())).Should().Be(districtsBefore);
        (await CountAsync(factory.Services, db => db.TeskilatAccounts.CountAsync(account => account.Id == ahmetliId && account.IsActive))).Should().Be(1);
        Location(await parent.GetAsync($"/teskilat-alani/arsiv/{goneId}")).Should().Be("/teskilat-alani/arsiv");
        Between(afterDelete, "teskilat-board__nodes", "teskilat-board__catalog").Should().NotContain("id=\"askida-ahmetli");

        var oldId = await AddArchivedWithoutPriorAsync(factory.Services, ahmetliId);
        var oldPage = await parent.GetStringAsync("/teskilat-alani/merkez");
        var oldRestored = await parent.PostAsync(
            $"/teskilat-alani/ilce/ahmetli/gorev/{oldId}/arsivden",
            Fields(oldPage, ("yanit", "json")));
        JsonDocument.Parse(await oldRestored.Content.ReadAsStringAsync()).RootElement.GetProperty("state").GetString().Should().Be("Verildi");
        (await ProgressAsync(factory.Services, oldId)).Should().Be(TeskilatTaskProgress.Verildi);
        var withOld = Text(await parent.GetStringAsync("/teskilat-alani/merkez"));
        withOld.Should().Contain("teskilat-board__cable--verildi");
        withOld.Should().Contain("Eski arsiv");
        Titles(DistrictDialog(withOld, "ahmetli").GetProperty("archive")).Should().BeEmpty();
        NodeById(Between(withOld, "teskilat-board__nodes", "teskilat-board__catalog"), "bagli-ahmetli").Should().NotContain("teskilat-board__node-task");
    }

    private static async Task<HttpResponseMessage> PostFileAsync(
        HttpClient client,
        string html,
        int taskId,
        string field,
        string fileName,
        string contentType,
        byte[] bytes,
        string body)
    {
        var content = new MultipartFormDataContent
        {
            { new StringContent(Token(html)), "__RequestVerificationToken" },
            { new StringContent(body), "body" },
            { new StringContent("json"), "yanit" },
        };
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        content.Add(file, field, fileName);
        return await client.PostAsync($"/teskilat-alani/ilce/ahmetli/gorev/{taskId}", content);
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

    private static async Task<int> CountAsync(IServiceProvider services, Func<AppDbContext, Task<int>> query)
    {
        using var scope = services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private static async Task<TeskilatTaskProgress> ProgressAsync(IServiceProvider services, int taskId)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.TeskilatTasks.Where(task => task.Id == taskId).Select(task => task.Progress).SingleAsync();
    }

    private static async Task<bool> SuspendedAsync(IServiceProvider services, int taskId)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.TeskilatTasks.Where(task => task.Id == taskId).Select(task => task.Suspended).SingleAsync();
    }

    private static async Task SignInAsync(HttpClient client, string name, string password)
    {
        var login = await client.GetAsync("/teskilat-alani/giris");
        var response = await client.PostAsync("/teskilat-alani/giris", Fields(await login.Content.ReadAsStringAsync(), ("Name", name), ("Password", password)));
        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
    }

    private static string Card(string html, string marker)
    {
        var at = html.IndexOf(marker, StringComparison.Ordinal);
        at.Should().BeGreaterThanOrEqualTo(0);
        var end = html.IndexOf("</article>", at, StringComparison.Ordinal);
        return html[at..end];
    }

    private static string NodeById(string html, string id)
    {
        var marker = "id=\"" + id + "\"";
        var at = html.IndexOf(marker, StringComparison.Ordinal);
        at.Should().BeGreaterThanOrEqualTo(0);
        var start = html.LastIndexOf("<li", at, StringComparison.Ordinal);
        var end = html.IndexOf("</li>", at, StringComparison.Ordinal);
        return html[start..(end + 5)];
    }

    private static string Between(string html, string start, string end)
    {
        var at = html.IndexOf(start, StringComparison.Ordinal);
        var to = html.IndexOf(end, at, StringComparison.Ordinal);
        return html[at..to];
    }

    private static async Task<int> AddArchivedWithoutPriorAsync(IServiceProvider services, int assigneeId)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var task = new TeskilatTask
        {
            AssigneeAccountId = assigneeId,
            Title = "Eski arsiv",
            Body = "Eski metin",
            Progress = TeskilatTaskProgress.Bitti,
            PriorProgress = null,
            CreatedAtUtc = DateTime.UtcNow,
        };
        db.TeskilatTasks.Add(task);
        await db.SaveChangesAsync();
        return task.Id;
    }

    private static JsonElement DistrictDialog(string html, string slug)
    {
        var marker = "id=\"teskilat-dialog-data\"";
        var at = html.IndexOf(marker, StringComparison.Ordinal);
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

    private static IEnumerable<string> Titles(JsonElement list) =>
        list.EnumerateArray().Select(item => item.GetProperty("title").GetString()!);

    private static IEnumerable<string> MessageBodies(JsonElement task) =>
        task.GetProperty("messages").EnumerateArray().Select(item => item.GetProperty("body").GetString() ?? "");

    private static string DialogData(string html)
    {
        var at = html.IndexOf("id=\"teskilat-dialog-data\"", StringComparison.Ordinal);
        return html[at..];
    }

    private static string Token(string html) =>
        Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;

    private static FormUrlEncodedContent Fields(string html, params (string Name, string Value)[] extra)
    {
        var fields = new Dictionary<string, string> { ["__RequestVerificationToken"] = Token(html) };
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
