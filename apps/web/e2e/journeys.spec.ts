import { setupClerkTestingToken } from "@clerk/testing/playwright";
import { expect, type Page, test } from "@playwright/test";
import {
  BuiltInRole,
  type CreateMyTenantRequest,
  DataExportResponseStatus,
  ErrorCode,
  Language,
  type OpenCheckoutSessionRequest,
  type SignUpRequest,
} from "@repo/api-client";
import {
  billing,
  businessPlan,
  freePlan,
  me,
  mockApi,
  mockBilling,
  mockMembers,
  mockSignUp,
  northwind,
  northwindTeam,
  type Plan,
  roles,
  signUpWithTrial,
  team,
  teamMonthly,
  teamPlan,
  termsInForce,
} from "./api";
import { expectAccessible } from "./axe";
import { e2eUserEmail, signInWithEmailCode } from "./sign-in";

// The critical journeys that no page test walks from start to end (step 43, part 43b-journeys), with the mocked API of e2e/api.ts.
// Each test checks what the screens send to the API, step by step, and where the journey ends.

const traceId = "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01";

/** The new organisation of 1.28 to 1.31: Kestrel Analytics, in the trial of Business from 22 Oct to 5 Nov 2026. */
const kestrel = {
  ...northwind,
  name: "Kestrel Analytics",
  slug: "kestrel-analytics",
};
const inTrial: Plan = {
  planName: businessPlan.name,
  entitlements: businessPlan.entitlements as Plan["entitlements"],
  usage: { "members.max": 1, "roles.custom.max": 0 },
  trial: {
    plan: { id: businessPlan.id, name: businessPlan.name },
    startedAt: "2026-10-22T10:00:00Z",
    endsAt: "2026-11-05T10:00:00Z",
    returnsTo: { id: freePlan.id, name: freePlan.name },
  },
};

/**
 * A person whom Clerk signed up and who is not a user yet (GetMe 404): SignUp makes the user, and CreateMyTenant the organisation,
 * which the list of their organisations then holds. Each body is recorded.
 */
async function mockNewPerson(
  page: Page,
  sent: { signUp?: SignUpRequest; creation?: CreateMyTenantRequest },
): Promise<void> {
  await mockApi(page);
  await mockSignUp(page, signUpWithTrial);
  await mockBilling(page, billing(null));
  await page.route("**/api/v1/me", (route) =>
    sent.signUp
      ? route.fulfill({ json: me(Language.En) })
      : route.fulfill({
          status: 404,
          json: { code: ErrorCode.UserNotFound, traceId },
        }),
  );
  await page.route("**/api/v1/me/sign-up", (route) => {
    sent.signUp = route.request().postDataJSON() as SignUpRequest;
    return route.fulfill({ status: 201, json: me(Language.En) });
  });
  await page.route("**/api/v1/me/tenants*", (route) => {
    if (route.request().method() === "POST") {
      sent.creation = route.request().postDataJSON() as CreateMyTenantRequest;
      return route.fulfill({ status: 201, json: kestrel });
    }
    const items = sent.creation ? [kestrel] : [];
    return route.fulfill({
      json: { items, page: 1, pageSize: 100, total: items.length },
    });
  });
  await page.route(`**/api/v1/tenants/${kestrel.id}`, (route) =>
    route.fulfill({
      json: {
        ...kestrel,
        createdAt: "2026-10-22T10:00:00Z",
        ...inTrial,
        permissions: roles[BuiltInRole.Owner].permissions,
        billingEnabled: true,
      },
    }),
  );
}

test.beforeEach(async ({ page }) => {
  await setupClerkTestingToken({ page });
});

