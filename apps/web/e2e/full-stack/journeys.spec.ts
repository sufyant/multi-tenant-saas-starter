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

// The journeys of step 43 that run with the real API, its database and the fake billing provider (part 43c-full-stack;
// docs/roadmap.md, step 43). The mocked journeys of e2e/journeys.spec.ts check each screen's request; these check that the API takes
// them. Each journey starts from an empty organisation list, with people that it makes at Clerk.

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
  await expect(
    ownerPage.getByRole("heading", { name: "Accept the Terms of use" }),
  ).toBeVisible();
  await ownerPage.getByRole("button", { name: "Accept", exact: true }).click();
  await ownerPage.getByLabel("Name", { exact: true }).fill(organisation.name);
  await ownerPage.getByRole("button", { name: "Create organisation" }).click();
  await expect(
    ownerPage.getByRole("heading", {
      name: "Your Business trial of 14 days has started",
    }),
  ).toBeVisible();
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
