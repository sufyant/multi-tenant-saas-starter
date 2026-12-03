import { expect, request } from "@playwright/test";

/** The host's address, where its fakes answer (apps/api/tests/Api.FullStackHost, TestEndpoints). */
const api = "http://localhost:8080";

type Email = { to: string; subject: string; text: string };

/** The emails sent to the address so far, the latest first. */
async function emailsTo(address: string): Promise<Email[]> {
  const context = await request.newContext();
  const answer = await context.get(`${api}/e2e/emails`, {
    params: { to: address },
  });
  const emails = (await answer.json()) as Email[];
  await context.dispose();
  return emails;
}

/** The first match of the pattern in the latest email to the address, once the API's worker has sent one that holds it. */
export async function fromEmailTo(
  address: string,
  pattern: RegExp,
): Promise<string> {
  let found = "";
  await expect
    .poll(
      async () => {
        const [latest] = await emailsTo(address);
        found = latest?.text.match(pattern)?.[0] ?? "";
        return found;
      },
      {
        timeout: 60_000,
        message: `an email to ${address} that matches ${pattern}`,
      },
    )
    .not.toBe("");
  return found;
}
