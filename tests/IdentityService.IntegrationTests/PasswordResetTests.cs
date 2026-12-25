using System.Net;
using System.Net.Http.Json;
using ChangeGuard.IdentityService.Infrastructure.Persistence;
using ChangeGuard.Testing;

namespace ChangeGuard.IdentityService.IntegrationTests;

public class PasswordResetTests(IdentityApiFactory factory) : IClassFixture<IdentityApiFactory>
{
    private const string OldPassword = "Test123!";
    private const string NewPassword = "Changed123!";
    private readonly HttpClient _client = factory.CreateClient();

    private Task<HttpResponseMessage> Forgot(string? email) =>
        _client.PostAsJsonAsync("/api/auth/forgot-password", new { email });

    private async Task<HttpStatusCode> Reset(string? code, string? password = NewPassword) =>
        (await _client.PostAsJsonAsync("/api/auth/reset-password", new { code, password })).StatusCode;

    private async Task<HttpStatusCode> Login(string email, string password) =>
        (await _client.PostAsJsonAsync("/api/auth/login", new { email, password })).StatusCode;

    private async Task<string> RequestCode(string email)
    {
        Assert.Equal(HttpStatusCode.Accepted, (await Forgot(email)).StatusCode);
        return factory.Emails.To(email)[^1].Code!;
    }

    [Fact]
    public async Task Code_from_the_email_changes_the_password_once()
    {
        var id = await factory.CreateAccountAsync("forgot@example.com", OldPassword);
        var code = await RequestCode("forgot@example.com");
        Assert.Equal(HttpStatusCode.OK, await Login("forgot@example.com", OldPassword));

        Assert.Equal(HttpStatusCode.NoContent, await Reset(code));

        Assert.Equal(HttpStatusCode.Unauthorized, await Login("forgot@example.com", OldPassword));
        Assert.Equal(HttpStatusCode.OK, await Login("forgot@example.com", NewPassword));
        Assert.Equal(HttpStatusCode.BadRequest, await Reset(code, "Other123!"));

        var notice = factory.Emails.To("forgot@example.com")[^1];
        Assert.Equal("ChangeGuard şifren değişti", notice.Subject);
        Assert.Null(notice.Code);

        var sent = Assert.Single(await factory.Services.OutboxEventsAsync<IdentityDbContext>(id));
        Assert.Equal(("password.reset", "forgot@example.com"), (sent.Type, sent.ActorName));
        Assert.Equal("forgot@example.com", sent.Text("userEmail"));
        Assert.DoesNotContain(NewPassword, sent.Body.GetRawText());
        Assert.DoesNotContain(code, sent.Body.GetRawText());
    }

    [Fact]
    public async Task Answer_does_not_reveal_whether_an_account_exists()
    {
        await factory.CreateAccountAsync("known@example.com", OldPassword);

        var known = await Forgot("KNOWN@example.com");
        var unknown = await Forgot("unknown@example.com");

        Assert.Equal(HttpStatusCode.Accepted, known.StatusCode);
        Assert.Equal(unknown.StatusCode, known.StatusCode);
        Assert.Equal(await unknown.Content.ReadAsStringAsync(), await known.Content.ReadAsStringAsync());
        // Only the owner of the mailbox learns it.
        var email = Assert.Single(factory.Emails.To("unknown@example.com"));
        Assert.Null(email.Code);
        Assert.Contains("ChangeGuard hesabı yok", email.Text);
    }

    [Fact]
    public async Task Code_goes_to_the_address_of_the_account_and_not_to_one_that_looks_like_it()
    {
        // The Kelvin sign is another character than K, but it is normalized to K.
        const string lookalike = "\u212Aelvin@example.com";
        await factory.CreateAccountAsync("kelvin@example.com", OldPassword);

        await Forgot(lookalike);

        Assert.Empty(factory.Emails.To(lookalike));
        Assert.Equal(HttpStatusCode.NoContent, await Reset(factory.Emails.To("kelvin@example.com")[^1].Code));
    }

    [Fact]
    public async Task Reset_unlocks_the_account()
    {
        await factory.CreateAccountAsync("locked@example.com", OldPassword);
        for (var i = 0; i < 5; i++)
        {
            await Login("locked@example.com", "Wrong123!");
        }

        Assert.Equal(HttpStatusCode.Unauthorized, await Login("locked@example.com", OldPassword));

        Assert.Equal(HttpStatusCode.NoContent, await Reset(await RequestCode("locked@example.com")));

        Assert.Equal(HttpStatusCode.OK, await Login("locked@example.com", NewPassword));
    }

