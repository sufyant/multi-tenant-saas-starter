import { readFileSync } from "node:fs";
import path from "node:path";
import { createRailwayContext, project } from "railway/iac";
import { describe, expect, it } from "vitest";
import api from "../../../.railway/api.json";
import program from "../../../.railway/railway";
import infrastructure from "../../../.railway/web.json";
import { readEnv } from "./env";

const valid = {
  API_URL: "https://api.example.test",
  CLERK_PUBLISHABLE_KEY: "pk_test_x",
  CLERK_SECRET_KEY: "sk_test_x",
  APP_ENVIRONMENT: "local",
  WEB_APP_URL: "https://app.example.test",
};

describe("env", () => {
  it("ReadEnv_EveryVariable_ReturnsThem", () => {
    expect(readEnv(valid).API_URL).toBe("https://api.example.test");
  });

  it("ReadEnv_MissingApiUrl_FailsWithItsName", () => {
    expect(() => readEnv({ ...valid, API_URL: undefined })).toThrow("API_URL");
  });

  // Decision 1 of the deploy step: the image reads the publishable key at run time, so its name has no NEXT_PUBLIC_ (F7).
  it("ReadEnv_MissingPublishableKey_FailsWithItsName", () => {
    expect(() =>
      readEnv({
        ...valid,
        CLERK_PUBLISHABLE_KEY: undefined,
        NEXT_PUBLIC_CLERK_PUBLISHABLE_KEY: "pk_test_x",
      }),
    ).toThrow("CLERK_PUBLISHABLE_KEY");
  });

  it.each(["production", "staging", "local", "preview-182"])(
    "ReadEnv_AppEnvironment_%s_ReturnsIt",
    (environment) => {
      expect(
        readEnv({ ...valid, APP_ENVIRONMENT: environment }).APP_ENVIRONMENT,
      ).toBe(environment);
    },
  );

  // Without the web app's origin General and "Organisation not found" could not write an organisation's address: the app does
  // not start.
  it.each([undefined, "", "app.example.test"])(
    "ReadEnv_WebAppUrl_%s_FailsWithItsName",
    (url) => {
      expect(() => readEnv({ ...valid, WEB_APP_URL: url })).toThrow(
        "WEB_APP_URL",
      );
    },
  );

  // A missing name would show production's frame in a test environment, or the other way round: the app does not start.
  it.each([undefined, "", "Staging", "preview"])(
    "ReadEnv_AppEnvironment_%s_FailsWithItsName",
    (environment) => {
      expect(() => readEnv({ ...valid, APP_ENVIRONMENT: environment })).toThrow(
        "APP_ENVIRONMENT",
      );
    },
  );

  // Playwright's server only (F60); any other value is no test locale.
  it("ReadEnv_PseudoLocale_ReturnsIt", () => {
    expect(
      readEnv({ ...valid, E2E_PSEUDO_LOCALE: "1" }).E2E_PSEUDO_LOCALE,
    ).toBe("1");
  });

  it("ReadEnv_PseudoLocaleNotOne_FailsWithItsName", () => {
    expect(() => readEnv({ ...valid, E2E_PSEUDO_LOCALE: "yes" })).toThrow(
      "E2E_PSEUDO_LOCALE",
    );
  });

  it("ReadEnv_SourceRevision_ReturnsIt", () => {
    expect(
      readEnv({ ...valid, SOURCE_REVISION: "a1b2c3d4e5" }).SOURCE_REVISION,
    ).toBe("a1b2c3d4e5");
  });

  // Traces are optional: without an endpoint they do not start (F67). The exporter reads both variables itself.
  it("ReadEnv_OtlpEndpointAndHeaders_ReturnsBoth", () => {
    const variables = readEnv({
      ...valid,
      OTEL_EXPORTER_OTLP_ENDPOINT: "https://in.example.test",
      OTEL_EXPORTER_OTLP_HEADERS: "Authorization=Bearer x",
    });

    expect(variables.OTEL_EXPORTER_OTLP_ENDPOINT).toBe(
      "https://in.example.test",
    );
    expect(variables.OTEL_EXPORTER_OTLP_HEADERS).toBe("Authorization=Bearer x");
  });

  it("ReadEnv_OtlpEndpointThatIsNoUrl_FailsWithItsName", () => {
    expect(() =>
      readEnv({ ...valid, OTEL_EXPORTER_OTLP_ENDPOINT: "in.example.test" }),
    ).toThrow("OTEL_EXPORTER_OTLP_ENDPOINT");
  });

  // Error tracking is optional: without a DSN it does not start, so local runs, CI and the tests send nothing (F55).
  it.each([
    ["missing", undefined],
    ["empty", ""],
  ])("ReadEnv_DsnIs%s_TurnsErrorTrackingOff", (_, dsn) => {
    expect(readEnv({ ...valid, ERROR_TRACKING_DSN: dsn })).toEqual(valid);
  });

  it.each(["staging", "production"] as const)(
    "ReadEnv_DsnWithEnvironment_%s_ReturnsBoth",
    (environment) => {
      const variables = readEnv({
        ...valid,
        ERROR_TRACKING_DSN: "https://public@errors.example.test/1",
        ERROR_TRACKING_ENVIRONMENT: environment,
      });

      expect(variables.ERROR_TRACKING_DSN).toBe(
        "https://public@errors.example.test/1",
      );
      expect(variables.ERROR_TRACKING_ENVIRONMENT).toBe(environment);
    },
  );

  it("ReadEnv_DsnWithoutEnvironment_FailsWithItsName", () => {
    expect(() =>
      readEnv({
        ...valid,
        ERROR_TRACKING_DSN: "https://public@errors.example.test/1",
      }),
    ).toThrow("ERROR_TRACKING_ENVIRONMENT");
  });

  it.each(["Staging", "prod"])(
    "ReadEnv_Environment_%s_FailsWithItsName",
    (environment) => {
      expect(() =>
        readEnv({
          ...valid,
          ERROR_TRACKING_DSN: "https://public@errors.example.test/1",
          ERROR_TRACKING_ENVIRONMENT: environment,
        }),
      ).toThrow("ERROR_TRACKING_ENVIRONMENT");
    },
  );

  it("ReadEnv_DsnThatIsNoUrl_FailsWithItsName", () => {
    expect(() =>
      readEnv({
        ...valid,
        ERROR_TRACKING_DSN: "public-key",
        ERROR_TRACKING_ENVIRONMENT: "staging",
      }),
    ).toThrow("ERROR_TRACKING_DSN");
  });
});

