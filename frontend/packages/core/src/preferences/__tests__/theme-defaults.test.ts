import { brandTokens } from '@mud/styles/theme';
import ts from 'typescript';
import { describe, expect, it } from 'vitest';

import { defaultPreferences } from '../config';

const forbiddenThemeOverrides = [
  'colorPrimary',
  'colorSuccess',
  'colorWarning',
  'colorError',
  'borderRadius',
  'uiStyle',
];
const unsafeThemeOverride = '<unsafe-theme>';
const testModuleUrl = import.meta.url;

function resolveFromTestFile(path: string) {
  const url = new URL(path, testModuleUrl);
  const pathname = decodeURIComponent(url.pathname);
  return ts.sys.resolvePath(
    url.hostname
      ? `//${url.hostname}${pathname}`
      : pathname.replace(/^\/(?=[A-Za-z]:\/)/, ''),
  );
}

function findPropertyName(name: ts.PropertyName) {
  if (ts.isIdentifier(name) || ts.isStringLiteralLike(name)) return name.text;
  return undefined;
}

function unwrapExpression(expression: ts.Expression): ts.Expression {
  let current = expression;
  while (
    ts.isParenthesizedExpression(current) ||
    ts.isAsExpression(current) ||
    ts.isSatisfiesExpression(current) ||
    ts.isTypeAssertionExpression(current) ||
    ts.isNonNullExpression(current)
  ) {
    current = current.expression;
  }
  return current;
}

function findPreferenceFactoryNames(file: ts.SourceFile) {
  const names = new Set(['defineOverridesPreferences']);
  for (const statement of file.statements) {
    const importClause = ts.isImportDeclaration(statement)
      ? statement.importClause
      : undefined;
    const namedBindings = importClause?.namedBindings;
    if (
      importClause?.isTypeOnly ||
      !namedBindings ||
      !ts.isNamedImports(namedBindings)
    ) {
      continue;
    }
    for (const specifier of namedBindings.elements) {
      const importedName = specifier.propertyName ?? specifier.name;
      if (
        !specifier.isTypeOnly &&
        importedName.text === 'defineOverridesPreferences'
      ) {
        names.add(specifier.name.text);
      }
    }
  }
  return names;
}

function isPreferenceFactoryCall(
  node: ts.CallExpression,
  factoryNames: ReadonlySet<string>,
) {
  const callee = unwrapExpression(node.expression);
  if (ts.isIdentifier(callee)) return factoryNames.has(callee.text);
  if (ts.isPropertyAccessExpression(callee)) {
    return callee.name.text === 'defineOverridesPreferences';
  }
  if (ts.isElementAccessExpression(callee)) {
    return (
      callee.argumentExpression !== undefined &&
      ts.isStringLiteralLike(callee.argumentExpression) &&
      callee.argumentExpression.text === 'defineOverridesPreferences'
    );
  }
  return false;
}

function findThemeOverrides(source: string) {
  const file = ts.createSourceFile(
    'preferences.ts',
    source,
    ts.ScriptTarget.Latest,
    true,
    ts.ScriptKind.TS,
  );
  const overrides: string[] = [];
  const factoryNames = findPreferenceFactoryNames(file);

  function visit(node: ts.Node) {
    if (
      ts.isCallExpression(node) &&
      isPreferenceFactoryCall(node, factoryNames)
    ) {
      const argument = node.arguments[0];
      const preferences = argument && unwrapExpression(argument);
      if (!preferences || !ts.isObjectLiteralExpression(preferences)) {
        overrides.push(unsafeThemeOverride);
      } else {
        for (const property of preferences.properties) {
          if (
            ts.isSpreadAssignment(property) ||
            ts.isComputedPropertyName(property.name)
          ) {
            overrides.push(unsafeThemeOverride);
            continue;
          }
          if (findPropertyName(property.name) !== 'theme') continue;
          if (!ts.isPropertyAssignment(property)) {
            overrides.push(unsafeThemeOverride);
            continue;
          }

          const theme = unwrapExpression(property.initializer);
          if (!ts.isObjectLiteralExpression(theme)) {
            overrides.push(unsafeThemeOverride);
            continue;
          }
          for (const themeProperty of theme.properties) {
            if (
              ts.isSpreadAssignment(themeProperty) ||
              ts.isComputedPropertyName(themeProperty.name)
            ) {
              overrides.push(unsafeThemeOverride);
              continue;
            }
            const name = findPropertyName(themeProperty.name);
            if (name && forbiddenThemeOverrides.includes(name)) {
              overrides.push(name);
            }
          }
        }
      }
    }
    ts.forEachChild(node, visit);
  }

  visit(file);
  return overrides;
}

/**
 * 主题种子色的唯一真相源是 `defaultPreferences`（取自 `brandTokens`）。
 * 应用侧只允许覆盖产品差异字段，不得重复声明种子色/圆角。
 */
