# Standards: the books, industry practice and our gaps

This document compares the template with the books and the industry guidance that it follows. For each area it says what the sources ask, what the repository does today, the gap, and the action. It is a plan. It changes no rule: a rule changes in its own place (`docs/decisions.md`, section 1), in the pull request that does the action.

The facts are from `main` at #380 and from the CI run of #380 (run 47700978183, 2026-12-06).

## 1. The sources

The reading lists of `apps/api/AGENTS.md` and `docs/frontend/AGENTS.md` are the base. Fixed rule 1 of `apps/api/docs/ARCHITECTURE.md` says that each decision agrees with them and with industry practice. This document adds a source only for an area that the lists do not cover.

| Area | Sources in the reading lists | Sources this document adds |
| --- | --- | --- |
| Testing | Freeman and Pryce, *Growing Object-Oriented Software, Guided by Tests*; Khorikov, *Unit Testing Principles, Practices, and Patterns* | Winters, Manshreck, Wright, *Software Engineering at Google*, chapters 11 to 14; Fowler, "TestPyramid"; Vocke, "The Practical Test Pyramid" |
| Architecture and domain | Ousterhout; Hunt and Thomas; Richards and Ford; Ford, Parsons, Kua; Fowler, PoEAA; Evans; Vernon; Khononov | none |
| Multi-tenancy | Golding, *Building Multi-Tenant SaaS Architectures*; Azure Architecture Center, multitenant guidance | AWS, "SaaS Lens" of the Well-Architected Framework |
| Data and messaging | Kleppmann and Riccomini; Richardson; Hohpe and Woolf | none |
| Delivery | Humble and Farley, *Continuous Delivery* (cited in `docs/deployment.md`) | Forsgren, Humble, Kim, *Accelerate*, chapter 2; DORA, "Four key metrics" |
| Infrastructure and settings as code | Morris, *Infrastructure as Code* (cited in `docs/github-settings.md`) | For a product on a cloud: Brikman, *Terraform: Up & Running*; HashiCorp, "Style guide" and "Standard module structure"; Microsoft, Cloud Adoption Framework, "Resource naming" and "Resource tagging"; Microsoft, Azure Well-Architected Framework |
| Secrets | The Twelve-Factor App, "III. Config" | OWASP, "Secrets Management Cheat Sheet"; GitHub Docs, "About security hardening with OpenID Connect" |
| Resilience and operations | Nygard, *Release It!*; The Twelve-Factor App | Beyer, Jones, Petoff, Murphy, *Site Reliability Engineering*, chapters 4, 6, 14, 15, 17 and 26; Beyer et al., *The Site Reliability Workbook*, chapters 2 and 5 |
| Security | OWASP API Security Top 10; OWASP ASVS; RFC 10017 | Shostack, *Threat Modeling: Designing for Security*; OWASP, "Threat Modeling Cheat Sheet" |
| Documentation | ASD-STE100 (`apps/api/AGENTS.md`, "Writing") | Nygard, "Documenting Architecture Decisions"; Procida, Diátaxis |
| Accessibility | W3C, WCAG 2.2 | none |

## 2. Summary

The template follows its sources closely in architecture, tenant isolation, messaging, delivery and supply-chain security. Each area cites its book, and the deviations are written down (`apps/api/docs/ARCHITECTURE.md`, section 11; `docs/frontend/ARCHITECTURE.md`, section 8).

The gaps are in four places. The API's tests have no unit layer for the domain, so the commit stage of CI takes about 30 minutes. The operations have alerts but no service level objectives, no incident process and no stated recovery targets. Security has no threat model and no declared ASVS level. Privacy has no record of processing and no list of sub-processors. Delivery is not measured.

The actions, ranked by value. A rank compares the value of the action with its cost: risk removed, time saved for each pull request, and the work it takes.

| Rank | Action | Section | Size |
| --- | --- | --- | --- |
| 1 | Unit tests for the domain model; push edge cases down from the integration tests | 3.1 | Large, in parts |
| 2 | A commit stage under 10 minutes: the fast tests first, the integration tests in parallel jobs | 3.1, 3.4 | Medium |
| 3 | Service level objectives and an error budget for the API | 3.6 | Small |
| 4 | Recovery targets (RPO and RTO), checked by the restore drill of 47b | 3.6 | Small |
| 5 | A threat model of the template, and a declared ASVS level with a map | 3.7 | Medium |
| 6 | A record of processing and a list of sub-processors | 3.11 | Small |
| 7 | An incident and postmortem process | 3.6 | Small |
| 8 | The four key metrics of delivery, from GitHub's data | 3.4 | Small |
| 9 | A scheduled `plan` of every settings file, to find drift | 3.5 | Small |
| 10 | A rotation schedule for each secret | 3.5 | Small |
| 11 | A load test of the main paths, before a product's first customer | 3.8 | Medium |
| 12 | The decision log gets a status and the consequences; documents follow Diátaxis | 3.9 | Small, over time |

