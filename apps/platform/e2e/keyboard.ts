import type { Page } from "@playwright/test";

/** One stop of the keyboard focus: where it sits and the part of the page that holds it. */
export type Stop = {
  /** The landmark or the dialog that holds the focus, by its name: "main", a navigation's label, "dialog", or "none". */
  region: string;
  top: number;
  bottom: number;
  /** The focus sits under the sticky top bar and no part of it shows (WCAG 2.4.11). */
  hidden: boolean;
};

/**
 * Presses the key until the focus leaves the page or the count ends, and gives each stop. The loop lives here, because a test
 * body has none (docs/frontend/AGENTS.md, "How we test").
 */
export async function stopsOf(
  page: Page,
  {
    key = "Tab",
    count = 60,
  }: { key?: "Tab" | "Shift+Tab"; count?: number } = {},
): Promise<Stop[]> {
  const stops: Stop[] = [];
  for (let index = 0; index < count; index++) {
    await page.keyboard.press(key);
    // A modal's focus guard, at either end of the dialog, sends the focus on to the dialog's first or last item a frame later.
    // A person sees only where the focus rests.
    await page.evaluate(
      () =>
        new Promise((done) =>
          requestAnimationFrame(() => requestAnimationFrame(done)),
        ),
    );
    const stop = await page.evaluate((): Stop | null => {
      const focused = document.activeElement;
      if (!focused || focused === document.body) return null;
      const holder = focused.closest(
        "[role=dialog], [role=alertdialog], main, nav[aria-label], header",
      );
      const region =
        holder === null
          ? "none"
          : holder.matches("[role=dialog], [role=alertdialog]")
            ? "dialog"
            : holder.tagName === "NAV"
              ? (holder.getAttribute("aria-label") ?? "nav")
              : holder.tagName.toLowerCase();
      const box = focused.getBoundingClientRect();
      const bar = document.querySelector("header.sticky");
      const barBottom = bar?.getBoundingClientRect().bottom ?? 0;
      return {
        region,
        top: Math.round(box.top),
        bottom: Math.round(box.bottom),
        hidden: region !== "header" && box.bottom <= barBottom,
      };
    });
    if (stop === null) break;
    stops.push(stop);
  }
  return stops;
}

/** The regions in the order the focus enters them, each once for each entry. */
export const regionsOf = (stops: Stop[]) =>
  stops
    .map((stop) => stop.region)
    .filter((region, index, all) => region !== all[index - 1]);

/** The extra spacing of WCAG 1.4.12: a user's style sheet may set it, and no content or function may be lost. */
export const textSpacing = `
  * { line-height: 1.5 !important; letter-spacing: 0.12em !important; word-spacing: 0.16em !important; }
  p { margin-bottom: 2em !important; }
`;

/** What the page loses: a sideways scroll, and each button or link whose text no longer fits. */
export const lossOf = (page: Page) =>
  page.evaluate(() => ({
    sideways: document.documentElement.scrollWidth > window.innerWidth,
    cut: [...document.querySelectorAll("main button, nav button, nav a")]
      .filter(
        (element) =>
          element.scrollWidth > element.clientWidth + 1 &&
          getComputedStyle(element).textOverflow !== "ellipsis",
      )
      .map((element) => element.textContent),
  }));
