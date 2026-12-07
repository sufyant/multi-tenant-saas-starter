# Decisions

This document holds the maintainer's decisions that no other document holds, and the options the maintainer rejected. Read it before you ask the maintainer a decision, and before you propose to change one. A decision here is closed: reopen it only when the maintainer asks, or when you have new information. Then say what the new information is.

## 1. Where a decision lives

| Kind of decision | Place |
| --- | --- |
| A rule of the API | `apps/api/docs/ARCHITECTURE.md`, with its id (`K3`, `W1`) |
| A rule of the frontend | `docs/frontend/ARCHITECTURE.md`, with its id (`F52`) |
| A decided point of one roadmap step | `docs/roadmap.md`, in the section of the step |
| A GitHub setting | `docs/github-settings.md` |
| Any other decision, and every rejected option | This document |

- A thread writes each decision it takes into its place, in the same pull request. A decision that lives only in a chat or a pull request description is lost when the chat ends.
- A row holds the date of the decision, the decision, why, and its source. The date is the day the maintainer took it, not the day of the pull request.
- When a rule in an architecture document takes over a row, the row becomes a one-line pointer to the rule.

## 2. Decisions

| Date | Decision | Why | Source |
| --- | --- | --- | --- |
| 2026-11-11 | Wolverine fixed the race of #227 upstream in 6.63.0. Do not report it upstream. When a Dependabot pull request raises WolverineFx to 6.63.0 or later, that pull request also removes the `SettledMessages` workaround and keeps the race's test, after `pnpm generate`. | The workaround exists only for that race (`apps/api/docs/ARCHITECTURE.md`, section 9, rule 9). A test of our own still catches the race if it comes back. | #227; Wolverine 6.63.0 release |
| 2026-11-11 | The last Owner rule stays. An organisation may start with no Owner while its Owner invitation is pending. An organisation that has Owners never drops to none by Leave, Remove or account deletion. The platform's Make Owner is the recovery. | An organisation with no Owner has nobody who can manage its members, roles and billing, and its Owners' notifications reach nobody. | `LeaveTenant` and `user.last_owner` in `apps/api/docs/ARCHITECTURE.md`; `apps/api/docs/flows/owner-recovery.md`; GitHub and GitLab keep the same rule |
| 2026-11-11 | The screens keep the word "Organisation"; the code keeps "Tenant". A rename to "Workspace" does not make the template ready for consumers (B2C). That readiness is a later "personal workspace" step: each new user gets a tenant of their own at sign-up, and a tenant of one person hides the team features. | A rename touches three languages, the emails and hundreds of frames, and gives no B2C behaviour. | The maintainer's decision |
| 2026-11-11 | Support access (impersonation) stays in Later (`docs/roadmap.md`, section 16). Its shape is chosen before step 38 starts, because the terms of use must name it. The parts to choose: Clerk's actor tokens (a small free quota; more needs a paid Clerk add-on, so check Clerk's pricing then), a required reason, an entry in the organisation's Activity log, a visible banner, a short time limit, blocked sensitive actions (account deletion, email change, two-step verification, billing), and maybe the Owner's consent to a time-limited access. The maintainer chose the shape on 2026-11-14 and relaxed the "before step 38" part (the rows of 2026-11-14 below). | The terms of use (step 38) must say who may see an organisation's data. A10 refuses an impersonation session with 401 today; that rule changes when Support access is designed. | A10 in `apps/api/docs/ARCHITECTURE.md`; Clerk documentation, "User impersonation" |
| 2026-11-11 | "Require branches to be up to date" stays on (`docs/github-settings.md`, section 3.4). | E2E does not run on a push to `main` (`docs/github-settings.md`, section 3.7), so without the rule nothing tests E2E on the merged result. GitHub's merge queue is fast and safe, but it needs a repository that an organisation account owns. It stays a later option. | GitHub Docs: "Managing a merge queue" |
| 2026-11-14 | Support access's shape. A system admin opens a support session in an organisation without the Owner's consent. The session needs a reason, writes an entry in the organisation's Activity log, and shows a banner for its whole length. Sensitive actions stay blocked during it: account deletion, email change, two-step verification and billing. | Support must be able to act when the Owner is unreachable; the reason, the entry and the banner keep every session visible to the organisation. The blocked actions are the ones an attacker with a session would take over an account with. | The maintainer's decision; Clerk documentation, "User impersonation"; OWASP ASVS, V3 (session management) |
| 2026-11-14 | A support session lasts at most 30 minutes. | A short session limits what a stolen or forgotten session can do. Clerk's actor token caps a session at 30 minutes by default (`session_max_duration_in_seconds`), with a 10-minute idle timeout. | The maintainer's decision; Clerk documentation, "User impersonation" |
| 2026-11-14 | Support access is settled before the terms of use's text is written, not before step 38's code. Step 38 stores the versions and their links only; the text lives outside the repository. Support access itself stays in Later (`docs/roadmap.md`, section 16). | Step 38 names no part of the text, so its code does not wait for Support access. The text must say who may see an organisation's data. | The maintainer's decision; relaxes the row of 2026-11-11 above |
| 2026-11-14 | Support access starts with Clerk's free quota of 5 impersonations a month. The template documents the limit. A product buys Clerk's Enhanced Administration add-on (unlimited impersonations, 100 $ a month, or 85 $ billed yearly, on 2026-11-14) when its support needs more. | No cost until a product needs more. Our own impersonation in place of Clerk's would put a session flow of our own into the identity layer. | The maintainer's decision; Clerk documentation, "User impersonation"; Clerk pricing, "Administration" |
| 2026-11-14 | A dead letter's alert uses no new channel and no new secret. Each dead letter stays an Error in Better Stack, with a fingerprint of the message type and its cause, so a new cause alerts once and a repeat joins its error. After a fix, the maintainer marks the error resolved, so the same cause alerts again. | One alert per message is a storm for one cause; a threshold hides a new cause. | #280 writes the rule (`apps/api/docs/ARCHITECTURE.md`, section 7, "Error tracking", rule 9); Google, *Site Reliability Engineering*, "Monitoring Distributed Systems" |
| 2026-11-14 | An invitee's address is personal data behind `tenant.invitations.read`. In the organisation's Activity log and its CSV export, the address shows only to a viewer who holds `tenant.invitations.read`; any other viewer reads "someone". | A custom role can hold `tenant.audit.read` without `tenant.invitations.read`, and every check is by permission. | #280 writes the rule (K3, and `apps/api/docs/flows/reading-the-audit-logs.md`); GDPR, Article 25 |
| 2026-11-14 | The template ships one real feature flag: the kill switch `emails.send`, on by default, which stops every email in an incident. | A flag that changes real behaviour shows the pattern working end to end; dead example flags would break fixed rule 7 and turn `unused` after 30 days. | The maintainer's decision (option B of 39-backend's question); `apps/api/docs/ARCHITECTURE.md`, G1; Fowler and Hodgson, "Feature Toggles", "Ops Toggles" |
| 2026-11-14 | While `emails.send` is off, no email is lost: each email's message waits in Wolverine's durable store and asks again every minute, and it goes once the switch is on again. | An incident switch must not drop invitations, verification codes or purge warnings; the durable store already keeps every message. | The maintainer's decision (option A of the follow-up); `apps/api/docs/ARCHITECTURE.md`, G7; Wolverine, "Error Handling" (`ScheduleRetryIndefinitely`) |
| 2026-11-14 | The Figma file always matches what is built. A pull request that changes what a screen shows, or a value it reads, merges only after the frames show the change. | A frontend thread builds from the frames; a frame behind the code leads it to build the old behaviour. | The maintainer's decision |
| 2026-11-14 | The API enforces the terms gate, not only the web: a person whom `GetMyTerms` asks to accept a version is refused on every `me` and tenant endpoint but the exempt ones. | Another client, such as the mobile app of step 45 or a script with a session token, could call every tenant endpoint without accepting. | The maintainer's decision; A11 in `apps/api/docs/ARCHITECTURE.md` holds the rule, and `apps/api/docs/flows/terms-of-use.md`, section 8, the exempt list |
| 2026-11-14 | `StreamNotifications`, `GetInvitationPreview` and `MarkNotificationRead` are exempt from the terms gate. The stream carries signals only, and the bells it names stay gated; the preview is the screen of Accept invitation, which keeps its own path; marking a notification read changes only the person's own read state (K3). `ListMyTenants`, `ListMyNotifications`, `GetMyUnreadNotificationCount` and `MarkAllMyNotificationsRead` stay gated. | The platform shares the stream and calls `MarkNotificationRead` from its bell, and the platform has no gate. | Decided on 2026-11-14; OWASP API Top 10, API3; `apps/api/docs/flows/terms-of-use.md`, section 8 |
| 2026-11-25 | Each extension point has the template's list and the product's list. The template ships the product's list empty and never changes it. A general feature that a product built first moves into the template by its folder and its lines in the lists. | A product brings the template's changes in without a conflict, and gives a feature back without one. | The maintainer's decision; `docs/roadmap.md`, step 41 |
| 2026-11-25 | Step 41's example business module, "Projects", is in the test projects only. | CI proves every extension point on every run, and a product gets nothing to delete (fixed rule 7). | The maintainer's decision; `docs/roadmap.md`, step 41 |
| 2026-12-04 | The infrastructure stays on Railway. Step 46 adds a preview environment for each pull request and the environment model; it builds no Terraform and no Azure. | Staging, production, the cache and the sealed secrets already run on Railway. A move to Azure is a rebuild of weeks, at a higher monthly cost, and gives no feature. | The maintainer's decision; `docs/roadmap.md`, step 46 |
| 2026-12-05 | 46b-preview, a preview environment for each pull request, is deferred to "Later" of `docs/roadmap.md`. Step 46 ends with the environment model. | The preview needs work by hand in every new environment (the database's roles and certificate, its TCP proxy, the sealed secrets) that a workflow must then do alone, and nobody tries the pull requests by hand today. The full-stack journeys of step 43c already run the real API before each merge. | The maintainer's decision; `docs/roadmap.md`, step 46 |
| 2026-12-06 | The template runs no production of its own. A product sets up its production in its own repository, with its first customer. Step 47 gives the template only what every product needs: the Clerk settings set on purpose, and the production checklist with a rollback drill and a restore drill. | Production is for customers, and the template has none. A production for the template costs money every month and work by hand (Railway, Clerk's production instance, a domain and its DNS) that each product does again for its own. | The maintainer's decision; `docs/roadmap.md`, step 47 |
| 2026-12-07 | A pull request merges only when all three hold: (1) the chat coordinator wrote a comment on it that starts with "Coordinator review: approved at <sha>", and `<sha>` is the pull request's current head commit (a push after the comment voids it; wait for a new one); (2) the required checks are green; (3) no review thread is open. The coordinator writes its findings as review threads; the thread fixes each one, replies with the fix, and resolves it. The maintainer's explicit yes is still needed, in addition to the coordinator's approval, for a pull request that has a "Maintainer's tasks" heading, records a decision the maintainer has not taken, or adds a cost. For every other pull request the coordinator's approval replaces the maintainer's yes. A thread whose pull request is ready for review says so in its report and stops work on it; it does not merge it. Unchanged: never turn on auto-merge, never run an apply, never create a `v*` tag, never approve a production deployment. The chat coordinator is the maintainer's separate claude.ai chat, outside the Project. It reads the pull requests and writes its review threads and its approval comment itself. A project thread, or the Project's coordinator, never writes a comment that starts with "Coordinator review:", and never resolves a review thread that it did not fix. The rule holds in this repository and in each product repository that the same project works in. | A second reader checks every change before `main`, against the plan and the rules, and the approval is pinned to the commit it read. GitHub cannot require a review here (`docs/github-settings.md`, section 3.4: one maintainer, `0` required reviews), so the rule is a comment with the head commit's sha. | The maintainer's decision |

## 3. Standing rules of the screens

The maintainer answered these in #218 (37a-frontend-2), and every screen thread applies them. Their ids are #218's own; they are not rule ids of an architecture document. Where a rule took one over, the row names the rule.

| #218 | Decision | Now in |
| --- | --- | --- |
| D4 | An action that a plan limit stops stays enabled and opens a dialog. | F56 |
| D5 | "No free seat" has one way to support: its "Request a plan change" button. | `docs/roadmap.md`, 37a-frontend-2 |
| D6 | A list grows with Load more, with no page in the URL. | F9, F10 |
| D7 | GetMyTenant's error shows in the shell. Loading stays generic. | #218 (frame 7.02) |
| D8 | Dialog and RowMenu keep the sizes of `packages/ui`. | `docs/roadmap.md`, 37a-shared-components |
| D9 | The locked role card of F51. | F51 |
| D10 | No Freshness line under a list's title. | F59 |
| D11, D12 | Files download with `apiDownload`. A file's name is made once, on the server, in the person's time zone. | F1 (`apiDownload`) |
| D13 | A Table column shows from a container width (`show: "wide"`), with a container token. | F20 (`cq-table-wide`) |
| D14 | Pending invitations = max(0, seats − members). | `usePlan` of the tenant web |
| D15 | The Members banner shows at and over the limit, with "View invitations" only while an invitation is pending. | F56 |
| D16 | No count beside Invite. The invite dialog says "{count} seats left.". | F56 |

The standing rules of #218:

- Where a frame contradicts only a rule, and the principle of D4 to D16 fits, the frame wins and the rule itself changes. No value is invented, and there is one way to support.
- Arabic: the organisation's Admin role is مشرف (مسؤول only in مسؤول النظام). Email is البريد الإلكتروني. Singular or plural follows how many people a dialog invites.

## 4. Rejected options

Do not offer these again. Where an architecture rule or a roadmap step already holds the reason, the row points to it.

| Date | Rejected option | Why |
| --- | --- | --- |
| 2026-11-08 | The platform's `user.suspended` entry holds the reason | `docs/roadmap.md`, 37b-backend (A8) |
| 2026-11-10 | The status tabs' counts follow the search | `docs/roadmap.md`, 37b-backend |
| 2026-11-11 | Turn off "Require branches to be up to date" | Nothing would test E2E on the merged result (section 2). |
| 2026-11-11 | An organisation with no Owner after its last Owner leaves | Nobody could manage it (section 2). |
| 2026-11-11 | Rename "Organisation" to "Workspace" | A high cost and no B2C behaviour (section 2). |
| 2026-11-11 | Report the Wolverine race of #227 upstream | Wolverine fixed it in 6.63.0 (section 2). |
| 2026-11-11 | Partitions, or a DELETE grant, for the audit retention | R18, R19 |
| 2026-11-12 | The retention job's list message carries the period | K14 |
| 2026-11-13 | One key with 0 as off, in place of a dependent limit; a greyed hint only | E1; `docs/roadmap.md`, 37d |
| 2026-11-13 | ICU plural syntax in the notification texts, or a reworded Arabic sentence | A `Days` value kind is smaller, and correct in every language (U1, U2; #273). |
| 2026-11-14 | The Owner's consent before a support session | Support could not act when the Owner is unreachable (section 2, Support access's shape). |
| 2026-11-14 | Clerk's Enhanced Administration add-on from the start, or impersonation of our own | Section 2, the Clerk quota. |
| 2026-11-14 | A `SECURITY DEFINER` function that reads invitation addresses for the platform's log | A read path that bypasses row level security is a hole in tenant isolation. The platform sends one query for each tenant on the page instead (W3; #280). |
| 2026-11-14 | Two messages that check that an invitation is still pending before its email | It needs a hand-written retry count. A contract with its own short read-only transaction does it instead (W1; #280). |
| 2026-11-14 | The template ships no feature flag, or example flags that change nothing | Section 2, the kill switch `emails.send`. |
| 2026-11-14 | Emails dropped while `emails.send` is off, written to the log only | Section 2: invitations, codes and warnings would be lost. |
| 2026-11-14 | One alert for each dead letter, or a Better Stack threshold | Section 2, the dead letter's alert. |
| 2026-11-14 | The live stream of notifications behind the terms gate | The platform's live bell would stop for a system admin who is also a member and has not accepted (section 2, the exemptions of the terms gate). |
| 2026-11-16 | A new audit operation for the last warning before an unpaid organisation moves to the default plan (13.19), with an Activity log sentence | 12.12 and 7.11 draw no entry of it, so the operation would add a row that no frame draws; the notification is named apart instead (`docs/roadmap.md`, 40b-backend, part 10; U9). |
| 2026-11-25 | The host and the generators find a product's modules and keys by a scan of `Modules/` | Section 2, the two lists of step 41: a scan hides what is registered and is hard to debug. |
| 2026-11-25 | A product adds its extensions to the template's own files | Section 2, the two lists of step 41: each merge of the template would conflict. |
| 2026-11-25 | The example business module ships in the apps, and a product deletes it | Section 2, the example module of step 41. |
| 2026-12-02 | Step 43: every critical journey only with the mocked API (option A) | A broken contract between a screen and the API would then show only in the generated client's checks. The coordinator thread's default, which the maintainer can reverse (`docs/roadmap.md`, step 43). |
| 2026-12-02 | Step 43: every critical journey with the real API and a database (option C) | About 25 more minutes of CI per pull request, and more tests that fail by timing. The coordinator thread's default, which the maintainer can reverse (`docs/roadmap.md`, step 43). |
| 2026-12-04 | Step 46: Terraform on Azure in place of Railway | Section 2, the infrastructure of step 46. |