## 3. The areas

### 3.1 Testing

**What the sources say.**

- The test pyramid: many fast unit tests at the base, fewer integration tests, few end-to-end tests at the top (Fowler, "TestPyramid"; Vocke, "The Practical Test Pyramid").
- Google suggests about 80 % narrow unit tests, 15 % integration tests and 5 % end-to-end tests (*Software Engineering at Google*, chapter 11, "Test Scope").
- Khorikov, chapter 7, puts the domain model and the algorithms under unit tests, and the controllers (our handlers and endpoints) under integration tests. Chapter 8: check as many edge cases as possible with unit tests; an integration test covers the longest happy path and each edge case that a unit test cannot reach.
- Khorikov, chapter 10, and our rule 2 of section 9 agree: an integration test uses the real database, not a fake.

**What we do today.** Test methods counted by their attributes (`[Fact]`, `[Theory]`; for TypeScript, `it` and `test`). A theory runs once for each data row, so the API's integration tests run more cases than the methods below.

| Layer | Where | Test methods | Speed |
| --- | --- | --- | --- |
| API unit | `apps/api/tests/Api.UnitTests` | 17. None of them tests the domain: they test storage, the personal data filter and the OpenAPI contract | Fast |
| API architecture | `apps/api/tests/Api.ArchitectureTests` | 209 | Fast |
| API integration (real PostgreSQL, a real host) | `apps/api/tests/Api.IntegrationTests` | 1,599 (207 theories, 564 data rows) | 1,628 s of CI |
| API end to end | `apps/api/tests/Api.EndToEndTests` | 1 | Inside the API job |
| Example product | `apps/api/tests/ExampleProduct` | 20 | 607 s of CI with its build |
| Frontend unit and component (Vitest) | `apps/web`, `apps/platform`, `packages/ui`, `packages/api-client` | about 2,030 | Inside the Node job, 284 s with types and build |
| Frontend browser, mocked API (Playwright) | `apps/web/e2e`, `apps/platform/e2e` | about 196 | 1,108 s of CI with the builds |
| Full stack (browser, real API and database) | `apps/web/e2e/full-stack` | 4 journeys | 4 minutes of CI |

The domain has 61 public methods that return a `Result` (an invariant that can refuse), in about 146 files. No unit test calls them. The integration tests check their rules through HTTP, for example 394 test methods under `Tenant/`.

CI of #380: the run took about 30 minutes, set by the job "API: build and test" (29 minutes, of which the test step is 27). The jobs used about 76 runner minutes together.

**Does it follow the pyramid?**

- The frontend: yes. About 2,030 unit and component tests, about 196 browser tests, 4 full-stack journeys.
- The API: no. Its shape is a diamond: almost no base, a wide middle. Section 9 of `apps/api/docs/ARCHITECTURE.md` names a unit test of the domain as its first kind ("A cancelled tenant cannot be activated"), but no such test exists. The integration tests are correct and valuable: they are the only check of row level security, concurrency, the outbox and the host layout. They also carry every domain edge case, and each one starts a host and a database transaction.

**The gap.** Each domain edge case costs a medium test where a small test would do (*Software Engineering at Google*, chapter 11, "Test Size"). The cost is about 27 minutes of each pull request, and slow feedback while a thread works.

**The action (rank 1).** In parts, one module at a time, test first:

1. Write unit tests for the aggregates' methods that return a `Result`: each invariant and each refusal. Start with ControlPlane's `Tenant`, which has the most rules.
2. Before an integration test goes, check that its refusal still reaches the client: the HTTP status and the error code of the `problem+json` answer, which the frontend reads. A unit test of the aggregate does not see the endpoint. So each module keeps, or gets, one table-driven integration test that walks every refusal code of the module through its endpoint. A deleted test then loses only the domain logic that the new unit test covers.
3. Then, for each integration test that checks only a domain rule already covered by the new unit tests and by that refusal test, delete it or keep it as the one happy path (Khorikov, chapter 8). Keep every test of row level security, locks, the outbox, sagas, idempotency, the host roles and the contract.
4. Record the counts before and after each part, as `apps/api/AGENTS.md` asks.

