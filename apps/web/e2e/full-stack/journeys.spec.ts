import { clerk } from "@clerk/testing/playwright";
import { expect, test } from "@playwright/test";
import { expectAccessible } from "../axe";
import { fromEmailTo } from "./emails";
import {
  makePerson,
  type Person,
  pageOf,
  removePeople,
  signIn,
} from "./people";
import { acceptTheTerms, startOrganisation } from "./steps";

// The journeys of step 43 that run with the real API, its database and the fake billing provider (part 43c-full-stack;
// docs/roadmap.md, step 43). The mocked journeys of e2e/journeys.spec.ts check each screen's request; these check that the API takes
// them. Each journey starts from an empty organisation list, with people that it makes at Clerk, and names an organisation of its own,
// because the journeys share the database.

const people: Person[] = [];
const person = async () => {
  const made = await makePerson();
  people.push(made);
  return made;
};

test.afterAll(async () => {
  await removePeople(people);
});

const organisation = { name: "Kestrel Analytics", slug: "kestrel-analytics" };
// An email carries only https links (the API's EmailTemplate), so the host names the web's origin with https; the web serves http in CI,
// so the journey opens the link's path and query on its own origin.
const invitationLink =
  /(?<=https:\/\/localhost:3000)\/invitations\/accept\?code=[\w.%-]+/;

test("SignUpAndInvite_NewOwnerAndTeammate_CreateTheOrganisationAndJoinIt", async ({
  browser,
}) => {
  const [owner, teammate] = [await person(), await person()];
  const ownerPage = await pageOf(browser);
  await signIn(ownerPage, owner);
  await startOrganisation(ownerPage, organisation.name);
  await ownerPage.getByLabel("Invite your team").fill(teammate.email);
  await ownerPage.getByRole("button", { name: "Send invitations" }).click();
  await expect(ownerPage).toHaveURL(`/${organisation.slug}`);

  const teammatePage = await pageOf(browser);
  await signIn(
    teammatePage,
    teammate,
    await fromEmailTo(teammate.email, invitationLink),
  );
  await teammatePage.getByLabel("Name", { exact: true }).fill("Elif Kaya");
  await teammatePage
    .getByRole("button", { name: "Accept and continue" })
    .click();

  await expect(teammatePage).toHaveURL(`/${organisation.slug}`);
  await expect(
    teammatePage.getByText(`You joined ${organisation.name}`),
  ).toBeVisible();
  await expectAccessible(teammatePage);
  await ownerPage.goto(`/${organisation.slug}/settings/members`);
  await expect(
    ownerPage.getByRole("main").getByText("Elif Kaya").first(),
  ).toBeVisible();
  await expectAccessible(ownerPage);
});

/** The checkout page of the fake billing provider (apps/api/tests/Api.FullStackHost, TestEndpoints). */
const checkoutPage = /^http:\/\/localhost:8080\/e2e\/checkouts\/cs_\w+$/;

test("ChangePlan_OwnerOnTheTrial_PaysForTeamAndComesBackOnTeam", async ({
  browser,
}) => {
  const owner = await person();
  const page = await pageOf(browser);
  const harbour = { name: "Harbour Freight", slug: "harbour-freight" };
  await signIn(page, owner);
  await startOrganisation(page, harbour.name);
  await page.getByRole("button", { name: "Skip for now" }).click();
  await page.goto(`/${harbour.slug}/settings/billing/plans`);

  await page
    .getByRole("listitem")
    .filter({ has: page.getByRole("heading", { name: "Team", exact: true }) })
    .getByRole("button", { name: "Continue to payment" })
    .click();
  await expect(page).toHaveURL(checkoutPage);
  await expect(
    page.getByRole("heading", { name: "Pay for Team" }),
  ).toBeVisible();
  await page.getByRole("button", { name: "Pay" }).click();

  await expect(page).toHaveURL(`/${harbour.slug}/settings/billing`);
  // The webhook answers at once and the worker applies the subscription after it (B4 to B6), so the toast may not name the plan yet,
  // and the page shows Team once it reads the billing again.
  await expect(page.getByText(/^Payment successful/)).toBeVisible();
  await expect(async () => {
    await page.reload();
    await expect(
      page.getByRole("main").getByText("Team", { exact: true }).first(),
    ).toBeVisible({ timeout: 2_000 });
  }).toPass({ timeout: 60_000 });
  await expectAccessible(page);
});

/** The code of six digits in the email of the account's deletion. */
const deletionCode = /\b\d{6}\b/;

test("DeleteAccount_ANewUser_GetsTheCodeByEmailAndDeletesTheAccount", async ({
  browser,
}) => {
  const leaver = await person();
  const page = await pageOf(browser);
  await signIn(page, leaver);
  await acceptTheTerms(page);
  await page.goto("/settings/account");
  // A command sent before Clerk has loaded on a new page can reach the BFF without a session token. The BFF then answers 401, and
  // the app signs the person out (seen in CI, 2026-12-06).
  await clerk.loaded({ page });

  await page.getByRole("button", { name: "Delete my account" }).click();
  const dialog = page.getByRole("alertdialog", {
    name: "Delete your account?",
  });
  await dialog
    .getByRole("textbox", { name: "Code" })
    .pressSequentially(await fromEmailTo(leaver.email, deletionCode));
  await dialog.getByRole("button", { name: "Delete my account" }).click();

  await expect(page).toHaveURL("/account/deleted");
  await expect(
    page.getByRole("heading", { name: "Your account was deleted" }),
  ).toBeVisible();
  await expect(page.getByText(leaver.email)).toBeVisible();
  await expectAccessible(page);
});
