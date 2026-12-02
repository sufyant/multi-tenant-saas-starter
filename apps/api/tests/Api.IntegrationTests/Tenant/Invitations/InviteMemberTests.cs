using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using ControlPlane.Application.Invitations.OpenSignUp;
using ControlPlane.Contracts.Invitations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Notifications.Application.Email;
using Npgsql;
using SharedKernel;
using Tenancy;
using Wolverine;

namespace Api.IntegrationTests.Tenant.Invitations;

// POST /v1/tenants/{tenantId}/invitations: an Owner or an Admin invites someone to the tenant by email (K1, K2). After the invitation
// commits, ControlPlane asks Clerk for the sign-up link of a person without an account, and Notifications then emails the link
// (docs/flows/invitations.md, section 1, "Invitation sign-up"). The daily limit is 2 here, so a test reaches it with three invitations.
public sealed class InviteMemberTests(Database database) : IAsyncLifetime
{
    private const int DailyLimit = 2;

    private readonly TestData _testData = new(database);

    private readonly TenantSummaries _summaries = new(database);

    private readonly AuditEntries _audit = new(database);

    // The clock starts at the real now, so the expiry that each invitation schedules comes after the run (section 9, rule 10).
    private readonly FakeTimeProvider _time = new(DateTimeOffset.FromUnixTimeSeconds(TimeProvider.System.GetUtcNow().ToUnixTimeSeconds()));

    private ApiFactory _api = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private SignUpInvitations SignUps => new(_api, _testData, database);

    public ValueTask InitializeAsync()
    {
        _api = new ApiFactory(
            database.ConnectionStringFor(DatabaseRoles.Application),
            time: _time,
            settings: new Dictionary<string, string?> { ["ControlPlane:Invitations:DailyLimitPerTenant"] = $"{DailyLimit}" });
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync() => await _api.DisposeAsync();

    [Theory]
    [InlineData("Owner")]
    [InlineData("Admin")]
    public async Task InviteMember_AsAnOwnerOrAnAdmin_CreatesAPendingInvitation(string inviterRole)
    {
        var tenant = await _testData.AddTenantAsync();
        var inviter = await _testData.AddMemberAsync(tenant.Id, await _testData.AddUserAsync(name: "Ada Lovelace"), role: inviterRole);
        var email = NewEmail();

        var invited = await _api.CreateClient(inviter).InviteMemberAsync(tenant.Id, email);

        invited.StatusCode.ShouldBe(HttpStatusCode.Created);
        var invitation = await invited.Content.ReadFromJsonAsync<JsonElement>(Cancellation);
        invitation.EnumerateObject().Select(field => field.Name)
            .ShouldBe(["id", "email", "role", "invitedBy", "invitedByName", "createdAt", "expiresAt", "state", "language"], ignoreOrder: true);
        invitation.GetProperty("state").GetString().ShouldBe("pending");
        invitation.GetProperty("invitedByName").ToString().ShouldBe("""{"name":"Ada Lovelace","deleted":false}""");
        invitation.GetProperty("email").GetString().ShouldBe(email);
        RoleAnswers.Of(invitation).ShouldBe(RoleAnswers.BuiltIn("member"));
        invitation.GetProperty("invitedBy").GetGuid().ShouldBe(await _testData.UserIdOfAsync(inviter));
        invitation.GetProperty("createdAt").GetDateTimeOffset().ShouldBe(_time.GetUtcNow());
        invitation.GetProperty("expiresAt").GetDateTimeOffset().ShouldBe(_time.GetUtcNow().AddDays(7));
        (await _testData.InvitationStatusOfAsync(invitation.GetProperty("id").GetGuid())).ShouldBe("Pending");
        await _summaries.ShouldMatchTheRowsAsync(tenant.Id);
    }

    // Decision 5 of step 20j: without a language, the invitation speaks the inviter's own, and its email does too.
    [Fact]
    public async Task InviteMember_WithoutALanguage_InvitesInTheInvitersLanguage()
    {
        var tenant = await _testData.AddTenantAsync();
        var inviter = await _testData.AddMemberAsync(tenant.Id, await _testData.AddUserAsync(name: "Ada Lovelace", language: "tr"), role: "Owner");
        var email = NewEmail();

        var invited = await _api.WaitingForMessagesAsync(() => _api.CreateClient(inviter).InviteMemberAsync(tenant.Id, email));

        invited.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await _testData.InvitationLanguageOfAsync(email)).ShouldBe("tr");
        _api.Email.Sent.Single(sent => sent.To == email).Subject.ShouldBe("Ada Lovelace sizi Acme Ltd kuruluşuna davet etti");
    }

