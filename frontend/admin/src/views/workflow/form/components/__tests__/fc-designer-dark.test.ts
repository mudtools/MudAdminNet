import { describe, expect, it } from 'vitest';

import darkCssSource from '../fc-designer-dark.css?raw';

const darkCss = darkCssSource.replace(/\/\*[\s\S]*?\*\//g, '');

describe('表单设计器暗色适配', () => {
  // 设计器根节点固定为 workflow-form-designer，表单库与流程设计器两处复用
  it('暗色覆盖按设计器根类名限定作用域', () => {
    expect(darkCss).toMatch(
      /html\.dark\s+\.workflow-form-designer\s+\._fc-designer/,
    );
    // 页面外壳类名不能充当作用域：流程设计页没有 workflow-form-design
    expect(darkCss).not.toMatch(/\.workflow-form-design(?![\w-])/);
  });

  it('暗色容器与画布底色跟随宿主 token', () => {
    expect(darkCss).toContain('background: var(--ant-color-bg-container)');
    expect(darkCss).toContain('background: var(--ant-color-bg-layout)');
    expect(darkCss).toContain(
      '--fc-tool-border-color: var(--ant-color-primary)',
    );
  });
});
