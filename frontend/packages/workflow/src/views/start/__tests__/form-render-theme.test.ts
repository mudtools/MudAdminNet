import type { Component } from 'vue';

import { mount } from '@vue/test-utils';
import { defineComponent, h } from 'vue';

import { createAntdvTheme } from '@mud/ui/theme';
import { theme as antdTheme, ConfigProvider } from 'antdv-next';
import { describe, expect, it } from 'vitest';

import { workflowContextKey } from '../../context.js';
import FormRender from '../FormRender.vue';

const content = JSON.stringify({
  schemaVersion: 1,
  engine: 'form-create',
  rule: [{ type: 'aInput', field: 'name', title: '名称' }],
});

const formRuntimeApi = {};

function mountThemed(isDark: boolean) {
  const theme = createAntdvTheme({
    isDark,
    tokens: { colorPrimary: '#722ed1' },
  });
  const Host: Component = defineComponent({
    name: 'ThemeProbeHost',
    setup() {
      return () =>
        h(ConfigProvider, { theme }, () => h(FormRender, { content }));
    },
  });

  return mount(Host, {
    attachTo: document.body,
    global: {
      provide: {
        [workflowContextKey]: { api: { form: formRuntimeApi } },
      },
    },
  });
}

function injectedCss(): string {
  return Array.from(document.querySelectorAll('style'))
    .map((node) => node.textContent ?? '')
    .join('\n');
}

/** 取出同时包含指定 token 声明的样式块，避免命中默认兜底变量 */
function ruleContaining(css: string, tokens: string[]): string {
  const blocks = css.match(/[^{}]+\{[^{}]*\}/g) ?? [];
  return (
    blocks.find((block) => tokens.every((token) => block.includes(token))) ?? ''
  );
}

async function waitFor(
  predicate: () => boolean,
  timeout = 20_000,
): Promise<void> {
  const deadline = Date.now() + timeout;
  while (!predicate()) {
    if (Date.now() > deadline) {
      throw new Error('等待表单渲染超时');
    }
    await new Promise((resolve) => setTimeout(resolve, 50));
  }
}

describe('FormRender 主题继承', () => {
  // 真实加载 form-create/antdv 组件注册图，模块转换耗时较长
  it('在线表单跟随宿主皮肤色与暗色算法', async () => {
    const wrapper = mountThemed(true);
    await waitFor(() => wrapper.find('input').exists());

    const input = wrapper.find('input');
    expect(input.exists()).toBe(true);
    // cssVar key 为 ant 表示继承了宿主 ConfigProvider，而非独立应用的 css-var-root
    expect(input.classes()).toContain('ant');

    const css = injectedCss();
    // 皮肤主色与暗色算法的推导结果应原样进入宿主主题作用域
    const darkTokens = antdTheme.darkAlgorithm({
      colorPrimary: '#722ed1',
    } as Parameters<typeof antdTheme.darkAlgorithm>[0]);
    expect(
      ruleContaining(css, [
        `--ant-color-primary:${darkTokens.colorPrimary}`,
        `--ant-color-bg-container:${darkTokens.colorBgContainer}`,
      ]),
    ).not.toBe('');

    wrapper.unmount();
  }, 30000);

  it('浅色模式下使用浅色容器底色', async () => {
    const wrapper = mountThemed(false);
    await waitFor(() => wrapper.find('input').exists());

    const input = wrapper.find('input');
    expect(input.classes()).toContain('ant');

    const css = injectedCss();
    const lightTokens = antdTheme.defaultAlgorithm({
      colorPrimary: '#722ed1',
    } as Parameters<typeof antdTheme.defaultAlgorithm>[0]);
    expect(
      ruleContaining(css, [
        `--ant-color-primary:${lightTokens.colorPrimary}`,
        `--ant-color-bg-container:${lightTokens.colorBgContainer}`,
      ]),
    ).not.toBe('');

    wrapper.unmount();
  }, 30000);
});
