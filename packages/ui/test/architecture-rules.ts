// The frontend's architecture rules as fitness functions (Ford, Parsons, Kua, Building Evolutionary Architectures, Chapter 2). Each
// rule is a pure function of a folder: it reads files and returns its findings, one line each, `path:line: what`. An app's or a
// package's `architecture.test.ts` calls the rules for its own folders and expects no finding. docs/frontend/ARCHITECTURE.md names
// the rule each function enforces.
import { execFileSync } from "node:child_process";
import {
  existsSync,
  mkdirSync,
  mkdtempSync,
  readdirSync,
  readFileSync,
  rmSync,
  statSync,
  writeFileSync,
} from "node:fs";
import { tmpdir } from "node:os";
import { basename, dirname, extname, join, relative, sep } from "node:path";
import ts from "typescript";

export type Finding = string;

const skippedFolders = new Set([
  "node_modules",
  ".next",
  ".turbo",
  "dist",
  "build",
  "test-results",
  "playwright-report",
]);

/** Every file under a folder, as absolute paths, without dependency and build folders. */
export function filesUnder(root: string): string[] {
  if (!existsSync(root)) return [];
  const files: string[] = [];
  const walk = (folder: string) => {
    for (const name of readdirSync(folder).sort()) {
      if (skippedFolders.has(name)) continue;
      const path = join(folder, name);
      if (statSync(path).isDirectory()) walk(path);
      else files.push(path);
    }
  };
  walk(root);
  return files;
}

/** Every folder under a folder, as absolute paths, without dependency and build folders. */
function foldersUnder(root: string): string[] {
  if (!existsSync(root)) return [];
  const folders: string[] = [];
  const walk = (folder: string) => {
    for (const name of readdirSync(folder).sort()) {
      if (skippedFolders.has(name)) continue;
      const path = join(folder, name);
      if (statSync(path).isDirectory()) {
        folders.push(path);
        walk(path);
      }
    }
  };
  walk(root);
  return folders;
}

const isGenerated = (path: string) => /\.gen\.(ts|css)$/.test(path);
const isTest = (path: string) => /\.test\.(ts|tsx|mts|mjs)$/.test(path);
const isCode = (path: string) =>
  /\.(ts|tsx)$/.test(path) && !path.endsWith(".d.ts");

export type Options = {
  /** Paths, relative to the root, that the rule skips: a file, or a folder ending in `/`. */
  ignore?: string[];
};

function ignored(root: string, path: string, options: Options): boolean {
  const relativePath = relative(root, path).split(sep).join("/");
  return (options.ignore ?? []).some((entry) =>
    entry.endsWith("/")
      ? relativePath.startsWith(entry)
      : relativePath === entry,
  );
}

