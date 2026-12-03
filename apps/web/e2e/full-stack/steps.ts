import { expect, type Page } from "@playwright/test";

/**
 * The first steps of a person who signed in and is not a user yet: they accept the terms, create the organisation and see that the
 * trial has started (1.27 to 1.31).
 */
export async function startOrganisation(
  page: Page,
  name: string,
): Promise<void> {
  await acceptTheTerms(page);
  await page.getByLabel("Name", { exact: true }).fill(name);
  await page.getByRole("button", { name: "Create organisation" }).click();
  await expect(
    page.getByRole("heading", {
      name: "Your Business trial of 14 days has started",
    }),
  ).toBeVisible();
}

/** A person who signed in and is not a user yet accepts the terms, and becomes a user (1.27). */
export async function acceptTheTerms(page: Page): Promise<void> {
  await expect(
    page.getByRole("heading", { name: "Accept the Terms of use" }),
  ).toBeVisible();
  await page.getByRole("button", { name: "Accept", exact: true }).click();
  await expect(page).toHaveURL("/new");
}
