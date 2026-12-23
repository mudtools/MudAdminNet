import { readFileSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

import ts from 'typescript';

const frontendRoot = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const manifestFile = resolve(
  frontendRoot,
  'packages/workflow/src/core/business-form-manifest.ts',
);
const examplesFile = resolve(
  frontendRoot,
  'packages/workflow/src/core/business-descriptor-examples.ts',
);

/** 读取 manifest 中每个 route 声明的真实页面字段。 */
export function collectManifestFields(source) {
  const sf = ts.createSourceFile('manifest.ts', source, ts.ScriptTarget.Latest);
  const rows = [];
  const visit = (node) => {
    if (
      ts.isVariableDeclaration(node) &&
      node.name.getText(sf) === 'BUSINESS_FORM_MANIFEST'
    ) {
      const init = node.initializer;
      if (!ts.isArrayLiteralExpression(init)) return;
      for (const entry of init.elements) {
        if (!ts.isObjectLiteralExpression(entry)) continue;
        const record = {};
        for (const prop of entry.properties) {
          if (!ts.isPropertyAssignment(prop)) continue;
          const key = prop.name.getText(sf);
          if (key === 'route' && ts.isStringLiteral(prop.initializer)) {
            record.route = prop.initializer.text;
          }
          if (
            key === 'fields' &&
            ts.isArrayLiteralExpression(prop.initializer)
          ) {
            record.fields = prop.initializer.elements
              .filter(ts.isObjectLiteralExpression)
              .map((item) => {
                const row = {};
                for (const field of item.properties) {
                  if (!ts.isPropertyAssignment(field)) continue;
                  if (ts.isStringLiteral(field.initializer)) {
                    row[field.name.getText(sf)] = field.initializer.text;
                  }
                }
                return row;
              });
          }
        }
        if (record.route) rows.push(record);
      }
    }
    ts.forEachChild(node, visit);
  };
  visit(sf);
  return rows;
}

/**
 * 读取示例描述符（填充示例）中的字段、控件类型与值类型，作为设计器侧声明样本。
 * 差异判定口径与 core 的 diffBusinessDescriptor 保持一致：
 * 本门禁做源码字面量的快速校验，管理端运行期对账走 core 纯函数。
 */
export function collectExampleFields(source) {
  const sf = ts.createSourceFile('examples.ts', source, ts.ScriptTarget.Latest);
  const names = [];
  let callFields = [];
  const visit = (node) => {
    if (
      ts.isVariableDeclaration(node) &&
      node.name.getText(sf) === 'BUSINESS_DESCRIPTOR_EXAMPLE_FIELDS' &&
      ts.isArrayLiteralExpression(node.initializer)
    ) {
      for (const item of node.initializer.elements) {
        if (ts.isStringLiteral(item)) names.push(item.text);
      }
    }
    if (
      ts.isCallExpression(node) &&
      node.expression.getText(sf) === 'deriveFieldDescriptor'
    ) {
      const arg = node.arguments[0];
      if (arg && ts.isObjectLiteralExpression(arg)) {
        const row = {};
        for (const prop of arg.properties) {
          if (
            ts.isPropertyAssignment(prop) &&
            ts.isStringLiteral(prop.initializer)
          ) {
            row[prop.name.getText(sf)] = prop.initializer.text;
          }
        }
        if (row.field) callFields.push(row);
      }
    }
    ts.forEachChild(node, visit);
  };
  visit(sf);
  // 字面量顺序清单与调用参数互为补充，避免漏读。
  const byField = new Map(callFields.map((row) => [row.field, row]));
  for (const name of names) {
    if (!byField.has(name)) byField.set(name, { controlType: '', field: name });
  }
  return [...byField.values()];
}

function formatRow(row) {
  return `${row.controlType} ${row.field}${row.valueType ? ` (${row.valueType})` : ''}`;
}

/** 输出对账报告；有漂移返回 1，一致返回 0。 */
export function run({
  manifestFile: manifestPath = manifestFile,
  examplesFile: examplesPath = examplesFile,
  log = console.log,
} = {}) {
  const manifestRows = collectManifestFields(
    readFileSync(manifestPath, 'utf8'),
  );
  const exampleRows = collectExampleFields(readFileSync(examplesPath, 'utf8'));
  const targets = manifestRows.filter((row) => (row.fields ?? []).length > 0);
  let drifted = 0;
  for (const target of targets) {
    const page = new Map(target.fields.map((row) => [row.field, row]));
    const sample = new Map(exampleRows.map((row) => [row.field, row]));
    const fields = new Set([...page.keys(), ...sample.keys()]);
    const drifts = [];
    for (const field of [...fields].sort()) {
      const declared = page.get(field);
      const described = sample.get(field);
      if (declared && !described) {
        drifts.push(`页面有、示例描述符无：${formatRow(declared)}`);
      } else if (described && !declared) {
        drifts.push(`示例描述符有、页面无：${formatRow(described)}`);
      } else if (
        declared &&
        described &&
        (declared.controlType !== described.type ||
          (declared.valueType !== undefined &&
            described.valueType !== undefined &&
            declared.valueType !== described.valueType))
      ) {
        drifts.push(
          `控件或值类型不一致：${field} 页面=${declared.controlType}${declared.valueType ? `/${declared.valueType}` : ''} 描述符=${described.type}${described.valueType ? `/${described.valueType}` : ''}`,
        );
      }
    }
    log(`\n[target] ${target.route}`);
    if (drifts.length === 0) {
      log(`  一致（${page.size} 个字段）`);
      continue;
    }
    drifted += drifts.length;
    for (const line of drifts) log(`  漂移：${line}`);
  }
  log(
    drifted === 0
      ? '\n业务表单清单与示例描述符一致。'
      : `\n发现 ${drifted} 处漂移，请同步清单字段与描述符声明。`,
  );
  return drifted === 0 ? 0 : 1;
}

if (
  process.argv[1] &&
  import.meta.url === pathToFileURL(process.argv[1]).href
) {
  process.exitCode = run();
}
