import type { SelectorGroup } from '@mud/selectors';

import { h } from 'vue';

import { IconifyIcon } from '@mud/ui/icons';

export interface SelectorTreeOption {
  key: string;
  label: string;
  icon: string;
  title: ReturnType<typeof h>;
  children?: SelectorTreeOption[];
}

const FALLBACK_GROUP_ICON = 'lucide:folder-open';

/** 分组树节点统一在标题前渲染图标，保持父子节点对齐且不会出现占位标题 */
export function toTreeOptions(nodes?: SelectorGroup[]): SelectorTreeOption[] {
  return (nodes ?? []).map((node) => ({
    children: node.children?.length ? toTreeOptions(node.children) : undefined,
    icon: node.icon || FALLBACK_GROUP_ICON,
    key: node.key,
    label: node.label,
    title: h('span', { class: 'flex min-w-0 items-center gap-1.5' }, [
      h(IconifyIcon, {
        class: 'text-muted-foreground size-3.5 shrink-0',
        icon: node.icon || FALLBACK_GROUP_ICON,
      }),
      h('span', { class: 'truncate' }, node.label),
    ]),
  }));
}

/** 行内交互控件自行处理勾选，避免行点击与勾选事件重复切换 */
export function isRowInteractive(target: EventTarget | null) {
  const element = target instanceof Element ? target : null;
  if (!element) {
    return false;
  }
  return Boolean(
    element.closest(
      '.ant-table-selection-column, a, button, input, label, select, textarea, [role="button"]',
    ),
  );
}
