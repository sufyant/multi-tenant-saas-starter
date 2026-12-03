import type { Page, Route } from "@playwright/test";
import {
  AuditActorResponseKind,
  type AuditEntryResponse,
  AuditOperation,
  AuditTargetResponseKind,
  BuiltInRole,
  type CreateTenantRequest,
  type CursorPageOfAuditEntryResponse,
  type DataExportResponse,
  EntitlementOverrideResponseState,
  type EntitlementValueResponse,
  ErrorCode,
  FeatureFlagResponseType,
  FeatureKey,
  InvitationResponseState,
  Language,
  LimitKey,
  type MakeOwnerRequest,
  type MeResponse,
  NotificationLinkResponseKind,
  type NotificationResponse,
  NotificationType,
  type PlanResponse,
  type RenameMeRequest,
  type RoleResponse,
  type TenantDetailResponse,
  type TenantFeatureFlagResponse,
  TenantFeatureFlagResponseReason,
  type TenantListItemResponse,
  type TenantPlanResponse,
  TenantResponseStatus,
  TenantSuspendedDetailsResponseOperation,
  type UserDetailResponse,
  type UserMembershipResponse,
  UserMembershipResponseTenantStatus,
  type UserResponse,
  UserResponseStatus,
} from "@repo/api-client";

// The API at the browser's door: the page's calls to /api/v1 get these answers, so a page test needs no API and no database.
// The BFF has its own tests (src/app/api/[...path]/route.test.ts).
export const me = (language: Language): MeResponse => ({
  id: "0198f0a2-7b3c-7c1d-9a4e-2f6b8c0d1e30",
  email: "admin@starter.example",
  name: "Sam Kelly",
  isSystemAdmin: true,
  language,
  timeZone: "Europe/Dublin",
  createdTenantCount: 0,
});

export async function mockApi(
  page: Page,
  language: Language = Language.En,
): Promise<void> {
  await page.route("**/api/v1/me", (route) =>
    route.fulfill({ json: me(language) }),
  );
  await mockDataExport(page);
}

/** RenameMe saves the names, and GetMe answers them from then on, as the API does. It records each body. */
export async function mockRename(
  page: Page,
  language: Language,
  bodies: RenameMeRequest[] = [],
): Promise<void> {
  let person = me(language);
  await page.route("**/api/v1/me", (route) => {
    const body = route.request().postDataJSON() as RenameMeRequest | null;
    if (body) {
      bodies.push(body);
      person = { ...person, ...body };
    }
    return route.fulfill({ json: person });
  });
}

const day = 24 * 60 * 60 * 1000;
const inDays = (days: number) =>
  new Date(Date.now() + days * day).toISOString();

export const problem = (status: number, code: ErrorCode) => ({
  status,
  json: { status, title: "Refused", code, traceId: "00-e2e" },
});

const tenant = (
  id: string,
  name: string,
  slug: string,
  status: TenantResponseStatus,
  fields: Partial<TenantDetailResponse> = {},
): TenantDetailResponse => ({
  id,
  name,
  slug,
  status,
  createdAt: inDays(-90),
  suspensionReason: null,
  closedAt: null,
  purgedAt: null,
  reopenableUntil: null,
  purgeWarningAt: null,
  memberCount: 0,
  freeMemberCount: 0,
  ownerCount: 0,
  owners: [],
  ownerInvitation: null,
  pendingInvitationCount: 0,
  createdBy: null,
  suspendedAt: null,
  suspendedBy: null,
  closedBy: null,
  purgeStartedAt: null,
  ...fields,
});

/**
 * The organisations of the boards, one of each state a page shows: Northwind with its Owner, Atlas waiting for its Owner,
 * Shannon suspended, Kestrel closed with its warning date ahead, and Liffey deleted. The dates are relative to now, as the API's.
 */
