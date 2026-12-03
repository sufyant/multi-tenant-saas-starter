import { randomUUID } from "node:crypto";
import { setupClerkTestingToken } from "@clerk/testing/playwright";
import { type Browser, expect, type Page } from "@playwright/test";
import { createUser, deleteUser, newEmail } from "../clerk-users";
import { signInWithEmailCode } from "../sign-in";

/** A temporary user of Clerk's development instance, whose address takes the test code 424242 (e2e/clerk-users.ts). */
export type Person = { id: string; email: string };

/** Makes a person at Clerk only: the API knows them once they sign up or join. */
export async function makePerson(): Promise<Person> {
  const email = newEmail(`full-stack-${randomUUID().slice(0, 8)}`);
  return { id: await createUser(email), email };
}

/** Deletes the people at Clerk; one that a journey deleted already is gone. */
export async function removePeople(people: Person[]): Promise<void> {
  await Promise.all(people.map((person) => deleteUser(person.id)));
}

/** A page of its own browser context, so each person has their own session, with Clerk's testing token. */
export async function pageOf(browser: Browser): Promise<Page> {
  const page = await (await browser.newContext()).newPage();
  await setupClerkTestingToken({ page });
  return page;
}

/** Signs the person in through our sign-in page, from `path`; the page shows the sign-in form there. */
export async function signIn(
  page: Page,
  person: Person,
  path = "/sign-in",
): Promise<void> {
  await page.goto(path);
  await signInWithEmailCode(page, person.email);
  await expect(page).not.toHaveURL(/sign-in/, { timeout: 30_000 });
}
