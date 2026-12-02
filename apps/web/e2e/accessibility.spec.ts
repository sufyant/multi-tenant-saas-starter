import { setupClerkTestingToken } from "@clerk/testing/playwright";
import { expect, type Locator, type Page, test } from "@playwright/test";
import { localeCookie } from "@repo/ui/lib/locale";
import { mockMembers, mockNotifications, northwind } from "./api";
import { expectAccessible } from "./axe";
import { lossOf, regionsOf, stopsOf, textSpacing } from "./keyboard";

// The WCAG 2.2 AA criteria that axe cannot check (step 43, part 43a-review; docs/frontend/accessibility.md): the keyboard's
// order (2.4.3), a dialog that keeps the focus (2.1.2, 2.4.3), the focus under the sticky top bar (2.4.11), reflow at 320 CSS
// pixels (1.4.10) and text spacing (1.4.12).

/** A page and what shows once its content has loaded. */
type Shown = { path: string; ready: (main: Locator) => Locator };

const open = async (
  page: Page,
  path: Shown,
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
  // The bell's calls answer, so no "isn't answering" bar comes and goes while a test runs.
  await mockNotifications(page, { items: [], unread: 0 });
  await page.goto(path.path);
  // The page's own content, not its skeleton: the heading shows while the list still loads.
  await path
    .ready(page.getByRole("main"))
    .filter({ visible: true })
    .first()
    .waitFor();
};

const desktop = { width: 1280, height: 800 };
const settings = `/${northwind.slug}/settings`;

// The pages of the organisation that every Owner opens. Each has its own content, so each is checked.
const pages = {
  home: {
    path: `/${northwind.slug}`,
    ready: (main) => main.getByRole("link", { name: /Roles/ }),
  },
  general: {
    path: `${settings}/general`,
    ready: (main) => main.getByText("Active"),
  },
  members: {
    path: `${settings}/members`,
    ready: (main) => main.getByText("Ayşe Yılmaz"),
  },
  roles: {
    path: `${settings}/roles`,
    ready: (main) => main.getByText("Owner"),
  },
} satisfies Record<string, Shown>;

test("Keyboard_ShellTab_VisitsTheMenuThenTheMainOnce", async ({ page }) => {
  await open(page, pages.home, desktop);

  const stops = await stopsOf(page);
  const menu = stops.filter((stop) => stop.region === "Main menu");

  expect(regionsOf(stops)).toEqual(["Main menu", "main"]);
  expect(menu.map((stop) => stop.top)).toEqual(
    menu.map((stop) => stop.top).toSorted((a, b) => a - b),
  );
  await expectAccessible(page);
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
  await expectAccessible(page);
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
  await expectAccessible(page);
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
    await expectAccessible(page);
  });
}
