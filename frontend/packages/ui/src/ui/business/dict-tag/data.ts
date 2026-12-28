import type { DictColorPreset } from '@mud/stores';

import type { VNode } from 'vue';

import { h } from 'vue';

import { Tag } from 'antdv-next';

interface TagType {
  [key: string]: { color: string; label: string };
}

/**
 * 预设色板：键来自 @mud/stores 的 DICT_COLOR_PRESETS（单一来源），
 * 值只负责把语义色名映射到 antd 状态色与中文标签。
 */
const presetColors: Record<DictColorPreset, { color: string; label: string }> =
  {
    cyan: { color: 'cyan', label: 'cyan' },
    danger: { color: 'error', label: '危险(danger)' },
    /** 由于和elementUI不同 用于替换颜色 */
    default: { color: 'default', label: '默认(default)' },
    green: { color: 'green', label: 'green' },
    info: { color: 'default', label: '信息(info)' },
    orange: { color: 'orange', label: 'orange' },
    /** 自定义预设 color可以为16进制颜色 */
    pink: { color: 'pink', label: 'pink' },
    primary: { color: 'processing', label: '主要(primary)' },
    purple: { color: 'purple', label: 'purple' },
    red: { color: 'red', label: 'red' },
    success: { color: 'success', label: '成功(success)' },
    warning: { color: 'warning', label: '警告(warning)' },
  };

// Record<DictColorPreset, ...> 强制覆盖共享色板的全部取值：新增预设色时这里编译即报错
export const tagTypes: TagType = presetColors;

interface Options {
  label: string | VNode;
  value: string;
}

// 用 h 而非 JSX：共享包 tsconfig 的 jsx=preserve 会让 Vite 依赖预构建输出含 JSX 的 .js 文件
export function tagSelectOptions() {
  const selectArray: Options[] = [];
  Object.keys(tagTypes).forEach((key) => {
    if (!tagTypes[key]) return;
    const label = tagTypes[key].label;
    const color = tagTypes[key].color;
    selectArray.push({
      label: h(Tag, { color }, () => label),
      value: key,
    });
  });
  return selectArray;
}
