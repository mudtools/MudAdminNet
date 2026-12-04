import { mount } from '@vue/test-utils';

import { describe, expect, it, vi } from 'vitest';

import OfficePreview from '../index.vue';

const documentApi = vi.hoisted(() => ({
  documentPreview: vi.fn(),
}));

vi.mock('@/api/document', () => ({ documentApi }));

vi.mock('@mud/ui/business/document-preview', () => ({
  DocumentPreview: {
    name: 'DocumentPreview',
    props: [
      'api',
      'documentId',
      'fileName',
      'fileSize',
      'fileSuffix',
      'password',
      'recycled',
      'shareCode',
    ],
    template: '<div class="document-preview-stub">{{ fileName }}</div>',
  },
}));

describe('OfficePreview 管理端薄壳', () => {
  it('把文档标识、文件元数据与 API 注入共享预览组件', () => {
    const wrapper = mount(OfficePreview, {
      props: {
        documentId: '9007199254740993',
        fileName: '示例.pdf',
        fileSize: '1024',
        fileSuffix: 'pdf',
        recycled: true,
      },
    });

    const preview = wrapper.findComponent({ name: 'DocumentPreview' });
    expect(preview.exists()).toBe(true);
    expect(preview.props('api')).toBe(documentApi);
    expect(preview.props('documentId')).toBe('9007199254740993');
    expect(preview.props('fileSuffix')).toBe('pdf');
    expect(preview.props('recycled')).toBe(true);
    expect(wrapper.text()).toContain('示例.pdf');
  });
});
