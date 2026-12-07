<!-- intent-skills:start -->
## Skill Loading

Use the repository’s installed Intent. If it is unavailable, report the missing dependency instead of downloading a replacement.
Before editing files for a substantial task:
- Run `pnpm exec intent list` from the workspace root to see available local skills.
- If a listed skill matches the task, run `pnpm exec intent load <package>#<skill>` before changing files.
- Use the loaded `SKILL.md` guidance while making the change.
- Monorepos: when working across packages, run the skill check from the workspace root and prefer the local skill for the package being changed.
- Multiple matches: prefer the most specific local skill for the package or concern you are changing; load additional skills only when the task spans multiple packages or concerns.
<!-- intent-skills:end -->

Run `pnpm install` from the workspace root before the skill check. A new worktree has no `node_modules`, and Intent finds the TanStack Table skills only in `packages/ui/node_modules`. The `SessionStart` hook in `.claude/settings.json` runs the install when `node_modules` is missing at the root. Without the install, `pnpm exec intent list` answers "Command intent not found" or "No intent-enabled packages found" (`docs/agent-skills.md`, section 3).

# AGENTS.md

Behavioral guidelines to reduce common LLM coding mistakes. Merge with project-specific instructions as needed.

**Tradeoff:** These guidelines bias toward caution over speed. For trivial tasks, use judgment.

## 1. Think Before Coding

**Don't assume. Don't hide confusion. Surface tradeoffs.**

Before implementing:
- State your assumptions explicitly. If uncertain, ask.
- If multiple interpretations exist, present them - don't pick silently.
- If a simpler approach exists, say so. Push back when warranted.
- If something is unclear, stop. Name what's confusing. Ask.

## 2. Simplicity First

**Minimum code that solves the problem. Nothing speculative.**

- No features beyond what was asked.
- No abstractions for single-use code.
- No "flexibility" or "configurability" that wasn't requested.
- No error handling for impossible scenarios.
- If you write 200 lines and it could be 50, rewrite it.

Ask yourself: "Would a senior engineer say this is overcomplicated?" If yes, simplify.

## 3. Surgical Changes

**Touch only what you must. Clean up only your own mess.**

When editing existing code:
- Don't "improve" adjacent code, comments, or formatting.
- Don't refactor things that aren't broken.
- Match existing style, even if you'd do it differently.
- A file's name and folder follow N8.
- If you notice unrelated dead code, mention it - don't delete it.

When your changes create orphans:
- Remove imports/variables/functions that YOUR changes made unused.
- Don't remove pre-existing dead code unless asked.

The test: Every changed line should trace directly to the user's request.

## 4. Goal-Driven Execution

**Define success criteria. Loop until verified.**

Transform tasks into verifiable goals:
- "Add validation" → "Write tests for invalid inputs, then make them pass"
- "Fix the bug" → "Write a test that reproduces it, then make it pass"
- "Refactor X" → "Ensure tests pass before and after"

For multi-step tasks, state a brief plan:
```
1. [Step] → verify: [check]
2. [Step] → verify: [check]
3. [Step] → verify: [check]
```

Strong success criteria let you loop independently. Weak criteria ("make it work") require constant clarification.

**End every report with what you skipped, what you did not check, and the risks.** A report is a pull request description, a review, or the answer to a task. Write "none" when there is nothing. The reader must not find a gap later that you knew about.

---

**These guidelines are working if:** fewer unnecessary changes in diffs, fewer rewrites due to overcomplication, and clarifying questions come before implementation rather than after mistakes.

## The plan

- The plan is `docs/roadmap.md`. A step's pull request updates its own row.
- The order of the work and the open work are in `docs/roadmap.md`, section 17.

## Decisions

- Decisions live in their own places; `docs/decisions.md`, section 1, names them and holds every other decision and every rejected option. Read it before you ask the maintainer a decision or reopen one.
- Every decision taken in a thread goes into its place in the same pull request.

## Pull requests

