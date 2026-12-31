/* eslint-disable vue/one-component-per-file -- 测试内定义 Office 预览库替身组件。 */
import { createApp, h } from 'vue';

import { afterEach, describe, expect, it, vi } from 'vitest';

import DocxRenderer from '../docx.vue';
import ExcelRenderer from '../excel.vue';
import PdfRenderer from '../pdf.vue';

vi.mock('@vue-office/docx/lib/v3/index.css', () => ({}));
vi.mock('@vue-office/excel/lib/v3/index.css', () => ({}));

vi.mock('@vue-office/docx', async () => {
  const { defineComponent, h, onMounted } = await import('vue');
  return {
    __esModule: true,
    default: defineComponent({
      name: 'StubVueOfficeDocx',
      props: { src: { default: '', type: String } },
      emits: ['error'],
      setup(_props, { emit }) {
        onMounted(() => emit('error', new Error('损坏的文档')));
        return () => h('div');
      },
    }),
  };
});

vi.mock('@vue-office/excel', async () => {
  const { defineComponent, h, onMounted } = await import('vue');
  return {
    __esModule: true,
    default: defineComponent({
      name: 'StubVueOfficeExcel',
      props: { src: { default: '', type: String } },
      emits: ['error'],
      setup(_props, { emit }) {
        onMounted(() => emit('error', 'raw-error'));
        return () => h('div');
      },
    }),
  };
});

vi.mock('@vue-office/pdf', async () => {
  const { defineComponent, h, onMounted } = await import('vue');
  return {
    __esModule: true,
    default: defineComponent({
      name: 'StubVueOfficePdf',
      props: { src: { default: '', type: String } },
      emits: ['error'],
      setup(_props, { emit }) {
        onMounted(() => emit('error', new Error('PDF 损坏')));
        return () => h('div');
      },
    }),
  };
});

let unmountFns: (() => void)[] = [];

function mountRenderer(
  component: typeof DocxRenderer,
  fileName: string,
): string[] {
  const errors: string[] = [];
  const app = createApp({
    setup() {
      return () =>
        h(component, {
          fileName,
          src: 'blob:office',
          onError: (message: string) => errors.push(message),
        });
    },
  });
  const container = document.createElement('div');
  document.body.appendChild(container);
  app.mount(container);
  unmountFns.push(() => {
    app.unmount();
    container.remove();
  });
  return errors;
}

afterEach(() => {
  for (const unmount of unmountFns) {
    unmount();
  }
  unmountFns = [];
});

describe('Office 渲染器错误转发', () => {
  it('docx 渲染失败时向上转发错误文案', () => {
    expect(mountRenderer(DocxRenderer, 'a.docx')).toEqual(['损坏的文档']);
  });

  it('excel 非 Error 错误使用中文兜底文案', () => {
    expect(mountRenderer(ExcelRenderer, 'a.xlsx')).toEqual(['文档渲染失败']);
  });

  it('pdf 渲染失败时向上转发错误文案', () => {
    expect(mountRenderer(PdfRenderer, 'a.pdf')).toEqual(['PDF 损坏']);
  });
});