describe('defaultPreferences.theme', () => {
  it('种子色与品牌令牌一致', () => {
    expect(defaultPreferences.theme.colorPrimary).toBe(brandTokens.primary);
    expect(defaultPreferences.theme.colorSuccess).toBe(brandTokens.success);
    expect(defaultPreferences.theme.colorWarning).toBe(brandTokens.warning);
    expect(defaultPreferences.theme.colorError).toBe(brandTokens.danger);
  });

  it('圆角为 6px（与 antd borderRadius 对齐）', () => {
    expect(defaultPreferences.theme.borderRadius).toBe(6);
  });

  it('默认全局界面风格为谷歌（chrome）', () => {
    expect(defaultPreferences.theme.uiStyle).toBe('chrome');
  });
});

describe('应用主题覆盖门禁', () => {
  const preferenceFiles = [
    resolveFromTestFile('../../../../../admin/src/preferences.ts'),
    resolveFromTestFile('../../../../../home/src/preferences.ts'),
  ];

  it.each(preferenceFiles)('%s 不得覆盖统一主题种子色与圆角', (file) => {
    const source = ts.sys.readFile(file);
    expect(source).toBeTypeOf('string');
    const overrides = findThemeOverrides(source ?? '');

    expect(overrides).toEqual([]);
  });

  it.each(forbiddenThemeOverrides)('识别 theme.%s 应用覆盖', (property) => {
    const overrides = findThemeOverrides(`
      export const overridesPreferences = defineOverridesPreferences({
        theme: { ${property}: 'application-value' },
      });
    `);

    expect(overrides).toEqual([property]);
  });

  it('忽略注释、字符串与其他对象中的合法同名变量', () => {
    const overrides = findThemeOverrides(`
      const colorPrimary = 'local-value';
      const unrelated = { theme: { colorPrimary, borderRadius: 8 } };
      const text = "theme: { colorError: 'application-value' }";
      // theme: { colorWarning: 'application-value' }
      export const overridesPreferences = defineOverridesPreferences({
        app: { colorPrimary, borderRadius: 8 },
        theme: { mode: 'light', semiDarkSidebar: false },
      });
    `);

    expect(overrides).toEqual([]);
  });

  it('识别 theme 对象中的字符串键与简写覆盖', () => {
    const overrides = findThemeOverrides(`
      const borderRadius = 8;
      export const overridesPreferences = defineOverridesPreferences({
        theme: { 'colorSuccess': 'application-value', borderRadius },
      });
    `);

    expect(overrides).toEqual(['colorSuccess', 'borderRadius']);
  });

  it.each([
    [
      'theme 变量简写',
      `const theme = { mode: 'light' };
       export const overridesPreferences = defineOverridesPreferences({ theme });`,
    ],
    [
      'theme 变量引用',
      `const theme = { mode: 'light' };
       export const overridesPreferences = defineOverridesPreferences({ theme: theme });`,
    ],
    [
      'theme 内部展开',
      `const customTheme = { colorPrimary: 'application-value' };
       export const overridesPreferences = defineOverridesPreferences({
         theme: { ...customTheme },
       });`,
    ],
    [
      '外层展开',
      `const base = { theme: { colorPrimary: 'application-value' } };
       export const overridesPreferences = defineOverridesPreferences({ ...base });`,
    ],
    [
      '动态偏好参数',
      `const preferences = { theme: { colorPrimary: 'application-value' } };
       export const overridesPreferences = defineOverridesPreferences(preferences);`,
    ],
    [
      '动态属性名',
      `export const overridesPreferences = defineOverridesPreferences({
         ['theme']: { colorPrimary: 'application-value' },
       });`,
    ],
  ])('拒绝无法静态证明安全的 %s 写法', (_, source) => {
    expect(findThemeOverrides(source)).toEqual([unsafeThemeOverride]);
  });

  it('识别括号与类型断言包装后的主题覆盖', () => {
    const overrides = findThemeOverrides(`
      export const overridesPreferences = defineOverridesPreferences(({
        theme: { colorError: 'application-value' },
      }) as OverridesPreferences);
    `);

    expect(overrides).toEqual(['colorError']);
  });

  it.each([
    [
      '导入重命名',
      `import { defineOverridesPreferences as definePreferences } from '@mud/core/preferences';
       export const overridesPreferences = definePreferences({
         theme: { colorPrimary: 'application-value' },
       });`,
      'colorPrimary',
    ],
    [
      '括号调用',
      `export const overridesPreferences = (defineOverridesPreferences)({
         theme: { colorWarning: 'application-value' },
       });`,
      'colorWarning',
    ],
    [
      '命名空间属性调用',
      `import * as preferences from '@mud/core/preferences';
       export const overridesPreferences = preferences.defineOverridesPreferences({
         theme: { borderRadius: 8 },
       });`,
      'borderRadius',
    ],
    [
      '命名空间字符串属性调用',
      `import * as preferences from '@mud/core/preferences';
       export const overridesPreferences = preferences['defineOverridesPreferences']({
         theme: { colorError: 'application-value' },
       });`,
      'colorError',
    ],
  ])('识别%s后的主题覆盖', (_, source, property) => {
    expect(findThemeOverrides(source)).toEqual([property]);
  });

  it('允许主题之外的合法展开', () => {
    const overrides = findThemeOverrides(`
      const app = { defaultHomePath: '/' };
      export const overridesPreferences = defineOverridesPreferences({
        app: { ...app },
        theme: { mode: 'light', semiDarkSidebar: false },
      });
    `);

    expect(overrides).toEqual([]);
  });
});
