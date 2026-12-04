import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { dirname, extname, relative, resolve, sep } from 'node:path';
import { fileURLToPath } from 'node:url';

import ts from 'typescript';

const httpMethods = new Map([
  ['del', 'DELETE'],
  ['delete', 'DELETE'],
  ['get', 'GET'],
  ['patch', 'PATCH'],
  ['post', 'POST'],
  ['put', 'PUT'],
]);

function methodName(expression) {
  if (ts.isPropertyAccessExpression(expression)) {
    const receiver = expression.expression;
    if (
      ts.isIdentifier(receiver) &&
      ['alovaInstance', 'client'].includes(receiver.text)
    ) {
      return httpMethods.get(expression.name.text.toLowerCase());
    }
    if (
      ts.isPropertyAccessExpression(receiver) &&
      ts.isIdentifier(receiver.expression) &&
      receiver.expression.text === 'runtime' &&
      receiver.name.text === 'http'
    ) {
      return httpMethods.get(expression.name.text.toLowerCase());
    }
  } else if (
    ts.isIdentifier(expression) &&
    expression.text === 'commonExport'
  ) {
    return 'POST';
  }
  return undefined;
}

function walk(directory) {
  if (!existsSync(directory)) return [];
  return readdirSync(directory, { withFileTypes: true }).flatMap((entry) => {
    if (
      ['__tests__', 'dist', 'node_modules'].includes(entry.name) ||
      entry.name.endsWith('.test.ts') ||
      entry.name.endsWith('.spec.ts')
    ) {
      return [];
    }
    const full = resolve(directory, entry.name);
    return entry.isDirectory() ? walk(full) : [full];
  });
}

function normalizePath(raw) {
  const path = raw
    .split('?')[0]
    .split('#')[0]
    .replace(/\/{2,}/g, '/')
    .replace(/\{[^{}]+\}/g, '{}')
    .replace(/\/$/, '');
  return path.startsWith('/') ? path : `/${path}`;
}

function unwrap(expression) {
  let current = expression;
  while (
    current &&
    (ts.isParenthesizedExpression(current) ||
      ts.isAsExpression(current) ||
      ts.isTypeAssertionExpression(current) ||
      ts.isNonNullExpression(current) ||
      ts.isSatisfiesExpression(current))
  ) {
    current = current.expression;
  }
  return current;
}

function propertyName(name) {
  return name && (ts.isIdentifier(name) || ts.isStringLiteral(name))
    ? name.text
    : undefined;
}

function allMemberInitializers(expression) {
  const value = unwrap(expression);
  if (!value || !ts.isObjectLiteralExpression(value)) return [];
  return value.properties.flatMap((property) =>
    ts.isPropertyAssignment(property) ? [property.initializer] : [],
  );
}

function memberInitializer(expression, name) {
  const value = unwrap(expression);
  if (!value) return undefined;
  if (ts.isEnumDeclaration(value)) {
    return value.members.find((member) => propertyName(member.name) === name)
      ?.initializer;
  }
  if (ts.isObjectLiteralExpression(value)) {
    const property = value.properties.find(
      (item) =>
        (ts.isPropertyAssignment(item) || ts.isMethodDeclaration(item)) &&
        propertyName(item.name) === name,
    );
    return property && ts.isPropertyAssignment(property)
      ? property.initializer
      : undefined;
  }
  return undefined;
}

function resolvePaths(expression, scopes, seen = new Set()) {
  const value = unwrap(expression);
  if (!value) return [];
  if (ts.isStringLiteral(value) || ts.isNoSubstitutionTemplateLiteral(value)) {
    return [value.text];
  }
  if (ts.isTemplateExpression(value)) {
    let path = value.head.text;
    for (const span of value.templateSpans) {
      const resolved = resolvePaths(span.expression, scopes, seen);
      path += resolved[0] ?? '{}';
      path += span.literal.text;
    }
    return [path];
  }
  if (ts.isConditionalExpression(value)) {
    return [
      ...new Set([
        ...resolvePaths(value.whenTrue, scopes, seen),
        ...resolvePaths(value.whenFalse, scopes, seen),
      ]),
    ];
  }
  if (
    ts.isBinaryExpression(value) &&
    value.operatorToken.kind === ts.SyntaxKind.PlusToken
  ) {
    const left = resolvePaths(value.left, scopes, seen);
    const right = resolvePaths(value.right, scopes, seen);
    if (left.length > 0 && right.length > 0) {
      return left.flatMap((prefix) => right.map((suffix) => prefix + suffix));
    }
    if (left.length > 0) return left.map((prefix) => `${prefix}{}`);
    if (right.length > 0) return right.map((suffix) => `{}${suffix}`);
    return [];
  }
  if (ts.isIdentifier(value)) {
    const declaration = scopes
      .find((scope) => scope.has(value.text))
      ?.get(value.text);
    if (!declaration || seen.has(declaration)) return [];
    return resolvePaths(declaration, scopes, new Set(seen).add(declaration));
  }
  if (ts.isPropertyAccessExpression(value)) {
    const declaration = scopes
      .find((scope) => scope.has(value.expression.text))
      ?.get(value.expression.text);
    if (!declaration || seen.has(declaration)) return [];
    const initializer = memberInitializer(declaration, value.name.text);
    return initializer
      ? resolvePaths(initializer, scopes, new Set(seen).add(declaration))
      : [];
  }
  if (ts.isElementAccessExpression(value)) {
    const key = unwrap(value.argumentExpression);
    const declaration = scopes
      .find((scope) => scope.has(value.expression.text))
      ?.get(value.expression.text);
    if (!declaration || seen.has(declaration)) return [];
    const nextSeen = new Set(seen).add(declaration);
    if (key && ts.isStringLiteral(key)) {
      const initializer = memberInitializer(declaration, key.text);
      return initializer ? resolvePaths(initializer, scopes, nextSeen) : [];
    }
    return allMemberInitializers(declaration).flatMap((initializer) =>
      resolvePaths(initializer, scopes, nextSeen),
    );
  }
  return [];
}

