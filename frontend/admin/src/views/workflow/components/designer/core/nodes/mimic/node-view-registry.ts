import type { Component, Directive } from 'vue';
import { h } from 'vue';

/**
 * 仿钉钉节点卡片注入点：引擎层（HtmlNode 挂载）与 UI 层（antdv-next 卡片组件）解耦。
 * UI 层就绪后调用 registerMimicNodeView 注入真实卡片；未注入时用占位卡片保证画布可渲染。
 */
let nodeComponent: Component | null = null;
let clickOutsideDirective: Directive | null = null;

export function registerMimicNodeView(
  component: Component,
  clickOutside?: Directive,
) {
  nodeComponent = component;
  clickOutsideDirective = clickOutside ?? null;
}

const placeholderNode: Component = {
  props: ['text'],
  render() {
    const text = (this as any).text;
    const label = typeof text === 'object' ? (text?.value ?? '') : (text ?? '');
    return h(
      'div',
      {
        style:
          'padding:8px 16px;border:1px solid #d9d9d9;border-radius:6px;background:#fff;font-size:13px;',
      },
      label,
    );
  },
};

export function getMimicNodeComponent(): Component {
  return nodeComponent ?? placeholderNode;
}

export function getMimicClickOutside(): Directive | null {
  return clickOutsideDirective;
}