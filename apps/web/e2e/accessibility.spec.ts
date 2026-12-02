import { setupClerkTestingToken } from "@clerk/testing/playwright";
import { expect, type Page, test } from "@playwright/test";
import { localeCookie } from "@repo/ui/lib/locale";
import { mockMembers, northwind } from "./api";
import { expectAccessible } from "./axe";
import { lossOf, regionsOf, stopsOf, textSpacing } from "./keyboard";

// The WCAG 2.2 AA criteria that axe cannot check (step 43, part 43a-review; docs/frontend/accessibility.md): the keyboard's
// order (2.4.3), a dialog that keeps the focus (2.1.2, 2.4.3), the focus under the sticky top bar (2.4.11), reflow at 320 CSS
// pixels (1.4.10) and text spacing (1.4.12).

const open = async (
  page: Page,
  path: string,
  size: { width: number; height: number },
) => {
  await setupClerkTestingToken({ page });
  await page.setViewportSize(size);
  await page
    .context()
    .addCookies([
      { name: localeCookie, value: "en", url: test.info().project.use.baseURL },
    ]);
  await mockMembers(page);
  await page.goto(path);
  await page.getByRole("main").getByRole("heading").first().waitFor();
};

const desktop = { width: 1280, height: 800 };
const settings = `/${northwind.slug}/settings`;

// The pages of the organisation that every Owner opens. Each has its own content, so each is checked.
const pages = {
  home: `/${northwind.slug}`,
  general: settings,
  members: `${settings}/members`,
  roles: `${settings}/roles`,
} as const;

test("Keyboard_ShellTab_VisitsTheMenuThenTheMainOnce", async ({ page }) => {
  await open(page, pages.home, desktop);

  const stops = await stopsOf(page);
  const menu = stops.filter((stop) => stop.region === "Main menu");

  expect(regionsOf(stops)).toEqual(["Main menu", "main"]);
  expect(menu.map((stop) => stop.top)).toEqual(
    menu.map((stop) => stop.top).toSorted((a, b) => a - b),
  );
});

test("Keyboard_Dialog_KeepsTheFocusInsideAndGivesItBackOnClose", async ({
  page,
}) => {
  await open(page, pages.members, desktop);
  const invite = page
    .getByRole("main")
    .getByRole("button", { name: "Invite member" });
  await invite.focus();

  await page.keyboard.press("Enter");
  await expect(page.getByRole("alertdialog")).toBeVisible();
  const stops = await stopsOf(page, { count: 20 });
  await page.keyboard.press("Escape");

  expect(stops).toHaveLength(20);
  expect(regionsOf(stops)).toEqual(["dialog"]);
  await expect(page.getByRole("alertdialog")).toBeHidden();
  await expect(invite).toBeFocused();
});

// A short phone, so the members' page scrolls under the top bar. Shift+Tab scrolls each stop to the top edge, where the bar
// would cover it without the shell's scroll margin.
test("FocusNotObscured_PhoneTabBothWays_KeepsEachStopBelowTheTopBar", async ({
  page,
}) => {
  await open(page, pages.members, { width: 375, height: 420 });

  const forward = await stopsOf(page);
  const back = await stopsOf(page, { key: "Shift+Tab" });
  const scrolls = await page.evaluate(
    () => document.documentElement.scrollHeight > window.innerHeight,
  );

  expect(scrolls).toBe(true);
  expect(back.length).toBeGreaterThan(5);
  expect(forward.filter((stop) => stop.hidden)).toEqual([]);
  expect(back.filter((stop) => stop.hidden)).toEqual([]);
});

for (const [name, path] of Object.entries(pages)) {
  test(`Reflow_320px_${name}_NeverScrollsSideways`, async ({ page }) => {
    await open(page, path, { width: 320, height: 568 });

    expect(await lossOf(page)).toEqual({ sideways: false, cut: [] });
    await expectAccessible(page);
  });

  test(`TextSpacing_${name}_LosesNoContent`, async ({ page }) => {
    await open(page, path, desktop);
    await page.addStyleTag({ content: textSpacing });

    expect(await lossOf(page)).toEqual({ sideways: false, cut: [] });
  });
}