    [Fact]
    public async Task InviteMember_WithALanguage_InvitesInIt()
    {
        var tenant = await _testData.AddTenantAsync();
        var inviter = await _testData.AddMemberAsync(tenant.Id, await _testData.AddUserAsync(name: "Ada Lovelace", language: "tr"), role: "Owner");
        var email = NewEmail();

        var invited = await _api.WaitingForMessagesAsync(() => _api.CreateClient(inviter).InviteMemberAsync(tenant.Id, email, language: "ar"));

        invited.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await _testData.InvitationLanguageOfAsync(email)).ShouldBe("ar");
        _api.Email.Sent.Single(sent => sent.To == email).Subject.ShouldBe("دعوة من Ada Lovelace إلى Acme Ltd");
    }

    // Step r14: the email names the inviter by the names they have at this moment, and writes the expiry in the inviter's time zone, with
    // its city and offset (Europe/Istanbul has kept UTC+3 since 2016). The exact date is the unit tests' (SendInvitationEmailHandlerTests).
    [Fact]
    public async Task InviteMember_AnInviterWithATimeZone_EmailsTheirNameTheRoleAndTheExpiryInTheirZone()
    {
        var tenant = await _testData.AddTenantAsync(name: "Northwind Traders");
        var inviter = await _testData.AddMemberAsync(
            tenant.Id, await _testData.AddUserAsync(name: "Ayşe Yılmaz", timeZone: "Europe/Istanbul"), role: "Owner");
        var email = NewEmail();

        await _api.WaitingForMessagesAsync(() => _api.CreateClient(inviter).InviteMemberAsync(tenant.Id, email, role: "admin"));

        var sent = _api.Email.Sent.Single(message => message.To == email);
        sent.Subject.ShouldBe("Ayşe Yılmaz invited you to Northwind Traders");
        var parts = sent.Text.Split("\n\n");
        parts[1].ShouldBe("Ayşe Yılmaz invited you to join Northwind Traders as Admin.");
        parts[3].ShouldMatch(@"^Expires on \d{1,2} [A-Z][a-z]{2,3} \d{4} at \d{2}:\d{2} Istanbul \(UTC\+3\)\.$");
        // The generated HTML breaks a long line where it has a space.
        Regex.Replace(sent.Html, @"\s+", " ").ShouldContain("Ayşe Yılmaz invited you to join Northwind Traders as Admin.");
    }

    [Fact]
    public async Task InviteMember_AnInviterWithoutATimeZone_WritesTheExpiryInUtc()
    {
        var tenant = await _testData.AddTenantAsync();
        var inviter = await _testData.AddMemberAsync(tenant.Id, await _testData.AddUserAsync(name: "Ada Lovelace"), role: "Owner");
        var email = NewEmail();

        await _api.WaitingForMessagesAsync(() => _api.CreateClient(inviter).InviteMemberAsync(tenant.Id, email));

        _api.Email.Sent.Single(message => message.To == email).Text.Split("\n\n")[3]
            .ShouldMatch(@"^Expires on \d{1,2} [A-Z][a-z]{2,3} \d{4} at \d{2}:\d{2} UTC\.$");
    }

    // A built-in role is written in the email's language; a custom role keeps the name the Owner typed.
    [Fact]
    public async Task InviteMember_ABuiltInAndACustomRole_WritesTheBuiltInOneInTheLanguageAndTheCustomOneAsTyped()
    {
        var tenant = await _testData.AddTenantAsync();
        var inviter = _api.CreateClient(
            await _testData.AddMemberAsync(tenant.Id, await _testData.AddUserAsync(name: "Ada Lovelace"), role: "Owner"));
        var custom = await _testData.AddCustomRoleAsync(tenant.Id, "Field agent", "tenant.profile.read");
        var (builtIn, typed) = (NewEmail(), NewEmail());

        await _api.WaitingForMessagesAsync(() => inviter.InviteMemberAsync(tenant.Id, builtIn, role: "member", language: "tr"));
        await _api.WaitingForMessagesAsync(() => inviter.InviteMemberAsync(tenant.Id, typed, role: custom.ToString(), language: "tr"));

        _api.Email.Sent.Single(message => message.To == builtIn).Text.Split("\n\n")[1].ShouldEndWith("Üye olarak katılmaya davet etti.");
        _api.Email.Sent.Single(message => message.To == typed).Text.Split("\n\n")[1].ShouldEndWith("Field agent olarak katılmaya davet etti.");
    }

    // K8: the answer and the list carry the language the invitation keeps, not the inviter's, so a client that invites again can send it back.
    [Fact]
    public async Task InviteMember_WithALanguageOtherThanTheInviters_AnswersItAndListsIt()
    {
        var tenant = await _testData.AddTenantAsync();
        var inviter = _api.CreateClient(await _testData.AddMemberAsync(tenant.Id, await _testData.AddUserAsync(language: "en"), role: "Owner"));
        var email = NewEmail();

        var invited = await _api.WaitingForMessagesAsync(() => inviter.InviteMemberAsync(tenant.Id, email, language: "ar"));

        invited.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await invited.Content.ReadFromJsonAsync<JsonElement>(Cancellation)).GetProperty("language").GetString().ShouldBe("ar");
        var page = await inviter.GetFromJsonAsync<JsonElement>($"/v1/tenants/{tenant.Id}/invitations", Cancellation);
        page.GetProperty("items").EnumerateArray().Single(item => item.GetProperty("email").GetString() == email)
            .GetProperty("language").GetString().ShouldBe("ar");
    }

    [Fact]
    public async Task InviteMember_WithoutALanguage_AnswersTheInvitersLanguage()
    {
        var tenant = await _testData.AddTenantAsync();
        var inviter = await _testData.AddMemberAsync(tenant.Id, await _testData.AddUserAsync(language: "tr"), role: "Owner");

        var invited = await _api.WaitingForMessagesAsync(() => _api.CreateClient(inviter).InviteMemberAsync(tenant.Id, NewEmail()));

        invited.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await invited.Content.ReadFromJsonAsync<JsonElement>(Cancellation)).GetProperty("language").GetString().ShouldBe("tr");
    }

    // The language is one of the list, by its tag, as in PATCH /v1/me/preferences.
    [Fact]
    public async Task InviteMember_WithALanguageNotOfTheList_IsABadRequestAndInvitesNobody()
    {
        var tenant = await _testData.AddTenantAsync();
        var inviter = await _testData.AddMemberAsync(tenant.Id, role: "Owner");

        var invited = await _api.CreateClient(inviter).InviteMemberAsync(tenant.Id, NewEmail(), language: "fr");

        invited.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await InvitationsOfAsync(tenant.Id)).ShouldBe(0);
    }

    [Fact]
    public async Task InviteMember_AsAMember_IsForbidden()
    {
        var tenant = await _testData.AddTenantAsync();
        var member = await _testData.AddMemberAsync(tenant.Id, role: "Member");

        var invited = await _api.CreateClient(member).InviteMemberAsync(tenant.Id, NewEmail());

        invited.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await InvitationsOfAsync(tenant.Id)).ShouldBe(0);
    }

    // K1: only an Owner gives the Owner role.
    [Fact]
    public async Task InviteMember_AnAdminForTheOwnerRole_IsForbidden()
    {
        var tenant = await _testData.AddTenantAsync();
        var admin = await _testData.AddMemberAsync(tenant.Id, role: "Admin");

        var invited = await _api.CreateClient(admin).InviteMemberAsync(tenant.Id, NewEmail(), role: "owner");

        invited.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await CodeOfAsync(invited)).ShouldBe("invitation.owner_requires_owner");
        (await InvitationsOfAsync(tenant.Id)).ShouldBe(0);
    }

    [Fact]
    public async Task InviteMember_AnOwnerForTheOwnerRole_CreatesTheInvitation()
    {
        var tenant = await _testData.AddTenantAsync();
        var owner = await _testData.AddMemberAsync(tenant.Id, role: "Owner");

        var invited = await _api.CreateClient(owner).InviteMemberAsync(tenant.Id, NewEmail(), role: "owner");

        invited.StatusCode.ShouldBe(HttpStatusCode.Created);
        RoleAnswers.Of(await invited.Content.ReadFromJsonAsync<JsonElement>(Cancellation)).ShouldBe(RoleAnswers.BuiltIn("owner"));
    }

    [Theory]
    [InlineData("not-an-email", "member")]
    [InlineData("", "member")]
    [InlineData("   ", "member")]
    public async Task InviteMember_AnEmailThatIsNoEmailAddress_IsABadRequest(string email, string role)
    {
        var tenant = await _testData.AddTenantAsync();
        var owner = await _testData.AddMemberAsync(tenant.Id, role: "Owner");

        var invited = await _api.CreateClient(owner).InviteMemberAsync(tenant.Id, email, role);

        invited.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await InvitationsOfAsync(tenant.Id)).ShouldBe(0);
    }

    // Step r4b: a request gives a role by its id, which is required. A request without one, with a name in place of an id, with a number
    // or with a role name in the old field is refused before the handler, and never falls back to an empty id.
    [Theory]
    [InlineData("""{ "email": "ada@example.com" }""")]
    [InlineData("""{ "email": "ada@example.com", "roleId": "Guest" }""")]
    [InlineData("""{ "email": "ada@example.com", "roleId": 7 }""")]
    [InlineData("""{ "email": "ada@example.com", "roleId": 0 }""")]
    [InlineData("""{ "email": "ada@example.com", "roleId": "owner" }""")]
    [InlineData("""{ "email": "ada@example.com", "roleId": null }""")]
    [InlineData("""{ "email": "ada@example.com", "role": "admin" }""")]
    public async Task InviteMember_WithoutAKnownRole_IsABadRequest(string body)
    {
        var tenant = await _testData.AddTenantAsync();
        var owner = await _testData.AddMemberAsync(tenant.Id, role: "Owner");
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/v1/tenants/{tenant.Id}/invitations")
        {
            Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        var invited = await _api.CreateClient(owner).SendAsync(request, Cancellation);

        invited.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await InvitationsOfAsync(tenant.Id)).ShouldBe(0);
    }

    // The address is trimmed, as every invitation's is.
    [Fact]
    public async Task InviteMember_AnEmailWithSpacesAround_IsStoredTrimmed()
    {
        var tenant = await _testData.AddTenantAsync();
        var owner = await _testData.AddMemberAsync(tenant.Id, role: "Owner");
        var email = NewEmail();

        var invited = await _api.CreateClient(owner).InviteMemberAsync(tenant.Id, $"  {email} ");

        (await invited.Content.ReadFromJsonAsync<JsonElement>(Cancellation)).GetProperty("email").GetString().ShouldBe(email);
    }

    // K2: a new invitation to an address with a pending one replaces it. The old link stops working at once.
    [Fact]
    public async Task InviteMember_TheSameEmailAgain_CancelsTheFirstAndOnlyTheSecondLinkWorks()
    {
        var tenant = await _testData.AddTenantAsync();
        var owner = _api.CreateClient(await _testData.AddMemberAsync(tenant.Id, role: "Owner"));
        var (invitee, email) = InviteeWithAnAccount();
        var first = await IdOfAsync(await _api.WaitingForMessagesAsync(() => owner.InviteMemberAsync(tenant.Id, email)));
        var second = await IdOfAsync(await _api.WaitingForMessagesAsync(() => owner.InviteMemberAsync(tenant.Id, email)));

        var withTheFirstLink = await AcceptAsync(invitee, _api.Email.CodeSentFor(first));
        var withTheSecondLink = await AcceptAsync(invitee, _api.Email.CodeSentFor(second));

        (await _testData.InvitationStatusOfAsync(first)).ShouldBe("Cancelled");
        withTheFirstLink.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        withTheSecondLink.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    // K3: a replacement is one command and one record, which names the invitation it replaced.
    [Fact]
    public async Task InviteMember_TheSameEmailAgain_RecordsOneMemberInvitedEntryForEachCommand()
    {
        var tenant = await _testData.AddTenantAsync();
        var inviter = await _testData.AddMemberAsync(tenant.Id, role: "Owner");
        var owner = _api.CreateClient(inviter);
        var inviterId = await _testData.UserIdOfAsync(inviter);
        var email = NewEmail();
        var first = await IdOfAsync(await _api.WaitingForMessagesAsync(() => owner.InviteMemberAsync(tenant.Id, email)));

        var second = await IdOfAsync(await _api.WaitingForMessagesAsync(() => owner.InviteMemberAsync(tenant.Id, email, role: "admin")));

        (await _audit.TenantLogAsync(first)).ShouldBe($"{tenant.Id}:member.invited|User|{inviterId}|Invitation|{first}|-");
        (await _audit.TenantLogAsync(second)).ShouldBe($"{tenant.Id}:member.invited|User|{inviterId}|Invitation|{second}|-");
        Details(await _audit.TenantDetailsAsync(first)).ShouldBe(("member", null));
        Details(await _audit.TenantDetailsAsync(second)).ShouldBe(("admin", first.ToString()));
        (await _audit.PlatformLogAsync(second)).ShouldBeNull();
    }

    // The same address in another case is the same address: the second invitation replaces the first.
    [Fact]
    public async Task InviteMember_TheSameEmailInAnotherCase_ReplacesThePendingInvitation()
    {
        var tenant = await _testData.AddTenantAsync();
        var owner = _api.CreateClient(await _testData.AddMemberAsync(tenant.Id, role: "Owner"));
        var local = Guid.NewGuid().ToString("N");
        var first = await IdOfAsync(await owner.InviteMemberAsync(tenant.Id, $"Ada.{local}@Example.com"));

        var second = await IdOfAsync(await owner.InviteMemberAsync(tenant.Id, $"ada.{local}@example.COM"));

        (await _testData.InvitationStatusOfAsync(first)).ShouldBe("Cancelled");
        (await _testData.InvitationStatusOfAsync(second)).ShouldBe("Pending");
    }

    // The address takes one form where it enters: trimmed, in lower case by the invariant culture (the maintainer's decision in step r2a).
    // The invitation keeps it and answers it, and the two invitations are one pending invitation.
    [Fact]
    public async Task InviteMember_TheSameEmailInTwoCases_KeepsOnePendingInvitationInLowerCase()
    {
        var tenant = await _testData.AddTenantAsync();
        var owner = _api.CreateClient(await _testData.AddMemberAsync(tenant.Id, role: "Owner"));
        var local = Guid.NewGuid().ToString("N");
        await owner.InviteMemberAsync(tenant.Id, $"ali.{local}@example.com");

        var invited = await owner.InviteMemberAsync(tenant.Id, $"Ali.{local}@Example.com");

        (await invited.Content.ReadFromJsonAsync<JsonElement>(Cancellation)).GetProperty("email").GetString().ShouldBe($"ali.{local}@example.com");
        (await PendingInvitationsToAsync(tenant.Id, $"ali.{local}@example.com")).ShouldBe(1);
        (await InvitationsOfAsync(tenant.Id)).ShouldBe(2);
    }

    // The Turkish dotted capital I: .NET's invariant lower case keeps it, where PostgreSQL's lower() makes it an "i". The address keeps
    // .NET's form and the database compares it by plain equality, so both sides see the same address: "İpek" in two cases is one, and
    // the database holds no "ipek".
    [Fact]
    public async Task InviteMember_AnAddressWithTheTurkishDottedCapitalI_IsTheSameAddressInDotNetAndInTheDatabase()
    {
        var tenant = await _testData.AddTenantAsync();
        var owner = _api.CreateClient(await _testData.AddMemberAsync(tenant.Id, role: "Owner"));
        var local = Guid.NewGuid().ToString("N");
        var first = await IdOfAsync(await owner.InviteMemberAsync(tenant.Id, $"İpek.{local}@Example.com"));

        await owner.InviteMemberAsync(tenant.Id, $"İPEK.{local}@example.COM");

        (await _testData.InvitationStatusOfAsync(first)).ShouldBe("Cancelled");
        (await PendingInvitationsToAsync(tenant.Id, $"İpek.{local}@example.com")).ShouldBe(1);
        (await PendingInvitationsToAsync(tenant.Id, $"ipek.{local}@example.com")).ShouldBe(0);
    }

    // K2, K6i: a unique index keeps one pending invitation for each tenant and address, in the one form it is stored in. The lock is the
    // first guard; the index is the second.
    [Fact]
    public async Task StoreInvitation_ASecondPendingOneToTheSameEmail_IsRefusedByTheIndex()
    {
        var tenant = await _testData.AddTenantAsync();
        var local = Guid.NewGuid().ToString("N");
        await _testData.AddInvitationAsync(tenant.Id, $"ada.{local}@example.com");

        var second = () => _testData.AddInvitationAsync(tenant.Id, $"ada.{local}@example.com");

        (await second.ShouldThrowAsync<PostgresException>()).SqlState.ShouldBe(PostgresErrorCodes.UniqueViolation);
    }

    // The index covers only pending invitations, so an address may have many cancelled or accepted ones.
    [Fact]
    public async Task StoreInvitation_APendingOneBesideACancelledAndAnAcceptedOne_IsStored()
    {
        var tenant = await _testData.AddTenantAsync();
        var email = NewEmail();
        await _testData.AddInvitationAsync(tenant.Id, email, status: "Cancelled");
        await _testData.AddInvitationAsync(tenant.Id, email, status: "Accepted");

        var pending = await _testData.AddInvitationAsync(tenant.Id, email);

        (await _testData.InvitationStatusOfAsync(pending)).ShouldBe("Pending");
    }

    // Row level security keeps the check to the tenant's own members: a member of another tenant with the address is no member here.
    [Fact]
    public async Task InviteMember_TheEmailOfAMemberOfAnotherTenant_CreatesTheInvitation()
    {
        var tenant = await _testData.AddTenantAsync();
        var other = await _testData.AddTenantAsync();
        var owner = await _testData.AddMemberAsync(tenant.Id, role: "Owner");
        var email = NewEmail();
        await _testData.AddMemberAsync(other.Id, await _testData.AddUserAsync(email: email));

        var invited = await _api.CreateClient(owner).InviteMemberAsync(tenant.Id, email);

        invited.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    // The limit counts the tenant's own invitations only.
    [Fact]
    public async Task InviteMember_AnotherTenantAtItsLimit_CreatesTheInvitation()
    {
        var tenant = await _testData.AddTenantAsync();
        var other = await _testData.AddTenantAsync();
        var owner = await _testData.AddMemberAsync(tenant.Id, role: "Owner");
        var otherOwner = _api.CreateClient(await _testData.AddMemberAsync(other.Id, role: "Owner"));
        (await otherOwner.InviteMemberAsync(other.Id, NewEmail())).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await otherOwner.InviteMemberAsync(other.Id, NewEmail())).StatusCode.ShouldBe(HttpStatusCode.Created);

        var invited = await _api.CreateClient(owner).InviteMemberAsync(tenant.Id, NewEmail());

        invited.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    // Our copy of a member's address, compared in its one form, so another case of it is the same address.
    [Fact]
    public async Task InviteMember_TheEmailOfAMember_IsAConflict()
    {
        var tenant = await _testData.AddTenantAsync();
        var owner = await _testData.AddMemberAsync(tenant.Id, role: "Owner");
        var local = Guid.NewGuid().ToString("N");
        await _testData.AddMemberAsync(tenant.Id, await _testData.AddUserAsync(email: $"grace.{local}@navy.mil"));

        var invited = await _api.CreateClient(owner).InviteMemberAsync(tenant.Id, $"Grace.{local}@Navy.MIL");

        invited.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await CodeOfAsync(invited)).ShouldBe("member.exists");
        (await InvitationsOfAsync(tenant.Id)).ShouldBe(0);
    }

    // K2: the limit counts every invitation of the last 24 hours, replaced ones included, so a replacement does not get around it.
    [Fact]
    public async Task InviteMember_OverTheDailyLimit_IsTooManyRequestsUntil24HoursHavePassed()
    {
        var tenant = await _testData.AddTenantAsync();
        var owner = _api.CreateClient(await _testData.AddMemberAsync(tenant.Id, role: "Owner"));
        var email = NewEmail();
        (await owner.InviteMemberAsync(tenant.Id, email)).StatusCode.ShouldBe(HttpStatusCode.Created);
        _time.Advance(TimeSpan.FromHours(1));
        (await owner.InviteMemberAsync(tenant.Id, email)).StatusCode.ShouldBe(HttpStatusCode.Created);

        var overTheLimit = await owner.InviteMemberAsync(tenant.Id, NewEmail());
        _time.Advance(TimeSpan.FromHours(23));
        var aDayAfterTheFirst = await owner.InviteMemberAsync(tenant.Id, NewEmail());

        overTheLimit.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        (await CodeOfAsync(overTheLimit)).ShouldBe("invitation.daily_limit_reached");
        overTheLimit.Headers.RetryAfter.ShouldBeNull();
        aDayAfterTheFirst.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    // K6i: the second request waits for the first's lock on the tenant row, then replaces the invitation the first created.
    [Fact]
    public async Task InviteMember_TwoAtOnceToTheSameEmail_EndWithOnePendingInvitation()
    {
        var tenant = await _testData.AddTenantAsync();
        var owner = _api.CreateClient(await _testData.AddMemberAsync(tenant.Id, role: "Owner"));
        var email = NewEmail();

        var statuses = await WhileTheTenantIsHeldAsync(tenant.Id, () => owner.InviteMemberAsync(tenant.Id, email), () => owner.InviteMemberAsync(tenant.Id, email));

        statuses.ShouldBe([HttpStatusCode.Created, HttpStatusCode.Created]);
        (await PendingInvitationsOfAsync(tenant.Id)).ShouldBe(1);
        (await InvitationsOfAsync(tenant.Id)).ShouldBe(2);
        await _summaries.ShouldMatchTheRowsAsync(tenant.Id);
    }

    // K6i: the limit is checked under the tenant's lock, so two requests at once cannot both take the last place.
    [Fact]
    public async Task InviteMember_TwoAtOnceWithOnePlaceLeft_NeverPassTheLimit()
    {
        var tenant = await _testData.AddTenantAsync();
        var owner = _api.CreateClient(await _testData.AddMemberAsync(tenant.Id, role: "Owner"));
        // The first invitation's sign-up locks the tenant row too, after the commit; it ends before the holder counts its waiters.
        (await _api.WaitingForMessagesAsync(() => owner.InviteMemberAsync(tenant.Id, NewEmail()))).StatusCode.ShouldBe(HttpStatusCode.Created);

        var statuses = await WhileTheTenantIsHeldAsync(
            tenant.Id, () => owner.InviteMemberAsync(tenant.Id, NewEmail()), () => owner.InviteMemberAsync(tenant.Id, NewEmail()));

        statuses.Order().ShouldBe([HttpStatusCode.Created, HttpStatusCode.TooManyRequests]);
        (await InvitationsOfAsync(tenant.Id)).ShouldBe(DailyLimit);
    }

    // K6g, T3: an Owner removes an Admin while the Admin's invitation waits for the tenant's lock. The invitation then runs for a user who
    // is no longer a member, to whom the tenant does not exist, and creates nothing.
    [Fact]
    public async Task InviteMember_ByAnAdminRemovedWhileItWaited_IsNotFoundAndCreatesNothing()
    {
        var tenant = await _testData.AddTenantAsync();
        var owner = await _testData.AddMemberAsync(tenant.Id, role: "Owner");
        var admin = await _testData.AddMemberAsync(tenant.Id, role: "Admin");
        var adminId = await _testData.UserIdOfAsync(admin);

        var responses = await database.OneAfterTheOtherAsync(
            tenant.Id,
            () => _api.CreateClient(owner).RemoveMemberAsync(tenant.Id, adminId),
            () => _api.CreateClient(admin).InviteMemberAsync(tenant.Id, NewEmail()));

        responses[0].StatusCode.ShouldBe(HttpStatusCode.NoContent);
        responses[1].StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await CodeOfAsync(responses[1])).ShouldBe("tenant.not_found");
        (await InvitationsOfAsync(tenant.Id)).ShouldBe(0);
    }

    // I1, I5: the same key with the same request answers with the invitation the first one created, and sends no second email.
    [Fact]
    public async Task InviteMember_TheSameIdempotencyKeyTwice_CreatesOneInvitationAndSendsOneEmail()
    {
        var tenant = await _testData.AddTenantAsync();
        var owner = _api.CreateClient(await _testData.AddMemberAsync(tenant.Id, role: "Owner"));
        var email = NewEmail();
        var key = Guid.NewGuid().ToString();
        var first = await _api.WaitingForMessagesAsync(() => owner.InviteMemberAsync(tenant.Id, email, idempotencyKey: key));

        var again = await _api.WaitingForMessagesAsync(() => owner.InviteMemberAsync(tenant.Id, email, idempotencyKey: key));

        again.StatusCode.ShouldBe(HttpStatusCode.Created);
        again.Headers.GetValues("Idempotent-Replayed").ShouldBe(["true"]);
        (await IdOfAsync(again)).ShouldBe(await IdOfAsync(first));
        (await InvitationsOfAsync(tenant.Id)).ShouldBe(1);
        _api.Email.Attempts.Count(attempt => attempt.Email.To == email).ShouldBe(1);
    }

    [Fact]
    public async Task InviteMember_ANewInvitation_EmailsTheTenantsNameAndTheLinkToTheInvitedAddress()
    {
        var tenant = await _testData.AddTenantAsync(name: "Globex Corp");
        var owner = _api.CreateClient(await _testData.AddMemberAsync(tenant.Id, role: "Owner"));
        var email = NewEmail();

        var invitation = await IdOfAsync(await _api.WaitingForMessagesAsync(() => owner.InviteMemberAsync(tenant.Id, email)));

        var sent = _api.Email.Sent.Where(message => message.To == email).ShouldHaveSingleItem();
        sent.IdempotencyKey.ShouldBe($"invite/{invitation}");
        sent.Subject.ShouldContain("Globex Corp");
        FakeIdentityProvider.AcceptLinkOf(_api.Email.LinkSentTo(email)).ToString().ShouldStartWith($"{ApiFactory.AcceptUrl}?code=");
        _api.Email.CodeSentFor(invitation).ShouldStartWith($"{tenant.Id}.");
    }

    // The email has the owner invitation's retries: a send that fails is tried again.
    [Fact]
    public async Task InviteMember_TheEmailServiceFailsOnce_SendsTheEmailOnTheNextTry()
    {
        var tenant = await _testData.AddTenantAsync();
        var owner = _api.CreateClient(await _testData.AddMemberAsync(tenant.Id, role: "Owner"));
        var email = NewEmail();
        _api.Email.FailNext(1);

        await _api.TrackMessagesAsync(() => owner.InviteMemberAsync(tenant.Id, email));

        _api.Email.Attempts.Count(attempt => attempt.Email.To == email).ShouldBe(2);
        _api.Email.Sent.Where(message => message.To == email).ShouldHaveSingleItem();
    }

    // O4: an event that arrives twice sends one email, because the email's idempotency key is the invitation's. The email goes only
    // while its invitation is pending, so the event names a pending invitation.
    [Fact]
    public async Task SendMemberInvitationEmail_MemberInvitationReadyArrivesTwice_SendsOneEmail()
    {
        var tenant = await _testData.AddTenantAsync();
        var invitationId = await _testData.AddInvitationAsync(tenant.Id, expiresAt: _time.GetUtcNow().AddDays(7));
        var invited = new InvitationReadyEvent(
            Guid.CreateVersion7(),
            _time.GetUtcNow(),
            tenant.Id,
            invitationId,
            NewEmail(),
            "Acme Ltd",
            new Uri($"{ApiFactory.AcceptUrl}?code=x"),
            Language.En,
            TimeSpan.FromDays(7),
            "Ada Lovelace",
            "member",
            true,
            _time.GetUtcNow().AddDays(7),
            null);
        using var scope = _api.Services.CreateScope();
        var bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();
        var inTheTenant = new DeliveryOptions { TenantId = invited.TenantId.ToString() };

        await _api.WaitingForMessagesAsync(async () => { await bus.PublishAsync(invited, inTheTenant); return 0; });
        await _api.WaitingForMessagesAsync(async () => { await bus.PublishAsync(invited, inTheTenant); return 0; });

        _api.Email.Attempts.Count(attempt => attempt.Email.To == invited.Email).ShouldBe(2);
        _api.Email.Sent.Where(message => message.To == invited.Email).ShouldHaveSingleItem();
    }

    // K3: no record holds an email address; the record names the invitation by its id.
    [Fact]
    public async Task InviteMember_ANewInvitation_LeavesTheEmailOutOfTheAuditLog()
    {
        var tenant = await _testData.AddTenantAsync();
        var owner = _api.CreateClient(await _testData.AddMemberAsync(tenant.Id, role: "Owner"));
        var email = NewEmail();

        var invitation = await IdOfAsync(await _api.WaitingForMessagesAsync(() => owner.InviteMemberAsync(tenant.Id, email)));

        (await _audit.TenantLogAsync(invitation)).ShouldNotBeNull();
        (await _audit.TenantRecordsHoldingAsync(tenant.Id, email)).ShouldBe(0);
        (await _audit.TenantRecordsHoldingAsync(tenant.Id, "@")).ShouldBe(0);
    }

    // Clerk's invitation is created once, for our accept link and our expiry, and our email carries its link, which leads to the accept
    // link.
    [Fact]
    public async Task InviteMember_PersonWithoutAnAccount_CreatesOneClerkInvitationAndEmailsItsLink()
    {
        var (tenantId, owner) = await SignUps.TenantWithOwnerAsync();
        var email = NewEmail();

        var invited = await _api.WaitingForMessagesAsync(() => owner.InviteMemberAsync(tenantId, email));

        var invitation = await invited.Content.ReadFromJsonAsync<JsonElement>(Cancellation);
        var signUp = _api.Identity.SignUps.Where(signUp => signUp.Email == email).ShouldHaveSingleItem();
        signUp.AcceptLink.ShouldBe(FakeIdentityProvider.AcceptLinkOf(_api.Email.LinkSentTo(email)));
        signUp.AcceptLink.GetLeftPart(UriPartial.Path).ShouldBe(ApiFactory.AcceptUrl);
        signUp.ExpiresAt.ShouldBe(invitation.GetProperty("expiresAt").GetDateTimeOffset());
        _api.Email.LinkSentTo(email).ShouldBe(FakeIdentityProvider.ClerkLink(signUp.InvitationId, signUp.AcceptLink));
        (await SignUps.SignUpIdOfAsync(invitation.GetProperty("id").GetGuid())).ShouldBe(signUp.InvitationId);
    }

    // A person with an account signs in and accepts: Clerk would refuse an invitation for their address, so the email carries the accept
    // link itself.
    [Fact]
    public async Task InviteMember_PersonWithAnAccount_CreatesNoClerkInvitationAndEmailsTheAcceptLink()
    {
        var (tenantId, owner) = await SignUps.TenantWithOwnerAsync();
        var email = NewEmail();
        _api.Identity.AddAccount($"user_{Guid.NewGuid():N}", email);

        var invited = await _api.WaitingForMessagesAsync(() => owner.InviteMemberAsync(tenantId, email));

        var invitationId = (await invited.Content.ReadFromJsonAsync<JsonElement>(Cancellation)).GetProperty("id").GetGuid();
        _api.Identity.SignUps.ShouldNotContain(signUp => signUp.Email == email);
        _api.Email.LinkSentTo(email).GetLeftPart(UriPartial.Path).ShouldBe(ApiFactory.AcceptUrl);
        (await SignUps.SignUpIdOfAsync(invitationId)).ShouldBeNull();
    }

    // K2: a new invitation to the same address replaces the pending one; the replaced one's Clerk invitation is withdrawn, and the new one
    // gets its own.
    [Fact]
    public async Task InviteMember_ReplacingAPendingInvitation_WithdrawsTheReplacedClerkInvitationOnce()
    {
        var (tenantId, owner) = await SignUps.TenantWithOwnerAsync();
        var email = NewEmail();
        var (_, replaced) = await SignUps.InviteAsync(tenantId, owner, email);

        await _api.WaitingForMessagesAsync(() => owner.InviteMemberAsync(tenantId, email));

        _api.Identity.Withdrawn.Where(withdrawn => withdrawn == replaced).ShouldHaveSingleItem();
        _api.Identity.SignUps.Count(signUp => signUp.Email == email).ShouldBe(2);
    }

    // A call to Clerk that fails is tried again, with the retries of the invitation email; the invitation is not lost, and one email
    // goes out, with the link of the one invitation Clerk created.
    [Fact]
    public async Task InviteMember_ClerkFailsTwice_IsTriedAgainAndEmailsOnce()
    {
        var (tenantId, owner) = await SignUps.TenantWithOwnerAsync();
        var email = NewEmail();
        _api.Identity.FailNext(2);

        var invited = await _api.WaitingForMessagesAsync(() => owner.InviteMemberAsync(tenantId, email));

        invited.StatusCode.ShouldBe(HttpStatusCode.Created);
        var signUp = _api.Identity.SignUps.Where(signUp => signUp.Email == email).ShouldHaveSingleItem();
        _api.Email.Sent.Where(sent => sent.To == email).ShouldHaveSingleItem();
        _api.Email.LinkSentTo(email).ShouldBe(FakeIdentityProvider.ClerkLink(signUp.InvitationId, signUp.AcceptLink));
    }

    // When Clerk stays down, the call goes to the dead letter queue after its last try. No email goes out, so nobody holds a link that
    // leads nowhere; the invitation stays pending, and the inviter can invite again, which replaces it (K2).
    [Fact]
    public async Task InviteMember_ClerkKeepsFailing_SendsNoEmailAndKeepsTheInvitationPending()
    {
        var (tenantId, owner) = await SignUps.TenantWithOwnerAsync();
        var email = NewEmail();
        _api.Identity.IsDown = true;

        HttpResponseMessage invited = null!;
        var messages = await _api.TrackMessagesAsync(async () => invited = await owner.InviteMemberAsync(tenantId, email));

        var invitationId = (await invited.Content.ReadFromJsonAsync<JsonElement>(Cancellation)).GetProperty("id").GetGuid();
        messages.MovedToErrorQueue.SingleMessage<OpenSignUpCommand>().InvitationId.ShouldBe(invitationId);
        _api.Email.Attempts.ShouldNotContain(attempt => attempt.Email.To == email);
        (await _testData.InvitationStatusOfAsync(invitationId)).ShouldBe("Pending");
    }

    // A3: an invitation gives a custom role by its id, and the invitation answers it as it answers a built-in role.
    [Fact]
    public async Task InviteMember_ACustomRole_CreatesTheInvitationWithIt()
    {
        var tenant = await _testData.AddTenantAsync();
        var owner = _api.CreateClient(await _testData.AddMemberAsync(tenant.Id, role: "Owner"));
        var roleId = await _testData.AddCustomRoleAsync(tenant.Id, "Billing", "tenant.members.read");

        var invited = await owner.InviteMemberAsync(tenant.Id, NewEmail(), role: roleId.ToString());

        invited.StatusCode.ShouldBe(HttpStatusCode.Created);
        var invitation = await invited.Content.ReadFromJsonAsync<JsonElement>(Cancellation);
        RoleAnswers.Of(invitation).ShouldBe(RoleAnswers.Custom("Billing"));
        invitation.GetProperty("role").GetProperty("id").GetGuid().ShouldBe(roleId);
    }

    // Row level security hides another tenant's roles, so its id is not found, and nothing is invited.
    [Fact]
    public async Task InviteMember_ARoleOfAnotherTenant_IsNotFoundAndInvitesNobody()
    {
        var tenant = await _testData.AddTenantAsync();
        var owner = _api.CreateClient(await _testData.AddMemberAsync(tenant.Id, role: "Owner"));
        var other = await _testData.AddTenantAsync();

        var invited = await owner.InviteMemberAsync(tenant.Id, NewEmail(), role: (await _testData.RoleIdOfAsync(other.Id, "Member")).ToString());

        invited.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await CodeOfAsync(invited)).ShouldBe("role.not_found");
        (await database.ScalarInTenantAsync<long>(tenant.Id, "SELECT count(*) FROM control_plane.invitations")).ShouldBe(0);
    }

    // Decision 2 of step r4b: nobody invites someone with a role stronger than their own.
    [Fact]
    public async Task InviteMember_ARoleStrongerThanTheInvitersRole_IsForbiddenAsAnEscalation()
    {
        var tenant = await _testData.AddTenantAsync();
        var recruiter = await _testData.AddCustomRoleAsync(tenant.Id, "Recruiter", "tenant.invitations.create", "tenant.roles.read", "tenant.members.read", "tenant.profile.read");
        var inviter = _api.CreateClient(await _testData.AddMemberWithRoleAsync(tenant.Id, recruiter));

        var invited = await inviter.InviteMemberAsync(tenant.Id, NewEmail(), role: "admin");

        invited.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await CodeOfAsync(invited)).ShouldBe("role.escalation");
    }

    [Fact]
    public async Task InviteMember_ARoleTheInviterHoldsExactly_CreatesTheInvitation()
    {
        var tenant = await _testData.AddTenantAsync();
        var recruiter = await _testData.AddCustomRoleAsync(
            tenant.Id, "Recruiter", ["tenant.invitations.create", "tenant.roles.read", "tenant.members.read", "tenant.profile.read", .. ProductIntegrationRows.MemberPermissions]);
        var inviter = _api.CreateClient(await _testData.AddMemberWithRoleAsync(tenant.Id, recruiter));

        var invited = await inviter.InviteMemberAsync(tenant.Id, NewEmail(), role: "member");

        invited.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task InviteMember_WithACustomRoleWhenTheFeatureIsOff_IsForbiddenWithTheKey()
    {
        var (tenantId, owner) = await PlanAnswers.FreeTenantAsync(_testData, _api);
        var role = await _testData.AddCustomRoleAsync(tenantId, "Viewer", "tenant.profile.read");

        var invited = await owner.InviteMemberAsync(tenantId, $"{Guid.NewGuid():N}@example.com", role.ToString());

        await PlanAnswers.ShouldBeUnavailableAsync(invited);
    }

    // An Owner and a pending invitation make two of a limit of two.
    [Fact]
    public async Task InviteMember_APendingInvitationFillsTheLimit_IsAConflictWithTheKey()
    {
        var (tenantId, owner) = await PlanAnswers.TenantWithMembersMaxAsync(_testData, _api, membersMax: 2);
        await _testData.AddInvitationAsync(tenantId);

        var invited = await owner.InviteMemberAsync(tenantId, $"{Guid.NewGuid():N}@example.com");

        invited.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var problem = await invited.Content.ReadFromJsonAsync<JsonElement>(Cancellation);
        (problem.GetProperty("code").GetString(), problem.GetProperty("entitlement").GetString()).ShouldBe(("plan.limit_reached", "members.max"));
    }

    [Fact]
    public async Task InviteMember_AnExpiredInvitation_DoesNotCount()
    {
        var (tenantId, owner) = await PlanAnswers.TenantWithMembersMaxAsync(_testData, _api, membersMax: 2);
        await _testData.AddInvitationAsync(tenantId, expiresAt: DateTimeOffset.UtcNow.AddMinutes(-1));

        var invited = await _api.WaitingForMessagesAsync(() => owner.InviteMemberAsync(tenantId, $"{Guid.NewGuid():N}@example.com"));

        invited.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    // Step 40: a Billing manager takes no seat, so it is invited when the members fill the limit, and its pending invitation leaves the
    // seat to a Member.
    [Fact]
    public async Task InviteMember_ABillingManagerWhenTheSeatsAreFull_IsCreated()
    {
        var (tenantId, owner) = await PlanAnswers.TenantWithMembersMaxAsync(_testData, _api, membersMax: 1);

        var invited = await _api.WaitingForMessagesAsync(() => owner.InviteMemberAsync(tenantId, NewEmail(), role: "billing_manager"));

        invited.StatusCode.ShouldBe(HttpStatusCode.Created);
        await _summaries.ShouldMatchTheRowsAsync(tenantId);
    }

    [Fact]
    public async Task InviteMember_APendingBillingManagerInvitation_TakesNoSeat()
    {
        var (tenantId, owner) = await PlanAnswers.TenantWithMembersMaxAsync(_testData, _api, membersMax: 2);
        await _testData.AddInvitationAsync(tenantId, role: "BillingManager");

        var invited = await _api.WaitingForMessagesAsync(() => owner.InviteMemberAsync(tenantId, NewEmail()));

        invited.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    private static (string? Role, string? ReplacedInvitationId) Details(string? json)
    {
        var details = JsonDocument.Parse(json!).RootElement;
        return (details.GetProperty("role").GetString(), details.GetProperty("replacedInvitationId").GetString());
    }

    private static string NewEmail() => $"{Guid.NewGuid():N}@example.com";

    private static async Task<Guid> IdOfAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>(Cancellation)).GetProperty("id").GetGuid();

    private static async Task<string?> CodeOfAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<ProblemDetails>(Cancellation))!.Extensions["code"]?.ToString();

    // Runs the two requests while another transaction holds the tenant row, until both wait for it, then lets them go.
    private async Task<HttpStatusCode[]> WhileTheTenantIsHeldAsync(Guid tenantId, Func<Task<HttpResponseMessage>> one, Func<Task<HttpResponseMessage>> other)
    {
        await using var holder = new NpgsqlConnection(database.SuperuserConnectionString);
        await holder.OpenAsync(Cancellation);
        await using var holding = await holder.BeginTransactionAsync(Cancellation);
        await using var lockTenant = new NpgsqlCommand($"SELECT id FROM control_plane.tenants WHERE id = '{tenantId}' FOR UPDATE", holder, holding);
        await lockTenant.ExecuteNonQueryAsync(Cancellation);

        var requests = new[] { one(), other() };
        await Waiting.UntilAsync(async () => requests.All(request => request.IsCompleted) || await WaitingBehindAsync(holder.ProcessID) == 2);
        await holding.CommitAsync(Cancellation);
        var responses = await Task.WhenAll(requests);

        return [.. responses.Select(response => response.StatusCode)];
    }

    // How many sessions wait behind the holder's session: for its lock, or behind a session that waits for it. A second waiter for a row
    // waits for the first one, which holds the row's place in the queue.
    private Task<long> WaitingBehindAsync(int holder) =>
        database.ScalarAsSuperuserAsync<long>(
            $"""
            WITH RECURSIVE waiting AS (
                SELECT pid FROM pg_stat_activity WHERE {holder} = ANY(pg_blocking_pids(pid))
                UNION
                SELECT activity.pid FROM pg_stat_activity AS activity JOIN waiting ON waiting.pid = ANY(pg_blocking_pids(activity.pid))
            )
            SELECT count(*) FROM waiting
            """);

    private (string Invitee, string Email) InviteeWithAnAccount()
    {
        var invitee = $"user_{Guid.NewGuid():N}";
        var email = NewEmail();
        _api.Identity.AddAccount(invitee, email);
        return (invitee, email);
    }

    private Task<HttpResponseMessage> AcceptAsync(string userId, string code) =>
        _api.CreateClient(userId).PostAsJsonAsync("/v1/me/invitations/accept", new { code, name = "Ada Lovelace" }, Cancellation);

    private Task<long> InvitationsOfAsync(Guid tenantId) =>
        database.ScalarAsSuperuserAsync<long>($"SELECT count(*) FROM control_plane.invitations WHERE tenant_id = '{tenantId}'");

    private Task<long> PendingInvitationsOfAsync(Guid tenantId) =>
        database.ScalarAsSuperuserAsync<long>($"SELECT count(*) FROM control_plane.invitations WHERE tenant_id = '{tenantId}' AND status = 'Pending'");

    // The stored form compared by plain equality, as every query compares it.
    private Task<long> PendingInvitationsToAsync(Guid tenantId, string email) =>
        database.ScalarAsSuperuserAsync<long>(
            $"SELECT count(*) FROM control_plane.invitations WHERE tenant_id = '{tenantId}' AND email = '{email}' AND status = 'Pending'");
}