export const organisations = {
  northwind: tenant(
    "0198f0a2-0000-7000-8000-00000000a001",
    "Northwind Traders",
    "northwind",
    TenantResponseStatus.Active,
    {
      memberCount: 6,
      ownerCount: 1,
      owners: [
        {
          userId: "0198f0a2-0000-7000-8000-00000000b003",
          name: "Ayşe Yılmaz",
          email: "ayse@northwind.io",
        },
      ],
    },
  ),
  atlas: tenant(
    "0198f0a2-0000-7000-8000-00000000a002",
    "Atlas Logistics",
    "atlas",
    TenantResponseStatus.Active,
    {
      memberCount: 1,
      ownerInvitation: {
        email: "owner@atlas.example",
        expiresAt: inDays(5),
        state: InvitationResponseState.Pending,
        language: Language.En,
        sentAt: inDays(-1),
      },
    },
  ),
  shannon: tenant(
    "0198f0a2-0000-7000-8000-00000000a003",
    "Shannon Studio",
    "shannon",
    TenantResponseStatus.Suspended,
    { memberCount: 4, ownerCount: 1, suspensionReason: "Unpaid invoice" },
  ),
  kestrel: tenant(
    "0198f0a2-0000-7000-8000-00000000a004",
    "Kestrel Labs",
    "kestrel",
    TenantResponseStatus.Closed,
    {
      memberCount: 3,
      ownerCount: 1,
      closedAt: inDays(-10),
      reopenableUntil: inDays(20),
      purgeWarningAt: inDays(13),
    },
  ),
  liffey: tenant(
    "0198f0a2-0000-7000-8000-00000000a005",
    "Liffey Design",
    "liffey",
    TenantResponseStatus.Purged,
    { closedAt: inDays(-40), purgedAt: inDays(-10) },
  ),
};

/** The organisation that Create organisation makes: GetTenant answers it once the 201 named it. */
export const created = tenant(
  "0198f0a2-0000-7000-8000-00000000a006",
  "Corrib Analytics",
  "corrib",
  TenantResponseStatus.Active,
  {
    ownerInvitation: {
      email: "owner@corrib.example",
      expiresAt: inDays(7),
      state: InvitationResponseState.Pending,
      language: Language.En,
      sentAt: inDays(0),
    },
  },
);

export const listItem = ({
  owners: _,
  purgeWarningAt: __,
  createdBy: ___,
  suspendedAt: ____,
  suspendedBy: _____,
  closedBy: ______,
  purgeStartedAt: _______,
  ...item
}: TenantDetailResponse): TenantListItemResponse => ({
  ...item,
  plan: { id: "0198f0a2-0000-7000-8000-00000000f001", name: "Team" },
});

const person = (
  id: string,
  name: string | null,
  email: string | null,
  fields: Partial<UserResponse> = {},
): UserResponse => ({
  id,
  email,
  name,
  status: UserResponseStatus.Active,
  isSystemAdmin: false,
  isRootSystemAdmin: false,
  systemAdminGrantedAt: null,
  membershipCount: 0,
  createdAt: "2026-01-05T09:00:00Z",
  ...fields,
});

/**
 * The users of the boards: the root admin, whom the configuration names and who has no names yet; Sam, the signed-in admin
 * of `me`; Ayşe, the Owner of Northwind and a member of Atlas; John, who becomes a system admin; Mehmet, suspended; and a
 * deleted user, who has no name and no email.
 */
export const users = {
  root: person(
    "0198f0a2-0000-7000-8000-00000000b001",
    null,
    "root@starter.example",
    {
      isSystemAdmin: true,
      isRootSystemAdmin: true,
      systemAdminGrantedAt: "2026-01-02T08:00:00Z",
    },
  ),
  sam: person(me(Language.En).id, "Sam Kelly", me(Language.En).email, {
    isSystemAdmin: true,
    systemAdminGrantedAt: "2026-02-10T09:30:00Z",
  }),
  ayse: person(
    "0198f0a2-0000-7000-8000-00000000b003",
    "Ayşe Yılmaz",
    "ayse@northwind.io",
    { membershipCount: 2, createdAt: "2026-03-03T09:20:00Z" },
  ),
  john: person(
    "0198f0a2-0000-7000-8000-00000000b004",
    "John Byrne",
    "john@kestrel.example",
    { membershipCount: 1, createdAt: "2026-03-09T08:00:00Z" },
  ),
  mehmet: person(
    "0198f0a2-0000-7000-8000-00000000b005",
    "Mehmet Kaya",
    "mehmet@shannon.example",
    {
      status: UserResponseStatus.Suspended,
      membershipCount: 1,
      createdAt: "2026-04-11T16:05:00Z",
    },
  ),
  deleted: person("0198f0a2-0000-7000-8000-00000000b006", null, null, {
    status: UserResponseStatus.Deleted,
    createdAt: "2026-05-20T12:00:00Z",
  }),
};

