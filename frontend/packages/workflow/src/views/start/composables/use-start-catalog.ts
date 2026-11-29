import type {
  StartableDefinition,
  StartSection,
  WorkflowStartUsage,
} from '../../../core/index.js';

import {
  groupStartables,
  matchStartable,
  rankFrequentStartables,
} from '../../../core/index.js';

export const START_ALL_TAB = 'all';

export interface StartCategoryTab {
  key: string;
  label: string;
}

/** 分类 Tab：顺序取服务端返回顺序；不请求分类树，不向上归并。 */
export function buildCategoryTabs(
  items: StartableDefinition[],
): StartCategoryTab[] {
  const seen = new Set<string>();
  const tabs: StartCategoryTab[] = [{ key: START_ALL_TAB, label: '全部' }];
  for (const item of items) {
    const label = item.categoryName?.trim();
    if (!label || seen.has(label)) continue;
    seen.add(label);
    tabs.push({ key: label, label });
  }
  return tabs;
}

/** 搜索时忽略 Tab，按结果分组；否则「全部」= 常用 + 分组，分类 Tab = 该分类。 */
export function buildStartSections(
  items: StartableDefinition[],
  keyword: string,
  activeTab: string,
  usage: WorkflowStartUsage,
  frequentLimit = 8,
): StartSection[] {
  const kw = keyword.trim();
  if (kw) {
    const matched = items.filter((item) => matchStartable(item, kw));
    return matched.length === 0
      ? []
      : [
          {
            key: 'search',
            title: `搜索结果（${matched.length}）`,
            items: matched,
          },
        ];
  }
  if (activeTab !== START_ALL_TAB) {
    return groupStartables(
      items.filter((item) => item.categoryName === activeTab),
    );
  }
  const frequent = rankFrequentStartables(items, usage, frequentLimit);
  const sections: StartSection[] = [];
  if (frequent.length > 0) {
    sections.push({
      key: 'frequent',
      title: `常用流程（${frequent.length}）`,
      items: frequent,
    });
  }
  return sections.concat(groupStartables(items));
}