// .railway/railway.ts gives the web service what the image needs to start (F7, F46). The test evaluates the file with the
// SDK's own context and reads the service that it declares, in each Railway environment.
type Service = {
  source?: unknown;
  deploy: { healthcheckPath: string };
  variables: Record<string, unknown>;
};
const serviceIn = async (environment: string) =>
  (
    await program(
      createRailwayContext({ projectName: "project", environment }),
      project,
    )
  ).resources
    ?.flat()
    .find(
      (resource) =>
        "name" in resource && resource.name === infrastructure.service,
    ) as unknown as Service;
const service = await serviceIn("production");

const exampleKeys = readFileSync(
  path.join(__dirname, "..", ".env.example"),
  "utf8",
)
  .split("\n")
  .filter((line) => /^[A-Z_]+=/.test(line))
  .map((line) => line.slice(0, line.indexOf("=")));

const literal = (value: string) => ({ type: "literal", value });
const shared = (name: string) => ({ type: "sharedReference", name });

describe("env in railway.ts", () => {
  it("DefineService_TheApp_SetsEveryVariableOfEnvExampleAndThePort", () => {
    expect(Object.keys(service.variables).sort()).toEqual(
      [...exampleKeys, "PORT"].sort(),
    );
    expect(service.variables.PORT).toEqual(
      literal(String(infrastructure.port)),
    );
  });

  // The traces go where the API's go, with its token: the same two shared variables, so the backend has one source (F67).
  it("DefineService_TheApp_SendsItsTracesWithTheApisVariables", () => {
    expect(service.variables.OTEL_EXPORTER_OTLP_ENDPOINT).toEqual(
      shared("OTEL_EXPORTER_OTLP_ENDPOINT"),
    );
    expect(service.variables.OTEL_EXPORTER_OTLP_HEADERS).toEqual(
      shared("OTEL_EXPORTER_OTLP_HEADERS"),
    );
  });

  it("DefineService_TheApp_ChecksTheHealthPathOfItsFile", () => {
    expect(service.deploy.healthcheckPath).toBe(infrastructure.healthPath);
  });

  // Decision 2 of the deploy step: the API over the private network, as Railway's reference to api-web's private domain.
  it("DefineService_TheApp_ReachesTheApiOverThePrivateNetwork", () => {
    expect(service.variables.API_URL).toEqual(
      literal(
        `http://\${{${api.services.web}.RAILWAY_PRIVATE_DOMAIN}}:${api.publicPort}`,
      ),
    );
  });

  // The Clerk secret key has one source: the shared variable that the API reads too.
  it("DefineService_TheApp_ReadsTheClerkKeysFromSharedVariables", () => {
    expect(service.variables.CLERK_SECRET_KEY).toEqual(
      shared("ControlPlane__Clerk__SecretKey"),
    );
    expect(service.variables.CLERK_PUBLISHABLE_KEY).toEqual(
      shared("CLERK_PUBLISHABLE_KEY"),
    );
  });

  // The web app's origin has one source: the API's authorized party of the web app, as for the platform.
  it("DefineService_TheApp_ReadsTheWebAppFromTheWebAppsAuthorizedParty", () => {
    expect(service.variables.WEB_APP_URL).toEqual(
      shared("Host__Authentication__AuthorizedParties__0"),
    );
  });

  // CI sets the image by digest, as for the API.
  it("DefineService_TheApp_HasNoSource", () => {
    expect(service.source).toBeUndefined();
  });

  // Each app has its own Errors application, so its own DSN: a shared variable without a value in the repository (F55).
  it("DefineService_TheApp_ReadsItsErrorTrackingDsnFromItsSharedVariable", () => {
    expect(service.variables.ERROR_TRACKING_DSN).toEqual(
      shared("WEB_ERROR_TRACKING_DSN"),
    );
  });

  // The environment strip names the Railway environment; production shows none.
  it.each(["staging", "production"])(
    "DefineService_InRailwayEnvironment_%s_NamesItsEnvironment",
    async (environment) => {
      expect((await serviceIn(environment)).variables.APP_ENVIRONMENT).toEqual(
        literal(environment),
      );
    },
  );

  // The environment tag of each event is set from the Railway environment, as the API's (F55).
  it.each([
    ["staging", "staging"],
    ["production", "production"],
  ])(
    "DefineService_InRailwayEnvironment_%s_TagsTheErrorsWith_%s",
    async (environment, tag) => {
      const inEnvironment = await serviceIn(environment);

      expect(inEnvironment.variables.ERROR_TRACKING_ENVIRONMENT).toEqual(
        literal(tag),
      );
    },
  );

  it("DefineService_UnknownRailwayEnvironment_StopsThePlan", async () => {
    await expect(serviceIn("preview")).rejects.toThrow("preview");
  });
});