const role = (name: BuiltInRole): RoleResponse => ({
  id: `0198f0a2-0000-7000-8000-0000000000f${name === BuiltInRole.Owner ? 1 : 3}`,
  name,
  builtIn: true,
});

const membership = (
  organisation: TenantDetailResponse,
  name: BuiltInRole,
  joinedAt: string,
): UserMembershipResponse => ({
  tenantId: organisation.id,
  tenantName: organisation.name,
  tenantSlug: organisation.slug,
  tenantStatus: UserMembershipResponseTenantStatus.Active,
  role: role(name),
  joinedAt,
  lastOwner: name === BuiltInRole.Owner,
});

/** Ayşe's page: the Owner of Northwind, so Make Owner is off there, and a Member of Atlas, where it is on. */
export const ayseDetail: UserDetailResponse = {
  ...users.ayse,
  terms: { inForce: null, scheduled: null },
  suspendedAt: null,
  suspendedBy: null,
  suspensionReason: null,
  systemAdminGrantedBy: null,
  memberships: [
    membership(
      organisations.northwind,
      BuiltInRole.Owner,
      "2026-03-03T09:20:00Z",
    ),
    membership(organisations.atlas, BuiltInRole.Member, "2026-06-02T10:15:00Z"),
  ],
};

const entry = (
  id: string,
  occurredAt: string,
  operation: AuditOperation,
  target: { kind: AuditTargetResponseKind; id: string; name: string | null },
  details: AuditEntryResponse["details"] = null,
): AuditEntryResponse => ({
  id,
  occurredAt,
  operation,
  details,
  actor: {
    kind: AuditActorResponseKind.User,
    userId: users.sam.id,
    displayName: "Sam Kelly",
    deleted: false,
  },
  target: {
    ...target,
    deleted: target.kind === AuditTargetResponseKind.User ? false : null,
    email: null,
  },
});

const ofTenant = ({ id, name }: TenantDetailResponse) => ({
  kind: AuditTargetResponseKind.Tenant,
  id,
  name,
});

/** The platform's log, newest first: each entry names the tenant it is about, so an organisation's tab holds its own. */
export const platformLog: (AuditEntryResponse & { tenantId: string | null })[] =
  [
    {
      ...entry(
        "0198f0a2-0000-7000-8000-00000000e001",
        "2026-10-16T08:40:00Z",
        AuditOperation.TenantCreated,
        ofTenant(organisations.atlas),
      ),
      tenantId: organisations.atlas.id,
    },
    {
      ...entry(
        "0198f0a2-0000-7000-8000-00000000e002",
        "2026-10-15T16:20:00Z",
        AuditOperation.TenantSuspended,
        ofTenant(organisations.shannon),
        {
          operation: TenantSuspendedDetailsResponseOperation.TenantSuspended,
          reason: "Unpaid invoice",
        },
      ),
      tenantId: organisations.shannon.id,
    },
    {
      ...entry(
        "0198f0a2-0000-7000-8000-00000000e003",
        "2026-10-14T11:05:00Z",
        AuditOperation.SystemAdminGranted,
        {
          kind: AuditTargetResponseKind.User,
          id: users.sam.id,
          name: "Sam Kelly",
        },
      ),
      tenantId: null,
    },
    {
      ...entry(
        "0198f0a2-0000-7000-8000-00000000e004",
        "2026-10-02T09:00:00Z",
        AuditOperation.TenantClosed,
        ofTenant(organisations.kestrel),
      ),
      tenantId: organisations.kestrel.id,
    },
  ];

/**
 * ListTenants over a list of organisations, as the API answers it: the statuses asked, the search over the name and the address,
 * and the count of each status over every organisation, which no search changes (`statusCounts`).
 */
