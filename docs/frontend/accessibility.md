# Accessibility review

This document gives the result of each success criterion of WCAG 2.2, levels A and AA, for the tenant web (`apps/web`) and the platform app (`apps/platform`). A machine checks what it can (F37); this review covers the rest. Each row names the screens that the criterion applies to and the test or the reason that proves the result (step 43, part 43a-review).

A result is one of four:

- **Pass, test**: a test fails when the criterion fails.
- **Pass, review**: no test proves it; the reason in the row does.
- **Not applicable**: the apps have no content that the criterion covers.
- **Open**: a gap, with its next step.

"axe" means `expectAccessible` of `e2e/axe.ts` in each app, which every page test and every screenshot runs (F37). It runs the rules with the WCAG 2.0, 2.1 and 2.2 tags of levels A and AA, so a rule named below is one of them. "Keyboard spec" means `e2e/accessibility.spec.ts` in each app.

## 1. Perceivable

| Criterion | Level | Result | Applies to | Proof |
| --- | --- | --- | --- | --- |
| 1.1.1 Non-text content | A | Pass, test | Icons, logos, avatars | axe (`image-alt`, `button-name`, `svg-img-alt`). An icon beside a text is `aria-hidden`; an icon button has its `aria-label`. The provider logos sit beside the provider's name and have `alt=""`. |
| 1.2.1 to 1.2.5 Audio and video | A, AA | Not applicable | None | The apps have no audio and no video. |
| 1.3.1 Info and relationships | A | Pass, test | Every screen | axe (`label`, `list`, `th-has-data-cells`, `aria-required-children`). Tables are `table` elements; a phone's cards are a list with the table's label (`Table`). Forms use `Field` with a label for each control (F11). |
| 1.3.2 Meaningful sequence | A | Pass, test | Every screen | Keyboard spec, `Keyboard_ShellTab_VisitsTheMenuThenTheMainOnce`: the DOM order is the order that a person sees. Right to left mirrors only through logical properties (F17). |
| 1.3.3 Sensory characteristics | A | Pass, review | Texts | No text names a shape, a colour, a place or a sound alone. The texts are in `messages/`, and each instruction names its control. |
| 1.3.4 Orientation | AA | Pass, review | Every screen | No screen locks the orientation. The Screen sizes rules (F49) choose the layout by width only. |
| 1.3.5 Identify input purpose | AA | Pass, review | Fields about the person | The email fields have `autocomplete="email"`, the name `name` and the code `one-time-code`. A field about another person, such as an invitation's address, takes no purpose, as WCAG allows. |
| 1.4.1 Use of colour | A | Pass, test | Status pills, links, errors | axe (`link-in-text-block`). A status pill has its word beside its dot; an error has its text; a link in a text has its underline. |
| 1.4.2 Audio control | A | Not applicable | None | No sound. |
| 1.4.3 Contrast (minimum) | AA | Pass, test | Every screen, light and dark | axe (`color-contrast`) on each shot, in both themes. Clerk's development footer is left out: a production instance does not show it (`e2e/axe.ts`). |
| 1.4.4 Resize text | AA | Pass, review | Every screen | Sizes are in the tokens and the layout grows with the text. At 200% zoom a desktop window of 1280 px is 640 CSS px wide, which the phone layout serves; the Reflow tests check that layout at 320 px. |
| 1.4.5 Images of text | AA | Pass, review | Every screen | Every text is text. The product's mark is a logo, which WCAG allows. |
| 1.4.10 Reflow | AA | Pass, test | Every screen | Keyboard spec, `Reflow_320px_*`: no sideways scroll and no cut button at 320 CSS px, for Home, General, Members and Roles in the web, and Organisations, Users and Plans in the platform. A table becomes cards on a phone (`Table`), so no list scrolls in two directions. |
| 1.4.11 Non-text contrast | AA | Pass, review | Fields, checkboxes, focus rings | axe does not check this, so the review measured the tokens (`packages/ui/tokens`). A field's and a checkbox's border (`input`) is 3.67:1 on the card and 3.39:1 on the page in light, 3.65:1 and 3.93:1 in dark. The focus ring (`ring`) is 5.93:1 and 5.48:1 in light, 7.33:1 and 7.90:1 in dark. A checked control is `primary`, at least 3.36:1. |
| 1.4.12 Text spacing | AA | Pass, test | Every screen | Keyboard spec, `TextSpacing_*`: with the spacing of 1.4.12 the same pages lose no text of a button or a link and do not scroll sideways. |
| 1.4.13 Content on hover or focus | AA | Pass, review | Tooltips, the time's tooltip | Base UI's tooltip stays while the pointer is over it, closes with Escape and stays until the person moves away. No content opens on hover only: each tooltip has a focusable trigger (F18). |

