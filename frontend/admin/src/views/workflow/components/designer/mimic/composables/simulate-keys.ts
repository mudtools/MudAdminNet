import type { FlowStep } from '@mud/workflow/core';

import {
  decodeConditionAst,
  SYSTEM_VARIABLES,
  walkConditionAst,
} from '@mud/workflow/core';

const PSEUDO_KEYWORDS = new Set([
  'and',
  'default',
  'eq',
  'false',
  'ge',
  'gt',
  'le',
  'lt',
  'ne',
  'not',
  'null',
  'or',
  'snel',
  'spel',
  'true',
]);

function collectExpressionKeys(expression: string, target: Set<string>) {
  const withoutStrings = expression.replace(
    /'(?:\\.|[^'\\])*'|"(?:\\.|[^"\\])*"/g,
    ' ',
  );
  for (const match of withoutStrings.matchAll(
    /[A-Za-z_]\w*(?:\.[A-Za-z_]\w*)*/g,
  )) {
    const word = match[0];
    const rest = withoutStrings.slice(match.index + word.length);
    if (!PSEUDO_KEYWORDS.has(word.toLowerCase()) && !/^\s*\(/.test(rest)) {
      target.add(word);
    }
  }
}

function collectKeys(steps: FlowStep[], target: Set<string>) {
  const scan = (condition?: string) => {
    if (!condition) return;
    const decoded = decodeConditionAst(condition);
    if (decoded.ast) {
      walkConditionAst(decoded.ast, (comparison) => {
        target.add(comparison.field);
      });
      return;
    }
    const comparison = condition.match(/^(?:eq|ne|gt|ge|lt|le)@@([^|]+)\|/);
    const field = comparison?.[1];
    if (field) {
      target.add(field.trim());
      return;
    }
    if (condition.startsWith('default@@')) {
      target.add(condition.slice('default@@'.length).trim());
      return;
    }
    collectExpressionKeys(condition.replace(/^(?:spel|snel)@@/, ''), target);
  };
  for (const step of steps) {
    if (step.kind === 'branch') {
      for (const branch of step.branches) {
        scan(branch.condition);
        for (const assignment of branch.assignments ?? []) {
          collectExpressionKeys(assignment.expression, target);
        }
        collectKeys(branch.steps, target);
      }
    }
  }
}

/** 按流程定义收集模拟变量键：流程内引用在前，系统变量补在后 */
export function collectSimulationKeys(steps: FlowStep[]): string[] {
  const keys = new Set<string>();
  collectKeys(steps, keys);
  return [
    ...keys,
    ...SYSTEM_VARIABLES.filter((item) => !keys.has(item.value)).map(
      (item) => item.value,
    ),
  ];
}