export const tenantsPage = (
  all: TenantListItemResponse[],
  params: URLSearchParams,
) => {
  const statuses = params.getAll("status");
  const q = params.get("q")?.toLocaleLowerCase("en");
  const found = all.filter(
    (organisation) =>
      !q ||
      [organisation.name, organisation.slug].some((text) =>
        text.toLocaleLowerCase("en").includes(q),
      ),
  );
  const items = found.filter(
    (organisation) =>
      statuses.length === 0 || statuses.includes(organisation.status),
  );
  const count = (status: TenantResponseStatus) =>
    all.filter((organisation) => organisation.status === status).length;
  return {
    items,
    page: 1,
    pageSize: 50,
    total: items.length,
    statusCounts: {
      active: count(TenantResponseStatus.Active),
      suspended: count(TenantResponseStatus.Suspended),
      closed: count(TenantResponseStatus.Closed),
      purging: count(TenantResponseStatus.Purging),
      purged: count(TenantResponseStatus.Purged),
    },
  };
};

/** What the platform's pages read: GetMe, the organisations, the users and the platform's log. */
/** The flags on for Northwind Traders (4.09). */
export const northwindFlags: TenantFeatureFlagResponse[] = [
  {
    key: "members.new_table",
    type: FeatureFlagResponseType.Release,
    reason: TenantFeatureFlagResponseReason.Listed,
    percentage: 0,
  },
  {
    key: "roles.bulk_edit",
    type: FeatureFlagResponseType.Release,
    reason: TenantFeatureFlagResponseReason.Listed,
    percentage: 10,
  },
  {
    key: "activity.export_v2",
    type: FeatureFlagResponseType.Release,
    reason: TenantFeatureFlagResponseReason.Everyone,
    percentage: 0,
  },
  {
    key: "users.search_v2",
    type: FeatureFlagResponseType.Release,
    reason: TenantFeatureFlagResponseReason.Everyone,
    percentage: 0,
  },
  {
    key: "emails.send",
    type: FeatureFlagResponseType.KillSwitch,
    reason: TenantFeatureFlagResponseReason.Everyone,
    percentage: 0,
  },
];

export async function mockPlatform(
  page: Page,
  language: Language = Language.En,
): Promise<void> {
  await mockApi(page, language);
  await page.route("**/api/v1/platform/audit-log/retention", (route) =>
    route.fulfill({ json: { days: 365 } }),
  );
  const details = [...Object.values(organisations), created];
  await page.route("**/api/v1/platform/tenants*", (route) =>
    route.fulfill({
      json: tenantsPage(
        Object.values(organisations).map(listItem),
        new URL(route.request().url()).searchParams,
      ),
    }),
  );
  // The flags on for an organisation (4.09): the frame's five for every organisation.
  await page.route("**/api/v1/platform/tenants/*/feature-flags", (route) =>
    route.fulfill({ json: northwindFlags }),
  );
  await page.route("**/api/v1/platform/tenants/*", (route) => {
    const id = new URL(route.request().url()).pathname.split("/").at(-1);
    const found = details.find((organisation) => organisation.id === id);
    return route.fulfill(
      found ? { json: found } : problem(404, ErrorCode.TenantNotFound),
    );
  });
  await page.route("**/api/v1/platform/users*", (route) => {
    const params = new URL(route.request().url()).searchParams;
    const q = params.get("q")?.toLocaleLowerCase("en");
    // The email filter keeps the whole address, case ignored (the API's catalog, ListUsers).
    const email = params.get("email")?.toLocaleLowerCase("en");
    const items = Object.values(users).filter(
      (user) =>
        (params.get("isSystemAdmin") !== "true" || user.isSystemAdmin) &&
        (!email || user.email?.toLocaleLowerCase("en") === email) &&
        (!q ||
          [user.name, user.email].some((text) =>
            text?.toLocaleLowerCase("en").includes(q),
          )),
    );
    return route.fulfill({
      json: {
        items,
        page: 1,
        pageSize: 20,
        total: items.length,
        statusCounts: { active: 0, suspended: 0, deleted: 0 },
      },
    });
  });
  await page.route(`**/api/v1/platform/users/${users.ayse.id}`, (route) =>
    route.fulfill({ json: ayseDetail }),
  );
  await mockPlans(page);
  await page.route("**/api/v1/platform/audit-log*", (route) => {
    const tenantId = new URL(route.request().url()).searchParams.get(
      "tenantId",
    );
    const answer: CursorPageOfAuditEntryResponse = {
      items: platformLog
        .filter((item) => !tenantId || item.tenantId === tenantId)
        .map(({ tenantId: _, ...item }) => item),
      nextCursor: null,
    };
    return route.fulfill({ json: answer });
  });
}