/** The text of a file with its comments blanked out, so a word in a comment ("right-to-left") is no finding. Lines keep their numbers. */
function withoutComments(text: string): string {
  return text.replace(/\/\*[\s\S]*?\*\/|(?<![:"'`])\/\/[^\n]*/g, (comment) =>
    comment.replace(/[^\n]/g, " "),
  );
}

function linesMatching(
  root: string,
  path: string,
  pattern: RegExp,
  what: (match: string) => string,
): Finding[] {
  const findings: Finding[] = [];
  withoutComments(readFileSync(path, "utf8"))
    .split("\n")
    .forEach((text, index) => {
      for (const match of text.matchAll(pattern)) {
        findings.push(
          `${relative(root, path)}:${index + 1}: ${what(match[0].trim())}`,
        );
      }
    });
  return findings;
}

const physicalClass =
  /(?<=^|[\s"'`{(:!])-?(?:ml|mr|pl|pr|left|right|rounded-l|rounded-r|border-l|border-r)-[\w[\].%/-]+|(?<=^|[\s"'`{(:!])text-(?:left|right)\b/g;

/** Rule F17: no physical direction class in a .tsx or .css file. Logical classes (`ms-`, `pe-`, `start-`) mirror in RTL. */
export function physicalDirectionClasses(
  root: string,
  options: Options = {},
): Finding[] {
  return filesUnder(root)
    .filter(
      (path) =>
        /\.(tsx|css)$/.test(path) &&
        !isGenerated(path) &&
        !ignored(root, path, options),
    )
    .flatMap((path) =>
      linesMatching(
        root,
        path,
        physicalClass,
        (match) => `physical direction class "${match}"; use its logical form`,
      ),
    );
}

const colorLiteral =
  /(?<![\w&])#(?:[0-9a-fA-F]{8}|[0-9a-fA-F]{6}|[0-9a-fA-F]{3,4})\b|\brgba?\(/g;

/** Rule F21: no hex colour or rgb() outside the tokens. A colour is a token: `bg-primary`, `var(--primary)`. */
export function colorLiterals(root: string, options: Options = {}): Finding[] {
  return filesUnder(root)
    .filter(
      (path) =>
        /\.(ts|tsx|css|mjs)$/.test(path) &&
        !isGenerated(path) &&
        basename(path) !== "tokens.json" &&
        !ignored(root, path, options),
    )
    .flatMap((path) =>
      linesMatching(
        root,
        path,
        colorLiteral,
        (match) => `colour literal "${match}"; use a token`,
      ),
    );
}

// A z- class with a number or an arbitrary value, except the local `z-10` (a lookahead skips it).
const numericLayerClass =
  /(?<=^|[\s"'`{(:!])-?z-(?!10(?![\w[\]-]))(?:\d+|\[[^\]]*\])(?![\w[\]-])/g;

/** Rule F53: no numeric z-index class but the local `z-10`. A layer across the page is a token: `z-sticky`, `z-popover`. */
export function numericLayerClasses(
  root: string,
  options: Options = {},
): Finding[] {
  return filesUnder(root)
    .filter(
      (path) =>
        /\.(ts|tsx|css)$/.test(path) &&
        !isGenerated(path) &&
        !ignored(root, path, options),
    )
    .flatMap((path) =>
      linesMatching(
        root,
        path,
        numericLayerClass,
        (match) => `numeric layer class "${match}"; use a layer token`,
      ),
    );
}

// The class `text-primary` alone, with or without a variant or `!`: `text-primary-foreground` is another token.
const primaryTextClass = /(?<=^|[\s"'`{(:!])text-primary(?![\w-])/g;

/** Rule F20: a text link takes the `link` token, never `primary`, which is a fill (buttons, the logo tile, the bell's count). */
export function primaryTextClasses(
  root: string,
  options: Options = {},
): Finding[] {
  return filesUnder(root)
    .filter(
      (path) =>
        /\.(ts|tsx|css)$/.test(path) &&
        !isGenerated(path) &&
        !ignored(root, path, options),
    )
    .flatMap((path) =>
      linesMatching(
        root,
        path,
        primaryTextClass,
        (match) => `text class "${match}"; a text link uses text-link`,
      ),
    );
}

// A variant of Tailwind's own breakpoints, `sm:` to `2xl:` and their `max-` forms. A size key such as `sm: "h-7"` has a space after
// the colon, so it is no finding.
const defaultBreakpointClass =
  /(?<=^|[\s"'`{(!])(?:max-)?(?:sm|md|lg|xl|2xl):(?=[^\s"'`])/g;

/** Rule F49: no class with Tailwind's own breakpoints. The theme removes them; the code uses the design's `tablet:` and `desktop:`. */
export function defaultBreakpointClasses(
  root: string,
  options: Options = {},
): Finding[] {
  return filesUnder(root)
    .filter(
      (path) =>
        /\.(ts|tsx|css)$/.test(path) &&
        !isGenerated(path) &&
        !ignored(root, path, options),
    )
    .flatMap((path) =>
      linesMatching(
        root,
        path,
        defaultBreakpointClass,
        (match) =>
          `Tailwind breakpoint "${match}"; use tablet: or desktop: (F49)`,
      ),
    );
}

const userFacingAttributes = new Set([
  "title",
  "placeholder",
  "aria-label",
  "alt",
]);
const hasLetter = (text: string) => /\p{L}/u.test(text);

function sourceFile(path: string): ts.SourceFile {
  return ts.createSourceFile(
    path,
    readFileSync(path, "utf8"),
    ts.ScriptTarget.Latest,
    true,
    ts.ScriptKind.TSX,
  );
}

function lineOf(file: ts.SourceFile, node: ts.Node): number {
  return file.getLineAndCharacterOfPosition(node.getStart(file)).line + 1;
}

/**
 * Rule F25: no user-facing text as a literal. JSX text and the `title`, `placeholder`, `aria-label` and `alt` attributes take
 * their text from the message files. A literal without a letter, such as `·` or `/`, is no text.
 */
export function userFacingLiterals(
  root: string,
  options: Options = {},
): Finding[] {
  const findings: Finding[] = [];
  for (const path of filesUnder(root)) {
    if (
      extname(path) !== ".tsx" ||
      isTest(path) ||
      ignored(root, path, options)
    )
      continue;
    const file = sourceFile(path);
    const visit = (node: ts.Node) => {
      if (ts.isJsxText(node) && hasLetter(node.text)) {
        findings.push(
          `${relative(root, path)}:${lineOf(file, node)}: JSX text "${node.text.trim()}"; use a message`,
        );
      }
      if (
        ts.isJsxAttribute(node) &&
        userFacingAttributes.has(node.name.getText(file)) &&
        node.initializer
      ) {
        const value = ts.isJsxExpression(node.initializer)
          ? node.initializer.expression
          : node.initializer;
        if (
          value &&
          (ts.isStringLiteral(value) ||
            ts.isNoSubstitutionTemplateLiteral(value)) &&
          hasLetter(value.text)
        ) {
          findings.push(
            `${relative(root, path)}:${lineOf(file, node)}: ${node.name.getText(file)}="${value.text}"; use a message`,
          );
        }
      }
      ts.forEachChild(node, visit);
    };
    visit(file);
  }
  return findings;
}

/** Rule F35: no `__tests__` folder. */
export function testFolders(root: string): Finding[] {
  return foldersUnder(root)
    .filter((folder) => basename(folder) === "__tests__")
    .map(
      (folder) =>
        `${relative(root, folder)}: a __tests__ folder; put each test beside its file`,
    );
}

/**
 * Rule F35: every `x.test.ts(x)` sits beside a file of the same base name (`x.ts`, `x.tsx`, `x.mjs`). An
 * `architecture.test.ts` tests its whole folder, so it has no such file.
 */
export function testsBesideTheirFile(root: string): Finding[] {
  return filesUnder(root)
    .filter((path) => isTest(path) && basename(path) !== "architecture.test.ts")
    .filter((path) => {
      const base = basename(path).replace(/\.test\.(ts|tsx|mts|mjs)$/, "");
      return !readdirSync(dirname(path)).some(
        (name) =>
          name !== basename(path) && name.replace(/\.[^.]+$/, "") === base,
      );
    })
    .map(
      (path) =>
        `${relative(root, path)}: no file of the same base name beside the test`,
    );
}

function importedModules(file: ts.SourceFile): ts.StringLiteral[] {
  const modules: ts.StringLiteral[] = [];
  const visit = (node: ts.Node) => {
    if (
      (ts.isImportDeclaration(node) || ts.isExportDeclaration(node)) &&
      node.moduleSpecifier
    ) {
      if (ts.isStringLiteral(node.moduleSpecifier))
        modules.push(node.moduleSpecifier);
    }
    if (
      ts.isCallExpression(node) &&
      node.expression.kind === ts.SyntaxKind.ImportKeyword
    ) {
      const [argument] = node.arguments;
      if (argument && ts.isStringLiteral(argument)) modules.push(argument);
    }
    ts.forEachChild(node, visit);
  };
  visit(file);
  return modules;
}

/**
 * Rule F29: a feature never imports from another feature. `root` is an app's `src` folder; `@/` is that folder. Shared
 * code goes to `packages/ui`.
 */
export function crossFeatureImports(root: string): Finding[] {
  const featuresRoot = join(root, "features");
  const featureOf = (path: string) => {
    const inside = relative(featuresRoot, path);
    return inside.startsWith("..") ? undefined : inside.split(sep)[0];
  };
  const findings: Finding[] = [];
  for (const path of filesUnder(featuresRoot)) {
    if (!isCode(path)) continue;
    const feature = featureOf(path);
    const file = sourceFile(path);
    for (const module of importedModules(file)) {
      const target = module.text.startsWith("@/")
        ? join(root, module.text.slice(2))
        : module.text.startsWith(".")
          ? join(dirname(path), module.text)
          : undefined;
      const other = target && featureOf(target);
      if (other && other !== feature) {
        findings.push(
          `${relative(root, path)}:${lineOf(file, module)}: feature ${feature} imports feature ${other}`,
        );
      }
    }
  }
  return findings;
}

/** Rule F32: a file that says it is generated ends in `.gen.ts` or `.gen.css` (D1). */
export function generatedFileNames(root: string): Finding[] {
  return filesUnder(root)
    .filter((path) => /\.(ts|tsx|css|mjs|js)$/.test(path) && !isGenerated(path))
    .filter((path) => {
      const head = readFileSync(path, "utf8")
        .split("\n")
        .slice(0, 6)
        .join("\n");
      return (
        /Generated (by|from) .*|Do not edit manually/.test(head) &&
        /Do not edit/.test(head)
      );
    })
    .map(
      (path) =>
        `${relative(root, path)}: a generated file whose name does not end in .gen.ts or .gen.css`,
    );
}

type Messages = { [key: string]: string | Messages };

/** The keys of a message file, joined by dots: `{ "members": { "invite": "…" } }` gives `members.invite`. */
export function messageKeys(messages: Messages, prefix = ""): string[] {
  return Object.entries(messages).flatMap(([key, value]) =>
    typeof value === "string"
      ? [`${prefix}${key}`]
      : messageKeys(value, `${prefix}${key}.`),
  );
}

function readMessages(path: string): Messages {
  return JSON.parse(readFileSync(path, "utf8")) as Messages;
}

/** Rule F15: the message files of one place (`en.json`, `tr.json`, `ar.json`) have the same keys. */
export function messageKeySets(
  messagesFolder: string,
  languages: readonly string[],
): Finding[] {
  const keysOf = (language: string) =>
    new Set(
      messageKeys(readMessages(join(messagesFolder, `${language}.json`))),
    );
  const all = new Set(languages.flatMap((language) => [...keysOf(language)]));
  return languages.flatMap((language) => {
    const keys = keysOf(language);
    return [...all]
      .filter((key) => !keys.has(key))
      .map((key) => `${language}.json: no key ${key}`);
  });
}

/** The values of a const object that Orval writes for an enum: `export const Language = { en: 'en', ... } as const;`. */
export function enumValues(generatedFile: string, enumName: string): string[] {
  const text = readFileSync(generatedFile, "utf8");
  const block = new RegExp(
    `export const ${enumName} = \\{([^}]*)\\} as const;`,
  ).exec(text);
  if (!block?.[1])
    throw new Error(`${enumName} is not a const object in ${generatedFile}`);
  return [...block[1].matchAll(/:\s*'([^']*)'/g)].map(
    (match) => match[1] ?? "",
  );
}

/** Rule F16: every error code of the contract has a message `errors.<code>` in each shared message file. */
export function errorCodeMessages(
  messagesFolder: string,
  languages: readonly string[],
  errorCodes: readonly string[],
): Finding[] {
  return languages.flatMap((language) => {
    const keys = new Set(
      messageKeys(readMessages(join(messagesFolder, `${language}.json`))),
    );
    return errorCodes
      .filter((code) => !keys.has(`errors.${code}`))
      .map((code) => `${language}.json: no key errors.${code}`);
  });
}

const dateFormatting =
  /\.toLocale(?:Date|Time)?String\(|\bIntl\.(?:DateTimeFormat|RelativeTimeFormat)\b/g;

/** Rule F18: only `format-date-time.ts` formats a date or a time. */
export function dateFormattingOutsideFormatter(
  root: string,
  options: Options = {},
): Finding[] {
  return filesUnder(root)
    .filter(
      (path) =>
        isCode(path) &&
        !isTest(path) &&
        !isGenerated(path) &&
        basename(path) !== "format-date-time.ts" &&
        !ignored(root, path, options),
    )
    .flatMap((path) =>
      linesMatching(
        root,
        path,
        dateFormatting,
        (match) => `"${match}" formats a date; call format-date-time.ts`,
      ),
    );
}

const moneyFormatting = /style:\s*["']currency["']/g;

/** Rule F18: only `format-money.ts` formats an amount of money. */
export function moneyFormattingOutsideFormatter(
  root: string,
  options: Options = {},
): Finding[] {
  return filesUnder(root)
    .filter(
      (path) =>
        isCode(path) &&
        !isTest(path) &&
        !isGenerated(path) &&
        basename(path) !== "format-money.ts" &&
        !ignored(root, path, options),
    )
    .flatMap((path) =>
      linesMatching(
        root,
        path,
        moneyFormatting,
        (match) => `"${match}" formats money; call format-money.ts`,
      ),
    );
}

/**
 * Rule F3: no value of a contract enum as a string literal. A screen reads `Object.values(Language)` or
 * `Language.En`. A literal that only starts with a value, such as the message key `errors.tenant.not_found`, is allowed, and so
 * is a literal type, such as the element name of `ComponentProps<"tr">`.
 */
export function enumLiterals(
  root: string,
  values: ReadonlySet<string>,
  options: Options = {},
): Finding[] {
  const findings: Finding[] = [];
  for (const path of filesUnder(root)) {
    if (
      !isCode(path) ||
      isTest(path) ||
      isGenerated(path) ||
      ignored(root, path, options)
    )
      continue;
    const file = sourceFile(path);
    const modules = new Set(importedModules(file));
    const visit = (node: ts.Node) => {
      if (
        (ts.isStringLiteral(node) ||
          ts.isNoSubstitutionTemplateLiteral(node)) &&
        !modules.has(node as ts.StringLiteral) &&
        !ts.isLiteralTypeNode(node.parent) &&
        values.has(node.text)
      ) {
        findings.push(
          `${relative(root, path)}:${lineOf(file, node)}: enum value "${node.text}" as a literal`,
        );
      }
      ts.forEachChild(node, visit);
    };
    visit(file);
  }
  return findings;
}

/**
 * The enums whose values no screen writes by hand (F3): every const object of the generated client but the sort orders
 * (`...Sort`), the kinds (`...Kind`) and the reserved slugs (`ReservedSlug`). Their values are common words of code and HTML
 * (`email`, `name`, `user`, `platform`, `status`), so a check would refuse `type="email"` or `role="status"`. A screen still writes
 * them through the const object: `ListMembersSort.Email`.
 */
export function contractEnumNames(generatedSchemasFile: string): string[] {
  const text = readFileSync(generatedSchemasFile, "utf8");
  return [...text.matchAll(/^export const (\w+) = \{/gm)]
    .map((match) => match[1] ?? "")
    .filter(
      (name) =>
        !name.endsWith("Sort") &&
        !name.endsWith("Kind") &&
        name !== "ReservedSlug",
    );
}

/** Every value of the contract enums, read from the generated client. */
export function contractEnumValues(generatedSchemasFile: string): Set<string> {
  return new Set(
    contractEnumNames(generatedSchemasFile).flatMap((name) =>
      enumValues(generatedSchemasFile, name),
    ),
  );
}

const comparisons = new Set([
  ts.SyntaxKind.EqualsEqualsEqualsToken,
  ts.SyntaxKind.ExclamationEqualsEqualsToken,
  ts.SyntaxKind.EqualsEqualsToken,
  ts.SyntaxKind.ExclamationEqualsToken,
]);

const roleNameFunctions = new Set(["builtInRoleOf", "roleSelect"]);

/** A role's name: `role.name`, `member.role?.name`, a `BuiltInRole` member, or the answer of `builtInRoleOf(...)` or `roleSelect(...)`. */
function isRoleName(node: ts.Expression, file: ts.SourceFile): boolean {
  const inner = ts.skipPartiallyEmittedExpressions(
    ts.isParenthesizedExpression(node) ? node.expression : node,
  );
  if (ts.isPropertyAccessExpression(inner)) {
    if (inner.name.text === "name")
      return /role/i.test(inner.expression.getText(file));
    return inner.expression.getText(file) === "BuiltInRole";
  }
  return (
    ts.isCallExpression(inner) &&
    roleNameFunctions.has(inner.expression.getText(file))
  );
}

/**
 * Rule F3: a piece of the contract that `packages/api-client` writes has no second copy in an app. A declaration of one of the names
 * (a variable, a function or a type) is a finding: the app imports it from the client. Rule F29 uses it for the parts both apps share:
 * `from` names their package and `rule` the rule.
 */
export function declarationsOf(
  root: string,
  names: readonly string[],
  {
    from = "@repo/api-client",
    rule = "F3",
    ...options
  }: Options & { from?: string; rule?: string } = {},
): Finding[] {
  const findings: Finding[] = [];
  for (const path of filesUnder(root)) {
    if (
      !isCode(path) ||
      isTest(path) ||
      isGenerated(path) ||
      ignored(root, path, options)
    )
      continue;
    const file = sourceFile(path);
    const visit = (node: ts.Node) => {
      if (
        (ts.isVariableDeclaration(node) ||
          ts.isFunctionDeclaration(node) ||
          ts.isTypeAliasDeclaration(node)) &&
        node.name &&
        ts.isIdentifier(node.name) &&
        names.includes(node.name.text)
      )
        findings.push(
          `${relative(root, path)}:${lineOf(file, node)}: declares ${node.name.text}; import it from ${from} (${rule})`,
        );
      ts.forEachChild(node, visit);
    };
    visit(file);
  }
  return findings;
}

/**
 * Rule F51: a role's name decides nothing; the permissions do. A comparison or a `switch` on a role's name is a finding, and so is
 * an import of `builtInRoleOf`. The files that give a role its text and its list order are ignored by the caller.
 */
export function roleNameDecisions(
  root: string,
  options: Options = {},
): Finding[] {
  const findings: Finding[] = [];
  for (const path of filesUnder(root)) {
    if (
      !isCode(path) ||
      isTest(path) ||
      isGenerated(path) ||
      ignored(root, path, options)
    )
      continue;
    const file = sourceFile(path);
    const finding = (node: ts.Node, what: string) =>
      findings.push(`${relative(root, path)}:${lineOf(file, node)}: ${what}`);
    const visit = (node: ts.Node) => {
      if (
        (ts.isBinaryExpression(node) &&
          comparisons.has(node.operatorToken.kind) &&
          (isRoleName(node.left, file) || isRoleName(node.right, file))) ||
        (ts.isSwitchStatement(node) && isRoleName(node.expression, file))
      )
        finding(
          node,
          "compares a role's name; decide by its permissions (F51)",
        );
      if (
        ts.isImportSpecifier(node) &&
        (node.propertyName ?? node.name).text === "builtInRoleOf"
      )
        finding(
          node,
          "imports builtInRoleOf; a role's name is only its text (F51)",
        );
      ts.forEachChild(node, visit);
    };
    visit(file);
  }
  return findings;
}

const choiceTypes = new Set(["checkbox", "radio"]);

/**
 * Rule F58: every top-level static segment of an app folder is a reserved slug, because a tenant's slug is the first segment too
 * (F30). A route group `(app)`, a slot `@modal`, a dynamic segment `[tenantSlug]`, a private folder `_parts` and an intercepting
 * route `(.)photo` are no segment of their own; the folders of a group and of a slot are read as top-level ones.
 */
export function unreservedTopLevelRoutes(
  appFolder: string,
  reserved: readonly string[],
): Finding[] {
  const segments = (folder: string): string[] =>
    readdirSync(folder)
      .sort()
      .filter((name) => statSync(join(folder, name)).isDirectory())
      .flatMap((name) => {
        if (/^(\(.*\)|@.*)$/.test(name)) return segments(join(folder, name));
        if (/^[[_(]/.test(name)) return [];
        return [join(folder, name)];
      });
  return segments(appFolder)
    .filter((path) => !reserved.includes(basename(path)))
    .map(
      (path) =>
        `${relative(appFolder, path)}: the top-level route ${basename(path)} is no reserved slug; reserve it in the API first`,
    );
}

/** Rule F52: no native checkbox or radio. A choice is `Checkbox` or `RadioGroup` of `packages/ui`, which follow the tokens. */
export function nativeChoiceControls(
  root: string,
  options: Options = {},
): Finding[] {
  const findings: Finding[] = [];
  for (const path of filesUnder(root)) {
    if (!path.endsWith(".tsx") || isTest(path) || ignored(root, path, options))
      continue;
    const file = sourceFile(path);
    const visit = (node: ts.Node) => {
      if (
        ts.isJsxAttribute(node) &&
        node.name.getText(file) === "type" &&
        node.initializer
      ) {
        const value = ts.isJsxExpression(node.initializer)
          ? node.initializer.expression
          : node.initializer;
        if (
          value &&
          ts.isStringLiteralLike(value) &&
          choiceTypes.has(value.text)
        )
          findings.push(
            `${relative(root, path)}:${lineOf(file, node)}: a native type="${value.text}"; use Checkbox or RadioGroup of @repo/ui (F52)`,
          );
      }
      ts.forEachChild(node, visit);
    };
    visit(file);
  }
  return findings;
}

const isCallOf = (node: ts.Node, name: string): node is ts.CallExpression =>
  ts.isCallExpression(node) &&
  ts.isIdentifier(node.expression) &&
  node.expression.text === name;

const mutates = (file: ts.SourceFile): boolean => {
  let found = false;
  const visit = (node: ts.Node) => {
    if (isCallOf(node, "useMutation")) found = true;
    else ts.forEachChild(node, visit);
  };
  visit(file);
  return found;
};

/** The file of a local import: relative to the importing file, or under `alias` for `@/`. A package's import is null. */
function localModule(
  from: string,
  specifier: string,
  alias: string | undefined,
): string | null {
  const base = specifier.startsWith(".")
    ? join(dirname(from), specifier)
    : alias && specifier.startsWith("@/")
      ? join(alias, specifier.slice(2))
      : null;
  if (base === null) return null;
  const candidates = [".tsx", ".ts", "/index.tsx", "/index.ts"].map(
    (end) => base + end,
  );
  return candidates.find((path) => existsSync(path)) ?? null;
}

/**
 * Rule F63: a navigation after a change goes through `useFreshRouter`, so it carries a fresh session token and keeps the toast. A
 * push or a replace through a bare `useRouter()` is a finding, at the router's line, in a file that calls `useMutation`, and at
 * the element's line where it runs in a callback given to a component of a local file that calls `useMutation`: a child dialog
 * that calls it after its change. The callback is the attribute's function, or a `const` function of the file that the attribute
 * names. `alias` is the folder that `@/` points to. A refresh is no navigation, and a package's component is not followed.
 */
export function navigationsAfterAChange(
  root: string,
  options: Options & { alias?: string } = {},
): Finding[] {
  const findings: Finding[] = [];
  for (const path of filesUnder(root)) {
    if (!isCode(path) || isTest(path) || ignored(root, path, options)) continue;
    const file = sourceFile(path);
    const routers = new Map<string, ts.Node>();
    const navigations: ts.CallExpression[] = [];
    const imports = new Map<string, string>();
    const visit = (node: ts.Node) => {
      if (
        ts.isImportDeclaration(node) &&
        ts.isStringLiteral(node.moduleSpecifier)
      )
        for (const element of node.importClause?.namedBindings &&
        ts.isNamedImports(node.importClause.namedBindings)
          ? node.importClause.namedBindings.elements
          : [])
          imports.set(element.name.text, node.moduleSpecifier.text);
      if (
        ts.isVariableDeclaration(node) &&
        ts.isIdentifier(node.name) &&
        node.initializer &&
        isCallOf(node.initializer, "useRouter")
      )
        routers.set(node.name.text, node);
      if (
        ts.isCallExpression(node) &&
        ts.isPropertyAccessExpression(node.expression) &&
        ts.isIdentifier(node.expression.expression) &&
        ["push", "replace"].includes(node.expression.name.text)
      )
        navigations.push(node);
      ts.forEachChild(node, visit);
    };
    visit(file);
    const bare = navigations.filter((call) =>
      routers.has(
        (
          (call.expression as ts.PropertyAccessExpression)
            .expression as ts.Identifier
        ).text,
      ),
    );
    if (bare.length === 0) continue;
    const routerOf = (call: ts.CallExpression) =>
      (
        (call.expression as ts.PropertyAccessExpression)
          .expression as ts.Identifier
      ).text;

    if (mutates(file)) {
      const names = new Set(bare.map(routerOf));
      for (const [name, node] of routers)
        if (names.has(name))
          findings.push(
            `${relative(root, path)}:${lineOf(file, node)}: ${name} navigates in a file with a mutation; wrap it, useFreshRouter(useRouter()) (F63)`,
          );
      continue;
    }

    // The callbacks given to components: each attribute whose value is a function, or names a const function of the file.
    const constFunctions = new Map<string, ts.Node>();
    const attributes: { attribute: ts.JsxAttribute; callback: ts.Node }[] = [];
    const isFunction = (node: ts.Node) =>
      ts.isArrowFunction(node) || ts.isFunctionExpression(node);
    const collect = (node: ts.Node) => {
      if (
        ts.isVariableDeclaration(node) &&
        ts.isIdentifier(node.name) &&
        node.initializer &&
        isFunction(node.initializer)
      )
        constFunctions.set(node.name.text, node.initializer);
      ts.forEachChild(node, collect);
    };
    collect(file);
    const collectAttributes = (node: ts.Node) => {
      if (
        ts.isJsxAttribute(node) &&
        node.initializer &&
        ts.isJsxExpression(node.initializer) &&
        node.initializer.expression
      ) {
        const value = node.initializer.expression;
        const callback = isFunction(value)
          ? value
          : ts.isIdentifier(value)
            ? constFunctions.get(value.text)
            : undefined;
        if (callback) attributes.push({ attribute: node, callback });
      }
      ts.forEachChild(node, collectAttributes);
    };
    collectAttributes(file);

    const within = (inner: ts.Node, outer: ts.Node) =>
      inner.pos >= outer.pos && inner.end <= outer.end;
    const mutating = new Map<string, boolean>();
    for (const { attribute, callback } of attributes) {
      const element = attribute.parent.parent;
      if (
        !ts.isJsxOpeningElement(element) &&
        !ts.isJsxSelfClosingElement(element)
      )
        continue;
      const tag = element.tagName.getText(file);
      const specifier = imports.get(tag);
      const child = specifier && localModule(path, specifier, options.alias);
      if (!child) continue;
      if (!mutating.has(child)) mutating.set(child, mutates(sourceFile(child)));
      if (!mutating.get(child)) continue;
      const call = bare.find((navigation) => within(navigation, callback));
      if (call)
        findings.push(
          `${relative(root, path)}:${lineOf(file, element)}: ${routerOf(call)} navigates in a callback of ${tag}, whose file has a mutation; wrap it, useFreshRouter(useRouter()) (F63)`,
        );
    }
  }
  return findings;
}

/**
 * Rule F52: a `Dialog` that disables its action names the reason it shows, `actionReasonId`, so the disabled action has a
 * description. A literal `actionDisabled={false}` disables nothing.
 */
export function dialogActionReasons(
  root: string,
  options: Options = {},
): Finding[] {
  const findings: Finding[] = [];
  for (const path of filesUnder(root)) {
    if (!path.endsWith(".tsx") || isTest(path) || ignored(root, path, options))
      continue;
    const file = sourceFile(path);
    const visit = (node: ts.Node) => {
      if (
        (ts.isJsxOpeningElement(node) || ts.isJsxSelfClosingElement(node)) &&
        node.tagName.getText(file) === "Dialog"
      ) {
        const attribute = (name: string) =>
          node.attributes.properties.find(
            (property): property is ts.JsxAttribute =>
              ts.isJsxAttribute(property) &&
              property.name.getText(file) === name,
          );
        const disabled = attribute("actionDisabled");
        const value =
          disabled?.initializer && ts.isJsxExpression(disabled.initializer)
            ? disabled.initializer.expression
            : undefined;
        const disables =
          disabled !== undefined && value?.kind !== ts.SyntaxKind.FalseKeyword;
        if (disables && !attribute("actionReasonId"))
          findings.push(
            `${relative(root, path)}:${lineOf(file, node)}: Dialog disables its action without actionReasonId; point it at the reason the dialog shows (F52)`,
          );
      }
      ts.forEachChild(node, visit);
    };
    visit(file);
  }
  return findings;
}

// A rule row of docs/frontend/ARCHITECTURE.md starts with its id in the first cell: `| F53 |`.
const ruleRowId = /^\|\s*(F\d+[a-z]?)\s*\|/;

/**
 * Each frontend rule has one id ("Use the id when you refer to a rule"). Two rows with one id make every citation of it ambiguous.
 * The finding names each row of a duplicated id, `path:line: what`. The API's `RuleIdTests` guards the ids that comments cite.
 */
export function duplicateRuleIds(document: string): Finding[] {
  const lines = new Map<string, number[]>();
  readFileSync(document, "utf8")
    .split("\n")
    .forEach((line, index) => {
      const id = ruleRowId.exec(line)?.[1];
      if (id) lines.set(id, [...(lines.get(id) ?? []), index + 1]);
    });
  return [...lines].flatMap(([id, numbers]) =>
    numbers.length < 2
      ? []
      : numbers.map(
          (number) =>
            `${basename(document)}:${number}: rule id ${id} is on lines ${numbers.join(", ")}; give each rule its own id`,
        ),
  );
}

/**
 * The paths, relative to the repository root, where the repository's Biome configuration refuses the probe's import: by default the
 * error tracker's SDK (F55), or another `source`, such as the OpenTelemetry SDK (F67). Biome checks no text that comes on standard input, so the rule writes one probe file at each path into a temporary folder,
 * beside a copy of `biome.json`, and lints that folder.
 */
export function sdkImportRefusals(
  repositoryRoot: string,
  paths: string[],
  source = 'import { captureException } from "@sentry/nextjs";\n\nexport const report = captureException;\n',
): string[] {
  const folder = mkdtempSync(join(tmpdir(), "sdk-imports-"));
  try {
    const configuration = JSON.parse(
      readFileSync(join(repositoryRoot, "biome.json"), "utf8"),
    );
    writeFileSync(
      join(folder, "biome.json"),
      JSON.stringify({ ...configuration, vcs: { enabled: false } }),
    );
    for (const path of paths) {
      mkdirSync(join(folder, dirname(path)), { recursive: true });
      writeFileSync(join(folder, path), source);
    }
    let output: string;
    try {
      output = execFileSync(
        join(repositoryRoot, "node_modules/.bin/biome"),
        ["lint", "--reporter=json", "."],
        { cwd: folder, encoding: "utf8", stdio: ["ignore", "pipe", "ignore"] },
      );
    } catch (error) {
      // Biome exits with 1 when it finds a diagnostic; its report is still on standard output.
      output = (error as { stdout: string }).stdout;
    }
    const report = JSON.parse(output) as {
      diagnostics: { category: string; location: { path: unknown } }[];
    };
    return report.diagnostics
      .filter(
        (diagnostic) =>
          diagnostic.category === "lint/style/noRestrictedImports",
      )
      .map((diagnostic) => {
        const path = diagnostic.location.path;
        return typeof path === "string"
          ? path
          : (path as { file: string }).file;
      })
      .sort();
  } finally {
    rmSync(folder, { recursive: true, force: true });
  }
}

/**
 * The files that differ between two folders that must hold the same code, such as each app's `src/error-tracking/` (F55): a file
 * of one folder that the other lacks, or whose text differs. The finding names the file by its path in the folder.
 */
export function differingFiles(first: string, second: string): Finding[] {
  const names = (root: string) =>
    filesUnder(root).map((file) => relative(root, file));
  const all = [...new Set([...names(first), ...names(second)])].sort();
  return all.flatMap((name) => {
    const [a, b] = [join(first, name), join(second, name)];
    if (!existsSync(a) || !existsSync(b))
      return [`${name}: in one folder only; keep both copies the same`];
    return readFileSync(a, "utf8") === readFileSync(b, "utf8")
      ? []
      : [`${name}: the two copies differ; keep them the same`];
  });
}
