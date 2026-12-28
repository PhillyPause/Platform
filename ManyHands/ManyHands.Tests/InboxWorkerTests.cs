using System.Net;
using System.Text;
using System.Text.Json;
using ManyHands.Core;
using ManyHands.Data;
using ManyHands.Data.Email;
using ManyHands.Data.Workers;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace ManyHands.Tests;

/// <summary>Fetching mail from the provider, whose answers here are in the shape its API documents.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class InboxWorkerTests(DatabaseFixture db)
{
    private const string Mailbox = "partners@example.test";

    private readonly FakeProvider _provider = new();

    private CrmEmailRepository Emails => new(db.DataSource);

    /// <summary>What Resend holds: received mail, newest first, and what became of sent mail.</summary>
    private sealed class FakeProvider : HttpMessageHandler
    {
        public List<(string Id, object Mail)> Received { get; } = [];
        public List<object> Sent { get; } = [];
        public HashSet<string> Broken { get; } = [];
        public List<string> Asked { get; } = [];
        public int PageSize { get; set; } = 100;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.PathAndQuery;
            Asked.Add(path);
            return Task.FromResult(Answer(path, request.RequestUri));
        }

        private HttpResponseMessage Answer(string path, Uri uri)
        {
            if (path.StartsWith("/emails/receiving?", StringComparison.Ordinal))
            {
                var after = System.Web.HttpUtility.ParseQueryString(uri.Query)["after"];
                var from = after is null ? 0 : Received.FindIndex(r => r.Id == after) + 1;
                return Json(new
                {
                    @object = "list", has_more = from + PageSize < Received.Count,
                    data = Received.Skip(from).Take(PageSize).Select(r => new { id = r.Id })
                });
            }

            if (path.StartsWith("/emails?", StringComparison.Ordinal)) return Json(new { @object = "list", has_more = false, data = Sent });

            var id = path.Split('/')[^1];
            if (Broken.Contains(id)) return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            return Received.FirstOrDefault(r => r.Id == id) is { Mail: { } mail } ? Json(mail) : new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage Json(object body) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
        };

        /// <summary>Puts a message at the top of the list, where the newest goes.</summary>
        public string Add(string from, string subject = "Hello", string? text = "Hi.", string? html = null,
            Dictionary<string, string>? headers = null, string dmarc = "pass", object[]? attachments = null)
        {
            var id = Guid.NewGuid().ToString();
            Received.Insert(0, (id, new
            {
                @object = "email", id, to = new[] { Mailbox }, from, created_at = "2026-12-28T15:04:05.123456+00:00", subject, html, text,
                headers = headers ?? [], bcc = Array.Empty<string>(), cc = Array.Empty<string>(), reply_to = Array.Empty<string>(),
                received_for = new[] { Mailbox }, message_id = $"<{id}@mail.example.test>",
                authentication = new { spf = "pass", dkim = "pass", dmarc }, attachments = attachments ?? []
            }));
            return id;
        }
    }

    private InboxWorker Worker()
    {
        var options = Options.Create(new EmailOptions { Provider = "resend", OutreachAddress = Mailbox, InboundApiKey = "test-only" });
        var outreach = new OutreachEmail(
            Emails, new CrmRepository(db.DataSource), new PartnerRepository(db.DataSource), new VolunteerRepository(db.DataSource),
            new OutboxRepository(db.DataSource), new RecordingEmailSender(), options, NullLogger<OutreachEmail>.Instance);
        var http = new HttpClient(_provider) { BaseAddress = new Uri("https://api.example.test/") };
        return new InboxWorker(new ResendInbox(http), Emails, outreach, NullLogger<InboxWorker>.Instance);
    }

    private async Task<CrmEmail?> TakenInAsync(string providerId) =>
        await Emails.GetByMessageIdAsync($"<{providerId}@mail.example.test>");

    [Fact]
    public async Task New_mail_comes_in_once()
    {
        var id = _provider.Add("jamie@elsewhere.test", headers: new() { ["from"] = "Jamie Lee <jamie@elsewhere.test>" });
        var worker = Worker();

        await worker.CheckAsync();
        await worker.CheckAsync();
        await Worker().CheckAsync();

        var mail = await TakenInAsync(id);
        Assert.Equal("Jamie Lee <jamie@elsewhere.test>", mail!.FromAddress);
        Assert.Equal((id, "Hi.", EmailDirection.Inbound), (mail.ProviderMessageId, mail.BodyText, mail.Direction));
        Assert.Equal(new DateTimeOffset(2026, 12, 28, 15, 4, 5, TimeSpan.Zero), mail.OccurredAt, TimeSpan.FromSeconds(1));
        Assert.Single(_provider.Asked, path => path == $"/emails/receiving/{id}");
    }

    [Fact]
    public async Task A_backlog_is_read_to_its_end_and_no_further()
    {
        _provider.PageSize = 2;
        var ids = Enumerable.Range(0, 5).Select(_ => _provider.Add("jamie@elsewhere.test")).ToList();

        await Worker().CheckAsync();
        foreach (var id in ids) Assert.NotNull(await TakenInAsync(id));

        _provider.Asked.Clear();
        await Worker().CheckAsync();
        Assert.Single(_provider.Asked, path => path.StartsWith("/emails/receiving"));
    }

    [Fact]
    public async Task One_message_that_cannot_be_read_holds_up_no_other_and_is_tried_again()
    {
        var broken = _provider.Add("jamie@elsewhere.test");
        var fine = _provider.Add("jamie@elsewhere.test");
        _provider.Broken.Add(broken);
        var worker = Worker();

        await worker.CheckAsync();
        Assert.NotNull(await TakenInAsync(fine));
        Assert.Null(await TakenInAsync(broken));

        _provider.Broken.Clear();
        await worker.CheckAsync();
        Assert.NotNull(await TakenInAsync(broken));
    }

    [Fact]
    public async Task A_message_that_is_only_html_is_kept_as_words_and_its_files_are_named()
    {
        var id = _provider.Add("jamie@elsewhere.test", text: null, html: "<p>See the <b>flyer</b>.</p>",
            attachments: [new { filename = "flyer.pdf", content_disposition = "attachment" }, new { filename = "logo.png", content_disposition = "inline" }]);

        await Worker().CheckAsync();

        Assert.Equal("See the flyer.\n\n(Attached, and not kept here: flyer.pdf)", (await TakenInAsync(id))!.BodyText);
    }

    [Theory]
    [InlineData("auto-submitted", "auto-replied", "Re: Hello", true)]
    [InlineData("Auto-Submitted", "no", "Re: Hello", false)]
    [InlineData("precedence", "bulk", "Re: Hello", true)]
    [InlineData("x-autoreply", "yes", "Re: Hello", true)]
    [InlineData("x-mailer", "Something", "Out of Office: back Monday", true)]
    [InlineData("x-mailer", "Something", "Re: Hello", false)]
    public async Task A_note_nobody_wrote_is_told_from_an_answer(string header, string value, string subject, bool automatic)
    {
        var id = _provider.Add("jamie@elsewhere.test", subject, headers: new() { [header] = value });
        var http = new HttpClient(_provider) { BaseAddress = new Uri("https://api.example.test/") };

        Assert.Equal(automatic, (await new ResendInbox(http).GetReceivedAsync(id))!.IsAutomatic);
    }

    [Fact]
    public async Task Mail_that_fails_its_domains_checks_says_so()
    {
        var id = _provider.Add("jamie@elsewhere.test", dmarc: "fail");
        var http = new HttpClient(_provider) { BaseAddress = new Uri("https://api.example.test/") };

        Assert.True((await new ResendInbox(http).GetReceivedAsync(id))!.FailsChecks);
    }

    [Fact]
    public async Task What_bounced_is_marked_and_what_arrived_is_not()
    {
        async Task<(Guid Id, string ProviderId)> SentAsync()
        {
            var providerId = Guid.NewGuid().ToString();
            var row = await Emails.RecordAsync(new CrmEmail(
                Guid.Empty, EmailDirection.Outbound, null, null, null, Mailbox, TestData.NewEmail(), "Hello", "Hi.", $"<{providerId}@example.test>",
                null, Guid.NewGuid(), EmailStatus.Sent, providerId, null, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, false));
            return (row.Id, providerId);
        }

        var bounced = await SentAsync();
        var delivered = await SentAsync();
        _provider.Sent.Add(new { id = bounced.ProviderId, last_event = "bounced", created_at = "2026-04-03 22:13:42.674981+00" });
        _provider.Sent.Add(new { id = delivered.ProviderId, last_event = "delivered", created_at = "2026-04-03 22:13:42.674981+00" });

        await Worker().CheckAsync();

        Assert.Equal(EmailStatus.Failed, (await Emails.GetAsync(bounced.Id))!.Status);
        Assert.Equal(EmailStatus.Sent, (await Emails.GetAsync(delivered.Id))!.Status);
    }
}