/** CreateTenant answers 201 with the new organisation's address in `Location`, as the API does. It records each body. */
export async function mockCreate(
  page: Page,
  bodies: CreateTenantRequest[] = [],
): Promise<void> {
  await page.route("**/api/v1/platform/tenants", (route) => {
    if (route.request().method() !== "POST") return route.fallback();
    bodies.push(route.request().postDataJSON() as CreateTenantRequest);
    const { owners: _, purgeWarningAt: __, ...answer } = created;
    return route.fulfill({
      status: 201,
      headers: { Location: `/v1/platform/tenants/${created.id}` },
      json: { ...listItem(created), ...answer },
    });
  });
}

/**
 * CloseTenant closes Northwind and ReopenTenant opens it again: from then on GetTenant answers the state of the last call, closed
 * with the API's reopen date or active.
 */
export async function mockClose(page: Page): Promise<void> {
  const { northwind } = organisations;
  let closed = false;
  await page.route(
    `**/api/v1/platform/tenants/${northwind.id}/close`,
    (route) => {
      closed = true;
      return route.fulfill({
        json: { ...northwind, status: TenantResponseStatus.Closed },
      });
    },
  );
  await page.route(
    `**/api/v1/platform/tenants/${northwind.id}/reopen`,
    (route) => {
      closed = false;
      return route.fulfill({ json: northwind });
    },
  );
  await page.route(`**/api/v1/platform/tenants/${northwind.id}`, (route) =>
    route.fulfill({
      json: closed
        ? {
            ...northwind,
            status: TenantResponseStatus.Closed,
            closedAt: new Date().toISOString(),
            reopenableUntil: inDays(30),
          }
        : northwind,
    }),
  );
}

/** MakeOwner answers the membership with the Owner role, and records each body. */
export async function mockMakeOwner(
  page: Page,
  bodies: MakeOwnerRequest[] = [],
): Promise<void> {
  const atlas = ayseDetail.memberships[1] as UserMembershipResponse;
  await page.route(
    `**/api/v1/platform/tenants/${atlas.tenantId}/owners`,
    (route) => {
      bodies.push(route.request().postDataJSON() as MakeOwnerRequest);
      return route.fulfill({
        json: { ...atlas, role: role(BuiltInRole.Owner), lastOwner: false },
      });
    },
  );
}

/**
 * GrantSystemAdmin for John: the first `refusals` requests answer 403 `system_admin.reverification_required` (the API's A6a),
 * the next one John as a system admin. It records the Idempotency-Key of each request.
 */
export async function mockGrant(
  page: Page,
  { refusals = 0, keys = [] }: { refusals?: number; keys?: string[] } = {},
): Promise<void> {
  await page.route(
    `**/api/v1/platform/users/${users.john.id}/system-admin`,
    (route) => {
      keys.push(route.request().headers()["idempotency-key"] ?? "");
      if (keys.length <= refusals)
        return route.fulfill(
          problem(403, ErrorCode.SystemAdminReverificationRequired),
        );
      return route.fulfill({
        json: {
          ...users.john,
          isSystemAdmin: true,
          systemAdminGrantedAt: new Date().toISOString(),
        },
      });
    },
  );
}

const value = (
  values: Partial<EntitlementValueResponse>,
): EntitlementValueResponse => ({
  enabled: null,
  maximum: null,
  unlimited: false,
  ...values,
});

const plan = (
  id: string,
  name: string,
  tenantCount: number,
  entitlements: PlanResponse["entitlements"],
  isDefault = false,
): PlanResponse => ({
  id,
  name,
  isDefault,
  tenantCount,
  entitlements,
  currency: "EUR",
  prices: {
    baseMonthly: 0,
    perPersonMonthly: 0,
    baseYearly: 0,
    perPersonYearly: 0,
  },
  meters: [],
  createdAt: "2026-09-01T09:00:00Z",
});

