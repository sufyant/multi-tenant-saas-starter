using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Tenancy;

namespace Api.IntegrationTests.Tenant.Members;

// DELETE /v1/tenants/{tenantId}/members/{userId}: an Owner or an Admin removes a member. Only an Owner removes an Owner, nobody removes
// themselves, and the last Owner stays (K1). The removed member loses access at once (T7).
public sealed class RemoveMemberTests(Database database) : IAsyncLifetime
{
    private readonly TestData _testData = new(database);

    private readonly TenantSummaries _summaries = new(database);

    private readonly AuditEntries _audit = new(database);

    private ApiFactory _api = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _api = new ApiFactory(database.ConnectionStringFor(DatabaseRoles.Application));
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync() => await _api.DisposeAsync();

    [Theory]
    [InlineData("Owner", "Member", "member")]
    [InlineData("Owner", "Admin", "admin")]
    [InlineData("Admin", "Member", "member")]
    [InlineData("Admin", "Admin", "admin")]
    public async Task RemoveMember_AMemberTheActorMayRemove_RemovesItAndRecordsTheRoleItHad(string actorRole, string memberRole, string recordedRole)
    {
        var tenant = await _testData.AddTenantAsync();
        var actor = await _testData.AddMemberAsync(tenant.Id, role: actorRole);
        var member = await _testData.UserIdOfAsync(await _testData.AddMemberAsync(tenant.Id, role: memberRole));

        var removed = await _api.WaitingForMessagesAsync(() => _api.CreateClient(actor).RemoveMemberAsync(tenant.Id, member));

        removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await IsMemberAsync(tenant.Id, member)).ShouldBe(0);
        (await _audit.TenantLogAsync(member))
            .ShouldBe($"{tenant.Id}:member.removed|User|{await _testData.UserIdOfAsync(actor)}|User|{member}|-");
        (await _audit.TenantDetailsAsync(member))
            .ShouldBe($$"""{"role": "{{recordedRole}}", "roleId": "{{await _testData.RoleIdOfAsync(tenant.Id, memberRole)}}", "roleBuiltIn": true}""");
        await _summaries.ShouldMatchTheRowsAsync(tenant.Id);
    }

    // An Owner removes another Owner when the tenant keeps one.
    [Fact]
    public async Task RemoveMember_AnOwnerRemovesAnotherOwner_RemovesIt()
    {
        var tenant = await _testData.AddTenantAsync();
        var owner = await _testData.AddMemberAsync(tenant.Id, role: "Owner");
        var other = await _testData.UserIdOfAsync(await _testData.AddMemberAsync(tenant.Id, role: "Owner"));

        var removed = await _api.CreateClient(owner).RemoveMemberAsync(tenant.Id, other);

        removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await IsMemberAsync(tenant.Id, other)).ShouldBe(0);
    }

    // docs/flows/member-management.md, check 3.
    [Theory]
    [InlineData("Owner")]
    [InlineData("Admin")]
    public async Task RemoveMember_Themselves_IsForbiddenAndStays(string role)
    {
        var tenant = await _testData.AddTenantAsync();
        await _testData.AddMemberAsync(tenant.Id, role: "Owner");
        var actor = await _testData.AddMemberAsync(tenant.Id, role: role);
        var actorId = await _testData.UserIdOfAsync(actor);

        var removed = await _api.CreateClient(actor).RemoveMemberAsync(tenant.Id, actorId);

        removed.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await CodeOfAsync(removed)).ShouldBe("member.cannot_remove_self");
        (await IsMemberAsync(tenant.Id, actorId)).ShouldBe(1);
    }

    // docs/flows/member-management.md, check 4.
    [Fact]
    public async Task RemoveMember_AnAdminRemovesAnOwner_IsForbiddenAndTheOwnerStays()
    {
        var tenant = await _testData.AddTenantAsync();
        await _testData.AddMemberAsync(tenant.Id, role: "Owner");
        var admin = await _testData.AddMemberAsync(tenant.Id, role: "Admin");
        var owner = await _testData.UserIdOfAsync(await _testData.AddMemberAsync(tenant.Id, role: "Owner"));

        var removed = await _api.CreateClient(admin).RemoveMemberAsync(tenant.Id, owner);

        removed.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await CodeOfAsync(removed)).ShouldBe("member.owner_requires_owner");
        (await IsMemberAsync(tenant.Id, owner)).ShouldBe(1);
    }

    // T3, T7: the tenant door reads the membership on every request, so the removed member's next request finds no tenant, and their
    // tenant list no longer holds it.
    [Fact]
    public async Task RemoveMember_TheRemovedMembersNextRequest_IsNotFoundAndTheTenantLeavesTheirList()
    {
        var tenant = await _testData.AddTenantAsync();
        var owner = await _testData.AddMemberAsync(tenant.Id, role: "Owner");
        var member = await _testData.AddMemberAsync(tenant.Id);
        var client = _api.CreateClient(member);
        var before = await client.GetAsync($"/v1/tenants/{tenant.Id}/members", Cancellation);

        var removed = await _api.CreateClient(owner).RemoveMemberAsync(tenant.Id, await _testData.UserIdOfAsync(member));

        before.StatusCode.ShouldBe(HttpStatusCode.OK);
        removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await client.GetAsync($"/v1/tenants/{tenant.Id}/members", Cancellation)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var tenants = await client.GetFromJsonAsync<JsonElement>("/v1/me/tenants", Cancellation);
        tenants.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetGuid()).ShouldNotContain(tenant.Id);
    }

    [Fact]
    public async Task RemoveMember_UnknownUser_IsNotFound()
    {
        var tenant = await _testData.AddTenantAsync();
        var owner = await _testData.AddMemberAsync(tenant.Id, role: "Owner");

        var removed = await _api.CreateClient(owner).RemoveMemberAsync(tenant.Id, Guid.NewGuid());

        removed.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await CodeOfAsync(removed)).ShouldBe("member.not_found");
    }

    // Row level security hides another tenant's member, so their id answers as an unknown one.
    [Fact]
    public async Task RemoveMember_AnotherTenantsMember_IsNotFoundAndStays()
    {
        var tenant = await _testData.AddTenantAsync();
        var other = await _testData.AddTenantAsync();
        var owner = await _testData.AddMemberAsync(tenant.Id, role: "Owner");
        var stranger = await _testData.UserIdOfAsync(await _testData.AddMemberAsync(other.Id));

        var removed = await _api.CreateClient(owner).RemoveMemberAsync(tenant.Id, stranger);

        removed.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await CodeOfAsync(removed)).ShouldBe("member.not_found");
        (await IsMemberAsync(other.Id, stranger)).ShouldBe(1);
    }

    [Fact]
    public async Task RemoveMember_AsAMember_IsForbidden()
    {
        var tenant = await _testData.AddTenantAsync();
        var member = await _testData.AddMemberAsync(tenant.Id);
        var other = await _testData.UserIdOfAsync(await _testData.AddMemberAsync(tenant.Id));

        var removed = await _api.CreateClient(member).RemoveMemberAsync(tenant.Id, other);

        removed.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await IsMemberAsync(tenant.Id, other)).ShouldBe(1);
    }

    // K6j: the only two Owners remove each other at the same moment. The tenant row lock runs the two removals one after the other. The
    // second runs for a user who is no longer a member, to whom the tenant does not exist (T3), so one Owner remains.
    [Fact]
    public async Task RemoveMember_TheOnlyTwoOwnersRemoveEachOtherAtOnce_LeaveOneOwner()
    {
        var tenant = await _testData.AddTenantAsync();
        var one = await _testData.AddMemberAsync(tenant.Id, role: "Owner");
        var other = await _testData.AddMemberAsync(tenant.Id, role: "Owner");
        var oneId = await _testData.UserIdOfAsync(one);
        var otherId = await _testData.UserIdOfAsync(other);

        var responses = await database.AtOnceAsync(
            tenant.Id,
            () => _api.CreateClient(one).RemoveMemberAsync(tenant.Id, otherId),
            () => _api.CreateClient(other).RemoveMemberAsync(tenant.Id, oneId));

        responses.Select(response => response.StatusCode).Order().ShouldBe([HttpStatusCode.NoContent, HttpStatusCode.NotFound]);
        (await CodeOfAsync(responses.Single(response => response.StatusCode == HttpStatusCode.NotFound))).ShouldBe("tenant.not_found");
        (await OwnersOfAsync(tenant.Id)).ShouldBe(1);
        await _summaries.ShouldMatchTheRowsAsync(tenant.Id);
    }

    // K3: an entry holds ids and the role, never the member's name or email address.
    [Fact]
    public async Task RemoveMember_AMemberWithAProfile_LeavesTheNameAndTheEmailOutOfTheAuditLog()
    {
        var tenant = await _testData.AddTenantAsync();
        var owner = await _testData.AddMemberAsync(tenant.Id, role: "Owner");
        var member = await _testData.UserIdOfAsync(
            await _testData.AddMemberAsync(tenant.Id, await _testData.AddUserAsync(email: TestEmails.Of("grace@example.com"), name: "Grace Hopper")));

        await _api.WaitingForMessagesAsync(() => _api.CreateClient(owner).RemoveMemberAsync(tenant.Id, member));

        (await _audit.TenantLogAsync(member)).ShouldNotBeNull();
        (await _audit.TenantRecordsHoldingAsync(tenant.Id, "@")).ShouldBe(0);
        (await _audit.TenantRecordsHoldingAsync(tenant.Id, "Grace")).ShouldBe(0);
        (await _audit.TenantRecordsHoldingAsync(tenant.Id, "Hopper")).ShouldBe(0);
    }

    // Decision 2 of step r4b: nobody removes a member whose role is stronger than their own.
    [Fact]
    public async Task RemoveMember_AMemberWhoseRoleIsStrongerThanTheActors_IsForbiddenAsAnEscalationAndStays()
    {
        var tenant = await _testData.AddTenantAsync();
        var lead = await _testData.AddCustomRoleAsync(tenant.Id, "Lead", "tenant.members.delete", "tenant.members.read", "tenant.profile.read");
        var actor = await _testData.AddMemberWithRoleAsync(tenant.Id, lead);
        var admin = await _testData.UserIdOfAsync(await _testData.AddMemberAsync(tenant.Id, role: "Admin"));

        var removed = await _api.CreateClient(actor).RemoveMemberAsync(tenant.Id, admin);

        removed.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await CodeOfAsync(removed)).ShouldBe("role.escalation");
        (await IsMemberAsync(tenant.Id, admin)).ShouldBe(1);
    }

    [Fact]
    public async Task RemoveMember_AMemberWhoseRoleTheActorHoldsExactly_RemovesIt()
    {
        var tenant = await _testData.AddTenantAsync();
        var lead = await _testData.AddCustomRoleAsync(
            tenant.Id, "Lead", ["tenant.members.delete", "tenant.members.read", "tenant.profile.read", .. ProductIntegrationRows.MemberPermissions]);
        var actor = await _testData.AddMemberWithRoleAsync(tenant.Id, lead);
        var member = await _testData.UserIdOfAsync(await _testData.AddMemberAsync(tenant.Id));

        var removed = await _api.CreateClient(actor).RemoveMemberAsync(tenant.Id, member);

        removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    // Step 40, billing per person: a removal sets the fee per person at Stripe to the members who take a seat now.
    [Fact]
    public async Task RemoveMember_OfATenantThatPays_SetsItsSeatsAtStripe()
    {
        await _api.DisposeAsync();
        _api = new ApiFactory(database.ConnectionStringFor(DatabaseRoles.Application), settings: BillingRequests.On);
        var tenants = new PayingTenants(database, _api);
        await tenants.AddPlansAsync();
        var (tenantId, _) = await tenants.PayingAsync(tenants.Team);
        var member = await _testData.UserIdOfAsync(await _testData.AddMemberAsync(tenantId));
        await _testData.AddMemberAsync(tenantId);

        await _api.WaitingForMessagesAsync(() => _api.CreateClient(tenants.OwnerOf(tenantId)).RemoveMemberAsync(tenantId, member));

        _api.Billing.Seats.ShouldBe([($"sub_{tenantId:N}", 2)]);
    }

    [Fact]
    public async Task RemoveMember_OfATenantThatNeverPaid_SetsNoSeats()
    {
        await _api.DisposeAsync();
        _api = new ApiFactory(database.ConnectionStringFor(DatabaseRoles.Application), settings: BillingRequests.On);
        var tenant = await _testData.AddTenantAsync();
        var owner = await _testData.AddMemberAsync(tenant.Id, role: "Owner");
        var member = await _testData.UserIdOfAsync(await _testData.AddMemberAsync(tenant.Id));

        var removed = await _api.WaitingForMessagesAsync(() => _api.CreateClient(owner).RemoveMemberAsync(tenant.Id, member));

        removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        _api.Billing.Seats.ShouldBeEmpty();
    }

    private static async Task<string?> CodeOfAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<ProblemDetails>(Cancellation))!.Extensions["code"]?.ToString();

    private Task<long> IsMemberAsync(Guid tenantId, Guid userId) =>
        database.ScalarAsSuperuserAsync<long>(
            $"SELECT count(*) FROM control_plane.memberships WHERE tenant_id = '{tenantId}' AND user_id = '{userId}'");

    private Task<long> OwnersOfAsync(Guid tenantId) =>
        database.ScalarAsSuperuserAsync<long>(
            $"""
            SELECT count(*) FROM control_plane.memberships JOIN control_plane.roles ON roles.id = memberships.role_id
            WHERE memberships.tenant_id = '{tenantId}' AND roles.built_in = 'Owner'
            """);
}
