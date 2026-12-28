using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using UOM.Application.Features.Public;
using UOM.Application.Features.Public.Models;
using UOM.Domain.Enums;
using UOM.Infrastructure.Features.Public;

namespace UOM.Application.Tests.Features.Public;

public class ParentSiteFillTests
{
    [Fact]
    public void Summarize_drops_markup_and_does_not_keep_the_rest_of_the_body()
    {
        var body = "<p>Kısa özet cümlesi.</p><p>" + new string('a', 400) + " GIZLI-SON</p>";

        var summary = ParentSiteText.Summarize(body);

        summary.Should().NotBeNull();
        summary!.Length.Should().BeLessThanOrEqualTo(ParentSiteText.SummaryMaxLength + 1);
        summary.Should().NotContain("GIZLI-SON");
        summary.Should().NotContain("<p>");
        summary.Should().StartWith("Kısa özet cümlesi.");
    }

    [Fact]
    public void Listing_html_reads_title_date_image_and_short_summary()
    {
        var tail = new string('b', 400) + " GIZLI-SON";
        var html = """
            <div class="blogs-item">
              <a href="https://ulkuocaklari.org.tr/blog/i/ornek-haber">
                <div class="blogs-img" data-background-image="https://ulkuocaklari.org.tr/uploads/blog/20261117124228-kapak.jpg"></div>
              </a>
              <h5><a href="https://ulkuocaklari.org.tr/blog/i/ornek-haber">Örnek haber başlığı</a></h5>
              <div class="blogs-desc">Kısa özet. 
            """ + tail + "</div></div>";

        var items = ParentSiteListingParser.ParseListingHtml(html, "https://ulkuocaklari.org.tr/blog");

        items.Should().ContainSingle();
        items[0].Title.Should().Be("Örnek haber başlığı");
        items[0].Kind.Should().Be(ParentSiteItemKind.News);
        items[0].PublishedDate.Should().Be(new DateOnly(2026, 11, 17));
        items[0].ImageUrl.Should().Be("https://ulkuocaklari.org.tr/uploads/blog/20261117124228-kapak.jpg");
        items[0].ExternalUrl.Should().Be("https://ulkuocaklari.org.tr/blog/i/ornek-haber");
        items[0].Summary.Should().NotContain("GIZLI-SON");
    }

    [Fact]
    public void Listing_card_image_is_used_when_the_cover_is_an_img()
    {
        const string html = """
            <div class="blogs-item">
              <a href="/blog/i/turnuva">
                <img src="https://ulkuocaklari.org.tr/theme/img/preloader.png" data-src="https://ulkuocaklari.org.tr/uploads/blog/kapak.jpg" alt="">
              </a>
              <h5>İL TURNUVASI</h5>
            </div>
            """;

        var items = ParentSiteListingParser.ParseListingHtml(html, "https://ulkuocaklari.org.tr/blog");

        items.Should().ContainSingle();
        items[0].Kind.Should().Be(ParentSiteItemKind.Event);
        items[0].ImageUrl.Should().Be("https://ulkuocaklari.org.tr/uploads/blog/kapak.jpg");
        var hero = HomeSlotComposer.Hero(null, items);
        hero!.ImageUrl.Should().Be("https://ulkuocaklari.org.tr/uploads/blog/kapak.jpg");
        hero.ExternalUrl.Should().Be("https://ulkuocaklari.org.tr/blog/i/turnuva");
    }