/** The plans of the Plans boards: Free, the default; Pro; Partner. */
export const plans = {
  free: plan(
    "0198f0a2-0000-7000-8000-00000000c001",
    "Free",
    1,
    {
      [FeatureKey.RolesCustom]: value({ enabled: false }),
      [LimitKey.RolesCustomMax]: value({ maximum: 0 }),
      [LimitKey.MembersMax]: value({ maximum: 5 }),
    },
    true,
  ),
  pro: plan("0198f0a2-0000-7000-8000-00000000c002", "Pro", 6, {
    [FeatureKey.RolesCustom]: value({ enabled: true }),
    [LimitKey.RolesCustomMax]: value({ maximum: 20 }),
    [LimitKey.MembersMax]: value({ unlimited: true }),
  }),
  partner: plan("0198f0a2-0000-7000-8000-00000000c003", "Partner", 0, {
    [FeatureKey.RolesCustom]: value({ enabled: true }),
    [LimitKey.RolesCustomMax]: value({ maximum: 50 }),
    [LimitKey.MembersMax]: value({ unlimited: true }),
  }),
};

/** An organisation's Plan section, as the OrgPlan board draws Burren Supply: Pro, with an override of the custom roles limit. */
export const tenantPlan = (tenantId: string): TenantPlanResponse => ({
  tenantId,
  plan: { id: plans.pro.id, name: plans.pro.name },
  trial: null,
  entitlements: [
    {
      key: FeatureKey.RolesCustom,
      isFeature: true,
      planValue: value({ enabled: true }),
      override: null,
      effective: value({ enabled: true }),
      count: 4,
    },
    {
      key: LimitKey.RolesCustomMax,
      isFeature: false,
      planValue: value({ maximum: 20 }),
      override: {
        value: value({ maximum: 25 }),
        expiresAt: inDays(60),
        state: EntitlementOverrideResponseState.Active,
        reason: "Moving their old roles over; review at year end.",
        setById: "0198f0a2-7b3c-7c1d-9a4e-2f6b8c0d1e30",
        setBy: { name: "Sam Kelly", deleted: false },
        setAt: inDays(-2),
      },
      effective: value({ maximum: 25 }),
      count: 4,
    },
    {
      key: LimitKey.MembersMax,
      isFeature: false,
      planValue: value({ unlimited: true }),
      override: null,
      effective: value({ unlimited: true }),
      count: 6,
    },
  ],
});

/** What the plan pages read: ListPlans, GetPlan, GetMeters (the template defines no meter) and each organisation's GetTenantPlan. */
async function mockPlans(page: Page): Promise<void> {
  const all = Object.values(plans);
  await page.route("**/api/v1/platform/meters", (route) =>
    route.fulfill({ json: { meters: [] } }),
  );
  await page.route("**/api/v1/platform/plans*", (route) =>
    route.fulfill({
      json: {
        items: all.map(({ entitlements: _, ...item }) => item),
        page: 1,
        pageSize: 100,
        total: all.length,
      },
    }),
  );
  await page.route("**/api/v1/platform/plans/*", (route) => {
    if (route.request().method() !== "GET") return route.fallback();
    const id = new URL(route.request().url()).pathname.split("/").at(-1);
    const found = all.find((item) => item.id === id);
    return route.fulfill(
      found ? { json: found } : problem(404, ErrorCode.PlanNotFound),
    );
  });
  await page.route("**/api/v1/platform/tenants/*/plan", (route) => {
    if (route.request().method() !== "GET") return route.fallback();
    const id = new URL(route.request().url()).pathname.split("/").at(-2) ?? "";
    return route.fulfill({ json: tenantPlan(id) });
  });
}

/**
 * The preview of a Pro edit puts two organisations over a limit, and UpdatePlan saves it. It records each body of UpdatePlan.
 */
export async function mockPlanEdit(
  page: Page,
  bodies: unknown[] = [],
): Promise<void> {
  await page.route(
    `**/api/v1/platform/plans/${plans.pro.id}/preview*`,
    (route) =>
      route.fulfill({
        json: {
          items: [organisations.northwind, organisations.shannon].map(
            (organisation, index) => ({
              tenantId: organisation.id,
              name: organisation.name,
              slug: organisation.slug,
              furthest: 4 - index,
              excesses: [
                {
                  key: LimitKey.RolesCustomMax,
                  count: 14 - index,
                  newValue: value({ maximum: 10 }),
                  amount: 4 - index,
                },
              ],
              overriddenKeys: [],
            }),
          ),
          page: 1,
          pageSize: 20,
          total: 2,
        },
      }),
  );
  await page.route(`**/api/v1/platform/plans/${plans.pro.id}`, (route) => {
    if (route.request().method() !== "PATCH") return route.fallback();
    bodies.push(route.request().postDataJSON());
    return route.fulfill({ json: plans.pro });
  });
}