// The values that railway.ts builds itself, for every service. `ctx.shared.X` is a reference object, so a template string
// that holds it writes "[object Object]", and `railway:plan` hides the value (docs/deployment.md, section 7). Railway's own
// syntax references a shared variable inside a string.
describe("values built in railway.ts", () => {
  const resourcesIn = async (environment: string) =>
    (
      await program(
        createRailwayContext({ projectName: "project", environment }),
        project,
      )
    ).resources?.flat() as unknown as {
      name?: string;
      variables?: Record<string, unknown>;
    }[];

  it.each(["staging", "production"])(
    "DefineProject_InRailwayEnvironment_%s_WritesNoObjectIntoAString",
    async (environment) => {
      expect(JSON.stringify(await resourcesIn(environment))).not.toContain(
        "[object Object]",
      );
    },
  );

  it.each(["staging", "production"])(
    "DefineApi_InRailwayEnvironment_%s_NamesTheStorageAccountByItsSharedVariable",
    async (environment) => {
      const resources = await resourcesIn(environment);

      for (const name of [api.services.web, api.services.worker]) {
        expect(
          resources.find((resource) => resource.name === name)?.variables
            ?.Host__Storage__Endpoint,
        ).toEqual(
          literal(
            `https://\${{shared.CLOUDFLARE_ACCOUNT_ID}}.eu.r2.cloudflarestorage.com`,
          ),
        );
      }
    },
  );
});
