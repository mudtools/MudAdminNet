import type { DictColorPreset } from '@mud/stores';

import type { VNode } from 'vue';

import { h } from 'vue';

import { Tag } from 'antdv-next';

interface TagTypeEntry {
  color: string;
  labelKey: string;
}

/**
 * 预设色板：键来自 @mud/stores 的 DICT_COLOR_PRESETS（单一来源），
 * 值只负责把语义色名映射到 antd 状态色与 i18n 文案 key。
 */
const presetColors: Record<DictColorPreset, TagTypeEntry> = {
  cyan: { color: 'cyan', labelKey: 'ui.dictTag.cyan' },
  danger: { color: 'error', labelKey: 'ui.dictTag.danger' },
  /** 由于和elementUI不同 用于替换颜色 */
  default: { color: 'default', labelKey: 'ui.dictTag.default' },
  green: { color: 'green', labelKey: 'ui.dictTag.green' },
  info: { color: 'default', labelKey: 'ui.dictTag.info' },
  orange: { color: 'orange', labelKey: 'ui.dictTag.orange' },
  /** 自定义预设 color可以为16进制颜色 */
  pink: { color: 'pink', labelKey: 'ui.dictTag.pink' },
  primary: { color: 'processing', labelKey: 'ui.dictTag.primary' },
  purple: { color: 'purple', labelKey: 'ui.dictTag.purple' },
  red: { color: 'red', labelKey: 'ui.dictTag.red' },
  success: { color: 'success', labelKey: 'ui.dictTag.success' },
  warning: { color: 'warning', labelKey: 'ui.dictTag.warning' },
};

// Record<DictColorPreset, ...> 强制覆盖共享色板的全部取值：新增预设色时这里编译即报错
export const tagTypes: Record<DictColorPreset, TagTypeEntry> = presetColors;

interface Options {
  label: string | VNode;
  value: string;
}

// 用 h 而非 JSX：共享包 tsconfig 的 jsx=preserve 会让 Vite 依赖预构建输出含 JSX 的 .js 文件
export function tagSelectOptions(t: (key: string) => string) {
  const keys = Object.keys(tagTypes) as DictColorPreset[];
  return keys.map((key) => {
    const { color, labelKey } = tagTypes[key];
    return {
      label: h(Tag, { color }, () => t(labelKey)),
      value: key,
    };
  });
}

export type { Options as TagSelectOption };