The target is the shape of the sources, not a number of tests. A useful check: the integration tests fall, the unit tests rise, and the API job's test step gets shorter.

### 3.2 Architecture and domain

**What the sources say.** A modular monolith with clear module boundaries, a domain in the business language, aggregates that protect their invariants, and fitness functions that check the architecture (Evans; Vernon; Khononov; Richards and Ford; Ford, Parsons, Kua, chapter 2).

**What we do today.** Five projects per module, contracts between modules, one schema per module, Wolverine's outbox, 209 architecture tests as fitness functions, a rule id for each rule, and a table of deviations (`apps/api/docs/ARCHITECTURE.md`, sections 2, 3 and 11).

**The gap.** None in the design. One cost: `apps/api/docs/ARCHITECTURE.md` has 1,061 lines, and some rules hold a long history (for example B12). A long rule is hard to read before a change.

**The action.** None now. When a rule is next changed, move its history into the flow file and keep the rule short. A rule says what holds; a flow file says how it came to be.

### 3.3 Multi-tenancy

**What the sources say.** Isolation on every path, the tenant resolved once, tenant-aware operations (metrics and logs per tenant), and protection against a noisy neighbour (Golding; Azure Architecture Center, "Architectural approaches for a multitenant solution"; AWS, "SaaS Lens").

**What we do today.** Row level security as the only tenant filter, the tenant in the path and proven by membership, isolation tests that cover every tenant table automatically, plans and limits per tenant (`apps/api/docs/ARCHITECTURE.md`, sections 4 and 6).

**The gap.**

- Tenant-aware telemetry: this review did not check that each span and log carries the tenant id. Golding asks for it so that an operator can see one tenant's load and errors.
- Noisy neighbour: the rate limit is per pod and per user, a written deviation (section 11). There is no limit per tenant.

**The action.** Check the tenant id on spans and logs, and add it where it is missing. It is not personal data (K3). Leave the limit per tenant to a product with many tenants.

### 3.4 Continuous delivery

**What the sources say.**

- One build, the same deployment to every environment, smoke tests, a push-button release (Humble and Farley, chapter 5).
- The commit stage gives feedback in under 10 minutes, ideally under 5. Slower tests move to a later stage (Humble and Farley, chapter 7, "The Commit Stage").
- Measure delivery with the four key metrics: deployment frequency, lead time for changes, change failure rate and time to restore service (*Accelerate*, chapter 2; DORA).

**What we do today.** One image per app, deployed by digest, migrations then smoke tests, a manual production release, a rollback workflow, image scans, provenance (`docs/deployment.md`, sections 1, 2, 6 and 18).

**The gap.**

- The commit stage takes about 30 minutes, three times the book's limit.
- Staging runs only the smoke test, no acceptance stage (a known gap, `docs/deployment.md`, section 10).
- Nobody measures the four key metrics.

**The action.**

