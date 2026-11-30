import type { StartableDefinition } from './runtime-types.js';

export interface WorkflowStartUsageEntry {
  count: number;
  lastAt: number;
}

export type WorkflowStartUsage = Record<string, WorkflowStartUsageEntry>;

export function workflowStartUsageKey(namespace: string): string {
  return `${namespace.trim() || 'workflow'}:start:usage`;
}

function getStorage(): null | Storage {
  try {
    return globalThis.localStorage ?? null;
  } catch {
    return null;
  }
}

export function readWorkflowStartUsage(namespace: string): WorkflowStartUsage {
  const raw = getStorage()?.getItem(workflowStartUsageKey(namespace));
  if (!raw) return {};
  try {
    const parsed: unknown = JSON.parse(raw);
    if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed))
      return {};
    return Object.fromEntries(
      Object.entries(parsed).filter(
        (entry): entry is [string, WorkflowStartUsageEntry] => {
          const value = entry[1];
          return (
            value !== null &&
            typeof value === 'object' &&
            Number.isFinite((value as WorkflowStartUsageEntry).count) &&
            Number.isFinite((value as WorkflowStartUsageEntry).lastAt)
          );
        },
      ),
    );
  } catch {
    return {};
  }
}

export function recordWorkflowStartUsage(
  namespace: string,
  definitionId: string,
): WorkflowStartUsage {
  const usage = readWorkflowStartUsage(namespace);
  const previous = usage[definitionId];
  usage[definitionId] = {
    count: (previous?.count ?? 0) + 1,
    lastAt: Date.now(),
  };
  try {
    getStorage()?.setItem(
      workflowStartUsageKey(namespace),
      JSON.stringify(usage),
    );
  } catch {
    return usage;
  }
  return usage;
}

export function rankStartableDefinitions(
  items: StartableDefinition[],
  usage: WorkflowStartUsage,
  limit = 6,
): StartableDefinition[] {
  return items
    .map((item, index) => ({ item, index }))
    .sort((left, right) => {
      const a = usage[String(left.item.definitionId)];
      const b = usage[String(right.item.definitionId)];
      return (
        (b?.count ?? 0) - (a?.count ?? 0) ||
        (b?.lastAt ?? 0) - (a?.lastAt ?? 0) ||
        left.index - right.index
      );
    })
    .slice(0, limit)
    .map(({ item }) => item);
}