test("SignUp_NewPerson_AcceptsTheTermsCreatesTheOrganisationAndStartsTheTrial", async ({
  page,
}) => {
  const sent: Parameters<typeof mockNewPerson>[1] = {};
  await page.clock.setFixedTime("2026-10-22T10:00:00Z");
  await mockNewPerson(page, sent);
  await page.goto("/");
  await expect(
    page.getByRole("heading", { name: "Accept the Terms of use" }),
  ).toBeVisible();
  await expectAccessible(page);

  await page
    .getByRole("checkbox", {
      name: "I have read and agree to the Terms of use",
    })
    .click();
  await page.getByRole("button", { name: "Accept", exact: true }).click();
  await expect(page).toHaveURL("/new");
  await page.getByLabel("Name", { exact: true }).fill("Kestrel Analytics");
  await expectAccessible(page);
  await page.getByRole("button", { name: "Create organisation" }).click();
  await expect(
    page.getByRole("heading", {
      name: "Your Business trial of 14 days has started",
    }),
  ).toBeVisible();
  await expectAccessible(page);
  await page.getByRole("button", { name: "Skip for now" }).click();

  expect(sent).toEqual({
    signUp: { language: Language.En, termsVersionId: termsInForce.id },
    creation: { name: "Kestrel Analytics", slug: "kestrel-analytics" },
  });
  await expect(page).toHaveURL(`/${kestrel.slug}`);
  await expect(
    page.getByText("Your Business trial ends on 5 Nov 2026."),
  ).toBeVisible();
  await expectAccessible(page);
});

/** Stripe's checkout page, a stand-in that comes back to the address of the request with the result, as Stripe does. */
const stripe = "https://checkout.stripe.example/c/pay/cs_test_e2e";

/**
 * Northwind on Free, with billing on: OpenCheckoutSession answers Stripe's page and records the request; once it was asked,
 * GetBilling answers the subscription to Team, as Stripe's event makes it (B6).
 */
async function mockCheckout(
  page: Page,
  sent: { request?: OpenCheckoutSessionRequest },
): Promise<void> {
  await mockMembers(page, {
    team: northwindTeam(),
    plan: { ...team, planName: freePlan.name },
  });
  await mockBilling(page, billing(null));
  await page.route(`**/api/v1/tenants/${northwind.id}/billing`, (route) =>
    route.fulfill({ json: billing(sent.request ? teamMonthly : null) }),
  );
  await page.route(
    `**/api/v1/tenants/${northwind.id}/billing/checkout-session`,
    (route) => {
      sent.request = route
        .request()
        .postDataJSON() as OpenCheckoutSessionRequest;
      return route.fulfill({ status: 201, json: { url: stripe } });
    },
  );
  await page.route(stripe, (route) =>
    route.fulfill({
      contentType: "text/html",
      body: `<a href="${sent.request?.returnUrl}?checkout=success">Pay</a>`,
    }),
  );
}

test("Checkout_FreeToTeam_PaysOnStripeAndComesBackOnTeam", async ({ page }) => {
  const sent: Parameters<typeof mockCheckout>[1] = {};
  await mockCheckout(page, sent);
  await page.goto(`/${northwind.slug}/settings/billing`);

  // The Button that renders a link keeps the role of a button (Base UI, `nativeButton={false}`).
  await page.getByRole("button", { name: "Change plan" }).click();
  await expectAccessible(page);
  await page
    .getByRole("button", { name: `Upgrade to ${teamPlan.name}` })
    .click();
  await expect(page).toHaveURL(stripe);
  await page.getByRole("link", { name: "Pay" }).click();

  expect(sent.request).toEqual({
    planId: teamPlan.id,
    interval: teamMonthly.interval,
    returnUrl: expect.stringMatching(
      new RegExp(`/${northwind.slug}/settings/billing$`),
    ),
  });
  await expect(
    page.getByText(/^Payment successful\. You.re on Team\.$/),
  ).toBeVisible();
  await expect(page).toHaveURL(`/${northwind.slug}/settings/billing`);
  await expectAccessible(page);
});

/** The export of 6.19 to 6.21 and the API's short-lived link to its file. */
const prepared = {
  id: "0198f0a2-0000-7000-8000-0000000000e1",
  requestedAt: "2026-11-05T09:00:00Z",
};
const exportFile = "https://files.example/exports/my-data.json";

/**
 * Your data (F62): no export until RequestDataExport, which records its Idempotency-Key (F48) and answers that the worker prepares
 * the file; GetMyDataExport then answers it ready. DownloadDataExport answers the file's link, which downloads my-data.json.
 */