    [Fact]
    public async Task Every_recent_code_works_until_one_is_used()
    {
        // Somebody else asking for codes must not make the code of the owner useless.
        await factory.CreateAccountAsync("twice@example.com", OldPassword);
        var first = await RequestCode("twice@example.com");
        var second = await RequestCode("twice@example.com");
        Assert.NotEqual(first, second);

        Assert.Equal(HttpStatusCode.NoContent, await Reset(first));
        Assert.Equal(HttpStatusCode.BadRequest, await Reset(second, "Other123!"));
        Assert.Equal(HttpStatusCode.OK, await Login("twice@example.com", NewPassword));
    }

    [Fact]
    public async Task Only_one_of_simultaneous_resets_succeeds()
    {
        await factory.CreateAccountAsync("race@example.com", OldPassword);
        var first = await RequestCode("race@example.com");
        var second = await RequestCode("race@example.com");

        var results = await Task.WhenAll(Reset(first), Reset(second), Reset(first), Reset(second));

        Assert.Single(results, HttpStatusCode.NoContent);
        Assert.Equal(3, results.Count(r => r == HttpStatusCode.BadRequest));
    }

    [Fact]
    public async Task Code_expires_after_an_hour()
    {
        await factory.CreateAccountAsync("late@example.com", OldPassword);
        var code = await RequestCode("late@example.com");
        await factory.Database.ExecuteAsAdminAsync(
            """UPDATE "PasswordResetRequests" SET "CreatedAt" = "CreatedAt" - interval '61 minutes' WHERE "NormalizedEmail" = 'LATE@EXAMPLE.COM' """);

        Assert.Equal(HttpStatusCode.BadRequest, await Reset(code));
        Assert.Equal(HttpStatusCode.OK, await Login("late@example.com", OldPassword));
    }

    [Fact]
    public async Task Rejected_password_changes_nothing_and_does_not_use_up_the_code()
    {
        await factory.CreateAccountAsync("weak@example.com", OldPassword);
        var code = await RequestCode("weak@example.com");

        Assert.Equal(HttpStatusCode.BadRequest, await Reset(code, "123"));
        Assert.Equal(HttpStatusCode.BadRequest, await Reset(code, null));
        Assert.Equal(HttpStatusCode.OK, await Login("weak@example.com", OldPassword));
        Assert.Equal(HttpStatusCode.NoContent, await Reset(code));
    }

    [Fact]
    public async Task Registration_code_does_not_reset_a_password_and_the_other_way_around()
    {
        await _client.PostAsJsonAsync("/api/auth/register", new { email = "mixed@example.com" });
        Assert.Equal(HttpStatusCode.BadRequest, await Reset(factory.Emails.To("mixed@example.com")[^1].Code));

        await factory.CreateAccountAsync("mixed@example.com", OldPassword);
        var confirmed = await _client.PostAsJsonAsync(
            "/api/auth/confirm", new { code = await RequestCode("mixed@example.com"), password = NewPassword });
        Assert.Equal(HttpStatusCode.BadRequest, confirmed.StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public async Task Wrong_code_returns_bad_request(string? code) =>
        Assert.Equal(HttpStatusCode.BadRequest, await Reset(code));

    [Fact]
    public async Task One_address_gets_at_most_five_emails_an_hour()
    {
        for (var i = 0; i < 7; i++)
        {
            Assert.Equal(HttpStatusCode.Accepted, (await Forgot("flood@example.com")).StatusCode);
        }

        Assert.Equal(5, factory.Emails.To("flood@example.com").Length);
    }

    [Fact]
    public async Task Code_is_not_stored_in_readable_form()
    {
        await factory.CreateAccountAsync("hashed@example.com", OldPassword);
        var code = await RequestCode("hashed@example.com");

        var error = await Record.ExceptionAsync(() => factory.Database.ExecuteAsAdminAsync(
            $"""
            DO $$ BEGIN
                IF EXISTS (SELECT FROM "PasswordResetRequests" r WHERE r::text LIKE '%{code}%') THEN RAISE 'readable'; END IF;
            END $$
            """));
        Assert.Null(error);
    }

    [Fact]
    public async Task Undelivered_code_returns_service_unavailable_and_an_undelivered_notice_does_not()
    {
        await factory.CreateAccountAsync("outage@example.com", OldPassword);
        var code = await RequestCode("outage@example.com");
        factory.Emails.Down = true;
        try
        {
            // Attempts without an email do not count towards the limit.
            for (var i = 0; i < 7; i++)
            {
                Assert.Equal(HttpStatusCode.ServiceUnavailable, (await Forgot("outage@example.com")).StatusCode);
            }

            Assert.Equal(HttpStatusCode.NoContent, await Reset(code));
        }
        finally
        {
            factory.Emails.Down = false;
        }

        Assert.Equal(HttpStatusCode.OK, await Login("outage@example.com", NewPassword));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-an-email")]
    [InlineData("a@example.com, b@example.com")]
    public async Task Invalid_email_returns_bad_request(string? email) =>
        Assert.Equal(HttpStatusCode.BadRequest, (await Forgot(email)).StatusCode);
}
