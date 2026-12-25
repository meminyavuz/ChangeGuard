using System.Net;
using System.Net.Http.Json;

namespace ChangeGuard.IdentityService.IntegrationTests;

public class RegisterTests(IdentityApiFactory factory) : IClassFixture<IdentityApiFactory>
{
    private const string Password = "Test123!";
    private readonly HttpClient _client = factory.CreateClient();

    private Task<HttpResponseMessage> Register(string? email) =>
        _client.PostAsJsonAsync("/api/auth/register", new { email });

    private async Task<HttpStatusCode> Confirm(string? code, string? password = Password) =>
        (await _client.PostAsJsonAsync("/api/auth/confirm", new { code, password })).StatusCode;

    private async Task<HttpStatusCode> Login(string email, string password = Password) =>
        (await _client.PostAsJsonAsync("/api/auth/login", new { email, password })).StatusCode;

    private async Task<string> RequestCode(string email)
    {
        Assert.Equal(HttpStatusCode.Accepted, (await Register(email)).StatusCode);
        return factory.Emails.To(email)[^1].Code!;
    }

    [Fact]
    public async Task Account_exists_only_after_the_code_is_confirmed()
    {
        var code = await RequestCode("new@example.com");
        Assert.Equal(HttpStatusCode.Unauthorized, await Login("new@example.com"));

        Assert.Equal(HttpStatusCode.Created, await Confirm(code));
        Assert.Equal(HttpStatusCode.OK, await Login("new@example.com"));

        // The code works once.
        Assert.Equal(HttpStatusCode.BadRequest, await Confirm(code, "Other123!"));
        Assert.Equal(HttpStatusCode.Unauthorized, await Login("new@example.com", "Other123!"));
    }

    [Fact]
    public async Task Answer_does_not_reveal_whether_an_account_exists()
    {
        await factory.CreateAccountAsync("known@example.com", Password);

        var known = await Register("KNOWN@example.com");
        var unknown = await Register("unknown@example.com");

        Assert.Equal(HttpStatusCode.Accepted, known.StatusCode);
        Assert.Equal(unknown.StatusCode, known.StatusCode);
        Assert.Equal(await unknown.Content.ReadAsStringAsync(), await known.Content.ReadAsStringAsync());
        // Only the owner of the mailbox learns it.
        var email = factory.Emails.To("known@example.com")[^1];
        Assert.Null(email.Code);
        Assert.Contains("zaten bir ChangeGuard hesabı var", email.Text);
    }

    [Fact]
    public async Task Every_recent_code_works_until_one_is_used()
    {
        // Somebody else asking for codes must not make the code of the owner useless.
        var first = await RequestCode("twice@example.com");
        var second = await RequestCode("twice@example.com");
        Assert.NotEqual(first, second);

        Assert.Equal(HttpStatusCode.Created, await Confirm(first));
        Assert.Equal(HttpStatusCode.BadRequest, await Confirm(second, "Other123!"));
        Assert.Equal(HttpStatusCode.OK, await Login("twice@example.com"));
    }

    [Fact]
    public async Task Simultaneous_confirmations_create_one_account()
    {
        var first = await RequestCode("race@example.com");
        var second = await RequestCode("race@example.com");

        var results = await Task.WhenAll(Confirm(first), Confirm(second), Confirm(first));

        Assert.Single(results, HttpStatusCode.Created);
        Assert.Equal(2, results.Count(r => r == HttpStatusCode.BadRequest));
    }

    [Fact]
    public async Task Code_expires_after_a_day()
    {
        var code = await RequestCode("late@example.com");
        await factory.Database.ExecuteAsAdminAsync(
            """UPDATE "RegistrationRequests" SET "CreatedAt" = "CreatedAt" - interval '25 hours' WHERE "Email" = 'late@example.com' """);

        Assert.Equal(HttpStatusCode.BadRequest, await Confirm(code));
        Assert.Equal(HttpStatusCode.Unauthorized, await Login("late@example.com"));
    }

    [Fact]
    public async Task Rejected_password_does_not_use_up_the_code()
    {
        var code = await RequestCode("weak@example.com");

        Assert.Equal(HttpStatusCode.BadRequest, await Confirm(code, "123"));
        Assert.Equal(HttpStatusCode.BadRequest, await Confirm(code, null));
        Assert.Equal(HttpStatusCode.Created, await Confirm(code));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public async Task Wrong_code_returns_bad_request(string? code) =>
        Assert.Equal(HttpStatusCode.BadRequest, await Confirm(code));

    [Fact]
    public async Task One_address_gets_at_most_five_emails_an_hour()
    {
        for (var i = 0; i < 7; i++)
        {
            Assert.Equal(HttpStatusCode.Accepted, (await Register("flood@example.com")).StatusCode);
        }

        Assert.Equal(5, factory.Emails.To("flood@example.com").Length);
    }

    [Fact]
    public async Task Code_is_not_stored_in_readable_form()
    {
        var code = await RequestCode("hashed@example.com");

        var error = await Record.ExceptionAsync(() => factory.Database.ExecuteAsAdminAsync(
            $"""
            DO $$ BEGIN
                IF EXISTS (SELECT FROM "RegistrationRequests" r WHERE r::text LIKE '%{code}%') THEN RAISE 'readable'; END IF;
            END $$
            """));
        Assert.Null(error);
    }

    [Fact]
    public async Task Undelivered_email_returns_service_unavailable_and_leaves_nothing_behind()
    {
        for (var i = 0; i < 7; i++)
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await Register("undeliverable@example.com")).StatusCode);
        }
    }

    [Fact]
    public async Task Email_with_apostrophe_is_accepted() =>
        await factory.CreateAccountAsync("o'brien@example.com", Password);

    [Theory]
    [InlineData(null)]
    [InlineData("not-an-email")]
    [InlineData("a@example.com, b@example.com")]
    [InlineData("a@example.com\r\nBcc: b@example.com")]
    public async Task Invalid_email_returns_bad_request(string? email) =>
        Assert.Equal(HttpStatusCode.BadRequest, (await Register(email)).StatusCode);
}
