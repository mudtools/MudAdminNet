import type { Directive } from 'vue';

import { registerMimicNodeView } from '../core/nodes/mimic/node-view-registry';
import BaseNode from './base-node.vue';

/** v-click-outside：卡片改名输入框失焦收起（baseNodeView 独立 createApp 内注册） */
const clickOutside: Directive<HTMLElement, () => void> = {
  mounted(el, binding) {
    const handler = (e: MouseEvent) => {
      if (!el.contains(e.target as Node)) binding.value?.();
    };
    (el as any).__wfClickOutside__ = handler;
    document.addEventListener('click', handler);
  },
  unmounted(el) {
    document.removeEventListener('click', (el as any).__wfClickOutside__);
    delete (el as any).__wfClickOutside__;
  },
};

/** 注入仿钉钉真实卡片（未注入时引擎层用占位卡片）；设计器容器初始化时调用 */
export function setupMimicNodeView() {
  registerMimicNodeView(BaseNode, clickOutside);
}