    [Fact]
    public void Detail_og_image_is_absolute_https_and_preloader_is_ignored()
    {
        const string html = """
            <html><head>
              <meta content="https://ulkuocaklari.org.tr/uploads/blog/kapak.jpg" property="og:image" />
            </head></html>
            """;

        ParentSiteListingParser.ParseDetailImage(html, "https://ulkuocaklari.org.tr/blog/i/turnuva")
            .Should().Be("https://ulkuocaklari.org.tr/uploads/blog/kapak.jpg");

        const string relative = """
            <meta property="og:image" content="/uploads/blog/goreli.jpg" />
            """;
        ParentSiteListingParser.ParseDetailImage(relative, "https://ulkuocaklari.org.tr/blog/i/turnuva")
            .Should().Be("https://ulkuocaklari.org.tr/uploads/blog/goreli.jpg");

        const string preloader = """
            <meta property="og:image" content="https://ulkuocaklari.org.tr/theme/img/preloader.png" />
            """;
        ParentSiteListingParser.ParseDetailImage(preloader, "https://ulkuocaklari.org.tr/blog/i/turnuva")
            .Should().BeNull();
    }

    [Fact]
    public async Task Feed_reads_og_image_only_when_the_listing_card_has_no_image()
    {
        var handler = new ParentPageHandler();
        handler.Pages["https://ulkuocaklari.org.tr/blog"] = """
            <div class="blogs-item">
              <a href="https://ulkuocaklari.org.tr/blog/i/turnuva"></a>
              <h5>İL TURNUVASI</h5>
              <div class="blogs-desc">Final</div>
            </div>
            <div class="blogs-item">
              <a href="https://ulkuocaklari.org.tr/blog/i/haber">
                <div class="blogs-img" data-background-image="https://ulkuocaklari.org.tr/uploads/blog/haber.jpg"></div>
              </a>
              <h5>Yeni atama</h5>
            </div>
            """;
        handler.Pages["https://ulkuocaklari.org.tr/blog/i/turnuva"] = """
            <meta property="og:image" content="https://ulkuocaklari.org.tr/uploads/blog/turnuva.jpg" />
            """;

        var feed = new ParentSiteFeed(
            new ParentClientFactory(handler),
            new MemoryCache(new MemoryCacheOptions()),
            Options.Create(new ParentSiteOptions { Enabled = true, Origins = ["https://ulkuocaklari.org.tr"] }),
            NullLogger<ParentSiteFeed>.Instance);

        var snapshot = await feed.GetAsync();

        snapshot.Items.Should().HaveCount(2);
        snapshot.Items[0].ImageUrl.Should().Be("https://ulkuocaklari.org.tr/uploads/blog/turnuva.jpg");
        snapshot.Items[1].ImageUrl.Should().Be("https://ulkuocaklari.org.tr/uploads/blog/haber.jpg");
        handler.Requests.Should().Contain("https://ulkuocaklari.org.tr/blog/i/turnuva");
        handler.Requests.Should().NotContain("https://ulkuocaklari.org.tr/blog/i/haber");
        handler.Requests.Should().NotContain(url => url.Contains(".jpg", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Feed_keeps_showing_the_last_news_when_the_parent_site_stops_answering()
    {
        var handler = new ParentPageHandler();
        handler.Pages["https://ulkuocaklari.org.tr/blog"] = BlogListing;
        var cache = new MemoryCache(new MemoryCacheOptions());
        var feed = OneOriginFeed(handler, cache);

        (await feed.GetAsync()).Items.Should().HaveCount(1);

        handler.Down = true;
        cache.Remove(ParentSiteFeed.CacheKey);
        var during = await feed.GetAsync();

        during.Items.Should().ContainSingle().Which.Title.Should().Be("Yeni atama");
    }

    [Fact]
    public async Task Warmup_fetches_again_after_a_failed_start_without_waiting_for_the_cache()
    {
        var handler = new ParentPageHandler { Down = true };
        handler.Pages["https://ulkuocaklari.org.tr/blog"] = BlogListing;
        var feed = OneOriginFeed(handler, new MemoryCache(new MemoryCacheOptions()));

        (await feed.GetAsync()).Items.Should().BeEmpty();

        handler.Down = false;
        (await feed.GetAsync()).Items.Should().BeEmpty("başarısız sonuç kısa bir süre önbellekte kalır");

        await feed.WarmAsync();
        (await feed.GetAsync()).Items.Should().ContainSingle().Which.Title.Should().Be("Yeni atama");
    }

    private const string BlogListing = """
        <div class="blogs-item">
          <a href="https://ulkuocaklari.org.tr/blog/i/haber">
            <div class="blogs-img" data-background-image="https://ulkuocaklari.org.tr/uploads/blog/haber.jpg"></div>
          </a>
          <h5>Yeni atama</h5>
        </div>
        """;

    private static ParentSiteFeed OneOriginFeed(ParentPageHandler handler, IMemoryCache cache) =>
        new(
            new ParentClientFactory(handler),
            cache,
            Options.Create(new ParentSiteOptions { Enabled = true, Origins = ["https://ulkuocaklari.org.tr"] }),
            NullLogger<ParentSiteFeed>.Instance);

    [Fact]
    public void Listing_html_marks_events_and_skips_duplicate_urls()
    {
        const string html = """
            <div class="blogs-item">
              <a href="https://ulkuocaklari.org.tr/blog/i/turnuva"></a>
              <h5>İL TURNUVASI FİNALİ</h5>
            </div>
            <div class="blogs-item">
              <a href="https://ulkuocaklari.org.tr/blog/i/turnuva/"></a>
              <h5>Aynı turnuva</h5>
            </div>
            <div class="blogs-item">
              <a href="/blog/i/atama"></a>
              <h5>Yeni atama</h5>
            </div>
            """;

        var items = ParentSiteListingParser.ParseListingHtml(html, "https://ulkuocaklari.org.tr/blog");

        items.Should().HaveCount(2);
        items[0].Kind.Should().Be(ParentSiteItemKind.Event);
        items[1].Kind.Should().Be(ParentSiteItemKind.News);
        items[1].ExternalUrl.Should().Be("https://ulkuocaklari.org.tr/blog/i/atama");
    }

    [Fact]
    public void Empty_or_soft_404_html_yields_nothing()
    {
        ParentSiteListingParser.ParseListingHtml("<html><title>Ülkü Ocakları</title></html>", "https://ulkuocaklari.org.tr/feed")
            .Should().BeEmpty();
        ParentSiteListingParser.ParseFeedXml("<html><title>Ülkü Ocakları</title></html>", "https://ulkuocaklari.org.tr/feed")
            .Should().BeEmpty();
    }

    [Fact]
    public void Rss_keeps_summary_not_the_article_body()
    {
        var xml = """
            <?xml version="1.0"?>
            <rss version="2.0"><channel>
              <item>
                <title>RSS haber</title>
                <link>https://ulkuocaklari.org.tr/blog/i/rss-haber</link>
                <pubDate>Tue, 17 Nov 2026 12:00:00 GMT</pubDate>
                <description><![CDATA[<p>Özet metin.</p><p>]]></description>
                <enclosure url="https://ulkuocaklari.org.tr/uploads/a.jpg" type="image/jpeg" />
              </item>
            </channel></rss>
            """;
        var xmlWithTail = xml.Replace("</description>", new string('c', 500) + " GIZLI-SON</description>", StringComparison.Ordinal);

        var items = ParentSiteListingParser.ParseFeedXml(xmlWithTail, "https://ulkuocaklari.org.tr/feed");

        items.Should().ContainSingle();
        items[0].Title.Should().Be("RSS haber");
        items[0].Kind.Should().Be(ParentSiteItemKind.News);
        items[0].PublishedDate.Should().Be(new DateOnly(2026, 11, 17));
        items[0].ImageUrl.Should().Contain("uploads/a.jpg");
        items[0].Summary.Should().StartWith("Özet metin.");
        items[0].Summary.Should().NotContain("GIZLI-SON");
        items[0].Summary.Should().NotContain("<p>");
    }

    [Fact]
    public void Selector_prefers_rss_and_then_the_first_origin()
    {
        var orgRss = Item("Org RSS", "https://ulkuocaklari.org.tr/blog/i/org-rss");
        var govRss = Item("Gov RSS", "https://ulkuocaklari.gov.tr/blog/i/gov-rss");
        var orgHtml = Item("Org HTML", "https://ulkuocaklari.org.tr/blog/i/org-html");

        ParentSiteFeedSelector.Choose(
        [
            new OriginProbe("https://ulkuocaklari.org.tr", [orgRss], "https://ulkuocaklari.org.tr/feed", [orgHtml], "https://ulkuocaklari.org.tr/blog"),
            new OriginProbe("https://ulkuocaklari.gov.tr", [govRss], "https://ulkuocaklari.gov.tr/rss", [], null),
        ]).Items.Should().ContainSingle().Which.Title.Should().Be("Org RSS");

        ParentSiteFeedSelector.Choose(
        [
            new OriginProbe("https://ulkuocaklari.org.tr", [], null, [orgHtml], "https://ulkuocaklari.org.tr/blog"),
            new OriginProbe("https://ulkuocaklari.gov.tr", [govRss], "https://ulkuocaklari.gov.tr/rss", [], null),
        ]).SourceUrl.Should().Be("https://ulkuocaklari.gov.tr/rss");

        ParentSiteFeedSelector.Choose(
        [
            new OriginProbe("https://ulkuocaklari.org.tr", [], null, [orgHtml], "https://ulkuocaklari.org.tr/blog"),
            new OriginProbe("https://ulkuocaklari.gov.tr", [], null, [Item("Gov HTML", "https://ulkuocaklari.gov.tr/blog/i/x")], "https://ulkuocaklari.gov.tr/blog"),
        ]).Items.Single().Title.Should().Be("Org HTML");
    }

    [Fact]
    public void Home_slots_keep_local_items_first_and_stop_at_the_slot_count()
    {
        var local = new[]
        {
            Card("Manisa Yerel Haber", "/haberler/yerel"),
        };
        var parent = Enumerable.Range(1, 6)
            .Select(i => Item($"GM Haber {i}", $"https://ulkuocaklari.org.tr/blog/i/haber-{i}"))
            .Append(Item("GM Turnuva", "https://ulkuocaklari.org.tr/blog/i/turnuva", ParentSiteItemKind.Event))
            .ToList();

        var news = HomeSlotComposer.Fill(local, parent, HomeSlotComposer.NewsSlotCount, eventsFirst: false);

        news.Should().HaveCount(5);
        news[0].Title.Should().Be("Manisa Yerel Haber");
        news[1].Title.Should().Be("GM Haber 1");
        news.Select(card => card.Title).Should().NotContain("GM Haber 5");
        news.Select(card => card.Title).Should().NotContain("GM Turnuva");

        var events = HomeSlotComposer.Fill(
            [Card("Manisa Yerel Etkinlik", "/etkinlikler/yerel")],
            parent,
            HomeSlotComposer.EventSlotCount,
            eventsFirst: true);

        events.Select(card => card.Title).Should().Equal("Manisa Yerel Etkinlik", "GM Turnuva", "GM Haber 1");
        HomeSlotComposer.Hero(Card("Manisa Yerel Etkinlik", "/etkinlikler/yerel"), parent)!
            .LocalPath.Should().Be("/etkinlikler/yerel");
        HomeSlotComposer.Hero(null, parent)!.Title.Should().Be("GM Turnuva");
    }

    [Fact]
    public void Showcase_puts_local_news_then_events_then_parent_items()
    {
        var news = new[]
        {
            Card("Yerel Haber 1", "/haberler/1"),
            Card("Yerel Haber 2", "/haberler/2"),
        };
        var events = new[] { Card("Yerel Etkinlik", "/etkinlikler/1") };
        var parent = Enumerable.Range(1, 8)
            .Select(i => Item($"GM Haber {i}", $"https://ulkuocaklari.org.tr/blog/i/haber-{i}"))
            .Append(Item("GM Turnuva", "https://ulkuocaklari.org.tr/blog/i/turnuva", ParentSiteItemKind.Event))
            .ToList();

        var slides = HomeSlotComposer.Showcase(news, events, parent, HomeSlotComposer.ShowcaseSlotCount);

        slides.Should().HaveCount(8);
        slides.Select(card => card.Title).Take(3).Should().Equal("Yerel Haber 1", "Yerel Haber 2", "Yerel Etkinlik");
        slides[3].Title.Should().Be("GM Haber 1");
        slides[3].Badge.Should().Be("Haber");
        slides.Select(card => card.Title).Should().NotContain("GM Turnuva");
    }

    [Fact]
    public void Showcase_keeps_events_when_local_news_would_fill_every_slot()
    {
        var news = Enumerable.Range(1, 8).Select(i => Card($"Haber {i}", $"/haberler/{i}")).ToList();
        var events = Enumerable.Range(1, 3).Select(i => Card($"Etkinlik {i}", $"/etkinlikler/{i}")).ToList();

        var slides = HomeSlotComposer.Showcase(news, events, [Item("GM Haber", "https://ulkuocaklari.org.tr/blog/i/gm")], 8);

        slides.Should().HaveCount(8);
        slides.Take(5).Select(card => card.Title).Should().Equal("Haber 1", "Haber 2", "Haber 3", "Haber 4", "Haber 5");
        slides.Skip(5).Select(card => card.Title).Should().Equal("Etkinlik 1", "Etkinlik 2", "Etkinlik 3");
    }

    [Fact]
    public void Showcase_is_empty_without_local_or_parent_items()
    {
        HomeSlotComposer.Showcase([], [], [], HomeSlotComposer.ShowcaseSlotCount).Should().BeEmpty();
    }

    [Fact]
    public void Showcase_skips_a_parent_url_already_in_the_local_slides()
    {
        var news = new[]
        {
            new HomeFeedCardDto("Yerel", "özet", null, "Yerel", null, null, "https://ulkuocaklari.org.tr/blog/i/haber-1", "Haber"),
        };

        var slides = HomeSlotComposer.Showcase(
            news,
            [],
            [Item("Ayni", "https://ulkuocaklari.org.tr/blog/i/haber-1"), Item("GM Haber 2", "https://ulkuocaklari.org.tr/blog/i/haber-2")],
            8);

        slides.Select(card => card.Title).Should().Equal("Yerel", "GM Haber 2");
        slides[1].Badge.Should().Be("Haber");
    }

    [Fact]
    public void Hub_merge_puts_admin_links_first_and_skips_the_same_url()
    {
        var admin = new[]
        {
            new ParentNewsCardDto(3, "Elle Eklenen GM", "özet", "https://ulkuocaklari.org.tr/blog/i/elle/", new DateOnly(2026, 11, 1), null),
        };
        var fetched = new[]
        {
            Item("Ayni Link", "https://UlkuOcaklari.org.tr/blog/i/elle"),
            Item("GM Haber 1", "https://ulkuocaklari.org.tr/blog/i/haber-1"),
        };

        var merged = HomeSlotComposer.MergeHubNews(admin, fetched);

        merged.Select(card => card.Title).Should().Equal("Elle Eklenen GM", "GM Haber 1");
    }

    [Fact]
    public void Magazine_feed_reads_issue_cards_and_skips_unsafe_rows()
    {
        const string json = """
            {"ok":true,"html":"<article class=\"yp-card\"><a class=\"openPdf\" data-type=\"dergi\" data-loadr=\"20260814023752-kapak.pdf\" href=\"javascript:void(0);\"><img src=\"https://ulkuocaklari.org.tr/uploads/dergiler/haziran.jpg\" alt=\"Haziran 2026\"></a><span class=\"yp-card-title\">Haziran 2026</span></article><article class=\"yp-card\"><a data-type=\"dergi\" data-loadr=\"eski.pdf\" href=\"javascript:void(0);\"><img src=\"https://ulkuocaklari.org.tr/uploads/dergiler/aralik.jpg\"></a><span class=\"yp-card-title\">Aralik 2020</span></article><article class=\"yp-card\"><a data-type=\"dergi\" data-loadr=\"subat.pdf\" href=\"javascript:void(0);\"><img src=\"https://evil.example/uploads/dergiler/x.jpg\"></a><span class=\"yp-card-title\">Şubat 2026</span></article><article class=\"yp-card\"><a data-type=\"dergi\" data-loadr=\"../gizli.pdf\" href=\"javascript:void(0);\"></a><span class=\"yp-card-title\">Mart 2024</span></article><article class=\"yp-card\"><a data-type=\"yayin\" data-loadr=\"rapor.pdf\" href=\"javascript:void(0);\"></a><span class=\"yp-card-title\">Nisan 2024</span></article><article class=\"yp-card\"><a data-type=\"dergi\" data-loadr=\"ozel.pdf\" href=\"javascript:void(0);\"></a><span class=\"yp-card-title\">Özel Sayı</span></article><article class=\"yp-card\"><a data-type=\"dergi\" data-loadr=\"20260814023752-kapak.pdf\" href=\"javascript:void(0);\"></a><span class=\"yp-card-title\">Haziran 2026</span></article>"}
            """;

        var items = ParentSiteListingParser.ParseMagazineFeed(json, "https://ulkuocaklari.org.tr/dergi_sayilar?page=1");

        items.Select(item => item.Title).Should().Equal("Haziran 2026", "Aralik 2020", "Şubat 2026");
        items[0].IssueDate.Should().Be(new DateOnly(2026, 6, 1));
        items[1].IssueDate.Should().Be(new DateOnly(2020, 12, 1));
        items[2].IssueDate.Should().Be(new DateOnly(2026, 2, 1));
        items[0].ExternalUrl.Should().Be("https://ulkuocaklari.org.tr/uploads/dergiler/20260814023752-kapak.pdf");
        items[0].CoverUrl.Should().Be("https://ulkuocaklari.org.tr/uploads/dergiler/haziran.jpg");
        items[2].CoverUrl.Should().BeNull();
        ParentSiteListingParser.ParseMagazineFeed("<html><title>Ülkü Ocakları</title></html>", "https://ulkuocaklari.org.tr/dergi_sayilar")
            .Should().BeEmpty();
        ParentSiteListingParser.ParseMagazineFeed("{\"ok\":false,\"html\":\"<article></article>\"}", "https://ulkuocaklari.org.tr/dergi_sayilar")
            .Should().BeEmpty();
    }

    [Fact]
    public void Video_gallery_reads_youtube_ids_from_the_same_card_list_as_news()
    {
        const string html = """
            <div class="blogs-item">
              <a target="_blank" href="https://youtube.com/shorts/7o0k4pht1XI?si=abc">
                <div class="blogs-img" style="background:url(https://i.ytimg.com/vi/7o0k4pht1XI/hqdefault.jpg);"></div>
              </a>
              <h5><a href="https://youtube.com/shorts/7o0k4pht1XI?si=abc">Kısa video</a></h5>
            </div>
            <div class="blogs-item">
              <a href="https://youtu.be/ZSNrQ4c0oqc?si=abc"></a>
              <h5>Teknocak</h5>
            </div>
            <div class="blogs-item">
              <a href="https://www.youtube.com/watch?v=D6qe1RP-LkI"></a>
              <h5>Kurultay</h5>
            </div>
            <div class="blogs-item">
              <a href="https://www.youtube.com/watch?v=https://youtube.com/shorts/ImUK539LVqw?si=abc"></a>
              <h5>Bozuk kısa</h5>
            </div>
            <div class="blogs-item">
              <a href="https://youtu.be/ZSNrQ4c0oqc"></a>
              <h5>Aynı video</h5>
            </div>
            <div class="blogs-item">
              <a href="https://ulkuocaklari.org.tr/blog/i/haber"></a>
              <h5>Haber kartı</h5>
            </div>
            """;

        var items = ParentSiteListingParser.ParseVideoGalleryHtml(html);

        items.Select(item => item.YouTubeVideoId).Should().Equal("7o0k4pht1XI", "ZSNrQ4c0oqc", "D6qe1RP-LkI", "ImUK539LVqw");
        items[0].Title.Should().Be("Kısa video");
        items[3].Title.Should().Be("Bozuk kısa");
    }

    [Fact]
    public void Hub_magazines_and_videos_keep_admin_rows_ahead_of_the_parent_list()
    {
        var magazines = HomeSlotComposer.MergeHubMagazines(
            [new MagazineCardDto(4, "Panel Dergisi", new DateOnly(2026, 6, 1), "https://ulkuocaklari.org.tr/uploads/dergiler/haziran.pdf", null, "Panel")],
            [
                new ParentSiteMagazine("Haziran 2026", "https://ulkuocaklari.org.tr/uploads/dergiler/haziran.pdf", null, new DateOnly(2026, 6, 1)),
                new ParentSiteMagazine("Mayıs 2026", "https://ulkuocaklari.org.tr/uploads/dergiler/mayis.pdf", "https://ulkuocaklari.org.tr/uploads/dergiler/mayis.jpg", new DateOnly(2026, 5, 1)),
            ]);
        magazines.Select(item => item.Title).Should().Equal("Panel Dergisi", "Mayıs 2026");

        var videos = HomeSlotComposer.MergeHubVideos(
            [new VideoListItemDto(2, "Panel Video", "abcdefghijk", VideoSource.OcakTV, new DateOnly(2026, 11, 1), true)],
            [new ParentSiteVideo("Aynı", "abcdefghijk"), new ParentSiteVideo("Kurultay", "qwertyuiopa")]);
        videos.Select(item => item.Title).Should().Equal("Panel Video", "Kurultay");
        videos[0].Id.Should().Be(2);
        videos[1].Id.Should().Be(0);
        videos[1].Source.Should().Be(VideoSource.OcakTV);
    }

    [Fact]
    public async Task Hub_extras_read_the_magazine_endpoint_and_video_gallery()
    {
        var handler = new ParentPageHandler();
        handler.Pages["https://ulkuocaklari.org.tr/dergi_sayilar"] = """
            {"ok":true,"html":"<article class=\"yp-card\"><a data-type=\"dergi\" data-loadr=\"haziran.pdf\" href=\"javascript:void(0);\"><img src=\"https://ulkuocaklari.org.tr/uploads/dergiler/haziran.jpg\"></a><span class=\"yp-card-title\">Haziran 2026</span></article>"}
            """;
        handler.Pages["https://ulkuocaklari.org.tr/video_galeri"] = """
            <div class="blogs-item"><a href="https://youtu.be/ZSNrQ4c0oqc"></a><h5>Teknocak</h5></div>
            """;
        handler.Pages["https://ulkuocaklari.org.tr/blog"] = """
            <div class="blogs-item"><a href="https://ulkuocaklari.org.tr/blog/i/haber"></a><h5>Haber</h5></div>
            """;

        var feed = new ParentSiteFeed(
            new ParentClientFactory(handler),
            new MemoryCache(new MemoryCacheOptions()),
            Options.Create(new ParentSiteOptions { Enabled = true, Origins = ["https://ulkuocaklari.org.tr"] }),
            NullLogger<ParentSiteFeed>.Instance);

        var extras = await feed.GetHubExtrasAsync();

        extras.Magazines.Should().ContainSingle();
        extras.Magazines[0].Title.Should().Be("Haziran 2026");
        extras.Videos.Should().ContainSingle();
        extras.Videos[0].YouTubeVideoId.Should().Be("ZSNrQ4c0oqc");
        extras.VideoGalleryUrl.Should().Be("https://ulkuocaklari.org.tr/video_galeri");
        handler.Requests.Should().Contain("https://ulkuocaklari.org.tr/dergi_sayilar");
        handler.Requests.Should().Contain("https://ulkuocaklari.org.tr/video_galeri");
        handler.Requests.Should().NotContain("https://ulkuocaklari.org.tr/blog");

        handler.Requests.Clear();
        var news = await feed.GetAsync();
        news.Items.Should().ContainSingle();
        handler.Requests.Should().NotContain("https://ulkuocaklari.org.tr/dergi_sayilar");
        handler.Requests.Should().NotContain("https://ulkuocaklari.org.tr/video_galeri");
    }

    [Fact]
    public async Task Hub_extras_use_the_next_origin_when_the_first_has_no_list()
    {
        var handler = new ParentPageHandler();
        handler.Pages["https://ulkuocaklari.gov.tr/dergi_sayilar"] = """
            {"ok":true,"html":"<article class=\"yp-card\"><a data-type=\"dergi\" data-loadr=\"ocak.pdf\" href=\"javascript:void(0);\"></a><span class=\"yp-card-title\">Ocak 2021</span></article>"}
            """;

        var feed = new ParentSiteFeed(
            new ParentClientFactory(handler),
            new MemoryCache(new MemoryCacheOptions()),
            Options.Create(new ParentSiteOptions
            {
                Enabled = true,
                Origins = ["https://ulkuocaklari.org.tr", "https://ulkuocaklari.gov.tr"],
            }),
            NullLogger<ParentSiteFeed>.Instance);

        var extras = await feed.GetHubExtrasAsync();

        extras.Magazines.Select(item => item.Title).Should().Equal("Ocak 2021");
        extras.Magazines[0].ExternalUrl.Should().Be("https://ulkuocaklari.gov.tr/uploads/dergiler/ocak.pdf");
        extras.Videos.Should().BeEmpty();
        extras.VideoGalleryUrl.Should().BeNull();
    }

    [Fact]
    public async Task Disabled_hub_extras_do_not_call_the_parent_site()
    {
        var handler = new ParentPageHandler();
        var feed = new ParentSiteFeed(
            new ParentClientFactory(handler),
            new MemoryCache(new MemoryCacheOptions()),
            Options.Create(new ParentSiteOptions { Enabled = false, Origins = ["https://ulkuocaklari.org.tr"] }),
            NullLogger<ParentSiteFeed>.Instance);

        var extras = await feed.GetHubExtrasAsync();

        extras.Magazines.Should().BeEmpty();
        extras.Videos.Should().BeEmpty();
        extras.VideoGalleryUrl.Should().BeNull();
        handler.Requests.Should().BeEmpty();
    }

    private static ParentSiteItem Item(string title, string url, ParentSiteItemKind kind = ParentSiteItemKind.News) =>
        new(title, "özet", null, url, new DateOnly(2026, 11, 17), kind);

    private sealed class ParentClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class ParentPageHandler : HttpMessageHandler
    {
        public Dictionary<string, string> Pages { get; } = new(StringComparer.OrdinalIgnoreCase);

        public List<string> Requests { get; } = [];

        // true iken her istek, konteyner açılışındaki DNS hatası gibi bağlantı hatası verir.
        public bool Down { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.GetLeftPart(UriPartial.Path).TrimEnd('/');
            Requests.Add(url);
            if (Down)
            {
                throw new HttpRequestException("Name or service not known (ulkuocaklari.org.tr:443)");
            }

            if (!Pages.TryGetValue(url, out var body))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                RequestMessage = request,
                Content = new StringContent(body, Encoding.UTF8, "text/html"),
            });
        }
    }

    private static HomeFeedCardDto Card(string title, string path) =>
        new(title, null, null, title, null, path, null, null);
}
