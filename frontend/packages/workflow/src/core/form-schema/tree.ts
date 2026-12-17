/** 规则树纯工具：节点判定、子规则读取、点分路径读写与 JSON 深拷贝。 */

export type RuleNode = Record<string, any>;

export function isRuleNode(value: unknown): value is RuleNode {
  return Boolean(value) && typeof value === 'object' && !Array.isArray(value);
}

/** 取子表单子规则（props.rule），非数组返回 undefined。 */
export function subRulesOf(node: RuleNode): any[] | undefined {
  const rules = node?.props?.rule;
  return Array.isArray(rules) ? rules : undefined;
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
export function cloneJson(value: any): any {
  if (Array.isArray(value)) {
    return value.map(cloneJson);
  }
  if (value && typeof value === 'object') {
    const result: Record<string, any> = {};
    for (const [key, child] of Object.entries(value)) {
      result[key] = cloneJson(child);
    }
    return result;
  }
  return value;
}

export function removeByPath(
  container: any,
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
  const key = segments[index];
  if (key === undefined) {
    return;
  }
  if (index === segments.length - 1) {
    Reflect.deleteProperty(container, key);
    return;
  }
  removeByPath(container[key], segments, index + 1);
}
