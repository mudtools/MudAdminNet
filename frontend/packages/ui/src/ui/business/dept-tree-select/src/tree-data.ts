/** 通用 ID 类型（与后端 id 字段兼容 number / string） */
export type ID = number | string;

/** 归一化后的部门树节点（TreeSelect 直接消费：label / value / children） */
export interface DeptTreeNode {
  children?: DeptTreeNode[];
  /** 全路径（如「总部 / 深圳分公司 / 研发部门」），用于选中后回填输入框 */
  fullName: string;
  label: string;
  value: ID;
}

export interface BuildDeptTreeOptions {
  /** 子节点字段名，默认 children */
  childrenField?: string;
  /** 需要剔除的分支 id（连同其子树一起剔除），如「上级部门不能选自己」 */
  excludeId?: ID | null;
  /** 显示名字段名，默认 label */
  labelField?: string;
  /**
   * 扁平列表的父级字段名（如部门列表的 parentId）；
   * 提供时先按该字段建树，适用于后端返回扁平列表的接口
   */
  pidField?: string;
  /** 全路径分隔符，默认 ' / '；传空串则全路径等于节点名 */
  separator?: string;
  /** 值字段名，默认 id */
  valueField?: string;
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null;
}

function toValue(raw: unknown): ID {
  if (typeof raw === 'number' || typeof raw === 'string') {
    return raw;
  }
  return String(raw ?? '');
}

/** 扁平列表 → 树（不改写入参），父子关系断链的节点作为根节点保留 */
function listToForest(
  rows: readonly unknown[],
  valueField: string,
  pidField: string,
  childrenField: string,
): Record<string, unknown>[] {
  const nodeMap = new Map<string, Record<string, unknown>>();
  const records: Record<string, unknown>[] = [];

  for (const row of rows) {
    if (!isRecord(row)) {
      continue;
    }
    // 复制一层，避免把 children 之类的中间字段写回调用方的数据
    const node: Record<string, unknown> = { ...row, [childrenField]: [] };
    records.push(node);
    nodeMap.set(String(toValue(row[valueField])), node);
  }

  const roots: Record<string, unknown>[] = [];
  for (const node of records) {
    const parent = nodeMap.get(String(node[pidField] ?? ''));
    if (parent && parent !== node) {
      (parent[childrenField] as Record<string, unknown>[]).push(node);
    } else {
      roots.push(node);
    }
  }
  return roots;
}

/**
 * 把后端返回的树形列表归一化成 TreeSelect 可直接使用的结构，
 * 同时按父级链路拼出 fullName（选中后输入框显示「父 / 子」，而不是孤立的节点名）。
 */
export function buildDeptTree(
  source: null | readonly unknown[] | undefined,
  options: BuildDeptTreeOptions = {},
): DeptTreeNode[] {
  const {
    childrenField = 'children',
    excludeId = null,
    labelField = 'label',
    pidField,
    separator = ' / ',
    valueField = 'id',
  } = options;

  const excludeKey =
    excludeId === null || excludeId === undefined || excludeId === ''
      ? null
      : String(excludeId);

  function walk(
    nodes: null | readonly unknown[] | undefined,
    parentNames: string[],
  ): DeptTreeNode[] {
    if (!Array.isArray(nodes)) {
      return [];
    }
    const result: DeptTreeNode[] = [];
    for (const node of nodes) {
      if (!isRecord(node)) {
        continue;
      }
      const value = toValue(node[valueField]);
      // 剔除指定分支：其子孙一并消失，避免把上级部门选成自己的下级
      if (excludeKey !== null && String(value) === excludeKey) {
        continue;
      }
      const label = String(node[labelField] ?? '');
      const names = label === '' ? parentNames : [...parentNames, label];
      const children = walk(node[childrenField] as unknown[], names);
      const item: DeptTreeNode = {
        fullName: names.join(separator),
        label,
        value,
      };
      if (children.length > 0) {
        item.children = children;
      }
      result.push(item);
    }
    return result;
  }

  const forest =
    pidField && Array.isArray(source)
      ? listToForest(source, valueField, pidField, childrenField)
      : source;

  return walk(forest, []);
}