function declarationScope(statements) {
  const scope = new Map();
  for (const statement of statements) {
    if (ts.isVariableStatement(statement)) {
      for (const declaration of statement.declarationList.declarations) {
        if (ts.isIdentifier(declaration.name) && declaration.initializer) {
          scope.set(declaration.name.text, declaration.initializer);
        }
      }
    }
    if (ts.isEnumDeclaration(statement)) {
      scope.set(statement.name.text, statement);
    }
  }
  return scope;
}

function hasOperation(operations, operationRoutes, method, path) {
  const key = `${method} ${path}`;
  if (operations.has(key)) return true;
  const segments = path.split('/');
  return operationRoutes.some(
    (route) =>
      route.method === method &&
      route.segments.length === segments.length &&
      route.segments.every((segment, index) =>
        segment === '{}'
          ? segments[index] !== '' && segments[index] !== '{}'
          : segment === segments[index],
      ),
  );
}

export function checkApiDrift(sources, baseline) {
  const operations = new Set(
    Object.keys(baseline.operations ?? {}).map((operation) => {
      const split = operation.indexOf(' ');
      return split < 0
        ? operation
        : `${operation.slice(0, split).toUpperCase()} ${normalizePath(operation.slice(split + 1))}`;
    }),
  );
  const operationRoutes = [...operations].map((operation) => {
    const split = operation.indexOf(' ');
    return {
      method: operation.slice(0, split),
      segments: operation.slice(split + 1).split('/'),
    };
  });
  const calls = [];

  for (const { file, text } of sources) {
    const source = ts.createSourceFile(
      file,
      text,
      ts.ScriptTarget.Latest,
      true,
      file.endsWith('.tsx') ? ts.ScriptKind.TSX : ts.ScriptKind.TS,
    );
    const rootScope = declarationScope(source.statements);

    function visit(node, scopes) {
      let childScopes = scopes;
      if (ts.isBlock(node) || ts.isSourceFile(node)) {
        childScopes = [...scopes, declarationScope(node.statements)];
      }
      if (ts.isCallExpression(node) && node.arguments.length > 0) {
        const method = methodName(node.expression);
        if (method) {
          const paths = resolvePaths(node.arguments[0], childScopes);
          const line =
            source.getLineAndCharacterOfPosition(node.getStart(source)).line +
            1;
          for (const rawPath of paths) {
            if (/^https?:/i.test(rawPath)) continue;
            const path = normalizePath(rawPath);
            calls.push({
              file,
              line,
              method,
              path,
              key: `${method} ${path}`,
            });
          }
        }
      }
      ts.forEachChild(node, (child) => visit(child, childScopes));
    }

    visit(source, [rootScope]);
  }

  return {
    calls,
    unknown: calls.filter(
      (call) =>
        !hasOperation(operations, operationRoutes, call.method, call.path),
    ),
  };
}

function main() {
  const root = resolve(dirname(fileURLToPath(import.meta.url)), '..');
  const baselineFile = resolve(
    root,
    '../backend/tests/MudAdmin.ContractTests/Baselines/openapi.baseline.json',
  );
  if (!existsSync(baselineFile)) {
    console.error(`缺少 OpenAPI 基线：${relative(root, baselineFile)}`);
    process.exit(1);
  }
  const baseline = JSON.parse(readFileSync(baselineFile, 'utf8'));
  const apiRoots = [
    resolve(root, 'admin/src/api'),
    resolve(root, 'home/src/api'),
    resolve(root, 'app/src'),
    // 共享包里的端点此前完全脱管：解析器下沉后（P2-1/P3-2）端点字面量都落在 packages 下
    resolve(root, 'packages'),
  ];
  const files = apiRoots
    .flatMap((directory) => walk(directory))
    .filter((file) => ['.js', '.mjs', '.ts', '.tsx'].includes(extname(file)))
    // 共享包的组件/样式/测试不产出请求，只扫源码目录，避免把测试夹具里的假端点算进来
    .filter(
      (file) =>
        !file.includes(`${sep}node_modules${sep}`) &&
        !file.includes(`${sep}__tests__${sep}`) &&
        !file.includes('.test.') &&
        !file.includes('.spec.'),
    );
  const sources = files.map((file) => ({
    file,
    text: readFileSync(file, 'utf8'),
  }));
  const { calls, unknown } = checkApiDrift(sources, baseline);

  if (calls.length < 100) {
    console.error(
      `API 提取结果过少（${calls.length}），拒绝以空扫描通过门禁。`,
    );
    process.exit(1);
  }
  if (unknown.length > 0) {
    console.error(`前端 API 与 OpenAPI 基线漂移（${unknown.length} 处）：`);
    for (const call of unknown.slice(0, 100)) {
      console.error(`  ${relative(root, call.file)}:${call.line} ${call.key}`);
    }
    if (unknown.length > 100) {
      console.error(`  ……另有 ${unknown.length - 100} 处`);
    }
    process.exit(1);
  }
  console.log(
    `API 漂移检查通过：${calls.length} 个静态端点全部存在于 OpenAPI 基线。`,
  );
}

if (
  process.argv[1] &&
  resolve(process.argv[1]) === fileURLToPath(import.meta.url)
) {
  main();
}