- Rank 2: split the API job. The build, the unit tests and the architecture tests form the commit stage. The integration tests run in parallel jobs (shards by test class), so the wall time falls. Rank 1 also shortens it. The gate `CI` still waits for every job.
  - Shards cut the wall time but raise the runner minutes: each shard checks out, builds (93 s in #380's run) and starts its own PostgreSQL. An estimate from #380's run: today the API job uses about 29 runner minutes and the pull request about 76. With a commit-stage job of about 4 minutes and three shards of about 12 minutes each, the API part uses about 40 runner minutes, and the pull request about 87, while its wall time falls from about 30 to about 19 minutes (set then by the Playwright job). Rank 1 lowers both numbers.
  - The template is public, so its minutes are free. A product inherits `ci.yml` with `git merge upstream/main`, and a private repository pays for its minutes beyond the free quota. So the shard count is one value at the top of the job (a matrix input, default 3). A product short of minutes sets it to 1 and keeps one integration job, with today's cost.
- Rank 8: a small script reads GitHub's runs of `delivery.yml` and `rollback.yml` and prints the four metrics each month. No new service.

### 3.5 Infrastructure, settings and secrets as code

**What the sources say.**

- Define everything as code, apply it through a pipeline, and find drift (Morris, *Infrastructure as Code*, chapters 2 and 8).
- Keep a secret in one store, give each workload its own identity, rotate secrets on a schedule, and use short-lived credentials in CI (OWASP, "Secrets Management Cheat Sheet"; GitHub Docs, OpenID Connect).

**What we do today.** The template stays on Railway (`docs/decisions.md`, 2026-12-04; Terraform on Azure is a rejected option for the template). Its settings are code with a `plan` and an `apply` each: `.railway/`, `.clerk/`, `.betterstack/`, `.stripe/`, `.cloudflare/`, and GitHub's settings in `docs/github-settings.md`. The maintainer runs every `apply`. Secrets are sealed Railway variables, a few GitHub secrets, and the maintainer's password manager. GitHub's secret scanning and push protection are on.

**The gap.**

- Drift shows only when someone runs `plan`.
- No document gives a rotation period for each secret, or the steps to rotate it.

**The action.**

- Rank 9: a weekly workflow runs each `plan` that needs only a read token, and fails on a difference. Where a provider has no read-only token (Better Stack, `docs/deployment.md`, section 16), the plan stays manual. Each `plan` is a script with no build, so a run takes about 2 runner minutes, about 9 a month. A repository variable turns the workflow on, as `DEPLOY_STAGING` does for the deploy, so a product that does not want the minutes leaves it off.
- Rank 10: a table in `docs/deployment.md`: each secret, its owner, its period, and how to rotate it.

A product on a cloud provider follows the sources of section 1 for Terraform: one folder and one state per environment, modules for what repeats, the standard module structure, the Cloud Adoption Framework's names and tags, one secret store, and OIDC for CI. A product writes that design in its own repository.

### 3.6 Observability and site reliability

**What the sources say.**

- Alert on symptoms that users see (*Site Reliability Engineering*, chapter 6).
- Set service level objectives and an error budget, and let the budget decide between features and reliability (chapter 4; *The Site Reliability Workbook*, chapter 2).
- Manage an incident with clear roles, and write a blameless postmortem (chapters 14 and 15).
- A backup that was never restored is not a backup; test the restore (chapter 26).

**What we do today.** OpenTelemetry for logs, metrics and traces, personal data filtered before export, error tracking for the three apps, monitors, a worker heartbeat, and three symptom alerts: the 5xx share, slow answers and the message wait (`docs/deployment.md`, section 16). The restore drill and the rollback drill are in `docs/deployment.md`, section 19.

**The gap.**

- The alerts have thresholds but no objective: no availability or latency target, no error budget.
- No incident process and no postmortem template.
- No recovery point objective (RPO) or recovery time objective (RTO). The restore drill proves that a restore works, but not how much data and time it may lose.
- Production's backups stay inside Railway (known gap, `docs/deployment.md`, section 10).

**The action.**

- Rank 3: two objectives for the API, from the data the alerts already use: availability (share of answers that are not 5xx) and latency (95th percentile). Each with a rolling window of 28 days and its error budget. The alerts become burn-rate alerts (*The Site Reliability Workbook*, chapter 5). Why 28 days, not 30: four whole weeks hold the same number of weekends in every window, so the traffic of two windows compares (*The Site Reliability Workbook*, chapter 2, "Choosing an appropriate time window"). A product takes the template's window, so the two do not drift.
- Rank 4: an RPO and an RTO in `docs/deployment.md`, and the restore drill records the time it took.
- Rank 7: an incident page in `docs/deployment.md` (who leads, where to write, when to roll back) and a postmortem template.

### 3.7 Security

**What the sources say.**

- Choose an ASVS level and verify each of its requirements (OWASP ASVS 5.0, "How to use the ASVS").
- Model the threats before the design is fixed, and again when it changes (Shostack; OWASP, "Threat Modeling Cheat Sheet").
- Check the supply chain: dependencies, images, provenance (OpenSSF Scorecard, cited in `docs/github-settings.md`).

**What we do today.** Rules cite ASVS and the API Top 10 where they apply (16 places). CodeQL, secret scanning, dependency review, image scans, non-root images, provenance. Tenant isolation is tested on every table.

**The gap.**

- No declared ASVS level, so nobody can say which requirements are met.
- No threat model. The risky paths are known (support access, invitations, billing webhooks, the system door), but no document lists their threats and controls.
- No dynamic scan of the running app.

**The action (rank 5).** One document: a data-flow diagram of the template, the threats of each trust boundary (STRIDE), and the control or the test for each. Then declare ASVS level 2, the usual level for an app with personal data, and map each requirement to a rule, a test or a gap. A dynamic scan (OWASP ZAP's baseline scan against staging) is a later option; it needs a decision on where it runs.

### 3.8 Performance and capacity

**What the sources say.** Know the capacity before the load comes; test it under realistic load (Nygard, *Release It!*; *Site Reliability Engineering*, chapter 17).

**What we do today.** Time limits and bounded retries on every external call, bulkheads in the test runs, connection budgets (`apps/api/docs/ARCHITECTURE.md`, section 8 and section 9, rule 7). No load test.

**The gap.** Nobody knows how many requests a pod serves before the latency alert fires.

**The action (rank 11).** One load test of the main read and write paths against staging, before a product's first customer. Record the result as the capacity of one pod.

### 3.9 Documentation

**What the sources say.**

- An architecture decision record holds the context, the decision, its status and its consequences (Nygard, "Documenting Architecture Decisions").
- Four kinds of document, kept apart: tutorials, how-to guides, reference and explanation (Procida, Diátaxis).

**What we do today.** ASD-STE100, numbered sections, a codemap, a rule id for each rule, a decision log with the date, the reason and the source, and a list of rejected options (`docs/decisions.md`).

**The gap.**

- The decision log has no status (for example, superseded) and no consequences column. A reversed decision is found only by reading.
- `docs/deployment.md` (1,041 lines) mixes how-to steps and reference tables.

**The action (rank 12).** Add a status to a row when a later decision replaces it. Split a long document by its kind when it is next changed. No big rewrite.

### 3.10 Accessibility

**What the sources say.** WCAG 2.2, level AA.

**What we do today.** Step 43: axe checks in Playwright, keyboard tests, a review (`docs/frontend/accessibility.md`).

**The gap.** None found in this review.

### 3.11 Privacy and data protection

**What the sources say.**

- Keep personal data no longer than its purpose needs (GDPR, Article 5(1)(e), storage limitation).
- Give a person a copy of their data, erase it on request, and give it in a portable format (Articles 15, 17 and 20).
- Build data protection into the design and the defaults (Article 25).
- Keep a record of processing: what data, why, for whom, how long, which processors (Article 30).
- Assess the impact before a processing with high risk (Article 35, a DPIA).
- Name each processor in a contract, and tell the customer about each sub-processor (Article 28).

**What we do today.**

- Export: a person asks for a copy of their data and downloads it for 7 days (`apps/api/docs/flows/personal-data-export.md`; F62, citing Articles 15, 17 and 20).
- Erasure: a person deletes their own account, or a system admin deletes it (`apps/api/docs/flows/user-deletion.md`). A closed tenant's data is purged after its reopen period (`apps/api/docs/flows/tenant-purge.md`).
- Retention: the audit logs have a retention per plan (K14), notifications have a retention, and Wolverine removes handled messages (W13).
- By design: no personal data leaves the process in logs, traces or errors (`apps/api/docs/ARCHITECTURE.md`, section 7, "Telemetry", rule 2); a notification stores a user id, never a name or an address (K3); an invitee's address shows only to a viewer who may read invitations (`docs/decisions.md`, 2026-11-14, Article 25).

**The gap.**

- No record of processing. No document lists each kind of personal data, its purpose, its legal basis, its retention and where it is stored.
- No list of sub-processors: Clerk (sign-in), Resend (email), Better Stack (errors and telemetry), Stripe (billing, when on), Cloudflare (file storage) and the hosting provider. A product's first customer asks for both, usually with its data processing agreement.
- No DPIA template. The template itself is not high risk, but a product can be (for example with health or special category data).

**The action (rank 6).** One document, `docs/privacy.md`: the record of processing for the template's data, the sub-processor list with each one's purpose, data and region, and the retention of each kind of data with its rule. A product copies it and adds its own data. A DPIA template is added when a product needs one.

### 3.12 Areas not started

These are planned or deferred (`docs/roadmap.md`, section 16). The sources apply when each starts:

- Preview environments (46b-preview): Humble and Farley, chapter 5.
- The status page: *Site Reliability Engineering*, chapter 15 (communication in an incident).
- Enterprise SSO: OWASP ASVS, V6 and V10 in 5.0 (authentication and OAuth).
- Public API keys and outgoing webhooks: OWASP API Security Top 10; Standard Webhooks.
- Data residency and more than one region: Azure Architecture Center, "Deployment Stamps" pattern; Golding. A product that needs it designs it in its own repository.

## 4. What this review did not check

- The test counts are counts of test methods in the source, not of executed cases. The exact numbers come from the xUnit runner's `-list tests` and Vitest's own list.
- The CI cost is from one run. A different run can differ by a few minutes.
- The runner minutes after the shards (section 3.4) are an estimate from that run, not a measurement.
- The tenant id on spans and logs (section 3.3) was not checked in the code.
- The chapter numbers are from the editions named in the reading lists. Where an edition is not named, the chapter can differ.