## 2. Operable

| Criterion | Level | Result | Applies to | Proof |
| --- | --- | --- | --- | --- |
| 2.1.1 Keyboard | A | Pass, test | Every control | Keyboard spec walks the shell and a dialog by Tab. Every control is a native button, link or field, or a Base UI component with its keyboard model (menus, selects, tabs, dialogs). |
| 2.1.2 No keyboard trap | A | Pass, test | Dialogs, sheets | Keyboard spec, `Keyboard_Dialog_KeepsTheFocusInsideAndGivesItBackOnClose`: a modal keeps the focus while it is open, Escape closes it, and the focus goes back to its button. Outside a modal, Tab leaves the page. |
| 2.1.4 Character key shortcuts | A | Pass, review | The command menu | The only shortcut is Command or Control with K. No shortcut uses a single character. |
| 2.2.1 Timing adjustable | A | Pass, review | Every screen | The apps set no time limit on a task. An invitation's link expires after days, and a closed organisation's reopen period lasts days: both are longer than 20 hours, which WCAG allows. The identity provider renews the session while the page is open (F63). |
| 2.2.2 Pause, stop, hide | A | Pass, review | Skeletons, toasts | A skeleton's shimmer stops when the content loads. A toast stays 5 s, and an error's toast stays until the person closes it (`Toast`). `prefers-reduced-motion` turns the motions off (`motion-safe:`, `motion-reduce:`). |
| 2.3.1 Three flashes | A | Pass, review | Every screen | Nothing flashes. |
| 2.4.1 Bypass blocks | A | Pass, test | Every screen | The shell has landmarks: the main menu (`nav`), the breadcrumb (`nav`) and `main`, and the keyboard spec finds each stop in one of them. A screen reader moves by landmark; WCAG's technique ARIA11 makes this sufficient. A skip link would help a sighted keyboard user more; see section 5. |
| 2.4.2 Page titled | A | Pass, test | Every screen | `tabTitle` sets the title from the environment and the page (`Shell_TabTitle_StartsWithTheEnvironment`); axe (`document-title`). |
| 2.4.3 Focus order | A | Pass, test | Shell, dialogs | Keyboard spec: Tab walks the main menu from top to bottom, then the main, each once; a dialog keeps the focus and gives it back. The test found that Invite member left the focus on the page's body after Escape; `Dialog` now gives it back when a page unmounts it to close it (F37). |
| 2.4.4 Link purpose (in context) | A | Pass, test | Links | axe (`link-name`). A link names its target: an organisation's or a person's name, or the page. |
| 2.4.5 Multiple ways | AA | Pass, review | Every screen | The main menu and the command menu (Command or Control with K) reach each page. |
| 2.4.6 Headings and labels | AA | Pass, review | Every screen | Each page has one `h1` with the page's name, and the page tests find it by its name. Each field has a label that names its value; axe checks that the label exists (`label`). |
| 2.4.7 Focus visible | AA | Pass, review | Every control | Each control of `packages/ui` draws the `ring` token on `focus-visible`. A link with a larger hit area draws the ring on that area (the notification's title). |
| 2.4.11 Focus not obscured (minimum) | AA | Pass, test | Phone, under the sticky top bar | Keyboard spec, `FocusNotObscured_PhoneTabBothWays_KeepsEachStopBelowTheTopBar`. The shell's scroll margin keeps the strip's and the bar's height clear above each item that the focus scrolls to (F37). A desktop and a tablet have no sticky bar over the content. |
| 2.5.1 Pointer gestures | A | Pass, review | Every screen | No control needs a path or more than one pointer. |
| 2.5.2 Pointer cancellation | A | Pass, review | Every control | Native buttons and links act on the up event. |
| 2.5.3 Label in name | A | Pass, review | Every control | A button with text has that text as its name; the page tests find each button by its visible text. An icon button's name is its tooltip's text. axe's rule for this is experimental, so `e2e/axe.ts` does not run it. |
| 2.5.4 Motion actuation | A | Not applicable | None | No motion of the device starts anything. |
| 2.5.7 Dragging movements | AA | Pass, review | The phone's bottom sheet | A person may drag the sheet down to close it, and its Cancel button and the dimmed page close it too (`Dialog`). |
| 2.5.8 Target size (minimum) | AA | Pass, test | Every control | axe (`target-size`) on each shot. Part 1 fixed the two that it found: the notification's title link and a truncated name in the platform's tables. |

## 3. Understandable

| Criterion | Level | Result | Applies to | Proof |
| --- | --- | --- | --- | --- |
| 3.1.1 Language of page | A | Pass, test | Every screen | The root layout sets `lang` and `dir` from the locale (F13); axe (`html-has-lang`, `html-lang-valid`). |
| 3.1.2 Language of parts | AA | Pass, review | Names in another script | A name that a user typed is data, which WCAG leaves out of this criterion. It sits in `bdi`, so it keeps its own direction. |
| 3.2.1 On focus | A | Pass, review | Every control | Focus opens nothing and moves nowhere. A tooltip that shows on focus is not a change of context. |
| 3.2.2 On input | A | Pass, review | Forms, filters | A form changes nothing until its button. A filter or a sort changes the list in place, which is not a change of context. |
| 3.2.3 Consistent navigation | AA | Pass, review | Shell | One `AppShell` draws the menu in the same order on each page. |
| 3.2.4 Consistent identification | AA | Pass, review | Shared actions | The shared texts are in `packages/ui/messages`: one action has one name in both apps. |
| 3.2.6 Consistent help | A | Not applicable | None | The apps have no help, contact or chat. A product that adds one puts it in one place of the shell. |
| 3.3.1 Error identification | A | Pass, review | Forms, failed commands | A field's error shows under the field, in text, with `aria-invalid` (F11, F12). A failed command shows the API's message (F4). |
| 3.3.2 Labels or instructions | A | Pass, test | Forms | axe (`label`). A field with a format names it in its description. |
| 3.3.3 Error suggestion | AA | Pass, review | Forms | Each validation message says what to do (`validation.*`), and each API error code has its message (F16). |
| 3.3.4 Error prevention (legal, financial, data) | AA | Pass, review | Payment, deletions | A payment happens on Stripe's checkout page, which shows the price before the person pays. Delete my account asks for a 6-digit code sent to the address (F62). Closing an organisation and removing a member ask in a dialog first. |
| 3.3.7 Redundant entry | A | Pass, review | Sign-up, invitations | No flow asks for the same value twice. An invited person signs up with Clerk's ticket, which carries the invitation's address (F44). |
| 3.3.8 Accessible authentication (minimum) | AA | Pass, review | Sign-in, two-step | Sign-in sends a code by email or uses Google or Microsoft; no password. The code field accepts a paste and the browser's `one-time-code` (`CodeInput`). The platform's second factor is an authenticator app's code, which a person may paste. |

## 4. Robust

| Criterion | Level | Result | Applies to | Proof |
| --- | --- | --- | --- | --- |
| 4.1.2 Name, role, value | A | Pass, test | Every control | axe (`aria-*`, `button-name`, `select-name`). The controls are native elements or Base UI components, which set their roles and states. |
| 4.1.3 Status messages | AA | Pass, review | Toasts, loading, copy | A toast is in Sonner's live region. A skeleton has `aria-busy` and a label. "Copied" and Load more's count are in live regions (`copy-button`, `load-more`). |

4.1.1 Parsing is obsolete in WCAG 2.2.

## 5. Open points

- A skip link to the main content. 2.4.1 passes through the landmarks, but a sighted keyboard user Tabs through the whole main menu first. A product may add one; the template has none yet.
- The review covers the template's screens. A product's screens get the same tests: each page test runs axe, and a product adds its pages to `accessibility.spec.ts`.
- No person with assistive technology tested the apps. A screen reader pass (VoiceOver and NVDA) is the next step before a product's launch.
