using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Tenancy;

namespace Api.IntegrationTests.Tenant.Members;

// PATCH /v1/tenants/{tenantId}/members/{userId}: an Owner or an Admin gives a member a built-in role. Only an Owner gives or takes the
// Owner role, and the last Owner keeps it (K1).
public sealed class ChangeMemberRoleTests(Database database) : IAsyncLifetime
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
    [InlineData("Owner")]
    [InlineData("Admin")]
    public async Task ChangeMemberRole_AMemberToAdmin_AnswersTheMemberAndRecordsTheOldAndTheNewRole(string actorRole)
    {
        var tenant = await _testData.AddTenantAsync();
        var actor = await _testData.AddMemberAsync(tenant.Id, role: actorRole);
        var joined = new DateTimeOffset(2026, 2, 3, 4, 5, 6, TimeSpan.Zero);
        var member = await _testData.AddMemberAsync(tenant.Id, await _testData.AddUserAsync(email: TestEmails.Of("ada@example.com"), name: "Ada Lovelace"), joinedAt: joined);
        var memberId = await _testData.UserIdOfAsync(member);

        var changed = await _api.WaitingForMessagesAsync(() => _api.CreateClient(actor).ChangeMemberRoleAsync(tenant.Id, memberId, "admin"));

        changed.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await changed.Content.ReadFromJsonAsync<JsonElement>(Cancellation);
        body.GetProperty("userId").GetGuid().ShouldBe(memberId);
        body.GetProperty("email").GetString().ShouldBe(TestEmails.Of("ada@example.com"));
        body.GetProperty("name").GetString().ShouldBe("Ada Lovelace");
        RoleAnswers.Of(body).ShouldBe(RoleAnswers.BuiltIn("admin"));
        body.GetProperty("deleted").GetBoolean().ShouldBeFalse();
        body.GetProperty("joinedAt").GetDateTimeOffset().ShouldBe(joined);
        (await RoleOfAsync(tenant.Id, memberId)).ShouldBe("Admin");
        (await _audit.TenantLogAsync(memberId))
            .ShouldBe($"{tenant.Id}:member.role_changed|User|{await _testData.UserIdOfAsync(actor)}|User|{memberId}|-");
        (await _audit.TenantDetailsAsync(memberId)).ShouldBe(
            $$"""{"newRole": "admin", "oldRole": "member", "newRoleId": "{{await _testData.RoleIdOfAsync(tenant.Id, "Admin")}}", "oldRoleId": "{{await _testData.RoleIdOfAsync(tenant.Id, "Member")}}", "newRoleBuiltIn": true, "oldRoleBuiltIn": true}""");
        await _summaries.ShouldMatchTheRowsAsync(tenant.Id);
    }

    [Fact]
    public async Task ChangeMemberRole_AnAdminMakesAnAdminAMember_ChangesIt()
    {
        var tenant = await _testData.AddTenantAsync();
        var admin = await _testData.AddMemberAsync(tenant.Id, role: "Admin");
        var other = await _testData.UserIdOfAsync(await _testData.AddMemberAsync(tenant.Id, role: "Admin"));

        var changed = await _api.CreateClient(admin).ChangeMemberRoleAsync(tenant.Id, other, "member");

        changed.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await RoleOfAsync(tenant.Id, other)).ShouldBe("Member");
    }

    [Fact]
    public async Task ChangeMemberRole_AnOwnerMakesAMemberAnOwner_ChangesIt()
    {
        var tenant = await _testData.AddTenantAsync();
        var owner = await _testData.AddMemberAsync(tenant.Id, role: "Owner");
        var member = await _testData.UserIdOfAsync(await _testData.AddMemberAsync(tenant.Id));

        var changed = await _api.CreateClient(owner).ChangeMemberRoleAsync(tenant.Id, member, "owner");

        changed.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await RoleOfAsync(tenant.Id, member)).ShouldBe("Owner");
    }

    // docs/flows/member-management.md, check 4: an Admin does not touch an Owner, whatever role it would give.
    [Theory]
    [InlineData("admin")]
    [InlineData("member")]
    public async Task ChangeMemberRole_AnAdminOnAnOwner_IsForbiddenAndKeepsTheRole(string role)
    {
        var tenant = await _testData.AddTenantAsync();
        await _testData.AddMemberAsync(tenant.Id, role: "Owner");
        var admin = await _testData.AddMemberAsync(tenant.Id, role: "Admin");
        var owner = await _testData.UserIdOfAsync(await _testData.AddMemberAsync(tenant.Id, role: "Owner"));

        var changed = await _api.CreateClient(admin).ChangeMemberRoleAsync(tenant.Id, owner, role);

        changed.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await CodeOfAsync(changed)).ShouldBe("member.owner_requires_owner");
        (await RoleOfAsync(tenant.Id, owner)).ShouldBe("Owner");
    }

    [Fact]
    public async Task ChangeMemberRole_AnAdminGivesTheOwnerRole_IsForbidden()
    {
        var tenant = await _testData.AddTenantAsync();
        var admin = await _testData.AddMemberAsync(tenant.Id, role: "Admin");
        var member = await _testData.UserIdOfAsync(await _testData.AddMemberAsync(tenant.Id));

        var changed = await _api.CreateClient(admin).ChangeMemberRoleAsync(tenant.Id, member, "owner");

        changed.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await CodeOfAsync(changed)).ShouldBe("member.owner_requires_owner");
        (await RoleOfAsync(tenant.Id, member)).ShouldBe("Member");
    }

    // K1: an Owner steps down when another Owner exists.
    [Fact]
    public async Task ChangeMemberRole_AnOwnerStepsDownWithAnotherOwner_ChangesIt()
    {
        var tenant = await _testData.AddTenantAsync();
        await _testData.AddMemberAsync(tenant.Id, role: "Owner");
        var owner = await _testData.AddMemberAsync(tenant.Id, role: "Owner");
        var ownerId = await _testData.UserIdOfAsync(owner);

        var changed = await _api.CreateClient(owner).ChangeMemberRoleAsync(tenant.Id, ownerId, "admin");

        changed.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await RoleOfAsync(tenant.Id, ownerId)).ShouldBe("Admin");
        await _summaries.ShouldMatchTheRowsAsync(tenant.Id);
    }

    // docs/flows/member-management.md, check 5: the last Owner keeps the role.
    [Fact]
    public async Task ChangeMemberRole_TheLastOwnerStepsDown_IsAConflictAndKeepsTheRole()
    {
        var tenant = await _testData.AddTenantAsync();
        var owner = await _testData.AddMemberAsync(tenant.Id, role: "Owner");
        var ownerId = await _testData.UserIdOfAsync(owner);

        var changed = await _api.CreateClient(owner).ChangeMemberRoleAsync(tenant.Id, ownerId, "admin");

        changed.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await CodeOfAsync(changed)).ShouldBe("member.last_owner");
        (await RoleOfAsync(tenant.Id, ownerId)).ShouldBe("Owner");
    }

    // K1: an Owner whose user the identity provider deleted still counts, so the other Owner may step down.
    [Fact]
    public async Task ChangeMemberRole_TheOtherOwnerIsADeletedUser_CountsThatOwner()
    {
        var tenant = await _testData.AddTenantAsync();
        var deleted = await _testData.AddMemberAsync(tenant.Id, role: "Owner");
        await _testData.DeleteUserAsync(deleted);
        var owner = await _testData.AddMemberAsync(tenant.Id, role: "Owner");
        var ownerId = await _testData.UserIdOfAsync(owner);

        var changed = await _api.CreateClient(owner).ChangeMemberRoleAsync(tenant.Id, ownerId, "admin");

        changed.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await RoleOfAsync(tenant.Id, ownerId)).ShouldBe("Admin");
    }

    // K1: an Admin may become a Member, and cannot make themselves an Owner.
    [Fact]
    public async Task ChangeMemberRole_AnAdminBecomesAMember_ChangesIt()
    {
        var tenant = await _testData.AddTenantAsync();
        var admin = await _testData.AddMemberAsync(tenant.Id, role: "Admin");
        var adminId = await _testData.UserIdOfAsync(admin);

        var changed = await _api.CreateClient(admin).ChangeMemberRoleAsync(tenant.Id, adminId, "member");

        changed.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await RoleOfAsync(tenant.Id, adminId)).ShouldBe("Member");
    }

    [Fact]
    public async Task ChangeMemberRole_AnAdminMakesThemselvesAnOwner_IsForbidden()
    {
        var tenant = await _testData.AddTenantAsync();
        var admin = await _testData.AddMemberAsync(tenant.Id, role: "Admin");
        var adminId = await _testData.UserIdOfAsync(admin);

        var changed = await _api.CreateClient(admin).ChangeMemberRoleAsync(tenant.Id, adminId, "owner");

        changed.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await CodeOfAsync(changed)).ShouldBe("member.owner_requires_owner");
        (await RoleOfAsync(tenant.Id, adminId)).ShouldBe("Admin");
    }

    // K1 and I1: setting a state twice changes nothing, so the second request answers 200 and writes no second record.
    [Fact]
    public async Task ChangeMemberRole_TheSameRoleTwice_AnswersOkAndRecordsOnce()
    {
        var tenant = await _testData.AddTenantAsync();
        var owner = _api.CreateClient(await _testData.AddMemberAsync(tenant.Id, role: "Owner"));
        var member = await _testData.UserIdOfAsync(await _testData.AddMemberAsync(tenant.Id));
        await _api.WaitingForMessagesAsync(() => owner.ChangeMemberRoleAsync(tenant.Id, member, "admin"));

        var again = await _api.WaitingForMessagesAsync(() => owner.ChangeMemberRoleAsync(tenant.Id, member, "admin"));

        again.StatusCode.ShouldBe(HttpStatusCode.OK);
        RoleAnswers.Of(await again.Content.ReadFromJsonAsync<JsonElement>(Cancellation)).ShouldBe(RoleAnswers.BuiltIn("admin"));
        (await _audit.TenantLogAsync(member)).ShouldNotBeNull().Split(", ").ShouldHaveSingleItem();
    }

    [Fact]
    public async Task ChangeMemberRole_UnknownUser_IsNotFound()
    {
        var tenant = await _testData.AddTenantAsync();
        var owner = await _testData.AddMemberAsync(tenant.Id, role: "Owner");

        var changed = await _api.CreateClient(owner).ChangeMemberRoleAsync(tenant.Id, Guid.NewGuid(), "admin");

        changed.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await CodeOfAsync(changed)).ShouldBe("member.not_found");
    }

    // Row level security hides another tenant's member, so their id answers as an unknown one.
    [Fact]
    public async Task ChangeMemberRole_AnotherTenantsMember_IsNotFoundAndKeepsTheRole()
    {
        var tenant = await _testData.AddTenantAsync();
        var other = await _testData.AddTenantAsync();
        var owner = await _testData.AddMemberAsync(tenant.Id, role: "Owner");
        var stranger = await _testData.UserIdOfAsync(await _testData.AddMemberAsync(other.Id));

        var changed = await _api.CreateClient(owner).ChangeMemberRoleAsync(tenant.Id, stranger, "admin");

        changed.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await CodeOfAsync(changed)).ShouldBe("member.not_found");
        (await RoleOfAsync(other.Id, stranger)).ShouldBe("Member");
    }

    [Fact]
    public async Task ChangeMemberRole_AsAMember_IsForbidden()
    {
        var tenant = await _testData.AddTenantAsync();
        var member = await _testData.AddMemberAsync(tenant.Id);
        var other = await _testData.UserIdOfAsync(await _testData.AddMemberAsync(tenant.Id));

        var changed = await _api.CreateClient(member).ChangeMemberRoleAsync(tenant.Id, other, "admin");

        changed.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await RoleOfAsync(tenant.Id, other)).ShouldBe("Member");
    }

    // K6j: the only two Owners demote each other at the same moment. The tenant row lock runs the two changes one after the other. The
    // second runs as an Admin, who may not touch an Owner (docs/flows/member-management.md, check 4), so one Owner remains.
    [Fact]
    public async Task ChangeMemberRole_TheOnlyTwoOwnersDemoteEachOtherAtOnce_LeaveOneOwner()
    {
        var tenant = await _testData.AddTenantAsync();
        var one = await _testData.AddMemberAsync(tenant.Id, role: "Owner");
        var other = await _testData.AddMemberAsync(tenant.Id, role: "Owner");
        var oneId = await _testData.UserIdOfAsync(one);
        var otherId = await _testData.UserIdOfAsync(other);

        var responses = await database.AtOnceAsync(
            tenant.Id,
            () => _api.CreateClient(one).ChangeMemberRoleAsync(tenant.Id, otherId, "admin"),
            () => _api.CreateClient(other).ChangeMemberRoleAsync(tenant.Id, oneId, "admin"));

        responses.Select(response => response.StatusCode).Order().ShouldBe([HttpStatusCode.OK, HttpStatusCode.Forbidden]);
        (await CodeOfAsync(responses.Single(response => response.StatusCode == HttpStatusCode.Forbidden))).ShouldBe("member.owner_requires_owner");
        (await OwnersOfAsync(tenant.Id)).ShouldBe(1);
        await _summaries.ShouldMatchTheRowsAsync(tenant.Id);
    }

    // docs/flows/member-management.md, check 1: an Owner removes another Owner while that Owner's role change waits for the tenant's lock.
    // The change then runs for a user who is no longer a member, to whom the tenant does not exist (T3).
    [Fact]
    public async Task ChangeMemberRole_ByAnOwnerRemovedWhileItWaited_IsNotFoundAndChangesNothing()
    {
        var tenant = await _testData.AddTenantAsync();
        var remover = await _testData.AddMemberAsync(tenant.Id, role: "Owner");
        var removed = await _testData.AddMemberAsync(tenant.Id, role: "Owner");
        var removedId = await _testData.UserIdOfAsync(removed);
        var member = await _testData.UserIdOfAsync(await _testData.AddMemberAsync(tenant.Id));

        var responses = await database.OneAfterTheOtherAsync(
            tenant.Id,
            () => _api.CreateClient(remover).RemoveMemberAsync(tenant.Id, removedId),
            () => _api.CreateClient(removed).ChangeMemberRoleAsync(tenant.Id, member, "admin"));

        responses[0].StatusCode.ShouldBe(HttpStatusCode.NoContent);
        responses[1].StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await CodeOfAsync(responses[1])).ShouldBe("tenant.not_found");
        (await RoleOfAsync(tenant.Id, member)).ShouldBe("Member");
    }

    // Step r4b: the role is required and is its id: a request without one, with a name in place of an id, with a number or with a role
    // name in the old field is refused before the handler, and never falls back to an empty id.
    [Theory]
    [InlineData("{}")]
    [InlineData("""{ "roleId": "Root" }""")]
    [InlineData("""{ "roleId": 0 }""")]
    [InlineData("""{ "roleId": "owner" }""")]
    [InlineData("""{ "roleId": null }""")]
    [InlineData("""{ "role": "admin" }""")]
    public async Task ChangeMemberRole_WithoutAValidRole_IsABadRequestAndKeepsTheRole(string body)
    {
        var tenant = await _testData.AddTenantAsync();
        var owner = await _testData.AddMemberAsync(tenant.Id, role: "Owner");
        var member = await _testData.UserIdOfAsync(await _testData.AddMemberAsync(tenant.Id));

        var changed = await _api.CreateClient(owner).PatchAsync(
            $"/v1/tenants/{tenant.Id}/members/{member}", new StringContent(body, Encoding.UTF8, "application/json"), Cancellation);

        changed.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await RoleOfAsync(tenant.Id, member)).ShouldBe("Member");
    }

    // K3: an entry holds ids and roles, never the member's name or email address.
    [Fact]
    public async Task ChangeMemberRole_AMemberWithAProfile_LeavesTheNameAndTheEmailOutOfTheAuditLog()
    {
        var tenant = await _testData.AddTenantAsync();
        var owner = await _testData.AddMemberAsync(tenant.Id, role: "Owner");
        var member = await _testData.UserIdOfAsync(
            await _testData.AddMemberAsync(tenant.Id, await _testData.AddUserAsync(email: TestEmails.Of("grace@example.com"), name: "Grace Hopper")));

        await _api.WaitingForMessagesAsync(() => _api.CreateClient(owner).ChangeMemberRoleAsync(tenant.Id, member, "admin"));

        (await _audit.TenantLogAsync(member)).ShouldNotBeNull();
        (await _audit.TenantRecordsHoldingAsync(tenant.Id, "@")).ShouldBe(0);
        (await _audit.TenantRecordsHoldingAsync(tenant.Id, "Grace")).ShouldBe(0);
        (await _audit.TenantRecordsHoldingAsync(tenant.Id, "Hopper")).ShouldBe(0);
    }

    // A3: a member is given a custom role by its id, and answers it as a built-in role.
    [Fact]
    public async Task ChangeMemberRole_ToACustomRole_ChangesIt()
    {
        var tenant = await _testData.AddTenantAsync();
        var owner = await _testData.AddMemberAsync(tenant.Id, role: "Owner");
        var member = await _testData.UserIdOfAsync(await _testData.AddMemberAsync(tenant.Id));
        var roleId = await _testData.AddCustomRoleAsync(tenant.Id, "Billing", "tenant.members.read");

        var changed = await _api.CreateClient(owner).ChangeMemberRoleAsync(tenant.Id, member, roleId.ToString());

        changed.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await changed.Content.ReadFromJsonAsync<JsonElement>(Cancellation);
        RoleAnswers.Of(body).ShouldBe(RoleAnswers.Custom("Billing"));
        body.GetProperty("role").GetProperty("id").GetGuid().ShouldBe(roleId);
    }

    [Fact]
    public async Task ChangeMemberRole_ToARoleOfAnotherTenant_IsNotFoundAndKeepsTheRole()
    {
        var tenant = await _testData.AddTenantAsync();
        var owner = await _testData.AddMemberAsync(tenant.Id, role: "Owner");
        var member = await _testData.UserIdOfAsync(await _testData.AddMemberAsync(tenant.Id));
        var other = await _testData.AddTenantAsync();

        var changed = await _api.CreateClient(owner).ChangeMemberRoleAsync(tenant.Id, member, (await _testData.RoleIdOfAsync(other.Id, "Admin")).ToString());

        changed.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await CodeOfAsync(changed)).ShouldBe("role.not_found");
        (await RoleOfAsync(tenant.Id, member)).ShouldBe("Member");
    }

    // Decision 2 of step r4b: nobody gives a role stronger than their own.
    [Fact]
    public async Task ChangeMemberRole_ToARoleStrongerThanTheActors_IsForbiddenAsAnEscalation()
    {
        var tenant = await _testData.AddTenantAsync();
        var lead = await _testData.AddCustomRoleAsync(tenant.Id, "Lead", "tenant.members.update", "tenant.roles.read", "tenant.members.read", "tenant.profile.read");
        var actor = await _testData.AddMemberWithRoleAsync(tenant.Id, lead);
        var member = await _testData.UserIdOfAsync(await _testData.AddMemberAsync(tenant.Id));

        var changed = await _api.CreateClient(actor).ChangeMemberRoleAsync(tenant.Id, member, "admin");

        changed.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await CodeOfAsync(changed)).ShouldBe("role.escalation");
        (await RoleOfAsync(tenant.Id, member)).ShouldBe("Member");
    }

    // Decision 2 of step r4b: nobody acts on a member whose role is stronger than their own.
    [Fact]
    public async Task ChangeMemberRole_AMemberWhoseRoleIsStrongerThanTheActors_IsForbiddenAsAnEscalation()
    {
        var tenant = await _testData.AddTenantAsync();
        var lead = await _testData.AddCustomRoleAsync(tenant.Id, "Lead", "tenant.members.update", "tenant.roles.read", "tenant.members.read", "tenant.profile.read");
        var actor = await _testData.AddMemberWithRoleAsync(tenant.Id, lead);
        var admin = await _testData.UserIdOfAsync(await _testData.AddMemberAsync(tenant.Id, role: "Admin"));

        var changed = await _api.CreateClient(actor).ChangeMemberRoleAsync(tenant.Id, admin, "member");

        changed.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await CodeOfAsync(changed)).ShouldBe("role.escalation");
        (await RoleOfAsync(tenant.Id, admin)).ShouldBe("Admin");
    }

    [Fact]
    public async Task ChangeMemberRole_RolesTheActorHoldsExactly_ChangesIt()
    {
        var tenant = await _testData.AddTenantAsync();
        var lead = await _testData.AddCustomRoleAsync(
            tenant.Id, "Lead", ["tenant.members.update", "tenant.roles.read", "tenant.members.read", "tenant.profile.read", .. ProductIntegrationRows.MemberPermissions]);
        var actor = await _testData.AddMemberWithRoleAsync(tenant.Id, lead);
        var member = await _testData.UserIdOfAsync(await _testData.AddMemberAsync(tenant.Id));

        var changed = await _api.CreateClient(actor).ChangeMemberRoleAsync(tenant.Id, member, lead.ToString());

        changed.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ChangeMemberRole_ToACustomRoleWhenTheFeatureIsOff_IsForbiddenWithTheKey()
    {
        var (tenantId, owner) = await PlanAnswers.FreeTenantAsync(_testData, _api);
        var role = await _testData.AddCustomRoleAsync(tenantId, "Viewer", "tenant.profile.read");
        var member = await _testData.AddMemberAsync(tenantId);

        var changed = await owner.ChangeMemberRoleAsync(tenantId, await _testData.UserIdOfAsync(member), role.ToString());

        await PlanAnswers.ShouldBeUnavailableAsync(changed);
    }

    [Fact]
    public async Task ChangeMemberRole_ToABuiltInRoleWhenTheFeatureIsOff_ChangesIt()
    {
        var (tenantId, owner) = await PlanAnswers.FreeTenantAsync(_testData, _api);
        var role = await _testData.AddCustomRoleAsync(tenantId, "Viewer", "tenant.profile.read");
        var member = await _testData.AddMemberWithRoleAsync(tenantId, role);

        var changed = await _api.WaitingForMessagesAsync(async () => await owner.ChangeMemberRoleAsync(tenantId, await _testData.UserIdOfAsync(member), "member"));

        changed.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    // Step 40: a Billing manager takes no seat, so a role that takes one needs a free seat; the change to Billing manager frees one.
    [Fact]
    public async Task ChangeMemberRole_ABillingManagerToMemberWhenTheSeatsAreFull_IsAConflictWithTheKey()
    {
        var (tenantId, owner) = await PlanAnswers.TenantWithMembersMaxAsync(_testData, _api, membersMax: 1);
        var billing = await _testData.UserIdOfAsync(await _testData.AddMemberAsync(tenantId, role: "BillingManager"));

        var changed = await owner.ChangeMemberRoleAsync(tenantId, billing, "member");

        changed.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var problem = await changed.Content.ReadFromJsonAsync<JsonElement>(Cancellation);
        (problem.GetProperty("code").GetString(), problem.GetProperty("entitlement").GetString()).ShouldBe(("plan.limit_reached", "members.max"));
        (await RoleOfAsync(tenantId, billing)).ShouldBe("BillingManager");
    }

    [Fact]
    public async Task ChangeMemberRole_AMemberToBillingManagerWhenTheSeatsAreFull_ChangesIt()
    {
        var (tenantId, owner) = await PlanAnswers.TenantWithMembersMaxAsync(_testData, _api, membersMax: 2);
        var member = await _testData.UserIdOfAsync(await _testData.AddMemberAsync(tenantId));

        var changed = await _api.WaitingForMessagesAsync(() => owner.ChangeMemberRoleAsync(tenantId, member, "billing_manager"));

        changed.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await RoleOfAsync(tenantId, member)).ShouldBe("BillingManager");
        await _summaries.ShouldMatchTheRowsAsync(tenantId);
    }

    // Step 40, billing per person: a Billing manager takes no seat (A2), so the role change sets the fee per person at Stripe.
    [Fact]
    public async Task ChangeMemberRole_ToBillingManagerInATenantThatPays_SetsItsSeatsAtStripe()
    {
        await _api.DisposeAsync();
        _api = new ApiFactory(database.ConnectionStringFor(DatabaseRoles.Application), settings: BillingRequests.On);
        var tenants = new PayingTenants(database, _api);
        await tenants.AddPlansAsync();
        var (tenantId, _) = await tenants.PayingAsync(tenants.Team);
        var member = await _testData.UserIdOfAsync(await _testData.AddMemberAsync(tenantId));

        await _api.WaitingForMessagesAsync(() => _api.CreateClient(tenants.OwnerOf(tenantId)).ChangeMemberRoleAsync(tenantId, member, "billing_manager"));

        _api.Billing.Seats.ShouldBe([($"sub_{tenantId:N}", 1)]);
    }

    private static async Task<string?> CodeOfAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<ProblemDetails>(Cancellation))!.Extensions["code"]?.ToString();

    private Task<string?> RoleOfAsync(Guid tenantId, Guid userId) =>
        database.ScalarAsSuperuserAsync<string>(
            $"""
            SELECT roles.built_in FROM control_plane.memberships JOIN control_plane.roles ON roles.id = memberships.role_id
            WHERE memberships.tenant_id = '{tenantId}' AND memberships.user_id = '{userId}'
            """);

    private Task<long> OwnersOfAsync(Guid tenantId) =>
        database.ScalarAsSuperuserAsync<long>(
            $"""
            SELECT count(*) FROM control_plane.memberships JOIN control_plane.roles ON roles.id = memberships.role_id
            WHERE memberships.tenant_id = '{tenantId}' AND roles.built_in = 'Owner'
            """);
}