- Bring a branch up to date with a rebase on `origin/main`, and push it with `--force-with-lease`. Never merge `main` into a branch.
- GitHub's default "Update branch" button merges `main` into the branch. Use its "Update with rebase" instead.
- A red job that your change does not touch usually means `main` is red, or a race. Read `main`'s last Delivery run first. E2E runs only on a pull request, never on a push to `main`.
- When the maintainer must act, the body has a heading "Maintainer's tasks" that lists each task: an apply, an upload, a setting, a decision.
- A pull request merges only under the merge rule of `docs/decisions.md`, section 2 (the row of 2026-12-07): the coordinator's approval at the head commit, green required checks, and no open review thread. When yours is ready for review, say so in your report and stop; do not merge it. A project thread, or the Project's coordinator, never writes a comment that starts with "Coordinator review:", and never resolves a review thread that it did not fix.

## Repository settings

- GitHub settings are code. They live in `docs/github-settings.md`, `.github/rulesets/` and `scripts/github/apply-settings.sh`.
- Never change a setting only in the GitHub interface. Change the document and the script or the JSON in a pull request. The maintainer then runs `pnpm github:apply`.
- Never run `pnpm github:apply` yourself. You may run `pnpm github:check`.
- Never turn on auto-merge for a pull request. The maintainer does it.
- Railway settings are code: `.railway/railway.ts`. Never run `pnpm railway:apply` yourself. You may run `pnpm railway:plan`.
- Never read the Railway variables (`railway variables`, or a tool that lists them): they hold secrets. Read a deployment's status and logs only.
- Never connect to a deployed database. The maintainer runs the queries of `docs/deployment.md`.
- Clerk settings are code: `.clerk/`. Never run `pnpm clerk:apply` yourself. You may run `pnpm clerk:plan`.
- Never change a user or a setting in the Clerk dashboard.
- Better Stack settings are code: `.betterstack/`. Never run `pnpm betterstack:apply` yourself. You may run `pnpm betterstack:plan`.
- Stripe settings are code: `.stripe/`. Never run `pnpm stripe:apply` yourself. You may run `pnpm stripe:plan` when a key is present.
- Cloudflare settings are code: `.cloudflare/`. Never run `pnpm cloudflare:apply` yourself. You may run `pnpm cloudflare:plan` when a token is present.
- Never create or push a `v*` tag. A release is the maintainer's decision.
- Never approve a production deployment. It is the maintainer's decision.

## Workflows

- `ci.yml` verifies. `delivery.yml` delivers. `rollback.yml` deploys an earlier release to production. `deploy.yml` holds the only copy of the deploy steps, and `publish-image.yml` the only copy of the publish steps. Each deploy and rollback handles the API, the web app and the platform app together. `agent-skills.yml` reports every week when an agent skill changed upstream.
- A `run` block over 15 lines goes into `scripts/ci/` or `scripts/deploy/`.

## Agent skills

- Skills live in `.claude/skills` as real folders. Never commit a symlink or an `.agents/` folder. One exception: the TanStack Table skills ship inside their packages (`docs/agent-skills.md`).
- Add an upstream skill only for a tool this repository uses or has a planned place for. Add an own skill only for a way of working that no document gives. `docs/agent-skills.md` lists both kinds.
- Agents never install, update or remove an upstream skill. Report a stale or missing skill to the maintainer.
- An own skill changes in a pull request, with its evaluation run before and after the change (`docs/agent-skills.md`, section 5).

## Generated code

- A version change of Wolverine, Orval or any other generator package changes a source of generated code. Run `pnpm generate` from the repository root and commit what it changes. The CI job "Generated files: current" fails otherwise (`apps/api/docs/ARCHITECTURE.md`, section 2, "Generated files"). `docs/github-settings.md`, section 3.2, says how to fix a Dependabot pull request.

## Monorepo tasks

- In `turbo.json`, the web `build` depends on its own `check-types`, because `next build` cleans `.next` while `next typegen` writes to it.
