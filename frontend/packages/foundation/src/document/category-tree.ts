import type { DocumentCategory } from '@mud/contracts/document';

function sortCategories(categories: DocumentCategory[]) {
  return categories.sort(
    (left, right) =>
      left.sort - right.sort || left.name.localeCompare(right.name, 'zh-CN'),
  );
}

/** 扁平分类列表 → 树；未知父节点按根节点处理，避免脏数据丢失。 */
export function buildCategoryTree(
  categories: DocumentCategory[],
): DocumentCategory[] {
  const nodes = new Map<string, DocumentCategory>();
  for (const category of categories) {
    nodes.set(String(category.id), {
      ...category,
      children: category.children?.map((child) => ({ ...child })) ?? [],
    });
  }

  const roots: DocumentCategory[] = [];
  for (const node of nodes.values()) {
    const parent = nodes.get(String(node.parentId));
    if (parent && parent.id !== node.id) {
      parent.children ??= [];
      parent.children.push(node);
    } else {
      roots.push(node);
    }
  }

  function sortTree(rows: DocumentCategory[]) {
    sortCategories(rows);
    for (const row of rows) {
      if (row.children?.length) {
        sortTree(row.children);
      }
    }
  }

  sortTree(roots);
  return roots;
}

/** 深度优先扁平化分类树。 */
export function flattenCategories(
  categories: DocumentCategory[],
): DocumentCategory[] {
  const result: DocumentCategory[] = [];
  const visit = (rows: DocumentCategory[]) => {
    for (const row of rows) {
      result.push(row);
      if (row.children?.length) {
        visit(row.children);
      }
    }
  };
  visit(categories);
  return result;
}

export interface CategorySelectOption {
  children?: CategorySelectOption[];
  /** 分类图标（iconify 名，形如 mdi:file-word-outline） */
  icon?: null | string;
  label: string;
  value: string;
}

/**
 * 排除指定分类及其整棵子树。
 * 分类下拉用于「选择上级分类」或「排除自身」场景，避免把节点挂到自己的下级。
 */
export function excludeCategorySubtree(
  categories: DocumentCategory[],
  excludeId?: null | string,
): DocumentCategory[] {
  if (excludeId === null || excludeId === undefined || excludeId === '') {
    return categories;
  }
  const excluded = String(excludeId);
  const filter = (rows: DocumentCategory[]): DocumentCategory[] =>
    rows
      .filter((row) => String(row.id) !== excluded)
      .map((row) =>
        row.children?.length ? { ...row, children: filter(row.children) } : row,
      );
  return filter(categories);
}

/** 分类树 → 级联选择器选项。 */
export function categorySelectOptions(
  categories: DocumentCategory[],
): CategorySelectOption[] {
  return categories.map((category) => ({
    children: category.children?.length
      ? categorySelectOptions(category.children)
      : undefined,
    icon: category.icon ?? null,
    label: category.name,
    value: String(category.id),
  }));
}

/** 去重并剔除空值，统一转字符串，用于标签/ID 多选。 */
export function uniqueStrings(
  values: Array<null | number | string | undefined>,
) {
  return [
    ...new Set(
      values
        .filter(
          (value) =>
            value !== null && value !== undefined && String(value).length > 0,
        )
        .map(String),
    ),
  ];
}