/** SetEntitlementOverride answers the section, and records each body. */
export async function mockOverride(
  page: Page,
  tenantId: string,
  bodies: unknown[] = [],
): Promise<void> {
  await page.route(
    `**/api/v1/platform/tenants/${tenantId}/entitlement-overrides/*`,
    (route) => {
      bodies.push(route.request().postDataJSON());
      return route.fulfill({ json: tenantPlan(tenantId) });
    },
  );
}

export const shannonSuspended: NotificationResponse = {
  id: "0198f0a2-0000-7000-8000-0000000000b1",
  type: NotificationType.TenantSuspended,
  title: "Shannon Studio was suspended",
  body: "Ciara Byrne suspended Shannon Studio. Its members can’t open it until it is reactivated.",
  area: "Organisations",
  actorName: "Ciara Byrne",
  tenantName: "Shannon Studio",
  link: {
    kind: NotificationLinkResponseKind.PlatformTenant,
    tenantId: organisations.shannon.id,
  },
  createdAt: "2026-10-16T13:29:00Z",
  readAt: null,
  unread: true,
};

/** The items a list read answers: with the filter unread, only the unread ones, as the API does. */
export const listed = (route: Route, items: NotificationResponse[]) =>
  new URL(route.request().url()).searchParams.get("unread") === "true"
    ? items.filter((item) => item.unread)
    : items;

/** What the notification answers recorded: the notifications opened and the bell marked read. */
export type NotificationCalls = {
  opened: string[];
  markedAll: number;
};

/**
 * The platform's bell and its live stream: one notification and one unread, or the list and the count a shot names. The stream holds its answer until the test calls `arrive`, then
 * sends one `notifications` event for the platform's bell and ends, with a long retry so the browser does not open it again.
 */
export async function mockNotifications(
  page: Page,
  list: { items?: NotificationResponse[]; unread?: number } = {},
) {
  const items = list.items ?? [shannonSuspended];
  const unread = { count: list.unread ?? 1 };
  const calls: NotificationCalls = { opened: [], markedAll: 0 };
  let signal = () => {};
  const sent = new Promise<void>((resolve) => {
    signal = resolve;
  });
  await page.route("**/api/v1/platform/notifications/unread-count", (route) =>
    route.fulfill({ json: { unread: unread.count } }),
  );
  // The Unread tab reads with the filter unread (F57).
  const answerList = (route: Route) =>
    route.fulfill({ json: { items: listed(route, items), nextCursor: null } });
  await page.route("**/api/v1/platform/notifications?*", answerList);
  await page.route("**/api/v1/platform/notifications", answerList);
  await page.route("**/api/v1/platform/notifications/read", (route) => {
    calls.markedAll += 1;
    unread.count = 0;
    return route.fulfill({ status: 204 });
  });
  await page.route("**/api/v1/me/notifications/*/read", (route) => {
    calls.opened.push(route.request().url());
    return route.fulfill({ status: 204 });
  });
  await page.route("**/api/v1/me/notifications/stream", async (route) => {
    await sent;
    await route.fulfill({
      headers: { "Content-Type": "text/event-stream" },
      body: 'retry: 600000\nevent: notifications\ndata: {"scope":"platform"}\n\n',
    });
  });
  return {
    calls,
    /** One new notification: the count goes up and the stream says so. */
    arrive: () => {
      unread.count += 1;
      signal();
    },
  };
}

/** The person's latest data export for Your data (F62): none by default, GetMyDataExport's 404. */
export async function mockDataExport(
  page: Page,
  latest?: DataExportResponse,
): Promise<void> {
  await page.route("**/api/v1/me/data-exports/latest", (route) =>
    latest
      ? route.fulfill({ json: latest })
      : route.fulfill({
          status: 404,
          json: {
            code: ErrorCode.DataExportNotFound,
            traceId: "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01",
          },
        }),
  );
}