async function mockExport(page: Page, sent: { key?: string }): Promise<void> {
  await mockApi(page);
  await page.route("**/api/v1/me/data-exports", (route) => {
    sent.key = route.request().headers()["idempotency-key"];
    return route.fulfill({
      status: 201,
      json: {
        ...prepared,
        status: DataExportResponseStatus.Preparing,
        readyAt: null,
        expiresAt: null,
        sizeBytes: null,
      },
    });
  });
  await page.route("**/api/v1/me/data-exports/latest", (route) =>
    sent.key
      ? route.fulfill({
          json: {
            ...prepared,
            status: DataExportResponseStatus.Ready,
            readyAt: "2026-11-05T09:04:00Z",
            expiresAt: "2099-11-12T09:04:00Z",
            sizeBytes: 48_213,
          },
        })
      : route.fulfill({
          status: 404,
          json: { code: ErrorCode.DataExportNotFound, traceId },
        }),
  );
  await page.route(
    `**/api/v1/me/data-exports/${prepared.id}/download`,
    (route) => route.fulfill({ json: { url: exportFile } }),
  );
  await page.route(exportFile, (route) =>
    route.fulfill({
      headers: { "Content-Disposition": 'attachment; filename="my-data.json"' },
      json: {},
    }),
  );
}

// The card reads the export again every 10 seconds while the worker prepares it.
test("DataExport_Requested_BecomesReadyAndDownloads", async ({ page }) => {
  const sent: Parameters<typeof mockExport>[1] = {};
  await mockExport(page, sent);
  await page.goto("/settings/account");

  await page.getByRole("button", { name: "Export my data" }).click();
  await page.getByRole("button", { name: "Request export" }).click();
  await expect(page.getByText("Export started")).toBeVisible();
  await expect(page.getByText("Ready", { exact: true })).toBeVisible({
    timeout: 20_000,
  });
  await expectAccessible(page);
  const download = page.waitForEvent("download");
  await page.getByRole("button", { name: "Download" }).click();

  expect(sent.key).toEqual(expect.any(String));
  expect((await download).suggestedFilename()).toBe("my-data.json");
});

/** The person's address, which GetMe answers and the page of the deleted account names. */
const address = me(Language.En).email as string;

/** RequestAccountDeletion sends the code; ConfirmAccountDeletion records the code it gets and deletes the account. */
async function mockDeletion(
  page: Page,
  sent: { confirm?: unknown },
): Promise<void> {
  await mockApi(page);
  await page.route("**/api/v1/me/account-deletion", (route) =>
    route.fulfill({
      status: 201,
      json: { expiresAt: new Date(Date.now() + 600_000).toISOString() },
    }),
  );
  await page.route("**/api/v1/me/account-deletion/confirm", (route) => {
    sent.confirm = route.request().postDataJSON();
    return route.fulfill({ status: 204 });
  });
}

test.describe("with a session of its own", () => {
  // The deletion signs the person out, which ends the session in Clerk. The test signs in on its own, so the session that the
  // other tests share stays.
  test.use({ storageState: { cookies: [], origins: [] } });

  test("DeleteAccount_WithTheCode_SignsOutAndShowsTheDeletedAccount", async ({
    page,
  }) => {
    const sent: Parameters<typeof mockDeletion>[1] = {};
    await mockDeletion(page, sent);
    await page.goto("/sign-in");
    await signInWithEmailCode(page, e2eUserEmail());
    await expect(page).not.toHaveURL(/sign-in/, { timeout: 30_000 });
    await page.goto("/settings/account");

    await page.getByRole("button", { name: "Delete my account" }).click();
    const dialog = page.getByRole("alertdialog", {
      name: "Delete your account?",
    });
    await dialog
      .getByRole("textbox", { name: "Code" })
      .pressSequentially("123456");
    await expectAccessible(page);
    await dialog.getByRole("button", { name: "Delete my account" }).click();

    await expect(page).toHaveURL("/account/deleted");
    await expect(
      page.getByRole("heading", { name: "Your account was deleted" }),
    ).toBeVisible();
    await expect(page.getByText(address)).toBeVisible();
    expect(sent.confirm).toEqual({ code: "123456" });
    await expectAccessible(page);
  });
});
