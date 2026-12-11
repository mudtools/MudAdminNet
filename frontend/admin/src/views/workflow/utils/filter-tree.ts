import type { ID } from '@/api/common';

/** 分类树节点的最小结构：只需要 label 与 children 即可参与过滤 */
export interface FilterableTreeNode {
  children?: FilterableTreeNode[];
  label: string;
}

/**
 * 按 label 关键字过滤分类树：
 * - 命中节点保留其完整子树（便于继续下钻）；
 * - 未命中但子级有命中的节点只保留命中的子级，保证父链可见；
 * - 关键字为空时原样返回，避免无谓的数组重建。
 */
export function filterTreeByKeyword<T extends FilterableTreeNode>(
  nodes: T[],
  keyword: string,
): T[] {
  const normalized = keyword.trim().toLowerCase();
  if (!normalized) {
    return nodes;
  }

  const result: T[] = [];
  for (const node of nodes) {
    if (node.label.toLowerCase().includes(normalized)) {
      result.push(node);
      continue;
    }
    if (!node.children || node.children.length === 0) {
      continue;
    }
    const children = filterTreeByKeyword(node.children, keyword);
    if (children.length > 0) {
      result.push({ ...node, children } as T);
    }
  }
  return result;
}

interface KeyedTreeNode {
  children?: KeyedTreeNode[];
  id: ID;
}

/** 收集树中全部节点的 key，用于搜索时自动展开命中结果 */
export function collectTreeKeys(nodes: KeyedTreeNode[]): string[] {
  const keys: string[] = [];
  for (const node of nodes) {
    keys.push(String(node.id));
    if (node.children && node.children.length > 0) {
      keys.push(...collectTreeKeys(node.children));
    }
  }
  return keys;
}
