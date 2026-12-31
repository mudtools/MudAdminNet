/** 规则树纯工具：节点判定、子规则读取、点分路径读写与 JSON 深拷贝。 */

import type { RuleNode } from './types.js';

export function isRuleNode(value: unknown): value is RuleNode {
  return Boolean(value) && typeof value === 'object' && !Array.isArray(value);
}

/** 取子表单子规则（props.rule），非数组返回 undefined。 */
export function subRulesOf(node: RuleNode): RuleNode[] | undefined {
  const rules = node?.props?.rule;
  return Array.isArray(rules) ? (rules as RuleNode[]) : undefined;
}

/** 读取点分路径（数字段按数组下标处理）。 */
export function readPath(data: unknown, path: string): unknown {
  if (!path) return data;
  let current: unknown = data;
  for (const segment of path.split('.')) {
    if (current === null || current === undefined) return undefined;
    if (Array.isArray(current)) {
      current = current[Number(segment)];
    } else if (typeof current === 'object') {
      current = (current as Record<string, unknown>)[segment];
    } else {
      return undefined;
    }
  }
  return current;
}

/** 仅深拷贝数组/普通对象，保留标量（含 undefined）原值。 */
export function cloneJson<T>(value: T): T {
  if (Array.isArray(value)) {
    return value.map((item) => cloneJson(item)) as T;
  }
  if (value && typeof value === 'object') {
    const result: Record<string, unknown> = {};
    for (const [key, child] of Object.entries(value)) {
      result[key] = cloneJson(child);
    }
    return result as T;
  }
  return value;
}

export function removeByPath(
  container: unknown,
  segments: string[],
  index: number,
): void {
  if (index >= segments.length || !container || typeof container !== 'object') {
    return;
  }
  if (Array.isArray(container)) {
    container.forEach((item) => removeByPath(item, segments, index));
    return;
  }
  const record = container as Record<string, unknown>;
  const key = segments[index];
  if (key === undefined) {
    return;
  }
  if (index === segments.length - 1) {
    Reflect.deleteProperty(record, key);
    return;
  }
  removeByPath(record[key], segments, index + 1);
}
